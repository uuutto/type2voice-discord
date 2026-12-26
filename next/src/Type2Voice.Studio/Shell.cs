using System.Diagnostics;
using System.Windows.Interop;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Forms = System.Windows.Forms;
using W = System.Windows;

namespace Type2Voice.Studio;

internal sealed partial class Shell : W.Window
{
    private const string Home = "https://type2voice.invalid/index.html";
    private readonly WebView2 web = new();
    private readonly Forms.NotifyIcon tray;
    private readonly string root;
    private readonly DispatcherTimer pulse = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer writer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private readonly JsonSerializerOptions json = new(JsonSerializerDefaults.Web);
    private StudioStore? store;
    private SpeechEngine? speech;
    private StudioAudio? audio;
    private string? pending;
    private Task writes = Task.CompletedTask;
    private bool quitting, mini, initializing, restoring, closeTray = true;
    private double w = 882, h = 780;
    private string modelStatus = "", output = "", phones = "", studioRoot = "";
    private (string Id, string Status) v5State;
    private bool ready;
    private JsonObject? state;
    private string Position => Path.Combine(root, "position.json");
    private string StudioFile => Path.Combine(root, "voice-studio.txt");
    private string Active => Path.Combine(root, "active.txt");
    public Shell(string path)
    {
        root = path; Title = "Type2Voice 2.1 · 文字转语音";
        var ico = Path.Combine(AppContext.BaseDirectory, "studio.ico");
        Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri(ico));
        Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(25, 26, 34));
        WindowStyle = W.WindowStyle.None;
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, GlassFrameThickness = new W.Thickness(0), ResizeBorderThickness = new W.Thickness(5), CornerRadius = new W.CornerRadius(12) });
        WindowStartupLocation = W.WindowStartupLocation.CenterScreen;
        if (File.Exists(Position))
        {
            try
            {
                var p = JsonNode.Parse(File.ReadAllText(Position))!;
                w = p.D("w", w); h = p.D("h", h);
                double x = p.D("x"), y = p.D("y");
                var area = W.SystemParameters.WorkArea;
                if (area.Contains(x + 20, y + 20)) { WindowStartupLocation = W.WindowStartupLocation.Manual; Left = x; Top = y; }
            }
            catch (Exception e) when (e is IOException or JsonException or InvalidOperationException) { }
        }
        SizeMode(false);
        web.DefaultBackgroundColor = System.Drawing.Color.FromArgb(25, 26, 34);
        // Keep the native child uncreated until the initial layout has completed.
        var host = new System.Windows.Controls.Grid();
        host.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = "Type2Voice  2.1\n正在加载音色和本地资料…",
            Foreground = System.Windows.Media.Brushes.Lavender,
            VerticalAlignment = W.VerticalAlignment.Center,
            HorizontalAlignment = W.HorizontalAlignment.Center,
            TextAlignment = W.TextAlignment.Center,
            LineHeight = 28,
            FontSize = 16
        });
        Content = host;
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("显示 Type2Voice", null, (_, _) => Dispatcher.BeginInvoke(Reveal));
        menu.Items.Add("停止播报", null, (_, _) => Dispatcher.BeginInvoke(() => { speech?.Stop(); Post(new { type = "stopped" }); }));
        menu.Items.Add("退出", null, (_, _) => Dispatcher.BeginInvoke(Exit));
        tray = new Forms.NotifyIcon { Text = "Type2Voice 2.1", Icon = new System.Drawing.Icon(ico), Visible = true, ContextMenuStrip = menu };
        tray.DoubleClick += (_, _) => Dispatcher.BeginInvoke(Reveal);
        StateChanged += (_, _) => { if (WindowState == W.WindowState.Minimized) Hide(); };
        Closing += (_, e) => { if (!quitting) { e.Cancel = true; if (closeTray) Hide(); else Exit(); } };
        Loaded += async (_, _) => await Init();
        writer.Tick += (_, _) => Flush();
        pulse.Tick += (_, _) =>
        {
            if (speech != null && v5State != (speech.V5.LoadedId, speech.V5.Status))
            {
                v5State = (speech.V5.LoadedId, speech.V5.Status);
                Post(new { type = "v5Status", id = v5State.Id, status = v5State.Status });
            }
            if (speech == null || modelStatus == speech.Status) return;
            modelStatus = speech.Status; Post(new { type = "model", value = modelStatus });
        };
    }
    private void SizeMode(bool small)
    {
        if (!mini && small && ActualWidth > 400) { w = ActualWidth; if (ActualHeight >= 510) h = ActualHeight; }
        mini = small;
        MinWidth = mini ? 400 : 570; MinHeight = mini ? 184 : 510;
        var a = W.SystemParameters.WorkArea;
        Width = Math.Clamp(mini ? 532 : w, MinWidth, Math.Max(MinWidth, a.Width));
        Height = Math.Clamp(mini ? 258 : h, MinHeight, Math.Max(MinHeight, a.Height));
        if (IsLoaded && a.Contains(Left + 12, Top + 12))
        {
            Left = Math.Min(Left, a.Right - Width); Top = Math.Min(Top, a.Bottom - Height);
        }
    }
    public void Reveal()
    {
        if (quitting) return;
        Show(); WindowState = W.WindowState.Normal; Activate(); web.Focus(); Post(new { type = "focus" });
    }
    private async Task Init()
    {
        if (initializing) return; initializing = true;
        try
        {
            var environment = CoreWebView2Environment.CreateAsync(null, Path.Combine(root, "webview"));
            await InitializeLibrary();
            var env = await environment;
            Content = web;
            UpdateLayout();
            await web.EnsureCoreWebView2Async(env);
            var browser = web.CoreWebView2;
            browser.Settings.AreDevToolsEnabled = false;
            browser.Settings.AreDefaultContextMenusEnabled = false;
            browser.Settings.IsZoomControlEnabled = false;
            browser.Settings.AreBrowserAcceleratorKeysEnabled = false;
            browser.Settings.AreHostObjectsAllowed = false;
            browser.Settings.IsPasswordAutosaveEnabled = false;
            browser.Settings.IsGeneralAutofillEnabled = false;
            browser.Settings.IsStatusBarEnabled = false;
            browser.Settings.IsNonClientRegionSupportEnabled = true;
            browser.NewWindowRequested += (_, e) => e.Handled = true;
            browser.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            browser.NavigationStarting += (_, e) => { if (e.Uri != Home) e.Cancel = true; };
            browser.WebMessageReceived += (_, e) =>
            {
                if (e.Source != Home || quitting) return;
                var data = e.WebMessageAsJson;
                Dispatcher.InvokeAsync(() => Receive(data));
            };
            browser.ProcessFailed += (_, e) =>
            {
                speech?.Stop();
                if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited) { ready = false; browser.Reload(); }
            };
            browser.SetVirtualHostNameToFolderMapping("type2voice.invalid", Path.Combine(AppContext.BaseDirectory, "ui"), CoreWebView2HostResourceAccessKind.Deny);
            browser.Navigate(Home);
            pulse.Start();
        }
        catch (Exception e)
        {
            W.MessageBox.Show(this, "初始化失败。请检查 WebView2 运行时、数据目录和音频设置。\n" + e.Message, "Type2Voice");
            Exit();
        }
    }
    private async Task InitializeLibrary()
    {
        string slot = File.Exists(Active) ? File.ReadAllText(Active).Trim() : "library";
        if (slot != "library" && !Guid.TryParseExact(slot, "N", out _)) throw new InvalidDataException("存储位置无效。");
        store = new StudioStore(Path.Combine(root, slot));
        var saved = store.ReadState();
        if (saved == null)
        {
            string legacy = Path.Combine(AppContext.BaseDirectory, "..", "user-data");
            if (!Directory.Exists(legacy)) legacy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Type2Voice");
            var old = await new SettingsStore(Path.Combine(legacy, "Desktop")).LoadAsync();
            state = StudioProfile.Migrate(old.Settings);
            store.SaveState(state.ToJsonString());
            if (Directory.Exists(Path.Combine(legacy, "cache-v1")) && !Directory.Exists(Path.Combine(root, "cache-v1")))
            {
                var target = Directory.CreateDirectory(Path.Combine(root, "cache-v1"));
                await Task.Run(() =>
                {
                    foreach (var f in Directory.EnumerateFiles(Path.Combine(legacy, "cache-v1"), "*.pcmcache"))
                        try { File.Copy(f, Path.Combine(target.FullName, Path.GetFileName(f))); } catch (IOException) { }
                });
            }
        }
        else state = JsonNode.Parse(saved)!.AsObject();
        if (state["schema"]?.GetValue<int>() != 2) throw new InvalidDataException("不兼容的数据版本。");
        studioRoot = File.Exists(StudioFile) ? File.ReadAllText(StudioFile).Trim() : "";
        var config = state["config"]!;
        var devices = await Task.Run(Devices);
        output = config.S("output");
        if (!output.StartsWith('{'))
        {
            try { output = AudioDevices.Select(devices, output).Id; } catch (InvalidOperationException) { output = ""; }
        }
        phones = config.S("phones");
        if (phones == "" && !config.B("phonesSelected")) phones = DefaultPhones(devices, output);
        config["output"] = output; config["phones"] = phones;
        config["startup"] = IsStartup();
        audio = new StudioAudio(output, phones);
        speech = new SpeechEngine(root, store, audio, Post);
        _ = Warm();
    }
    private static IReadOnlyList<OutputDevice> Devices()
    {
        try { return AudioDevices.Choices(); } catch { return []; }
    }
    private static string DefaultPhones(IReadOnlyList<OutputDevice> devices, string exclude)
    {
        static bool Allowed(string n) => !n.Contains("cable", StringComparison.OrdinalIgnoreCase) && !n.Contains("virtual", StringComparison.OrdinalIgnoreCase) && !n.Contains("虚拟");
        var list = devices.Where(d => d.Id != exclude && Allowed(d.Name)).ToList();
        try
        {
            using var en = new NAudio.CoreAudioApi.MMDeviceEnumerator();
            using var d = en.GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.Role.Multimedia);
            if (list.Any(x => x.Id == d.ID)) return d.ID;
        }
        catch (System.Runtime.InteropServices.COMException) { }
        return list.FirstOrDefault(x => x.Name.Contains("耳机") || x.Name.Contains("Head", StringComparison.OrdinalIgnoreCase))?.Id ?? "";
    }
    private async Task Warm()
    {
        try { await audio!.WarmAsync(CancellationToken.None); Post(new { type = "output", ok = true }); }
        catch (Exception) { Post(new { type = "output", ok = false }); }
    }
    private void Post(object msg)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => Post(msg)); return; }
        if (quitting || !ready) return;
        try { web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(msg, json)); } catch (InvalidOperationException) { }
    }
    private void Flush()
    {
        writer.Stop(); var text = pending; pending = null;
        if (text == null || store == null) return;
        var db = store;
        writes = writes.ContinueWith(_ =>
        {
            try { db.SaveState(text); } catch (Exception ex) { Post(new { type = "error", error = "保存失败 · " + Errors.Explain(ex) }); }
        }, TaskScheduler.Default);
    }
    private async void Exit()
    {
        if (quitting || restoring) return;
        quitting = true; tray.Visible = false; pulse.Stop(); writer.Stop(); Hide();
        try
        {
            if (speech != null) await speech.DisposeAsync();
            Flush(); await writes;
            if (store != null)
            {
                var saved = store.ReadState();
                if (saved != null) store.Collect(StudioProfile.Retained(saved));
                store.Dispose();
            }
            File.WriteAllText(Position, JsonSerializer.Serialize(new { x = Left, y = Top, w = mini ? w : ActualWidth, h = mini || ActualHeight < 510 ? h : ActualHeight }));
        }
        catch (Exception e) { W.MessageBox.Show("保存或退出时出现问题\n" + e.Message); }
        tray.ContextMenuStrip?.Dispose(); tray.Dispose(); web.Dispose(); W.Application.Current.Shutdown();
    }
}
