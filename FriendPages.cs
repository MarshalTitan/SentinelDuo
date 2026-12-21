using Dalamud.Bindings.ImGui;
using static SentinelCore.UI.Obsidian;
using Canvas = SentinelCore.UI.ObsidianCanvas;
using Icon = SentinelCore.UI.ObsidianIcon;

namespace SentinelDuo;

internal sealed partial class Feature
{
    private const int RosterSize = 3;
    private string newName = "", nickname = "", inviteCode = "", address = LiveLink.DefaultRelay;
    private string friendNotice = "";
    private int rosterStart;
    private Guid forgetFriend;
    private bool adding, accepting;

    private void AddFriend()
    {
        adding = true;
        accepting = false;
        forgetFriend = Guid.Empty;
        if (pending == null)
        {
            friendNotice = "";
            if (address.Length == 0) address = Selected?.Relay ?? Profile.Friends.FirstOrDefault()?.Relay ?? LiveLink.DefaultRelay;
        }
        Navigate(5);
    }

    private void CopyInvite(string code)
    {
        try
        {
            ImGui.SetClipboardText(FriendInvite.Create(code, candidateFriend!.Relay));
            friendNotice = "Invite copied. Share privately and clear clipboard history.";
        }
        catch (Exception) { friendNotice = "Clipboard unavailable. Try Copy invite again."; }
    }

    private static void Input(Canvas c, float y, float width, string id, string hint, ref string value, int limit, bool secret = false)
    {
        c.Cursor(21, y);
        ImGui.SetNextItemWidth(width * c.Scale);
        var flags = secret ? ImGuiInputTextFlags.Password | ImGuiInputTextFlags.NoUndoRedo : ImGuiInputTextFlags.None;
        ImGui.InputTextWithHint("##" + id, hint, ref value, limit, flags);
    }

    private static void Finish(Canvas c, float y) => c.At(0, 0, c.Width, y + 18).Finish();

    private void Friends(Canvas c)
    {
        var creating = adding || pending != null || Profile.Friends.Count == 0;
        Title(c, creating ? "Add friend" : "Friends", 342);
        if (c.Button("back-friends", "Together", c.Width - 153, 14, 153, 48, Icon.Layers)) Navigate(0);
        if (!creating && c.Button("new-friend", "Add friend", c.Width - 334, 14, 167, 48, Icon.Plus, Mint))
            AddFriend();
        if (creating)
        {
            Invite(c);
            return;
        }
        float top = Roster(c, 82);
        if (friendNotice.Length > 0)
        {
            c.Text(friendNotice, 5, top + 13, 19, c.Width - 10, Silver);
            top += 43;
        }
        if (Selected is not { } f)
        {
            c.Text("Select a friend to change their permissions.", 5, top + 18, 22, c.Width - 10, Silver);
            Finish(c, top + 56);
            return;
        }
        // A remote disconnect can change selection between mouse-down and mouse-up.
        // Keep the active ImGui item bound to the friendship that started the click.
        ImGui.PushID(f.Id.ToString("N"));
        try { FriendSettings(c, top, f); }
        finally { ImGui.PopID(); }
    }

    private void FriendSettings(Canvas c, float top, Friend f)
    {
        var step = Math.Max(53, ImGui.GetFrameHeightWithSpacing() / c.Scale + 8);
        bool removing = forgetFriend == f.Id;
        var panel = c.At(0, top, c.Width, removing ? 227 : 243 + step);
        panel.Card(f.Nickname, Icon.Shield, reserve: removing ? 180 : 342);
        if (!removing && panel.Button("activity-permissions", liveSettings ? "Basic fields" : "Party & live", c.Width - 333, 10, 148, 42, color: Mint))
            liveSettings = !liveSettings;
        if (panel.Button("unlink", removing ? "Keep friend" : "Disconnect", c.Width - 175, 10, 156, 42, color: removing ? Ink : Danger))
            forgetFriend = removing ? Guid.Empty : f.Id;
        if (removing)
        {
            panel.Text("Delete this friend, their credentials and shared data?", 22, 92, 21, c.Width - 44);
            panel.Text("Online peers are notified. Saved copies cannot be recalled.", 22, 128, 18, c.Width - 44, Silver);
            if (panel.Button("forget-confirm", "Remove friend", 22, 159, 204, 47, color: Danger))
                Forget(f);
            Finish(c, top + panel.Height);
            return;
        }
        Input(panel, 77, c.Width - 182, "nickname-" + f.Id, "Local nickname", ref nickname, 48);
        if (panel.Button("rename", "Rename", panel.Width - 143, 77, 122, 40))
        {
            if (CleanName(nickname) is { Length: > 0 } clean)
            {
                nickname = f.Nickname = clean;
                SaveFriends();
                friendNotice = "Nickname saved on this device only.";
            }
            else friendNotice = "Choose a nickname first.";
        }
        panel.Text("How this friend sees you", 22, 96 + step, 20, c.Width - 44, bold: true);
        var modes = Enum.GetValues<Availability>();
        float w = (c.Width - 68) / 4;
        for (int i = 0; i < modes.Length; i++)
        {
            var mode = modes[i];
            if (panel.Button("mode-" + i, mode.ToString(), 22 + (w + 8) * i, 118 + step, w, w < 143 ? 34 : 43,
                color: mode == f.Mode ? Mint : Silver) && mode != f.Mode)
            {
                f.Mode = mode;
                ApplyPrivacy(f);
            }
        }
        panel.Text(f.Mode switch
        {
            Availability.Available => "Share selected readings when connected.",
            Availability.Busy => "Share selected readings as Busy when connected.",
            Availability.Unavailable => "Pause sharing and show Unavailable when connected.",
            _ => "Disconnected for now. Resume by selecting Available."
        }, 22, 186 + step, 19, c.Width - 44, f.Sending ? Mint : Gold);
        panel.Text("Relay  ·  " + f.Relay, 22, 217 + step, 16, c.Width - 44, Muted);
        top += panel.Height + 16;
        if (liveSettings) LiveSettings(c, top, f);
        else Permissions(c, top, f);
    }

