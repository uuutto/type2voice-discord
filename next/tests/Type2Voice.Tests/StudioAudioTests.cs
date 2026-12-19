using System.Collections.Concurrent;
using Type2Voice.Core;
using Type2Voice.Windows;

namespace Type2Voice.Tests;

public sealed class StudioAudioTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(3);
    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Sink main = new();
    private readonly Sink monitor = new();

    private StudioAudio Create() => new("out", "phones", id => id == "out"
        ? main.Open(id, "CABLE Input")
        : monitor.Open(id, "Headphones"));

    private static async IAsyncEnumerable<float[]> Pcm(float value, TaskCompletionSource? entered = null,
        Task? wait = null, TaskCompletionSource? finished = null)
    {
        entered?.TrySetResult();
        if (wait != null) await wait; // A provider that does not honor cancellation.
        try { yield return [value]; }
        finally { finished?.TrySetResult(); }
    }

    private static Task Send(StudioAudio audio, float sample, string mode = "now", bool preview = false,
        TaskCompletionSource? entered = null, Task? wait = null, CancellationToken token = default)
        => audio.PlayAsync(mode, preview, true, _ => Pcm(sample, entered, wait), () => { }, token);

    [Fact]
    public async Task OpeningVoiceLibraryPreparesOnlyHeadphonesAndReusesThem()
    {
        int opens = 0;
        await using var audio = new StudioAudio("out", "phones", id =>
        {
            Interlocked.Increment(ref opens);
            Assert.Equal("phones", id);
            return monitor.Open(id, "Headphones");
        });
        await audio.PreparePreviewAsync().WaitAsync(Limit);
        Assert.Equal(1, opens);
        Assert.Empty(monitor.Samples);
        await Send(audio, .3f, preview: true).WaitAsync(Limit);
        Assert.Equal(1, opens);
        Assert.Equal(new[] { .3f }, monitor.Samples);
    }

    [Fact]
    public async Task InstantReplacementDropsLateProviderAndQueuedWork()
    {
        await using var audio = Create();
        var entered = Signal(); var release = Signal(); var finished = Signal(); var started = Signal();
        var slow = audio.PlayAsync("now", false, false,
            _ => Pcm(.1f, entered, release.Task, finished), () => started.TrySetResult(), default);
        await entered.Task.WaitAsync(Limit);
        var queued = Send(audio, .2f, "serial");
        await Send(audio, .3f).WaitAsync(Limit);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => slow.WaitAsync(Limit));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued.WaitAsync(Limit));
        release.SetResult();
        await finished.Task.WaitAsync(Limit);
        Assert.False(started.Task.IsCompleted);
        Assert.Equal(new[] { .3f }, main.Samples);
    }

    [Fact]
    public async Task ContinuousPrefetchesOnlyOneAndRejectsSixthWaiting()
    {
        await using var audio = Create();
        var second = Signal(); var third = Signal();
        main.Drain = Signal();
        var first = Send(audio, .1f, "queue");
        await main.Written.Task.WaitAsync(Limit);
        var pending = new[]
        {
            Send(audio, .2f, "queue", entered: second), Send(audio, .3f, "queue", entered: third),
            Send(audio, .4f, "queue"), Send(audio, .5f, "queue"), Send(audio, .6f, "queue")
        };
        await second.Task.WaitAsync(Limit);
        Assert.False(third.Task.IsCompleted);
        Assert.Equal(new[] { .1f }, main.Samples);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Send(audio, .7f, "queue"));
        main.Drain.SetResult();
        await Task.WhenAll(pending.Append(first)).WaitAsync(Limit);
        Assert.Equal(new[] { .1f, .2f, .3f, .4f, .5f, .6f }, main.Samples);
    }

    [Fact]
    public async Task SerialWaitsForDrainAndExternalCancellationRemovesOnlyThatEntry()
    {
        await using var audio = Create();
        using var cancel = new CancellationTokenSource();
        var last = Signal();
        main.Drain = Signal();
        var first = Send(audio, .1f, "serial");
        await main.Written.Task.WaitAsync(Limit);
        var middle = Send(audio, .2f, "serial", token: cancel.Token);
        var next = Send(audio, .3f, "serial", entered: last);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => middle.WaitAsync(Limit));
        Assert.False(last.Task.IsCompleted);
        main.Drain.SetResult();
        await Task.WhenAll(first, next).WaitAsync(Limit);
        Assert.Equal(new[] { .1f, .3f }, main.Samples);
    }

    [Fact]
    public async Task StopFlushesActivePrefetchAndPreviewWithoutWaitingForBlockedWrites()
    {
        await using var audio = Create();
        main.Block = monitor.Block = true;
        var queued = Signal();
        var active = Send(audio, .1f, "queue");
        var preview = Send(audio, .2f, preview: true);
        await Task.WhenAll(main.Written.Task, monitor.Written.Task).WaitAsync(Limit);
        var second = Send(audio, .3f, "queue", entered: queued);
        await queued.Task.WaitAsync(Limit);
        var serial = Send(audio, .4f, "serial");
        await Task.Run(audio.Stop).WaitAsync(Limit);
        foreach (var task in new[] { active, preview, second, serial })
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(Limit));
        Assert.Empty(main.Samples);
        Assert.Empty(monitor.Samples);
        Assert.True(main.Stopped && monitor.Stopped);
    }

    [Fact]
    public async Task MonitorCannotDelayMainAndPreviewStaysOnMonitor()
    {
        await using var audio = Create();
        audio.Volume(.8, .4, true);
        monitor.Block = true;
        await Send(audio, .1f).WaitAsync(Limit);
        await monitor.Written.Task.WaitAsync(Limit);
        monitor.Block = false;
        audio.Volume(.6, .3, false);
        await Send(audio, .2f, preview: true).WaitAsync(Limit);
        Assert.Equal(new[] { .1f }, main.Samples);
        Assert.Equal(new[] { .2f }, monitor.Samples);
        Assert.Equal(.6, main.Gain);
        Assert.Equal(.3, monitor.Gain);
    }

    [Fact]
    public async Task PreviewAndSendCanOverlapWithoutCrossRouting()
    {
        await using var audio = Create();
        audio.Volume(1, 1, true);
        monitor.Drain = Signal();
        var preview = Send(audio, .3f, preview: true);
        await monitor.Written.Task.WaitAsync(Limit);
        await Send(audio, .1f).WaitAsync(Limit);
        Assert.False(preview.IsCompleted);
        monitor.Drain.SetResult();
        await preview.WaitAsync(Limit);
        Assert.Equal(new[] { .1f }, main.Samples);
        Assert.Equal(new[] { .3f }, monitor.Samples);
    }

    [Theory]
    [InlineData("OUT", "Headphones")]
    [InlineData("other", "CABLE-A Input (VB-Audio Cable A)")]
    [InlineData("other", "Speakers (vb-audio virtual cable)")]
    public async Task InvalidMonitorNeverReceivesPreviewOrMirroredAudio(string id, string name)
    {
        await using var audio = new StudioAudio("out", id, requested =>
            requested == "out" ? main.Open(requested, "Output") : monitor.Open(requested, name));
        audio.Volume(1, 1, true);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Send(audio, .9f, preview: true));
        await Send(audio, .2f).WaitAsync(Limit);
        Assert.Equal(new[] { .2f }, main.Samples);
        Assert.Empty(monitor.Samples);
    }

    [Fact]
    public async Task DisconnectReopensOnlyOriginalDeviceAndNeverReportsFailedFirstWriteAsStarted()
    {
        var attempted = new ConcurrentQueue<string>();
        await using var audio = new StudioAudio("out", "phones", id =>
        {
            attempted.Enqueue(id);
            return main.Open(id, "CABLE Input");
        });
        await audio.WarmAsync(default);
        main.Fail = true;
        var started = 0;
        await Assert.ThrowsAsync<IOException>(() => audio.PlayAsync("now", false, true,
            _ => Pcm(.1f), () => Interlocked.Increment(ref started), default));
        Assert.Equal(0, started);
        main.Fail = false;
        await audio.PlayAsync("now", false, true, _ => Pcm(.2f), () => Interlocked.Increment(ref started), default);
        Assert.True(main.Cached);
        await audio.PlayAsync("now", false, false, _ => Pcm(.3f), () => Interlocked.Increment(ref started), default);
        Assert.False(main.Cached);
        Assert.Equal(2, started);
        Assert.Equal(new[] { "out", "out" }, attempted);
    }

    [Fact]
    public async Task ConfigureDiscardsOldSourceAndCannotResolveAnotherEndpointByName()
    {
        await using var audio = Create();
        var entered = Signal(); var release = Signal();
        var old = Send(audio, .1f, entered: entered, wait: release.Task);
        await entered.Task.WaitAsync(Limit);
        audio.Configure("missing", "phones");
        release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => old.WaitAsync(Limit));
        audio.Configure("out", "phones");
        await Send(audio, .2f);
        Assert.Equal(new[] { .2f }, main.Samples);
        await using var wrong = new StudioAudio("missing", "phones", _ => monitor.Open("fallback", "Speakers"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Send(wrong, .3f));
        Assert.Empty(monitor.Samples);
    }

    [Fact]
    public async Task PrefetchDoesNotCompeteWithHeadForSingleLocalProviderBeforeFirstAudio()
    {
        await using var audio = Create();
        var entered = Signal(); var release = Signal(); var queued = Signal();
        var first = Send(audio, .1f, "queue", entered: entered, wait: release.Task);
        await entered.Task.WaitAsync(Limit);
        var next = Send(audio, .2f, "queue", entered: queued);
        try
        {
            await Assert.ThrowsAsync<TimeoutException>(() => queued.Task.WaitAsync(TimeSpan.FromMilliseconds(150)));
        }
        finally { release.TrySetResult(); }
        await Task.WhenAll(first, next).WaitAsync(Limit);
        Assert.Equal(new[] { .1f, .2f }, main.Samples);
    }

    [Fact]
    public async Task SlowMonitorBeginDoesNotLockMainOrStop()
    {
        using var unblock = new ManualResetEventSlim(false);
        await using var audio = Create();
        audio.Volume(1, 1, true);
        var connected = Signal();
        monitor.OnBegin = () => { connected.TrySetResult(); unblock.Wait(Limit); };
        main.Drain = Signal();
        var send = Send(audio, .1f);
        await connected.Task.WaitAsync(Limit);
        try
        {
            main.Drain.SetResult();
            await send.WaitAsync(TimeSpan.FromSeconds(1));
            await Task.Run(audio.Stop).WaitAsync(TimeSpan.FromSeconds(1));
        }
        finally { unblock.Set(); }
        Assert.Equal(new[] { .1f }, main.Samples);
    }

    [Fact]
    public async Task PreviewInterruptsOnlyMirrorAndThenMirroringResumes()
    {
        await using var audio = Create();
        var release = Signal();
        async IAsyncEnumerable<float[]> Source()
        {
            yield return [.1f];
            await release.Task;
            yield return [.3f];
        }
        audio.Volume(1, 1, true);
        var mainSend = audio.PlayAsync("now", false, false, _ => Source(), () => { }, default);
        await monitor.Written.Task.WaitAsync(Limit);
        await Send(audio, .2f, preview: true).WaitAsync(Limit);
        monitor.Written = Signal();
        release.SetResult();
        await mainSend.WaitAsync(Limit);
        await monitor.Written.Task.WaitAsync(Limit);
        Assert.Equal(new[] { .1f, .3f }, main.Samples);
        Assert.Equal(new[] { .1f, .2f, .3f }, monitor.Samples);
    }

    [Fact]
    public async Task StopDuringDeviceOpenPreventsAnyLateStart()
    {
        using var release = new ManualResetEventSlim(false);
        var entered = Signal(); var started = Signal();
        await using var audio = new StudioAudio("out", "phones", id =>
        {
            entered.TrySetResult();
            release.Wait(Limit);
            return main.Open(id, "CABLE Input");
        });
        var canceled = audio.PlayAsync("now", false, true, _ => Pcm(.9f), () => started.TrySetResult(), default);
        await entered.Task.WaitAsync(Limit);
        audio.Stop();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled.WaitAsync(Limit));
        release.Set();
        await Send(audio, .1f).WaitAsync(Limit);
        Assert.False(started.Task.IsCompleted);
        Assert.Equal(new[] { .1f }, main.Samples);
    }

    [Fact]
    public async Task RejectsInvalidPcmAndAllowsNextSerialSend()
    {
        await using var audio = Create();
        var invalid = Send(audio, float.NaN, "serial");
        var next = Send(audio, .1f, "serial");
        await Assert.ThrowsAsync<InvalidDataException>(() => invalid.WaitAsync(Limit));
        await next.WaitAsync(Limit);
        Assert.Equal(new[] { .1f }, main.Samples);
    }

    [Fact]
    public async Task RapidReplacementOfFiveHundredPendingRequestsPlaysOnlyTheLast()
    {
        await using var audio = Create();
        var release = Signal();
        var old = Enumerable.Range(0, 500).Select(_ => Send(audio, .1f, wait: release.Task)).ToArray();
        var last = Send(audio, .2f);
        release.SetResult();
        await last.WaitAsync(Limit);
        Assert.All(old, task => Assert.True(task.IsCanceled));
        Assert.Equal(new[] { .2f }, main.Samples);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StaleIdleConnectionReopensSameEndpointBeforeFirstFrame(bool refresh)
    {
        var attempts = new ConcurrentQueue<string>();
        var replacement = new Sink();
        await using var audio = new StudioAudio("out", "phones", id =>
        {
            attempts.Enqueue(id);
            return (attempts.Count == 1 ? main : replacement).Open(id, "CABLE Input");
        });
        await audio.WarmAsync(default);
        main.OnBegin = () => throw new IOException("Stale audio session after resume");
        if (refresh)
        {
            await audio.WarmAsync(default);
            Assert.Equal(2, attempts.Count);
        }
        await Send(audio, .1f).WaitAsync(Limit);
        Assert.Equal(new[] { "out", "out" }, attempts);
        Assert.Empty(main.Samples);
        Assert.Equal(new[] { .1f }, replacement.Samples);
    }

    [Fact]
    public async Task RefreshCannotResetAnActiveSend()
    {
        await using var audio = Create();
        main.Drain = Signal();
        var sends = 0;
        main.OnBegin = () => Interlocked.Increment(ref sends);
        var active = Send(audio, .2f);
        await main.Written.Task.WaitAsync(Limit);
        await audio.WarmAsync(default).WaitAsync(Limit);
        main.Drain.SetResult();
        await active.WaitAsync(Limit);
        Assert.Equal(1, sends);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidRouteDoesNotStartPaidSynthesis(bool preview)
    {
        var entered = Signal();
        await using var audio = new StudioAudio("out", "phones", id =>
            preview ? monitor.Open(id, "CABLE Input") : main.Open("wrong", "Speakers"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Send(audio, .1f, preview: preview, entered: entered));
        Assert.False(entered.Task.IsCompleted);
    }

    [Fact]
    public async Task DeviceErrorDuringStopDoesNotStrandWorkOrPreventRecovery()
    {
        var replacement = new Sink();
        var opens = 0;
        await using var audio = new StudioAudio("out", "phones", id =>
            (Interlocked.Increment(ref opens) == 1 ? main : replacement).Open(id, "CABLE Input"));
        main.OnStop = () => throw new IOException("disconnected");
        main.Drain = Signal();
        var active = Send(audio, .1f);
        await main.Written.Task.WaitAsync(Limit);
        audio.Stop();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => active.WaitAsync(Limit));
        await Send(audio, .2f).WaitAsync(Limit);
        Assert.Equal(new[] { .2f }, replacement.Samples);
    }

    [Fact]
    public async Task LongCacheEntryStreamsInOrderAndStartsOnceEvenWhenMonitorStalls()
    {
        await using var audio = Create();
        audio.Volume(1, 1, true);
        monitor.Block = true;
        var samples = Enumerable.Range(0, 2400 * 80).Select(i => (i % 125) / 125f).ToArray();
        async IAsyncEnumerable<float[]> Source()
        {
            await Task.Yield();
            yield return [];
            yield return samples;
        }
        var starts = 0;
        await audio.PlayAsync("now", false, true, _ => Source(),
            () => Interlocked.Increment(ref starts), default).WaitAsync(Limit);
        Assert.Equal(1, starts);
        Assert.Equal(samples, main.Samples);
        Assert.Empty(monitor.Samples);
    }

    private sealed class Sink : IAudioSink
    {
        private long current;
        public bool Block, Fail, Cached, Stopped;
        public double Gain;
        public TaskCompletionSource? Drain;
        public Action? OnBegin, OnStop;
        public TaskCompletionSource Written = Signal();
        public readonly ConcurrentQueue<float> Samples = new();
        public StudioAudio.Connection Open(string id, string name) => new(new(id, name, 48000, 2), this, gain => Gain = gain);
        public void Begin(long generation, AudioFormat format, bool cached)
        {
            OnBegin?.Invoke();
            Assert.Equal(new(24000), format);
            current = generation;
            Cached = cached;
        }
        public async ValueTask WriteAsync(long generation, ReadOnlyMemory<float> samples, CancellationToken token)
        {
            if (Fail) throw new IOException("device disconnected");
            if (Block) { Written.TrySetResult(); await Task.Delay(Timeout.Infinite, token); }
            token.ThrowIfCancellationRequested();
            if (generation == current) foreach (var sample in samples.ToArray()) Samples.Enqueue(sample);
            Written.TrySetResult();
        }
        public Task CompleteAsync(long generation, CancellationToken token) => Drain?.Task.WaitAsync(token) ?? Task.CompletedTask;
        public void Stop(long generation) { OnStop?.Invoke(); current = generation; Stopped = true; }
        public void Dispose() { }
    }
}
