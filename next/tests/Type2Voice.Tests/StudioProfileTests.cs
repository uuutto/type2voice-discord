using Type2Voice.Presentation;
using Type2Voice.Core;

namespace Type2Voice.Tests;

public class StudioProfileTests
{
    [Fact]
    public void MigrationPreservesCustomIdsAndIncludesBuiltinVoices()
    {
        var source = new DesktopSettings { Provider = "Doubao", DoubaoVoiceId = "custom", DoubaoVoices = [new("别名", "custom")], Speed = 1.2, Volume = .75, OutputLanguage = "Japanese" };
        var data = StudioProfile.Migrate(source);
        Assert.Equal("J", data["lang"]!.GetValue<string>());
        var rows = data["voices"]!.AsArray();
        Assert.Contains(rows, v => v!["vid"]!.GetValue<string>() == "zh_male_liufei_uranus_bigtts");
        Assert.Contains(rows, v => v!["vid"]!.GetValue<string>() == "zh_female_shuangkuaisisi_uranus_bigtts");
        var chosen = rows.Single(v => v!["id"]!.ToString() == data["voice"]!.ToString());
        Assert.Equal("custom", chosen!["vid"]!.ToString());
        Assert.Equal(75, chosen["vol"]!.GetValue<int>());
        Assert.Equal(1.2, chosen["speed"]!.GetValue<double>());
        Assert.Equal(4, data["quick"]!.AsArray().Count);
        Assert.Empty(data["history"]!.AsArray());
    }
    [Fact]
    public void RequestUsesChosenProviderAndIndependentTranslationIdentity()
    {
        var d = StudioProfile.Request("收到", "d", "vivi", "E", 1, "xx", "cn", "");
        Assert.Equal(DoubaoProvider.Endpoint, d.Endpoint);
        Assert.Equal("seed-tts-2.0", d.Model);
        Assert.Equal("English", d.Language);
        Assert.NotEqual(d, StudioProfile.Request("收到", "d", "vivi", "E", 1, "xx", "cn", "Okay"));
        Assert.Equal("wss://api.minimax.io/ws/v1/t2a_v2", StudioProfile.Request("好", "m", "m1", "C", 1, "speech-2.8-turbo", "io", "").Endpoint);
        Assert.Throws<ArgumentException>(() => StudioProfile.Request("你好", "l", "lu", "C", 1, "xx", "cn", ""));
    }
    [Fact]
    public void RestoreValidatesStructureAndPreservesThisComputersAudioRouting()
    {
        var state = StudioProfile.Migrate(new DesktopSettings());
        var config = state["config"]!.AsObject();
        config["monitor"] = true;
        var restored = StudioProfile.ReadBackup(state.ToJsonString(), "selected-output", "selected-phones");
        Assert.Equal("selected-output", restored["config"]!["output"]!.ToString());
        Assert.Equal("selected-phones", restored["config"]!["phones"]!.ToString());
        Assert.False(restored["config"]!["monitor"]!.GetValue<bool>());
        state["quick"] = null;
        Assert.Throws<InvalidDataException>(() => StudioProfile.ReadBackup(state.ToJsonString(), "", ""));
    }

    [Fact]
    public void FoldersAndPinnedClipsAreRetainedIndependentlyOfHistory()
    {
        var state = """{"history":[],"favs":[{"key":"one"}],"quick":[{"clip":{"key":"two"}}],"ready":{"key":"three"}}""";
        Assert.Equal(new[] { "one", "three", "two" }, StudioProfile.Retained(state).Order());
    }
}
