using Type2Voice.Core;

namespace Type2Voice.Presentation;

public interface IDesktopSpeechSession : IAsyncDisposable
{
    string OutputName { get; }
    string? ConfigurationWarning { get; }
    Task ConfigureAsync(DesktopSettings settings, CancellationToken token);
    Task<SpeechResult> SpeakAsync(SpeechRequest request, IProgress<SpeechStage> progress, CancellationToken token);
    Task PrepareAsync(SpeechRequest request, CancellationToken token);
    Task<bool> IsCachedAsync(SpeechRequest request, CancellationToken token);
    void SetVolume(double volume);
    void Stop();
}
