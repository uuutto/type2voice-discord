using Type2Voice.Core;
using Type2Voice.Presentation;

namespace Type2Voice.Tests;

public sealed class DesktopViewModelTests
{
    [Fact]
    public async Task SwitchingProviderCannotKeepPreviousCacheReadySummary()
    {
        await using var vm=new DesktopViewModel(new ControlledSession(),new()); await vm.InitializeAsync();
        await vm.PreparePhrasesAsync(); Assert.Contains("短语已准备",vm.CacheStatus);
        await vm.ApplySettingsAsync(vm.CurrentSettings with { Provider="Doubao" });
        Assert.DoesNotContain("短语已准备",vm.CacheStatus);
    }
    [Fact]
    public async Task DoubaoUsesOwnVoiceAndEndpointWithoutChangingMiniMaxProfile()
    {
        var session = new ControlledSession();
        var original = new DesktopSettings { Provider = "Doubao" };
        await using var vm = new DesktopViewModel(session, original); await vm.InitializeAsync();
        Assert.Equal(original.DoubaoVoiceId, vm.SelectedVoice!.Id);
        var speech = vm.SpeakTextAsync("收到");
        Assert.Equal(DoubaoProvider.Endpoint, session.Requests[0].Request.Endpoint);
        Assert.Equal("seed-tts-2.0", session.Requests[0].Request.Model);
        Assert.Equal(original.VoiceId, vm.CurrentSettings.VoiceId);
        Assert.Equal(original.Voices, vm.CurrentSettings.Voices);
        session.Requests[0].Completion.SetResult(new(false, 10, 10, 100)); await speech;
    }
    [Fact]
    public async Task OutputLanguagePersistsAndIsSnapshottedPerRequest()
    {
        var session = new ControlledSession(); var vm = new DesktopViewModel(session, new DesktopSettings { OutputLanguage = "Japanese" }); await vm.InitializeAsync();
        Assert.Equal("Japanese", vm.SelectedLanguage.Code);
        var speech = vm.SpeakTextAsync("收到");
        vm.SelectedLanguage = OutputLanguages.All.Single(x => x.Code == "English");
        Assert.Equal("Japanese", session.Requests.Single().Request.Language);
        Assert.Equal("English", vm.CurrentSettings.OutputLanguage);
        session.Requests[0].Completion.SetResult(new(false, 10, 10, 100)); await speech;
    }
    [Fact]
    public async Task StopCancelsPhrasePreparationWithoutLeavingBusyState()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = new ControlledSession { Prepare = async (_, token) => { started.SetResult(); await Task.Delay(Timeout.Infinite, token); } };
        await using var vm = new DesktopViewModel(session, new()); await vm.InitializeAsync();
        var preparing = vm.PreparePhrasesAsync(); await started.Task;
        Assert.True(vm.IsPreparing); vm.Stop();
        await preparing.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(vm.IsPreparing); Assert.Equal("已停止", vm.Status);
    }
    [Fact]
    public async Task StaleInitializationCannotEnableSpeechDuringNewerConfigurationOrFailure()
    {
        var configurations = new List<TaskCompletionSource>();
        var session = new ControlledSession { Configure = _ => { var task = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); configurations.Add(task); return task.Task; } };
        var vm = new DesktopViewModel(session, new());
        var first = vm.InitializeAsync(); var second = vm.ApplySettingsAsync(new DesktopSettings { DeviceId = "new device" });
        configurations[0].SetResult(); await first;
        Assert.False(vm.IsReady);
        configurations[1].SetException(new IOException("device missing")); await second;
        Assert.False(vm.IsReady); Assert.Equal("设备未就绪", vm.Status);
    }
    [Fact]
    public async Task OldCompletionAndProgressCannotReplaceNewerStatus()
    {
        var session = new ControlledSession(); var vm = new DesktopViewModel(session, new()); await vm.InitializeAsync();
        var first = vm.SpeakTextAsync("旧句"); var second = vm.SpeakTextAsync("新句");
        session.Requests[0].Completion.SetResult(new(false, 10, 100, 1000)); await first;
        session.Requests[0].Progress.Report(SpeechStage.Completed);
        Assert.True(vm.IsSpeaking);
        Assert.NotEqual("播报完成", vm.Status);
        vm.Stop(); session.Requests[1].Completion.SetResult(new(false, 10, 100, 1000)); await second;
        Assert.False(vm.IsSpeaking); Assert.Equal("已停止", vm.Status);
    }
    [Fact]
    public async Task RequestSnapshotsSpeedAndLiveVolumeDoesNotResynthesize()
    {
        var session = new ControlledSession(); var vm = new DesktopViewModel(session, new()); await vm.InitializeAsync();
        vm.Speed = 1.4; var speech = vm.SpeakTextAsync("文本");
        vm.Speed = .8; vm.Volume = .3;
        Assert.Equal(1.4, session.Requests.Single().Request.Speed);
        Assert.Equal(.3, session.Volume);
        session.Requests[0].Completion.SetResult(new(true, 10, 1, 100)); await speech;
        Assert.Equal("播报完成", vm.Status);
    }
}

internal sealed class ControlledSession : IDesktopSpeechSession
{
    public string OutputName => "Test output";
    public string? ConfigurationWarning => null;
    public sealed record Pending(SpeechRequest Request, IProgress<SpeechStage> Progress, TaskCompletionSource<SpeechResult> Completion);
    public List<Pending> Requests { get; } = [];
    public double Volume { get; private set; }
    public Func<DesktopSettings, Task>? Configure { get; init; }
    public Func<SpeechRequest, CancellationToken, Task>? Prepare { get; init; }
    public Task ConfigureAsync(DesktopSettings settings, CancellationToken token) => Configure?.Invoke(settings) ?? Task.CompletedTask;
    public Task<SpeechResult> SpeakAsync(SpeechRequest request, IProgress<SpeechStage> progress, CancellationToken token)
    {
        var completion = new TaskCompletionSource<SpeechResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        Requests.Add(new(request, progress, completion)); return completion.Task;
    }
    public Task PrepareAsync(SpeechRequest request, CancellationToken token) => Prepare?.Invoke(request, token) ?? Task.CompletedTask;
    public Task<bool> IsCachedAsync(SpeechRequest request, CancellationToken token) => Task.FromResult(false);
    public void SetVolume(double volume) => Volume = volume;
    public void Stop() { }
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
