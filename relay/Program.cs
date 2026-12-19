using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography.X509Certificates;
using System.Threading.RateLimiting;

var port = int.TryParse(Environment.GetEnvironmentVariable("PORT"), out var value) ? value : 8080;
await using var application = DuoRelay.Build(port);
await application.RunAsync();

// Each room has one inviter and one guest, no messages on disk and no backlog.
// The first application message is a role byte and an opaque rendezvous tag.
// The peers authenticate one another inside the tunnel after the relay pairs them.
public static class DuoRelay
{
    public static WebApplication Build(int port, X509Certificate2? loopback = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(server =>
        {
            server.AddServerHeader = false;
            server.Limits.MaxConcurrentConnections = 384;
            server.Limits.MaxConcurrentUpgradedConnections = 256;
            server.Limits.MaxRequestHeadersTotalSize = 8192;
            server.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(10);
            server.Limits.MaxRequestBodySize = 0;
            if (loopback == null) server.ListenAnyIP(port);
            else server.Listen(IPAddress.Loopback, port, x => x.UseHttps(loopback));
        });
        var app = builder.Build();
        var lobby = new Lobby();
        var limit = new TokenBucketRateLimiter(new()
        {
            TokenLimit = 128, TokensPerPeriod = 16, ReplenishmentPeriod = TimeSpan.FromSeconds(1),
            QueueLimit = 0, AutoReplenishment = true
        });
        app.Lifetime.ApplicationStopped.Register(limit.Dispose);
        app.UseWebSockets(new WebSocketOptions
        {
            KeepAliveInterval = TimeSpan.FromSeconds(20), KeepAliveTimeout = TimeSpan.FromSeconds(15)
        });
        app.MapGet("/health", () => Results.Text("duo.v2"));
        app.MapGet("/v1", async (HttpContext context) =>
        {
            using var lease = limit.AttemptAcquire();
            if (!lease.IsAcquired) { context.Response.StatusCode = 429; return; }
            if (!context.WebSockets.IsWebSocketRequest || context.Request.Headers.ContainsKey("Origin") ||
                context.Request.QueryString.HasValue || !context.WebSockets.WebSocketRequestedProtocols.Contains("duo.v2"))
            {
                context.Response.StatusCode = 400;
                return;
            }
            using var socket = await context.WebSockets.AcceptWebSocketAsync("duo.v2");
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, app.Lifetime.ApplicationStopping);
            try { await lobby.Connect(socket, stop.Token); }
            catch (Exception) { socket.Abort(); }
        });
        return app;
    }

    private sealed class Connection(WebSocket socket, byte role)
    {
        internal WebSocket Socket => socket;
        internal byte Role => role;
        internal TaskCompletionSource<Connection> Peer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class Lobby
    {
        private readonly Dictionary<string, Connection> rooms = [];

        internal async Task Connect(WebSocket socket, CancellationToken ct)
        {
            var hello = new byte[33];
            using (var timer = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                timer.CancelAfter(TimeSpan.FromSeconds(10));
                int read = 0;
                while (read < hello.Length)
                {
                    var first = await socket.ReceiveAsync(hello.AsMemory(read), timer.Token);
                    if (first.MessageType != WebSocketMessageType.Binary || first.Count == 0) return;
                    read += first.Count;
                    if (first.EndOfMessage != (read == hello.Length)) return;
                }
                if (hello[0] is not (1 or 2)) return;
            }
            var self = new Connection(socket, hello[0]);
            var tag = Convert.ToHexString(hello.AsSpan(1));
            lock (rooms)
            {
                if (!rooms.TryGetValue(tag, out var other)) rooms.Add(tag, self);
                else
                {
                    if (other.Peer.Task.IsCompleted || other.Role == self.Role) return;
                    other.Peer.SetResult(self);
                    self.Peer.SetResult(other);
                }
            }

            try
            {
                // Forward small binary messages even when an older sender writes
                // a whole TLS record at once. The tunnel is a byte stream.
                var buffer = new byte[2048];
                // Keep a read pending even during the wait so disconnected sockets
                // disappear immediately and keepalive control frames are processed.
                var read = socket.ReceiveAsync(buffer.AsMemory(), ct).AsTask();
                if (await Task.WhenAny(self.Peer.Task, read) != self.Peer.Task) return;
                var peer = await self.Peer.Task;
                await socket.SendAsync(new byte[] { 1 }.AsMemory(), WebSocketMessageType.Binary, true, ct);
                self.Ready.SetResult();
                await peer.Ready.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
                long started = Environment.TickCount64;
                long deadline = started + 65_000;
                int bytes = 0, parts = 0, empty = 0;
                while (true)
                {
                    long remaining = deadline - Environment.TickCount64;
                    if (remaining <= 0) return;
                    var part = await read.WaitAsync(TimeSpan.FromMilliseconds(remaining), ct);
                    if (part.MessageType != WebSocketMessageType.Binary) return;
                    if (Environment.TickCount64 - started > 10000)
                    {
                        started = Environment.TickCount64;
                        bytes = parts = 0;
                    }
                    if ((bytes += part.Count) > 2_000_000 || ++parts > 2000) return;
                    // Empty binary continuations carry no TLS bytes. Count them
                    // against the quota without renewing the idle deadline.
                    if (part.Count == 0)
                    {
                        if (++empty >= 32) return;
                    }
                    else
                    {
                        empty = 0;
                        using var send = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        send.CancelAfter(TimeSpan.FromSeconds(15));
                        await peer.Socket.SendAsync(buffer.AsMemory(0, part.Count), WebSocketMessageType.Binary, true, send.Token);
                        deadline = Environment.TickCount64 + 65_000;
                    }
                    read = socket.ReceiveAsync(buffer.AsMemory(), ct).AsTask();
                }
            }
            finally
            {
                Connection? peer;
                lock (rooms)
                {
                    peer = self.Peer.Task.IsCompletedSuccessfully ? self.Peer.Task.Result : null;
                    if (rooms.TryGetValue(tag, out var first) && (first == self || first == peer)) rooms.Remove(tag);
                }
                self.Ready.TrySetCanceled();
                peer?.Socket.Abort();
                socket.Abort();
            }
        }
    }
}
