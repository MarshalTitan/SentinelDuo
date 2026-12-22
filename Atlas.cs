using System.Text.Json;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace SentinelDuo;

internal sealed partial class Feature
{
    private ICallGateProvider<string>? atlas;

    private void ConnectAtlas(IDalamudPluginInterface pi)
    {
        try
        {
            var provider = pi.GetIpcProvider<string>("Sentinel.SentinelDuo.SharedMissing.v1");
            provider.RegisterFunc(SharedMissing);
            atlas = provider;
        }
        catch { /* Live sharing remains independent of Atlas. */ }
    }

    private void DisconnectAtlas()
    {
        var old = atlas;
        atlas = null;
        try { old?.UnregisterFunc(); } catch { }
    }

    private string SharedMissing()
    {
        if (!Safe || atlas == null || framework?.IsInFrameworkUpdateThread != true || suspended || !connected ||
            character == 0 || player?.ContentId != character || game?.Available != true ||
            Selected is not { Channel: { } channel } friend || !channel.IsCurrent(friend.LiveRevision)) return "";

        var result = AtlasLink.Intersect(friend, Rows, Collected, Now);
        // A withdrawal or reconnection may have arrived on the network worker during serialization.
        return channel.IsCurrent(friend.LiveRevision) ? result : "";
    }
}

internal static class AtlasLink
{
    internal static bool Supports(Group group) => group is Group.Mounts or Group.Minions or
        Group.Achievements or Group.Spells or Group.Fishing or Group.BigFish or Group.Sightseeing;

    private static bool Fresh(long stamp, long now) => stamp > 0 && stamp <= now && stamp >= now - 180;

    // Only compare signed, positively observed absences. The encrypted cache and the
    // manual partner have no live revision and must never supply Atlas readings.
    internal static string Intersect(Friend friend, Dictionary<int,Entry> rows, long collected, long now)
    {
        if (!friend.Atlas || !friend.Sending || !friend.Online || friend.Failed || friend.LiveRevision <= 0 ||
            friend.Received is not { Mode: Availability.Available or Availability.Busy, AtlasAt: long remote } ||
            friend.Comparison is not { } peer || peer.Sender != friend.Id || peer.At != friend.LastSync ||
            !Fresh(collected, now) || !Fresh(remote, now) || !Fresh(peer.At, now)) return "";

        Dictionary<string,List<uint>> result = [];
        foreach (int signed in peer.Progress)
        {
            if (signed == int.MinValue || !rows.TryGetValue(Math.Abs(signed), out var entry) ||
                !Supports(entry.Group) || !friend.Groups.Contains(entry.Group) || entry.Owned == null) continue;
            var category = entry.Group.ToString();
            if (!result.TryGetValue(category, out var ids)) result[category] = ids = [];
            if (signed < 0 && entry.Owned == false) ids.Add(entry.Id);
        }
        return result.Count == 0 ? "" : JsonSerializer.Serialize(result);
    }
}
