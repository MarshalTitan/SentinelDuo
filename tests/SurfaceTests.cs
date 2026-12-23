using System.Numerics;
using Dalamud.Bindings.ImGui;
using SentinelCore.UI;

namespace SentinelDuo;

internal static class SurfaceTests
{
    public static unsafe void Run()
    {
        var ctx = ImGui.CreateContext();
        var count = 0;
        try
        {
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.LogFilename = null;
            io.DeltaTime = 1 / 60f;
            io.Fonts.AddFontDefault();
            if (!io.Fonts.Build()) throw new InvalidOperationException("Font build");
            CheckSelectionDuringClick();
            var options = new Settings();
            using var feature = Demo.Create(options);
            using var panel = new SentinelPanel(options, "Sentinel Duo", feature.Pages, () => { }, feature.Draw) { Open = true };
            using var mine = Exchange.New();
            using var theirs = Exchange.New();
            foreach (var (width, height, scale) in new[] { (1920, 1080, 1f), (2560, 1440, 1.25f), (3840, 2160, 2f) })
            foreach (var theme in new[] { 0, 1, 2, 3, 4, 5, ThemeSpec.LiquidCrystalIndex })
            foreach (var size in new[] { .85f, 1f, 1.35f })
            {
                io.DisplaySize = new Vector2(width, height);
                io.FontGlobalScale = scale;
                panel.Open = false;
                options.Width = size == 1f ? 1506 : 720;
                options.Height = size == 1f ? 974 : 520;
                options.Design.TextScale = size;
                options.Theme = theme == ThemeSpec.LiquidCrystalIndex ? Obsidian.Theme : theme;
                using Appearance.PreviewScope? prism = theme == ThemeSpec.LiquidCrystalIndex ? Appearance.Preview(ThemeSpec.LiquidCrystal) : null;
                if (size >= 1f) feature.ReadPartnerKey(mine.KeyText());
                if (size > 1f) feature.ReadPartnerKey(theirs.KeyText());
                panel.Open = true;
                for (int page = 0; page <= feature.Pages.Length + 1; page++)
                {
                    options.Page = Math.Min(page, feature.Pages.Length);
                    options.Minimized = page > feature.Pages.Length;
                    for (int pass = 0; pass < 2; pass++)
                    {
                        ImGui.NewFrame();
                        var stacks = (ctx.StyleVarStack.Size, ctx.ColorStack.Size, ctx.FontStack.Size, ctx.CurrentWindowStack.Size);
                        panel.Draw();
                        if (stacks != (ctx.StyleVarStack.Size, ctx.ColorStack.Size, ctx.FontStack.Size, ctx.CurrentWindowStack.Size))
                            throw new Exception($"Unbalanced page {page}");
                        ImGui.Render();
                        if (ImGui.GetDrawData().TotalVtxCount < 10) throw new Exception($"Empty window on {page}");
                    }
                    count++;
                }
                options.Minimized = false;
                feature.Command("planner");
                ImGui.NewFrame();
                panel.Draw();
                ImGui.Render();
                if (ImGui.GetDrawData().TotalVtxCount < 100) throw new Exception("Empty planner window");
                count++;
                feature.Command("party");
                ImGui.NewFrame();
                panel.Draw();
                ImGui.Render();
                if (options.Page != 5 || ImGui.GetDrawData().TotalVtxCount < 100)
                    throw new Exception("Empty party and live permissions window");
                count++;
                feature.Command("add");
                ImGui.NewFrame();
                panel.Draw();
                ImGui.Render();
                if (ImGui.GetDrawData().TotalVtxCount < 100) throw new Exception("Empty add friend window");
                count++;
                options.Page = 0;
            }
        }
        finally { ImGui.DestroyContext(ctx); }
        Console.WriteLine($"PASS {count} native page, minimize, resolution, text and theme combinations.");
    }

    private static void CheckSelectionDuringClick()
    {
        var io = ImGui.GetIO();
        io.DisplaySize = new(1600, 1600);
        foreach (var mode in new[] { false, true })
        {
            using var feature = Demo.Create(new() { Page = 5, FriendsSchema = 1 });
            var first = feature.Profile.Friends[0];
            var second = feature.Profile.Friends[1];
            float y = mode ? 592 : 801; // Available button or first permission row
            void Frame()
            {
                ImGui.NewFrame();
                ImGui.SetNextWindowPos(Vector2.Zero);
                ImGui.SetNextWindowSize(new Vector2(1140, 1540));
                ImGui.Begin("Consent tests", ImGuiWindowFlags.NoTitleBar);
                feature.Draw(5, new(new Vector2(12, 12), 1, 1080, 1490));
                ImGui.End();
                ImGui.Render();
            }
            io.AddMousePosEvent(122, y + 12);
            Frame();
            Frame();
            io.AddMouseButtonEvent(0, true);
            Frame();
            feature.Forget(first);
            // One fewer friend row (-76) and a notice (+43). Release over the
            // same control for the next friend. No permission may change.
            io.AddMousePosEvent(122, y + 12 - 33);
            io.AddMouseButtonEvent(0, false);
            Frame();
            Frame();
            if (feature.Profile.SelectedFriend != second.Id || second.Fields.Count != 0 || second.Mode != Availability.Busy)
                throw new Exception("Old click applied to the new friend");
            // Prove the release was over a functioning control.
            io.AddMouseButtonEvent(0, true);
            Frame();
            io.AddMouseButtonEvent(0, false);
            Frame();
            if (mode ? second.Mode != Availability.Available : !second.Fields.Contains(Scope.Job))
                throw new Exception("Expected the new click to update only this friend");
        }
        Console.WriteLine("PASS Friend removal mid-click isolates grants and availability");
    }
}
