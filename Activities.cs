using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;
using Icon = SentinelCore.UI.ObsidianIcon;
using Canvas = SentinelCore.UI.ObsidianCanvas;

namespace SentinelDuo;

internal sealed partial class Feature
{
    private void Activities(Canvas c)
    {
        Title(c, "Activities", 174);
        if (c.Button("history", "History", c.Width - 163, 14, 163, 48, Icon.History)) Navigate(3);
        var tipCount = Math.Max(1, Math.Min(3, board.Picks.Count));
        var tips = c.At(0, 82, c.Width, 78 + tipCount * 59);
        tips.Card(Selected is { } live ? live.Nickname + (live.Online ? "  ·  Together" : "  ·  Last known") :
            "What could we do?", Icon.Target);
        if (board.Picks.Count == 0)
            tips.Text("Select interests and compare them with a friend or snapshot.", 24, 99, 20, c.Width - 48, Silver);
        for (int i = 0; i < Math.Min(3, board.Picks.Count); i++)
        {
            var entry = board.Picks[i];
            var y = 87 + i * 59;
            tips.Dot(33, y + 11, 6, Mint);
            tips.Text(entry.Target, 56, y, 20, c.Width - 82, Ink, true);
            tips.Text(entry.Reason, 56, y + 24, 17, c.Width - 82, Silver);
        }
        var top = 99 + tips.Height;
        c.Text("Choose your interests. Log completed runs manually. Verify access before leaving.",
            5, top + 16, 19, c.Width - 10, Silver);
        var plans = Enum.GetValues<Plan>();
        var rows = c.At(0, top + 51, c.Width, 65 + 57 * plans.Length);
        rows.Card("Activity", Icon.List);
        var right = Math.Clamp(c.Width * .145f, 74, 150);
        var left = c.Width - 3 * right - 124;
        rows.Text("You", left, 31, 18, right, Silver, true, .5f);
        rows.Text("Partner", left + right, 31, 18, right, Silver, true, .5f);
        rows.Text("Your runs", left + right * 2, 31, 18, right, Silver, true, .5f);
        for (var i = 0; i < plans.Length; i++)
        {
            var plan = plans[i];
            var y = 89 + 57 * i;
            if (i > 0) rows.Line(20, y - 28, rows.Width - 20, y - 28);
            rows.Text(Planning.Caption(plan), 24, y, 20, left - 30);
            rows.Toggle(left + right / 2 - 24, y, Profile.Plans.Contains(plan));
            if (rows.Hit("plan" + i, left, y - 24, right, 48, "Toggle your interest")) Toggle(Profile.Plans, plan);
            var other = Peer?.Plans?.Contains(plan);
            rows.Text(other switch { true => "Yes", false => "No", _ => "—" },
                left + right, y, 19, right, other == true ? Mint : Muted, align: .5f);
            rows.Text(Profile.Counts.GetValueOrDefault(plan).ToString(), left + 2 * right, y, 19, right, align: .5f);
            if (rows.Button("log" + i, "Log", c.Width - 115, y - 19, 94, 38, Icon.Plus, Mint))
            {
                Profile.Log(plan, Now);
                Changed();
            }
        }
        c.At(0, 0, c.Width, top + 68 + rows.Height).Finish();
    }

    private void History(Canvas c)
    {
        Title(c, "Run history", 187);
        if (Profile.History.Count > 0 && c.Button("undo", "Undo last", c.Width - 178, 14, 178, 48, Icon.History))
        {
            Profile.Undo();
            Changed();
        }
        var panel = c.At(0, 82, c.Width, 283);
        panel.Card("Last seven days", Icon.Calendar);
        var bars = new ObsidianBar[7];
        var today = DateTime.Today;
        var counts = new int[7];
        foreach (var item in Profile.History)
        {
            int ago = (today - DateTimeOffset.FromUnixTimeSeconds(item.When).LocalDateTime.Date).Days;
            if (ago is >= 0 and < 7) counts[6 - ago]++;
        }
        for (int i = 0; i < bars.Length; i++)
        {
            var day = today.AddDays(i - 6);
            bars[i] = new(day.ToString("ddd"), counts[i], counts[i], $"{day:MMM d}  ·  {counts[i]} runs");
        }
        panel.At(0, 83, c.Width, 196).Chart(bars, $"{counts.Sum()} recent runs  ·  {Profile.Counts.Values.Sum()} lifetime");
        c.Text("Last 100 manual entries  ·  local time", 4, 400, 20, c.Width - 12, Silver);
        var y = 451;
        if (Profile.History.Count == 0)
        {
            c.Text("Log your first run from Activities.", 5, y, 22, c.Width - 12);
            y += 49;
        }
        foreach (var item in Profile.History)
        {
            c.Dot(14, y, 6);
            c.Text(Planning.Caption(item.Plan), 36, y, 20, c.Width - 236);
            c.Text(Time(item.When), c.Width - 204, y, 17, 195, Silver, align: 1);
            c.Line(8, y + 23, c.Width - 8, y + 23);
            y += 48;
        }
        c.At(0, 0, c.Width, y + 12).Finish();
    }
}
