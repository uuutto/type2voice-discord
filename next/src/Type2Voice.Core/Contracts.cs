namespace Type2Voice.Core;

public sealed record SpeechRequest(
    string Text, string Voice,
    string Model = "speech-2.8-turbo", double Speed = 1, int Pitch = 0,
    string Language = "Chinese",
    string Endpoint = "wss://api.minimaxi.com/ws/v1/t2a_v2",
    int SampleRate = 24000,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? TranslationProfile = null)
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Text) || Text.Length > 10000) throw new ArgumentException("Text must contain 1–10000 characters.");
        if (string.IsNullOrWhiteSpace(Voice) || string.IsNullOrWhiteSpace(Model)) throw new ArgumentException("Voice and model are required.");
        if (!double.IsFinite(Speed) || Speed is < .5 or > 2 || Pitch is < -12 or > 12) throw new ArgumentOutOfRangeException(nameof(Speed));
        if (SampleRate != 24000) throw new ArgumentException("This core version negotiates mono 24000Hz PCM16.");
        if (Endpoint != DoubaoProvider.Endpoint && (!Uri.TryCreate(Endpoint, UriKind.Absolute, out var uri) || uri.Scheme != "wss" ||
            (uri.Host != "api.minimaxi.com" && uri.Host != "api.minimax.io")))
            throw new ArgumentException("Use an official MiniMax or Doubao endpoint.");
    }
}

public sealed record AudioFormat(int SampleRate, int Channels = 1);
public sealed record PcmChunk(float[] Samples, AudioFormat Format);

public interface ITtsProvider
{
    IAsyncEnumerable<PcmChunk> SynthesizeAsync(SpeechRequest request, CancellationToken cancellationToken);
}

public interface IAudioSink : IDisposable
{
    void Begin(long generation, AudioFormat format, bool cached);
    ValueTask WriteAsync(long generation, ReadOnlyMemory<float> samples, CancellationToken cancellationToken);
    Task CompleteAsync(long generation, CancellationToken cancellationToken);
    void Stop(long generation);
}

public sealed record SpeechResult(bool CacheHit, long Samples, double FirstAudioMs, double TotalMs);
public enum SpeechStage { Preparing, Translating, Synthesizing, Playing, Completed }
