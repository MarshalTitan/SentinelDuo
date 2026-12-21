using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.DutyState;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using SentinelCore.UI;
using SentinelCore.Diagnostics;

namespace SentinelDuo;

// All timers are local observations. Do not infer completion from leaving a zone.
internal sealed class ActivityClock
{
    private long queued, started;
    private uint territory;
    internal long? Completed { get; private set; }

    internal void Reset() { queued = started = territory = 0; Completed = null; }
    internal void Start(uint area, long now) { started = now; territory = area; Completed = null; }
    internal void Complete(long now) => Completed = now;
    internal (int? Duty, int? Queue) Sample(uint area, bool active, bool waiting, long now)
    {
        if (territory != area) { territory = area; started = 0; }
        if (!active) started = 0;
        else if (started == 0) started = now;
        if (!waiting) queued = 0;
        else if (queued == 0) queued = now;
        if (now - Completed > 90) Completed = null;
        static int? Age(long from, long time) => from > 0 ? (int)Math.Clamp(time - from, 0, 604800) : null;
        return (Age(started, Completed >= started ? Completed.Value : now), Age(queued, now));
    }
}

internal sealed partial class Observations
{
    internal bool Transition => client.IsLoggedIn &&
        (condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51]);

    internal LiveActivity? Live(ActivityClock timing, IDutyState? duty, IPartyList? party, long now)
    {
        if (!Available || objects.LocalPlayer is not { } me) return null;
        bool bound = condition[ConditionFlag.BoundByDuty] || condition[ConditionFlag.BoundByDuty56] ||
            condition[ConditionFlag.BoundByDuty95];
        var active = duty?.IsDutyStarted == true;
        var id = duty?.ContentFinderCondition.RowId ?? 0;
        if (id == 0 && bound)
            id = data.GetExcelSheet<TerritoryType>().GetRowOrDefault(client.TerritoryType)?.ContentFinderCondition.RowId ?? 0;
        // A queued activity has no known start time until first observed.
        var timers = timing.Sample(client.TerritoryType, active, condition[ConditionFlag.InDutyQueue], now);
        return new(now - now % 10, false, client.IsPvPExcludingDen, bound || active ? id : 0, active, timers.Duty,
            timing.Completed, timers.Queue, condition[ConditionFlag.InCombat],
            LiveActivity.Meter(me.CurrentHp, me.MaxHp), LiveActivity.Meter(me.CurrentMp, me.MaxMp),
            LiveActivity.Meter(me.CurrentCp, me.MaxCp), LiveActivity.Meter(me.CurrentGp, me.MaxGp),
            me.IsDead, party == null ? null : Math.Clamp(party.Length, 1, 24));
    }

    internal string? DutyName(uint id)
    {
        if (data.GetExcelSheet<ContentFinderCondition>().GetRowOrDefault(id) is not { } row) return null;
        var kind = row.ContentType.ValueNullable?.Name.ToString();
        var title = row.Name.ToString();
        return string.IsNullOrWhiteSpace(title) ? null : string.IsNullOrWhiteSpace(kind) ? title : $"{kind} · {title}";
    }
    internal string? AchievementName(uint id) =>
        data.GetExcelSheet<Achievement>().GetRowOrDefault(id)?.Name.ToString();

    internal bool? Earned(uint id)
    {
        if (id == 0 || data.GetExcelSheet<Achievement>().GetRowOrDefault(id) is not { } row) return null;
        return unlock.IsAchievementComplete(row) ? true : unlock.IsAchievementListLoaded ? false : null;
    }
}

internal sealed partial class Feature
{
    private readonly ActivityClock timing = new();
    private readonly IDutyState? duty;
    private readonly IPartyList? party;
    private bool loading;
    private readonly IDisposable? signalSubscription;
    private int completedWork;

    private void OnSignal(SentinelSignal signal)
    {
        if (signal.Kind != SignalKind.ActivityCompleted) return;
        // Inspect no custom text and never touch UI or game state on an IPC dispatch thread.
        var work = signal.Source switch
        {
            SignalSource.SRank => Work.Hunts, SignalSource.Train => Work.Train,
            SignalSource.Leves => Work.Leves, SignalSource.Scheduler => Work.Scheduler,
            SignalSource.Azure => Work.Azure, SignalSource.Workshop => Work.Workshop,
            _ => (Work)0
        };
        if (work != 0) Interlocked.Exchange(ref completedWork, (int)work);
    }

    private void TerritoryChanged(uint _) => RefreshLive();
    private void RefreshLive() { nextCheck = nextSample = Sampled = 0; }
    private void OnStarted(IDutyStateEventArgs args)
    {
        timing.Start(args.TerritoryType.RowId, Now);
        RefreshLive();
    }
    private void OnCompleted(IDutyStateEventArgs _)
    {
        timing.Complete(Now);
        RefreshLive();
    }

