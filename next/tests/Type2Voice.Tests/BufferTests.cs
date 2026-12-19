using Type2Voice.Core;

namespace Type2Voice.Tests;

public sealed class BufferTests
{
    [Fact]
    public async Task StopClearsAudioAndRejectsLateWriter()
    {
        var buffer = new GenerationAudioBuffer(8, prebufferSamples: 2);
        buffer.Begin(1, cached: false);
        await buffer.WriteAsync(1, new float[] { .1f, .2f }, default);
        buffer.Stop(2);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await buffer.WriteAsync(1, new float[] { .9f }, default));
        var output = new float[4]; buffer.Read(output);
        Assert.Equal(new float[4], output);
        buffer.Begin(3, cached: true);
        await buffer.WriteAsync(3, new float[] { .3f }, default);
        buffer.Read(output);
        Assert.Equal(new float[] { .3f, 0, 0, 0 }, output);
    }

    [Fact]
    public async Task NetworkPrebufferDoesNotDropShortFinalAudio()
    {
        var buffer = new GenerationAudioBuffer(8, 4); buffer.Begin(1, false);
        await buffer.WriteAsync(1, new float[] { .1f, .2f }, default);
        var output = new float[2]; buffer.Read(output); Assert.Equal(new float[2], output);
        buffer.Finish(1); buffer.Read(output);
        Assert.Equal(new float[] { .1f, .2f }, output);
        Assert.True(buffer.IsDrained(1));
    }

    [Fact]
    public async Task FullBufferAppliesCancellableBackpressure()
    {
        var buffer = new GenerationAudioBuffer(2, 0); buffer.Begin(1, true);
        await buffer.WriteAsync(1, new float[] { 1, 2 }, default);
        using var cts = new CancellationTokenSource();
        var pending = buffer.WriteAsync(1, new float[] { 3 }, cts.Token).AsTask();
        Assert.False(pending.IsCompleted); cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public async Task HealthyLongWriteIsNotLimitedByTotalDuration()
    {
        var buffer = new GenerationAudioBuffer(2, 0, TimeSpan.FromMilliseconds(200)); buffer.Begin(1, true);
        var writing = buffer.WriteAsync(1, Enumerable.Repeat(.5f, 20).ToArray(), default).AsTask();
        var received = new List<float>(); var output = new float[1];
        while (!writing.IsCompleted)
        {
            buffer.Read(output); if (output[0] != 0) received.Add(output[0]);
            await Task.Delay(30);
        }
        await writing;
        buffer.Finish(1);
        while (!buffer.IsDrained(1)) { buffer.Read(output); if (output[0] != 0) received.Add(output[0]); }
        Assert.Equal(20, received.Count);
    }

    [Fact]
    public async Task MissingConsumerFailsAfterNoProgressDeadline()
    {
        var buffer = new GenerationAudioBuffer(2, 0, TimeSpan.FromMilliseconds(100)); buffer.Begin(1, true);
        var writing = buffer.WriteAsync(1, new float[3], default).AsTask();
        Assert.Same(writing, await Task.WhenAny(writing, Task.Delay(1000)));
        await Assert.ThrowsAsync<TimeoutException>(() => writing);
    }
}
