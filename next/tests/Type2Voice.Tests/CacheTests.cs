using Type2Voice.Core;

namespace Type2Voice.Tests;

public sealed class CacheTests : IDisposable
{
    private readonly string path = Path.Combine(Path.GetTempPath(), "t2v-test-" + Guid.NewGuid());
    private static SpeechRequest Request => new("你好", "voice");

    [Fact]
    public async Task CompleteAudioSurvivesReopenAndSettingsChangesMiss()
    {
        var cache = new PhraseCache(path);
        await cache.StoreAsync(Request, new float[] { -.5f, 0, .5f }, CancellationToken.None);
        var reopened = new PhraseCache(path);
        Assert.Equal(new float[] { -.5f, 0, .5f }, await reopened.TryReadAsync(Request, default));
        Assert.Null(await reopened.TryReadAsync(Request with { Speed = 1.2 }, default));
        Assert.Null(await reopened.TryReadAsync(Request with { Voice = "other" }, default));
        Assert.Null(await reopened.TryReadAsync(Request with { Endpoint = "wss://api.minimax.io/ws/v1/t2a_v2" }, default));
    }

    [Fact]
    public async Task TruncatedOrModifiedFileIsNeverPlayed()
    {
        var cache = new PhraseCache(path);
        await cache.StoreAsync(Request, new float[] { 0, .2f }, default);
        var file = Directory.GetFiles(path, "*.pcmcache").Single();
        var bytes = await File.ReadAllBytesAsync(file);
        bytes[^1] ^= 0x40;
        await File.WriteAllBytesAsync(file, bytes);
        Assert.Null(await cache.TryReadAsync(Request, default));
    }

    [Fact]
    public async Task CancellationPublishesNoEntry()
    {
        var cache = new PhraseCache(path);
        using var cts = new CancellationTokenSource(); cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cache.StoreAsync(Request, new float[100], cts.Token));
        Assert.Null(await cache.TryReadAsync(Request, default));
    }

    [Fact]
    public async Task OversizeAudioIsNotCached()
    {
        var cache = new PhraseCache(path, maxBytes: 1000);
        await cache.StoreAsync(Request, new float[1000], default);
        Assert.Null(await cache.TryReadAsync(Request, default));
    }

    [Fact]
    public async Task QuotaEvictsEnoughVictimsAndKeepsNewestEntry()
    {
        var cache = new PhraseCache(path, maxBytes: 300);
        await cache.StoreAsync(Request with { Text = "first" }, new float[10], default);
        await cache.StoreAsync(Request with { Text = "second" }, new float[10], default);
        foreach (var file in Directory.GetFiles(path)) File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(-1));
        await cache.StoreAsync(Request with { Text = "newest" }, new float[50], default);
        Assert.True(new DirectoryInfo(path).GetFiles("*.pcmcache").Sum(x => x.Length) <= 300);
        Assert.Equal(new float[50], await cache.TryReadAsync(Request with { Text = "newest" }, default));
    }

    public void Dispose() { if (Directory.Exists(path)) Directory.Delete(path, true); }
}
