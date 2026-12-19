using System.IO.Compression;
using System.Text.Json;
using NAudio.Wave;
using Type2Voice.Windows;

namespace Type2Voice.Tests;

public sealed class StudioStoreTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("type2voice-存储-");
    private string Data => Path.Combine(root.FullName, "data");
    private string Backup => Path.Combine(root.FullName, "backup.zip");
    private string Restored => Path.Combine(root.FullName, "restored");
    private const string State = """{"history":["it's 😊","漢字"]}""";

    [Fact]
    public void ReopenPreservesStateAndDeduplicatesExactAudio()
    {
        string id;
        float[] clip = [-.42f, 0, .75f];
        using (var store = new StudioStore(Data))
        {
            Assert.Null(store.ReadState());
            store.SaveState("{}");
            store.SaveState(State);
            id = store.Put(clip);
        }
        using var next = new StudioStore(Data);
        Assert.Equal(State, next.ReadState());
        Assert.Equal(clip, next.Read(id));
        Assert.Equal(12, next.Size(id));
        Assert.Equal(id, next.Put(clip));
        Assert.Single(Directory.GetFiles(Data, "*.f32", SearchOption.AllDirectories));
    }

    [Fact]
    public void InvalidStateCannotReplaceLastSavedObject()
    {
        using var store = new StudioStore(Data);
        store.SaveState(State);
        Assert.Throws<InvalidDataException>(() => store.SaveState("""{"incomplete":"""));
        Assert.Throws<InvalidDataException>(() => store.SaveState("[]"));
        Assert.Equal(State, store.ReadState());
    }

    [Fact]
    public void SnapshotExcludesDeletedRecordingsBeforeCollection()
    {
        using var store = new StudioStore(Data);
        var old = store.Put([.1f]);
        var pinned = store.Put([.2f]);
        store.SaveState(JsonSerializer.Serialize(new { quick = new[] { new { key = pinned } } }));
        store.Backup(Backup, Presentation.StudioProfile.Retained);
        StudioStore.Restore(Backup, Restored);
        using var restored = new StudioStore(Restored);
        Assert.Equal(0, restored.Size(old));
        Assert.Equal(4, restored.Size(pinned));
        Assert.Equal(4, store.Size(old));
    }

    [Fact]
    public void CollectAfterClearingHistoryKeepsFavoritesAndPinnedClips()
    {
        using var store = new StudioStore(Data);
        var old = store.Put([.1f]);
        var favorite = store.Put([.2f]);
        var pinned = store.Put([.3f]);
        var other = Path.Combine(Data, "unrelated.wav");
        File.WriteAllText(other, "unrelated");
        store.Collect([favorite, pinned, favorite]);
        Assert.Equal(0, store.Size(old));
        Assert.Throws<FileNotFoundException>(() => store.Read(old));
        Assert.Equal(new[] { .2f }, store.Read(favorite));
        Assert.Equal(new[] { .3f }, store.Read(pinned));
        Assert.Equal(2, Directory.GetFiles(Data, "*.f32", SearchOption.AllDirectories).Length);
        store.Collect([]);
        Assert.Empty(Directory.GetFiles(Data, "*.f32", SearchOption.AllDirectories));
        Assert.Equal("unrelated", File.ReadAllText(other));
    }

    [Fact]
    public void ImportDownmixesAndResamplesStereoAndExportWritesMonoWave()
    {
        var source = Path.Combine(root.FullName, "立体声.WAV");
        using (var writer = new WaveFileWriter(source, new WaveFormat(48000, 16, 2)))
        {
            for (var i = 0; i < 4800; i++)
            {
                writer.WriteSample(.75f);
                writer.WriteSample(-.25f);
            }
        }
        using var store = new StudioStore(Data);
        var id = store.Import(source);
        var clip = store.Read(id);
        Assert.InRange(clip.Length, 2398, 2402);
        Assert.InRange(clip[100], .249f, .251f);
        File.Delete(source);
        store.Export(id, source);
        using var result = new AudioFileReader(source);
        Assert.Equal(24000, result.WaveFormat.SampleRate);
        Assert.Equal(1, result.WaveFormat.Channels);
        var exported = new float[clip.Length];
        Assert.Equal(clip.Length, result.Read(exported, 0, exported.Length));
        Assert.InRange(exported[100], .249f, .251f);
    }

    [Fact]
    public void Mp3ImportDecodesAndKeepsAudioAfterOriginalIsRemoved()
    {
        var source = Path.Combine(root.FullName, "测试.MP3");
        // Synthetic 440 Hz tone, 200 ms, MPEG 2.5 Layer III, mono 8 kHz.
        File.WriteAllBytes(source, Convert.FromBase64String("""
            /+MYxAANCAbiWUEAApI0JeB/wBg+D4Ph8EAQBAEMH+fB8+gcCAYy79QIHJz//xOCGoEw/icEHVAMP5MEOAz/DHSqgYGGGAAB
            /+MYxAYOgPas8ZQoAJF4mjH/LpMmRNf4yxMgFNAxNNAArQ0JTA0h0d4RAodMY3/4iHQ6YPB4p3+VEQVBURHv/BX//9f4GAGA
            /+MYxAcOgM40AZcQAHkBjkJcEBghQEpAwBAEfAw3A0NAwIcCVgYCKCTAYVYaWAYBeBBRXxvj////9v//////6P//33mozNSu
            /+MYxAgOoSqgAZk4ADX//8zr5RGIQ66XxE1/4rYfQ6KHzZGhkgsz/9GPPdgHAtChEbD/+Z/OHSjBUr/7Aqhg+sQnz6N4KtVs
            /+MYxAgOSMpQAc8YAWy9exaPk8hz3DEnldOpSCi4qJtQ1QxfBTqGx06dKhiwnz6N4T6NuKC4grgo6Ed0V0VVTEFNRTMuMTAx
            """));
        using var store = new StudioStore(Data);
        var id = store.Import(source);
        File.Delete(source);
        var clip = store.Read(id);
        Assert.InRange(clip.Length, 4600, 8800); // Different Windows decoders trim different amounts of padding.
        Assert.Contains(clip, sample => sample > .05f);
    }

    [Fact]
    public void InterruptedRegistrationLeavesNoPermanentOrphanAfterCollection()
    {
        using var store = new StudioStore(Data);
        var id = store.Put([.5f]);
        var file = Directory.GetFiles(Data, "*.f32", SearchOption.AllDirectories).Single();
        var clip = File.ReadAllBytes(file);
        store.Collect([]);
        File.WriteAllBytes(file, clip); // Simulate a stop between file publication and the SQLite insert.
        var foreign = Path.Combine(Path.GetDirectoryName(file)!, "unmanaged.f32");
        File.WriteAllBytes(foreign, clip);
        store.Collect([]);
        Assert.False(File.Exists(file));
        Assert.True(File.Exists(foreign));
        Assert.Equal(0, store.Size(id));
    }

    [Fact]
    public void CorruptAudioAndInvalidIdsAreNeverPlayed()
    {
        using var store = new StudioStore(Data);
        Assert.Throws<InvalidDataException>(() => store.Put([float.NaN]));
        Assert.Throws<InvalidDataException>(() => store.Read("../outside"));
        var id = store.Put([.5f]);
        File.WriteAllBytes(Directory.GetFiles(Data, "*.f32", SearchOption.AllDirectories).Single(), new byte[4]);
        Assert.Throws<InvalidDataException>(() => store.Read(id));
        Assert.Equal(id, store.Put([.5f]));
        Assert.Equal(new[] { .5f }, store.Read(id));
    }

    [Fact]
    public void LiveBackupRestoresOnlyRegisteredAudioAndSavedState()
    {
        using var store = new StudioStore(Data);
        File.WriteAllText(Path.Combine(Data, "private.txt"), "unrelated");
        var id = store.Put([.4f]);
        store.SaveState(State);
        store.Backup(Backup);
        store.SaveState("{}");
        store.Collect([]);
        StudioStore.Restore(Backup, Restored);
        using var copy = new StudioStore(Restored);
        Assert.Equal(State, copy.ReadState());
        Assert.Equal(new[] { .4f }, copy.Read(id));
        Assert.False(File.Exists(Path.Combine(Restored, "private.txt")));
        Assert.Throws<IOException>(() => StudioStore.Restore(Backup, Data));
        Assert.Equal("{}", store.ReadState());
    }

    [Theory]
    [InlineData("traversal")]
    [InlineData("missing")]
    [InlineData("altered")]
    [InlineData("duplicate")]
    [InlineData("state")]
    [InlineData("oversize")]
    [InlineData("manifest")]
    public void InvalidArchivesPublishNothing(string damage)
    {
        using var store = new StudioStore(Data);
        store.Put([.4f]);
        store.SaveState(State);
        store.Backup(Backup);
        using (var zip = ZipFile.Open(Backup, ZipArchiveMode.Update))
        {
            var clip = zip.Entries.Single(x => x.Name.EndsWith(".f32", StringComparison.Ordinal));
            switch (damage)
            {
                case "traversal": zip.CreateEntry("../outside").Open().Dispose(); break;
                case "missing": clip.Delete(); break;
                case "altered": using (var stream = clip.Open()) stream.WriteByte(0); break;
                case "duplicate": zip.CreateEntry(clip.FullName).Open().Dispose(); break;
                case "state": using (var stream = zip.GetEntry("state.json")!.Open()) stream.WriteByte(0); break;
                case "oversize": using (var stream = zip.GetEntry("state.json")!.Open()) stream.SetLength(9 * 1024 * 1024); break;
                case "manifest": using (var stream = zip.GetEntry("manifest.json")!.Open()) stream.WriteByte(0); break;
            }
        }
        Assert.Throws<InvalidDataException>(() => StudioStore.Restore(Backup, Restored));
        Assert.False(Directory.Exists(Restored));
        Assert.False(File.Exists(Path.Combine(root.FullName, "outside")));
    }

    [Fact]
    public void BrokenClipDoesNotReplaceExistingBackup()
    {
        using var store = new StudioStore(Data);
        var id = store.Put([.25f]);
        store.Backup(Backup);
        File.WriteAllBytes(Directory.GetFiles(Data, "*.f32", SearchOption.AllDirectories).Single(), new byte[4]);
        Assert.Throws<InvalidDataException>(() => store.Backup(Backup));
        StudioStore.Restore(Backup, Restored);
        using var copy = new StudioStore(Restored);
        Assert.Null(copy.ReadState());
        Assert.Equal(new[] { .25f }, copy.Read(id));
    }

    [Fact]
    public async Task ConcurrentCallersKeepEachClipIntact()
    {
        using var store = new StudioStore(Data);
        await Task.WhenAll(Enumerable.Range(1, 16).Select(i => Task.Run(() =>
        {
            var clip = new[] { i / 16f };
            var id = store.Put(clip);
            Assert.Equal(clip, store.Read(id));
        })));
    }

    public void Dispose() => root.Delete(recursive: true);
}
