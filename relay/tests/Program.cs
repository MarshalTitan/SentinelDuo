using SentinelDuo;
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
await Wait(() => b.Take()?.SequenceEqual(first) == true, "large initial document");
await Wait(() => d.Take()?.SequenceEqual(new byte[] { 5, 6, 7 }) == true, "independent friend permissions");
using var replay = LiveLink.Join(url, "other", invite)!;
if (a.InviteCode != null || a.Expires != 0) throw new Exception("Code survived acceptance");
var second = first.ToArray();
second[24] ^= 3;
a.Publish(second);
await Wait(() => b.Take()?.SequenceEqual(second) == true, "live replacement delta");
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
await initial.StopAsync();
await Wait(() => !after.Online && !peer.Online, "relay interruption");
after.Publish([4]);
after.Publish([5]);
await using var next = DuoRelay.Build(loopbackPort, certificate);
await next.StartAsync();
await Wait(() => after.Online && peer.Online && peer.Take()?.SequenceEqual(new byte[] { 5 }) == true,
    "automatic reconnect with only the latest update");
after.Revoke();
await Wait(() => peer.Revoked && after.Credential == null && peer.Credential == null, "revocation while online");
await Wait(() => d.Online && c.Online, "other friendship survives revocation");
if (replay.Credential != null) throw new Exception("Invite replay accepted");
await next.StopAsync();
