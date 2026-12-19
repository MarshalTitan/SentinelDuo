using Dalamud.Bindings.ImGui;
using static SentinelCore.UI.Obsidian;
using Canvas = SentinelCore.UI.ObsidianCanvas;
using Icon = SentinelCore.UI.ObsidianIcon;

namespace SentinelDuo;

internal sealed partial class Feature
{
    private static readonly string[] Names = ["Job and level", "World and zone", "Current activity",
        "Equipment condition", "Food timer", "Free slots", "Weekly tomestones", "Availability", "Wishlist", "Interests"];

    private Exchange? candidate;
    internal string? CurrentFingerprint => key?.Fingerprint();
    internal string? CandidateFingerprint => candidate?.Fingerprint();

    private void DiscardCandidate()
    {
        candidate?.Dispose();
        candidate = null;
    }

    internal void ReadPartnerKey(string? text)
    {
        DiscardCandidate();
        var parsed = Exchange.FromKey(text);
        if (parsed == null)
        {
            note = text?.StartsWith("DUO1.", StringComparison.Ordinal) == true
                ? "That is a snapshot. Use Preview import."
                : "Copy your partner's complete DUOKEY1 message first.";
            return;
        }
        if (key != null && key.SameAs(parsed))
        {
            parsed.Dispose();
            note = "This matches your current key. You can exchange snapshots.";
            return;
        }
        incoming = outgoing = null;
        candidate = parsed;
        if (key == null) ConfirmPartnerKey();
        else note = "Confirm the new fingerprint above or keep your key.";
    }

    internal void ConfirmPartnerKey()
    {
        if (candidate == null) return;
        var next = candidate;
        candidate = null;
        ForgetKey();
        key = next;
        note = "Compare fingerprints. Select what you want to share below.";
    }

    private void Sharing(Canvas c)
    {
        Title(c, "Private sharing", 202);
        if (c.Button("disconnect", "Disconnect", c.Width - 193, 14, 193, 48, Icon.Close, Gold))
        {
            disconnecting = !disconnecting;
            DiscardCandidate();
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
        var card = c.At(0, y, c.Width, 264);
        card.Card("1. Share one key", Icon.Shield);
        var half = (c.Width - 56) / 2;
        if (candidate != null)
        {
            card.Text($"Replace this key with {candidate.Fingerprint()}?", 22, 90, 20, c.Width - 44, Gold);
            card.Text("Compare this fingerprint with your partner first.",22,121,18,c.Width - 44,Silver);
            if (card.Button("use-key", "Use partner key", 22, 148, half, 43, color: Mint))
                ConfirmPartnerKey();
            if (card.Button("keep-key", "Keep my key", half + 34, 148, half, 43))
            {
                DiscardCandidate();
                note = "Your current key is unchanged.";
            }
            card.Text("Your saved partner, history and permissions stay intact.",22,226,18,c.Width - 44,Silver);
        }
        else if (key == null)
        {
            card.Text("One player creates the key and sends it privately.",22,89,19,c.Width-44);
            card.Text("The other copies the message and chooses Paste key.",22,120,18,c.Width-44,Silver);
            if (card.Button("make", "Create & copy key", 22, 148, half, 43, color: Mint))
            {
                key = Exchange.New();
                Copy(key.KeyText(), "Key copied. Send it privately, separate from snapshots.");
            }
            if (card.Button("paste-key", "Paste key", half + 34, 148, half, 43, color: Mint))
                ReadPartnerKey(Clipboard());
            card.Text("Never post a key publicly. Clear clipboard history after use.",22,226,17,c.Width-44,Gold);
        }
        else
        {
            card.Text($"Compare fingerprints   ·   {key.Fingerprint()}",22,86,20,c.Width-44,Mint);
            card.Text("Different keys? One player uses Paste key to match.",22,117,18,c.Width-44,Silver);
            if (card.Button("copy-key", "Copy key",22,140,half,42,color:Gold))
                Copy(key.KeyText(), "Send this key privately. Clear clipboard history after use.");
            if (card.Button("paste-key", "Paste key",half + 34,140,half,42,color:Mint))
                ReadPartnerKey(Clipboard());
            if (card.Button("forget-key", "Forget key",22,195,half,42))
            {
                ForgetKey();
                note = "Key cleared. Saved partner data stays on this device.";
            }
            if (card.Button("clear", "Clear clipboard",half + 34,195,half,42,
                hint: "Clear your current clipboard. Clipboard history is separate."))
                Copy("", "Clipboard cleared. Clear any saved history separately.");
        }
        y += card.Height + 14;
        var blocked = key == null || candidate != null;
        card = c.At(0, y, c.Width, 249);
        card.Card("2. Exchange snapshots", Icon.List);
        card.Text("Choose what to share below. Try Job and level first.",22,87,18,c.Width-44);
        card.Text("Send a snapshot, then switch roles. Updates are manual.",22,116,18,c.Width-44,Silver);
        if (card.Button("outgoing", "Preview export", 22, 138, half, 43, wide ? Icon.List : Icon.None, blocked ? Muted : Mint))
        {
            incoming = outgoing = null;
            if (blocked) note = "Choose one shared key first.";
            else if (Profile.Collections.Count > 0 && (scan != null || Collected == 0 || Now - Collected > 180))
                note = "Wait for an up-to-date collection scan before exporting.";
            else
            {
                var draft = Snapshot.Create(Profile, Sampled, State, Rows.Values, Collected, statusAt);
                if (!draft.Valid(Now)) note = "Select at least one available reading below.";
                else { outgoing = draft; note = "Review the fields below, then click Copy snapshot."; }
            }
        }
        if (card.Button("incoming", "Preview import", half + 34, 138, half, 43, wide ? Icon.Plug : Icon.None, blocked ? Muted : Ink))
        {
            incoming = outgoing = null;
            if (blocked) note = "Choose one shared key first.";
            else
            {
                var message = Clipboard();
                incoming = key!.Open(message, Profile, Now);
                note = message?.StartsWith("DUOKEY1.", StringComparison.Ordinal) == true
                    ? "That is a key. Use Paste key above."
                    : incoming == null ? "Check fingerprints and copy a new partner snapshot." :
                        "Review before saving. This replaces their last snapshot.";
            }
        }
        card.Text(note.Length > 0 ? note : "Only the fields you select can leave Duo.",22,214,18,c.Width-44,Silver);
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
