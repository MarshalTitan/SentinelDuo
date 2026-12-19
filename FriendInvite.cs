using System.Text;

namespace SentinelDuo;

// The relay address is public routing information. It is never part of the
// credential or the WebSocket request path. An invitation never starts I/O on paste.
internal static class FriendInvite
{
    internal const int Limit = 540;

    internal static string Create(string code, string endpoint)
    {
        if (!LiveLink.ValidRelay(endpoint)) throw new ArgumentException("Invalid secure relay.");
        return code + "~" + Convert.ToBase64String(Encoding.UTF8.GetBytes(endpoint))
            .Replace('/', '_').Replace('+', '-').TrimEnd('=');
    }

    internal static bool TryRead(string input, out string code, out string relay)
    {
        code = relay = "";
        if (input.Length is < 101 or > Limit || !input.StartsWith("DUO2.", StringComparison.Ordinal)) return false;
        if (input.Length == 101) { code = input; return true; } // The original transport code needs a locally supplied relay.
        if (input[101] != '~') return false;
        var encoded = input[102..].Replace('_', '/').Replace('-', '+');
        Span<byte> bytes = stackalloc byte[300];
        if (!Convert.TryFromBase64String(encoded.PadRight((encoded.Length + 3) / 4 * 4, '='), bytes, out var count))
            return false;
        var address = Encoding.UTF8.GetString(bytes[..count]);
        if (!LiveLink.ValidRelay(address) || address.Any(c => c is <= ' ' or > '~') ||
            !string.Equals(Create(input[..101], address), input, StringComparison.Ordinal)) return false;
        code = input[..101];
        relay = address;
        return true;
    }
}
