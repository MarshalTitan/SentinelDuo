using SentinelDuo;
using System.Text;
using System.IO.Compression;
using System.Security.Cryptography;

var checks = 0;
void Check(bool ok, string reason)
{
    if (!ok) throw new Exception(reason);
    checks++;
}

{
    var prefsToTest=new Settings{Theme=4,Opacity=.75f};
    prefsToTest.Design.TextScale=1.12f;
    prefsToTest.Design.ReducedMotion=true;
    var portable=DisplayBackup.Capture(prefsToTest);
    prefsToTest.Theme=1; prefsToTest.Design.TextScale=1;
    Check(DisplayBackup.Restore(prefsToTest,portable,false) && prefsToTest.Theme==1 &&
        DisplayBackup.Restore(prefsToTest,portable,true) && prefsToTest.Theme==4 &&
        prefsToTest.Design.TextScale==1.12f && prefsToTest.Design.ReducedMotion,"Safe preview and display restore");
    Check(!DisplayBackup.Restore(prefsToTest,portable.Replace("0.75","2.6"),true) &&
        !DisplayBackup.Restore(prefsToTest,portable.Replace("Opacity","Webhook"),true) &&
        !DisplayBackup.Restore(prefsToTest,"{}",true) && !portable.Contains("Profiles") &&
        !portable.Contains("Characters") && prefsToTest.Opacity==.75f,"No personal data, partial or unsafe input");
}
TeamTests.Run(Check);
long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
Entry item = new(Group.Mounts, 31, "Enbarr", false);
Entry caught = new(Group.BigFish, 33244, "Lancetfish", true);
Entry unknown = new(Group.Achievements, 200, "Unknown", null);
Entry[] all = [item, caught, unknown];
var owner = new DuoProfile();
var peer = new DuoProfile();
var state = new Readings(new(19, 100), new(12, 20), Activity.Fishing, 80, 0,
    new(45, 140), new(0, 450), Presence.Ready);

var none = Snapshot.Create(owner, now, state, all);
Check(none.State == new Readings() && none.Progress.Length == 0 && none.Plans == null && none.Wishes == null,
    "Unexpected default sharing");
Check(!none.Valid(now), "Cannot send an empty snapshot");

owner.Share.UnionWith([Scope.Job, Scope.Presence]);
owner.Collections.UnionWith([Group.Mounts, Group.Achievements]);
owner.Wishes.Add(item.Key);
owner.Plans.Add(Plan.Trials);
var sample = Snapshot.Create(owner, now, state, all);
Check(sample.State == new Readings(Job: state.Job, Presence: Presence.Ready), "Unselected fields must be absent");
Check(sample.Progress.SequenceEqual([-item.Key]) && sample.Wishes == null && sample.Plans == null,
    "Unknown rows and private sections must be omitted");
using var key = Exchange.New();
using var copied = Exchange.FromKey(key.KeyText())!;
Check(copied != null && copied.Fingerprint() == key.Fingerprint(), "Portable session key");
Check(Exchange.FromKey("DUOKEY1.x") == null && Exchange.FromKey(null) == null, "Malformed key");
var packet = key.Seal(sample);
Check(packet != key.Seal(sample), "Fresh nonces");
var preview = copied!.Open(packet, peer, now);
Check(preview?.State == sample.State && preview.Progress.SequenceEqual(sample.Progress), "Authenticated round trip");
Check(peer.Partner == null, "No silent import");
Check(key.Open(packet, owner, now) == null, "Self import");
using var wrong = Exchange.New();
Check(wrong.Open(packet, peer, now) == null, "Wrong key");
var changed = packet[..19] + (packet[19] == 'A' ? 'B' : 'A') + packet[20..];
Check(key.Open(changed, peer, now) == null, "Corruption");
Check(key.Open("DUO1.%%", peer, now) == null && key.Open("DUO1." + new string('x', 200000), peer, now) == null,
    "Malformed and oversized input");
