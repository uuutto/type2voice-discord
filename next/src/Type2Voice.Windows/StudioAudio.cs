using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Type2Voice.Core;

[assembly: InternalsVisibleTo("Type2Voice.Tests")]

namespace Type2Voice.Windows;

/// <summary>Serializes sends while keeping the headphones on a separate, optional playback path.</summary>
public sealed partial class StudioAudio : IAsyncDisposable
{
    private const int MaxWaiting = 5;
    private const int BlockSize = 2400; // 100 ms at 24 kHz, even for a single large cache entry.
    private readonly object gate = new();
    private readonly List<Job> sends = [];
    private Job? local; // Either a preview, or a best-effort copy of a send.
    private long generation;
    private bool monitorEnabled, disposed;

    private sealed class Job(bool buffered, Func<CancellationToken, IAsyncEnumerable<float[]>>? source,
        Action? started, bool prefetch = false, Job? owner = null)
    {
        public readonly bool Buffered = buffered, Prefetch = prefetch;
        public readonly Func<CancellationToken, IAsyncEnumerable<float[]>>? Source = source;
        public readonly Action? Started = started;
        public readonly Job? Owner = owner;
        public readonly CancellationTokenSource Cancellation = new();
        public readonly TaskCompletionSource Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly Channel<ReadOnlyMemory<float>> Frames = Channel.CreateBounded<ReadOnlyMemory<float>>(64);
        public CancellationTokenRegistration Registration;
        public Task? Producer, Playback;
        public IAudioSink? Begun;
        public bool Ready, SkipMonitor;
    }

    public StudioAudio(string outputId, string monitorId) : this(outputId, monitorId, id =>
    {
        var sink = new WasapiAudioSink(id);
        return new(sink.Device, sink, gain => sink.Volume = gain);
    }) { }

    internal StudioAudio(string outputId, string monitorId, Func<string, Connection> open)
    {
        this.open = open;
        output = new(outputId);
        headphones = new(monitorId, outputId);
    }

