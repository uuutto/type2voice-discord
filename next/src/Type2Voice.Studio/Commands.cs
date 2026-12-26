using Microsoft.Win32;
using W = System.Windows;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Type2Voice.Studio;

internal sealed partial class Shell
{
    private const string StartupKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static bool IsStartup()
    {
        using var key = Registry.CurrentUser.OpenSubKey(StartupKey);
        return key?.GetValue("Type2Voice 2") is string cmd && cmd.Contains(Environment.ProcessPath!, StringComparison.OrdinalIgnoreCase);
    }
    private static void AutoStart(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(StartupKey);
        if (on) key.SetValue("Type2Voice 2", "\"" + Environment.ProcessPath + "\"");
        else key.DeleteValue("Type2Voice 2", false);
    }
    private async void Receive(string data)
    {
        if (quitting || restoring || speech == null || audio == null || store == null) return;
        string ticket = "";
        try
        {
            var msg = JsonNode.Parse(data)!.AsObject();
            ticket = msg.S("ticket");
            switch (msg.S("cmd"))
            {
                case "init":
                    ready = true;
                    if (state == null) throw new InvalidOperationException("没有可读取的音色配置。");
                    var linked = state["voices"]!.AsArray()
                        .Where(v => v!.S("src") == "g" && Guid.TryParseExact(v!.S("vid"), "N", out _))
                        .Select(v => v!.S("vid")).Where(id => speech.V5.Read(id) != null).ToArray();
                    Post(new { type = "init", state, root = studioRoot, keys = CloudVoice.Available(), devices = await Task.Run(Devices), linked });
                    web.Focus();
                    _ = Warm(); break;
                case "save":
                    state = msg["state"]!.AsObject();
                    pending = state.ToJsonString();
                    if (!writer.IsEnabled) writer.Start();
                    break;
                case "window":
                    Topmost = msg.B("top");
                    Opacity = Math.Clamp(msg.D("opacity", 100) * .01, .5, 1);
                    closeTray = msg.B("tray", true);
                    if (mini != msg.B("mini")) SizeMode(msg.B("mini"));
                    break;
                case "height":
                    if (mini) Height = Math.Clamp(msg.D("height"), 184, Math.Max(184, W.SystemParameters.WorkArea.Height));
                    else
                    {
                        bool compact = msg.B("compact");
                        MinHeight = compact ? 210 : 510;
                        if (compact) Height = Math.Clamp(msg.D("height"), 210, Math.Max(230, W.SystemParameters.WorkArea.Height));
                        else if (Height < 535) Height = Math.Min(h, W.SystemParameters.WorkArea.Height);
                    }
                    break;
                case "hide": Hide(); break;
                case "close": if (closeTray) Hide(); else Exit(); break;
                case "quit": Exit(); break;
                case "startup": AutoStart(msg.B("on")); Post(new { type = "startup", on = IsStartup() }); break;
                case "volume": audio.Volume(msg.D("gain"), msg.D("listen"), msg.B("monitor")); break;
                case "devices":
                    Post(new { type = "devices", devices = await Task.Run(Devices) }); _ = Warm(); break;
                case "config":
                    output = msg.S("output"); phones = msg.S("phones");
                    audio.Configure(output, phones); _ = Warm(); break;
                case "stop": speech.Stop(ticket); break;
                case "warmPreview": await audio.PreparePreviewAsync(); break;
                case "play":
                    var record = msg["job"]!.Deserialize<Utterance>(json)!;
                    if (record.Source == "l" && record.Clip.Length == 0) speech.EnsureModel(studioRoot, msg.S("device", "auto"), (int)msg.D("idle", 10));
                    speech.Run(record);
                    break;
                case "preload":
                    var list = msg["items"]!.Deserialize<Utterance[]>(json)!;
                    await Task.Run(() => speech.Preload(list)); break;
                case "clearCache":
                    await Task.Run(speech.Clear);
                    Post(new { type = "cleared" }); break;
                case "v5Pick": PickV5File(msg.S("field")); break;
                case "v5Edit":
                    var existing = msg.S("id");
                    Post(new { type = "v5Edit", id = existing, profile = speech.V5.Read(existing), clone = msg.B("clone") }); break;
                case "v5Save":
                    var profile = msg["profile"]!.Deserialize<SovitsProfile>(json)!;
                    var v5id = msg.S("id");
                    if (v5id == "") v5id = Guid.NewGuid().ToString("N");
                    speech.V5.Save(v5id, profile);
                    if (speech.V5.LoadedId == v5id) await speech.V5.UnloadAsync();
                    Post(new { type = "v5Saved", id = v5id, name = msg.S("name") }); break;
                case "v5Forget":
                    speech.V5.Forget(msg.S("id"));
                    if (speech.V5.LoadedId == msg.S("id")) await speech.V5.UnloadAsync();
                    break;
                case "v5Warm":
                    var selected = speech.V5.Resolve(msg.S("id"));
                    await Task.Run(() => speech.V5.WarmAsync(selected, CancellationToken.None));
                    Notify("GPT-SoVITS " + speech.V5.Status); break;
                case "v5Unload":
                    await speech.V5.UnloadAsync(); break;
                case "model":
                    await speech.Model(msg.B("on"), studioRoot, msg.S("device", "auto"), (int)msg.D("idle", 10));
                    Post(new { type = "model", value = speech.Status }); break;
                case "root":
                    var browse = new Microsoft.Win32.OpenFolderDialog { Title = "选择 voice-studio 工作室目录" };
                    if (browse.ShowDialog(this) != true) break;
                    if (!File.Exists(Path.Combine(browse.FolderName, "engine", "venv", "Scripts", "python.exe")) ||
                       !File.Exists(Path.Combine(browse.FolderName, "exports", "Komichi-VoxCPM2-Share", "speak.py")))
                        throw new InvalidDataException("未找到小路工作室、Python 环境或专属模型。");
                    await speech.Model(false, studioRoot, "auto", 10);
                    studioRoot = browse.FolderName; File.WriteAllText(StudioFile, studioRoot); Post(new { type = "root", root = studioRoot }); break;
                case "credential":
                    var credential = CloudVoice.Credential(msg.S("src"));
                    if (msg.B("remove"))
                    {
                        if (!Confirm("移除 Windows 中已保存的密钥？旧版软件也会受到影响。")) break;
                        credential.Delete();
                    }
                    else credential.Save(msg.S("value").Trim());
                    Post(new { type = "keys", keys = CloudVoice.Available() }); break;
                case "import":
                    var dialog = new Microsoft.Win32.OpenFileDialog { Title = "导入音频到收藏夹", Filter = "音频文件|*.wav;*.mp3", Multiselect = true };
                    if (dialog.ShowDialog(this) == true)
                    {
                        foreach (var file in dialog.FileNames)
                        {
                            var row = await Task.Run(() => Describe(store.Import(file), Path.GetFileNameWithoutExtension(file)));
                            Post(new { type = "imported", row });
                        }
                    }
                    break;
                case "trim":
                    var trimmed = await Task.Run(() =>
                    {
                        var data = store.Read(msg.S("key"));
                        int lo = Math.Clamp((int)(msg.D("start") * 24000), 0, data.Length);
                        int hi = Math.Clamp((int)Math.Round(msg.D("end") * 24000), 0, data.Length);
                        if (hi - lo < 1200) throw new ArgumentException("至少保留 0.05 秒音频。");
                        return Describe(store.Put(data[lo..hi]), msg.S("name") + " · 裁剪");
                    });
                    Post(new { type = "imported", row = trimmed }); break;
                case "export":
                    var picker = new Microsoft.Win32.SaveFileDialog { Title = "导出 WAV", FileName = "Type2Voice-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), Filter = "WAV 音频|*.wav" };
                    if (picker.ShowDialog(this) == true) { await Task.Run(() => store.Export(msg.S("key"), picker.FileName)); Notify("音频已导出"); }
                    break;
                case "exportAll":
                    var dir = new Microsoft.Win32.OpenFolderDialog { Title = "选择音频导出目录" };
                    if (dir.ShowDialog(this) != true) break;
                    var outDir = Directory.CreateDirectory(Path.Combine(dir.FolderName, "Type2Voice-" + Guid.NewGuid().ToString("N")[..8])).FullName;
                    var rows = msg["items"]!.AsArray();
                    await Task.Run(() =>
                    {
                        int i = 0;
                        foreach (var entry in rows)
                        {
                            string name = Regex.Replace(entry!.S("name"), @"[^\p{L}\p{N} _-]", "_");
                            store.Export(entry!.S("key"), Path.Combine(outDir, $"{++i:000}-{name[..Math.Min(name.Length, 40)]}.wav"));
                        }
                    });
                    Notify("已导出 " + rows.Count + " 段收藏音频"); break;
                case "backup":
                    var zip = new Microsoft.Win32.SaveFileDialog { Title = "备份设置、记录和收藏", FileName = "Type2Voice-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), Filter = "Type2Voice 备份|*.zip" };
                    if (zip.ShowDialog(this) == true)
                    {
                        Flush(); await writes;
                        await Task.Run(() => store.Backup(zip.FileName, StudioProfile.Retained)); Notify("备份完成，密钥未写入备份");
                    }
                    break;
                case "restore":
                    var fileDialog = new Microsoft.Win32.OpenFileDialog { Title = "恢复独立备份", Filter = "Type2Voice 备份|*.zip" };
                    if (fileDialog.ShowDialog(this) != true || !Confirm("恢复这份备份并重新启动？现有资料库会保留在原目录。")) break;
                    restoring = true; web.IsEnabled = false;
                    try { await Restore(fileDialog.FileName); }
                    finally { restoring = false; web.IsEnabled = true; }
                    break;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Post(new { type = ticket.Length > 0 ? "failed" : "error", ticket, error = Errors.Explain(e) });
            if (speech != null) Post(new { type = "model", value = speech.Status });
        }
    }

    private void PickV5File(string field)
    {
        if (field == "root")
        {
            var folder = new OpenFolderDialog { Title = "选择 GPT-SoVITS V5 整合包根目录（包含 GPT_SoVITS）" };
            if (folder.ShowDialog(this) != true) return;
            string path = folder.FolderName;
            if (Path.GetFileName(path).Equals("GPT_SoVITS", StringComparison.OrdinalIgnoreCase)
                && Directory.Exists(Path.Combine(path, "TTS_infer_pack"))) path = Path.GetDirectoryName(path)!;
            Post(new { type = "v5Path", field, path, python = SovitsProfile.FindPython(path) });
            return;
        }
        var (title, filter) = field switch
        {
            "gpt" => ("选择 GPT 权重", "GPT 权重|*.ckpt"),
            "soVits" => ("选择 V5 Dev 或 Turbo 权重", "SoVITS 权重|*.pth"),
            "reference" => ("选择 3–10 秒参考音频", "WAV 音频|*.wav"),
            "python" => ("选择整合包或虚拟环境的 Python", "Python 解释器|python.exe"),
            _ => throw new ArgumentException("未知文件类型。")
        };
        var picker = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = filter };
        if (picker.ShowDialog(this) != true) return;
        string prompt = "";
        if (field == "reference")
        {
            var txt = new FileInfo(Path.ChangeExtension(picker.FileName, ".txt"));
            if (txt.Exists && txt.Length <= 4096)
            {
                var text = File.ReadAllText(txt.FullName).Trim();
                if (text.Length <= 1000 && !text.Contains('\uFFFD')) prompt = text;
            }
        }
        Post(new { type = "v5Path", field, path = picker.FileName, prompt });
    }

    private object Describe(string key, string name)
    {
        var data = store!.Read(key);
        return new { key, t = name, seconds = data.Length / 24000d, bars = SpeechEngine.Bars(data) };
    }
    private bool Confirm(string text) => W.MessageBox.Show(this, text, "Type2Voice", W.MessageBoxButton.YesNo, W.MessageBoxImage.Question) == W.MessageBoxResult.Yes;
    private void Notify(string text) => Post(new { type = "notice", text });
    private async Task Restore(string path)
    {
        var name = Guid.NewGuid().ToString("N"); string next = Path.Combine(root, name);
        await Task.Run(() =>
        {
            StudioStore.Restore(path, next);
            using var db = new StudioStore(next);
            var saved = db.ReadState() ?? throw new InvalidDataException("备份缺少软件设置。");
            var node = StudioProfile.ReadBackup(saved, output, phones);
            foreach (var key in StudioProfile.Retained(saved))
                if (db.Size(key) == 0) throw new InvalidDataException("备份缺少收藏或记录音频。");
            db.SaveState(node.ToJsonString());
        });
        File.WriteAllText(Active + ".tmp", name); File.Move(Active + ".tmp", Active, true);
        speech!.Stop(); Flush(); await writes;
        await speech.DisposeAsync(); store!.Dispose(); pulse.Stop();
        ready = false; await InitializeLibrary(); web.Reload(); pulse.Start();
    }
}
