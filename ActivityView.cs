using Dalamud.Bindings.ImGui;
using static SentinelCore.UI.Obsidian;
using Canvas = SentinelCore.UI.ObsidianCanvas;
using Icon = SentinelCore.UI.ObsidianIcon;

namespace SentinelDuo;

internal sealed partial class Feature
{
    private bool liveSettings;
    private static readonly (LiveField Field, string Caption)[] Fields =
    [
        (LiveField.Context, "PvP and loading status"),
        (LiveField.Duty, "Duty, elapsed time and clears"),
        (LiveField.Queue, "Time in duty queue"),
        (LiveField.Combat, "In combat"),
        (LiveField.Health, "HP"),
        (LiveField.Mana, "MP"),
        (LiveField.CraftingPoints, "CP"),
        (LiveField.GatheringPoints, "GP"),
        (LiveField.Life, "Death and revival"),
        (LiveField.Party, "Party size"),
        (LiveField.Workflow, "Active plugin and progress"),
        (LiveField.Estimate, "Workflow time remaining"),
        (LiveField.Achievement, "Selected achievement"),
        (LiveField.Hub, "Hub availability and activity"),
        (LiveField.PartyRequests, "Party invite requests")
    ];

    private static readonly (FriendAlert Kind, string Caption)[] Alerts =
    [
        (FriendAlert.Online, "Comes online"),
        (FriendAlert.Available, "Becomes available"),
        (FriendAlert.Duty, "Finishes a duty"),
        (FriendAlert.PvP, "Leaves PvP"),
        (FriendAlert.Achievement, "Earns a shared achievement"),
        (FriendAlert.Workflow, "Finishes a workflow")
    ];

    private void PartyButtons(Canvas c, float y, Friend f)
    {
        var button = (c.Width - 58) / 2;
        var blocked = InvitationBlock(f);
        if (c.Button("invite-" + f.Id, "Invite to Party", 22, y, button, 38, Icon.Plus, blocked == null ? Mint : Muted))
            PartyAction(f, false);
        if (c.Button("request-" + f.Id, "Request Party Invite", button + 36, y, button, 38, Icon.Right,
            blocked == null && f.Live.Contains(LiveField.PartyRequests) && f.Received?.Live?.RequestsEnabled == true ? Mint : Muted))
            PartyAction(f, true);
        var note = blocked == "Already in Party" ? blocked :
            f.PartyNote.Length > 0 && Now < f.NextInvite ? f.PartyNote :
            f.LastRequest > 0 && Now - f.LastRequest < 30 ? "Your friend requested an invite. Choose Invite to send it." :
            blocked ?? (f.PartyNote.Length > 0 && f.NextInvite == 0 ? f.PartyNote : f.Target.Length == 0 ?
                "Set a local target in Friends → Party & live." : "Linked to a local game friend.");
        c.Text(note, 22, y + 58, 17, c.Width - 44, blocked == null ? Silver : Gold);
    }

