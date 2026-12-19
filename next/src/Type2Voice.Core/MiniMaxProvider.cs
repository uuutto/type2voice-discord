using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace Type2Voice.Core;

public interface IMiniMaxConnection : IAsyncDisposable
{
    Task ConnectAsync(Uri endpoint, CancellationToken cancellationToken);
    Task SendAsync(string json, CancellationToken cancellationToken);
    Task<string> ReceiveAsync(CancellationToken cancellationToken);
}

public sealed class MiniMaxProvider : ITtsProvider
{
    private readonly Func<IMiniMaxConnection> connectionFactory;
    public MiniMaxProvider(Func<IMiniMaxConnection> connectionFactory) => this.connectionFactory = connectionFactory;
    public MiniMaxProvider(string apiKey) : this(() => new MiniMaxWebSocketConnection(apiKey)) { }

    public async IAsyncEnumerable<PcmChunk> SynthesizeAsync(SpeechRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        request.Validate();
        await using var connection = connectionFactory();
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            await connection.ConnectAsync(new Uri(request.Endpoint), timeout.Token);
        }
        using (var greeting = await Receive(connection, cancellationToken, 5)) ExpectEvent(greeting.RootElement, "connected_success");
        await connection.SendAsync(JsonSerializer.Serialize(new
        {
            @event = "task_start", model = request.Model, language_boost = request.Language,
            voice_setting = new { voice_id = request.Voice, speed = request.Speed, vol = 1, pitch = request.Pitch },
            audio_setting = new { sample_rate = request.SampleRate, format = "pcm", channel = 1 }
        }), cancellationToken);
        using (var started = await Receive(connection, cancellationToken, 5)) ExpectEvent(started.RootElement, "task_started");
        await connection.SendAsync(JsonSerializer.Serialize(new { @event = "task_continue", text = request.Text }), cancellationToken);
        await connection.SendAsync("{\"event\":\"task_finish\"}", cancellationToken);
        var decoder = new Pcm16Decoder(); var trim = new LeadingSilenceTrimmer(); long samples = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var message = await Receive(connection, cancellationToken, samples == 0 ? 5 : 10);
            var frame = message.RootElement; CheckStatus(frame);
            ValidateFormat(frame, request.SampleRate);
            if (frame.TryGetProperty("data", out var data) && data.TryGetProperty("audio", out var audio) && audio.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(audio.GetString()))
            {
                byte[] bytes;
                try { bytes = Convert.FromHexString(audio.GetString()!); }
                catch (FormatException ex) { throw new InvalidDataException("Server sent invalid hexadecimal audio.", ex); }
                var decoded = trim.Process(decoder.Decode(bytes));
                if (decoded.Length > 0) { samples += decoded.Length; yield return new(decoded, new(request.SampleRate)); }
            }
            if (frame.TryGetProperty("event", out var evt) && evt.GetString() == "task_finished")
            {
                decoder.Complete();
                if (samples == 0) throw new InvalidDataException("Synthesis completed without audio.");
                yield break;
            }
        }
    }

    private static async Task<JsonDocument> Receive(IMiniMaxConnection connection, CancellationToken token, int seconds)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
        try { return JsonDocument.Parse(await connection.ReceiveAsync(timeout.Token)); }
        catch (JsonException ex) { throw new InvalidDataException("Invalid JSON received from TTS server.", ex); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new TimeoutException("TTS server did not respond within its idle deadline."); }
    }

    private static void ExpectEvent(JsonElement frame, string expected)
    {
        CheckStatus(frame);
        if (!frame.TryGetProperty("event", out var evt) || evt.GetString() != expected)
            throw new InvalidDataException($"Expected server event {expected}.");
    }

    private static void CheckStatus(JsonElement frame)
    {
        if (frame.TryGetProperty("base_resp", out var response) && response.TryGetProperty("status_code", out var status) && status.GetInt32() != 0)
            throw new InvalidDataException($"MiniMax rejected synthesis (status {status.GetInt32()}). Check credentials, quota and voice settings.");
        if (frame.TryGetProperty("event", out var evt) && evt.GetString() == "task_failed")
            throw new InvalidDataException("MiniMax synthesis task failed.");
    }

    private static void ValidateFormat(JsonElement frame, int sampleRate)
    {
        if (!frame.TryGetProperty("extra_info", out var extra)) return;
        if ((extra.TryGetProperty("audio_sample_rate", out var rate) && rate.GetInt32() != sampleRate) ||
            (extra.TryGetProperty("audio_channel", out var channels) && channels.GetInt32() != 1) ||
            (extra.TryGetProperty("audio_format", out var format) && format.GetString() != "pcm"))
            throw new InvalidDataException("Server audio format does not match negotiated PCM format.");
    }
}

public sealed class MiniMaxWebSocketConnection : IMiniMaxConnection
{
    private readonly ClientWebSocket socket = new();
    public MiniMaxWebSocketConnection(string apiKey)
    {
        if (string.IsNullOrWhiteSpace(apiKey)) throw new ArgumentException("Set MINIMAX_API_KEY before connecting.");
        socket.Options.SetRequestHeader("Authorization", "Bearer " + apiKey);
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
    }
    public Task ConnectAsync(Uri endpoint, CancellationToken token) => socket.ConnectAsync(endpoint, token);
    public Task SendAsync(string json, CancellationToken token) => socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(json)), WebSocketMessageType.Text, true, token);
    public Task<string> ReceiveAsync(CancellationToken token) => WebSocketMessages.ReceiveAsync(socket, 4 * 1024 * 1024, token);
    public ValueTask DisposeAsync() { socket.Abort(); socket.Dispose(); return ValueTask.CompletedTask; }
}
