using System;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GrabbySlappy;

/// <summary>What the sync server says, a message at a time, however many pieces it comes in. No game in here (tests/SyncMessages).</summary>
/// <param name="most">Bytes one may have: a longer one is read to its end and left out, the connection stays.</param>
internal sealed class SyncMessages(WebSocket socket, int most = SyncMessages.Most) {
    internal const int Most = 128 * 1024;   // (a pair's state is 8 KB at most, a list of everyone's a few times that)
    private byte[] buffer = new byte[Math.Min(16 * 1024, most)];

    /// <summary>The next one. Empty: one that isn't for us (too long, or no text). Null: the connection was closed.</summary>
    internal async Task<string?> Next(CancellationToken token) {
        var length = 0;
        var tooLong = false;
        while(true) {
            if(length == buffer.Length) {
                if(length < most) Array.Resize(ref buffer, Math.Min(length * 2, most));
                else (length, tooLong) = (0, true);
            }
            var piece = await socket.ReceiveAsync(new ArraySegment<byte>(buffer, length, buffer.Length - length), token);
            if(piece.MessageType == WebSocketMessageType.Close) return null;
            length += piece.Count;
            if(piece.EndOfMessage) return tooLong || piece.MessageType != WebSocketMessageType.Text ? string.Empty : Encoding.UTF8.GetString(buffer, 0, length);
        }
    }
}