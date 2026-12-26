using System.Collections.Concurrent;
using System.Diagnostics;
using Type2Voice.Core;
using Type2Voice.Windows;

namespace Type2Voice.Studio;

internal sealed class SpeechEngine : IAsyncDisposable
{
    private readonly CloudVoice cloud;
    private readonly StudioStore store;
    private readonly StudioAudio audio;
    private readonly Action<object> post;
    private readonly ConcurrentDictionary<string, CancellationTokenSource> live = new();
    private readonly ConcurrentDictionary<string, float[]> pinned = new();
    private readonly ConcurrentDictionary<string, Task> running = new();
    private readonly CancellationTokenSource shutdown = new();
    private string hardware = "";
    private int idle;
    private LocalVoice? local;
    public SovitsEngine V5 { get; }
    public string Status => local?.Status ?? "未加载";
    public SpeechEngine(string data, StudioStore library, StudioAudio output, Action<object> send)
    {
        store = library; audio = output; post = send; cloud = new(data);
        V5 = new(data, Path.Combine(AppContext.BaseDirectory, "local", "sovits_worker.py"));
    }

    private SpeechRequest Request(Utterance u, out SovitsSelection? selected)
    {
        selected = null;
        if (u.Source != "g") return CloudVoice.Request(u);
        selected = V5.Resolve(u.Voice);
        return CloudVoice.Request(u with { Voice = "v5:" + selected.Id + ":" + selected.Revision });
    }

