using System.Collections.ObjectModel;
using Type2Voice.Core;

namespace Type2Voice.Presentation;

public sealed class DesktopViewModel : ObservableObject, IAsyncDisposable
{
    private readonly IDesktopSpeechSession session;
    private readonly Action<Action> dispatch;
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? preparation;
    private DesktopSettings settings;
    private long operation, cacheRevision, configurationRevision;
    private bool applying, disposed, ready, speaking, preparing, error;
    private string text = "", status = "正在初始化", detail = "正在连接音频设备", latency = "—", cacheStatus = "常用短语可提前准备，点击即播。";
    private VoicePreset? selectedVoice;
    private double speed, volume;
    public event Action? SettingsChanged;
    public ObservableCollection<VoicePreset> Voices { get; } = [];
    public ObservableCollection<PhraseItem> Phrases { get; } = [];
    public RelayCommand SpeakCommand { get; }
    public RelayCommand StopCommand { get; }
    public RelayCommand PrepareCommand { get; }
    public RelayCommand SpeakPhraseCommand { get; }
    public string Text { get => text; set { if (Set(ref text, value)) { Notify(nameof(CharacterCount)); SpeakCommand.Refresh(); } } }
    public string CharacterCount => $"{Text.Length:N0} / 10,000";
    public string Status { get => status; private set => Set(ref status, value); }
    public string StatusDetail { get => detail; private set => Set(ref detail, value); }
    public string Latency { get => latency; private set => Set(ref latency, value); }
    public string CacheStatus { get => cacheStatus; private set => Set(ref cacheStatus, value); }
    public bool HasError { get => error; private set => Set(ref error, value); }
    public bool IsSpeaking { get => speaking; private set => Set(ref speaking, value); }
    public bool IsPreparing { get => preparing; private set { if (Set(ref preparing, value)) PrepareCommand.Refresh(); } }
    public bool IsReady { get => ready; private set { if (Set(ref ready, value)) { SpeakCommand.Refresh(); SpeakPhraseCommand.Refresh(); PrepareCommand.Refresh(); } } }
    public string OutputName => session.OutputName;
    public string ServiceName => settings.Provider == "Doubao" ? "豆包语音 2.0" : "MiniMax";
    private OutputLanguageOption selectedLanguage = OutputLanguages.All[0];
    public IReadOnlyList<OutputLanguageOption> Languages => OutputLanguages.All;
    public OutputLanguageOption SelectedLanguage
    {
        get => selectedLanguage;
        set
        {
            if (value == null || !Languages.Contains(value)) return;
            if (Set(ref selectedLanguage, value)) ParametersChanged();
        }
    }
    public VoicePreset? SelectedVoice
    {
        get => selectedVoice;
        set { if (Set(ref selectedVoice, value) && value != null) ParametersChanged(); }
    }
    public double Speed
    {
        get => speed;
        set { var valid = Math.Round(Math.Clamp(value, .5, 2), 1); if (Set(ref speed, valid)) { Notify(nameof(SpeedLabel)); ParametersChanged(); } }
    }
    public string SpeedLabel => $"{Speed:0.0}×";
    public double Volume
    {
        get => volume;
        set { var valid = Math.Clamp(value, 0, 1.5); if (Set(ref volume, valid)) { session.SetVolume(valid); Notify(nameof(VolumeLabel)); Changed(); } }
    }
    public string VolumeLabel => $"{Volume:P0}";
    public DesktopSettings CurrentSettings => settings.Provider == "Doubao"
        ? settings with { DoubaoVoiceId = SelectedVoice?.Id ?? settings.DoubaoVoiceId, DoubaoVoices = Voices.ToList(), Speed = Speed, Volume = Volume, OutputLanguage = SelectedLanguage.Code }
        : settings with { VoiceId = SelectedVoice?.Id ?? settings.VoiceId, Speed = Speed, Volume = Volume, Voices = Voices.ToList(), OutputLanguage = SelectedLanguage.Code };