Check(!sample.Valid(now + 31 * 86400L) && !sample.Valid(now - 120), "Expired and future input");
Check(!(sample with { State = new(Bags: new(200, 140)) }).Valid(now), "Invalid capacity");
Check(!(sample with { State = new(Activity: (Activity)999) }).Valid(now), "Unknown activity");
Check(!(sample with { Progress = [item.Key, -item.Key] }).Valid(now), "Duplicate ownership");
Check(!(sample with { Progress = [int.MinValue] }).Valid(now), "Numeric overflow");
Check(!(sample with { Wishes = [1] }).Valid(now), "Unknown category");
Check(!(sample with { Plans = [Plan.Deep, Plan.Deep] }).Valid(now), "Duplicate plans");
// Simulate a peer with a valid key sending invalid plaintext, rather than just testing corrupt transport.
string Forge(string json)
{
    using var compressed = new MemoryStream();
    using (var zip = new BrotliStream(compressed, CompressionLevel.Fastest, true))
        zip.Write(Encoding.UTF8.GetBytes(json));
    var envelope = new byte[28 + (int)compressed.Length];
    RandomNumberGenerator.Fill(envelope.AsSpan(0, 12));
    using var aes = new AesGcm(Convert.FromBase64String(key.KeyText()[8..]), 16);
    aes.Encrypt(envelope.AsSpan(0, 12), compressed.ToArray(), envelope.AsSpan(28),
        envelope.AsSpan(12, 16), "DUO1"u8);
    return "DUO1." + Convert.ToBase64String(envelope);
}
var json = System.Text.Json.JsonSerializer.Serialize(sample);
Check(key.Open(Forge(json), peer, now) != null, "Authenticated fixture validity");
Check(key.Open(Forge(json[..^1] + ",\"Extra\":42}"), peer, now) == null, "Unrecognized fields");
Check(key.Open(Forge(json[..^1] + ",\"At\":" + now + "}"), peer, now) == null, "Duplicate fields");
Check(key.Open(Forge(json + new string(' ', 310000)), peer, now) == null, "Expansion limit");
Check(key.Open(Forge("{"), peer, now) == null, "Broken JSON");
Check(key.Open(Forge("null"), peer, now) == null, "Null input");
Check(key.Open(Forge(json.Replace("\"Progress\":[-" + item.Key + "]", "\"Progress\":null")), peer, now) == null,
    "Missing progress");
Check(!(sample with { StatusAt = now - 899 }).Fresh(now + 2), "Sending later never extends ready state");
Check(!(sample with { ProgressAt = now + 1 }).Valid(now), "Collection date cannot be after export");
Check(none.StatusAt == null && none.ProgressAt == null, "No hidden timestamps");
peer.Partner = preview;
Check(key.Open(packet, peer, now) == null, "Replay");
Check(!(sample with { Sender = Guid.NewGuid(), At = now + 1 }).CanAccept(peer, now), "Third party");
Check((sample with { At = now + 1 }).CanAccept(peer, now), "Fresh replacement");
var list = new Planning(peer, Presence.Ready, all, now);
Check(list.Match(item, Filter.BothMissing) && list.Match(item, Filter.Together) && !list.Match(item, Filter.Now),
    "Not farmable now until both mark interest");
Check(!list.Match(caught, Filter.PartnerMissing) && list.Partner(caught.Key) == null, "Unavailable is not missing");
Check(!list.Match(unknown, Filter.BothMissing), "Local unknown is not missing");

owner.Share.UnionWith([Scope.Plans, Scope.Wishes]);
owner.Collections.Add(Group.BigFish);
peer.Plans.Add(Plan.Trials);
peer.Favorites.Add(item.Key);
peer.Wishes.Add(item.Key);
peer.Partner = Snapshot.Create(owner, now, state, all);
list = new Planning(peer, Presence.Ready, all, now);
Check(list.Match(item, Filter.Now) && list.Match(item, Filter.Favorites) && list.Match(item, Filter.Wishes),
    "Mutual intent and explicit availability");
Check(list.Match(caught, Filter.BothOwned) && list.Match(caught with { Owned = false }, Filter.MineMissing) &&
    list.Match(item with { Owned = true }, Filter.PartnerMissing), "Asymmetric and complete pairs");
Check(list.JointWishes == 1 && list.Picks.First().Target == item.Name && list.Picks.First().Reason.Contains("Whorleater"),
    "Curated shared mount route");
