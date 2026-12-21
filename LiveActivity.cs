namespace SentinelDuo;

// Separate from Scope so the original manual snapshot schema stays unchanged.
public enum LiveField
{
    Context = 1, Duty, Queue, Combat, Health, Mana, CraftingPoints, GatheringPoints, Life,
    Party, Workflow, Estimate, Achievement, Hub, PartyRequests
}

public enum FriendAlert { Online = 1, Available, Duty, PvP, Achievement, Workflow }
internal enum Work { Workshop = 1, Azure, Hunts, Train, Leves, Scheduler }
internal enum WorkPhase { Running = 1, Waiting, Paused, Error, Stopping, Completed }

internal sealed record ProgressUpdate(uint Row, bool? Completed, long? Current = null, long? Target = null)
{
    internal bool Valid => Row is > 0 and <= 1_000_000 && ((Current == null && Target == null && Completed != null)
        || (Current is >= 0 and <= uint.MaxValue && Target is > 0 and <= uint.MaxValue && Current <= Target));

    internal static ProgressUpdate? Read(uint row, bool? done, string? payload)
    {
        if (row is 0 or > 1_000_000) return null;
        if (payload?.Length is > 0 and <= 21 && payload.Split('|') is [var first, var second] &&
            first.All(char.IsAsciiDigit) && second.All(char.IsAsciiDigit) &&
            uint.TryParse(first, out var a) && uint.TryParse(second, out var b) && b > 0 && a <= b)
            return new(row, done, a, b);
        return done.HasValue ? new(row, done) : null;
    }
}

internal sealed record WorkUpdate(Work Plugin, WorkPhase Phase, int? Percent = null)
{
    internal bool Valid => Enum.IsDefined(Plugin) && Enum.IsDefined(Phase) && Percent is not (< 0 or > 100);
    internal static WorkUpdate? Read(Work plugin, string phase, int done, int total)
    {
        var state = phase switch
        {
            "Running" => WorkPhase.Running, "Paused" => WorkPhase.Paused, "Waiting" => WorkPhase.Waiting,
            "Error" => WorkPhase.Error, "Stopping" => WorkPhase.Stopping,
            "Idle" when total > 0 && done == total => WorkPhase.Completed, _ => (WorkPhase?)null
        };
        return state == null ? null : new(plugin, state.Value,
            done >= 0 && total > 0 && done <= total ? (int)(100L * done / total) : null);
    }
}