    public Task PlayAsync(string mode, bool preview, bool buffered, Func<CancellationToken, IAsyncEnumerable<float[]>> source,
        Action started, CancellationToken token)
    {
        if (mode is not ("now" or "queue" or "serial")) throw new ArgumentOutOfRangeException(nameof(mode));
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(started);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (token.IsCancellationRequested) return Task.FromCanceled(token);
            if (preview) Cancel(local);
            else if (mode == "now") StopSends();
            else if (sends.Count > MaxWaiting)
                return Task.FromException(new InvalidOperationException("播放队列已满，最多等待 5 条。"));

            var job = new Job(buffered, source, started, prefetch: mode == "queue");
            if (preview) local = job;
            else sends.Add(job);
            job.Registration = token.Register(() =>
            {
                lock (gate) { Cancel(job); Schedule(); }
            });
            Schedule();
            return job.Done.Task;
        }
    }

    public void Stop()
    {
        lock (gate)
        {
            StopSends();
            Cancel(local);
        }
    }

    private void StopSends()
    {
        while (sends.Count != 0) Cancel(sends[^1]);
        if (local?.Owner != null) Cancel(local);
    }

    // Called under gate. Only the head owns the output. At most one successor
    // can synthesize early, and its samples stay in its own bounded channel.
    private void Schedule()
    {
        if (sends.Count > 0) Start(sends[0], output);
        if (sends.Count > 1 && sends[0].Ready && sends[1].Prefetch) StartProducer(sends[1]);
        if (local != null) Start(local, headphones);
    }

    private static void StartProducer(Job job)
    {
        if (job.Source != null) job.Producer ??= Task.Run(() => ProduceAsync(job));
    }

    private void Start(Job job, Endpoint endpoint)
    {
        if (job.Playback != null) return;
        job.Playback = Task.Run(() => RenderAsync(job, endpoint));
        endpoint.Track(job.Playback);
    }

    private static async Task ProduceAsync(Job job)
    {
        var token = job.Cancellation.Token;
        try
        {
            token.ThrowIfCancellationRequested();
            await foreach (var samples in job.Source!(token).WithCancellation(token))
            {
                token.ThrowIfCancellationRequested();
                for (var i = 0; i < samples.Length; i += BlockSize)
                {
                    // Take ownership before the provider reuses its buffer.
                    var block = samples.AsMemory(i, Math.Min(BlockSize, samples.Length - i)).ToArray();
                    if (block.Any(value => !float.IsFinite(value))) throw new InvalidDataException("音频采样值无效。");
                    await job.Frames.Writer.WriteAsync(block, token);
                }
            }
            job.Frames.Writer.TryComplete();
        }
        catch (Exception error) { job.Frames.Writer.TryComplete(error); }
    }

    private async Task RenderAsync(Job job, Endpoint endpoint)
    {
        var token = job.Cancellation.Token;
        Exception? failure = null;
        var deviceOperation = false;
        try
        {
            var (sink, id) = await BeginAsync(endpoint, job, token);
            // Verify the route before initiating a potentially billable request.
            lock (gate)
            {
                token.ThrowIfCancellationRequested();
                StartProducer(job);
            }
            var first = true;
            await foreach (var block in job.Frames.Reader.ReadAllAsync(token))
            {
                token.ThrowIfCancellationRequested();
                if (first)
                {
                    // Give the current sentence first access to a single-model provider.
                    lock (gate)
                    {
                        token.ThrowIfCancellationRequested();
                        job.Ready = true;
                        Schedule();
                    }
                }
                deviceOperation = true;
                await sink.WriteAsync(id, block, token);
                deviceOperation = false;
                lock (gate)
                {
                    token.ThrowIfCancellationRequested();
                    if (endpoint == output) Mirror(job, block);
                    if (first) job.Started?.Invoke();
                    first = false;
                }
            }
            token.ThrowIfCancellationRequested();
            if (first) throw new InvalidDataException("未收到有效音频。");
            deviceOperation = true;
            await sink.CompleteAsync(id, token);
        }
        catch (Exception error) { failure = error; }

        lock (gate)
        {
            if (job.Done.Task.IsCompleted) return; // Replaced during I/O; never reset its successor.
            Finish(job, failure, deviceOperation);
            Schedule();
        }
    }

    private void Mirror(Job owner, ReadOnlyMemory<float> block)
    {
        if (!monitorEnabled || owner.SkipMonitor || local is { Owner: null }) return;
        if (local?.Owner != owner)
        {
            Cancel(local);
            local = new(owner.Buffered, null, null, owner: owner);
            Start(local, headphones);
        }
        // Overrun or loss of the optional endpoint must never stall the send.
        if (!local.Frames.Writer.TryWrite(block))
        {
            owner.SkipMonitor = true;
            Cancel(local);
        }
    }

    private void Cancel(Job? job)
    {
        if (job != null && !job.Done.Task.IsCompleted) Finish(job, new OperationCanceledException());
    }

    private void Finish(Job job, Exception? error, bool deviceFailure = false)
    {
        var endpoint = job == local ? headphones : output;
        job.Registration.Unregister();
        if (job == local) local = null;
        else sends.Remove(job);
        if (local?.Owner == job)
        {
            if (error == null) local.Frames.Writer.TryComplete();
            else Cancel(local);
        }
        if (error != null)
        {
            try { job.Begun?.Stop(++generation); }
            catch (Exception) { deviceFailure = true; }
            if (deviceFailure) Reconnect(endpoint);
            if (job.Owner != null && error is not OperationCanceledException) job.Owner.SkipMonitor = true;
        }
        var cancellation = error == null ? Task.CompletedTask : job.Cancellation.CancelAsync();
        if (error is OperationCanceledException) job.Done.TrySetCanceled(job.Cancellation.Token);
        else if (error != null && job.Owner == null) job.Done.TrySetException(error);
        else job.Done.TrySetResult();
        _ = ReleaseAsync(job, cancellation);
    }

    private static async Task ReleaseAsync(Job job, Task cancellation)
    {
        try
        {
            await Task.WhenAll(cancellation, job.Producer ?? Task.CompletedTask, job.Playback ?? Task.CompletedTask)
                .ConfigureAwait(false);
        }
        catch (Exception) { /* A third-party cancellation callback may fail during teardown. */ }
        finally { job.Cancellation.Dispose(); }
    }
}
