namespace SentinelDuo;

internal static class Demo
{
    public static Feature Create(Settings settings)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var feature = new Feature(settings, () => { }, null, null, null, null, null, null, null, null, null, null)
        {
            JobLabel = j => j.Id == 31 ? "Machinist" : "White Mage",
            PlaceLabel = _ => "Ul’dah  ·  Steps of Nald"
        };
        Entry[] entries =
        [
            new(Group.Mounts, 189, "Fae Gwiber", false),
            new(Group.Mounts, 31, "Enbarr", false),
            new(Group.Mounts, 43, "Boreas", true),
            new(Group.Mounts, 22, "Nightmare", false),
            new(Group.Mounts, 76, "Rose Lanner", true),
            new(Group.Mounts, 115, "Blissful Kamuy", false),
            new(Group.Mounts, 306, "Lynx of Imperious Wind", true),
            new(Group.Mounts, 325, "Lynx of Fallen Shadow", false),
            new(Group.BigFish, 33244, "Lancetfish", false),
            new(Group.BigFish, 41412, "Sidereal Whale", false)
        ];
        var wishes = entries.Where((_, i) => i is 0 or 8 or 9).Select(row => row.Key).ToHashSet();
        var profile = new DuoProfile
        {
            HubSummary = true, Plans = [Plan.Trials, Plan.Maps, Plan.Fishing, Plan.Variant],
            Wishes = wishes, Favorites = [entries[0].Key, entries[7].Key], Alerts = true,
            Collections = [Group.Mounts, Group.BigFish],
            Share = [Scope.Wishes, Scope.Job, Scope.Bags, Scope.Presence, Scope.Plans],
            Partner = new(Guid.NewGuid(), now - 90,
                new(new(24, 100), new(1, 130), Activity.Exploring, 76, 360, new(37, 140), new(315, 450), Presence.Ready),
                entries.Select((e, i) => e.Key * (i is 1 or 2 or 3 ? 1 : -1)).ToArray(),
                [entries[0].Key, entries[8].Key, entries[9].Key], [Plan.Trials, Plan.Fishing, Plan.Maps])
        };
        for (int i = 30; i > 0; i--) profile.Log(i % 3 == 1 ? Plan.Maps : Plan.Trials, now - 16711 * i);
        feature.Attach(profile, new(new(31, 100), new(1, 130), Activity.Exploring, 94, 2310,
            new(24, 140), new(420, 450), Presence.Ready), now);
        feature.CommitRows(entries.ToDictionary(e => e.Key), now);
        return feature;
    }
}