    public async Task Model(bool load, string path, string device, int minutes)
    {
        if (!load || hardware != device || idle != minutes)
        {
            var old = Interlocked.Exchange(ref local, null);
            if (old != null) await old.DisposeAsync();
        }
        if (!load) return;
        hardware = device; idle = minutes;
        local ??= new(path, Path.Combine(AppContext.BaseDirectory, "local", "voxcpm_worker.py"), device, minutes);
        await local.WarmAsync(shutdown.Token);
    }
    public void EnsureModel(string path, string device, int minutes)
    {
        if (local != null) return;
        hardware = device; idle = minutes;
        local = new(path, Path.Combine(AppContext.BaseDirectory, "local", "voxcpm_worker.py"), device, minutes);
    }
    public void Stop(string ticket = "")
    {
        if (ticket.Length == 0) audio.Stop();
        foreach (var (id, source) in live)
            if (ticket.Length == 0 || ticket == id) try { _ = source.CancelAsync(); } catch (ObjectDisposedException) { }
    }
    public void Clear() { if (!live.IsEmpty) throw new InvalidOperationException("请先停止播放和缓存任务。"); cloud.Clear(); pinned.Clear(); }
    public async Task Preload(Utterance[] entries)
    {
        var keep = entries.Select(x => x.Clip).ToHashSet();
        foreach (var k in pinned.Keys) if (!keep.Contains(k)) pinned.TryRemove(k, out _);
        foreach (var u in entries.Take(48))
        {
            if (shutdown.IsCancellationRequested) return;
            try
            {
                bool ok;
                if (!string.IsNullOrEmpty(u.Clip))
                {
                    var size = store.Size(u.Clip);
                    ok = size > 0;
                    if (ok && size <= 960000 && pinned.Count < 48) pinned.TryAdd(u.Clip, store.Read(u.Clip));
                }
                else if (u.Source != "l") ok = await cloud.Find(Request(u, out _), shutdown.Token) != null;
                else continue;
                post(new { type = "cached", ticket = u.Ticket, ok });
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or OperationCanceledException or InvalidOperationException or UnauthorizedAccessException) { }
        }
    }
    public void Run(Utterance u)
    {
        if (shutdown.IsCancellationRequested) return;
        var source = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token);
        if (!live.TryAdd(u.Ticket, source)) { source.Dispose(); return; }
        var task = Execute(u, source.Token);
        running[u.Ticket] = task;
        _ = task.ContinueWith(done =>
        {
            live.TryRemove(u.Ticket, out _); running.TryRemove(u.Ticket, out _); source.Dispose();
        }, TaskScheduler.Default);
    }
    private async Task Execute(Utterance u, CancellationToken token)
    {
        var watch = Stopwatch.StartNew();
        var ticket = u.Ticket;
        string translated = "", clip = u.Clip;
        bool cached = clip.Length > 0;
        double first = 0;
        long count = 0;
        List<float[]> parts = [];
        var engine = local;
        bool localJob = u.Source == "l" && !cached;
        SpeechRequest? request = null;
        void Stage(string stage) => post(new { type = "stage", ticket, stage });
        try
        {
            SovitsSelection? selected = null;
            if (!cached && !localJob) request = Request(u, out selected);
            if (selected != null && !selected.Profile.Online) u = u with { LocalOnly = true };
            async IAsyncEnumerable<float[]> Source([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
            {
                await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
                ct.ThrowIfCancellationRequested();
                if (clip.Length > 0)
                {
                    var data = pinned.TryGetValue(clip, out var pcm) ? pcm : store.Read(clip);
                    parts.Add(data); count = data.Length; yield return data; yield break;
                }
                if (localJob)
                {
                    Stage("本地合成中");
                    if (engine == null) throw new InvalidOperationException("请在设置中选择语音工作室目录。");
                    var data = await engine.GenerateAsync(u.Text, u.Mood, u.Speed, u.Quality, ct).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested(); parts.Add(data); count = data.Length; yield return data; yield break;
                }
                var r = request!;
                var cachedAudio = u.Force ? null : await cloud.Find(r, ct).ConfigureAwait(false);
                if (cachedAudio != null)
                {
                    cached = true; parts.Add(cachedAudio); count = cachedAudio.Length; yield return cachedAudio;
                    translated = await cloud.Translate(u, r, true, ct).ConfigureAwait(false); yield break;
                }
                if (u.Lang != "C")
                {
                    Stage("正在翻译");
                    translated = await cloud.Translate(u, r, false, ct).ConfigureAwait(false);
                    r = r with { Text = translated };
                }
                if (selected != null)
                {
                    Stage(V5.LoadedId == selected.Id ? "V5 合成中" : "正在加载 V5");
                    await foreach (var samples in V5.Synthesize(selected, r.Text, u.Lang, u.Speed, ct).ConfigureAwait(false))
                    {
                        ct.ThrowIfCancellationRequested();
                        count += samples.Length;
                        parts.Add(samples);
                        yield return samples;
                    }
                    yield break;
                }
                Stage("正在合成");
                await foreach (var chunk in cloud.Synthesize(u.Source, r, ct).ConfigureAwait(false))
                {
                    ct.ThrowIfCancellationRequested();
                    count += chunk.Samples.Length;
                    if (count > 24000 * 600) throw new InvalidDataException("单次合成不能超过 10 分钟。");
                    parts.Add(chunk.Samples);
                    yield return chunk.Samples;
                }
            }
            if (u.Prepare)
            {
                await foreach (var _ in Source(token).ConfigureAwait(false)) { }
            }
            else
            {
                bool buffered = cached || localJob || (!u.Force && request != null && cloud.IsHot(request));
                await audio.PlayAsync(u.Mode, u.Preview, buffered, Source, () =>
                {
                    first = watch.Elapsed.TotalMilliseconds;
                    post(new { type = "started", ticket, ms = (int)first, cached });
                }, token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
            if (count == 0) throw new InvalidDataException("未收到音频。");
            var all = parts.Count == 1 ? parts[0] : Merge(parts, (int)count);
            if (request != null && !cached) await cloud.Store(request, all, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (!u.Preview && clip.Length == 0 && (!u.Prepare || localJob)) clip = store.Put(all);
            token.ThrowIfCancellationRequested();
            post(new { type = "done", ticket, clip, translated, ms = (int)first, cached, seconds = count / 24000d, bars = Bars(all) });
        }
        catch (OperationCanceledException) { post(new { type = "cancelled", ticket }); }
        catch (Exception e) { post(new { type = "failed", ticket, error = Errors.Explain(e) }); }
    }
    private static float[] Merge(List<float[]> chunks, int n)
    {
        float[] result = new float[n]; int p = 0;
        foreach (var a in chunks) { a.CopyTo(result, p); p += a.Length; }
        return result;
    }
    public static int[] Bars(float[] a)
    {
        var levels = new double[48];
        for (int i = 0; i < 48; i++)
        {
            int lo = (int)((long)i * a.Length / 48), hi = (int)((long)(i + 1) * a.Length / 48);
            double rms = 0;
            for (int j = lo; j < hi; j += 4) rms += a[j] * a[j];
            levels[i] = Math.Sqrt(rms / Math.Max(1, hi - lo));
        }
        double peak = Math.Max(.0001, levels.Max());
        return levels.Select(x => (int)(2 + 22 * Math.Pow(x / peak, .64))).ToArray();
    }
    public async ValueTask DisposeAsync()
    {
        shutdown.Cancel(); Stop();
        await V5.DisposeAsync();
        if (local != null) await local.DisposeAsync();
        try { await Task.WhenAll(running.Values).WaitAsync(TimeSpan.FromSeconds(4)); } catch (TimeoutException) { }
        await audio.DisposeAsync(); cloud.Dispose(); shutdown.Dispose();
    }
}
internal static class Errors
{
    internal static string Explain(Exception e) => e switch
    {
        FileNotFoundException or EndOfStreamException or TranslationException or TimeoutException or InvalidOperationException or ArgumentException or InvalidDataException when e.Message.Any(c => c > 127) => e.Message,
        InvalidOperationException => "音频设备不可用或队列已满，请在「音频与播报」检查设备。",
        _ => Presentation.DesktopViewModel.FriendlyError(e)
    };
}
