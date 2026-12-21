using System.Text;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using Lumina.Excel.Sheets;

namespace SentinelDuo;

internal sealed record PartyAddress(string Name, string World)
{
    internal static PartyAddress? Parse(string? entry)
    {
        if (entry?.Length is not (> 0 and <= 64) || entry.Split('@') is not [var name, var world] ||
            name.Length is < 5 or > 21 || name.Split(' ') is not [var first, var last] ||
            world.Length is 0 or > 32 || !world.All(char.IsAsciiLetter)) return null;
        static bool Good(string part) => part.Length is >= 2 and <= 15 && char.IsAsciiLetter(part[0]) &&
            part.All(c => char.IsAsciiLetter(c) || c is '\'' or '-');
        return Good(first) && Good(last) ? new(name, world) : null;
    }

    internal static string? Block(bool joined, int count, bool leader, bool alliance, bool occupied, bool cooling)
    {
        if (joined) return "Already in Party";
        if (count >= 8) return "Party Full";
        if (alliance) return "Alliance management is unavailable here.";
        if (count > 1 && !leader) return "Only the party leader can invite.";
        if (occupied) return "Leave combat, duty, queue or event before inviting.";
        if (cooling) return "Wait 30 seconds between invitations.";
        return null;
    }
}

internal sealed partial class Observations
{
    internal ushort WorldId(string world)
    {
        foreach (var row in data.GetExcelSheet<World>())
            if (row.RowId is > 0 and <= ushort.MaxValue && row.IsPublic &&
                string.Equals(row.Name.ToString(), world, StringComparison.OrdinalIgnoreCase)) return (ushort)row.RowId;
        return 0;
    }

    internal string? Blocked(IPartyList? party, PartyAddress? target, bool cooling)
    {
        if (!Available || party == null) return "Waiting for party information.";
        bool joined = false;
        for (var i = 0; target != null && i < party.Length; i++)
            if (party[i] is { } member &&
                string.Equals(member.Name.TextValue, target.Name, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(member.World.ValueNullable?.Name.ToString(), target.World, StringComparison.OrdinalIgnoreCase))
                joined = true;

        var leader = party.Length <= 1 || party.PartyLeaderIndex < party.Length &&
            (ulong)(party[(int)party.PartyLeaderIndex]?.ContentId ?? 0) == player.ContentId;
        var busy = client.IsPvPExcludingDen || condition[ConditionFlag.BoundByDuty] ||
            condition[ConditionFlag.BoundByDuty56] || condition[ConditionFlag.BoundByDuty95] ||
            condition[ConditionFlag.InCombat] || condition[ConditionFlag.InDutyQueue] ||
            condition[ConditionFlag.Occupied] || condition[ConditionFlag.OccupiedInEvent] ||
            condition[ConditionFlag.WatchingCutscene] || objects.LocalPlayer?.IsDead == true;
        return PartyAddress.Block(joined, party.Length, leader, party.IsAlliance, busy, cooling);
    }

    // Only a local button may call this function. Resolve the configured name and
    // home world again at click time. Never accept a network-provided ID or command.
    internal unsafe string Invite(PartyAddress target)
    {
        ushort world = WorldId(target.World);
        if (world == 0) return "Check your friend's home world.";
        var list = InfoProxyFriendList.Instance();
        var service = InfoProxyPartyInvite.Instance();
        if (list == null || service == null) return "Party service unavailable.";
        if (list->EntryCount is 0 or > 200 || list->InfoProxyCommonList.CharData == null)
            return "Load your native game friend list before inviting.";
        var entry = list->InfoProxyCommonList.GetEntryByName(target.Name, world);
        if (entry == null || entry->ContentId == 0 || entry->HomeWorld != world ||
            !string.Equals(entry->NameString, target.Name, StringComparison.OrdinalIgnoreCase) ||
            entry->WaitingForFriendListApproval)
            return "Check the local association and load your in-game friend list.";
        if (entry->ContentId == player.ContentId) return "Cannot invite yourself.";
        bool same = player.CurrentWorld.RowId == (entry->CurrentWorld == 0 ? world : entry->CurrentWorld);
        bool sent = same ? service->InviteToParty(entry->ContentId, entry->NameString, world) :
            service->InviteToPartyContentId(entry->ContentId, 0);
        return sent ? "Invitation sent. Watch the game for acceptance." :
            "Game declined the invitation. Check status and world restrictions.";
    }
}

internal sealed partial class Feature
{
    private long nextPartyInvite;
    private void RestoreBinding(Friend f)
    {
        if (f.PartyBinding is not { Length: > 0 and <= 4096 }) return;
        var bytes = LiveVault.Unprotect("party/" + Context(f.Id), f.PartyBinding);
        if (bytes == null) return;
        var text = Encoding.UTF8.GetString(bytes);
        if (PartyAddress.Parse(text) != null) f.Target = f.Input = text;
    }

    private void Bind(Friend f)
    {
        var text = f.Input.Trim();
        if (text.Length == 0)
        {
            f.Target = f.Input = f.PartyBinding = "";
            f.PartyNote = "Local association removed.";
        }
        else
        {
            var target = PartyAddress.Parse(text);
            if (target == null || game?.WorldId(target.World) is null or 0)
            {
                f.PartyNote = "Enter a character first and last name followed by @HomeWorld.";
                return;
            }
            if (LiveVault.Protect("party/" + Context(f.Id), Encoding.UTF8.GetBytes(text)) is not { } saved)
            {
                f.PartyNote = "Windows credential storage unavailable.";
                return;
            }
            f.PartyBinding = saved;
            f.Input = f.Target = text;
            f.PartyNote = "Local party association saved.";
        }
        SaveFriends();
    }

    private string? InvitationBlock(Friend f)
    {
        if (game == null || player?.ContentId != character) return "Sign in first.";
        if (!f.Fresh(Now) || !f.Sending || f.Received?.Mode != Availability.Available ||
            f.Received.Live?.Loading == true) return "Both friends must be connected and the recipient available.";
        if (f.Received.Live?.Party >= 8) return "Party Full";
        if (f.Received.Live is { Duty: > 0 } or { PvP: true }) return "Friend in a duty or PvP.";
        return game.Blocked(party, PartyAddress.Parse(f.Target), Now < f.NextInvite || Now < nextPartyInvite);
    }

    private void PartyAction(Friend f, bool request)
    {
        if (!Profile.Friends.Contains(f)) return;
        if (InvitationBlock(f) is { } blocked) { f.PartyNote = blocked; return; }
        if (request)
        {
            if (!f.Live.Contains(LiveField.PartyRequests) || f.Received?.Live?.RequestsEnabled != true)
            {
                f.PartyNote = "Enable party requests in Permissions on both devices.";
                return;
            }
            if (party?.Length > 1) { f.PartyNote = "Leave your current party before requesting an invite."; return; }
            f.RequestSent = Now;
            f.NextInvite = Now + 30;
            f.PartyNote = "Request queued. Your friend must allow requests and choose Invite.";
            RefreshLive();
            return;
        }
        if (PartyAddress.Parse(f.Target) is not { } target || f.Input.Trim() != f.Target)
        {
            SelectFriend(f);
            liveSettings = true;
            Navigate(5);
            f.PartyNote = "Add the local party association below.";
            friendNotice = "Set a party target under Party & live.";
            return;
        }
        f.NextInvite = nextPartyInvite = Now + 30;
        try { f.PartyNote = game!.Invite(target); }
        catch { f.PartyNote = "Party service unavailable. Verify the local party association."; }
    }
}
