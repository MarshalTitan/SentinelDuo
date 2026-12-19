namespace SentinelDuo;

internal sealed record Suggestion(Plan Plan, string Target, string Reason, int Score);

internal sealed class Planning
{
    private readonly HashSet<int> mine;
    private readonly HashSet<int> theirs;
    private readonly Dictionary<int, bool> known;
    private readonly HashSet<int> favorites;
    private readonly HashSet<Plan> common;
    internal bool BothReady { get; }
    internal IReadOnlySet<Plan> Common => common;
    internal List<Suggestion> Picks { get; } = [];
    internal int JointWishes { get; }
    private readonly long now;

    public Planning(DuoProfile profile, Presence? status, IEnumerable<Entry> entries, long now)
        : this(profile, status, entries, now, profile.Partner) { }

    internal Planning(DuoProfile profile, Presence? status, IEnumerable<Entry> entries, long now, Snapshot? other)
    {
        this.now = now;
        mine = profile.Wishes;
        theirs = [.. other?.Wishes ?? []];
        favorites = profile.Favorites;
        known = [];
        if (other != null)
            foreach (var value in other.Progress)
                if (value != int.MinValue) known[Math.Abs(value)] = value > 0;
        common = [.. profile.Plans.Intersect(other?.Plans ?? [])];
        JointWishes = mine.Count(theirs.Contains);
        BothReady = status == Presence.Ready && other?.State.Presence == Presence.Ready && other.Fresh(now);

        foreach (var plan in common)
            Picks.Add(new(plan, Caption(plan), "Both chose this activity", 30));
        // Score only rows known missing for both. Keep a bounded best list even with a full achievement log.
        var best = new Dictionary<Plan, Suggestion>();
        foreach (var row in entries)
        {
            if (row.Owned != false || Partner(row.Key) != false || row.Route is not { } route) continue;
            var both = mine.Contains(row.Key) && theirs.Contains(row.Key);
            var wish = mine.Contains(row.Key) || theirs.Contains(row.Key);
            if (!Together(row) && !both) continue;
            if (route is Plan.Spells or Plan.Sightseeing or Plan.Fishing && !wish && !common.Contains(route)) continue;
            var active = FarmNow(row);
            var score = (active ? 100 : 0) + (both ? 70 : wish ? 30 : 0) + (common.Contains(route) ? 35 : 0) + 10;
            if (best.TryGetValue(route, out var previous) && previous.Score >= score) continue;
            var reason = active ? "Both ready" : both ? "Shared wish" : wish ? "Wishlist" : "Both missing";
            if (route == Plan.Trials) reason += "  ·  " + Routes.Trials[row.Id];
            else if (route == Plan.Fishing) reason += Routes.Open(row.Id, now) ? "  ·  Window open" : "  ·  Check fishing window";
            else reason += "  ·  " + Caption(route);
            best[route] = new(route, row.Name, reason, score);
        }
        Picks.RemoveAll(p => best.ContainsKey(p.Plan));
        Picks.AddRange(best.Values);
        Picks.Sort((a,b) => b.Score != a.Score ? b.Score.CompareTo(a.Score) : a.Plan.CompareTo(b.Plan));
    }

    internal bool? Partner(int key) => known.TryGetValue(key, out var b) ? b : null;
    internal bool Wished(int key) => theirs.Contains(key);
    internal static bool Together(Entry row) =>
        row.Route is Plan.Trials or Plan.Spells or Plan.Fishing or Plan.Sightseeing;

    internal bool FarmNow(Entry row) =>
        BothReady && row.Route is { } plan && common.Contains(plan) &&
        (plan == Plan.Trials || plan == Plan.Fishing && Routes.Open(row.Id, now));

    internal bool Match(Entry row, Filter filter)
    {
        bool? other = Partner(row.Key);
        return filter switch
        {
            Filter.BothMissing => row.Owned == false && other == false,
            Filter.MineMissing => row.Owned == false && other == true,
            Filter.PartnerMissing => row.Owned == true && other == false,
            Filter.BothOwned => row.Owned == true && other == true,
            Filter.Together => row.Owned == false && other == false && Together(row),
            Filter.Now => row.Owned == false && other == false && FarmNow(row),
            Filter.Favorites => favorites.Contains(row.Key),
            Filter.Wishes => mine.Contains(row.Key) || theirs.Contains(row.Key),
            _ => true
        };
    }

    internal static string Caption(Plan plan) => plan switch
    {
        Plan.Trials => "Extreme trials",
        Plan.Maps => "Treasure maps",
        Plan.Deep => "Deep Dungeons",
        Plan.Spells => "Blue Mage spells",
        Plan.Variant => "Variant dungeons",
        Plan.Fishing => "Fishing windows",
        Plan.Relics => "Relic progression",
        Plan.Sightseeing => "Sightseeing log",
        _ => "Achievement farming"
    };
}