    private void Loading(long clock)
    {
        if (!loading || clock >= nextSample)
        {
            loading = true;
            nextSample = clock + 10000;
            var transition = new SharedData(Availability.Available, Live: new(Now, Loading: true));
            foreach (var f in Profile.Friends)
                f.Channel?.Send(transition.For(f));
        }
        PollReceipts();
    }

    private ProgressUpdate? ReadGoal(Friend f)
    {
        if (!f.Sending || !f.Live.Contains(LiveField.Achievement) || f.AchievementId is 0 or > 1_000_000) return null;
        string? progress = null;
        try
        {
            var gate = ipc?.GetIpcSubscriber<uint, string>("Sentinel.SentinelGoals.DuoProgress.v1");
            if (gate?.HasFunction == true) progress = gate.InvokeFunc(f.AchievementId);
        }
        catch { /* Counter sharing is a second, optional grant in Goals. */ }
        return ProgressUpdate.Read(f.AchievementId, game?.Earned(f.AchievementId), progress);
    }

    private static readonly (Work Kind, string Id)[] Workflows =
    [
        (Work.Workshop, "SentinelWorkshop"), (Work.Azure, "SentinelAzure"), (Work.Hunts, "SRankSentinel"),
        (Work.Train, "SentinelTrain"), (Work.Leves, "SentinelLeves"), (Work.Scheduler, "SentinelScheduler")
    ];

    private LiveActivity? ReadLive(long now)
    {
        var signal = (Work)Interlocked.Exchange(ref completedWork, 0);
        if (!Profile.Friends.Exists(f => f.Sending && f.Live.Count > 0)) return null;
        var live = game?.Live(timing, duty, party, now);
        if (live == null || ipc == null ||
            !Profile.Friends.Exists(f => f.Sending && (f.Live.Contains(LiveField.Workflow) || f.Live.Contains(LiveField.Estimate))))
            return live;
        var prior = shared.Live?.Workflow;
        if (signal != 0 && prior?.Plugin == signal && prior.Phase != WorkPhase.Completed)
            return live with { Workflow = new(signal, WorkPhase.Completed, 100) };
        WorkUpdate? completed = null;
        foreach (var (kind, id) in Workflows)
        {
            try
            {
                if (WorkflowPort.Read(ipc, id) is not { } state ||
                    WorkUpdate.Read(kind, state.Phase, state.Done, state.Total) is not { } work) continue;
                if (work.Phase == WorkPhase.Completed)
                {
                    if (prior?.Plugin == kind) completed = work;
                    continue;
                }
                return live with { Workflow = work, Estimate = state.RemainingSeconds is >= 0 and <= 604800 ? state.RemainingSeconds : null };
            }
            catch { /* Missing plugin */ }
        }
        return live with { Workflow = completed };
    }

    private void LiveAlerts(Friend f, SharedData incoming)
    {
        var previous = f.BeforeLoad ?? f.Received;
        if (incoming.Live?.Loading == true)
        {
            // Preserve only alert transition evidence, never the partner's cached profile.
            if (f.Received is { Live: { Loading: not true } before } data)
                f.BeforeLoad ??= new SharedData(data.Mode, Live: new(before.Sample, PvP: before.PvP,
                    Started: before.Started, Cleared: before.Cleared, Workflow: before.Workflow,
                    Achievement: before.Achievement));
        }
        else f.BeforeLoad = null;

        void Show(string content)
        {
            try { notifications?.AddNotification(new Notification { Title = "Sentinel Duo", Content = content }); }
            catch { /* A local alert must never interrupt sharing. */ }
        }

        if (incoming.Live?.Request is long stamp && stamp > f.LastRequest && Now - stamp is >= -10 and <= 30 &&
            f.Live.Contains(LiveField.PartyRequests) && f.Sending)
        {
            if (stamp - f.LastRequest >= 30)
            {
                f.LastRequest = stamp;
                Show($"{f.Nickname} requested a party invite. Open Duo to review.");
            }
        }
        foreach (var kind in LiveActivity.Events(previous, incoming, f.Online, Now))
        {
            if (!f.Notify.Contains(kind)) continue;
            Show(f.Nickname + " " + (kind switch
            {
                FriendAlert.Online => "came online.",
                FriendAlert.Available => "is available.",
                FriendAlert.Duty => "completed a duty.",
                FriendAlert.PvP => "left PvP.",
                FriendAlert.Achievement => "completed a shared achievement.",
                _ => "finished a Sentinel workflow."
            }));
        }
    }
}
