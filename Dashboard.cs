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
        if (ipc!=null && PlanningPort.Private(ipc))
        {
            c.Text("Privacy mode · Sharing paused",4,40,24,c.Width-8);
            c.At(0,0,c.Width,90).Finish();
            return;
        }
        if (!Update())
        {
            var card = c.At(0, 10, c.Width, 176);
            card.Card("Sentinel Duo", Icon.Layers);
            card.Text("Waiting for the current character.", 24, 102, 23, c.Width - 48);
            card.Text("Live activity resumes after loading.", 24, 143, 20, c.Width - 48, Muted);
            c.At(0, 0, c.Width, 204).Finish();
            return;
        }

        if (page != 0) plannerOpen=false;
        if (page != 4) { incoming = outgoing = null; disconnecting = false; }
        if (page != 5)
        {
            forgetFriend = Guid.Empty;
            inviteCode = "";
            if (pending == null) adding = accepting = false;
        }
        switch (page)
        {
            case 1: Collections(c); break;
            case 2: Activities(c); break;
            case 3: History(c); break;
            case 4: Sharing(c); break;
            case 5: Friends(c); break;
            default: Dashboard(c); break;
        }
    }

    private static string Time(long unix) => unix is > 0 and < 253402214400 ? DateTimeOffset.FromUnixTimeSeconds(unix)
        .ToLocalTime().ToString("MMM d  ·  HH:mm:ss") : "Reading…";

    private static void Title(Canvas c, string label, float reserve = 0) =>
        c.Text(label, 5, 39, 34, c.Width - reserve - 12, bold: true);

    private void Dashboard(Canvas c)
    {
        if (plannerOpen) { TogetherPage(c); return; }
        var peer = Peer;
        var wide = c.Width >= 820;
        Title(c, "Together", 366);
        if (c.Button("add", "Add friend", c.Width - 169, 14, 169, 48, Icon.Plus, Mint)) AddFriend();
        if (c.Button("private", "Snapshots", c.Width - 345, 14, 163, 48, Icon.Shield)) Navigate(4);
        float top = 82;
        if (Profile.Friends.Count > 0) top = Roster(c, top);
        peer = Peer;
        var friend = Selected;
        if (friend != null)
        {
            if (c.Button("cooperate","Together Planner",0,top,c.Width,44,Icon.Layers,Mint)) plannerOpen=true;
            top+=60;
        }
        var waiting = friend != null && peer == null;
        var offline = friend != null && !friend.Fresh(Now);
        var hero = c.At(0, top, c.Width, 160);
        hero.Fill(0, 0, hero.Width, hero.Height, Panel, 13, 1, true);
        hero.Fade(Mint, hero.Width * .87f, hero.Height, .15f, false);
        hero.Edge(0, 0, hero.Width, hero.Height, Rule, 13);
        hero.Icon(Icon.Target, 42, 35, 30, Mint);
        hero.Text(offline ? "Last-known activity suggestions" : "Suggested activity", 73, 35, 21, hero.Width - 90, Mint, true);
        var pick = board.Picks.FirstOrDefault();
        var reserve = wide ? 242 : 90;
        hero.Text(pick?.Target ?? (waiting ? "Waiting for an update" : peer == null ? "Invite a friend" : "Choose your next goal"),
            26, 82, 32, hero.Width - reserve, bold: true);
        hero.Text(pick?.Reason ?? (waiting ? "Your friend chooses which details appear here." :
            peer == null ? "Connect once to compare your progress automatically." :
            "Choose shared interests and add wishes to find activities."), 27, 128, 20, hero.Width - 55, Silver);
        if (wide)
        {
            if (hero.Button("next", waiting ? "Friends" : peer == null ? "Add friend" : "Activities", hero.Width - 205, 53, 180, 49,
                Icon.Right, Mint)) OpenActivity();
        }
        else
        {
            hero.Icon(Icon.Right, hero.Width - 41, 81, 32, Mint);
            if (hero.Hit("activity", 0, 0, hero.Width, hero.Height)) OpenActivity();
        }

        void OpenActivity()
        {
            if (waiting) Navigate(5);
            else if (peer == null) AddFriend();
            else Navigate(2);
        }

        const int height = 398;
        var start = top + 178;
        float w = wide ? (c.Width - 18) / 2 : c.Width;
        PlayerCard(c.At(0, start, w, height), State, Sampled, true);
        PlayerCard(c.At(wide ? w + 18 : 0, wide ? start : start + 18 + height, w, height), peer?.State, peer?.At ?? 0, false);
        var y = (wide ? start + height : start + 18 + height * 2) + 18;
        if (friend?.Received?.Live is { Loading: not true } details) y = LiveCard(c, details, y, offline);
        if (friend?.Received is { } data && (data.Goals != null || data.Resets != null || data.Gil != null || data.Mgp != null))
            y = ExtraReadings(c, data, y, offline);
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
        var friend = self ? null : Selected;
        c.Card(self ? "You" : friend?.Nickname ?? "Partner", self ? Icon.Shield : Icon.Layers, reserve: 166);
        if (state == null)
        {
            c.Icon(Icon.Shield, c.Width / 2, 144, 68, Mint);
            c.Text(friend == null ? "No partner snapshot" : "No shared readings yet", 16, 220, 24, c.Width - 32, Ink, true, .5f);
            c.Text(friend == null ? "Import only after you both agree." : "Both players choose what to share.", 14, 263, 19, c.Width - 28, Silver, align: .5f);
            if (c.Button("exchange", friend == null ? "Import snapshot" : "Manage friend", c.Width / 2 - 114, 301, 228, 48, Icon.Plug, Mint)) Navigate(friend == null ? 4 : 5);
            return;
        }
        var stale = friend != null ? !friend.Fresh(Now) : !self && Profile.Partner?.Fresh(Now) != true;
        var flag = state.Presence;
        c.Pill(friend?.Display ?? (stale ? "Stale" : flag?.ToString() ?? (self ? "Set status" : "Unknown")), c.Width - 167, 11, 148, 39,
            stale || flag == Presence.Busy || friend?.Received?.Mode == Availability.Busy ? Gold : flag == null && friend == null ? Muted : Mint);
        if (self && c.Hit("status", c.Width - 167, 11, 148, 39,
            "Click to cycle Available, Ready, Busy and unset. Expires after 15 minutes. Only shared with permission."))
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
        c.Text((self ? "Updated  " : friend == null ? "Snapshot  " : stale ? "Last known  " : "Synced  ") + (friend == null ? Time(at) : LiveActivity.Age(Now, at)), 58, 374, 17, c.Width - 78, stale ? Gold : Muted);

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