    private void LiveSettings(Canvas c, float y, Friend f)
    {
        var step = Math.Max(55, ImGui.GetFrameHeightWithSpacing() / c.Scale + 8);
        var link = c.At(0, y, c.Width, 255 + step);
        link.Card("Party · local association", Icon.Shield);
        link.Text("Link a native friend. The name and home world stay on this device.", 22, 90, 18, c.Width - 44, Silver);
        Input(link, 114, c.Width - 195, "party-target", "First Last@World", ref f.Input, 65);
        if (link.Button("save-party", string.IsNullOrWhiteSpace(f.Input) ? "Remove" : "Save", c.Width - 152, 114, 131, 40))
            Bind(f);
        link.Text(f.PartyNote.Length > 0 ? f.PartyNote : f.Target.Length > 0 ?
            "Association saved. Clear the field and choose Remove to unlink." : "Save a target before inviting.",
            22, 132 + step, 17, c.Width - 44, Silver);
        PartyButtons(link, 156 + step, f);
        y += link.Height + 16;
        var wide = c.Width >= 820;
        var w = wide ? (c.Width - 16) / 2 : c.Width;
        var share = c.At(0, y, w, 795);
        share.Card("Live sharing", Icon.Plug);
        share.Text("Both players need Duo 0.3.0.1 or later.", 22, 90, 18, w - 44, Gold);
        var changed = false;
        for (int i = 0; i < Fields.Length; i++)
        {
            var (field, caption) = Fields[i];
            if (!Switch(share, "live" + field, caption, 135 + i * 43, f.Live.Contains(field))) continue;
            if (!f.Live.Add(field)) f.Live.Remove(field);
            if (field == LiveField.PartyRequests) f.RequestSent = f.LastRequest = 0;
            changed = true;
        }
        var alerts = c.At(wide ? w + 16 : 0, wide ? y : y + share.Height + 16, w, 766 + step);
        alerts.Card("Local notifications", Icon.Bell);
        for (int i = 0; i < Alerts.Length; i++)
        {
            var (kind, caption) = Alerts[i];
            if (!Switch(alerts, "notify" + kind, caption, 92 + i * 43, f.Notify.Contains(kind))) continue;
            if (!f.Notify.Add(kind)) f.Notify.Remove(kind);
            SaveFriends();
        }
        alerts.Line(22, 350, w - 22, 350);
        alerts.Text("Shared achievement ID", 22, 386, 20, w - 44, bold: true);
        int id = (int)(f.PendingAchievement ?? f.AchievementId);
        alerts.Cursor(22, 410);
        ImGui.SetNextItemWidth((w - 44) * c.Scale);
        if (ImGui.InputInt("##achievement", ref id))
            f.PendingAchievement = (uint)Math.Clamp(id, 0, 1_000_000);
        var candidate = f.PendingAchievement ?? f.AchievementId;
        var title = candidate == 0 ? "None" : game?.AchievementName(candidate);
        alerts.Text(title ?? "Unknown achievement", 22, 434 + step, 18, w - 44, Silver);
        if (alerts.Button("confirm-goal", "Use this achievement", 22, 459 + step, w - 44, 40,
            color: title == null ? Muted : Mint) && title != null)
        {
            f.AchievementId = candidate;
            f.PendingAchievement = null;
            changed = true;
        }
        alerts.Text("Selected ID · " + (f.AchievementId == 0 ? "None" : f.AchievementId.ToString()), 22, 527 + step, 18, w - 44, Silver);
        alerts.Text("Enable Selected achievement to share.", 22, 557 + step, 17, w - 44, Muted);
        alerts.Text("Also enable its counter in Goals for numbers.", 22, 586 + step, 17, w - 44, Muted);
        alerts.Line(22, 612 + step, w - 22, 612 + step);
        alerts.Text("Hub and requests require both switches.", 22, 641 + step, 17, w - 44, Gold);
        alerts.Text("Hub makes the shared activity and availability", 22, 672 + step, 17, w - 44, Silver);
        alerts.Text("available to local plugins. No names are sent.", 22, 701 + step, 17, w - 44, Silver);
        alerts.Text("A request never sends an invitation for you.", 22, 730 + step, 17, w - 44, Silver);
        if (changed) ApplyPrivacy(f);
        Finish(c, y + (wide ? Math.Max(share.Height, alerts.Height) : share.Height + alerts.Height + 16));
    }

    private static string Duration(int seconds) => $"{seconds / 60}m {seconds % 60:00}s";
    private float LiveCard(Canvas c, LiveActivity live, float y, bool stale)
    {
        var row = new List<(string Label, string Detail)>();
        if (live.PvP == true) row.Add(("Activity", "PvP"));
        if (live.Duty is > 0 and var dutyId) row.Add(("Duty", game?.DutyName(dutyId) ?? $"Duty #{dutyId}"));
        if (live.Duty > 0 && live.Started != null)
            row.Add(("Progress", live.Cleared != null ? "Completed" : live.Started == true ? "In progress" : "In instance"));
        if (live.Elapsed is int elapsed) row.Add(("Observed duty", Duration(elapsed)));
        if (live.Queued is int queue) row.Add(("Observed queue", Duration(queue)));
        if (live.Combat is bool combat) row.Add(("Combat", combat ? "In combat" : "Out of combat"));
        if (live.Dead is bool dead) row.Add(("Life", dead ? "Knocked out" : "Alive"));
        if (live.Party is int partySize) row.Add(("Party size", partySize.ToString()));
        void GaugeRow(string key, Gauge? value)
        {
            if (value != null) row.Add((key, $"{value.Amount:N0} / {value.Max:N0}  ·  {(double)value.Amount / value.Max:P0}"));
        }
        GaugeRow("HP", live.HP);
        GaugeRow("MP", live.MP);
        GaugeRow("CP", live.CP);
        GaugeRow("GP", live.GP);
        if (live.Workflow is { } work)
            row.Add(("Workflow", $"{work.Plugin} · {work.Phase}" + (work.Percent is int p ? $" · {p}%" : "")));
        if (live.Estimate is int left) row.Add(("Estimated left", Duration(left)));
        if (live.Achievement is { } goal)
        {
            row.Add(("Achievement", game?.AchievementName(goal.Row) ?? $"#{goal.Row}"));
            row.Add(("Completion", goal.Completed == true ? "Earned" : goal.Current != null ?
                $"{goal.Current:N0} / {goal.Target:N0}" : "Not earned"));
        }
        if (row.Count == 0) return y;
        var box = c.At(0, y, c.Width, 78 + row.Count * 42);
        box.Card(stale ? "Last known activity" : "Shared activity", Icon.Layers);
        for (int i = 0; i < row.Count; i++)
        {
            var mid = 88 + 42 * i;
            box.Text(row[i].Label, 22, mid, 19, 156, Silver);
            box.Text(row[i].Detail, 184, mid, 19, c.Width - 206, stale ? Silver : Mint, align: 1);
        }
        return y + box.Height + 16;
    }
}
