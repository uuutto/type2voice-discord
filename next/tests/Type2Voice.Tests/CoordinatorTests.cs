using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Type2Voice.Core;

namespace Type2Voice.Tests;

public sealed class CoordinatorTests : IDisposable
{
    private readonly string path = Path.Combine(Path.GetTempPath(), "t2v-coordinator-" + Guid.NewGuid());
    [Fact]
    public async Task ProgressReflectsStreamingThenCompletion()
    {
        var stages = new List<SpeechStage>();
        await using var coordinator = new SpeechCoordinator(new GateProvider(), new RecordingSink(), new PhraseCache(path));
        await coordinator.SpeakAsync(new("new", "v"), progress: new InlineProgress<SpeechStage>(stages.Add));
        Assert.Equal(new[] { SpeechStage.Preparing, SpeechStage.Synthesizing, SpeechStage.Playing, SpeechStage.Completed }, stages);
    }

    [Fact]
    public async Task AudioReachesSinkBeforeSynthesisCompletes()
    {
        var provider = new GateProvider(); var sink = new RecordingSink();
        await using var coordinator = new SpeechCoordinator(provider, sink, new PhraseCache(path));
        var speech = coordinator.SpeakAsync(new("old", "v"));
        await sink.Written.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(speech.IsCompleted);
        provider.Release.TrySetResult();
        var result = await speech;
        Assert.Equal(2, result.Samples);
        Assert.False(result.CacheHit);
    }

    [Fact]
    public async Task LateOldFramesNeverReachOutputOrCache()
    {
        var provider = new GateProvider(); var sink = new RecordingSink(); var cache = new PhraseCache(path);
        await using var coordinator = new SpeechCoordinator(provider, sink, cache);
        var old = coordinator.SpeakAsync(new("old", "v"));
        await sink.Written.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var current = await coordinator.SpeakAsync(new("new", "v"));
        provider.Release.TrySetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => old);
        Assert.Equal(new float[] { .1f, .2f }, sink.Samples.ToArray());
        Assert.Null(await cache.TryReadAsync(new("old", "v"), default));
        Assert.Equal(1, current.Samples);
    }

    [Fact]
    public async Task StopDoesNotWaitForBlockedAudioWrite()
    {
        var sink = new RecordingSink { BlockWrites = true };
        await using var coordinator = new SpeechCoordinator(new GateProvider(), sink, new PhraseCache(path));
        var speech = coordinator.SpeakAsync(new("new", "v"));
        await sink.Written.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await Task.Run(coordinator.Stop).WaitAsync(TimeSpan.FromMilliseconds(500));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => speech.WaitAsync(TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public async Task PreparedPhrasePlaysWithNoProviderAndRetainsRequestSettings()
    {
        var cache = new PhraseCache(path); var request = new SpeechRequest("new", "v");
        await using (var prep = new SpeechCoordinator(new GateProvider(), new RecordingSink(), cache))
            await prep.PrepareAsync(request);
        var sink = new RecordingSink();
        await using var replay = new SpeechCoordinator(new FailingProvider(), sink, new PhraseCache(path));
        var result = await replay.SpeakAsync(request);
        Assert.True(result.CacheHit);
        Assert.Equal(new float[] { .2f }, sink.Samples.ToArray());
        Assert.True(sink.Cached);
    }

    [Fact]
    public async Task FailureAfterFirstChunkNeverCreatesCacheEntry()
    {
        var request = new SpeechRequest("partial", "v"); var cache = new PhraseCache(path);
        await using var coordinator = new SpeechCoordinator(new FailingProvider(), new RecordingSink(), cache);
        await Assert.ThrowsAsync<InvalidDataException>(() => coordinator.SpeakAsync(request));
        Assert.Null(await cache.TryReadAsync(request, default));
    }

    [Fact]
    public async Task FiveHundredRapidReplacementsFinishWithoutHanging()
    {
        await using var coordinator = new SpeechCoordinator(new GateProvider(), new RecordingSink(), new PhraseCache(path));
        var tasks = Enumerable.Range(0, 500).Select(i => coordinator.SpeakAsync(new("new" + i, "v"))).ToArray();
        var last = await tasks[^1].WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, last.Samples);
        foreach (var task in tasks)
        {
            try { await task.WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (OperationCanceledException) { }
        }
    }

    public void Dispose() { if (Directory.Exists(path)) Directory.Delete(path, true); }
}

internal sealed class InlineProgress<T>(Action<T> action) : IProgress<T> { public void Report(T value) => action(value); }

internal sealed class GateProvider : ITtsProvider
{
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public async IAsyncEnumerable<PcmChunk> SynthesizeAsync(SpeechRequest request, [EnumeratorCancellation] CancellationToken token)
    {
        if (request.Text == "old")
        {
            yield return new(new float[] { .1f }, new(24000));
            // Deliberately simulate an upstream dependency that ignores cancellation.
            await Release.Task.WaitAsync(TimeSpan.FromSeconds(4));
            yield return new(new float[] { .9f }, new(24000));
        }
        else yield return new(new float[] { .2f }, new(24000));
    }
}

internal sealed class FailingProvider : ITtsProvider
{
    public async IAsyncEnumerable<PcmChunk> SynthesizeAsync(SpeechRequest request, [EnumeratorCancellation] CancellationToken token)
    {
        yield return new(new float[] { .5f }, new(24000));
        await Task.Yield(); throw new InvalidDataException("upstream truncated");
    }
}

internal sealed class RecordingSink : IAudioSink
{
    private long generation;
    public ConcurrentQueue<float> Samples { get; } = new();
    public TaskCompletionSource Written { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public bool BlockWrites { get; init; }
    public bool Cached { get; private set; }
    public void Begin(long id, AudioFormat format, bool cached) { generation = id; Cached = cached; }
    public async ValueTask WriteAsync(long id, ReadOnlyMemory<float> samples, CancellationToken token)
    {
        Written.TrySetResult();
        if (BlockWrites) await Task.Delay(Timeout.Infinite, token);
        token.ThrowIfCancellationRequested();
        if (id == generation) foreach (var sample in samples.ToArray()) Samples.Enqueue(sample);
    }
    public Task CompleteAsync(long id, CancellationToken token) { token.ThrowIfCancellationRequested(); return Task.CompletedTask; }
    public void Stop(long id) => generation = id;
    public void Dispose() { }
}