    private void Permissions(Canvas c, float y, Friend f)
    {
        bool wide = c.Width >= 820;
        var width = wide ? (c.Width - 16) / 2 : c.Width;
        var first = c.At(0, y, width, 710);
        first.Card("Share with " + f.Nickname, Icon.Plug);
        var changed = false;
        foreach (var scope in Enum.GetValues<Scope>())
        {
            var title = scope == Scope.Presence ? "Ready status" : Names[(int)scope];
            if (!Switch(first, "share-" + (int)scope, title, 89 + (int)scope * 44, f.Fields.Contains(scope))) continue;
            if (!f.Fields.Add(scope)) f.Fields.Remove(scope);
            changed = true;
        }
        if (Switch(first, "gil", "Gil balance", 529, f.Gil)) { f.Gil = !f.Gil; changed = true; }
        if (Switch(first, "mgp", "MGP balance", 573, f.Mgp)) { f.Mgp = !f.Mgp; changed = true; }
        if (Switch(first, "goals", "Goals totals", 617, f.Goals)) { f.Goals = !f.Goals; changed = true; }
        if (Switch(first, "resets", "Daily and weekly totals", 661, f.Resets)) { f.Resets = !f.Resets; changed = true; }
        var second = c.At(wide ? width + 16 : 0, wide ? y : y + 726, width, 845);
        second.Card("Collection progress", Icon.Book);
        foreach (var g in Enum.GetValues<Group>())
        {
            if (!Switch(second, "live-group-" + (int)g, GroupLabels[(int)g], 45 + (int)g * 44, f.Groups.Contains(g))) continue;
            if (!f.Groups.Add(g)) f.Groups.Remove(g);
            changed = true;
        }
        second.Line(22, 474, width - 22, 474);
        second.Text("Wishlist can include any collection.", 22, 503, 18, width - 44, Gold);
        second.Text("Weekly tomestones show earned and cap.", 22, 538, 17, width - 44, Muted);
        second.Text("Companion totals need both opt-ins.", 22, 579, 19, width - 44, bold: true);
        second.Text("Goals  ·  Tracking / Share totals with Duo", 22, 615, 17, width - 44, Silver);
        second.Text("Reset  ·  Customize / Share counts with Duo", 22, 646, 17, width - 44, Silver);
        second.Text("No task names, contacts or custom notes.", 22, 679, 17, width - 44, Muted);
        second.Line(22, 707, width - 22, 707);
        if (Switch(second, "atlas", "Atlas · Mutual gaps", 737, f.Atlas)) { f.Atlas = !f.Atlas; changed = true; }
        second.Text("Both friends must opt in on Duo 0.2.0.2+.", 22, 778, 17, width - 44, Silver);
        second.Text("Local plugins can read shared missing IDs.", 22, 812, 17, width - 44, Muted);
        if (changed) ApplyPrivacy(f);
        Finish(c, y + (wide ? 845 : 1571));
    }

