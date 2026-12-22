using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace SentinelDuo;

internal sealed partial class Feature
{
    private const int MaximumFriends = 16;
    private readonly IDalamudPluginInterface? ipc;
    private readonly IFramework? framework;
    private readonly IUnlockState? unlocks;
    private string localKey = "";
    private LiveLink? pending;
    private Friend? candidateFriend;
    private SharedData shared = new(Availability.Available);
    private long nextCheck, nextSample, nextFlush, nextAdvance;
    private bool suspended, unsaved;
    private const string RetryNotice = "Local save unavailable. Keep Duo loaded while it retries.";
    private int unlockDirty;
    private Friend? Selected => Profile.SelectedFriend == Guid.Empty ? null :
        Profile.Friends.Find(f => f.Id == Profile.SelectedFriend);
    private Snapshot? Peer => Selected is { } f ? f.Comparison : Profile.Partner;
    private bool ShareCollections => Profile.Friends.Exists(f => f.Sending && f.Groups.Count > 0);
    private bool HasReadings() => Profile.Friends.Exists(f =>
        f.Sending && f.Fields.Any(s => s is >= Scope.Job and <= Scope.Weekly));
    private string Context(Guid id) => $"{localKey}/{id:N}";

    private void RefreshLists() => shared = shared with { Wishes = Profile.Wishes.ToArray(), Plans = Profile.Plans.ToArray() };
    private void Unlocked(Lumina.Excel.RowRef _) => Interlocked.Exchange(ref unlockDirty, 1);

    private void StartFriends()
    {
        nickname = Selected?.Nickname ?? "";
        rosterStart = Math.Max(0, Profile.Friends.FindIndex(f => f.Id == Profile.SelectedFriend)) / RosterSize * RosterSize;
        foreach (var f in Profile.Friends)
        {
            f.Planner ??= new();
            f.Planner.Grants ??= [];
            f.Planner.Sessions ??= [];
            f.Planner.Sessions.RemoveAll(r=>r==null || !TogetherRules.CheckRun(r,Now));
            RestoreBinding(f);
            if (f.LastEncrypted.Length > 0 && f.LastSync > 0 && f.LastSync <= Now + 60)
                f.Restoring = PeerChannel.Restore(localKey, f.Id, f.LastEncrypted, f.LastSync);
            if (f.Mode != Availability.Offline) Resume(f);
        }
    }

    private void Resume(Friend f)
    {
        if (f.Channel != null || f.Failed || localKey.Length == 0 || !Enum.IsDefined(f.Mode)) return;
        var link = LiveLink.Resume(f.Relay, Context(f.Id), f.Credential);
        if (link != null) f.Channel = new(link, localKey, f.Id);
        else f.Failed = true;
    }

    private void CloseFriends()
    {
        if (pending?.Credential != null) CompleteInvite();
        CancelInvite();
        for (int i = Profile.Friends.Count - 1; i >= 0; --i)
        {
            var f = Profile.Friends[i];
            if (Detach(f)) f.Close(false);
        }
        if (unsaved) SaveFriends();
        localKey = "";
        shared = new(Availability.Available);
        forgetFriend = Guid.Empty;
        adding = accepting = suspended = false;
        nickname = newName = inviteCode = "";
        friendNotice = unsaved ? RetryNotice : "";
        address = LiveLink.DefaultRelay;
        rosterStart = 0;
        nextCheck = nextAdvance = nextSample = 0;
        if (!unsaved) nextFlush = 0;
    }

    private void Suspend()
    {
        if (suspended) return;
        suspended = true;
        for (int i = Profile.Friends.Count - 1; i >= 0; --i)
            Detach(Profile.Friends[i]);
        Rebuild();
    }

    // A peer can revoke between the last poll and a logout, transition or local
    // offline action. Close first so all accepted goodbyes are visible, then
    // remove that relationship and its keys instead of resuming it later.
    private bool Detach(Friend f)
    {
        var channel = f.Channel;
        channel?.Close(false);
        f.Channel = null;
        f.BeforeLoad = null;
        f.RequestSent = 0;
        f.Online = false;
        f.LiveRevision = 0;
        if (channel?.Revoked != true) return true;
        Forget(f);
        if (!unsaved) friendNotice = "Your friend disconnected. A new invite is required.";
        return false;
    }

