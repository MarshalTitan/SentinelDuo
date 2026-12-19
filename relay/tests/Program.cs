using SentinelDuo;
using System.Net.WebSockets;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;

static async Task Wait(Func<bool> until, string description)
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
    while (!until())
    {
        if (timeout.IsCancellationRequested) throw new Exception("Timeout during " + description);
        await Task.Delay(40);
    }
    Console.WriteLine("PASS " + description);
}

if (args is ["--relay", var address])
{
    await PublicTest.Run(address);
    return;
}
LiveTests.Run();
using var transportKey = LiveIdentity.Create(DateTimeOffset.UtcNow.ToUnixTimeSeconds(), out _);
using var certificate = transportKey.Certificate();
LiveLink.TestHostPin = certificate.GetCertHash(HashAlgorithmName.SHA256);
await using var initial = DuoRelay.Build(0, certificate);
await initial.StartAsync();
var url = initial.Urls.Single().Replace("https:", "wss:") + "/v1";
var loopbackPort = new Uri(url).Port;
await TestFragments(new Uri(url), LiveLink.TestHostPin);

using var a = LiveLink.Create(url, "character-a")!;
using var c = LiveLink.Create(url, "character-a")!;
var invite = a.InviteCode!;
using var b = LiveLink.Join(url, "character-b", invite)!;
using var d = LiveLink.Join(url, "character-c", c.InviteCode!)!;
var first = RandomNumberGenerator.GetBytes(LiveFrame.Max);
a.Publish(first);
c.Publish([5, 6, 7]);
try
{
    await Wait(() => a.Online && b.Online && c.Online && d.Online, "two parallel friendships using TLS over WSS");
}
catch
{
    Console.Error.WriteLine($"Link states: {a.Status}, {b.Status}, {c.Status}, {d.Status}");
    throw;
}
long firstFrame = 0;
await Wait(() => b.Take(out firstFrame)?.SequenceEqual(first) == true, "large initial document");
if (!b.IsCurrent(firstFrame) || b.IsCurrent(0)) throw new Exception("Live update origin");
await Wait(() => d.Take()?.SequenceEqual(new byte[] { 5, 6, 7 }) == true, "independent friend permissions");
using var replay = LiveLink.Join(url, "other", invite)!;
if (a.InviteCode != null || a.Expires != 0) throw new Exception("Code survived acceptance");
var second = first.ToArray();
second[24] ^= 3;
a.Publish(second);
await Wait(() => b.Take()?.SequenceEqual(second) == true, "live replacement delta");
if (b.IsCurrent(firstFrame)) throw new Exception("Superseded frame available");
a.Publish([0]);
await Wait(() => b.Take()?.SequenceEqual(new byte[] { 0 }) == true, "permission withdrawal");
b.Publish([2,3]);
await Wait(() => a.Take()?.SequenceEqual(new byte[] { 2, 3 }) == true, "two-way delivery");
if (d.Take() != null || replay.Online || replay.Credential != null) throw new Exception("Friend isolation failed");
var primary = a.Credential!;
var secondary = b.Credential!;
using var wrong = LiveLink.Resume(url, "incorrect", primary)!;
await Wait(() => wrong.Failed && !wrong.Online, "credentials bound to original character");
using (var identity = LiveIdentity.Resume("character-a", primary)!)
using (var original = LiveIdentity.Join(invite, DateTimeOffset.UtcNow.ToUnixTimeSeconds())!)
    if (identity.Room.SequenceEqual(original.Room)) throw new Exception("Invite secret reused");
Console.WriteLine("PASS consumed invite cannot resume link, incorrect character fails closed");
a.Dispose();
await Wait(() => !b.Online, "offline on logout");
b.Dispose();
using var after = LiveLink.Resume(url, "character-a", primary)!;
using var peer = LiveLink.Resume(url, "character-b", secondary)!;
await Wait(() => after.Online && peer.Online, "saved credential reload");
after.Publish([91]);
long oldFrame = 0;
await Wait(() => peer.Take(out oldFrame)?.SequenceEqual(new byte[] { 91 }) == true, "live proof before interruption");
await initial.StopAsync();
await Wait(() => !after.Online && !peer.Online, "relay interruption");
after.Publish([4]);
after.Publish([5]);
await using var next = DuoRelay.Build(loopbackPort, certificate);
await next.StartAsync();
await Wait(() => after.Online && peer.Online && peer.Take()?.SequenceEqual(new byte[] { 5 }) == true,
    "automatic reconnect with only the latest update");
if (peer.IsCurrent(oldFrame)) throw new Exception("Previous session frame available");
after.Revoke();
await Wait(() => peer.Revoked && after.Credential == null && peer.Credential == null, "revocation while online");
await Wait(() => d.Online && c.Online, "other friendship survives revocation");
if (replay.Credential != null) throw new Exception("Invite replay accepted");
await next.StopAsync();

// Mimic the wire seen by the relay when a proxy splits a legacy sender's
// 16 KiB message and closes it with an empty continuation. No game data.
static async Task TestFragments(Uri uri, byte[] pin)
{
    if (!uri.IsLoopback) throw new InvalidOperationException();
    using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    var token = limit.Token;
    using var left = new ClientWebSocket();
    using var right = new ClientWebSocket();
    var hello = RandomNumberGenerator.GetBytes(33);
    byte role = 0;
    foreach (var socket in new[] { left, right })
    {
        socket.Options.AddSubProtocol("duo.v2");
        socket.Options.RemoteCertificateValidationCallback = (_, cert, _, _) =>
            cert != null && cert.GetCertHash(HashAlgorithmName.SHA256).SequenceEqual(pin);
        await socket.ConnectAsync(uri, token);
        hello[0] = ++role;
        await socket.SendAsync(hello.AsMemory(), WebSocketMessageType.Binary, true, token);
    }
    var bytes = new byte[16_385];
    foreach (var socket in new[] { left, right })
    {
        var ready = await socket.ReceiveAsync(bytes.AsMemory(), token);
        if (ready.Count != 1 || bytes[0] != 1) throw new Exception("Relay did not pair");
    }
    var expected = RandomNumberGenerator.GetBytes(bytes.Length);
    await left.SendAsync(expected.AsMemory(0, 16_384), WebSocketMessageType.Binary, false, token);
    await left.SendAsync(ReadOnlyMemory<byte>.Empty, WebSocketMessageType.Binary, true, token);
    await left.SendAsync(expected.AsMemory(16_384), WebSocketMessageType.Binary, true, token);
    for (int offset = 0; offset < bytes.Length;)
    {
        var part = await right.ReceiveAsync(bytes.AsMemory(offset), token);
        if (part.MessageType != WebSocketMessageType.Binary || part.Count is <= 0 or > 2048 || !part.EndOfMessage)
            throw new Exception("Relay forwarded an invalid fragment");
        offset += part.Count;
    }
    if (!bytes.SequenceEqual(expected)) throw new Exception("Relay altered the byte stream");
    Console.WriteLine("PASS legacy sender, empty continuation and bounded relay output");
}
