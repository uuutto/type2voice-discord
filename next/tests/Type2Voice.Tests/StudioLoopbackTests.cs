using System.Diagnostics;
using Type2Voice.Windows;
using Xunit.Abstractions;

namespace Type2Voice.Tests;

public sealed class StudioLoopbackTests(ITestOutputHelper output)
{
    private sealed class CableAttribute : FactAttribute
    {
        public CableAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("TYPE2VOICE_TEST_CABLE")))
                Skip = "Set TYPE2VOICE_TEST_CABLE to the virtual render device for real Studio playback.";
        }
    }

    [Cable]
    public async Task CachedSamplesReachVirtualCableAndStaySilentAfterStop()
    {
        var device = AudioDevices.Select(AudioDevices.List(), Environment.GetEnvironmentVariable("TYPE2VOICE_TEST_CABLE")!);
        Assert.Contains("CABLE", device.Name, StringComparison.OrdinalIgnoreCase);
        await using var audio = new StudioAudio(device.Id, "");
        await audio.WarmAsync(default);
        using var listener = new LoopbackMonitor(device.Id);
        var samples = Enumerable.Range(0, 48000).Select(i => .035f * MathF.Sin(2 * MathF.PI * i / 60)).ToArray();
        async IAsyncEnumerable<float[]> Source([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
        {
            await Task.Yield();
            token.ThrowIfCancellationRequested();
            yield return samples;
        }
        var latency = new List<double>();
        var tails = new List<double>();
        await Task.Delay(300);
        for (int i = 0; i < 20; i++)
        {
            listener.Reset();
            var start = Stopwatch.GetTimestamp();
            var play = audio.PlayAsync("now", false, true, Source, () => { }, default);
            var first = await listener.WaitFirstAsync(TimeSpan.FromSeconds(2));
            latency.Add(Stopwatch.GetElapsedTime(start, first).TotalMilliseconds);
            var stop = Stopwatch.GetTimestamp();
            audio.Stop();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => play.WaitAsync(TimeSpan.FromSeconds(2)));
            await Task.Delay(180);
            var last = listener.LastNonSilent;
            tails.Add(Math.Max(0, Stopwatch.GetElapsedTime(stop, last).TotalMilliseconds));
            await Task.Delay(80);
            Assert.Equal(last, listener.LastNonSilent);
        }
        var sorted = latency.Order().ToArray();
        output.WriteLine($"Studio WASAPI 20 trials, median={sorted[9]:F1} ms, p95={sorted[18]:F1} ms, max={sorted[19]:F1} ms, worst stop tail={tails.Max():F1} ms");
        Assert.True(tails.Max() < 150);
    }
}
