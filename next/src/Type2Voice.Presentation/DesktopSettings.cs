namespace Type2Voice.Presentation;

public sealed record VoicePreset(string Name, string Id);
public sealed record PhrasePreset(string Text);

public sealed record DesktopSettings
{
    public int SchemaVersion { get; init; } = 2;
    public string Provider { get; init; } = "MiniMax";
    public string DoubaoVoiceId { get; init; } = "zh_female_vv_uranus_bigtts";
    public List<VoicePreset> DoubaoVoices { get; init; } = [new("Vivi · 豆包女声", "zh_female_vv_uranus_bigtts")];
    [System.Text.Json.Serialization.JsonIgnore] public string ActiveVoiceId => Provider == "Doubao" ? DoubaoVoiceId : VoiceId;
    [System.Text.Json.Serialization.JsonIgnore] public List<VoicePreset> ActiveVoices => Provider == "Doubao" ? DoubaoVoices : Voices;
    [System.Text.Json.Serialization.JsonIgnore] public string ActiveModel => Provider == "Doubao" ? "seed-tts-2.0" : Model;
    [System.Text.Json.Serialization.JsonIgnore] public string ActiveEndpoint => Provider == "Doubao" ? Type2Voice.Core.DoubaoProvider.Endpoint : Endpoint;
    public string DeviceId { get; init; } = "CABLE Input";
    public string VoiceId { get; init; } = "Chinese (Mandarin)_Crisp_Girl";
    public string OutputLanguage { get; init; } = "Chinese";
    public double Speed { get; init; } = 1;
    public double Volume { get; init; } = 1;
    public string Model { get; init; } = "speech-2.8-turbo";
    public string Endpoint { get; init; } = "wss://api.minimaxi.com/ws/v1/t2a_v2";
    public List<VoicePreset> Voices { get; init; } = [new("清脆女声", "Chinese (Mandarin)_Crisp_Girl"), new("温暖闺蜜", "Chinese (Mandarin)_Warm_Bestie"), new("男播报", "audiobook_male_1"), new("女播报", "audiobook_female_1")];
    public List<PhrasePreset> Phrases { get; init; } = [new("收到"), new("不赖"), new("不行"), new("我靠")];
    public void Validate()
    {
        if (SchemaVersion != 2) throw new ArgumentException("不支持此设置版本。");
        if (Provider is not ("MiniMax" or "Doubao")) throw new ArgumentException("请选择 MiniMax 或豆包语音服务。");
        if (DoubaoVoices == null || DoubaoVoices.Count is < 1 or > 100 || DoubaoVoices.Any(v => v == null || string.IsNullOrWhiteSpace(v.Name) || string.IsNullOrWhiteSpace(v.Id) || v.Name.Length > 80 || v.Id.Length > 256) ||
            DoubaoVoices.Select(v => v.Id).Distinct(StringComparer.Ordinal).Count() != DoubaoVoices.Count || !DoubaoVoices.Any(v => v.Id == DoubaoVoiceId)) throw new ArgumentException("豆包音色列表无效，默认音色必须在列表中。");
        if (!OutputLanguages.All.Any(x => x.Code == OutputLanguage)) throw new ArgumentException("输出语言仅支持中文、日文和英文。");
        if (!double.IsFinite(Speed) || Speed is < .5 or > 2 || !double.IsFinite(Volume) || Volume is < 0 or > 1.5)
            throw new ArgumentException("语速范围为 0.5–2.0，音量范围为 0–150%。");
        if (Voices == null || Voices.Count is < 1 or > 100 || Voices.Any(v => v == null || string.IsNullOrWhiteSpace(v.Name) || string.IsNullOrWhiteSpace(v.Id) || v.Name.Length > 80 || v.Id.Length > 256))
            throw new ArgumentException("请保留至少一个有效音色，名称和 Voice ID 不能为空。");
        if (Voices.Select(v => v.Id).Distinct(StringComparer.Ordinal).Count() != Voices.Count || !Voices.Any(v => v.Id == VoiceId))
            throw new ArgumentException("音色 ID 不能重复，默认音色必须在列表中。");
        if (Phrases == null || Phrases.Count > 24 || Phrases.Any(p => p == null || string.IsNullOrWhiteSpace(p.Text) || p.Text.Length > 500))
            throw new ArgumentException("最多 24 条快捷短语，每条不超过 500 字。");
        if (string.IsNullOrWhiteSpace(DeviceId)) throw new ArgumentException("请选择音频输出设备。");
        new Type2Voice.Core.SpeechRequest("校验", VoiceId, Model, Speed, Endpoint: Endpoint).Validate();
    }
}
