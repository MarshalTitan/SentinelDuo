using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace SentinelDuo;

// Current Windows user only. The character/friend context stays local.
// Failure to open the vault must never fall back to plaintext persistence.
internal static unsafe class LiveVault
{
    public static string? Protect(string character, byte[] bytes)
    {
        if (Transform(character, bytes, true) is not { } result) return null;
        return Convert.ToBase64String(result);
    }

    public static byte[]? Unprotect(string character, string ciphertext)
    {
        if (string.IsNullOrEmpty(ciphertext) || ciphertext.Length > 600000) return null;
        try { return Transform(character, Convert.FromBase64String(ciphertext), false); }
        catch (FormatException) { return null; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob { public int Size; public byte* Data; }

    [DllImport("crypt32.dll", ExactSpelling = true)]
    private static extern bool CryptProtectData(ref Blob input, nint description, ref Blob entropy, nint reserved,
        nint prompt, int flags, out Blob output);
    [DllImport("crypt32.dll", ExactSpelling = true)]
    private static extern bool CryptUnprotectData(ref Blob input, nint description, ref Blob entropy, nint reserved,
        nint prompt, int flags, out Blob output);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nint LocalFree(nint memory);

    private static byte[]? Transform(string context, byte[] bytes, bool seal)
    {
        if (string.IsNullOrEmpty(context) || context.Length > 256 || bytes.Length is 0 or > 450000) return null;
        var purpose = SHA256.HashData(Encoding.UTF8.GetBytes("SentinelDuo/DPAPI/2/" + context));
#if DUO_LOOPBACK_TESTS
        if (!OperatingSystem.IsWindows()) return TestVault.Transform(purpose, bytes, seal);
#endif
        if (!OperatingSystem.IsWindows()) return null;
        const int noUi = 1;
        fixed (byte* input = bytes, salt = purpose)
        {
            var data = new Blob { Size = bytes.Length, Data = input };
            var entropy = new Blob { Size = purpose.Length, Data = salt };
            try
            {
                var ok = seal
                    ? CryptProtectData(ref data, 0, ref entropy, 0, 0, noUi, out var result)
                    : CryptUnprotectData(ref data, 0, ref entropy, 0, 0, noUi, out result);
                if (!ok || result.Data == null) return null;
                var output = new Span<byte>(result.Data, result.Size);
                try { return output.ToArray(); }
                finally
                {
                    CryptographicOperations.ZeroMemory(output);
                    LocalFree((nint)result.Data);
                }
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or PlatformNotSupportedException)
            { return null; }
        }
    }
}
