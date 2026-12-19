using Type2Voice.Core;

namespace Type2Voice.Windows;

public sealed partial class StudioAudio
{
    internal sealed record Connection(OutputDevice Device, IAudioSink Sink, Action<double> SetVolume);

    private sealed class Endpoint(string id, string? excludedId = null)
    {
        public readonly string Id = id;
        public readonly string? ExcludedId = excludedId;
        public readonly SemaphoreSlim StartGate = new(1, 1);
        public readonly HashSet<Task> Readers = [];
        public Task<Connection>? Opening;
        public double Gain = 1;

        public void Track(Task task)
        {
            Readers.RemoveWhere(previous => previous.IsCompleted);
            Readers.Add(task);
        }

        public void SetVolume(double value)
        {
            Gain = value;
            if (Opening is { IsCompletedSuccessfully: true }) Opening.Result.SetVolume(value);
        }
    }

    private readonly Func<string, Connection> open;
    private readonly List<Task> closing = [];
    private Endpoint output, headphones;

    public void Configure(string outputId, string monitorId)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var changed = !Same(output.Id, outputId);
            if (!changed && Same(headphones.Id, monitorId)) return;
            if (changed)
            {
                StopSends();
                Retire(output);
                output = new(outputId) { Gain = output.Gain };
            }
            Cancel(local);
            Retire(headphones);
            headphones = new(monitorId, outputId) { Gain = headphones.Gain };
        }
    }

    public void Volume(double main, double monitor, bool monitorEnabled)
    {
        if (!double.IsFinite(main) || main is < 0 or > 2) throw new ArgumentOutOfRangeException(nameof(main));
        if (!double.IsFinite(monitor) || monitor is < 0 or > 2) throw new ArgumentOutOfRangeException(nameof(monitor));
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            output.SetVolume(main);
            headphones.SetVolume(monitor);
            this.monitorEnabled = monitorEnabled;
            if (!monitorEnabled && local?.Owner != null) Cancel(local);
        }
    }

    public Task WarmAsync(CancellationToken token)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (token.IsCancellationRequested) return Task.FromCanceled(token);
            var endpoint = output;
            var main = Task.Run(() => BeginAsync(endpoint, null, token));
            endpoint.Track(main);
            if (monitorEnabled) _ = WarmMonitorAsync(Connect(headphones));
            return main.WaitAsync(token);
        }
    }

    public Task PreparePreviewAsync()
    {
        lock (gate)
        {
            if (disposed || string.IsNullOrEmpty(headphones.Id)) return Task.CompletedTask;
            return WarmMonitorAsync(Connect(headphones));
        }
    }

    private static async Task WarmMonitorAsync(Task<Connection> pending)
    {
        try { await pending.ConfigureAwait(false); }
        catch (Exception) { /* Optional output. A preview will report its own device error. */ }
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // Begin checks the current WASAPI session and may block in a driver. Keep
    // it outside the scheduler lock and serialize it only on this endpoint.
    private async Task<(IAudioSink Sink, long Generation)> BeginAsync(Endpoint endpoint, Job? job, CancellationToken token)
    {
        void CheckCurrent()
        {
            token.ThrowIfCancellationRequested();
            if (disposed || (endpoint != output && endpoint != headphones)) throw new OperationCanceledException();
        }
        await endpoint.StartGate.WaitAsync(token);
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                Task<Connection> pending;
                bool canRetry;
                lock (gate)
                {
                    CheckCurrent();
                    canRetry = attempt == 0 && endpoint.Opening is { IsCompletedSuccessfully: true };
                    pending = Connect(endpoint);
                }
                var device = await pending.WaitAsync(token);
                long id;
                lock (gate)
                {
                    CheckCurrent();
                    // Warm-up must never clear an active session's ring buffer.
                    if (job == null && sends.Count != 0) return (device.Sink, 0);
                    id = ++generation;
                }
                try { device.Sink.Begin(id, new(24000), job?.Buffered ?? false); }
                catch
                {
                    lock (gate)
                    {
                        CheckCurrent();
                        Retire(endpoint);
                        endpoint.Opening = null;
                    }
                    // Retry an idle session lost to sleep or a reconnect only
                    // before any samples are written, using the original ID.
                    if (canRetry) continue;
                    throw;
                }
                lock (gate)
                {
                    CheckCurrent();
                    device.SetVolume(endpoint.Gain);
                    if (job != null) job.Begun = device.Sink;
                }
                return (device.Sink, id);
            }
        }
        finally { endpoint.StartGate.Release(); }
    }

    // The first request and warm-up share the same open operation. Never run
    // endpoint enumeration or driver initialization on the UI/scheduler thread.
    private Task<Connection> Connect(Endpoint endpoint)
    {
        if (endpoint.Opening is { IsFaulted: false, IsCanceled: false } pending) return pending;
        return endpoint.Opening = Task.Run(() =>
        {
            if (string.IsNullOrWhiteSpace(endpoint.Id)) throw new InvalidOperationException("请先选择音频设备。");
            if (endpoint.ExcludedId != null && Same(endpoint.Id, endpoint.ExcludedId))
                throw new InvalidOperationException("监听设备不能与发送设备相同。");
            var device = open(endpoint.Id);
            try
            {
                // WasapiAudioSink also accepts friendly-name selectors. Studio
                // only accepts the saved endpoint ID, including on reconnect.
                if (!Same(device.Device.Id, endpoint.Id))
                    throw new InvalidOperationException("所选音频设备已断开，请重新连接。");
                if (endpoint.ExcludedId != null && device.Device.Name.Contains("CABLE", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("请选择耳机或扬声器进行试听。");
                return device;
            }
            catch { device.Sink.Dispose(); throw; }
        });
    }

    private void Reconnect(Endpoint endpoint)
    {
        Retire(endpoint);
        var replacement = new Endpoint(endpoint.Id, endpoint.ExcludedId) { Gain = endpoint.Gain };
        if (endpoint == output) output = replacement;
        else headphones = replacement;
    }

    private void Retire(Endpoint endpoint)
    {
        if (endpoint.Opening is not { } pending) return;
        // Never dispose the underlying COM device inside a pending write.
        var readers = endpoint.Readers.ToArray();
        closing.RemoveAll(task => task.IsCompleted);
        closing.Add(Task.Run(async () =>
        {
            try
            {
                using var sink = (await pending).Sink;
                await Task.WhenAll(readers);
            }
            catch (Exception) { /* Already disconnected or failed to open. */ }
        }));
    }

    public async ValueTask DisposeAsync()
    {
        Task cleanup;
        lock (gate)
        {
            if (!disposed)
            {
                disposed = true;
                Stop();
                Retire(output);
                Retire(headphones);
            }
            cleanup = Task.WhenAll(closing);
        }
        try { await cleanup.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
        catch (TimeoutException) { /* A stuck driver can only hold its own retired endpoint. */ }
    }
}
