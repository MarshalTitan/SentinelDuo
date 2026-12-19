using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;
using Icon = SentinelCore.UI.ObsidianIcon;
using Canvas = SentinelCore.UI.ObsidianCanvas;

namespace SentinelDuo;

internal sealed partial class Feature
{
    internal Func<Job, string>? JobLabel { get; set; }
    internal Func<Place, string>? PlaceLabel { get; set; }

    public void Draw(int page, Canvas c)
    {
        if (!Update())
        {
            var card = c.At(0, 10, c.Width, 176);
            card.Card("Sentinel Duo", Icon.Layers);
            card.Text("Sign in and leave PvP to use your private dashboard.", 24, 102, 23, c.Width - 48);
            card.Text("No data is sent automatically.", 24, 143, 20, c.Width - 48, Muted);
            c.At(0, 0, c.Width, 204).Finish();
            return;
        }

        if (page != 4) { incoming = outgoing = null; disconnecting = false; }
        switch (page)
        {
            case 1: Collections(c); break;
            case 2: Activities(c); break;
            case 3: History(c); break;
            case 4: Sharing(c); break;
            default: Dashboard(c); break;
        }
    }

    private static string Time(long unix) => unix > 0 ? DateTimeOffset.FromUnixTimeSeconds(unix)
        .ToLocalTime().ToString("MMM d  ·  HH:mm:ss") : "Reading…";

    private static void Title(Canvas c, string label, float reserve = 0) =>
        c.Text(label, 5, 39, 34, c.Width - reserve - 12, bold: true);

    private void Dashboard(Canvas c)
    {
        var peer = Profile.Partner;
        var wide = c.Width >= 820;
        Title(c, "Together", 196);
        if (c.Button("private", "Sharing", c.Width - 184, 14, 184, 48, Icon.Shield)) Navigate(4);
        const int top = 82;
        var hero = c.At(0, top, c.Width, 160);
        hero.Fill(0, 0, hero.Width, hero.Height, Panel, 13, 1, true);
        hero.Fade(settings.Theme == 1 ? 0x1b3866u : 0x14533eu, hero.Width * .87f, hero.Height, .92f, false);
        hero.Edge(0, 0, hero.Width, hero.Height, settings.Theme == 1 ? Rule : 0x476b60u, 13);
        hero.Icon(Icon.Target, 42, 35, 30, Mint);
        hero.Text("Suggested activity", 73, 35, 21, hero.Width - 90, Mint, true);
        var pick = board.Picks.FirstOrDefault();
        var reserve = wide ? 242 : 90;
        hero.Text(pick?.Target ?? (peer == null ? "Invite your partner" : "Choose your next goal"),
            26, 82, 32, hero.Width - reserve, bold: true);
        hero.Text(pick?.Reason ?? (peer == null ? "Share an encrypted snapshot to start comparing." :
            "Add activities and wishes, then exchange updated snapshots."), 27, 128, 20, hero.Width - 55, Silver);
        if (wide)
        {
            if (hero.Button("next", peer == null ? "Get started" : "Activities", hero.Width - 205, 53, 180, 49,
                Icon.Right, Mint)) Navigate(peer == null ? 4 : 2);
        }
        else
        {
            hero.Icon(Icon.Right, hero.Width - 41, 81, 32, Mint);
            if (hero.Hit("activity", 0, 0, hero.Width, hero.Height)) Navigate(peer == null ? 4 : 2);
        }

        const int height = 398;
        float w = wide ? (c.Width - 18) / 2 : c.Width;
        PlayerCard(c.At(0, 260, w, height), State, Sampled, true);
        PlayerCard(c.At(wide ? w + 18 : 0, wide ? 260 : 278 + height, w, height), peer?.State, peer?.At ?? 0, false);
        var y = (wide ? 260 + height : 278 + height * 2) + 18;
        var links = c.At(0, y, c.Width, 100);
        links.Fill(0, 0, c.Width, 100, Panel, 13, 1, true);
        links.Edge(0, 0, c.Width, 100, Rule, 13);
        var third = c.Width / 3;
        Link(0, Icon.Star, "Shared wishes", board.JointWishes, 1);
        Link(1, Icon.Target, "Mutual plans", board.Common.Count, 2);
        Link(2, Icon.History, "Runs logged", Profile.Counts.Values.Sum(), 3);
        c.At(0, 0, c.Width, y + 116).Finish();

        void Link(int i, Icon icon, string title, int count, int page)
        {
            var x = third * i;
            if (i > 0) links.Line(x, 20, x, 80);
            if (wide) links.Icon(icon, x + 45, 50, 37, Mint);
            var left = wide ? 84 : 12;
            links.Text(count.ToString(), x + left, 34, 26, third - left - 10, Ink, true);
            links.Text(title, x + left, 69, 19, third - left - 10, Silver);
            if (!links.Hit("link" + i, x, 0, third, 100)) return;
            if (page == 1) { group = 0; filter = Filter.Wishes; search = ""; results = null; }
            Navigate(page);
        }
    }

