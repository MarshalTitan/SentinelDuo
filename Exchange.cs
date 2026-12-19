using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SentinelDuo;

// The transport receives only an authenticated envelope. No socket, URL, file picker,
// character identity, clipboard polling or secret persistence is involved.
internal sealed class Exchange : IDisposable
{
    private const string Header = "DUO1.";
    private const string KeyHeader = "DUOKEY1.";
    private const int MaxJson = 300_000;
    private const int MaxEnvelope = 180_000;
    private readonly byte[] key;
    private static readonly JsonSerializerOptions Options = new()
    {
        MaxDepth = 8,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        AllowDuplicateProperties = false
    };

    private Exchange(byte[] key) => this.key = key;
    public static Exchange New() => new(RandomNumberGenerator.GetBytes(32));
    public bool SameAs(Exchange other) => CryptographicOperations.FixedTimeEquals(key, other.key);
    public string KeyText() => KeyHeader + Convert.ToBase64String(key);
    public string Fingerprint() => Convert.ToHexString(SHA256.HashData(key))[..12];

    public static Exchange? FromKey(string? value)
    {
        if (value?.Length != KeyHeader.Length + 44 || !value.StartsWith(KeyHeader, StringComparison.Ordinal)) return null;
        var bytes = new byte[32];
        return Convert.TryFromBase64Chars(value.AsSpan(KeyHeader.Length), bytes, out var n) && n == 32 ? new(bytes) : null;
    }

    public string Seal(Snapshot snapshot)
    {
        using var compressed = new MemoryStream();
        using (var stream = new BrotliStream(compressed, CompressionLevel.Fastest, true))
            JsonSerializer.Serialize(stream, snapshot, Options);
        var packet = new byte[checked(28 + (int)compressed.Length)];
        Span<byte> nonce = packet.AsSpan(0, 12);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, compressed.GetBuffer().AsSpan(0, (int)compressed.Length), packet.AsSpan(28),
            packet.AsSpan(12, 16), "DUO1"u8);
        return Header + Convert.ToBase64String(packet);
    }

    public Snapshot? Open(string? value, DuoProfile owner, long now)
    {
        if (value is null || value.Length > MaxEnvelope || !value.StartsWith(Header, StringComparison.Ordinal)) return null;
        try
        {
            var packet = Convert.FromBase64String(value[Header.Length..]);
            if (packet.Length <= 28) return null;
            using var aes = new AesGcm(key, 16);
            var bytes = new byte[packet.Length - 28];
            aes.Decrypt(packet.AsSpan(0, 12), packet.AsSpan(28), packet.AsSpan(12, 16), bytes, "DUO1"u8);
            using var stream = new BrotliStream(new MemoryStream(bytes), CompressionMode.Decompress);
            var clear = new byte[MaxJson];
            var size = stream.ReadAtLeast(clear, MaxJson, throwOnEndOfStream: false);
            if (size == MaxJson) return null;
            var snapshot = JsonSerializer.Deserialize<Snapshot>(clear.AsSpan(0, size), Options);
            return snapshot?.CanAccept(owner, now) == true ? snapshot : null;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or InvalidDataException or
            JsonException or IOException or InvalidOperationException or ArgumentException) { return null; }
    }

    public void Dispose() => CryptographicOperations.ZeroMemory(key);
}
