using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace Type2Voice.Core;

public sealed class DoubaoProvider(HttpClient client, string apiKey) : ITtsProvider
{
    public const string Endpoint = "https://openspeech.bytedance.com/api/v3/tts/unidirectional";
    public async IAsyncEnumerable<PcmChunk> SynthesizeAsync(SpeechRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        request.Validate(); cancellationToken.ThrowIfCancellationRequested();
        if (request.Endpoint != Endpoint || request.Model != "seed-tts-2.0" || request.Pitch != 0) throw new ArgumentException("豆包需要语音合成 2.0 接口与有效音色。");
        if (string.IsNullOrWhiteSpace(apiKey)) throw new ArgumentException("请在设置中保存豆包 API Key。");
        using var message = new HttpRequestMessage(HttpMethod.Post, Endpoint);
        message.Headers.Add("X-Api-Key", apiKey);
        message.Headers.Add("X-Api-Resource-Id", "seed-tts-2.0");
        message.Headers.Add("X-Api-Request-Id", Guid.NewGuid().ToString());
        message.Content = new StringContent(JsonSerializer.Serialize(new
        {
            req_params = new
            {
                text = request.Text, speaker = request.Voice,
                audio_params = new { format = "pcm", sample_rate = request.SampleRate, speech_rate = (int)Math.Round((request.Speed - 1) * 100) }
            }
        }), Encoding.UTF8, "application/json");
        using var response = await SendAsync(message, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new InvalidDataException($"豆包请求失败（HTTP {(int)response.StatusCode}），请检查服务开通、密钥和余额。");
        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var decoder = new Pcm16Decoder(); var trim = new LeadingSilenceTrimmer(); long samples = 0;
        await foreach (var line in LinesAsync(input, cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var json = Parse(line); var frame = json.RootElement;
            if (frame.ValueKind != JsonValueKind.Object || !frame.TryGetProperty("code", out var status) || !status.TryGetInt32(out var code)) throw new InvalidDataException("豆包返回了无效状态。");
            if (code != 0 && code != 20000000) throw new InvalidDataException($"豆包合成失败（状态 {code}），请检查服务、音色和额度。");
            if (frame.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(data.GetString()))
            {
                byte[] bytes;
                try { bytes = Convert.FromBase64String(data.GetString()!); }
                catch (FormatException ex) { throw new InvalidDataException("豆包返回了无效音频。", ex); }
                var decoded = trim.Process(decoder.Decode(bytes));
                if (decoded.Length > 0) { samples += decoded.Length; yield return new(decoded, new(request.SampleRate)); }
            }
            if (code == 20000000)
            {
                decoder.Complete();
                if (samples == 0) throw new InvalidDataException("豆包合成完成但没有音频。");
                yield break;
            }
        }
        throw new InvalidDataException("豆包音频连接提前结束，未缓存此句。");
    }
    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken caller)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(caller);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        try { return await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!caller.IsCancellationRequested) { throw new TimeoutException("豆包连接超时。"); }
    }
    private static JsonDocument Parse(string line)
    {
        try { return JsonDocument.Parse(line); }
        catch (JsonException ex) { throw new InvalidDataException("豆包返回了无效 JSON。", ex); }
    }
    private static async IAsyncEnumerable<string> LinesAsync(Stream input, [EnumeratorCancellation] CancellationToken token)
    {
        // Bound a single JSON frame without assuming HTTP reads align with JSON or PCM boundaries.
        using var reader = new StreamReader(input, Encoding.UTF8, false, 8192, leaveOpen: true);
        var pending = new StringBuilder(); var buffer = new char[8192];
        while (true)
        {
            int count;
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(10));
                try { count = await reader.ReadAsync(buffer.AsMemory(), deadline.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new TimeoutException("豆包音频流响应超时。"); }
            }
            if (count == 0) { if (pending.Length > 0) yield return pending.ToString(); yield break; }
            for (var i = 0; i < count; i++)
            {
                if (buffer[i] == '\n') { yield return pending.ToString(); pending.Clear(); }
                else { pending.Append(buffer[i]); if (pending.Length > 2 * 1024 * 1024) throw new InvalidDataException("豆包音频帧过大。"); }
            }
        }
    }
}