Check(!new Planning(peer, Presence.Ready, all, now + 901).Match(item, Filter.Now), "Stale partner readiness");
Check(!new Planning(peer, Presence.Busy, all, now).Match(item, Filter.Now), "Local busy");
Check(!Routes.Open(9999, now), "Unknown fish gets no forecast");
foreach (var fish in Routes.Targets)
{
    long day = now / 4200;
    var found = Enumerable.Range(0, 7500).Select(d => (day + d) * 4200 + fish.Start * 175)
        .First(t => Routes.Open(fish.Id, t));
    Check(!Routes.Open(fish.Id, found - 1) && !Routes.Open(fish.Id, found + (fish.End - fish.Start) * 175),
        "Fish window boundaries");
}

for (var i = 0; i < 111; i++) peer.Log(Plan.Trials, now + i);
Check(peer.History.Count == 100 && peer.Counts[Plan.Trials] == 111, "Bounded history");
peer.Undo();
Check(peer.History.Count == 99 && peer.Counts[Plan.Trials] == 110, "Manual correction");
var relic = Manual.Relics(peer).First();
Check(relic.Owned == null, "Manual relic defaults to unknown");
peer.Relics[relic.Key] = false;
Check(Manual.Relics(peer).First().Owned == false, "Manual relic recording");
var originalAlias = peer.Alias;
peer.Share.Add(Scope.Presence);
peer.HubSummary = true;
peer.Disconnect();
Check(!peer.HubSummary && peer.Partner == null && peer.Alias != originalAlias && peer.Share.Count == 0 &&
    peer.Collections.Count == 0 && peer.Wishes.Contains(item.Key), "Forget partner and revoke export permissions");

var testSettings = new Settings();
using var demo = Demo.Create(testSettings);
Check(demo.Summary().Contains("private"), "Old Hub consent cannot leak a new live friend");
demo.SelectFriend(null);
Check(demo.Summary().Contains("Ready") && demo.Summary().Length < 160, "Hub endpoint contains compact summary");
Check(!demo.Command("collections") && testSettings.Page == 1, "Direct page command");
var profileJson = Newtonsoft.Json.JsonConvert.SerializeObject(demo.Profile);
var reloaded = Newtonsoft.Json.JsonConvert.DeserializeObject<DuoProfile>(profileJson);
Check(reloaded?.Partner?.State == demo.Profile.Partner?.State &&
      reloaded!.Partner!.Progress.SequenceEqual(demo.Profile.Partner!.Progress) &&
      reloaded.Plans.SetEquals(demo.Profile.Plans), "Profile serialization");
using var empty = new Feature(new Settings(), () => { }, null, null, null, null, null, null, null, null, null, null);
empty.Attach(new(), new(), now);
Check(empty.Summary().Contains("private"), "No default presence broadcast");
var huge = sample with { Progress = Enumerable.Range(1, 24000).Select(id => Entry.KeyFor(Group.Achievements, (uint)id)).ToArray() };
Check(key.Open(key.Seal(huge), new(), now)?.Progress.Length == 24000, "Bounded large exchange");
Check(!empty.Command("share"), "Sharing opens through the host");
empty.ReadPartnerKey(key.KeyText());
var firstPrint = empty.CurrentFingerprint;
Check(firstPrint == key.Fingerprint() && empty.CandidateFingerprint == null, "Receive a first key");
empty.ReadPartnerKey(wrong.KeyText());
Check(empty.CurrentFingerprint == firstPrint && empty.CandidateFingerprint == wrong.Fingerprint(),
    "Keep the current key while reviewing a replacement");
empty.ReadPartnerKey(packet);
Check(empty.CurrentFingerprint == firstPrint && empty.CandidateFingerprint == null, "Misplaced snapshot cannot replace the key");
empty.ReadPartnerKey(key.KeyText());
Check(empty.CandidateFingerprint == null, "Pasting the same key is idempotent");
empty.Profile.Share.Add(Scope.Job);
empty.ReadPartnerKey(wrong.KeyText());
empty.ConfirmPartnerKey();
Check(empty.CurrentFingerprint == wrong.Fingerprint() && empty.CandidateFingerprint == null && empty.Profile.Share.Contains(Scope.Job),
    "A confirmed replacement preserves sharing choices");
empty.ReadPartnerKey(key.KeyText());
empty.Dispose();
Check(empty.CurrentFingerprint == null && empty.CandidateFingerprint == null, "Unload clears both keys");
LiveTests.Run();
FriendTests.Run();
ActivityTests.Run();
AtlasTests.Run();
SentinelDuo.SurfaceTests.Run();
Console.WriteLine($"Sentinel Duo passed {checks} checks.");
