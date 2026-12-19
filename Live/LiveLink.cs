using System.Net.Security;
using System.Net.WebSockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace SentinelDuo;

// A link belongs to exactly one character and one friend. The UI exchanges
// immutable buffers with the worker. It never waits on network activity.
internal sealed partial class LiveLink : IDisposable
{
    internal const string DefaultRelay = "wss://sentinel-duo.onrender.com/v1";
    private readonly Uri endpoint;
    private readonly string character;
    private readonly LiveIdentity? pending;
    private readonly CancellationTokenSource stop = new();
    private readonly SemaphoreSlim wake = new(0, 1);
    private readonly object gate = new();
    private byte[]? outgoing;
    private byte[]? incoming;
    private long revision;
    internal bool IsCurrent(long value) => value > 0 && online && !revoked && !failed &&
        Interlocked.Read(ref revision) == value;
    private int closed;
    private volatile string? code, credential;
    private volatile string status = "Connecting";
    private volatile bool online, revoked, expired, failed;

    internal string? InviteCode => pending is { AwaitingConfirmation: false, Deadline: > 0 } ? code : null;
    internal long Expires => Interlocked.Read(ref expires);
    internal string? Credential => credential;
    internal string Status => status;
    internal bool Online => online;
    internal bool Revoked => revoked;
    internal bool Expired => expired;
    internal bool Failed => failed;
    private long expires;

    internal static bool ValidRelay(string? relay) =>
        relay?.Length is > 0 and <= 300 && Uri.TryCreate(relay, UriKind.Absolute, out var url) &&
        url.Scheme == "wss" && url.Port > 0 && url.AbsolutePath == "/v1" && url.UserInfo.Length == 0 &&
        url.Query.Length == 0 && url.Fragment.Length == 0 && url.AbsoluteUri.Equals(relay, StringComparison.OrdinalIgnoreCase);

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    internal static LiveLink? Create(string relay, string character)
    {
        if (!ValidRelay(relay) || string.IsNullOrEmpty(character)) return null;
        try
        {
            var host = LiveIdentity.Create(Now, out var invite);
            return new(relay, character, host, invite, null);
        }
        catch (Exception e) when (e is PlatformNotSupportedException or CryptographicException) { return null; }
    }

    internal static LiveLink? Join(string relay, string character, string code)
        => ValidRelay(relay) && !string.IsNullOrEmpty(character) && LiveIdentity.Join(code, Now) is { } guest
            ? new(relay, character, guest, null, null) : null;

    internal static LiveLink? Resume(string relay, string character, string credential)
        => ValidRelay(relay) && !string.IsNullOrEmpty(character) &&
           credential?.Length is > 0 and < 4096
            ? new(relay, character, null, null, credential) : null;

    private LiveLink(string relay, string character, LiveIdentity? identity, string? invite, string? saved)
    {
        endpoint = new(relay);
        this.character = character;
        pending = identity;
        expires = identity?.Deadline ?? 0;
        code = invite;
        credential = saved;
        _ = Task.Run(Run);
    }

    internal void Publish(byte[] payload)
    {
        if (payload.Length is 0 or > LiveFrame.Max) throw new ArgumentOutOfRangeException(nameof(payload));
        lock (gate)
        {
            if (closed != 0) return;
            Volatile.Write(ref outgoing, payload);
            if (wake.CurrentCount == 0) wake.Release();
        }
    }

    internal byte[]? Take() => Take(out _);

    internal byte[]? Take(out long stamp)
    {
        lock (gate)
        {
            stamp = revision;
            var bytes = incoming;
            incoming = null;
            return bytes;
        }
    }

    internal void Revoke() => End(true);

    public void Dispose() => End(false);

    private void End(bool revoke)
    {
        lock (gate)
        {
            if (closed != 0) return;
            closed = revoke ? 2 : 1;
            revoked = revoke;
            outgoing = incoming = null;
            credential = code = null;
            if (revoke && online)
            {
                // Give an online peer a chance to discard its local copy.
                stop.CancelAfter(TimeSpan.FromSeconds(2));
                if (wake.CurrentCount == 0) wake.Release();
            }
            else _ = stop.CancelAsync();
            online = false;
        }
    }

    static partial void ConfigureTestHost(SocketsHttpHandler handler, Uri endpoint);

