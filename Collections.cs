using Dalamud.Bindings.ImGui;
using static SentinelCore.UI.Obsidian;
using Canvas = SentinelCore.UI.ObsidianCanvas;
using Icon = SentinelCore.UI.ObsidianIcon;

namespace SentinelDuo;

internal sealed partial class Feature
{
    private static readonly string[] GroupLabels =
        ["All collections", "Mounts", "Minions", "Achievements", "Fashion accessories",
         "Blue Mage spells", "Fishing", "Big Fish", "Relic weapons", "Sightseeing"];
    private static readonly string[] Filters =
        ["All results", "Both missing", "Only I am missing", "Only partner missing", "Both own",
         "Obtainable together", "Available to farm now", "Favorites", "Our wishlists"];
    private Group group;
    private Filter filter;
    private string search = "";
    private const int Size = 10;
    private int offset;
    private Entry[]? results;

    private void Collections(Canvas c)
    {
        Title(c, "Collections", 158);
        if (c.Button("refresh", scan == null ? "Refresh" : "Reading…", c.Width - 149, 14, 149, 47, Icon.Pulse))
            nextScan = 0;
        c.Text(scanNotice.Length > 0 ? scanNotice : $"You  ·  {Time(Collected)}     /     " +
            (Selected is { } live ? live.Nickname + (live.Online ? "  ·  " : "  ·  Last known  ") : "Partner  ·  ") +
            (Peer is { } partner ? Time(partner.ProgressAt ?? partner.At) : "No snapshot"), 5, 96, 19, c.Width - 10, Silver);

        var wide = c.Width >= 850;
        var unit = wide ? (c.Width - 24) / 3 : (c.Width - 12) / 2;
        int g = (int)group, f = (int)filter;
        c.Cursor(0, 122);
        ImGui.SetNextItemWidth(unit * c.Scale);
        var changed = ImGui.Combo("##type", ref g, GroupLabels, GroupLabels.Length);
        c.Cursor(unit + 12, 122);
        ImGui.SetNextItemWidth(unit * c.Scale);
        changed |= ImGui.Combo("##filter", ref f, Filters, Filters.Length);
        var step = Math.Max(54, ImGui.GetFrameHeightWithSpacing() / c.Scale + 6);
        c.Cursor(wide ? unit * 2 + 24 : 0, wide ? 122 : 122 + step);
        ImGui.SetNextItemWidth((wide ? unit : c.Width) * c.Scale);
        changed |= ImGui.InputTextWithHint("##search", "Search collection", ref search, 100);
        if (changed)
        {
            filter = (Filter)f;
            group = (Group)g;
            offset = 0;
            results = null;
        }
        var found = results ??= Rows.Values.Where(row =>
            (group == 0 || row.Group == group) && board.Match(row, filter) &&
            row.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
            .OrderBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(row => row.Key).ToArray();
        offset = Math.Clamp(offset, 0, Math.Max(0, (found.Length - 1) / Size * Size));
        var y = 122 + step * (wide ? 1 : 2);
        var guide = filter switch
        {
            Filter.Now => "Both ready and interested  ·  Extreme trials or supported fish with an open window. Check access.",
            Filter.Together => "Shared missing targets with group routes. Check unlocks, requirements and party size.",
            Filter.Wishes => "Stars stay private. Wishes are shared only when you allow them.",
            _ when group == Group.Relics => "Click your result to record one finished weapon per series. Manual entries only.",
            _ when group == Group.Achievements => "Open the game's Achievements window, then refresh to resolve missing records.",
            _ => "A dash means unknown. Star a favorite or add a wish. Click your relic status to edit."
        };
        c.Text(guide, 5, y + 12, 18, c.Width - 10, Muted);
        y += 43;
        if (c.Button("previous", "Prev", c.Width - 190, y, 90, 38) && offset > 0) offset -= Size;
        if (c.Button("next", "Next", c.Width - 90, y, 90, 38) && offset + Size < found.Length) offset += Size;
        c.Text(found.Length == 0 ? "No results" : $"{offset + 1}–{Math.Min(found.Length, offset + Size)} of {found.Length}",
            5, y + 19, 20, c.Width - 210, Silver);
        y += 51;
        float side = Math.Clamp(c.Width * .15f, 70, 133), tools = wide ? 160 : 104;
        var left = c.Width - 2 * side - tools - 16;
        var count = Math.Min(found.Length - offset, Size);
        var card = c.At(0, y, c.Width, 56 + Math.Max(1, count) * 64);
        card.Fill(0, 0, c.Width, card.Height, Panel, 12, 1, true);
        card.Edge(0, 0, c.Width, card.Height, Rule, 12);
        card.Text("Collectible", 19, 26, 19, left - 24, bold: true);
        card.Text("You", left, 26, 18, side, Silver, true, .5f);
        card.Text("Partner", left + side, 26, 18, side, Silver, true, .5f);
        card.Text("Your list", left + side * 2, 26, 18, tools, Silver, true, .5f);
        if (count == 0)
            card.Text(scan != null ? "Reading your character…" : "No matching entries. Try a different filter.",
                19, 82, 20, card.Width - 38, Silver);
        for (var i = 0; i < count; i++)
        {
            var row = found[offset + i];
            var cy = 82 + i * 64;
            card.Line(14, cy - 32, c.Width - 14, cy - 32);
            card.Text(row.Name, 19, cy - 11, 20, left - 26);
            var caption = row.Group == Group.Relics ? "Relic series  ·  manual" :
                row.Route == Plan.Trials ? Routes.Trials[row.Id] : GroupLabels[(int)row.Group];
            card.Text(caption, 19, cy + 14, 16, left - 26, Muted);
            Show(row.Owned, left);
            Show(board.Partner(row.Key), left + side);
            if (board.Wished(row.Key))
            {
                card.Dot(left + side * 2 - 8, cy - 16, 5, Gold);
                card.Hit("peer" + row.Key, left + 2 * side - 18, cy - 26, 18, 20, "Your partner wants this.");
            }
            if (row.Group == Group.Relics && card.Hit("relic" + row.Key, left, cy - 25, side, 50,
                "Set completion manually. Missing, owned, then unknown."))
            {
                if (row.Owned == true) Profile.Relics.Remove(row.Key);
                else Profile.Relics[row.Key] = row.Owned == false;
                foreach (var update in Manual.Relics(Profile)) Rows[update.Key] = update;
                if (row.Owned == false && Profile.Wishes.Contains(row.Key))
                    Alert("Wishlist progress  ·  You recorded a finished relic.");
                if (ShareCollections) shared = SharedData.Collections(shared, Rows.Values);
                Changed();
            }
            var x = left + side * 2;
            card.Icon(Icon.Star, x + 22, cy, 27, Profile.Favorites.Contains(row.Key) ? Gold : Muted);
            if (card.Hit("fav" + row.Key, x, cy - 22, 44, 44, "Toggle private favorite"))
                Toggle(Profile.Favorites, row.Key);
            var wanted = Profile.Wishes.Contains(row.Key);
            if (card.Button("wish" + row.Key, wide ? (wanted ? "Wished" : "Wish") : (wanted ? "Yes" : "Add"),
                x + 47, cy - 18, tools - 47, 36, color: wanted ? Mint : Muted, hint: "Toggle wishlist. Limit 500."))
            {
                if (wanted || Profile.Wishes.Count < 500) Toggle(Profile.Wishes, row.Key);
                else Alert("Wishlist is full. Remove a wish first.");
            }

            void Show(bool? value, float at) => card.Text(value switch { null => "—", true => "Own", false => "Missing" },
                at, cy, 17, side, value switch { true => Mint, false => Silver, null => Muted }, align: .5f);
        }
        c.At(0, 0, c.Width, y + card.Height + 18).Finish();
    }

    private void Toggle<T>(HashSet<T> set, T value)
    {
        if (!set.Add(value)) set.Remove(value);
        Changed();
    }
}