    private void Invite(Canvas c)
    {
        var step = Math.Max(55, ImGui.GetFrameHeightWithSpacing() / c.Scale + 8);
        if (pending != null)
        {
            var box = c.At(0, 82, c.Width, 317);
            box.Card("Pairing  ·  " + candidateFriend?.Nickname, Icon.Plug);
            box.Text(pending.Status, 22, 96, 24, c.Width - 44, Mint, true);
            var left = Math.Max(0, pending.Expires - Now);
            box.Text($"Keep both players signed in. Expires in {left / 60}:{left % 60:00}.", 22, 138, 20, c.Width - 44);
            box.Text(friendNotice, 22, 175, 18, c.Width - 44, Silver);
            if (pending.InviteCode is { } code && box.Button("copy-live", "Copy invite", 22, 206, 146, 39, color: Mint))
                CopyInvite(code);
            if (box.Button("clear-live", "Clear clipboard", 176, 206, 165, 39))
            {
                try { ImGui.SetClipboardText(""); friendNotice = "Clipboard cleared. Check clipboard history separately."; }
                catch (Exception) { friendNotice = "Clipboard unavailable."; }
            }
            if (box.Button("cancel-live", "Cancel", c.Width - 124, 206, 102, 39))
            {
                CancelInvite();
                friendNotice = "Pairing cancelled.";
            }
            box.Text("Share this code only with the intended recipient.", 22, 282, 18, c.Width - 44, Gold);
            Finish(c, 399);
            return;
        }
        var panel = c.At(0, 82, c.Width, 318 + step * 2);
        panel.Card("Private connection", Icon.Shield);
        panel.Text("Choose permissions for each friend. All gameplay fields start off.", 22, 92, 19, c.Width - 44, Silver);
        panel.Text("Choose a local nickname for this friend", 22, 139, 19, c.Width - 44, bold: true);
        Input(panel, 162, c.Width - 42, "new-friend-name", "Nickname (optional, stays on this device)", ref newName, 48);
        panel.Text("Secure relay  ·  use the same address as your friend", 22, 185 + step, 19, c.Width - 44, bold: true);
        Input(panel, 209 + step, c.Width - 42, "friend-relay", "wss://your-relay.example/v1", ref address, 302);
        panel.Text("Only connect through a trusted relay. It can see your IP and connection times.", 22, 231 + step * 2, 18, c.Width - 44, Silver);
        panel.Text("After pairing, your friend can see when you are online.", 22, 273 + step * 2, 19, c.Width - 44, Gold);
        var top = 98 + panel.Height;
        var choices = c.At(0, top, c.Width, accepting ? 311 + step : 212);
        choices.Card("Single-use invite", Icon.Plug);
        var half = (c.Width - 56) / 2;
        if (!accepting)
        {
            choices.Text("One person creates the code. The other accepts within ten minutes.", 22, 96, 19, c.Width - 44, Silver);
            if (choices.Button("create-live", "Create invite", 22, 126, half, 46, Icon.Plus, Mint)) BeginInvite(true);
            if (choices.Button("enter-live", "Enter invite code", half + 34, 126, half, 46, Icon.Plug))
                accepting = true;
        }
        else
        {
            choices.Text("Paste a private invite from someone you trust.", 22, 93, 19, c.Width - 44, Silver);
            var before = inviteCode;
            Input(choices, 115, c.Width - 195, "invite", "DUO2 invite", ref inviteCode, FriendInvite.Limit + 1, true);
            if (choices.Button("paste-live", "Paste", c.Width - 157, 115, 135, 42))
            {
                inviteCode = Clipboard() is { Length: <= FriendInvite.Limit } code ? code : "";
                if (inviteCode.Length == 0) friendNotice = "Copy a complete invitation first.";
            }
            if (before != inviteCode && FriendInvite.TryRead(inviteCode.Trim(), out _, out var route) && route.Length != 0)
            {
                address = route;
                friendNotice = "Check the relay address with your friend before accepting.";
            }
            choices.Text("Confirm the trusted relay", 22, 145 + step, 18, c.Width - 44, bold: true);
            choices.Text(LiveLink.ValidRelay(address.Trim()) ? address : "Choose a secure relay above.",
                22, 175 + step, 18, c.Width - 44, Gold);
            if (choices.Button("accept-live", "Accept invite", 22, 203 + step, half, 46, Icon.Shield, Mint)) BeginInvite(false);
            if (choices.Button("decline-live", "Cancel", half + 34, 203 + step, half, 46))
            {
                inviteCode = "";
                address = Selected?.Relay ?? LiveLink.DefaultRelay;
                accepting = false;
            }
        }
        if (friendNotice.Length > 0)
            choices.Text(friendNotice, 22, choices.Height - 24, 18, c.Width - 44, Gold);
        top += choices.Height + 17;
        if (Profile.Friends.Count > 0 && c.Button("return-friends", "Back to friends", 0, top, 205, 42))
            adding = accepting = false;
        if (c.Button("return-snapshots", "Use snapshots", c.Width - 214, top, 214, 42)) Navigate(4);
        Finish(c, top + 56);
    }

