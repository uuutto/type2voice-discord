using System.Net;
using System.Text;
using System.Text.Json;
using Type2Voice.Core;
using Type2Voice.Presentation;

namespace Type2Voice.Tests;

public sealed class DoubaoTests
{
    private static SpeechRequest Request => new("收到", "zh_female_vv_uranus_bigtts", "seed-tts-2.0", Endpoint: DoubaoProvider.Endpoint);
    [Fact]
    public async Task StreamsPcmAcrossOddByteFramesAndUsesOfficialProtocol()
    {
        var handler = new ReplyHandler("{\"code\":0,\"data\":\"AQ==\"}\n{\"code\":0,\"data\":\"AAIA\"}\n{\"code\":20000000,\"message\":\"OK\"}\n");
        using var client = new HttpClient(handler);
        var samples = new List<float>();
        await foreach (var chunk in new DoubaoProvider(client, "test").SynthesizeAsync(Request with { Speed = 1.3 }, default)) samples.AddRange(chunk.Samples);
        Assert.Equal(new[] { 1 / 32768f, 2 / 32768f }, samples);
        Assert.Equal(DoubaoProvider.Endpoint, handler.Url);
        Assert.Equal("test", handler.Key); Assert.Equal("seed-tts-2.0", handler.Resource);
        using var json = JsonDocument.Parse(handler.Body!);
        var body = json.RootElement.GetProperty("req_params");
        Assert.Equal(30, body.GetProperty("audio_params").GetProperty("speech_rate").GetInt32());
        Assert.Equal("pcm", body.GetProperty("audio_params").GetProperty("format").GetString());
        Assert.Equal("收到", body.GetProperty("text").GetString());
    }
    [Theory]
    [InlineData("{\"code\":0,\"data\":\"AQACAA==\"}\n")]
    [InlineData("{\"code\":20000000}\n")]
    [InlineData("{\"code\":0,\"data\":\"AQ==\"}\n{\"code\":20000000}\n")]
    [InlineData("{\"code\":45000000,\"message\":\"secret must not be echoed\"}\n")]
    [InlineData("{\"code\":0,\"data\":\"not base64\"}\n")]
    [InlineData("invalid json\n")]
    public async Task IncompleteOrInvalidResponseCannotComplete(string body)
    {
        using var client = new HttpClient(new ReplyHandler(body));
        var error = await Assert.ThrowsAsync<InvalidDataException>(async () => { await foreach (var _ in new DoubaoProvider(client, "test").SynthesizeAsync(Request, default)) { } });
        Assert.DoesNotContain("secret", error.Message);
    }
    [Fact]
    public async Task CanceledRequestDoesNotStartNetwork()
    {
        var handler = new ReplyHandler(""); using var client = new HttpClient(handler); using var canceled = new CancellationTokenSource(); canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => { await foreach (var _ in new DoubaoProvider(client,"test").SynthesizeAsync(Request,canceled.Token)) { } });
        Assert.Null(handler.Url);
    }
    [Fact]
    public void ProviderSettingsKeepVoicesAndCacheIdentitiesSeparate()
    {
        var settings = new DesktopSettings(); settings.Validate();
        var doubao = settings with { Provider = "Doubao" }; doubao.Validate();
        Assert.Equal("Chinese (Mandarin)_Crisp_Girl", settings.ActiveVoiceId);
        Assert.Equal("zh_female_vv_uranus_bigtts", doubao.ActiveVoiceId);
        Assert.NotEqual(settings.ActiveEndpoint, doubao.ActiveEndpoint);
        Assert.Throws<ArgumentException>(() => (settings with { Provider = "unknown" }).Validate());
        Assert.Throws<ArgumentException>(() => (Request with { Endpoint = "https://example.com" }).Validate());
    }
    [Fact]
    public async Task FirstChunkIsAvailableBeforeCompletionAndCancelInterruptsPendingRead()
    {
        using var client = new HttpClient(new WaitingHandler()); using var cancellation = new CancellationTokenSource();
        await using var enumerator = new DoubaoProvider(client,"test").SynthesizeAsync(Request,cancellation.Token).GetAsyncEnumerator();
        Assert.True(await enumerator.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2)));
        var pending = enumerator.MoveNextAsync().AsTask(); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(2)));
    }
    [Fact]
    public async Task OversizedFrameIsRejected()
    {
        using var client = new HttpClient(new ReplyHandler(new string('x',2*1024*1024+1)));
        await Assert.ThrowsAsync<InvalidDataException>(async () => { await foreach (var _ in new DoubaoProvider(client,"test").SynthesizeAsync(Request,default)) { } });
    }
    [Fact]
    public async Task CacheSeparatesServicesEvenWithSameVoiceAndText()
    {
        var directory = Path.Combine(Path.GetTempPath(),"t2v-doubao-"+Guid.NewGuid());
        try
        {
            var cache=new PhraseCache(directory); await cache.StoreAsync(Request,[.1f,.2f],default);
            Assert.NotNull(await cache.TryReadAsync(Request,default));
            Assert.Null(await cache.TryReadAsync(Request with { Model="speech-2.8-turbo", Endpoint="wss://api.minimaxi.com/ws/v1/t2a_v2" },default));
        }
        finally { if(Directory.Exists(directory)) Directory.Delete(directory,true); }
    }
    private sealed class WaitingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content=new StreamContent(new WaitingStream()) });
    }
    private sealed class WaitingStream : Stream
    {
        private bool sent;
        public override bool CanRead=>true; public override bool CanSeek=>false; public override bool CanWrite=>false;
        public override long Length=>throw new NotSupportedException(); public override long Position { get=>throw new NotSupportedException(); set=>throw new NotSupportedException(); }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken cancellationToken=default)
        {
            if(!sent) { sent=true; var bytes=Encoding.UTF8.GetBytes("{\"code\":0,\"data\":\"AQACAA==\"}\n"); bytes.CopyTo(buffer); return bytes.Length; }
            await Task.Delay(Timeout.Infinite,cancellationToken); return 0;
        }
        public override int Read(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
        public override void Flush()=>throw new NotSupportedException(); public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();
        public override void SetLength(long value)=>throw new NotSupportedException(); public override void Write(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
    }
    private sealed class ReplyHandler(string body) : HttpMessageHandler
    {
        public string? Url, Key, Resource, Body;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Url=request.RequestUri!.ToString(); Key=request.Headers.GetValues("X-Api-Key").Single(); Resource=request.Headers.GetValues("X-Api-Resource-Id").Single();
            Body=await request.Content!.ReadAsStringAsync(token);
            return new(HttpStatusCode.OK) { Content=new StringContent(body,Encoding.UTF8,"application/json") };
        }
    }
}
