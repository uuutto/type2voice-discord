using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using System.Text;
using Type2Voice.Core;

namespace Type2Voice.Presentation;

public static class StudioProfile
{
    public static JsonObject Migrate(DesktopSettings old)
    {
        old.Validate();
        var entries = new List<object>();
        var ids = new Dictionary<(string, string), string>();
        string Add(string src, string id, string name, string vid, string type)
        {
            if (ids.TryGetValue((src, vid), out var existing)) return existing;
            ids.Add((src, vid), id);
            bool active = (old.Provider == "Doubao" ? "d" : "m") == src && old.ActiveVoiceId == vid;
            entries.Add(new
            {
                id,
                name,
                vid,
                src,
                type,
                vol = active ? (int)Math.Round(old.Volume * 100) : 100,
                speed = active ? old.Speed : 1d,
                star = active || id is "lu" or "fei",
                mood = "自动"
            });
            return id;
        }
        Add("d", "fei", "刘飞 2.0", "zh_male_liufei_uranus_bigtts", "男声");
        Add("d", "si", "爽快思思 2.0", "zh_female_shuangkuaisisi_uranus_bigtts", "女声");
        Add("d", "vv", "Vivi", "zh_female_vv_uranus_bigtts", "女声");
        Add("l", "lu", "四时小路", "komichi-160", "VoxCPM2");
        Add("m", "qing", "清脆女声", "Chinese (Mandarin)_Crisp_Girl", "女声");
        Add("m", "nuan", "温暖闺蜜", "Chinese (Mandarin)_Warm_Bestie", "女声");
        Add("m", "man", "男播报", "audiobook_male_1", "男声");
        Add("m", "woman", "女播报", "audiobook_female_1", "女声");
        foreach (var v in old.Voices) Add("m", "m" + entries.Count, v.Name, v.Id, "自定义");
        foreach (var v in old.DoubaoVoices) Add("d", "d" + entries.Count, v.Name, v.Id, "自定义");
        var voice = ids[(old.Provider == "Doubao" ? "d" : "m", old.ActiveVoiceId)];
        return JsonSerializer.SerializeToNode(new
        {
            schema = 2,
            voice,
            voices = entries,
            lang = old.OutputLanguage switch { "Japanese" => "J", "English" => "E", _ => "C" },
            mood = "自动",
            recent = new[] { voice, "lu", "fei", "vv" }.Distinct(),
            folders = new[] { "游戏开黑", "日常" },
            history = Array.Empty<object>(),
            favs = Array.Empty<object>(),
            quick = old.Phrases.Select((p, i) => new { id = "q" + i, t = p.Text, label = p.Text[..Math.Min(p.Text.Length, 14)], p = i % 4 }),
            config = new
            {
                voices = true,
                languages = true,
                volume = true,
                speed = true,
                quick = true,
                records = true,
                device = true,
                monitor = false,
                light = false,
                saveHistory = true,
                mode = "now",
                localMode = "review",
                keep = 500,
                limit = 2,
                quality = "fast",
                warm = false,
                output = old.DeviceId,
                phones = "",
                monitorVolume = 70,
                mmModel = old.Model,
                region = new Uri(old.Endpoint).Host.EndsWith(".io") ? "io" : "cn",
                hardware = "auto",
                idle = 10,
                days = 30,
                mb = 512,
                opacity = 100,
                top = false,
                latency = false,
                closeTray = true,
                startup = false,
                glossary = "",
                autoLimit = 6,
                quickGroup = "",
                quickSize = "normal",
                ttsOnly = false
            }
        })!.AsObject();
    }

    public static string Endpoint(string region) => region == "io" ? "wss://api.minimax.io/ws/v1/t2a_v2" : "wss://api.minimaxi.com/ws/v1/t2a_v2";
    public static SpeechRequest Request(string text, string source, string voice, string language, double speed, string model, string region, string custom)
    {
        if (source is not ("d" or "m" or "g")) throw new ArgumentException("请选择有效的合成音色。");
        var lang = language switch { "C" => "Chinese", "J" => "Japanese", "E" => "English", _ => throw new ArgumentException("无效语言") };
        var profile = lang == "Chinese" ? null : MiniMaxTextTranslator.Profile + (custom.Length == 0 ? "" : ":" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(custom))));
        // V5 shares the phrase cache and optional translator, never a cloud synthesizer.
        var providerModel = source switch { "d" => "seed-tts-2.0", "g" => "GPT-SoVITS-v5", _ => model };
        var r = new SpeechRequest(text, voice, providerModel, speed, Language: lang, Endpoint: source == "d" ? DoubaoProvider.Endpoint : Endpoint(region), TranslationProfile: profile);
        r.Validate();
        return r;
    }

    public static JsonObject ReadBackup(string json, string output, string phones)
    {
        static InvalidDataException Invalid() => new("这份备份的版本或内容无效，原资料库已保留。");
        var node = JsonNode.Parse(json) as JsonObject ?? throw Invalid();
        if (node["schema"]?.GetValue<int>() != 2 || node["config"] is not JsonObject config ||
            node["voices"] is not JsonArray { Count: > 0 } voices ||
            node["lang"]?.ToString() is not ("C" or "J" or "E")) throw Invalid();
        foreach (var name in new[] { "history", "favs", "quick", "recent", "folders" })
            if (node[name] is not JsonArray) throw Invalid();
        var ids = new HashSet<string>();
        foreach (var voice in voices)
        {
            if (voice is not JsonObject v || v["src"]?.ToString() is not ("d" or "m" or "l" or "g") ||
                v["id"]?.GetValue<string>() is not { Length: > 0 } id || !ids.Add(id) ||
                v["name"]?.GetValue<string>() is not { Length: > 0 } ||
                v["vid"]?.GetValue<string>() is not { Length: > 0 } ||
                v["speed"]?.GetValue<double>() is not (>= .5 and <= 2) ||
                v["vol"]?.GetValue<double>() is not (>= 0 and <= 150)) throw Invalid();
        }
        if (!ids.Contains(node["voice"]?.ToString() ?? "")) throw Invalid();
        foreach (var name in new[] { "history", "favs", "quick" })
            foreach (var entry in node[name]!.AsArray())
                if (entry is not JsonObject row || row["t"]?.GetValue<string>() is not { Length: > 0 } ||
                    row["id"]?.GetValue<string>() is not { Length: > 0 }) throw Invalid();
        var defaults = Migrate(new DesktopSettings())["config"]!.AsObject();
        foreach (var field in defaults)
        {
            if (config[field.Key] == null) config[field.Key] = field.Value?.DeepClone();
            var kind = config[field.Key]!.GetValueKind();
            if (field.Value!.GetValueKind() is JsonValueKind.True or JsonValueKind.False)
            {
                if (kind is not (JsonValueKind.True or JsonValueKind.False)) throw Invalid();
            }
            else if (kind != field.Value.GetValueKind()) throw Invalid();
        }
        config["output"] = output;
        config["phones"] = phones;
        config["monitor"] = false;
        return node;
    }

    public static HashSet<string> Retained(string json)
    {
        var result = new HashSet<string>();
        using var doc = JsonDocument.Parse(json);
        void Visit(JsonElement v)
        {
            if (v.ValueKind == JsonValueKind.Array) foreach (var i in v.EnumerateArray()) Visit(i);
            if (v.ValueKind != JsonValueKind.Object) return;
            if (v.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String && k.GetString() is { Length: > 0 } key) result.Add(key);
            foreach (var p in v.EnumerateObject()) if (p.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array) Visit(p.Value);
        }
        Visit(doc.RootElement);
        return result;
    }
}
