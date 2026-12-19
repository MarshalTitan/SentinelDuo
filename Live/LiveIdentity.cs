using System.Buffers.Binary;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace SentinelDuo;

// An invite pins the inviter's public key. A different secret is issued inside
// the pinned TLS tunnel on acceptance, so a copied code cannot rejoin a pair.
internal sealed class LiveIdentity : IDisposable
{
    internal const int Lifetime = 600;
    private const string Prefix = "DUO2.";
    internal const string HostName = "sentinel-duo.invalid";
    private const int SecretLength = 32;
    private readonly byte[] material; // PKCS8 host key or SHA-256 host SPKI pin
    internal readonly bool Host;
    private byte[] secret;
    private volatile string? issued;
    internal bool AwaitingConfirmation => issued != null;
    internal long Deadline { get; private set; }
    internal byte[] Room => HMACSHA256.HashData(secret, "Sentinel Duo / v2 / rendezvous"u8);

    private LiveIdentity(bool host, byte[] material, byte[] secret, long expiry)
    {
        Host = host;
        this.material = material;
        this.secret = secret;
        Deadline = expiry;
    }

    internal static LiveIdentity Create(long now, out string invite)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var data = new byte[72];
        BinaryPrimitives.WriteUInt32BigEndian(data, checked((uint)(now + Lifetime)));
        SHA256.HashData(key.ExportSubjectPublicKeyInfo()).CopyTo(data, 4);
        RandomNumberGenerator.Fill(data.AsSpan(36, SecretLength));
        SHA256.HashData(data.AsSpan(0, 68)).AsSpan(0, 4).CopyTo(data.AsSpan(68));
        invite = Prefix + Convert.ToBase64String(data).Replace('+', '-').Replace('/', '_');
        var host = new LiveIdentity(true, key.ExportPkcs8PrivateKey(), data[36..68], now + Lifetime);
        CryptographicOperations.ZeroMemory(data);
        return host;
    }

    internal static LiveIdentity? Join(string code, long now)
    {
        if (code?.Length != Prefix.Length + 96 || !code.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        Span<byte> data = stackalloc byte[72];
        if (!Convert.TryFromBase64String(code[Prefix.Length..].Replace('-', '+').Replace('_', '/'), data, out var count)
            || count != data.Length || !CryptographicOperations.FixedTimeEquals(
                SHA256.HashData(data[..68]).AsSpan(0, 4), data[68..])) return null;
        long expiry = BinaryPrimitives.ReadUInt32BigEndian(data);
        if (expiry <= now || expiry > now + Lifetime + 60) return null;
        var result = new LiveIdentity(false, data[4..36].ToArray(), data[36..68].ToArray(), expiry);
        CryptographicOperations.ZeroMemory(data);
        return result;
    }

    internal static LiveIdentity? Resume(string character, string credential)
    {
        if (credential?.Length is not (> 0 and < 4096) ||
            LiveVault.Unprotect("link/" + character, credential) is not { } bytes) return null;
        try
        {
            if (bytes.Length is < 66 or > 1024 || bytes[0] != 2 || bytes[1] > 1) return null;
            if (bytes[1] == 0 && bytes.Length != 66) return null;
            if (bytes[1] == 1)
            {
                using var key = ECDsa.Create();
                key.ImportPkcs8PrivateKey(bytes.AsSpan(34), out var length);
                if (key.KeySize != 256 || length != bytes.Length - 34) return null;
            }
            return new LiveIdentity(bytes[1] == 1, bytes[34..], bytes[2..34], 0);
        }
        catch (CryptographicException) { return null; }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    internal X509Certificate2 Certificate()
    {
        using var key = ECDsa.Create();
        key.ImportPkcs8PrivateKey(material, out _);
        var request = new CertificateRequest("CN=" + HostName, key, HashAlgorithmName.SHA256);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName(HostName);
        request.CertificateExtensions.Add(san.Build());
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));
        var now = DateTimeOffset.UtcNow;
        var cert = request.CreateSelfSigned(now.AddHours(-1), now.AddDays(2));
        if (!OperatingSystem.IsWindows()) return cert;
        // Schannel needs a named key. Re-import privately for this Windows
        // user, without PersistKeySet. Dispose removes the temporary key.
        using (cert)
        {
            var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var pfx = cert.Export(X509ContentType.Pkcs12, password);
            try { return X509CertificateLoader.LoadPkcs12(pfx, password, X509KeyStorageFlags.UserKeySet); }
            finally { CryptographicOperations.ZeroMemory(pfx); }
        }
    }

    internal bool Pinned(X509Certificate? cert)
    {
        if (Host || cert is not X509Certificate2 x509) return false;
        using var verify = x509.GetECDsaPublicKey();
        return verify != null && CryptographicOperations.FixedTimeEquals(material, SHA256.HashData(verify.ExportSubjectPublicKeyInfo()));
    }

    // TLS authenticates the host via the original pin. The guest proves possession
    // of its independent credential inside that channel. No relay ever sees it.
    internal async Task<string?> Authenticate(Stream tls, string character, CancellationToken token)
    {
        var pairing = Deadline != 0 && !AwaitingConfirmation;
        var proof = new byte[33];
        byte[]? next = null;
        try
        {
            if (Host)
            {
                await tls.ReadExactlyAsync(proof, token);
                if (proof[0] != (pairing ? 1 : 0) || !CryptographicOperations.FixedTimeEquals(secret, proof.AsSpan(1)))
                    throw new AuthenticationException();
                CheckTime();
                if (pairing) next = RandomNumberGenerator.GetBytes(SecretLength);
            }
            else
            {
                CheckTime();
                proof[0] = pairing ? (byte)1 : (byte)0;
                secret.CopyTo(proof, 1);
                await tls.WriteAsync(proof, token);
                await tls.ReadExactlyAsync(proof.AsMemory(0, 1), token);
                if (proof[0] != (pairing ? 1 : 0)) throw new AuthenticationException();
                if (pairing)
                {
                    next = new byte[SecretLength];
                    await tls.ReadExactlyAsync(next, token);
                }
            }
            if (next != null)
            {
                var clear = new byte[34 + material.Length];
                clear[0] = 2;
                clear[1] = (byte)(Host ? 1 : 0);
                next.CopyTo(clear, 2);
                material.CopyTo(clear, 34);
                try
                {
                    var sealedKey = LiveVault.Protect("link/" + character, clear) ?? throw new VaultException();
                    CheckTime();
                    // Burn the invitation before writing the replacement to the
                    // wire. A lost response or ACK can now reconnect only with
                    // this new secret, and only until the original deadline.
                    issued = sealedKey;
                    CryptographicOperations.ZeroMemory(secret);
                    secret = next;
                    next = null;
                }
                finally { CryptographicOperations.ZeroMemory(clear); }
            }

            if (Host)
            {
                if (pairing) secret.CopyTo(proof, 1);
                CheckTime();
                await tls.WriteAsync(proof.AsMemory(0, pairing ? 33 : 1), token);
                if (pairing)
                {
                    await tls.ReadExactlyAsync(proof.AsMemory(0, 1), token);
                    if (proof[0] != 2) throw new AuthenticationException();
                    CheckTime();
                    proof[0] = 3;
                    await tls.WriteAsync(proof.AsMemory(0, 1), token);
                }
            }
            else if (pairing)
            {
                proof[0] = 2;
                CheckTime();
                await tls.WriteAsync(proof.AsMemory(0, 1), token);
                await tls.ReadExactlyAsync(proof.AsMemory(0, 1), token);
                if (proof[0] != 3) throw new AuthenticationException();
            }
            // First success or authenticated recovery commits the exact same
            // protected credential. No game document is sent before this point.
            CheckTime();
            var saved = issued;
            Deadline = 0;
            issued = null;
            return saved;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(proof);
            if (next != null) CryptographicOperations.ZeroMemory(next);
        }
    }

    private void CheckTime()
    {
        if (Deadline != 0 && Deadline <= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            throw new AuthenticationException();
    }

    public void Dispose()
    {
        issued = null;
        CryptographicOperations.ZeroMemory(secret);
        CryptographicOperations.ZeroMemory(material);
    }
}

internal sealed class VaultException : Exception;