    private void Background(IFramework _)
    {
        var clock = Environment.TickCount64;
        if (clock < nextCheck)
        {
            // A bounded scan may progress while the window is hidden. Never touch network state here.
            if (scan != null && clock >= nextAdvance && ShareCollections)
            {
                if (game?.Available == true && player?.ContentId == character) Advance(Now);
            }
            return;
        }
        nextCheck = clock + 300;
        try
        {
            // This must run even after deleting the final contact or signing out.
            RetrySave(clock);
            if (game == null || player == null) return;
            if (game.Transition && character != 0 && (player.ContentId == 0 || player.ContentId == character))
            {
                Loading(clock);
                return;
            }
            if (loading) { loading = false; RefreshLive(); }
            if (!game.Available) { Suspend(); return; }
            if (character != player.ContentId && !settings.Profiles.Values.Any(p => p.Friends.Count > 0))
            {
                if (character != 0) Reset();
                nextCheck = clock + 2000;
                return;
            }
            if (character == player.ContentId && Profile.Friends.Count == 0 && pending == null)
            {
                nextCheck = clock + 2000;
                return;
            }
            if (!Update(false)) return;
            if (suspended)
            {
                suspended = false;
                nextSample = 0;
                foreach (var f in Profile.Friends)
                    if (f.Mode != Availability.Offline) Resume(f);
            }
            if (ipc!=null && SentinelCore.UI.PlanningPort.Private(ipc))
            {
                masked=true;
                foreach(var f in Profile.Friends) f.Channel?.Withdraw();
                return;
            }
            masked=false;
            CompleteInvite();
            PollFriends(clock);
        }
        catch (Exception)
        {
            // Never write diagnostics containing a code, endpoint, credential or remote data.
            Suspend();
            nextCheck = clock + 5000;
            friendNotice = "Live readings paused. Retrying shortly.";
        }
    }

    private void PollFriends(long clock)
    {
        if (clock >= nextSample)
        {
            nextSample = clock + 1000;
            if (Collected > 0 && Now - Collected > 180 && ShareCollections)
                shared = SharedData.Collections(shared, []);
            ReadExtras();
            ReadFarm();
            foreach (var f in Profile.Friends)
                f.Channel?.Send(shared.For(f, Collected, Now, ReadGoal(f), farm, roadmap));
        }
        PollReceipts();
    }

    private void PollReceipts()
    {
        for (int i = Profile.Friends.Count - 1; i >= 0; --i)
        {
            var f = Profile.Friends[i];
            if (f.Restoring is { IsCompleted: true } opening)
            {
                f.Restoring = null;
                if (opening.IsCompletedSuccessfully && opening.Result is { } last)
                    Receive(f, last, true);
            }
            if (f.Channel is not { } channel) continue;
            if (channel.Failed || channel.Revoked)
            {
                if (!Detach(f)) continue;
                f.Failed = true;
                if (Selected == f) Rebuild();
                continue;
            }
            if (channel.Read(Now) is { } frame && channel.IsCurrent(frame.Revision)) Receive(f, frame, false);
            if (!channel.Online && f.Online)
            {
                f.Online = false;
                f.BeforeLoad = null;
                if (Selected == f) Rebuild();
            }
        }
    }

    internal void RetrySave(long clock)
    {
        if (unsaved && clock >= nextFlush) SaveFriends();
    }

    private string? ReadLocal(string name)
    {
        try
        {
            var gate = ipc?.GetIpcSubscriber<string>(name);
            return gate?.HasFunction == true ? gate.InvokeFunc() : null;
        }
        catch (Exception) { return null; }
    }

    private void ReadExtras()
    {
        // The UI shows minutes. Keep the real sampled value until it displays a different minute.
        var oldFood = shared.State?.Food;
        var observation = oldFood != null && (oldFood + 59) / 60 == (State.Food + 59) / 60
            ? State with { Food = oldFood } : State;
        var currency = Observations.Currency(Profile.Friends.Exists(f => f.Sending && f.Gil),
            Profile.Friends.Exists(f => f.Sending && f.Mgp));
        shared = shared with
        {
            State = observation, Gil = currency.Gil, Mgp = currency.Mgp, Live = ReadLive(Now),
            Goals = Profile.Friends.Exists(f => f.Sending && f.Goals)
                ? CompanionTotals.Goals(ReadLocal("Sentinel.SentinelGoals.Duo.v1")) : null,
            Resets = Profile.Friends.Exists(f => f.Sending && f.Resets)
                ? CompanionTotals.Resets(ReadLocal("Sentinel.SentinelReset.Duo.v1")) : null
        };
    }

    internal void Receive(Friend f, PeerChannel.Receipt packet, bool restored)
    {
        if (!Profile.Friends.Contains(f) || packet.View.Sender != f.Id) return;
        var online = !restored && f.Channel?.Online == true;
        var old = f.Comparison;
        bool withdrawn = !restored && f.Received != null && packet.Data.FewerFieldsThan(f.Received);
        var relevant = f.Online != online || f.Received?.Mode != packet.Data.Mode ||
            old == null || old.State.Presence != packet.View.State.Presence ||
            !old.Progress.AsSpan().SequenceEqual(packet.View.Progress) ||
            !old.Wishes.AsSpan().SequenceEqual(packet.View.Wishes) ||
            !old.Plans.AsSpan().SequenceEqual(packet.View.Plans);
        if (online) LiveAlerts(f, packet.Data);
        f.Restoring = null;
        f.Received = packet.Data;
        f.Comparison = packet.View;
        f.Online = online;
        f.LiveRevision = online ? packet.Revision : 0;
        CheckTogether(f);
        if (!restored)
        {
            f.LastSync = packet.View.At;
            f.LastEncrypted = packet.Sealed;
            unsaved = true;
            if (withdrawn) SaveFriends();
        }
        if (!relevant || Selected != f) return;
        var previous = board;
        Rebuild();
        if (!online) return;
        if (old?.State.Presence != Presence.Ready && f.Comparison.State.Presence == Presence.Ready)
            Alert("Your selected friend marked ready.");
        var gained = Profile.Wishes.Count(id => previous.Partner(id) == false && board.Partner(id) == true);
        if (gained > 0) Alert($"Your selected friend collected {gained} wishlist item(s).");
    }

