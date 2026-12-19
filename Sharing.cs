using Dalamud.Bindings.ImGui;
using static SentinelCore.UI.Obsidian;
using Canvas = SentinelCore.UI.ObsidianCanvas;
using Icon = SentinelCore.UI.ObsidianIcon;

namespace SentinelDuo;

internal sealed partial class Feature
{
    private static readonly string[] Names = ["Job and level", "World and zone", "Current activity",
        "Equipment condition", "Food timer", "Free slots", "Weekly tomestones", "Availability", "Wishlist", "Interests"];

    private void Sharing(Canvas c)
    {
        Title(c, "Private sharing", 202);
        if (c.Button("disconnect", "Disconnect", c.Width - 193, 14, 193, 48, Icon.Close, Gold))
        {
            disconnecting = !disconnecting;
            incoming = outgoing = null;
        }
        float y = 82;
        if (disconnecting)
        {
            var box = c.At(0, y, c.Width, 134);
            box.Fill(0, 0, c.Width, 134, Panel, 12, 1, true);
            box.Edge(0, 0, c.Width, 134, Gold, 12);
            box.Text("Forget their snapshot and key, reset outgoing permissions and rotate your alias?",
                18, 27, 20, c.Width - 36);
            box.Text("Your wishes and run history stay local. Copies already shared cannot be revoked.",
                18, 56, 18, c.Width - 36, Silver);
            if (box.Button("confirm", "Forget partner", 18, 81, 190, 40, color: Gold))
            {
                ForgetKey();
                Profile.Disconnect();
                disconnecting = false;
                SetStatus(null);
                Changed();
                note = "Disconnected. Clear any saved keys and copies separately.";
            }
            if (box.Button("cancel", "Cancel", 221, 81, 119, 40)) disconnecting = false;
            y += 150;
        }

        var wide = c.Width >= 745;
        var card = c.At(0, y, c.Width, 284);
        card.Card("Encrypted exchange", Icon.Shield);
        card.Text("Agree first. One person creates a key. Send it privately, separate from snapshots.",
            22, 88, 18, c.Width - 44, Silver);
        card.Text(key == null ? "No session key. Key text is sensitive and may remain in clipboard history." :
            $"Verify key fingerprint together  ·  {key.Fingerprint()}  ·  Key forgotten on logout.",
            22, 117, 18, c.Width - 44, key != null ? Mint : Gold);
        var w = (c.Width - 68) / 3;
        if (key == null)
        {
            if (card.Button("make", "New key", 22, 142, w, 43, color: Mint))
            {
                key = Exchange.New();
                note = "Copy your key and send it privately to your partner.";
            }
            if (card.Button("paste-key", "Paste key", w + 34, 142, w, 43))
            {
                key = Exchange.FromKey(Clipboard());
                note = key == null ? "Expected a DUOKEY1 key from your partner." : "Check that your fingerprints match.";
            }
        }
        else
        {
            if (card.Button("copy-key", "Copy key", 22, 142, w, 43, color: Gold))
                Copy(key.KeyText(), "Key copied. Share privately, then clear the clipboard and its history.");
            if (card.Button("forget-key", "Forget key", w + 34, 142, w, 43))
            {
                ForgetKey();
                note = "Key cleared from Duo.";
            }
        }
        if (card.Button("clear", "Clear clipboard", 2 * w + 46, 142, w, 43,
            hint: "Replace your current clipboard contents with empty text. History is separate."))
            Copy("", "Current clipboard replaced. Clipboard history may still retain copies.");

        var half = (c.Width - 56) / 2;
        if (card.Button("outgoing", "Preview export", 22, 199, half, 43, wide ? Icon.List : Icon.None, Mint))
        {
            incoming = outgoing = null;
            if (key == null) note = "Create or paste a key first.";
            else if (Profile.Collections.Count > 0 && (scan != null || Collected == 0 || Now - Collected > 180))
                note = "Wait for an up-to-date collection scan before exporting.";
            else
            {
                var draft = Snapshot.Create(Profile, Sampled, State, Rows.Values, Collected, statusAt);
                if (!draft.Valid(Now)) note = "Select at least one available reading below.";
                else { outgoing = draft; note = "Review your snapshot before copying it."; }
            }
        }
        if (card.Button("incoming", "Preview import", half + 34, 199, half, 43, wide ? Icon.Plug : Icon.None))
        {
            incoming = outgoing = null;
            if (key == null) note = "Create or paste a key first.";
            else
            {
                incoming = key.Open(Clipboard(), Profile, Now);
                note = incoming == null ? "Check the key, sender and timestamp. Use a new snapshot from one partner." :
                    "Accept only if you trust this sender. Accepting replaces their saved data.";
            }
        }
        card.Text(note.Length > 0 ? note : "Nothing leaves this device automatically.", 22, 262, 17, c.Width - 44, Silver);
        y += card.Height + 16;
        if ((incoming ?? outgoing) is { } preview)
        {
            var panel = c.At(0, y, c.Width, 233);
            panel.Card(incoming == null ? "Outgoing preview" : "Incoming preview", Icon.List);
            panel.Text($"{Time(preview.At)}   ·   {preview.Progress.Length} collection rows   ·   Sender {preview.Sender.ToString("N")[..8]}",
                21, 86, 18, c.Width - 42);
            panel.Text(Describe(preview), 21, 118, 18, c.Width - 42, Silver);
            panel.Text(string.Join("  ·  ", preview.Progress.Select(x => Entry.GroupOf(Math.Abs(x)))
                .Distinct().Select(x => GroupLabels[(int)x])), 21, 149, 18, c.Width - 42, Mint);
            if (panel.Button("apply", incoming == null ? "Copy snapshot" : "Accept and save", 21, 173, 205, 42,
                color: Mint))
            {
                if (incoming != null) Accept(preview);
                else if (key != null)
                {
                    if (Now - preview.At > 60) note = "Export preview expired. Preview again.";
                    else Copy(key.Seal(preview), "Encrypted snapshot copied. Share only with your partner.");
                    outgoing = null;
                }
            }
            if (panel.Button("dismiss", "Cancel", 242, 173, 115, 42)) { incoming = outgoing = null; note = ""; }
            y += panel.Height + 16;
        }

        var width = wide ? (c.Width - 17) / 2 : c.Width;
        var fields = c.At(0, y, width, 514);
        fields.Card("Share readings", Icon.Pulse);
        foreach (var scope in Enum.GetValues<Scope>())
            if (Switch(fields, "scope" + (int)scope, Names[(int)scope], 89 + (int)scope * 44, Profile.Share.Contains(scope)))
                Toggle(Profile.Share, scope);
        var groups = c.At(wide ? width + 17 : 0, wide ? y : y + 530, width, 514);
        groups.Card("Share progress", Icon.Book);
        foreach (var category in Enum.GetValues<Group>())
            if (Switch(groups, "scopeGroup" + (int)category, GroupLabels[(int)category], 45 + (int)category * 44,
                Profile.Collections.Contains(category))) Toggle(Profile.Collections, category);
        groups.Text("Wishlist can include IDs from any category.", 22, 482, 17, width - 44, Muted);
        y += wide ? 530 : 1060;
        var local = c.At(0, y, c.Width, 171);
        local.Card("On this device", Icon.Bell);
        if (Switch(local, "alerts", "Ready and wishlist notifications", 94, Profile.Alerts))
        {
            Profile.Alerts = !Profile.Alerts;
            Changed();
        }
        if (Switch(local, "hub", "Expose availability and suggested activity to local plugins", 139, Profile.HubSummary))
        {
            Profile.HubSummary = !Profile.HubSummary;
            Changed();
        }
        c.At(0, 0, c.Width, y + 190).Finish();
    }

    private static bool Switch(Canvas c, string id, string label, float y, bool on)
    {
        c.Text(label, 22, y, 19, c.Width - 113);
        c.Toggle(c.Width - 71, y, on);
        return c.Hit(id, 12, y - 21, c.Width - 24, 42);
    }

    private static string Describe(Snapshot snapshot)
    {
        var s = snapshot.State;
        object?[] fields = [s.Job, s.Place, s.Activity, s.Gear, s.Food, s.Bags, s.Weekly, s.Presence,
            snapshot.Wishes, snapshot.Plans];
        var labels = Names.Where((_, i) => fields[i] != null);
        return string.Join("  ·  ", labels);
    }

    private static string? Clipboard()
    {
        try
        {
            var value = ImGui.GetClipboardText();
            return value?.Length > 180_010 ? null : value?.Trim();
        }
        catch (Exception) { return null; }
    }

    private void Copy(string payload, string success)
    {
        try { ImGui.SetClipboardText(payload); note = success; }
        catch (Exception) { note = "Clipboard unavailable. Try again."; }
    }
}
