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
        CreateFriends(feature);
        if (Environment.GetEnvironmentVariable("DUO_DEMO_INVITE") == "1")
        {
            feature.Profile.Friends.Clear();
            feature.SelectFriend(null);
            feature.Command("add");
        }
        return feature;
    }
    internal static void CreateFriends(Feature feature)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var primary = new Friend
        {
            Nickname = "Map partner", Relay = "wss://relay.example/v1", Online = true,
            Fields = [Scope.Job, Scope.Place, Scope.Activity, Scope.Presence, Scope.Wishes, Scope.Plans],
            Groups = [Group.Mounts, Group.Minions], Resets = true, Goals = true
        };
        var second = new Friend { Nickname = "Raid partner", Relay = primary.Relay, Online = true, Mode = Availability.Busy };
        var third = new Friend { Nickname = "Fishing partner", Relay = primary.Relay, Mode = Availability.Offline };
        var sample = feature.Profile.Partner!;
        var current = new SharedData(Availability.Available, sample.State, Goals: new(9, 3, 5),
            Resets: new(4, 15, 3, 7), Wishes: sample.Wishes, Plans: sample.Plans,
            Mounts: sample.Progress.Where(i => Entry.GroupOf(Math.Abs(i)) == Group.Mounts).ToArray(),
            BigFish: sample.Progress.Where(i => Entry.GroupOf(Math.Abs(i)) == Group.BigFish).ToArray(),
            Live: new LiveActivity(now - 3, false, true, 23, true, 61, Combat: true, HP: new(800, 1000),
                Party: 3, Workflow: new(Work.Hunts, WorkPhase.Running, 44), Achievement: new(200, false, 1, 5)));
        Set(primary, current, 3);
        Set(second, new SharedData(Availability.Busy, new(new(31, 100), Activity: Activity.Duty)), 41);
        Set(third, new SharedData(Availability.Available, new(Activity: Activity.Fishing)), 3793);
        feature.SelectFriend(primary);
        void Set(Friend f, SharedData data, int secondsAgo)
        {
            feature.Profile.Friends.Add(f);
            f.LastSync = now - secondsAgo;
            f.Received = data;
            f.Comparison = data.View(f.Id, f.LastSync);
        }
    }
}