    private void SaveFriends()
    {
        try
        {
            save();
            unsaved = false;
            if (friendNotice == RetryNotice) friendNotice = "Saved.";
            nextFlush = Environment.TickCount64 + 90_000;
        }
        catch (Exception)
        {
            unsaved = true;
            nextFlush = Environment.TickCount64 + 5000;
            friendNotice = RetryNotice;
        }
    }

    internal void SelectFriend(Friend? f)
    {
        if (f != null && !Profile.Friends.Contains(f)) return;
        Profile.SelectedFriend = f?.Id ?? Guid.Empty;
        nickname = f?.Nickname ?? "";
        forgetFriend = Guid.Empty;
        offset = 0;
        Rebuild();
        SaveFriends();
    }

    internal void Forget(Friend f)
    {
        if (!Profile.Friends.Remove(f)) return;
        f.Close(true);
        if (f.Id == Profile.SelectedFriend) SelectFriend(Profile.Friends.FirstOrDefault());
        else SaveFriends();
        if (!unsaved) friendNotice = "Friend removed. Future sharing requires a new invite.";
    }

    internal void ApplyPrivacy(Friend f)
    {
        if (!Profile.Friends.Contains(f)) return;
        f.RequestSent = 0;
        f.BeforeLoad = null;
        if (!f.Sending) f.Planner.Reset();
        CheckTogether(f);
        if (f.Mode == Availability.Offline)
        {
            if (!Detach(f)) return;
        }
        else
        {
            Resume(f);
            // A companion may have withdrawn consent or unloaded since our
            // previous IPC read. The next framework sample alone can republish.
            f.Channel?.Withdraw();
            if (f.Groups.Count != 0)
            {
                if (Collected > 0 && Now - Collected <= 180)
                    shared = SharedData.Collections(shared, Rows.Values);
                else
                {
                    shared = SharedData.Collections(shared, []);
                    nextScan = 0;
                }
            }
        }
        nextSample = nextCheck = 0;
        Rebuild();
        SaveFriends();
    }

    private void CancelInvite()
    {
        pending?.Dispose();
        pending = null;
        candidateFriend = null;
        inviteCode = "";
        accepting = false;
    }

    private void BeginInvite(bool create)
    {
        if (pending != null || Profile.Friends.Count >= MaximumFriends || localKey.Length == 0)
        {
            friendNotice = "Finish the current invite or remove a friend before adding another.";
            return;
        }
        var relay = address.Trim();
        if (!LiveLink.ValidRelay(relay))
        {
            friendNotice = "Enter the same secure relay address as your friend.";
            return;
        }
        string proof = "";
        if (!create && (!FriendInvite.TryRead(inviteCode.Trim(), out proof, out var route) ||
            route.Length != 0 && !string.Equals(route, relay, StringComparison.OrdinalIgnoreCase)))
        {
            friendNotice = "Check the complete code and matching relay address.";
            return;
        }
        var id = Guid.NewGuid();
        pending = create ? LiveLink.Create(relay, Context(id)) : LiveLink.Join(relay, Context(id), proof);
        inviteCode = "";
        if (pending == null)
        {
            friendNotice = create ? "Unable to start a secure invite." : "Invalid or expired code. Request a new invite.";
            return;
        }
        var label = CleanName(newName);
        candidateFriend = new() { Id = id, Nickname = label.Length > 0 ? label : $"Friend {Profile.Friends.Count + 1}", Relay = relay };
        nextCheck = 0;
        friendNotice = "Waiting for your friend…";
        if (create && pending.InviteCode is { } code) CopyInvite(code);
    }

    private void CompleteInvite()
    {
        if (pending == null || candidateFriend == null) return;
        if (pending.Credential is { Length: > 0 } sealedKey && !pending.Revoked)
        {
            var f = candidateFriend;
            f.Credential = sealedKey;
            f.Channel = new(pending, localKey, f.Id);
            pending = null;
            candidateFriend = null;
            Profile.Friends.Add(f);
            rosterStart = ((Profile.Friends.Count - 1) / RosterSize) * RosterSize;
            adding = accepting = false;
            friendNotice = "Friend added. Choose what to share with this friend.";
            newName = inviteCode = "";
            nextSample = 0;
            SelectFriend(f);
        }
        else if (pending.Expired || pending.Revoked || pending.Failed)
        {
            var failed = pending.Failed;
            CancelInvite();
            friendNotice = failed ? "Pairing failed. Check Windows credential storage." :
                "Invite expired or cancelled. Create a new code.";
        }
    }

    private static string CleanName(string text) => new string(text.Where(c => !char.IsControl(c) &&
        char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format).Take(32).ToArray()).Trim();
}
