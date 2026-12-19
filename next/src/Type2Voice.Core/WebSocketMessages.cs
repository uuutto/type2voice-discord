using System.Net.WebSockets;
using System.Text;

namespace Type2Voice.Core;

public static class WebSocketMessages
{
    public static async Task<string> ReceiveAsync(WebSocket socket, int maxBytes, CancellationToken cancellationToken)
    {
        using var message = new MemoryStream();
        var buffer = new byte[8192];
        while (true)
        {
            var result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken);
            if (result.MessageType != WebSocketMessageType.Text) throw new InvalidDataException("Server closed or sent a non-text message before task_finished.");
            if (message.Length + result.Count > maxBytes) throw new InvalidDataException("Server message exceeds the configured limit.");
            message.Write(buffer, 0, result.Count);
            if (result.EndOfMessage) return new UTF8Encoding(false, true).GetString(message.GetBuffer(), 0, (int)message.Length);
        }
    }
}
