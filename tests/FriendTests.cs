using System.Text;
using Newtonsoft.Json;

namespace SentinelDuo;

internal static class FriendTests
{
    internal static void Run()
    {
        int checks = 0;
        void Assert(bool ok, string reason) { if (!ok) throw new Exception(reason); checks++; }
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        using var identity = LiveIdentity.Create(now, out string code);
        const string relay = "wss://relay.invalid/v1";
        var invitation = FriendInvite.Create(code, relay);
        Assert(FriendInvite.TryRead(invitation, out var accepted, out var endpoint) && code == accepted &&
            endpoint == relay, "One private invitation includes the reviewable relay address");
        Assert(FriendInvite.TryRead(code, out var direct, out var noAddress) && direct == code && noAddress == "",
            "Direct transport invitation");
        Assert(!FriendInvite.TryRead(code + "~" + Convert.ToBase64String("ws://unsafe.invalid/v1"u8), out _, out _) &&
            !FriendInvite.TryRead(invitation + "~~", out _, out _) && !FriendInvite.TryRead(code + "~", out _, out _),
            "Invalid or insecure routing information");
        var rows = Enum.GetValues<Group>().Select(g => new Entry(g, 12, $"Private entry {g}", true)).ToList();
        rows.Add(new(Group.Minions, 19, "Unknown", null));
        rows.Add(new(Group.Mounts, 31, "Missing", false));
        var gear = new Readings(new(19, 92), new(16, 220), Activity.Crafting, 98, 1130, new(82,140), new(234,450), Presence.Ready);
        var observed = SharedData.Collections(new(Availability.Available, gear, 324304, 77777,
            new(9, 4, 2), new(11, 14, 1, 5), [rows[0].Key], [Plan.Maps]), rows);
        var a = new Friend { Nickname = "First partner" };
        var b = new Friend { Nickname = "Second partner" };
        Assert(a.Id != b.Id, "Different local IDs");
        string wire = Encoding.UTF8.GetString(observed.For(a).Encode());
        Assert(wire == "{\"Mode\":1}", "A newly accepted invite shares only availability");
        a.Fields.Add(Scope.Job);
        a.Fields.Add(Scope.Weekly);
        a.Groups.Add(Group.Minions);
        b.Groups.Add(Group.Mounts);
        b.Fields.Add(Scope.Plans);
        b.Goals = true;
        b.Gil = true;
        var first = observed.For(a);
        var second = observed.For(b);
        Assert(first.State == new Readings(Job: gear.Job, Weekly: gear.Weekly) && first.Minions?.Length == 1 &&
            first.Mounts == null && first.Goals == null && first.Gil == null && first.Plans == null, "Independent job and minion grants");
        Assert(second.State == null && second.Minions == null && second.Mounts?.Length == 2 &&
            second.Gil == observed.Gil && second.Mgp == null && second.Goals == observed.Goals && second.Resets == null &&
            second.Plans is [Plan.Maps] && second.Wishes == null, "Independent mount, currency, interest and goal grants");
        var all = new Friend
        {
            Nickname = "Never disclosed", Credential = "Opaque credential", Fields = [..Enum.GetValues<Scope>()],
            Groups = [..Enum.GetValues<Group>()], Goals = true, Resets = true, Mgp = true, Gil = true
        };
        Assert(observed.For(all) == observed, "Approved fields preserved");
        var json = Encoding.UTF8.GetString(observed.For(all).Encode());
        Assert(!json.Contains(all.Nickname) && !json.Contains(all.Credential) && !json.Contains(all.Id.ToString()) &&
            !json.Contains("Private entry") && !json.Contains("Sender"), "No identifiers, raw labels or vault material on wire");
        var roundtrip = SharedData.Parse(observed.For(all).Encode(), all.Id, now);
        Assert(roundtrip?.View.Progress.Length == 10 && roundtrip?.Data.Resets == observed.Resets, "Live packet round trip");
        var full = SharedData.Collections(observed, Enum.GetValues<Group>().SelectMany(g =>
            Enumerable.Range(1, 1000).Select(i => new Entry(g, (uint)i, "", i % 2 == 0)))).For(all);
        var large = full.Encode();
        var decoded = SharedData.Parse(large, all.Id, now);
        Assert(large.Length > 80_000 && decoded?.View.Progress.Length == 9000 &&
            decoded.Value.View.State == gear && decoded.Value.Data.Encode().SequenceEqual(large),
            "All fields and all nine collection groups survive a large live update");
        foreach (var g in Enum.GetValues<Group>())
        {
            var onlyThis = observed.For(new() { Groups = [g] }).View(a.Id, now);
            Assert(onlyThis?.Progress.Length > 0 &&
                onlyThis.Progress.All(id => Entry.GroupOf(Math.Abs(id)) == g), "Individual collection consent " + g);
        }
        a.Groups.Clear();
        a.Fields.Clear();
        Assert(observed.For(a).FewerFieldsThan(first) && observed.For(a).State == null &&
            observed.For(b) == second, "Revocation changes one recipient only");
        b.Mode = Availability.Busy;
        b.Fields.Add(Scope.Presence);
        Assert(observed.For(b) is { Gil: 324304, Mode: Availability.Busy, State: null }, "Busy continues sharing but suppresses Ready");
        b.Mode = Availability.Unavailable;
        Assert(observed.For(b) == SharedData.Paused, "Unavailable explicitly withdraws all fields");
        b.Mode = Availability.Offline;
        Assert(observed.For(b) == SharedData.Paused, "Offline cannot generate a data update");
        b.Mode = Availability.Available;
        Assert(observed.For(b).State?.Presence == Presence.Ready, "Return to available restores grants");
        bool Reject(SharedData x) => SharedData.Parse(x.Encode(), a.Id, now) == null;
        Assert(Reject(observed with { Mode = Availability.Unavailable }), "Unavailable must be empty");
        Assert(Reject(observed with { Mode = Availability.Offline }), "Offline is transport state");
        Assert(Reject(observed with { Gil = 1_000_000_000 }), "Gil limit");
        Assert(Reject(observed with { Mounts = [rows[1].Key] }), "Wrong category");
        Assert(Reject(observed with { Plans = [Plan.Fishing, Plan.Fishing] }), "Duplicate plans");
        Assert(Reject(observed with { Mounts = [int.MinValue] }), "Unsafe identifier");
        Assert(Reject(observed with { Goals = new(3, 4, 0) }), "Invalid goal counts");
        Assert(SharedData.Parse(new byte[240001], a.Id, now) == null &&
            SharedData.Parse("{\"Mode\":1,\"Mode\":2}"u8.ToArray(), a.Id, now) == null &&
            SharedData.Parse("{\"Mode\":1,\"Other\":1}"u8.ToArray(), a.Id, now) == null,
            "Strict packet length and JSON");
        Assert(CompanionTotals.Goals("12|7|2") == new GoalCounts(12, 7, 2), "Goal totals");
        Assert(CompanionTotals.Resets("1|14|2|6") == new ResetCounts(1, 14, 2, 6), "Reset totals");
        foreach (var invalid in new[] { null, "", "-1|3|0", "1|2|0", "4|2|3|2", "1|1|1|1|0", "1|1|notes", "0|2|0|3\n", "12345678|12|2" })
            Assert(CompanionTotals.Goals(invalid) == null && CompanionTotals.Resets(invalid) == null, "Malformed IPC accepted");

        var settings = new Settings { Page = 5 };
        using var feature = Demo.Create(settings);
        Assert(settings.Page == 6, "Migrate old appearance page");
        var manual = feature.Profile.Partner;
        var one = feature.Profile.Friends[0];
        var two = feature.Profile.Friends[1];
        var last = feature.Profile.Friends[2];
        Assert(one.Display == "Available" && two.Display == "Busy" && last.Display == "Offline", "Roster states");
        var saved = JsonConvert.SerializeObject(feature.Profile);
        var again = JsonConvert.DeserializeObject<DuoProfile>(saved)!;
        Assert(again.Friends.Count == 3 && again.Friends[0].Id == one.Id && again.Friends[0].Groups.SetEquals(one.Groups)
            && again.Friends[2].Mode == Availability.Offline && again.SelectedFriend == one.Id, "Per-friend persistence");
        Assert(!saved.Contains("Received") && !saved.Contains("Comparison") && again.Friends[0].Comparison == null,
            "Live plaintext and session objects are not saved");
        feature.SelectFriend(two);
        var prior = two.Comparison;
        feature.Receive(two, new(first, first.View(one.Id, now)!, "opaque"), false);
        Assert(two.Comparison == prior, "Wrong relationship rejected");
        feature.Receive(two, new(first, first.View(two.Id, now)!, "sealed"), false);
        Assert(two.Comparison?.State.Job == gear.Job && one.Comparison?.State.Job != gear.Job && two.LastEncrypted == "sealed" &&
            !two.Online, "Per-friend updates and offline last known");
        feature.Receive(two, new(SharedData.Paused, SharedData.Paused.View(two.Id, now)!, "withdrawn"), false);
        Assert(two.Comparison?.State == new Readings() && two.Comparison.Progress.Length == 0 && two.LastEncrypted == "withdrawn",
            "Replacement forgets old permission fields");
        feature.SelectFriend(a);
        Assert(feature.Profile.SelectedFriend == two.Id, "Other character's friend cannot be selected");
        two.Credential = "opaque";
        feature.Forget(two);
        Assert(feature.Profile.Friends.Count == 2 && !feature.Profile.Friends.Contains(two) && two.Credential == "" &&
            two.LastEncrypted == "" && two.Comparison == null && two.Received == null && two.Mode == Availability.Offline,
            "Disconnect forgets live data, permissions and credentials");
        Assert(feature.Profile.Partner == manual && feature.Profile.SelectedFriend == one.Id, "Manual snapshot independent");
        feature.Receive(two, new(first, first.View(two.Id, now)!, "sealed"), false);
        Assert(two.Comparison == null && two.LastEncrypted == "", "Revoked friend cannot be restored by delayed update");
        feature.Dispose();
        Assert(one.Comparison == null && one.Received == null && !one.Online && feature.Profile.Friends.Count == 0,
            "Logout and plugin shutdown release all runtime data");
        int saves = 0;
        using var lastFriend = new Feature(new(), () =>
        {
            if (++saves == 1) throw new IOException();
        }, null, null, null, null, null, null, null, null, null, null);
        var sole = new Friend { Credential = "opaque" };
        lastFriend.Attach(new() { Friends = [sole], SelectedFriend = sole.Id }, new(), now);
        lastFriend.Forget(sole);
        Assert(sole.Credential == "" && lastFriend.Profile.Friends.Count == 0 && saves == 1,
            "Revoke locally despite temporary persistence failure");
        lastFriend.RetrySave(Environment.TickCount64 + 6000);
        Assert(saves == 2, "Retry deletion when no friends remain");
        Console.WriteLine($"PASS {checks} friendship, permission, reconnect state, persistence and IPC checks.");
    }
}
