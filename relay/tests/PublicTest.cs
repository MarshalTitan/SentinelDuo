namespace SentinelDuo;

// Only the explicit --relay command invokes this smoke test. Both synthetic
// peers run in memory and no real profile or game input is loaded.
internal static class PublicTest
{
    internal static async Task Run(string endpoint)
    {
        static async Task Wait(Func<bool> ok)
        {
            var start = Environment.TickCount64;
            while (!ok())
            {
                if (Environment.TickCount64 - start > 110_000) throw new TimeoutException("Live relay check timed out");
                await Task.Delay(100);
            }
        }
        if (!LiveLink.ValidRelay(endpoint)) throw new ArgumentException("Expected a WSS relay address.");
        using var host = LiveLink.Create(endpoint, "test-a")!;
        using var peer = LiveLink.Join(endpoint, "test-b", host.InviteCode!)!;
        await Wait(() => host.Online && peer.Online);
        Console.WriteLine("PASS real WSS pairing with anonymous test clients");
        host.Publish([5, 8]);
        await Wait(() => peer.Take()?.SequenceEqual(new byte[] { 5, 8 }) == true);
        host.Publish([5]);
        await Wait(() => peer.Take()?.SequenceEqual(new byte[] { 5 }) == true);
        Console.WriteLine("PASS remote transport and permission replacement");
        var saved = host.Credential!;
        host.Dispose();
        await Wait(() => !peer.Online);
        using var again = LiveLink.Resume(endpoint, "test-a", saved)!;
        await Wait(() => peer.Online && again.Online);
        peer.Revoke();
        await Wait(() => again.Revoked);
        Console.WriteLine("PASS remote reconnect and revocation");
    }
}
