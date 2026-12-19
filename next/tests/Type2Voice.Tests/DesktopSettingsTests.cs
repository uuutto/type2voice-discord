using Type2Voice.Presentation;

namespace Type2Voice.Tests;

public sealed class DesktopSettingsTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "t2v-settings-" + Guid.NewGuid());
    [Fact]
    public async Task LegacySettingsMigrateToRequestedPhrasesAndRemoveGlobalHotkeys()
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(Path.Combine(directory, "settings.json"), "{\"schemaVersion\":1,\"speed\":1.3,\"volume\":0.7,\"hotkeysEnabled\":true,\"phrases\":[{\"text\":\"old\",\"hotkey\":\"Ctrl+Alt+1\"}]}");
        var store = new SettingsStore(directory); var loaded = await store.LoadAsync();
        Assert.Equal(2, loaded.Settings.SchemaVersion);
        Assert.Equal(1.3, loaded.Settings.Speed); Assert.Equal(.7, loaded.Settings.Volume);
        Assert.Equal(new[] { "收到", "不赖", "不行", "我靠" }, loaded.Settings.Phrases.Select(p => p.Text));
        await store.SaveAsync(loaded.Settings);
        Assert.DoesNotContain("hotkey", (await File.ReadAllTextAsync(Path.Combine(directory, "settings.json"))).ToLowerInvariant());
    }
    [Fact]
    public void UnsupportedOutputLanguageIsRejected()
        => Assert.Throws<ArgumentException>(() => (new DesktopSettings { OutputLanguage = "French" }).Validate());
    [Fact]
    public async Task SettingsSurviveRestartAndBackupRecoversDamagedFile()
    {
        var store = new SettingsStore(directory);
        await store.SaveAsync(new DesktopSettings { Speed = 1.3, Volume = .6 });
        await store.SaveAsync(new DesktopSettings { Speed = 1.7 });
        Assert.Equal(1.7, (await new SettingsStore(directory).LoadAsync()).Settings.Speed);
        await File.WriteAllTextAsync(Path.Combine(directory, "settings.json"), "{broken");
        var recovered = await new SettingsStore(directory).LoadAsync();
        Assert.Equal(1.3, recovered.Settings.Speed);
        Assert.Equal(.6, recovered.Settings.Volume);
        Assert.NotNull(recovered.Warning);
    }
    [Fact]
    public async Task NewerSettingsSchemaIsPreservedRatherThanOverwritten()
    {
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, "settings.json"); await File.WriteAllTextAsync(file, "{\"schemaVersion\":99}");
        var store = new SettingsStore(directory); var result = await store.LoadAsync();
        Assert.NotNull(result.Warning);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(new()));
        Assert.Equal("{\"schemaVersion\":99}", await File.ReadAllTextAsync(file));
    }
    [Theory]
    [InlineData(0.4, 1)] [InlineData(2.1, 1)] [InlineData(1, -1)] [InlineData(1, double.NaN)]
    public void InvalidAudioSettingsAreRejected(double speed, double volume)
        => Assert.ThrowsAny<ArgumentException>(() => (new DesktopSettings { Speed = speed, Volume = volume }).Validate());
    [Fact]
    public void EquivalentDirectorySpellingCannotBypassSingleInstance()
    {
        var path = Path.Combine(Path.GetTempPath(), "t2v-directory");
        Assert.Equal(AppIdentity.InstanceKey(path), AppIdentity.InstanceKey(path + Path.DirectorySeparatorChar));
        Assert.Equal(AppIdentity.InstanceKey(path), AppIdentity.InstanceKey(path.ToUpperInvariant()));
    }
    public void Dispose() { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
}