    public DesktopViewModel(IDesktopSpeechSession session, DesktopSettings settings, Action<Action>? dispatch = null)
    {
        this.session = session; this.settings = settings; this.dispatch = dispatch ?? (action => action());
        SpeakCommand = new(_ => _ = SpeakInputAsync(), () => IsReady && !string.IsNullOrWhiteSpace(Text));
        StopCommand = new(_ => Stop());
        PrepareCommand = new(_ => _ = PreparePhrasesAsync(), () => IsReady && !IsPreparing);
        SpeakPhraseCommand = new(value => { if (value is PhraseItem phrase) _ = SpeakTextAsync(phrase.Text); }, () => IsReady);
        LoadControls(settings);
    }
    private void LoadControls(DesktopSettings value)
    {
        applying = true; settings = value;
        Voices.Clear(); foreach (var voice in value.ActiveVoices) Voices.Add(voice);
        Phrases.Clear(); foreach (var phrase in value.Phrases) Phrases.Add(new(phrase));
        selectedVoice = Voices.First(v => v.Id == value.ActiveVoiceId); speed = value.Speed; volume = value.Volume;
        selectedLanguage = Languages.Single(x => x.Code == value.OutputLanguage);
        foreach (var name in new[] { nameof(SelectedVoice), nameof(Speed), nameof(SpeedLabel), nameof(Volume), nameof(VolumeLabel), nameof(SelectedLanguage), nameof(ServiceName) }) Notify(name);
        applying = false;
    }
    private void Changed() { if (!applying && !disposed) SettingsChanged?.Invoke(); }
    private void ParametersChanged()
    {
        if (!applying) CacheStatus = IsPreparing ? "输出参数已变化，正在准备的任务仍使用原参数。" : "输出参数已更新，短语将使用对应语言、音色和语速的缓存。";
        Changed(); _ = RefreshCacheAsync();
    }
    public Task InitializeAsync() => ApplySettingsAsync(settings);
    public async Task ApplySettingsAsync(DesktopSettings value)
    {
        var revision = ++configurationRevision;
        value.Validate(); Stop(); IsReady = false; LoadControls(value);
        CacheStatus = "常用短语可提前准备，点击即播。";
        HasError = false; Status = "正在连接"; StatusDetail = "准备音频输出设备…";
        try
        {
            await session.ConfigureAsync(value, lifetime.Token);
            if (revision != configurationRevision || disposed) return;
            session.SetVolume(Volume); IsReady = true; Status = "就绪"; StatusDetail = session.ConfigurationWarning ?? "输入文字，按 Enter 即可播报。"; Notify(nameof(OutputName));
            await RefreshCacheAsync();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (revision == configurationRevision && !disposed) { IsReady = false; ShowError("设备未就绪", ex); } }
    }
    public async Task SpeakInputAsync()
    {
        var snapshot = Text.Trim(); if (snapshot.Length == 0) return;
        Text = ""; await SpeakTextAsync(snapshot);
    }
    public async Task SpeakTextAsync(string value)
    {
        if (disposed || string.IsNullOrWhiteSpace(value)) return;
        if (!IsReady) { HasError = true; Status = "设备未就绪"; StatusDetail = "请打开设置检查输出设备，再重新连接。"; return; }
        var id = ++operation;
        IsSpeaking = true; HasError = false; Status = "准备播报"; StatusDetail = "新句将自动打断上一句。";
        var request = Request(value);
        try
        {
            var progress = new CallbackProgress<SpeechStage>(stage => dispatch(() =>
            {
                if (id != operation || disposed) return;
                Status = stage switch { SpeechStage.Preparing => "准备播报", SpeechStage.Translating => "正在翻译与合成", SpeechStage.Synthesizing => "正在合成", SpeechStage.Playing => "正在播报", _ => Status };
            }));
            var result = await session.SpeakAsync(request, progress, lifetime.Token);
            if (id != operation || disposed) return;
            IsSpeaking = false; Status = "播报完成";
            StatusDetail = result.CacheHit ? "来自本地缓存 · 无需网络" : "流式合成已完成 · 音频已交付输出设备";
            Latency = $"{result.FirstAudioMs:0} ms";
            _ = RefreshCacheAsync();
        }
        catch (OperationCanceledException) { if (id == operation && !disposed) { IsSpeaking = false; Status = "已停止"; } }
        catch (Exception ex) { if (id == operation && !disposed) { IsSpeaking = false; ShowError("播报失败", ex); } }
    }
    private SpeechRequest Request(string value) => new(value, SelectedVoice?.Id ?? settings.ActiveVoiceId, settings.ActiveModel, Speed, Language: SelectedLanguage.Code, Endpoint: settings.ActiveEndpoint,
        TranslationProfile: SelectedLanguage.Code == "Chinese" ? null : MiniMaxTextTranslator.Profile);
    public void Stop()
    {
        operation++; session.Stop(); preparation?.Cancel();
        IsSpeaking = false; HasError = false; Status = "已停止"; StatusDetail = "已取消当前播报，旧音频不会恢复。";
    }
    public async Task PreparePhrasesAsync()
    {
        if (IsPreparing || !IsReady || disposed) return;
        var requests = Phrases.Select(p => Request(p.Text)).ToList();
        ++cacheRevision;
        var source = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token); preparation = source;
        IsPreparing = true;
        try
        {
            for (var i = 0; i < requests.Count; i++)
            {
                CacheStatus = $"正在准备 {i + 1} / {requests.Count} · 未缓存内容会使用 API 额度";
                await session.PrepareAsync(requests[i], source.Token);
            }
            var current = requests.All(r => r == Request(r.Text)) && requests.Select(r => r.Text).SequenceEqual(Phrases.Select(p => p.Text));
            CacheStatus = current ? "短语已准备 · 当前语言、音色与语速可离线播放。" : "原参数的短语已准备；当前参数已变化，请重新准备。";
        }
        catch (OperationCanceledException) { CacheStatus = "已停止准备短语。"; }
        catch (Exception ex) { CacheStatus = "短语准备失败：" + FriendlyError(ex); }
        finally
        {
            if (ReferenceEquals(preparation, source)) preparation = null;
            source.Dispose(); IsPreparing = false;
            await RefreshCacheAsync();
        }
    }
    public async Task RefreshCacheAsync()
    {
        if (applying || disposed) return;
        var revision = ++cacheRevision; var items = Phrases.ToArray();
        var requests = items.Select(p => Request(p.Text)).ToArray();
        try
        {
            for (var i = 0; i < items.Length; i++)
            {
                var cached = await session.IsCachedAsync(requests[i], lifetime.Token);
                if (revision != cacheRevision || disposed) return;
                items[i].CacheLabel = cached ? "已缓存" : "待准备";
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception) { /* Readiness hints must not interrupt playback or settings. */ }
    }
    public void NotifyWarning(string message) { HasError = true; StatusDetail = message; }
    private void ShowError(string title, Exception ex) { HasError = true; Status = title; StatusDetail = FriendlyError(ex); }
    public static string FriendlyError(Exception ex) => ex switch
    {
        TranslationException => ex.Message,
        ArgumentException => ex.Message,
        InvalidDataException => "合成被拒绝或返回音频无效，请检查密钥、余额和音色 ID。",
        TimeoutException => "服务或音频设备响应超时，请检查网络与输出设备后重试。",
        IOException => "无法访问音频设备或本地文件，请检查设置后重新连接。",
        System.Net.WebSockets.WebSocketException => "语音服务连接失败，请检查网络、API Key 与服务区域。",
        System.Net.Http.HttpRequestException => "语音服务连接失败，请检查网络后重试。",
        _ => "操作未能完成，请检查设置后重试。"
    };
    public async ValueTask DisposeAsync()
    {
        if (disposed) return;
        Stop(); disposed = true; lifetime.Cancel(); await session.DisposeAsync(); lifetime.Dispose();
    }
    private sealed class CallbackProgress<T>(Action<T> action) : IProgress<T> { public void Report(T value) => action(value); }
}
