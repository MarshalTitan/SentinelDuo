using System.Security.Cryptography;

namespace SentinelDuo;

// Only the loopback test assembly compiles this file. The production plugin
// relies on normal operating-system TLS roots on every outer WSS connection.
internal sealed partial class LiveLink
{
    internal static byte[]? TestHostPin;
    static partial void ConfigureTestHost(SocketsHttpHandler handler, Uri endpoint)
    {
        if (endpoint.IsLoopback && TestHostPin != null)
            handler.SslOptions.RemoteCertificateValidationCallback = (_, cert, _, _) =>
                cert != null && cert.GetCertHash(HashAlgorithmName.SHA256).SequenceEqual(TestHostPin);
    }
}

// Tests on Linux need a transient substitute because the Windows vault is
// unavailable. Windows tests, including CI, always exercise real DPAPI.
internal static class TestVault
{
    private static readonly byte[] Key = RandomNumberGenerator.GetBytes(32);
    internal static byte[]? Transform(byte[] purpose, byte[] data, bool seal)
    {
        using var aead = new AesGcm(Key, 16);
        if (seal)
        {
            var envelope = new byte[data.Length + 28];
            RandomNumberGenerator.Fill(envelope.AsSpan(0,12));
            aead.Encrypt(envelope.AsSpan(0,12), data, envelope.AsSpan(28), envelope.AsSpan(12,16), purpose);
            return envelope;
        }
        var output = new byte[data.Length - 28];
        try
        {
            aead.Decrypt(data.AsSpan(0,12), data.AsSpan(28), data.AsSpan(12,16), output, purpose);
            return output;
        }
        catch (CryptographicException) { return null; }
    }
}
