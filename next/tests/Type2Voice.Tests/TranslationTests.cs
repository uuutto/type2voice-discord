using System.Net;
using System.Text;
using System.Text.Json;
using Type2Voice.Core;

namespace Type2Voice.Tests;

public sealed class TranslationTests
{
    [Fact]
    public async Task DoubaoSynthesisDoesNotReceiveMiniMaxTranslationCredentials()
    {
        var handler = new ReplyHandler("{\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"content\":\"Wait.\"}}]}");
        using var client = new HttpClient(handler);
        await new MiniMaxTextTranslator(client, "test", "wss://api.minimax.io/ws/v1/t2a_v2").TranslateAsync(
            new("等一下", "v", "seed-tts-2.0", Language:"English", Endpoint:DoubaoProvider.Endpoint), default);
        Assert.Equal("https://api.minimax.io/v1/chat/completions", handler.Url);
    }
    [Fact]
    public async Task ChineseBypassesTranslationAndForeignTextIsPassedToStreamingTts()
    {
        var tts = new TextRecordingProvider(); var translator = new FixedTranslator();
        var provider = new TranslatingTtsProvider(tts, translator);
        await foreach (var _ in provider.SynthesizeAsync(new("你好", "v"), default)) { }
        Assert.Equal("你好", tts.Requests[0].Text); Assert.Equal(0, translator.Calls);
        await foreach (var _ in provider.SynthesizeAsync(new("你好", "v", Language: "Japanese"), default)) { }
        Assert.Equal("こんにちは。", tts.Requests[1].Text); Assert.Equal("Japanese", tts.Requests[1].Language);
        Assert.Equal(1, translator.Calls);
    }
    [Theory]
    [InlineData("收到", "English", "Got it.")]
    [InlineData("不赖", "Japanese", "悪くない。")]
    [InlineData("不行", "English", "That won't work.")]
    [InlineData("我靠", "Japanese", "マジかよ！")]
    public async Task DefaultPhrasesHaveLocalTranslationsWithoutNetwork(string text, string language, string expected)
    {
        using var client = new HttpClient(new FailIfNetworkCalled());
        Assert.Equal(expected, await new MiniMaxTextTranslator(client, "").TranslateAsync(new(text, "v", Language: language), default));
    }
    [Fact]
    public async Task OnlineTranslationUsesOfficialSameRegionAndOnlyFinalContent()
    {
        var handler = new ReplyHandler("{\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"content\":\"Wait for me.\",\"reasoning_content\":\"never read this\"}}],\"base_resp\":{\"status_code\":0}}");
        using var client = new HttpClient(handler);
        var translated = await new MiniMaxTextTranslator(client, "test-key").TranslateAsync(new("等我一下", "v", Language: "English"), default);
        Assert.Equal("Wait for me.", translated);
        Assert.Equal("https://api.minimaxi.com/v1/chat/completions", handler.Url);
        using var request = JsonDocument.Parse(handler.Body!);
        Assert.Equal("MiniMax-M3.1-Flash", request.RootElement.GetProperty("model").GetString());
        Assert.Equal("low", request.RootElement.GetProperty("reasoning_effort").GetString());
        Assert.Equal("等我一下", request.RootElement.GetProperty("messages")[1].GetProperty("content").GetString());
    }
    [Theory]
    [InlineData("{\"choices\":[{\"finish_reason\":\"length\",\"message\":{\"content\":\"cut off\"}}]}")]
    [InlineData("{\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"content\":\"\",\"reasoning_content\":\"reasoning only\"}}]}")]
    [InlineData("{\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"content\":\"<think>unfinished\"}}]}")]
    [InlineData("{\"base_resp\":{\"status_code\":1004}}")]
    public async Task InvalidTranslationIsNeverSynthesized(string json)
    {
        using var client = new HttpClient(new ReplyHandler(json)); var tts = new TextRecordingProvider();
        var provider = new TranslatingTtsProvider(tts, new MiniMaxTextTranslator(client, "test"));
        await Assert.ThrowsAsync<TranslationException>(async () => { await foreach (var _ in provider.SynthesizeAsync(new("测试文本", "v", Language:"English"), default)) { } });
        Assert.Empty(tts.Requests);
    }
    [Fact]
    public async Task StopDuringTranslationCancelsWithoutStartingTts()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var translator = new WaitingTranslator(entered); var tts = new TextRecordingProvider();
        var path = Path.Combine(Path.GetTempPath(), "t2v-translate-" + Guid.NewGuid());
        await using var coordinator = new SpeechCoordinator(new TranslatingTtsProvider(tts, translator), new RecordingSink(), new PhraseCache(path));
        var speech = coordinator.SpeakAsync(new("等我", "v", Language:"English")); await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        coordinator.Stop(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => speech.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Empty(tts.Requests);
        if (Directory.Exists(path)) Directory.Delete(path, true);
    }
    [Fact]
    public async Task TranslatedAudioCachesByOriginalTextAndLanguageAndReplaysOffline()
    {
        var path = Path.Combine(Path.GetTempPath(), "t2v-language-cache-" + Guid.NewGuid());
        var request = new SpeechRequest("收到", "v", Language:"English", TranslationProfile:MiniMaxTextTranslator.Profile);
        var cache = new PhraseCache(path);
        try
        {
            var tts = new TextRecordingProvider(); using var client = new HttpClient(new FailIfNetworkCalled());
            await using (var coordinator = new SpeechCoordinator(new TranslatingTtsProvider(tts, new MiniMaxTextTranslator(client, "")), new RecordingSink(), cache))
                await coordinator.SpeakAsync(request);
            Assert.Equal("Got it.", tts.Requests.Single().Text);
            Assert.Null(await cache.TryReadAsync(request with { Language = "Japanese" }, default));
            await using var offline = new SpeechCoordinator(new FailingProvider(), new RecordingSink(), cache);
            Assert.True((await offline.SpeakAsync(request)).CacheHit);
        }
        finally { if (Directory.Exists(path)) Directory.Delete(path, true); }
    }
    private sealed class FailIfNetworkCalled : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => throw new InvalidOperationException("Unexpected network call");
    }
    private sealed class ReplyHandler(string body) : HttpMessageHandler
    {
        public string? Url { get; private set; }
        public string? Body { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Url = request.RequestUri!.ToString(); Body = await request.Content!.ReadAsStringAsync(token);
            return new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
    private sealed class FixedTranslator : ITextTranslator
    {
        public int Calls;
        public Task<string> TranslateAsync(SpeechRequest request, CancellationToken token) { Calls++; return Task.FromResult("こんにちは。"); }
    }
    private sealed class WaitingTranslator(TaskCompletionSource entered) : ITextTranslator
    {
        public async Task<string> TranslateAsync(SpeechRequest request, CancellationToken token) { entered.SetResult(); await Task.Delay(Timeout.Infinite, token); return "never"; }
    }
    private sealed class TextRecordingProvider : ITtsProvider
    {
        public List<SpeechRequest> Requests { get; } = [];
        public async IAsyncEnumerable<PcmChunk> SynthesizeAsync(SpeechRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
        { Requests.Add(request); yield return new(new float[] { .1f }, new(24000)); await Task.CompletedTask; }
    }
}
