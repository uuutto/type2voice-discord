using System.Text.Json;
using Type2Voice.Core;

namespace Type2Voice.Tests;

public sealed class ProtocolTests
{
    [Fact]
    public async Task FramesAreYieldedBeforeTaskFinishedAndSampleBoundaryIsPreserved()
    {
        var connection = new ScriptedConnection(
            "{\"event\":\"connected_success\"}", "{\"event\":\"task_started\"}",
            "{\"event\":\"task_continued\",\"data\":{\"audio\":\"00\"}}",
            "{\"event\":\"task_continued\",\"data\":{\"audio\":\"8000000040\"}}",
            "{\"event\":\"task_finished\"}");
        var provider = new MiniMaxProvider(() => connection);
        await using var chunks = provider.SynthesizeAsync(new("你好", "test"), default).GetAsyncEnumerator();
        Assert.True(await chunks.MoveNextAsync());
        Assert.Equal(new float[] { -1, 0, .5f }, chunks.Current.Samples);
        Assert.Equal(24000, chunks.Current.Format.SampleRate);
        Assert.Equal(1, connection.Remaining);
        Assert.False(await chunks.MoveNextAsync());
        Assert.Equal(new[] { "task_start", "task_continue", "task_finish" }, connection.Sent.Select(x => JsonDocument.Parse(x).RootElement.GetProperty("event").GetString()));
        using var start = JsonDocument.Parse(connection.Sent[0]);
        Assert.Equal("pcm", start.RootElement.GetProperty("audio_setting").GetProperty("format").GetString());
        Assert.True(connection.Disposed);
    }

    [Theory]
    [InlineData("{\"event\":\"task_failed\",\"base_resp\":{\"status_code\":1004,\"status_msg\":\"bad key\"}}")]
    [InlineData("{\"event\":\"task_continued\",\"data\":{\"audio\":\"zz\"}}")]
    [InlineData("{\"event\":\"task_continued\",\"extra_info\":{\"audio_sample_rate\":32000},\"data\":{\"audio\":\"0000\"}}")]
    public async Task InvalidStreamFailsInsteadOfReturningSuccess(string frame)
    {
        var connection = new ScriptedConnection("{\"event\":\"connected_success\"}", "{\"event\":\"task_started\"}", frame);
        var provider = new MiniMaxProvider(() => connection);
        await Assert.ThrowsAsync<InvalidDataException>(async () => { await foreach (var _ in provider.SynthesizeAsync(new("测试", "v"), default)) { } });
        Assert.True(connection.Disposed);
    }

    [Fact]
    public async Task CancellationReachesPendingNetworkReceive()
    {
        var connection = new ScriptedConnection("{\"event\":\"connected_success\"}", "{\"event\":\"task_started\"}");
        var provider = new MiniMaxProvider(() => connection);
        using var cts = new CancellationTokenSource();
        var task = Task.Run(async () => { await foreach (var _ in provider.SynthesizeAsync(new("测试", "v"), cts.Token)) { } });
        await connection.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(2)); cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.True(connection.Disposed);
    }

    [Fact]
    public async Task TerminalMessageWithoutAudioIsFailure()
    {
        var connection = new ScriptedConnection("{\"event\":\"connected_success\"}", "{\"event\":\"task_started\"}", "{\"event\":\"task_finished\"}");
        await Assert.ThrowsAsync<InvalidDataException>(async () =>
        {
            await foreach (var _ in new MiniMaxProvider(() => connection).SynthesizeAsync(new("hi", "v"), default)) { }
        });
    }
}

internal sealed class ScriptedConnection(params string[] frames) : IMiniMaxConnection
{
    private readonly Queue<string> frames = new(frames);
    public int Remaining => frames.Count;
    public List<string> Sent { get; } = [];
    public bool Disposed { get; private set; }
    public TaskCompletionSource Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task ConnectAsync(Uri endpoint, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task SendAsync(string json, CancellationToken cancellationToken) { Sent.Add(json); return Task.CompletedTask; }
    public async Task<string> ReceiveAsync(CancellationToken cancellationToken)
    {
        if (frames.Count != 0) return frames.Dequeue();
        Waiting.TrySetResult(); await Task.Delay(Timeout.Infinite, cancellationToken); throw new InvalidOperationException();
    }
    public ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; }
}
