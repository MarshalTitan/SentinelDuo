using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SentinelDuo;

public enum Availability { Available = 1, Busy, Unavailable, Offline }

// Only public properties are serialized by the local configuration. Names and IDs never enter the wire type.
public sealed class Friend
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Nickname { get; set; } = "";
    public string Relay { get; set; } = "";
    public string Credential { get; set; } = ""; // Windows user-protected, character bound
    public string LastEncrypted { get; set; } = "";
    public long LastSync { get; set; }
    public Availability Mode { get; set; } = Availability.Available;
    public HashSet<Scope> Fields { get; set; } = [];
    public HashSet<Group> Groups { get; set; } = [];
    public bool Goals { get; set; }
    public bool Resets { get; set; }
    public bool Gil { get; set; }
    public bool Mgp { get; set; }
    public bool Atlas { get; set; }

    public HashSet<LiveField> Live { get; set; } = [];
    public HashSet<FriendAlert> Notify { get; set; } = [];
    public uint AchievementId { get; set; }
    public TeamSettings Planner { get; set; } = new();
    public string PartyBinding { get; set; } = "";

    internal uint? PendingAchievement;
    internal string Target = "", Input = "", PartyNote = "";
    internal long RequestSent, LastRequest, NextInvite;
    internal SharedData? BeforeLoad;
    internal long LiveRevision;

    internal PeerChannel? Channel;
    internal Task<PeerChannel.Receipt?>? Restoring;
    internal SharedData? Received;
    internal Snapshot? Comparison;
    internal bool Online;
    internal bool Failed;
    internal bool Sending => Mode is Availability.Available or Availability.Busy;
    internal string Connection => Mode == Availability.Offline ? "You are offline" : Failed ? "Pair again" :
        Channel?.Status ?? (Online ? "Online" : "Offline");
    internal bool Fresh(long now) => Online && (Received?.Live?.Fresh(now) ?? now - LastSync is >= 0 and <= 120);
    internal bool LiveSummary(long now) => Sending && Live.Contains(LiveField.Hub) && Fresh(now) &&
        Received is { Mode: Availability.Available or Availability.Busy, Live: { Hub: true, Loading: not true } };
    internal string Display => Online ? !Fresh(DateTimeOffset.UtcNow.ToUnixTimeSeconds()) ? "Last known" :
        Received?.Live?.Loading == true ? "Loading" : Received?.Mode.ToString() ?? "Connecting" :
        Channel?.Status == "Reconnecting" ? "Reconnecting" :
        Channel?.Online == true ? "Syncing" : Channel?.Status is "Reconnecting" or "Connecting" ? "Connecting" : "Offline";

    internal void Close(bool revoke)
    {
        Planner.Reset();
        if (revoke) Planner=new();
        Channel?.Close(revoke);
        Channel = null;
        Restoring = null;
        Received = null;
        Comparison = null;
        RequestSent = LastRequest = NextInvite = 0;
        PendingAchievement = null;
        Target = Input = PartyNote = "";
        BeforeLoad = null;
        Online = Failed = false;
        LiveRevision = 0;
        if (revoke)
        {
            Credential = LastEncrypted = "";
            LastSync = 0;
            Fields.Clear();
            Live.Clear();
            Notify.Clear();
            AchievementId = 0;
            PartyBinding = "";
            Groups.Clear();
            Gil = Mgp = Goals = Resets = Atlas = false;
            Mode = Availability.Offline;
        }
    }
}

internal sealed record GoalCounts(int Tracked, int Completed, int Pinned)
{
    internal bool Valid => Tracked is >= 0 and <= 1_000_000 && Completed >= 0 && Completed <= Tracked &&
        Pinned >= 0 && Pinned <= Tracked;
}

internal sealed record ResetCounts(int Daily, int DailyTasks, int Weekly, int WeeklyTasks)
{
    internal bool Valid => DailyTasks is >= 0 and <= 1_000_000 && WeeklyTasks is >= 0 and <= 1_000_000 &&
        Daily >= 0 && Daily <= DailyTasks && Weekly >= 0 && Weekly <= WeeklyTasks;
}

