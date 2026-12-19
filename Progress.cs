namespace SentinelDuo;

public sealed class Settings : SentinelCore.UI.SentinelPreferences
{
    public int FriendsSchema { get; set; }
    public Dictionary<string, DuoProfile> Profiles { get; set; } = new();
}

// Keep IDs stable across language changes, game patches and snapshot versions.
public enum Group { Mounts = 1, Minions, Achievements, Fashion, Spells, Fishing, BigFish, Relics, Sightseeing }
public enum Plan { Trials = 1, Maps, Deep, Spells, Achievements, Variant, Fishing, Relics, Sightseeing }
public enum Presence { Busy = 1, Available, Ready }
public enum Activity { Exploring = 1, Combat, Duty, Fishing, Gathering, Crafting }
public enum Scope { Job, Place, Activity, Condition, Food, Bags, Weekly, Presence, Wishes, Plans }
internal enum Filter { All, BothMissing, MineMissing, PartnerMissing, BothOwned, Together, Now, Favorites, Wishes }

public sealed record Session(Plan Plan, long When);

public sealed class DuoProfile
{
    public List<Friend> Friends { get; set; } = [];
    public Guid SelectedFriend { get; set; }
    public Guid Alias { get; set; } = Guid.NewGuid();
    public HashSet<Scope> Share { get; set; } = [];
    public HashSet<Group> Collections { get; set; } = [];
    public HashSet<Plan> Plans { get; set; } = [];
    public HashSet<int> Wishes { get; set; } = [];
    public HashSet<int> Favorites { get; set; } = [];
    public Dictionary<int, bool> Relics { get; set; } = [];
    public List<Session> History { get; set; } = [];
    public Dictionary<Plan, int> Counts { get; set; } = [];
    public Snapshot? Partner { get; set; }
    public bool Alerts { get; set; }
    public bool HubSummary { get; set; }

    internal void Log(Plan plan, long now)
    {
        if (Counts.GetValueOrDefault(plan) >= 1_000_000) return;
        Counts[plan] = Counts.GetValueOrDefault(plan) + 1;
        History.Insert(0, new(plan, now));
        if (History.Count > 100) History.RemoveRange(100, History.Count - 100);
    }

    internal void Undo()
    {
        if (History.Count == 0) return;
        var p = History[0].Plan;
        Counts[p] = Math.Max(0, Counts.GetValueOrDefault(p) - 1);
        History.RemoveAt(0);
    }

    internal void Disconnect()
    {
        Partner = null;
        Alias = Guid.NewGuid();
        Share.Clear();
        Collections.Clear();
        HubSummary = false;
    }
}

public sealed record Job(uint Id, int Level);
public sealed record Place(uint World, uint Territory);
public sealed record Gauge(int Amount, int Max);
public sealed record Readings(Job? Job = null, Place? Place = null, Activity? Activity = null, int? Gear = null,
    int? Food = null, Gauge? Bags = null, Gauge? Weekly = null, Presence? Presence = null)
{
    internal Readings Select(HashSet<Scope> allow) => new(
        allow.Contains(Scope.Job) ? Job : null,
        allow.Contains(Scope.Place) ? Place : null,
        allow.Contains(Scope.Activity) ? Activity : null,
        allow.Contains(Scope.Condition) ? Gear : null,
        allow.Contains(Scope.Food) ? Food : null,
        allow.Contains(Scope.Bags) ? Bags : null,
        allow.Contains(Scope.Weekly) ? Weekly : null,
        allow.Contains(Scope.Presence) ? Presence : null);
}

internal sealed record Entry(Group Group, uint Id, string Name, bool? Owned)
{
    internal const int Stride = 4_000_000;
    internal int Key => KeyFor(Group, Id);
    internal static int KeyFor(Group group, uint id) => checked((int)group * Stride + (int)id);
    internal static Group GroupOf(int key) => (Group)(key / Stride);
    internal static bool Valid(int key) => key > 0 && Enum.IsDefined(GroupOf(key)) && key % Stride > 0;
    internal Plan? Route => Group switch
    {
        Group.Mounts when Routes.Trials.ContainsKey(Id) => Plan.Trials,
        Group.Fishing or Group.BigFish => Plan.Fishing,
        Group.Spells => Plan.Spells,
        Group.Sightseeing => Plan.Sightseeing,
        Group.Relics => Plan.Relics,
        Group.Achievements => Plan.Achievements,
        _ => null
    };
}

// Only typed, explicitly allowed fields cross the exchange boundary. Signed keys encode
// observed yes/no answers. An omitted row never means the player is missing something.
public sealed record Snapshot(Guid Sender, long At, Readings State, int[] Progress, int[]? Wishes, Plan[]? Plans,
    long? ProgressAt = null, long? StatusAt = null)
{
    internal static Snapshot Create(DuoProfile owner, long at, Readings state, IEnumerable<Entry> rows,
        long? collected = null, long? statusAt = null)
    {
        var export = state.Select(owner.Share);
        var progress = rows.Where(e => owner.Collections.Contains(e.Group) && e.Owned.HasValue)
            .Select(e => e.Owned == true ? e.Key : -e.Key).ToArray();
        return new(owner.Alias, at, export, progress,
            owner.Share.Contains(Scope.Wishes) ? owner.Wishes.ToArray() : null,
            owner.Share.Contains(Scope.Plans) ? owner.Plans.ToArray() : null,
            progress.Length > 0 ? collected ?? at : null,
            export.Presence != null ? statusAt ?? at : null);
    }

    internal bool Fresh(long now) => now - (StatusAt ?? At) is >= -60 and <= 900;

    internal bool CanAccept(DuoProfile owner, long now) =>
        Sender != owner.Alias && Valid(now) &&
        (owner.Partner is not { } old || (Sender == old.Sender && At > old.At));

    internal bool Valid(long now)
    {
        static bool CountValid(Gauge? g) => g is null || g.Max is > 0 and <= 100_000 && g.Amount >= 0 && g.Amount <= g.Max;
        if (Sender == Guid.Empty || At < now - 30 * 86400L || At > now + 60 || State is null ||
            State.Job is { Id: 0 or > 1000 } or { Level: < 1 or > 255 } ||
            State.Place is { World: 0 or > 65535 } or { Territory: 0 or > 65535 } ||
            State.Gear is < 0 or > 100 || State.Food is < 0 or > 86400 ||
            !CountValid(State.Weekly) || !CountValid(State.Bags) ||
            State.Activity is { } a && !Enum.IsDefined(a) ||
            State.Presence is { } p && !Enum.IsDefined(p)) return false;
        if (ProgressAt is { } collected && (collected > At || collected < At - 180) ||
            StatusAt is { } status && (status > At || status < At - 900 || State.Presence == null)) return false;
        if (Progress is null || Progress.Length > 24000 || Wishes?.Length > 500 ||
            Plans?.Length > 9 || (Plans != null && (!Plans.All(Enum.IsDefined) || Plans.Distinct().Count() != Plans.Length)) ||
            (Wishes != null && (!Wishes.All(Entry.Valid) || Wishes.Distinct().Count() != Wishes.Length))) return false;
        HashSet<int> ids = [];
        foreach (var v in Progress)
            if (v == int.MinValue || !Entry.Valid(Math.Abs(v)) || !ids.Add(Math.Abs(v))) return false;
        return Progress.Length > 0 || Wishes != null || Plans != null || State != new Readings();
    }
}
