using System.Text;
using Newtonsoft.Json;

namespace SentinelDuo;

internal static class ActivityTests
{
    public static void Run()
    {
        var checks = 0;
        void Check(bool ok, string reason) { if (!ok) throw new Exception(reason); checks++; }
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var f = new Friend { Nickname = "Private association", PartyBinding = "private-cache",
            Credential = "private-credential", AchievementId = 200, RequestSent = now };
        var goal = new ProgressUpdate(200, false, 21, 100);
        var sampled = new LiveActivity(now, false, true, 23, true, 64, null, 15, true, new(4, 5),
            new(300, 500), new(500, 520), new(200, 400), false, 6, new(Work.Hunts, WorkPhase.Running, 75), 30);
        var all = new SharedData(Availability.Available,
            new(Activity: Activity.Combat, Place: new(1, 2), Job: new(1, 45)), Live: sampled);
        var empty = all.For(f, now: now, goal: goal);
        Check(Encoding.UTF8.GetString(empty.Encode()) == "{\"Mode\":1}", "No default sharing from upgrades");
        f.Fields.Add(Scope.Place);
        Check(all.For(f).State == new Readings(Place: new(1, 2)) && all.For(f).Live == null, "Legacy grant stays narrow");
        f.Fields.Clear();
        foreach (var group in Enum.GetValues<LiveField>())
        {
            f.Live = [group];
            var data = all.For(f, now: now, goal: goal);
            var bytes = data.Encode();
            var body = Encoding.UTF8.GetString(bytes);
            Check(!body.Contains("private", StringComparison.OrdinalIgnoreCase) && !body.Contains(f.Id.ToString()) &&
                !body.Contains("State") && !body.Contains("Alias") && !body.Contains("Nickname"), "No identity " + group);
            Check(SharedData.Parse(bytes, f.Id, now)?.Data == data, "Validated round trip " + group);
            var expected = new LiveActivity(now);
            expected = group switch
            {
                LiveField.Context => expected with { Loading = false, PvP = true },
                LiveField.Duty => expected with { Duty = 23, Started = true, Elapsed = 64 },
                LiveField.Combat => expected with { Combat = true },
                LiveField.Queue => expected with { Queued = 15 },
                LiveField.Health => expected with { HP = sampled.HP },
                LiveField.Mana => expected with { MP = sampled.MP },
                LiveField.CraftingPoints => expected with { CP = sampled.CP },
                LiveField.GatheringPoints => expected with { GP = sampled.GP },
                LiveField.Party => expected with { Party = 6 },
                LiveField.Life => expected with { Dead = false },
                LiveField.Workflow => expected with { Workflow = sampled.Workflow },
                LiveField.Estimate => expected with { Estimate = 30 },
                LiveField.Achievement => expected with { Achievement = goal },
                LiveField.Hub => expected with { Hub = true },
                LiveField.PartyRequests => expected with { RequestsEnabled = true, Request = now },
                _ => throw new Exception("Missing permission test")
            };
            Check(data.Live == expected, "No unrelated fields " + group);
        }

        f.Live = [..Enum.GetValues<LiveField>()];
        f.Fields = [Scope.Place, Scope.Job, Scope.Activity];
        var sent = all.For(f, now: now, goal: goal);
        Check(all.For(f, now: now + 30, goal: goal with { Row = 202 }).Live is { Request: null, Achievement: null },
            "Stale requests and unrelated achievement filtered");
        var transition = (all with { Live = sampled with { Loading = true } }).For(f, now: now, goal: goal);
        Check(transition == new SharedData(f.Mode, Live: new(now, true)) && transition.FewerFieldsThan(sent),
            "Loading withdraws the previous location and all readings");
        Check(SharedData.Parse(transition.Encode(), f.Id, now)?.Data == transition, "Loading signal is valid");
        Check(SharedData.Parse((transition with { State = all.State }).Encode(), f.Id, now) == null, "No old state during loading");
        f.Mode = Availability.Unavailable;
        Check(all.For(f, now: now, goal: goal) == SharedData.Paused, "Unavailable revokes live readings");
        f.Mode = Availability.Available;
        f.Online = true;
        f.Received = sent;
        f.LastSync = now;
        Check(f.LiveSummary(now) && !f.LiveSummary(now + 31), "Hub freshness bound");
        f.Live.Remove(LiveField.Hub);
        Check(!f.LiveSummary(now), "Local Hub gate");
        f.Live.Add(LiveField.Hub);
        f.Received = sent with { Live = sent.Live! with { Hub = null } };
        Check(!f.LiveSummary(now), "Remote Hub gate");
        f.Received = sent;
        f.Online = false;
        Check(!f.LiveSummary(now), "No cached disclosure");

        foreach (var bad in new[]
        {
            sampled with { Sample = now + 61 }, sampled with { Queued = -1 }, sampled with { Party = 25 },
            sampled with { Duty = 1_000_000 }, sampled with { Workflow = new((Work)999, WorkPhase.Running) },
            sampled with { HP = new(101, 100) }, sampled with { GP = new(-1, 100) }, sampled with { MP = new(0, 0) },
            sampled with { Estimate = -1 }, sampled with { Achievement = new(12, null, 20, 10) },
            sampled with { Request = now }, sampled with { RequestsEnabled = true, Request = now + 99 },
            sampled with { Loading = true }
        }) Check(SharedData.Parse((sent with { Live = bad }).Encode(), f.Id, now) == null, "Rejected invalid live reading");
        Check(ProgressUpdate.Read(200, false, "21|100") == goal && ProgressUpdate.Read(200, null, "x|5") == null &&
            ProgressUpdate.Read(200, true, "2|0") == new ProgressUpdate(200, true), "Optional counter gate");
        Check(WorkUpdate.Read(Work.Workshop, "Running", 1, 4) == new WorkUpdate(Work.Workshop, WorkPhase.Running, 25) &&
            WorkUpdate.Read(Work.Azure, "Idle", 0, 0) == null, "No invented workflow clear");
        var finished = sent with { Live = sent.Live! with { Achievement = goal with { Completed = true }, PvP = false,
            Cleared = now, Workflow = new(Work.Hunts, WorkPhase.Completed, 100) } };
        Check(LiveActivity.Events(sent, finished, false, now).SequenceEqual([FriendAlert.Online]), "No offline replay");
        Check(LiveActivity.Events(sent with { Mode = Availability.Busy }, finished, true, now).SequenceEqual(
            [FriendAlert.Available, FriendAlert.Duty, FriendAlert.PvP, FriendAlert.Achievement, FriendAlert.Workflow]),
            "Independent alerts require positive transitions");
        Check(!LiveActivity.Events(finished, finished, true, now).Any(), "No duplicate alerts");
        var timer = new ActivityClock();
        Check(timer.Sample(5, false, true, now) == (null, 0) && timer.Sample(5, false, true, now + 15) == (null, 15),
            "Observed queue time");
        timer.Start(10, now + 20);
        Check(timer.Sample(10, true, false, now + 45) == (25, null), "Queue to duty");
        timer.Complete(now + 50);
        Check(timer.Sample(10, true, false, now + 55).Duty == 30, "Duty clear freezes time");
        Check(timer.Sample(5, false, false, now + 75) == (null, null) && timer.Completed != null, "Return without losing completion");
        timer.Reset();
        Check(timer.Completed == null, "Logout removes activity history");
        foreach (var bad in new[] { "", "No Space", "AB CD@Bad;cmd", "AB CD@Bad\n", "AB CD@Bad@World", "/invite AB CD@World", "A B@World" })
            Check(PartyAddress.Parse(bad) == null, "Invalid local address");
        Check(PartyAddress.Parse("First Last@World") == new PartyAddress("First Last", "World"), "Local-only target");
        Check(PartyAddress.Block(true, 8, false, false, false, false) == "Already in Party" &&
            PartyAddress.Block(false, 8, true, false, false, false) == "Party Full" &&
            PartyAddress.Block(false, 1, true, false, false, true) != null &&
            PartyAddress.Block(false, 1, true, false, false, false) == null, "Invite restrictions");
        f.Input = f.Target = "First Last@World";
        f.Notify.Add(FriendAlert.Online);
        var saved = JsonConvert.SerializeObject(f);
        Check(!saved.Contains("@World") && !saved.Contains("RequestSent") && !saved.Contains("Received"),
            "No cleartext association or live data persisted");
        var read = JsonConvert.DeserializeObject<Friend>(saved)!;
        Check(read.Notify.SetEquals(f.Notify) && read.Live.SetEquals(f.Live) && read.AchievementId == 200 &&
            read.PartyBinding == f.PartyBinding && read.Target == "", "Settings persistence");
        read.Close(true);
        Check(read.PartyBinding == "" && read.Live.Count == 0 && read.Notify.Count == 0 && read.AchievementId == 0,
            "Disconnect removes all new grants");
        Console.WriteLine($"PASS {checks} live privacy, activity, transition, alert, invitation and persistence checks.");
    }
}