    private void PlayerCard(Canvas c, Readings? state, long at, bool self)
    {
        c.Card(self ? "You" : "Partner", self ? Icon.Shield : Icon.Layers, reserve: 166);
        if (state == null)
        {
            c.Icon(Icon.Shield, c.Width / 2, 144, 68, Mint);
            c.Text("No partner snapshot", 16, 220, 24, c.Width - 32, Ink, true, .5f);
            c.Text("Import only after you both agree.", 14, 263, 19, c.Width - 28, Silver, align: .5f);
            if (c.Button("exchange", "Import snapshot", c.Width / 2 - 114, 301, 228, 48, Icon.Plug, Mint)) Navigate(4);
            return;
        }
        var stale = !self && Profile.Partner?.Fresh(Now) != true;
        var flag = state.Presence;
        c.Pill(stale ? "Stale" : flag?.ToString() ?? (self ? "Set status" : "Unknown"), c.Width - 167, 11, 148, 39,
            stale || flag == Presence.Busy ? Gold : flag == null ? Muted : Mint);
        if (self && c.Hit("status", c.Width - 167, 11, 148, 39,
            "Click to cycle Available, Ready, Busy and unset. Expires after 15 minutes. Export separately."))
            SetStatus(flag switch { null => Presence.Available, Presence.Available => Presence.Ready,
                Presence.Ready => Presence.Busy, _ => null });
        var job = state.Job is { } j ? $"Lv. {j.Level}  {JobLabel?.Invoke(j) ?? game?.JobTitle(j) ?? "Unknown job"}" : "Job unavailable";
        var place = state.Place is { } p ? PlaceLabel?.Invoke(p) ?? game?.Location(p) ?? "Unknown location" : "Location unavailable";
        c.Text(job, 23, 94, 24, c.Width - 46, bold: true);
        c.Text(place, 23, 128, 19, c.Width - 46, Silver);
        c.Text(state.Activity?.ToString() ?? "Activity unavailable", 23, 159, 18, c.Width - 46, Muted);
        c.Line(21, 183, c.Width - 21, 183);
        Row(Icon.Shield, "Equipment", 207, state.Gear is { } g ? $"{g}%" : null,
            state.Gear / 100f, state.Gear < 25 ? Gold : Mint);
        Row(Icon.Fork, "Food", 247, state.Food switch { 0 => "Missing", int f => $"{(f + 59) / 60} min", _ => null },
            state.Food / 3600f, state.Food < 600 ? Gold : Mint);
        Row(Icon.Bag, "Free slots", 287, Value(state.Bags), Ratio(state.Bags), Silver);
        Row(Icon.Calendar, "Weekly tomes", 327, Value(state.Weekly), Ratio(state.Weekly), Mint);
        c.Line(21, 349, c.Width - 21, 349);
        c.Icon(Icon.Clock, 34, 374, 21, Muted);
        c.Text((self ? "Updated  " : "Snapshot  ") + Time(at), 58, 374, 17, c.Width - 78, stale ? Gold : Muted);

        static string? Value(Gauge? g) => g == null ? null : $"{g.Amount} / {g.Max}";
        static float? Ratio(Gauge? g) => g == null ? null : (float)g.Amount / g.Max;
        void Row(Icon icon, string title, float y, string? detail, float? ratio, uint color)
        {
            c.Icon(icon, 35, y, 24, Silver);
            c.Text(title, 60, y, 19, Math.Min(151, c.Width - 202));
            if (c.Width >= 407 && ratio != null) c.Meter(220, y, c.Width - 378, ratio.Value, color);
            c.Text(detail ?? "Unknown", c.Width - 147, y, 18, 124, detail == null ? Muted : color, align: 1);
        }
    }
}
