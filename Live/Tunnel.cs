using System.Buffers.Binary;
using System.Net.WebSockets;

namespace SentinelDuo;

// One full-duplex byte stream. The WebSocket relay transports TLS records.
// This adapter never interprets or accepts plaintext application messages.
internal sealed class Tunnel(WebSocket socket) : Stream
{
    // Keep individual messages small enough for peers behind fragmenting proxies.
    private const int ChunkSize = 2048;

    public override bool CanRead => true;
    public override bool CanWrite => true;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Flush() { }
    public override void Write(byte[] data, int offset, int count) => throw new NotSupportedException();
    public override int Read(byte[] data, int offset, int count) => throw new NotSupportedException();
    public override Task<int> ReadAsync(byte[] data, int offset, int count, CancellationToken token) =>
        ReadAsync(data.AsMemory(offset, count), token).AsTask();
    public override Task WriteAsync(byte[] data, int offset, int count, CancellationToken token) =>
        WriteAsync(data.AsMemory(offset, count), token).AsTask();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
    {
        if (buffer.IsEmpty) return 0;
        // A proxy can finish a fragmented message with an empty continuation.
        // Stay inside the original read deadline and bound runs of empty frames.
        int empty = 0;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var part = await socket.ReceiveAsync(buffer, token);
            if (part.MessageType != WebSocketMessageType.Binary) throw new EndOfStreamException();
            if (part.Count != 0) return part.Count;
            if (++empty >= 32) throw new InvalidDataException();
        }
    }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default)
    {
        while (buffer.Length > 0)
        {
            var size = Math.Min(buffer.Length, ChunkSize);
            await socket.SendAsync(buffer[..size], WebSocketMessageType.Binary, true, token);
            buffer = buffer[size..];
        }
    }
}

// The next document replaces the old one in its entirety, including removed
// categories. TLS ensures order and integrity. Every reconnect starts afresh.
internal static class LiveFrame
{
    internal const int Max = 240_000;
    internal const int Header = 13;
    internal const byte Update = 1, Ping = 2, Goodbye = 3;

    internal static byte[] Pack(ReadOnlySpan<byte> old, ReadOnlySpan<byte> current)
    {
        if (current.Length is <= 0 or > Max) throw new InvalidDataException();
        var common = Math.Min(old.Length, current.Length);
        int prefix = 0, suffix = 0;
        while (prefix < common && current[prefix] == old[prefix]) prefix++;
        while (prefix + suffix < common && current[^(suffix + 1)] == old[^(suffix + 1)]) suffix++;
        int changed = current.Length - prefix - suffix;
        var body = new byte[changed + Header];
        body[0] = Update;
        BinaryPrimitives.WriteInt32BigEndian(body.AsSpan(1), prefix);
        BinaryPrimitives.WriteInt32BigEndian(body.AsSpan(5), suffix);
        BinaryPrimitives.WriteInt32BigEndian(body.AsSpan(9), changed);
        current.Slice(prefix, changed).CopyTo(body.AsSpan(Header));
        return body;
    }

    internal static async Task<byte[]> Unpack(Stream stream, byte[] old, CancellationToken token)
    {
        var head = new byte[Header - 1];
        await stream.ReadExactlyAsync(head, token);
        int prefix = BinaryPrimitives.ReadInt32BigEndian(head);
        int suffix = BinaryPrimitives.ReadInt32BigEndian(head.AsSpan(4));
        int changed = BinaryPrimitives.ReadInt32BigEndian(head.AsSpan(8));
        if (prefix < 0 || prefix > old.Length || suffix < 0 || suffix > old.Length - prefix ||
            changed < 0 || changed > Max - prefix - suffix || prefix + suffix + changed == 0)
            throw new InvalidDataException();
        var next = new byte[prefix + suffix + changed];
        old.AsSpan(0, prefix).CopyTo(next);
        old.AsSpan(old.Length - suffix).CopyTo(next.AsSpan(prefix + changed));
        await stream.ReadExactlyAsync(next.AsMemory(prefix, changed), token);
        return next;
    }
}
