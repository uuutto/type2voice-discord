using Type2Voice.Windows;

namespace Type2Voice.Tests;

public sealed class LocalVoiceTests
{
    private static LocalVoice MissingInstallation() =>
        new(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString()), "missing.py", "cpu", 0);

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("voice-studio")]
    public void UnconfiguredStudioDoesNotResolvePythonFromTheWorkingDirectory(string folder)
    {
        var error = Assert.Throws<ArgumentException>(() => new LocalVoice(folder, "worker.py", "auto", 10));
        Assert.Contains("本地模型", error.Message);
    }

    [Fact]
    public async Task AlreadyCanceledRequestsNeverTryToLoadPython()
    {
        await using var voice = MissingInstallation();
        var canceled = new CancellationToken(true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => voice.WarmAsync(canceled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => voice.GenerateAsync("收到", "自动", 1, false, canceled));
        Assert.Equal("未加载", voice.Status);
    }

    [Fact]
    public async Task MissingInstallationCannotReportReadyAndDisposalPreventsRestart()
    {
        var voice = MissingInstallation();
        await Assert.ThrowsAsync<FileNotFoundException>(() => voice.WarmAsync(default));
        Assert.Contains("失败", voice.Status);
        await voice.DisposeAsync();
        await voice.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => voice.WarmAsync(default));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \t\r\n")]
    public async Task EmptyInputDoesNotStartModel(string text)
    {
        await using var voice = MissingInstallation();
        await Assert.ThrowsAsync<ArgumentException>(() => voice.GenerateAsync(text, "日常", 1, false, default));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(0.0)]
    [InlineData(2.1)]
    public async Task InvalidSpeedIsRejectedBeforeLaunchingPython(double speed)
    {
        await using var voice = MissingInstallation();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => voice.GenerateAsync("收到", "自动", speed, false, default));
    }

    [Theory]
    [InlineData("gpu", 1)]
    [InlineData("auto", -1)]
    [InlineData("cpu", int.MaxValue)]
    public void InvalidDeviceOrUnsupportedTimerCannotStartAWorker(string device, int idle)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new LocalVoice(".", "missing.py", device, idle));
    }

    // Opt-in because this runs the real 5 GB model. No audio devices or credentials are used.
    private sealed class InstalledModelAttribute : FactAttribute
    {
        public InstalledModelAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("TYPE2VOICE_TEST_STUDIO")))
                Skip = "Set TYPE2VOICE_TEST_STUDIO to the local voice-studio folder to run real inference.";
        }
    }

    [InstalledModel]
    public async Task RealWorkerDiscardsInterruptedAudioAndCanSynthesizeAgain()
    {
        var root = Environment.GetEnvironmentVariable("TYPE2VOICE_TEST_STUDIO")!;
        var worker = Path.GetFullPath("../../../../../src/Type2Voice.Studio/local/voxcpm_worker.py", AppContext.BaseDirectory);
        await using var voice = new LocalVoice(root, worker, "auto", 0);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        await voice.WarmAsync(deadline.Token);
        var ready = voice.Status;
        Assert.Contains("就绪", ready);
        var first = await voice.GenerateAsync("你好呀。", "日常", 1, false, deadline.Token);
        Assert.InRange(first.Length, 2400, 24000 * 8);
        Assert.InRange(first.Max(Math.Abs), .1f, 1f);
        Assert.True(first.All(float.IsFinite));
        using var canceled = new CancellationTokenSource();
        var old = voice.GenerateAsync("这一条合成应该被下一条完全打断。", "认真", 1, true, canceled.Token);
        canceled.CancelAfter(150);
        var next = voice.GenerateAsync("你好呀。", "日常", 1.4, false, deadline.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => old.WaitAsync(TimeSpan.FromSeconds(4)));
        var faster = await next;
        Assert.InRange((double)faster.Length / first.Length, .60, .85);
        Assert.Equal(ready, voice.Status);
        var whisper = await voice.GenerateAsync("晚安。", "耳语", 1, true, deadline.Token);
        Assert.InRange(whisper.Length, 2400, 24000 * 8);
        var pending = voice.GenerateAsync("这一句在关闭时需要丢弃。", "温柔", 1, true, deadline.Token);
        await voice.DisposeAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }
}
