using Type2Voice.Core;
using Type2Voice.Presentation;
using Type2Voice.Windows;
using System.Net.Http;

namespace Type2Voice.Desktop;

internal sealed class DesktopSpeechSession(string cacheDirectory) : IDesktopSpeechSession
{
    private readonly object gate = new();
    private readonly SemaphoreSlim configureGate = new(1);
    private readonly PhraseCache cache = new(cacheDirectory);
    private readonly WindowsCredentialStore credentials = new();
    private readonly WindowsCredentialStore doubaoCredentials = new("Type2Voice/Doubao");
    private readonly HttpClient translationClient = new(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(8), PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = Timeout.InfiniteTimeSpan };
    private SpeechCoordinator? coordinator;
    private WasapiAudioSink? sink;
    private CancellationTokenSource? configuration;
    private double volume = 1;
    private bool disposed;
    public string OutputName { get; private set; } = "尚未连接";
    public string? ConfigurationWarning { get; private set; }

    public async Task ConfigureAsync(DesktopSettings settings, CancellationToken token)
    {
        await configureGate.WaitAsync(token).ConfigureAwait(false);
        WasapiAudioSink? created = null;
        try
        {
            SpeechCoordinator? old; CancellationTokenSource? oldConfiguration;
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                old = coordinator; coordinator = null; sink = null; volume = settings.Volume;
                oldConfiguration = configuration; configuration = null;
                old?.Stop();
            }
            if (oldConfiguration != null) await oldConfiguration.CancelAsync().ConfigureAwait(false);
            if (old != null) await old.DisposeAsync().ConfigureAwait(false);
            oldConfiguration?.Dispose();
            var key = await Task.Run(() =>
            {
                var environment = Environment.GetEnvironmentVariable("MINIMAX_API_KEY");
                return string.IsNullOrWhiteSpace(environment) ? credentials.Read() ?? "" : environment;
            }, token).ConfigureAwait(false);
            var doubaoKey = settings.Provider == "Doubao" ? await Task.Run(() =>
            {
                var environment = Environment.GetEnvironmentVariable("DOUBAO_API_KEY");
                return string.IsNullOrWhiteSpace(environment) ? doubaoCredentials.Read() ?? "" : environment;
            }, token).ConfigureAwait(false) : "";
            created = await Task.Run(() => new WasapiAudioSink(settings.DeviceId), token).ConfigureAwait(false);
            lock (gate)
            {
                token.ThrowIfCancellationRequested(); ObjectDisposedException.ThrowIf(disposed, this);
                created.Volume = volume; sink = created;
                ITtsProvider provider = settings.Provider == "Doubao" ? new DoubaoProvider(translationClient, doubaoKey) : new MiniMaxProvider(key);
                coordinator = new(new TranslatingTtsProvider(provider, new MiniMaxTextTranslator(translationClient, key, settings.Endpoint)), sink, cache);
                var activeKey = settings.Provider == "Doubao" ? doubaoKey : key;
                configuration = new(); OutputName = sink.Device.Name; ConfigurationWarning = string.IsNullOrWhiteSpace(activeKey) ? "尚未设置当前服务的 API Key，请打开设置；已缓存短语仍可离线播放。" : null; created = null;
            }
        }
        finally { created?.Dispose(); configureGate.Release(); }
    }

    public async Task<SpeechResult> SpeakAsync(SpeechRequest request, IProgress<SpeechStage> progress, CancellationToken token)
    {
        SpeechCoordinator active; CancellationTokenSource linked;
        lock (gate)
        {
            active = coordinator ?? throw new InvalidOperationException("音频设备尚未连接。");
            linked = CancellationTokenSource.CreateLinkedTokenSource(token, configuration!.Token);
        }
        using (linked) return await active.SpeakAsync(request, linked.Token, progress).ConfigureAwait(false);
    }
    public async Task PrepareAsync(SpeechRequest request, CancellationToken token)
    {
        SpeechCoordinator active; CancellationTokenSource linked;
        lock (gate)
        {
            active = coordinator ?? throw new InvalidOperationException("音频设备尚未连接。");
            linked = CancellationTokenSource.CreateLinkedTokenSource(token, configuration!.Token);
        }
        using (linked) await active.PrepareAsync(request, linked.Token).ConfigureAwait(false);
    }
    public Task<bool> IsCachedAsync(SpeechRequest request, CancellationToken token)
        => Task.Run(async () => await cache.TryReadAsync(request, token).ConfigureAwait(false) != null, token);
    public void SetVolume(double value) { lock (gate) { volume = value; if (sink != null) sink.Volume = value; } }
    public void Stop() { lock (gate) coordinator?.Stop(); }
    public async ValueTask DisposeAsync()
    {
        await configureGate.WaitAsync().ConfigureAwait(false);
        try
        {
            SpeechCoordinator? old; CancellationTokenSource? oldConfiguration;
            lock (gate) { if (disposed) return; disposed = true; old = coordinator; coordinator = null; sink = null; oldConfiguration = configuration; configuration = null; }
            if (oldConfiguration != null) await oldConfiguration.CancelAsync().ConfigureAwait(false);
            if (old != null) await old.DisposeAsync().ConfigureAwait(false);
            oldConfiguration?.Dispose();
            translationClient.Dispose();
        }
        finally { configureGate.Release(); }
    }
}
