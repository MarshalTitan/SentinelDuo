using System.Net.WebSockets;
using System.Security.Cryptography;

namespace SentinelDuo;

internal static class LiveTests
{
    internal static void Run()
    {
        FragmentedTunnel().GetAwaiter().GetResult();
        static void Check(bool ok) { if (!ok) throw new Exception("Duo transport regression"); }
        Check(!LiveLink.ValidRelay("ws://relay.invalid/v1") && !LiveLink.ValidRelay("wss://secret@relay.invalid/v1") &&
              !LiveLink.ValidRelay("wss://relay.invalid/v1?code=x") && !LiveLink.ValidRelay("wss://relay.invalid/v1#x") &&
              !LiveLink.ValidRelay("wss://relay.invalid/v2") && LiveLink.ValidRelay("wss://relay.invalid/v1"));
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        using var host = LiveIdentity.Create(now, out var invite);
        using var guest = LiveIdentity.Join(invite, now)!;
        using var other = LiveIdentity.Create(now, out var different);
        Check(guest != null && invite != different && host.Room.SequenceEqual(guest.Room) &&
              !other.Room.SequenceEqual(host.Room));
        Check(LiveIdentity.Join(invite[..^1] + (invite[^1] == 'a' ? 'b' : 'a'), now) == null &&
              LiveIdentity.Join(invite, now + LiveIdentity.Lifetime) == null && LiveIdentity.Join(invite, now - 3600) == null);
        using var certificate = host.Certificate();
        using var wrong = other.Certificate();
        Check(guest!.Pinned(certificate) && !guest.Pinned(wrong));
        byte[] doc = RandomNumberGenerator.GetBytes(LiveFrame.Max);
        var modified = doc.ToArray();
        modified[432] ^= 1;
        foreach (byte[] fresh in new byte[][] { modified, doc[..1800], doc[..3], [7] })
        {
            var frame = LiveFrame.Pack(doc, fresh);
            using var stream = new MemoryStream(frame, 1, frame.Length - 1);
            Check(LiveFrame.Unpack(stream, doc, default).GetAwaiter().GetResult().SequenceEqual(fresh));
        }
        Check(LiveFrame.Pack(doc, modified).Length == LiveFrame.Header + 1);
        using var invalid = new MemoryStream(Enumerable.Repeat((byte)255, 12).ToArray());
        try
        {
            _ = LiveFrame.Unpack(invalid, doc, default).GetAwaiter().GetResult();
            throw new Exception("Invalid delta accepted");
        }
        catch (InvalidDataException) { }
        if (OperatingSystem.IsWindows())
        {
            var sample = RandomNumberGenerator.GetBytes(64);
            var sealedValue = LiveVault.Protect("a", sample);
            Check(sealedValue != null && LiveVault.Unprotect("a", sealedValue)!.SequenceEqual(sample) &&
                  LiveVault.Unprotect("b", sealedValue) == null);
        }
        if (LiveVault.Protect("test", [1]) != null) LostAcknowledgement();
        Console.WriteLine("PASS Duo invite expiry, distinct pins, secure URL checks, bounded replacement deltas and vault checks");
    }

    private static async Task FragmentedTunnel()
    {
        // Real unmasked server frames. A non-final binary fragment containing a
        // byte, an empty final continuation and another binary message.
        static WebSocket Frames(byte[] bytes) =>
            WebSocket.CreateFromStream(new MemoryStream(bytes), false, null, Timeout.InfiniteTimeSpan);
        using var socket = Frames([0x02, 1, 17, 0x80, 0, 0x82, 2, 23, 42]);
        using var stream = new Tunnel(socket);
        var actual = new byte[3];
        await stream.ReadExactlyAsync(actual);
        if (actual is not [17, 23, 42]) throw new Exception("Lost data at a fragment boundary");

        using var text = Frames([0x81, 1, 65]);
        using var wrong = new Tunnel(text);
        try { await wrong.ReadExactlyAsync(actual.AsMemory(0, 1)); throw new Exception("Text accepted in binary tunnel"); }
        catch (EndOfStreamException) { }
        using var empty = Frames(Enumerable.Repeat(new byte[] { 0x82, 0 }, 32).SelectMany(x => x).ToArray());
        using var flood = new Tunnel(empty);
        try { await flood.ReadExactlyAsync(actual.AsMemory(0, 1)); throw new Exception("Empty frame limit ignored"); }
        catch (InvalidDataException) { }
        Console.WriteLine("PASS empty binary continuation, text rejection and consecutive empty frame limit");
    }

    // Simulate EOF immediately after delivering the new secret. Neither side
    // receives its confirmation, then the original invite is presented again.
    private static void LostAcknowledgement()
    {
        static string? Run(LiveIdentity id, Handshake wire) =>
            id.Authenticate(wire, id.Host ? "host" : "peer", default).GetAwaiter().GetResult();
        static void Interrupt(LiveIdentity id, Handshake stream)
        {
            try { Run(id, stream); throw new Exception("Unconfirmed credential committed"); }
            catch (EndOfStreamException) { }
        }
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        using var host = LiveIdentity.Create(now, out var code);
        using var peer = LiveIdentity.Join(code, now)!;
        var initial = host.Room;
        using var first = new Handshake([]);
        Interrupt(peer, first);
        using var server = new Handshake(first.Last);
        Interrupt(host, server);
        using var guest = new Handshake(server.Last);
        Interrupt(peer, guest);
        if (host.Room.SequenceEqual(initial) || !peer.Room.SequenceEqual(host.Room) ||
            !host.AwaitingConfirmation || !peer.AwaitingConfirmation ||
            host.Deadline != now + LiveIdentity.Lifetime || host.Deadline != peer.Deadline)
            throw new Exception("Interrupted pairing reopened the original invite");
        using var replay = new Handshake(first.Last);
        try { Run(host, replay); throw new Exception("Old invite reused"); }
        catch (System.Security.Authentication.AuthenticationException) { }
        using var recoveredPeer = new Handshake([0]);
        var credential = Run(peer, recoveredPeer);
        using var recoveredHost = new Handshake(recoveredPeer.Last);
        var saved = Run(host, recoveredHost);
        using var restart = LiveIdentity.Resume("host", saved!);
        using var other = LiveIdentity.Resume("peer", credential!);
        if (restart == null || other == null || !restart.Room.SequenceEqual(other.Room) ||
            !restart.Room.SequenceEqual(host.Room) || host.Deadline != 0 || peer.Deadline != 0)
            throw new Exception("Fresh credentials did not reconcile");
        Console.WriteLine("PASS lost pairing ACK, consumed invitation rejection and fresh credential recovery");
    }

    private sealed class Handshake(byte[] response) : MemoryStream(response)
    {
        public byte[] Last { get; private set; } = [];
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> bytes, CancellationToken token = default)
        {
            Last = bytes.ToArray();
            return ValueTask.CompletedTask;
        }
    }
}
