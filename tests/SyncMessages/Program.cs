using System;
using System.IO;
using System.IO.Pipelines;
using System.Linq;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GrabbySlappy.Tests;

// What the sync server says (source/SyncMessages.cs), over a real web socket with no network under it.
internal static class Program {
    private static int failed;

    private static void Check(string what, bool ok, object? saw = null) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(saw == null ? "" : $": {saw}")}");
        if(!ok) failed++;
    }

    /// <summary>One end of a line: reads what the other writes.</summary>
    private sealed class End(Stream reads, Stream writes) : Stream {
        public override ValueTask<int> ReadAsync(Memory<byte> into, CancellationToken token = default) => reads.ReadAsync(into, token);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> from, CancellationToken token = default) => writes.WriteAsync(from, token);
        public override Task FlushAsync(CancellationToken token) => writes.FlushAsync(token);
        public override void Flush() => writes.Flush();
        public override int Read(byte[] into, int at, int count) => reads.Read(into, at, count);
        public override void Write(byte[] from, int at, int count) => writes.Write(from, at, count);
        public override bool CanRead => true;
        public override bool CanWrite => true;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    private static async Task<int> Main() {
        using var late = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = late.Token;
        Pipe there = new(new PipeOptions(pauseWriterThreshold: 0)), back = new(new PipeOptions(pauseWriterThreshold: 0));
        using var server = WebSocket.CreateFromStream(new End(back.Reader.AsStream(), there.Writer.AsStream()), new WebSocketCreationOptions { IsServer = true });
        using var ours = WebSocket.CreateFromStream(new End(there.Reader.AsStream(), back.Writer.AsStream()), new WebSocketCreationOptions());
        var messages = new SyncMessages(ours);

        async Task Say(string text, int pieces = 1, WebSocketMessageType type = WebSocketMessageType.Text) {
            var bytes = Encoding.UTF8.GetBytes(text);
            for(var i = 0; i < pieces; i++) await server.SendAsync(bytes.AsMemory(bytes.Length * i / pieces, bytes.Length * (i + 1) / pieces - bytes.Length * i / pieces), type, i == pieces - 1, token);
        }
        static string Long(int length) => string.Concat(Enumerable.Range(0, length).Select(i => (char)('a' + i % 26)));

        foreach(var (length, pieces) in new[] { (10, 1), (10, 3), (16 * 1024 - 1, 1), (16 * 1024, 1), (16 * 1024 + 1, 1), (40_000, 7), (SyncMessages.Most, 1), (SyncMessages.Most, 5), (20, 1) }) {
            var said = Long(length);
            await Say(said, pieces);
            Check($"{length} bytes in {pieces}", await messages.Next(token) == said);
        }
        await Say("ä€\U0001F600", 9);
        Check("letters cut in the middle", await messages.Next(token) == "ä€\U0001F600");
        foreach(var length in new[] { SyncMessages.Most + 1, SyncMessages.Most * 3 }) {
            await Say(Long(length), 4);
            await Say("after it");
            Check($"{length} bytes: left out", await messages.Next(token) == string.Empty);
            Check("...and the next is heard", await messages.Next(token) == "after it");
        }
        await Say("no text", 1, WebSocketMessageType.Binary);
        Check("not text: left out", await messages.Next(token) == string.Empty);
        await server.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", token);
        Check("closed: said so", await messages.Next(token) == null);
        Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
        return failed;
    }
}