// This is an allow-list of typed readings. Never add names, unfiltered IPC text or object identities.
internal sealed record LiveActivity(long Sample, bool? Loading = null, bool? PvP = null, uint? Duty = null,
    bool? Started = null, int? Elapsed = null, long? Cleared = null, int? Queued = null,
    bool? Combat = null, Gauge? HP = null, Gauge? MP = null, Gauge? CP = null, Gauge? GP = null,
    bool? Dead = null, int? Party = null, WorkUpdate? Workflow = null, int? Estimate = null,
    ProgressUpdate? Achievement = null, bool? Hub = null, bool? RequestsEnabled = null, long? Request = null)
{
    internal LiveActivity? For(Friend f, long now, ProgressUpdate? goal)
    {
        if (!f.Sending || f.Live.Count == 0) return null;
        bool Share(LiveField field) => f.Live.Contains(field);
        var duty = Share(LiveField.Duty);
        var context = Share(LiveField.Context);
        var hub = Share(LiveField.Hub) ? true : (bool?)null;
        if (Loading == true) return context ? new(Sample, Loading: true) : null;
        return new(Sample, context ? Loading : null, context ? PvP : null,
            duty ? Duty : null, duty ? Started : null, duty ? Elapsed : null, duty ? Cleared : null,
            Share(LiveField.Queue) ? Queued : null, Share(LiveField.Combat) ? Combat : null,
            Share(LiveField.Health) ? HP : null, Share(LiveField.Mana) ? MP : null,
            Share(LiveField.CraftingPoints) ? CP : null, Share(LiveField.GatheringPoints) ? GP : null,
            Share(LiveField.Life) ? Dead : null, Share(LiveField.Party) ? Party : null,
            Share(LiveField.Workflow) ? Workflow : null, Share(LiveField.Estimate) ? Estimate : null,
            Share(LiveField.Achievement) && goal?.Row == f.AchievementId ? goal : null, hub,
            Share(LiveField.PartyRequests) ? true : null,
            Share(LiveField.PartyRequests) && now - f.RequestSent is >= 0 and < 30 && f.RequestSent > 0
                ? f.RequestSent : null);
    }

    internal static Gauge? Meter(long value, long max) =>
        value >= 0 && max is > 0 and <= 100_000_000 && value <= max ? new((int)value, (int)max) : null;

    internal bool Valid(long now)
    {
        static bool Ok(Gauge? value) => value == null || Meter(value.Amount, value.Max) != null;
        if (Sample <= 0 || Sample > now + 60) return false;
        if (Loading == true) return this == new LiveActivity(Sample, true);
        return Duty is not (> 65535) && Elapsed is not (< 0 or > 604800) && Queued is not (< 0 or > 604800) &&
            (Cleared is null || Cleared > 0 && Cleared <= now + 60) &&
            Hub != false && RequestsEnabled != false &&
            (Request is null || RequestsEnabled == true && Request > 0 && Request <= now + 60) &&
            Party is not (< 1 or > 24) && Estimate is not (< 0 or > 604800) &&
            Ok(HP) && Ok(MP) && Ok(CP) && Ok(GP) &&
            Workflow?.Valid != false && Achievement?.Valid != false;
    }

    internal bool Fresh(long now) => now - Sample is >= -30 and <= 30;

    internal bool Reduced(LiveActivity? previous) => previous != null &&
        (previous.Hub != null && Hub == null || previous.Achievement != null && Achievement == null ||
         previous.Workflow != null && Workflow == null || previous.Estimate != null && Estimate == null ||
         previous.HP != null && HP == null || previous.MP != null && MP == null ||
         previous.CP != null && CP == null || previous.GP != null && GP == null ||
         previous.Duty != null && Duty == null || previous.Elapsed != null && Elapsed == null ||
         previous.Started != null && Started == null || previous.Queued != null && Queued == null ||
         previous.Combat != null && Combat == null || previous.Party != null && Party == null ||
         previous.Dead != null && Dead == null || previous.PvP != null && PvP == null ||
         previous.Request != null && Request == null || previous.RequestsEnabled != null && RequestsEnabled == null);

    internal static string Age(long now, long when) => Math.Max(0, now - when) switch
    {
        < 60 and var s => $"{s}s ago", < 3600 and var s => $"{s / 60}m ago",
        < 86400 and var s => $"{s / 3600}h ago", var s => $"{s / 86400}d ago"
    };

    internal static IEnumerable<FriendAlert> Events(SharedData? prior, SharedData current, bool wasOnline, long now)
    {
        if (!wasOnline)
        {
            yield return FriendAlert.Online;
            yield break;
        }
        if (current.Mode == Availability.Available && prior?.Mode is Availability.Busy or Availability.Unavailable)
            yield return FriendAlert.Available;
        if (prior?.Live is not { } old || current.Live is not { } next || !next.Fresh(now)) yield break;
        if (next.Cleared is long stamp && stamp > (old.Cleared ?? 0) && now - stamp is >= -30 and <= 90 &&
            stamp >= old.Sample && old.Started == true)
            yield return FriendAlert.Duty;
        if (old.PvP == true && next.PvP == false) yield return FriendAlert.PvP;
        if (old.Achievement is { Completed: false } a && next.Achievement is { Completed: true } b && a.Row == b.Row)
            yield return FriendAlert.Achievement;
        if (old.Workflow is { Phase: not WorkPhase.Completed } from && next.Workflow is { Phase: WorkPhase.Completed } to &&
            from.Plugin == to.Plugin) yield return FriendAlert.Workflow;
    }
}
