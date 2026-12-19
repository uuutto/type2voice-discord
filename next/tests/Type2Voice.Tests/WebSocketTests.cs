using System.Net.WebSockets;
using System.Text;
using Type2Voice.Core;

namespace Type2Voice.Tests;

public sealed class WebSocketTests
{
    [Fact]
    public async Task FragmentedUtf8JsonIsDecodedOnlyAfterEndOfMessage()
    {
        var bytes = Encoding.UTF8.GetBytes("{\"text\":\"你好\"}");
        using var socket = new FragmentSocket(bytes[..11], bytes[11..]);
        Assert.Equal("{\"text\":\"你好\"}", await WebSocketMessages.ReceiveAsync(socket, 100, default));
    }

    [Fact]
    public async Task OversizeServerMessageIsRejected()
    {
        using var socket = new FragmentSocket(new byte[8], new byte[8]);
        await Assert.ThrowsAsync<InvalidDataException>(() => WebSocketMessages.ReceiveAsync(socket, 10, default));
    }

    [Fact]
    public async Task CloseBeforeTerminalEventIsAnError()
    {
        using var socket = new FragmentSocket();
        await Assert.ThrowsAsync<InvalidDataException>(() => WebSocketMessages.ReceiveAsync(socket, 100, default));
    }
}

internal sealed class FragmentSocket(params byte[][] parts) : WebSocket
{
    private readonly Queue<byte[]> parts = new(parts);
    public override WebSocketCloseStatus? CloseStatus => null;
    public override string? CloseStatusDescription => null;
    public override WebSocketState State => WebSocketState.Open;
    public override string? SubProtocol => null;
    public override void Abort() { }
    public override Task CloseAsync(WebSocketCloseStatus status, string? description, CancellationToken token) => Task.CompletedTask;
    public override Task CloseOutputAsync(WebSocketCloseStatus status, string? description, CancellationToken token) => Task.CompletedTask;
    public override void Dispose() { }
    public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType type, bool endOfMessage, CancellationToken token) => Task.CompletedTask;
    public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken token)
    {
        if (parts.Count == 0) return Task.FromResult(new WebSocketReceiveResult(0, WebSocketMessageType.Close, true));
        var part = parts.Dequeue(); part.CopyTo(buffer.Array!, buffer.Offset);
        return Task.FromResult(new WebSocketReceiveResult(part.Length, WebSocketMessageType.Text, parts.Count == 0));
    }
}
