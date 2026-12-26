using System.Collections.Concurrent;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Type2Voice.Core;
using Type2Voice.Presentation;
using Type2Voice.Windows;

namespace Type2Voice.Studio;

internal sealed record Utterance(string Ticket, string Text, string Source, string Voice, string Lang,
    double Speed, string Model, string Region, string Glossary, string Mood, bool Quality, string Clip,
    bool Preview, string Mode, bool Force, bool Prepare, bool LocalOnly);

internal sealed class CloudVoice(string root) : IDisposable
{
    private readonly HttpClient http = new(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(6), PooledConnectionLifetime = TimeSpan.FromMinutes(10) }) { Timeout = Timeout.InfiniteTimeSpan };
    private readonly PhraseCache cache = new(Path.Combine(root, "cache-v1"));
    private readonly ConcurrentDictionary<SpeechRequest, float[]> hot = new();
    private readonly ConcurrentQueue<SpeechRequest> order = new();
    private readonly string translations = Path.Combine(root, "translations");
    public static WindowsCredentialStore Credential(string src) => new(src switch
    {
        "d" => "Type2Voice/Doubao",
        "m" => "Type2Voice/MiniMax",
        _ => throw new ArgumentException("无效的语音服务")
    });
    public static string Key(string src)
    {
        var env = Environment.GetEnvironmentVariable(src == "d" ? "DOUBAO_API_KEY" : "MINIMAX_API_KEY");
        return string.IsNullOrWhiteSpace(env) ? Credential(src).Read() ?? "" : env.Trim();
    }
    public static object Available()
    {
        bool Has(string s) { try { return Key(s).Length > 0; } catch { return false; } }
        return new { d = Has("d"), m = Has("m") };
    }

    private static string Override(Utterance u)
    {
        if (u.Lang == "C") return "";
        foreach (var line in u.Glossary.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('|', StringSplitOptions.TrimEntries);
            if (parts.Length == 3 && parts[0] == u.Text) return parts[u.Lang == "J" ? 1 : 2];
        }
        return "";
    }
    public static SpeechRequest Request(Utterance u) => StudioProfile.Request(u.Text, u.Source, u.Voice, u.Lang, u.Speed, u.Model, u.Region, Override(u));
    public bool IsHot(SpeechRequest r) => hot.ContainsKey(r);
    private void Remember(SpeechRequest r, float[] data)
    {
        if (data.Length > 24000 * 10) return;
        if (hot.TryAdd(r, data)) order.Enqueue(r);
        else hot[r] = data;
        while (hot.Count > 48 && order.TryDequeue(out var victim)) hot.TryRemove(victim, out _);
    }
    public async Task<float[]?> Find(SpeechRequest r, CancellationToken ct)
    {
        if (hot.TryGetValue(r, out var value)) return value;
        var data = await cache.TryReadAsync(r, ct).ConfigureAwait(false);
        if (data != null) Remember(r, data);
        return data;
    }
    public async Task Store(SpeechRequest r, float[] data, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Remember(r, data);
        try { await cache.StoreAsync(r, data, ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
    public async Task<string> Translate(Utterance u, SpeechRequest r, bool lookupOnly, CancellationToken ct)
    {
        if (u.Lang == "C") return "";
        var custom = Override(u);
        if (custom.Length > 0) return custom;
        var name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{r.TranslationProfile}|{u.Lang}|{u.Text}")));
        var file = Path.Combine(translations, name + ".txt");
        try
        {
            if (File.Exists(file) && new FileInfo(file).Length < 65536)
            {
                var saved = await File.ReadAllTextAsync(file, ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(saved)) return saved;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        bool phrase = u.Text is "收到" or "不赖" or "不行" or "我靠";
        if (!phrase && (lookupOnly || u.LocalOnly))
        {
            if (lookupOnly) return "";
            throw new TranslationException("没有内置译文，请填写短语词典或启用在线翻译。");
        }
        var translator = new MiniMaxTextTranslator(http, phrase ? "" : Key("m"), StudioProfile.Endpoint(u.Region));
        var text = await translator.TranslateAsync(r, ct).ConfigureAwait(false);
        if (!phrase)
        {
            var tmp = file + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(translations);
                await File.WriteAllTextAsync(tmp, text, ct).ConfigureAwait(false);
                File.Move(tmp, file, true);
                var files = new DirectoryInfo(translations).GetFiles("*.txt");
                if (files.Length > 1000) foreach (var old in files.OrderBy(x => x.LastWriteTimeUtc).Take(100)) old.Delete();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            finally { try { File.Delete(tmp); } catch (IOException) { } }
        }
        return text;
    }
    public IAsyncEnumerable<PcmChunk> Synthesize(string src, SpeechRequest r, CancellationToken ct)
    {
        if (src is not ("d" or "m")) throw new ArgumentException("本地音色不能调用云端合成。");
        string key = Key(src);
        if (key.Length == 0) throw new ArgumentException("请在设置的「音色与服务」中保存" + (src == "d" ? "豆包" : "MiniMax") + "密钥。");
        ITtsProvider provider = src == "d" ? new DoubaoProvider(http, key) : new MiniMaxProvider(key);
        return provider.SynthesizeAsync(r, ct);
    }
    public void Clear()
    {
        hot.Clear(); order.Clear();
        foreach (var (dir, pattern) in new[] { (Path.Combine(root, "cache-v1"), "*.pcmcache"), (translations, "*.txt") })
            if (Directory.Exists(dir)) foreach (var f in Directory.EnumerateFiles(dir, pattern)) File.Delete(f);
    }
    public void Dispose() => http.Dispose();
}
