using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;
using NAudio.Wave;

namespace Type2Voice.Windows;

// Stored outside the library snapshot. Restoring a backup must never authorize
// launching a Python executable or unpickling weights specified by the backup.
public sealed record SovitsProfile(string Root, string Python, string Gpt, string SoVits,
    string Reference, string Language, string Prompt, string Device, bool Online = false)
{
    public static string FindPython(string root)
    {
        foreach (string rel in new[] { @"runtime\python.exe", @"venv\Scripts\python.exe", @".venv\Scripts\python.exe",
                     @"..\venv\Scripts\python.exe", @"..\.venv\Scripts\python.exe" })
        {
            var file = Path.GetFullPath(Path.Combine(root, rel));
            if (File.Exists(file)) return file;
        }
        return "";
    }

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Prompt) || Prompt.Length > 1000)
            throw new ArgumentException("请填写参考音频的准确原文，最多 1000 字。");
        if (Device is not ("cpu" or "cuda" or "auto") || Language is not ("zh" or "ja" or "en" or "yue" or "ko" or "auto"))
            throw new ArgumentException("参考语言或推理设备无效。");
        static void Check(string value, string extension, string label)
        {
            if (string.IsNullOrWhiteSpace(value) || !Path.IsPathFullyQualified(value) ||
                value.StartsWith(@"\\", StringComparison.Ordinal) ||
                !value.EndsWith(extension, StringComparison.OrdinalIgnoreCase) || !File.Exists(value))
                throw new ArgumentException("请选择本机有效的" + label + "。");
        }
        if (string.IsNullOrWhiteSpace(Root) || !Path.IsPathFullyQualified(Root) || Root.StartsWith(@"\\", StringComparison.Ordinal)
            || !File.Exists(Path.Combine(Root, "GPT_SoVITS", "TTS_infer_pack", "TTS.py"))
            || !File.Exists(Path.Combine(Root, "GPT_SoVITS", "module", "models_v5.py")))
            throw new ArgumentException("请选择包含 GPT_SoVITS 子目录的 V5 整合包根目录。");
        Check(Python, "python.exe", " Python 解释器 python.exe");
        if (!string.Equals(Path.GetFileName(Python), "python.exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("请选择 Python 解释器 python.exe。");
        Check(Gpt, ".ckpt", " GPT 权重 .ckpt");
        Check(SoVits, ".pth", " SoVITS 权重 .pth");
        Check(Reference, ".wav", "参考音频 WAV");
        if (!File.Exists(Path.Combine(Root, "GPT_SoVITS", "pretrained_models", "gsv-v5-pretrained", "vocoder.pth")))
            throw new ArgumentException("整合包缺少 gsv-v5-pretrained 下的 vocoder.pth。");
        try
        {
            using var wav = new WaveFileReader(Reference);
            if (wav.TotalTime.TotalSeconds is < 3 or > 10)
                throw new ArgumentException("参考音频需要 3–10 秒，请裁剪后重新选择。");
        }
        catch (Exception ex) when (ex is FormatException or IOException or InvalidDataException or EndOfStreamException)
        {
            throw new ArgumentException("无法读取参考音频，请使用标准 WAV 文件。", ex);
        }
    }

    public string Fingerprint()
    {
        // Replacing a reference or weights in place must also invalidate the cache.
        var dates = new[] { Gpt, SoVits, Reference }.Select(File.GetLastWriteTimeUtc);
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { profile = this, dates })));
    }
}

public sealed record SovitsSelection(string Id, SovitsProfile Profile, string Revision);

public sealed class SovitsEngine : IAsyncDisposable
{
    private readonly string profiles, script;
    private readonly SemaphoreSlim gate = new(1);
    private readonly CancellationTokenSource shutdown = new();
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(10);
    private readonly Timer idle;
    private long lastUse;
    private readonly object warmLock = new();
    private CancellationTokenSource? warming;
    private Process? process;
    private volatile SovitsSelection? current;
    private volatile string status = "未加载";
    private string runtime = "";
    private int disposed;
    public string LoadedId => current?.Id ?? "";
    public string Status => status;

    public SovitsEngine(string folder, string pythonScript)
    {
        profiles = Path.Combine(folder, "sovits");
        script = pythonScript;
        idle = new Timer(_ => CheckIdle());
    }

    private void CheckIdle()
    {
        if (!gate.Wait(0)) return;
        try
        {
            if (process == null) return;
            var remaining = IdleTimeout - Stopwatch.GetElapsedTime(lastUse);
            if (remaining <= TimeSpan.Zero) Stop();
            else idle.Change(remaining, Timeout.InfiniteTimeSpan);
        }
        finally { gate.Release(); }
    }

    private string FileFor(string id)
    {
        if (!Guid.TryParseExact(id, "N", out _)) throw new ArgumentException("无效的 V5 配置标识。");
        return Path.Combine(profiles, id + ".json");
    }

