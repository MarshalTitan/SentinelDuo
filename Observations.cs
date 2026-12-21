using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Inventory;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using Manager = FFXIVClientStructs.FFXIV.Client.Game.InventoryManager;
using FishState = FFXIVClientStructs.FFXIV.Client.Game.UI.PlayerState;

namespace SentinelDuo;

internal sealed partial class Observations(IClientState client, IPlayerState player, IObjectTable objects, IGameInventory inventory,
    IDataManager data, IUnlockState unlock, ICondition condition)
{
    internal bool Available => player.IsLoaded && player.ContentId != 0 && client.IsLoggedIn && !condition[ConditionFlag.DutyRecorderPlayback] &&
        !condition[ConditionFlag.BetweenAreas] && !condition[ConditionFlag.BetweenAreas51] && objects.LocalPlayer != null;

    internal Readings Read(Presence? status)
    {
        if (!Available || objects.LocalPlayer is not { } local) return new();
        int? worst = null;
        var items = data.GetExcelSheet<Item>();
        foreach (var slot in inventory.GetInventoryItems(GameInventoryType.EquippedItems))
        {
            if (slot.IsEmpty || items.GetRowOrDefault(slot.BaseItemId) is not { } item || item.ClassJobRepair.RowId == 0) continue;
            worst = Math.Min(worst ?? 100, slot.Condition == 0 ? 0 : (int)Math.Clamp(slot.Condition / 300, 1u, 100u));
        }

        int capacity = 0, free = 0;
        foreach (var bag in MainBags)
        {
            var slots = inventory.GetInventoryItems(bag);
            if (slots.IsEmpty) { capacity = 0; break; }
            capacity += slots.Length;
            foreach (var slot in slots) if (slot.IsEmpty) free++;
        }

        int? food = local.StatusList.Length > 0 ? 0 : null;
        foreach (var buff in local.StatusList)
        {
            if (buff?.StatusId != 48) continue;
            food = float.IsFinite(buff.RemainingTime) && buff.RemainingTime > 0 ? (int)Math.Ceiling(buff.RemainingTime) : null;
            break;
        }
        var activity = condition[ConditionFlag.InCombat] ? Activity.Combat :
            condition[ConditionFlag.Fishing] ? Activity.Fishing :
            condition[ConditionFlag.Crafting] ? Activity.Crafting :
            condition[ConditionFlag.Gathering] ? Activity.Gathering :
            condition[ConditionFlag.BoundByDuty] || condition[ConditionFlag.BoundByDuty56] ||
            condition[ConditionFlag.BoundByDuty95] ? Activity.Duty : Activity.Exploring;
        Job? job = player.ClassJob.RowId > 0 && player.Level > 0 ? new(player.ClassJob.RowId, player.Level) : null;
        Place? place = player.CurrentWorld.RowId > 0 && client.TerritoryType > 0 ? new(player.CurrentWorld.RowId, client.TerritoryType) : null;
        return new(job, place,
            activity, worst, food, capacity > 0 ? new(free, capacity) : null, Weekly(), status);
    }

    private static readonly GameInventoryType[] MainBags = [GameInventoryType.Inventory1, GameInventoryType.Inventory2,
        GameInventoryType.Inventory3, GameInventoryType.Inventory4];

    internal static unsafe (uint? Gil, uint? Mgp) Currency(bool gil, bool mgp)
    {
        if (!gil && !mgp) return default;
        try
        {
            var manager = Manager.Instance();
            if (manager != null)
                return (gil ? manager->GetGil() : null, mgp ? manager->GetGoldSaucerCoin() : null);
        }
        catch (Exception) { }
        return default;
    }

    private static unsafe Gauge? Weekly()
    {
        try
        {
            var manager = Manager.Instance();
            if (manager == null) return null;
            var cap = Manager.GetLimitedTomestoneWeeklyLimit();
            var earned = manager->GetWeeklyAcquiredTomestoneCount();
            return cap > 0 && earned >= 0 && earned <= cap ? new(earned, cap) : null;
        }
        catch (Exception) { return null; } // Optional client reading, never a synthetic zero.
    }

    internal string JobTitle(Job job) =>
        data.GetExcelSheet<ClassJob>().GetRowOrDefault(job.Id)?.Name.ToString() ?? "Unknown job";

    internal string Location(Place place)
    {
        var world = data.GetExcelSheet<World>().GetRowOrDefault(place.World)?.Name.ToString();
        var territory = data.GetExcelSheet<TerritoryType>().GetRowOrDefault(place.Territory);
        var zone = territory?.PlaceName.ValueNullable?.Name.ToString();
        if (territory?.ContentFinderCondition.RowId is > 0 and var id) zone = DutyName(id) ?? zone;
        return $"{world ?? "Unknown world"}  ·  {zone ?? "Unknown area"}";
    }

    private static unsafe bool? Caught(uint id)
    {
        var state = FishState.Instance();
        return state != null && state->IsLoaded ? state->IsFishCaught(id) : null;
    }

    // The caller advances a short slice when a page or live permission needs it and the same
    // character is available. Never retain a pointer into game memory between frames.
    internal IEnumerable<Entry?> Scan()
    {
        foreach (var m in data.GetExcelSheet<Mount>())
            yield return m.RowId > 0 && m.Icon != 0 && m.ModelChara.RowId != 0 && m.Order >= 0
                ? new(Group.Mounts, m.RowId, m.Singular.ToString(), unlock.IsMountUnlocked(m)) : null;
        foreach (var m in data.GetExcelSheet<Companion>())
            yield return m.RowId > 0 && m.Icon != 0 && m.Model.RowId != 0 && m.Order != ushort.MaxValue
                ? new(Group.Minions, m.RowId, m.Singular.ToString(), unlock.IsCompanionUnlocked(m)) : null;
        foreach (var o in data.GetExcelSheet<Ornament>())
            yield return o.RowId is > 0 and not (22 or 25 or 26 or 32) && o.Icon > 0 && o.Model > 0 && o.Order >= 0
                ? new(Group.Fashion, o.RowId, o.Singular.ToString(), unlock.IsOrnamentUnlocked(o)) : null;
        foreach (var spell in data.GetExcelSheet<AozAction>())
            yield return spell.RowId > 0 && spell.Action.IsValid && spell.Action.Value.UnlockLink.RowId > 0
                ? new(Group.Spells, spell.RowId, spell.Action.Value.Name.ToString(), unlock.IsAozActionUnlocked(spell)) : null;
        foreach (var view in data.GetExcelSheet<Adventure>())
            yield return view.RowId >= 0x210000 && view.IconList != 0
                ? new(Group.Sightseeing, view.RowId, view.Name.ToString(), unlock.IsAdventureComplete(view)) : null;

        var items = data.GetExcelSheet<Item>();
        foreach (var fish in data.GetExcelSheet<FishParameter>())
            yield return fish.IsInLog && fish.Item.RowId > 0 && items.GetRowOrDefault(fish.Item.RowId) is { } item
                ? new(fish.AchievementCredit != 0 ? Group.BigFish : Group.Fishing, fish.Item.RowId,
                    item.Name.ToString(), Caught(fish.RowId)) : null;
        foreach (var a in data.GetExcelSheet<Achievement>())
        {
            if (a.RowId == 0 || a.AchievementCategory.RowId == 0) { yield return null; continue; }
            bool? done = unlock.IsAchievementComplete(a) ? true : unlock.IsAchievementListLoaded ? false : null;
            yield return new(Group.Achievements, a.RowId, a.Name.ToString(), done);
        }
    }
}

internal static class Manual
{
    // For each series, mark whether at least one weapon has been finished.
    private static readonly string[] Series = ["Zodiac", "Anima", "Eureka", "Resistance", "Manderville", "Phantom"];
    internal static IEnumerable<Entry> Relics(DuoProfile owner)
    {
        for (var i = 0; i < Series.Length; i++)
        {
            var id = (uint)i + 1;
            yield return new(Group.Relics, id, Series[i] + " weapon",
                owner.Relics.TryGetValue(Entry.KeyFor(Group.Relics, id), out var b) ? b : null);
        }
    }
}
