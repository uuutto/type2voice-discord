using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Type2Voice.Windows;

/// <summary>Owns one isolated, offline VoxCPM2 worker. No audio or text goes to disk.</summary>
public sealed class LocalVoice : IAsyncDisposable
{
    private readonly string root, script, device;
    private readonly SemaphoreSlim gate = new(1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly Timer idle;
    private readonly TimeSpan idleDelay;
    private long lastUse;
    private Process? worker;
    private string? runtime;
    private volatile string status = "未加载";
    private int disposed;

    public LocalVoice(string studioRoot, string pythonScript, string device, int idleMinutes)
    {
        if (device is not ("auto" or "cuda" or "cpu"))
            throw new ArgumentOutOfRangeException(nameof(device));
        ArgumentOutOfRangeException.ThrowIfNegative(idleMinutes);
        if (TimeSpan.FromMinutes(idleMinutes).TotalMilliseconds >= uint.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(idleMinutes));
        if (string.IsNullOrWhiteSpace(studioRoot) || !Path.IsPathFullyQualified(studioRoot))
            throw new ArgumentException("请先在「设置 → 本地模型」中选择可信的 voice-studio 工作室目录。");
        root = Path.GetFullPath(studioRoot);
        script = Path.GetFullPath(pythonScript);
        this.device = device;
        idleDelay = TimeSpan.FromMinutes(idleMinutes);
        idle = new Timer(UnloadIfIdle);
    }

    public string Status => status;

    public Task WarmAsync(CancellationToken token) => RunAsync(null, token);

    public Task<float[]> GenerateAsync(string text, string mood, double speed, bool quality, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (!double.IsFinite(speed) || speed is < .5 or > 2)
            throw new ArgumentOutOfRangeException(nameof(speed));
        return RunAsync(JsonSerializer.Serialize(new { text, mood, speed, quality }), token);
    }

    private async Task<float[]> RunAsync(string? request, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(disposed != 0, this);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        var ct = linked.Token;
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ct.ThrowIfCancellationRequested();
            if (worker is null || worker.HasExited)
            {
                StopWorker("加载中");
                worker = StartWorker();
                var line = await worker.StandardOutput.ReadLineAsync()
                    .WaitAsync(TimeSpan.FromMinutes(3), ct).ConfigureAwait(false);
                var loaded = Parse(line);
                if (string.IsNullOrEmpty(loaded.device)) throw new InvalidDataException("本地进程未报告运行设备");
                runtime = loaded.device;
            }
            ct.ThrowIfCancellationRequested();
            if (request is null) return [];
            status = "合成中 · " + runtime;
            var result = await ExchangeAsync(worker, request, ct).ConfigureAwait(false);
            if (result.rate != 24000 || result.pcm is not { Length: > 0 } pcm || pcm.Length % sizeof(float) != 0)
                throw new InvalidDataException("本地语音格式错误");
            var samples = new float[pcm.Length / sizeof(float)];
            Buffer.BlockCopy(pcm, 0, samples, 0, pcm.Length);
            if (Array.Exists(samples, v => !float.IsFinite(v) || Math.Abs(v) > 1))
                throw new InvalidDataException("本地语音包含无效采样值");
            ct.ThrowIfCancellationRequested();
            return samples;
        }
        catch (OperationCanceledException)
        {
            if (runtime is null || lifetime.IsCancellationRequested) StopWorker("已卸载");
            throw;
        }
        catch
        {
            StopWorker(runtime is null ? "加载失败" : "合成失败");
            ct.ThrowIfCancellationRequested();
            throw;
        }
        finally
        {
            if (worker != null)
            {
                status = "就绪 · " + runtime;
                lastUse = Environment.TickCount64;
                if (idleDelay > TimeSpan.Zero) idle.Change(idleDelay, Timeout.InfiniteTimeSpan);
            }
            gate.Release();
        }
    }

    private async Task<Reply> ExchangeAsync(Process process, string request, CancellationToken ct)
    {
        await process.StandardInput.WriteLineAsync(request).ConfigureAwait(false);
        var response = process.StandardOutput.ReadLineAsync();
        try
        {
            return Parse(await response.WaitAsync(TimeSpan.FromMinutes(10), ct).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (!lifetime.IsCancellationRequested)
        {
            // Drain the interrupted reply before the next request can acquire the pipe.
            // If the model is stuck, terminating this worker also discards any late audio.
            try
            {
                await process.StandardInput.WriteLineAsync("cancel").ConfigureAwait(false);
                if (await response.WaitAsync(TimeSpan.FromSeconds(2), lifetime.Token).ConfigureAwait(false) is null)
                    StopWorker("已卸载");
            }
            catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException)
            {
                StopWorker("已卸载");
            }
            throw;
        }
    }

    private Process StartWorker()
    {
        var python = Path.Combine(root, "engine", "venv", "Scripts", "python.exe");
        if (!File.Exists(python)) throw new FileNotFoundException("请检查语气工作室目录和本地 Python 环境", python);
        if (!File.Exists(script)) throw new FileNotFoundException("缺少本地语音脚本", script);
        var start = new ProcessStartInfo(python)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(script)!,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            ArgumentList = { "-I", "-B", "-X", "utf8", script, root, device }
        };
        var process = Process.Start(start) ?? throw new InvalidOperationException("无法启动本地语音进程");
        process.BeginErrorReadLine(); // Drain library warnings, never mix them with protocol frames.
        return process;
    }

    private sealed record Reply(string? device, string? error, byte[]? pcm, int rate);

    private static Reply Parse(string? line)
    {
        if (line is null) throw new EndOfStreamException("本地语音进程意外退出，请检查模型和可用内存");
        var reply = JsonSerializer.Deserialize<Reply>(line) ?? throw new InvalidDataException("本地语音进程返回空结果");
        if (reply.error != null) throw new InvalidOperationException(reply.error);
        return reply;
    }

    private void UnloadIfIdle(object? _)
    {
        if (!gate.Wait(0)) return;
        try
        {
            if (worker is null) return;
            var remaining = idleDelay - TimeSpan.FromMilliseconds(Environment.TickCount64 - lastUse);
            if (remaining > TimeSpan.Zero) idle.Change(remaining, Timeout.InfiniteTimeSpan);
            else StopWorker("已卸载");
        }
        finally { gate.Release(); }
    }

    private void StopWorker(string next)
    {
        status = next;
        runtime = null;
        if (worker is null) return;
        using var process = worker;
        worker = null;
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { } // The worker already exited.
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        lifetime.Cancel();
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            idle.Dispose();
            StopWorker("已关闭");
            lifetime.Dispose();
        }
        finally { gate.Release(); }
    }
}