    private float Roster(Canvas c, float y)
    {
        var total = Profile.Friends.Count;
        rosterStart = Math.Clamp(rosterStart, 0, (total - 1) / RosterSize * RosterSize);
        bool wide = c.Width >= 790;
        var withParty = settings.Page == 0;
        int baseHeight = wide ? 76 : 98;
        int height = baseHeight + (withParty ? 86 : 0);
        var rows = Math.Min(total - rosterStart, RosterSize);
        var box = c.At(0, y, c.Width, 74 + rows * height);
        box.Card("Friends", Icon.Layers, reserve: 331);
        if (total > RosterSize)
        {
            if (box.Button("older", "‹", c.Width - 310, 13, 48, 37))
                rosterStart = rosterStart > 0 ? rosterStart - RosterSize : (total - 1) / RosterSize * RosterSize;
            if (box.Button("newer", "›", c.Width - 250, 13, 48, 37))
                rosterStart = rosterStart + RosterSize >= total ? 0 : rosterStart + RosterSize;
        }
        if (settings.Page != 5 && box.Button("preferences", "Permissions", c.Width - 183, 11, 163, 41, Icon.Tune, Mint))
            Navigate(5);
        if (settings.Page == 5 && box.Button("manual-view", "Snapshot view", c.Width - 183, 11, 163, 41))
        {
            SelectFriend(null);
            Navigate(0);
        }
        // Page changes are applied on the next draw. Do not use a stale count after changing offsets.
        for (var i = 0; i < Math.Min(rows, total - rosterStart); i++)
        {
            var f = Profile.Friends[rosterStart + i];
            var active = f.Id == Profile.SelectedFriend;
            float top = 64 + i * height;
            if (active) box.Fill(10, top, c.Width - 20, height - 3, 0x16533f, 9, .62f);
            if (!active && i > 0) box.Line(22, top - 1, c.Width - 22, top - 1);
            var color = !f.Fresh(Now) ? Muted : f.Received?.Mode == Availability.Available ? Mint : Gold;
            var state = f.Comparison?.State;
            var job = state?.Job is { } j ? $"Lv. {j.Level}  {JobLabel?.Invoke(j) ?? game?.JobTitle(j) ?? "Unknown job"}" : "";
            var activity = state?.Activity?.ToString() ?? "";
            var label = job.Length > 0 && activity.Length > 0 ? job + "  ·  " + activity : job + activity;
            var details = f.LastSync == 0 ? "Awaiting first sync" : (f.Fresh(Now) ? "Synced  " : "Last known  ") + LiveActivity.Age(Now, f.LastSync);
            var left = wide ? c.Width * .28f : c.Width - 260;
            box.Dot(32, top + 22, 6, color);
            box.Text(f.Nickname, 52, top + 21, 21, left - 61, Ink, true);
            box.Text(f.Display, 52, top + 49, 18, left - 61, color);
            box.Text(label, wide ? left + 8 : 52, top + (wide ? 35 : 75), 18, wide ? c.Width - left - 310 : c.Width - 92, Silver);
            box.Text(f.Connection, c.Width - 284, top + 21, 18, 256, f.Failed ? Danger : Silver, align: 1);
            box.Text(details, c.Width - 284, top + 49, 16, 256, Muted, align: 1);
            if (box.Hit("select" + f.Id, 10, top, c.Width - 20, baseHeight - 3) && !active)
                SelectFriend(f);
            if (withParty) PartyButtons(box, top + baseHeight, f);
        }
        return y + box.Height + 16;
    }

    private static float ExtraReadings(Canvas c, SharedData data, float y, bool offline)
    {
        var lines = new List<(string, string)>();
        if (data.Goals is { } g) lines.Add(("Goals", $"{g.Completed} / {g.Tracked}   ·   {g.Pinned} pinned"));
        if (data.Resets is { } r) lines.Add(("Resets", $"{r.Daily} / {r.DailyTasks} daily   ·   {r.Weekly} / {r.WeeklyTasks} weekly"));
        if (data.Gil is { } gil) lines.Add(("Gil", gil.ToString("N0")));
        if (data.Mgp is { } mgp) lines.Add(("MGP", mgp.ToString("N0")));
        var box = c.At(0, y, c.Width, 78 + lines.Count * 46);
        box.Card(offline ? "Last-known totals" : "Shared totals", Icon.List);
        for (var i = 0; i < lines.Count; i++)
        {
            var mid = 88 + 46 * i;
            if (i != 0) box.Line(22, mid - 23, c.Width - 22, mid - 23);
            box.Text(lines[i].Item1, 22, mid, 20, 134);
            box.Text(lines[i].Item2, 160, mid, 20, c.Width - 182, offline ? Silver : Mint, align: 1);
        }
        return y + box.Height + 16;
    }
}