    public void Save(string id, SovitsProfile profile)
    {
        string file = FileFor(id);
        profile.Validate();
        Directory.CreateDirectory(profiles);
        File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(profile, JsonSerializerOptions.Web));
        File.Move(file + ".tmp", file, true);
    }

    public void Forget(string id) => File.Delete(FileFor(id));

    public SovitsProfile? Read(string id)
    {
        var path = FileFor(id);
        if (!File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<SovitsProfile>(File.ReadAllText(path), JsonSerializerOptions.Web); }
        catch (JsonException) { return null; }
    }

    public SovitsSelection Resolve(string id)
    {
        if (!Guid.TryParseExact(id, "N", out _)) throw Missing();
        var profile = Read(id) ?? throw Missing();
        return new(id, profile, profile.Fingerprint());
        static InvalidOperationException Missing() => new("请在音色库的「…」中重新配置 GPT-SoVITS V5 本地文件。");
    }

    public async Task WarmAsync(SovitsSelection selected, CancellationToken token)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, shutdown.Token);
        await gate.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            lock (warmLock) warming = linked;
            await EnsureAsync(selected, linked.Token).ConfigureAwait(false);
        }
        finally
        {
            lock (warmLock) warming = null;
            Release();
        }
    }

    private async Task EnsureAsync(SovitsSelection selected, CancellationToken ct)
    {
        idle.Change(Timeout.Infinite, Timeout.Infinite);
        if (current == selected && process is { HasExited: false } && runtime.Length > 0) return;
        Stop();
        current = selected;
        status = "加载中";
        try
        {
            var p = selected.Profile;
            p.Validate();
            if (!File.Exists(script)) throw new InvalidDataException("缺少 sovits_worker.py，请完整解压 Type2Voice。");
            var start = new ProcessStartInfo(p.Python)
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = p.Root,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
                ArgumentList = { "-I", "-B", "-X", "utf8", Path.GetFullPath(script) }
            };
            start.Environment.Remove("DOUBAO_API_KEY");
            start.Environment.Remove("MINIMAX_API_KEY");
            process = Process.Start(start) ?? throw new InvalidOperationException("无法启动 V5 推理进程。");
            process.BeginErrorReadLine();
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(p, JsonSerializerOptions.Web)).ConfigureAwait(false);
            var frame = await Receive(process, ct).ConfigureAwait(false);
            runtime = frame.ready ?? throw new InvalidDataException("V5 引擎未就绪，请检查 Python 和依赖。");
            ct.ThrowIfCancellationRequested();
        }
        catch
        {
            Stop();
            ct.ThrowIfCancellationRequested();
            throw;
        }
    }

    private sealed record Frame(string? ready, string? pcm, string? error, bool done);
    private static async Task<Frame> Receive(Process worker, CancellationToken ct)
    {
        string line;
        try
        {
            line = await worker.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromMinutes(4), ct).ConfigureAwait(false)
                ?? throw new EndOfStreamException("V5 进程退出，请检查 Python、依赖及可用内存。");
        }
        catch (TimeoutException) { throw new TimeoutException("V5 加载或合成超时，请检查设备与模型。"); }
        var frame = JsonSerializer.Deserialize<Frame>(line) ?? throw new InvalidDataException("V5 未返回数据。");
        if (frame.error != null) throw new InvalidDataException(frame.error);
        return frame;
    }

    public async IAsyncEnumerable<float[]> Synthesize(SovitsSelection selected, string text, string language,
        double speed, [EnumeratorCancellation] CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 10000 || !double.IsFinite(speed) || speed is < .5 or > 2)
            throw new ArgumentException("无效的 V5 合成文本或语速。");
        var lang = language switch { "C" => "zh", "J" => "ja", "E" => "en", _ => throw new ArgumentException("无效的输出语言。") };
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, shutdown.Token);
        var ct = linked.Token;
        await gate.WaitAsync(ct).ConfigureAwait(false);
        bool completed = false;
        try
        {
            await EnsureAsync(selected, ct).ConfigureAwait(false);
            status = "合成中 · " + runtime;
            var worker = process!;
            await worker.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { text, lang, speed })).ConfigureAwait(false);
            long samples = 0;
            while (true)
            {
                var frame = await Receive(worker, ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                if (frame.done)
                {
                    if (samples == 0) throw new InvalidDataException("V5 未返回语音。");
                    completed = true;
                    yield break;
                }
                var pcm = Convert.FromBase64String(frame.pcm ?? "");
                samples += pcm.Length / 4;
                if (pcm.Length == 0 || pcm.Length % 4 != 0 || samples > 24000 * 600)
                    throw new InvalidDataException("V5 音频长度无效。");
                var data = new float[pcm.Length / 4];
                Buffer.BlockCopy(pcm, 0, data, 0, pcm.Length);
                if (Array.Exists(data, x => !float.IsFinite(x) || Math.Abs(x) > 1))
                    throw new InvalidDataException("V5 音频采样值无效。");
                yield return data;
            }
        }
        finally
        {
            // An interrupted stream must never supply its late frames to a subsequent sentence.
            if (!completed) Stop();
            Release();
        }
    }

    private void Release()
    {
        if (process != null)
        {
            status = "就绪 · " + runtime;
            lastUse = Stopwatch.GetTimestamp();
            idle.Change(IdleTimeout, Timeout.InfiniteTimeSpan);
        }
        gate.Release();
    }

    public async Task UnloadAsync()
    {
        lock (warmLock) warming?.Cancel();
        await gate.WaitAsync().ConfigureAwait(false);
        try { Stop(); } finally { gate.Release(); }
    }

    private void Stop()
    {
        runtime = "";
        current = null;
        status = "未加载";
        if (process == null) return;
        using var old = process;
        process = null;
        try { if (!old.HasExited) old.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        shutdown.Cancel();
        await UnloadAsync().ConfigureAwait(false);
        idle.Dispose();
        shutdown.Dispose();
    }
}