    private async Task Run()
    {
        int attempts = 0;
        LiveIdentity? identity = pending;
        try
        {
            if (identity == null && credential is { } savedLink)
                identity = LiveIdentity.Resume(character, savedLink);
            if (identity == null)
            {
                status = "Pair again on this device";
                failed = true;
                return;
            }
            using var handler = new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false };
            ConfigureTestHost(handler, endpoint);
            using var invoker = new HttpMessageInvoker(handler, disposeHandler: false);
            using var certificate = identity.Host ? identity.Certificate() : null;
            while (Volatile.Read(ref closed) == 0)
            {
                bool connected = false;
                if (Expires > 0 && Expires <= Now) break;
                try
                {
                    using var socket = new ClientWebSocket();
                    using var session = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                    if (Expires > 0)
                        session.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(Expires - Now, 1, LiveIdentity.Lifetime + 60)));
                    socket.Options.AddSubProtocol("duo.v2");
                    socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
                    socket.Options.KeepAliveTimeout = TimeSpan.FromSeconds(15);
                    using (var dial = CancellationTokenSource.CreateLinkedTokenSource(session.Token))
                    {
                        dial.CancelAfter(TimeSpan.FromSeconds(75));
                        await socket.ConnectAsync(endpoint, invoker, dial.Token);
                        if (socket.SubProtocol != "duo.v2") throw new InvalidDataException();
                        byte[] hello = [identity.Host ? (byte)1 : (byte)2, ..identity.Room];
                        await socket.SendAsync(hello.AsMemory(), WebSocketMessageType.Binary, true, dial.Token);
                    }

                    status = credential != null ? "Waiting for friend" : identity.AwaitingConfirmation ? "Confirming friendship" :
                        identity.Host ? "Waiting for friend" : "Waiting for inviter";
                    var response = new byte[1];
                    var message = await socket.ReceiveAsync(response.AsMemory(), session.Token);
                    if (message.MessageType != WebSocketMessageType.Binary || !message.EndOfMessage ||
                        message.Count != 1 || response[0] != 1) throw new InvalidDataException();

                    using var tls = new SslStream(new Tunnel(socket), false);
                    using (var handshake = CancellationTokenSource.CreateLinkedTokenSource(session.Token))
                    {
                        handshake.CancelAfter(TimeSpan.FromSeconds(20));
                        const SslProtocols versions = SslProtocols.Tls12 | SslProtocols.Tls13;
                        if (identity.Host)
                        {
                            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                            {
                                ServerCertificate = certificate, EnabledSslProtocols = versions,
                                AllowRenegotiation = false, AllowTlsResume = false
                            }, handshake.Token);
                        }
                        else
                        {
                            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                            {
                                TargetHost = LiveIdentity.HostName, EnabledSslProtocols = versions,
                                AllowRenegotiation = false, AllowTlsResume = false,
                                RemoteCertificateValidationCallback = (_, cert, _, _) => identity.Pinned(cert)
                            }, handshake.Token);
                        }
                        var saved = await identity.Authenticate(tls, character, handshake.Token);
                        if (saved != null)
                        {
                            lock (gate)
                            {
                                if (closed != 0) return;
                                credential = saved;
                                code = null;
                                Interlocked.Exchange(ref expires, 0);
                            }
                            session.CancelAfter(Timeout.Infinite);
                        }
                    }
                    lock (gate)
                    {
                        if (closed != 0) return;
                        // Never match data queued before a reconnect to this live session.
                        incoming = null;
                        Interlocked.Increment(ref revision);
                        connected = online = true;
                        status = "Online";
                    }
                    var read = Read(tls, session.Token);
                    var write = Write(tls, session.Token);
                    await Task.WhenAny(read, write);
                    await session.CancelAsync();
                    socket.Abort();
                    await Task.WhenAll(read, write);
                }
                catch (VaultException)
                {
                    status = "Windows key storage unavailable";
                    failed = expired = true;
                    return;
                }
                catch (Exception)
                {
                    // Never log payloads, connection details, keys or platform exception strings.
                    // Fail closed and retry. Fresh sessions require fresh TLS authentication.
                }
                finally { online = false; }
                if (Volatile.Read(ref closed) != 0) return;
                status = "Reconnecting";
                attempts = connected ? 0 : Math.Min(attempts + 1, 5);
                var delay = (1 << attempts) * 1000 + Random.Shared.Next(500);
                if (Expires > 0) delay = (int)Math.Min(delay, Math.Max(0, Expires - Now) * 1000);
                await Task.Delay(delay, stop.Token);
            }
            if (Volatile.Read(ref closed) == 0) { expired = true; status = "Invite expired"; }
        }
        catch (OperationCanceledException) { }
        catch (Exception) { status = "Secure transport unavailable"; failed = true; expired = Expires != 0; }
        finally
        {
            lock (gate)
            {
                online = false;
                if (closed == 0) closed = 1;
                code = null;
                identity?.Dispose();
                wake.Dispose();
                stop.Dispose();
            }
        }
    }

    private async Task Write(Stream tls, CancellationToken token)
    {
        byte[] previous = [];
        while (!token.IsCancellationRequested)
        {
            int state = Volatile.Read(ref closed);
            if (state == 2)
            {
                await tls.WriteAsync(new byte[] { LiveFrame.Goodbye }, token);
                // Avoid resetting TCP before the relay can forward this last frame.
                // The other side closes on receipt. Revoke bounds the grace interval.
                await Task.Delay(Timeout.Infinite, token);
                return;
            }
            if (state != 0) return;
            var next = Volatile.Read(ref outgoing);
            if (next != null && !previous.AsSpan().SequenceEqual(next))
            {
                var packet = LiveFrame.Pack(previous, next);
                if (!ReferenceEquals(next, Volatile.Read(ref outgoing))) continue;
                await tls.WriteAsync(packet, token);
                previous = next;
                await Task.Delay(100, token);
                continue;
            }
            if (!await wake.WaitAsync(TimeSpan.FromSeconds(20), token))
                await tls.WriteAsync(new byte[] { LiveFrame.Ping }, token);
        }
    }

    private async Task Read(Stream tls, CancellationToken token)
    {
        var command = new byte[1];
        byte[] prior = [];
        int quota = 0;
        long window = Environment.TickCount64;
        while (!token.IsCancellationRequested)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(50));
            await tls.ReadExactlyAsync(command, deadline.Token);
            if (Environment.TickCount64 - window > 10000) { window = Environment.TickCount64; quota = 0; }
            if (++quota > 120) throw new InvalidDataException();
            switch (command[0])
            {
                case LiveFrame.Ping: break;
                case LiveFrame.Update:
                    prior = await LiveFrame.Unpack(tls, prior, deadline.Token);
                    lock (gate)
                    {
                        if (closed != 0) return;
                        Interlocked.Increment(ref revision);
                        incoming = prior;
                    }
                    break;
                case LiveFrame.Goodbye:
                    lock (gate)
                    {
                        if (closed != 0) return;
                        revoked = true;
                        status = "Disconnected";
                        credential = null;
                        incoming = outgoing = null;
                        closed = 1;
                    }
                    return;
                default: throw new InvalidDataException();
            }
        }
    }
}