internal static class CompanionTotals
{
    private static int[]? Numbers(string? text, int count)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 32) return null;
        var fields = text.Split('|');
        if (fields.Length != count) return null;
        var result = new int[count];
        for (var i = 0; i < count; i++)
        {
            if (fields[i].Length is 0 or > 7 || !fields[i].All(char.IsAsciiDigit) ||
                !int.TryParse(fields[i], NumberStyles.None, CultureInfo.InvariantCulture, out result[i])) return null;
        }
        return result;
    }

    internal static GoalCounts? Goals(string? text) =>
        Numbers(text, 3) is [var all, var done, var pins] &&
        new GoalCounts(all, done, pins) is { Valid: true } totals ? totals : null;
    internal static ResetCounts? Resets(string? text) =>
        Numbers(text, 4) is [var d, var dt, var w, var wt] &&
        new ResetCounts(d, dt, w, wt) is { Valid: true } totals ? totals : null;
}

// Immutable group arrays are built once per collection observation and reused across all friends.
// Avoid sending a profile object or treating a reference to a missing value as a zero.
internal sealed record SharedData(Availability Mode, Readings? State = null,
    uint? Gil = null, uint? Mgp = null, GoalCounts? Goals = null, ResetCounts? Resets = null,
    int[]? Wishes = null, Plan[]? Plans = null, int[]? Mounts = null, int[]? Minions = null,
    int[]? Achievements = null, int[]? Fashion = null, int[]? Spells = null, int[]? Fishing = null,
    int[]? BigFish = null, int[]? Relics = null, int[]? Sightseeing = null, long? AtlasAt = null, LiveActivity? Live = null, TeamPacket? Team = null)
{
    internal static readonly SharedData Paused = new(Availability.Unavailable);
    private static readonly JsonSerializerOptions Options = new()
    {
        MaxDepth = 6,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        AllowDuplicateProperties = false
    };

    internal SharedData For(Friend friend, long collected = 0, long now = 0, ProgressUpdate? goal = null, FarmFact? farm = null, int[]? roadmap = null)
    {
        if (!friend.Sending) return Paused;
        var filtered = Live?.For(friend, now, goal);
        if (Live?.Loading == true) return new(friend.Mode, Live: filtered);
        var state = State?.Select(friend.Fields);
        if (state != null && (friend.Mode == Availability.Busy || state.Presence != Presence.Ready)) state = state with { Presence = null };
        return new(friend.Mode, state == new Readings() ? null : state,
            friend.Gil ? Gil : null, friend.Mgp ? Mgp : null, friend.Goals ? Goals : null, friend.Resets ? Resets : null,
            friend.Fields.Contains(Scope.Wishes) ? Wishes : null,
            friend.Fields.Contains(Scope.Plans) ? Plans : null,
            friend.Groups.Contains(Group.Mounts) ? Mounts : null,
            friend.Groups.Contains(Group.Minions) ? Minions : null,
            friend.Groups.Contains(Group.Achievements) ? Achievements : null,
            friend.Groups.Contains(Group.Fashion) ? Fashion : null,
            friend.Groups.Contains(Group.Spells) ? Spells : null,
            friend.Groups.Contains(Group.Fishing) ? Fishing : null,
            friend.Groups.Contains(Group.BigFish) ? BigFish : null,
            friend.Groups.Contains(Group.Relics) ? Relics : null,
            friend.Groups.Contains(Group.Sightseeing) ? Sightseeing : null,
            friend.Atlas && collected > 0 && friend.Groups.Any(AtlasLink.Supports) ? collected : null, filtered, friend.Planner.Share(friend,now,roadmap!=null && friend.Planner.Grants.Contains(TeamGrant.Roadmap) ? roadmap.Concat(Wishes??[]).ToArray() : Wishes,farm));
    }

    internal bool FewerFieldsThan(SharedData old)
    {
        if (old.Team!=null && Team==null || Mode == Availability.Unavailable && old.Mode != Mode || old.Live != null && Live == null ||
            Live?.Reduced(old.Live) == true) return true;
        bool Dropped(object? before, object? after) => before != null && after == null;
        if (Dropped(old.AtlasAt, AtlasAt) || Dropped(old.Gil, Gil) || Dropped(old.Mgp, Mgp) || Dropped(old.Goals, Goals) || Dropped(old.Resets, Resets) ||
            Dropped(old.Wishes, Wishes) || Dropped(old.Plans, Plans) || Dropped(old.State?.Job, State?.Job) ||
            Dropped(old.State?.Place, State?.Place) || Dropped(old.State?.Activity, State?.Activity) ||
            Dropped(old.State?.Gear, State?.Gear) || Dropped(old.State?.Food, State?.Food) ||
            Dropped(old.State?.Bags, State?.Bags) || Dropped(old.State?.Weekly, State?.Weekly) ||
            Dropped(old.State?.Presence, State?.Presence)) return true;
        var before = old.Groups();
        var after = Groups();
        for (int i = 0; i < before.Length; i++) if (Dropped(before[i], after[i])) return true;
        return false;
    }

    private int[]?[] Groups() => [Mounts, Minions, Achievements, Fashion, Spells, Fishing, BigFish, Relics, Sightseeing];

    internal static SharedData Collections(SharedData values, IEnumerable<Entry> observed)
    {
        var groups = observed.Where(e => e.Owned != null).GroupBy(e => e.Group)
            .ToDictionary(g => g.Key, g => g.Select(e => e.Owned == true ? e.Key : -e.Key).ToArray());
        int[]? ForGroup(Group g) => groups.GetValueOrDefault(g);
        return values with
        {
            Mounts = ForGroup(Group.Mounts), Minions = ForGroup(Group.Minions), Achievements = ForGroup(Group.Achievements),
            Fashion = ForGroup(Group.Fashion), Spells = ForGroup(Group.Spells), Fishing = ForGroup(Group.Fishing),
            BigFish = ForGroup(Group.BigFish), Relics = ForGroup(Group.Relics), Sightseeing = ForGroup(Group.Sightseeing)
        };
    }

    // Sender identity never goes over the live channel. This key is local to a single relationship.
    internal Snapshot? View(Guid id, long now)
    {
        if (Mode == Availability.Unavailable) return Equals(Paused) ? new(id, now, new(), [], null, null) : null;
        if (Team?.Valid(now)==false || Live?.Valid(now) == false || Live?.Loading == true && this != new SharedData(Mode, Live: Live)) return null;
        if (Mode is not Availability.Available and not Availability.Busy || Gil > 999_999_999 || Mgp > 9_999_999 ||
            Goals is { Valid: false } || Resets is { Valid: false } ||
            Mode == Availability.Busy && State?.Presence != null) return null;
        var groups = Groups();
        if (groups.Sum(g => g?.Length ?? 0) > 24_000) return null;
        for (var i = 0; i < groups.Length; i++)
            if (groups[i] is { } values && values.Any(key =>
                key == int.MinValue || Entry.GroupOf(Math.Abs(key)) != (Group)(i + 1))) return null;
        var view = new Snapshot(id, now, State ?? new(), groups.SelectMany(g => g ?? []).ToArray(), Wishes, Plans);
        return view.Valid(now) || view.State == new Readings() && view.Progress.Length == 0 &&
            Wishes == null && Plans == null ? view : null;
    }

    internal byte[] Encode()
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(this, Options);
        return bytes.Length <= 240_000 ? bytes : JsonSerializer.SerializeToUtf8Bytes(Paused, Options);
    }

    internal static (SharedData Data, Snapshot View)? Parse(byte[]? bytes, Guid id, long now)
    {
        if (bytes == null || bytes.Length is 0 or > 240_000 || id == Guid.Empty) return null;
        try
        {
            var message = JsonSerializer.Deserialize<SharedData>(bytes, Options);
            if (message?.View(id, now) is { } view) return (message, view);
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException) { }
        return null;
    }
}
