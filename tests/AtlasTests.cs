using System.Text.Json;

namespace SentinelDuo;

internal static class AtlasTests
{
    internal static void Run()
    {
        int count = 0;
        void Check(bool condition, string reason)
        {
            if (!condition) throw new Exception(reason);
            count++;
        }

        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var receiver = new Friend
        {
            Nickname = "Local nickname", Groups = [..Enum.GetValues<Group>()],
            LastSync = now, Online = true, LiveRevision = 42
        };
        var transmitter = new Friend { Groups = [..Enum.GetValues<Group>()], Gil = true };
        var local = Enum.GetValues<Group>().SelectMany(group => new Entry[]
        {
            new(group, 12, "Shared gap", false),
            new(group, 13, "Local only", true),
            new(group, 14, "Remote only", false),
            new(group, 15, "Unknown here", null),
            new(group, 16, "Unknown there", false)
        }).ToDictionary(r => r.Key);
        var remote = SharedData.Collections(new(Availability.Available, Gil: 88000), local.Values
            .Select(row => row with { Owned = row.Id switch { 14 => true, 16 => null, _ => false }}));
        void Receive(long at)
        {
            var data = SharedData.Parse(remote.For(transmitter, at).Encode(), receiver.Id, now)!.Value;
            receiver.Received = data.Data;
            receiver.Comparison = data.View;
        }
        string Read(long collected = -1) =>
            AtlasLink.Intersect(receiver, local, collected == -1 ? now : collected, now);

        Check(!receiver.Atlas && !transmitter.Atlas && remote.For(transmitter, now).AtlasAt == null,
            "Both opt-ins default off");
        Receive(now);
        Check(Read() == "", "No consent");
        receiver.Atlas = true;
        Check(Read() == "", "Only local permission");
        transmitter.Atlas = true;
        Receive(now);
        receiver.Atlas = false;
        Check(Read() == "", "Only remote permission");
        receiver.Atlas = true;
        var data = JsonSerializer.Deserialize<Dictionary<string,uint[]>>(Read())!;
        Check(data.Keys.ToHashSet().SetEquals(["Mounts", "Minions", "Achievements", "Spells", "Fishing", "BigFish", "Sightseeing"]) &&
            data.Values.All(ids => ids is [12]), "Only mutually confirmed gaps without manual groups or private values");
        Check(Newtonsoft.Json.JsonConvert.DeserializeObject<Friend>(
            Newtonsoft.Json.JsonConvert.SerializeObject(receiver)) is { Atlas: true, LiveRevision: 0, Received: null },
            "Persist per-friend consent but no live proof");
        Check(Read(now - 181) == "" && Read(now + 1) == "" && Read(0) == "", "Stale or future local scan");
        Receive(now - 181);
        Check(Read() == "", "New update with stale remote scan");
        Receive(now + 1);
        Check(Read() == "", "Future remote scan");
        Receive(now);
        receiver.Online = false;
        Check(Read() == "", "Offline");
        receiver.Online = true;
        receiver.LiveRevision = 0;
        Check(Read() == "", "Cached update, even after reconnect");
        receiver.LiveRevision = 43;
        receiver.Mode = Availability.Unavailable;
        Check(Read() == "", "Paused locally");
        receiver.Mode = Availability.Available;
        transmitter.Mode = Availability.Unavailable;
        Receive(now);
        Check(Read() == "", "Paused remotely");
        transmitter.Mode = Availability.Busy;
        transmitter.Groups = [Group.Fishing, Group.Mounts];
        receiver.Groups = [Group.BigFish, Group.Mounts];
        Receive(now);
        Check(Read() == "{\"Mounts\":[12]}", "Only jointly enabled groups when busy");
        receiver.Groups.Remove(Group.Mounts);
        Check(Read() == "", "No groups in common");
        receiver.Groups.Add(Group.Mounts);
        transmitter.Atlas = false;
        Check(remote.For(transmitter, now).FewerFieldsThan(receiver.Received!), "Consent withdrawal drops Atlas grant");
        Receive(now);
        Check(Read() == "", "Remote opt-out clears previous permission");
        receiver.Close(true);
        Check(!receiver.Atlas && Read() == "", "Forget removes permission");
        Console.WriteLine($"PASS {count} Atlas consent, freshness, identity and intersection checks.");
    }
}
