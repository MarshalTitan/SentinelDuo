using System.Diagnostics;
using System.Security.Cryptography;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using SentinelCore.UI;

namespace SentinelDuo;

internal sealed partial class Feature : IDisposable
{
    public ObsidianPage[] Pages { get; } =
    [
        new(0, "Together", ObsidianIcon.Layers),
        new(1, "Collections", ObsidianIcon.Book),
        new(2, "Activities", ObsidianIcon.Target),
        new(3, "History", ObsidianIcon.History),
        new(4, "Snapshots", ObsidianIcon.Shield, true),
        new(5, "Friends", ObsidianIcon.Plug)
    ];

    private readonly Settings settings;
    private readonly Action save;
    private readonly IClientState? client;
    private readonly IPlayerState? player;
    private readonly INotificationManager? notifications;
    private readonly Observations? game;
    private ulong character;
    private Exchange? key;
    private Snapshot? incoming, outgoing;
    private IEnumerator<Entry?>? scan;
    private Dictionary<int, Entry> staged = [];
    private long nextScan, plannedAt, statusAt, lastAdvance;
    private string note = "";
    private string scanNotice = "";
    private bool disconnecting;
    private bool connected;
    private Presence? status;
    private volatile string summary = "Open Duo to check availability";
    private long summaryExpires;
    private Planning board;

    internal DuoProfile Profile { get; private set; } = new();
    internal Dictionary<int, Entry> Rows { get; private set; } = [];
    internal Readings State { get; private set; } = new();
    internal long Sampled { get; private set; }
    internal long Collected { get; private set; }
    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    public Feature(Settings settings, Action save, IDalamudPluginInterface? pi, IFramework? framework, IClientState? client,
        IPlayerState? player, IObjectTable? objects, IGameInventory? inventory, IDataManager? data, IUnlockState? unlock,
        ICondition? condition, INotificationManager? notifications, IDutyState? duty = null, IPartyList? party = null)
    {
        this.settings = settings;
        this.save = save;
        this.client = client;
        this.player = player;
        ipc = pi;
        this.framework = framework;
        unlocks = unlock;
        if (settings.FriendsSchema == 0)
        {
            if (settings.Page == 5) settings.Page = 6; // Existing Appearance navigation
            settings.FriendsSchema = 1;
        }
        this.notifications = notifications;
        if (client != null && player != null && objects != null && inventory != null && data != null &&
            unlock != null && condition != null)
        {
            game = new(client, player, objects, inventory, data, unlock, condition);
            client.Logout += Logout;
            client.TerritoryChanged += TerritoryChanged;
            this.duty = duty;
            this.party = party;
            if (duty != null)
            {
                duty.DutyStarted += OnStarted;
                duty.DutyCompleted += OnCompleted;
            }
            unlock.Unlock += Unlocked;
            if (framework != null) framework.Update += Background;
        }
        board = new(Profile, null, [], Now);
        if (pi != null)
        {
            ConnectAtlas(pi);
            ConnectPlan(pi);
            signalSubscription = SentinelSignals.Listen(pi, OnSignal);
        }
    }

    public void Dispose()
    {
        signalSubscription?.Dispose();
        DisconnectPlan();
        DisconnectAtlas();
        if (client != null)
        {
            client.Logout -= Logout;
            client.TerritoryChanged -= TerritoryChanged;
            if (duty != null)
            {
                duty.DutyStarted -= OnStarted;
                duty.DutyCompleted -= OnCompleted;
            }
        }
        if (framework != null) framework.Update -= Background;
        if (unlocks != null) unlocks.Unlock -= Unlocked;
        Reset();
    }

    private void Logout(int type, int code) => Reset();

    private void Reset()
    {
        plannerOpen=false; farm=null;
        CloseFriends();
        timing.Reset();
        Interlocked.Exchange(ref completedWork, 0);
        loading = liveSettings = false;
        nextPartyInvite = 0;
        connected = false;
        character = 0;
        summary = "Open Duo to check availability";
        scan?.Dispose();
        scan = null;
        staged.Clear();
        Rows.Clear();
        ForgetKey();
        Profile = new();
        State = new();
        status = null;
        board = new(Profile, null, [], Now);
        search = note = scanNotice = "";
        disconnecting = false;
        Sampled = Collected = nextScan = plannedAt = 0;
        results = null;
    }

    private void ForgetKey()
    {
        incoming = outgoing = null;
        DiscardCandidate();
        key?.Dispose();
        key = null;
    }

    public bool Command(string args)
    {
        plannerOpen = args.Trim().Equals("planner",StringComparison.OrdinalIgnoreCase);
        if (plannerOpen) { Navigate(0); return false; }
        if (string.Equals(args.Trim(), "add", StringComparison.OrdinalIgnoreCase))
        {
            AddFriend();
            return false;
        }
        if (string.Equals(args.Trim(), "party", StringComparison.OrdinalIgnoreCase))
        {
            liveSettings = true;
            adding = false;
            Navigate(5);
            return false;
        }
        var page = args.Trim().ToLowerInvariant() switch
        {
            "together" => 0, "collections" => 1, "activities" => 2,
            "history" => 3, "share" or "sharing" or "snapshots" => 4, "friends" => 5, _ => -1
        };
        if (page >= 0) Navigate(page);
        return false;
    }

    public void ExtraDraw() { }

    public string Summary()
    {
        if (masked) return "Duo summary is private";
        if (Selected is not { } friend)
            return Now <= Interlocked.Read(ref summaryExpires) ? summary : "Open Duo for a fresh comparison";
        if (framework?.IsInFrameworkUpdateThread != true || !connected || suspended || loading ||
            character == 0 || player?.ContentId != character || game?.Available != true ||
            !friend.LiveSummary(Now) || friend.Channel?.IsCurrent(friend.LiveRevision) != true)
            return "Duo summary is private";
        var data = friend.Received!;
        var activity = data.Live?.PvP == true ? "PvP" : data.Live?.Duty is > 0 ? "Duty" :
            data.State?.Activity?.ToString() ?? "Activity private";
        return $"Partner  ·  {data.Mode}  ·  {activity}";
    }

    private void Navigate(int page)
    {
        settings.Page = page;
        save();
    }

    private bool Update(bool visible = true)
    {
        if (game == null || player == null) return connected;
        if (!game.Available) return false;
        if (character != player.ContentId)
        {
            Reset();
            character = player.ContentId;
            var id = Convert.ToHexString(SHA256.HashData(BitConverter.GetBytes(character)))[..24];
            if (!settings.Profiles.TryGetValue(id, out var profile))
            {
                profile = new();
                settings.Profiles[id] = profile;
                save();
            }
            localKey = id;
            Attach(profile, game.Read(null), Now);
            StartFriends();
        }

        var now = Now;
        if (status != null && now - statusAt > 900)
        {
            status = null;
            State = State with { Presence = null };
            outgoing = null;
            plannedAt = 0;
        }
        if ((visible || HasReadings()) && now != Sampled)
        {
            State = game.Read(status);
            Sampled = now;
        }
        if (scan != null && now - lastAdvance > 10)
        {
            scan.Dispose();
            scan = null;
            nextScan = 0;
        }
        lastAdvance = now;
        if (scan == null && Interlocked.Exchange(ref unlockDirty, 0) != 0)
            nextScan = 0;
        if (scan == null && now >= nextScan && (visible || ShareCollections))
        {
            scanNotice = "";
            staged = [];
            scan = game.Scan().GetEnumerator();
        }
        if (scan != null && (visible || ShareCollections)) Advance(now);
        if (now / 175 != plannedAt / 175 || plannedAt == 0 || Peer is { } partner && partner.Fresh(plannedAt) != partner.Fresh(now))
            Rebuild();
        return true;
    }

    internal void Attach(DuoProfile profile, Readings state, long now)
    {
        Profile = profile;
        connected = true;
        State = state;
        statusAt = Sampled = now;
        status = state.Presence;
        RefreshLists();
        foreach (var row in Manual.Relics(Profile)) Rows[row.Key] = row;
        Rebuild();
    }

    internal void CommitRows(Dictionary<int, Entry> fresh, long now)
    {
        foreach (var row in Manual.Relics(Profile)) fresh[row.Key] = row;
        var gained = Profile.Wishes.Count(id => Rows.GetValueOrDefault(id)?.Owned == false &&
            fresh.GetValueOrDefault(id)?.Owned == true);
        Rows = fresh;
        Collected = now;
        if (ShareCollections) shared = SharedData.Collections(shared, Rows.Values);
        Rebuild();
        if (gained > 0) Alert($"Wishlist progress  ·  {gained} newly collected");
    }

    private void Advance(long now)
    {
        var clock = Environment.TickCount64;
        if (scan == null || clock < nextAdvance) return;
        nextAdvance = clock + 16;
        var started = Stopwatch.GetTimestamp();
        try
        {
            for (var n = 0; n < 64 && Stopwatch.GetElapsedTime(started).TotalMilliseconds < 0.85; n++)
            {
                if (!scan.MoveNext())
                {
                    CommitRows(staged, now);
                    staged = [];
                    scan.Dispose();
                    scan = null;
                    nextScan = now + 120;
                    break;
                }
                if (scan.Current is { } entry && !string.IsNullOrWhiteSpace(entry.Name)) staged[entry.Key] = entry;
            }
        }
        catch (Exception)
        {
            scan?.Dispose();
            scan = null;
            scanNotice = "Refresh unavailable. Last good readings retained.";
            nextScan = now + 120;
        }
    }

    private void Rebuild()
    {
        results = null;
        plannedAt = Now;
        var peer = Peer;
        var local = Selected;
        var ready = local == null || local.Mode == Availability.Available &&
            local.Fresh(plannedAt) && local.Received?.Mode == Availability.Available;
        board = new(Profile, ready ? status : null, Rows.Values, plannedAt, peer);
        summary = local != null || !Profile.HubSummary ? "Duo summary is private" :
            peer == null ? "No partner snapshot" :
            !peer.Fresh(plannedAt) ? "Partner snapshot is stale" :
            $"Partner  ·  {peer.State.Presence?.ToString() ?? "Unknown"}\n" +
            (board.Picks.FirstOrDefault() is { } pick ? Planning.Caption(pick.Plan) : "Choose shared activities");
        Interlocked.Exchange(ref summaryExpires, peer != null && peer.Fresh(plannedAt) && Profile.HubSummary
            ? (peer.StatusAt ?? peer.At) + 900 : long.MaxValue);
    }

    private void Changed()
    {
        RefreshLists();
        outgoing = null;
        Rebuild();
        save();
    }

    private void SetStatus(Presence? next)
    {
        statusAt = Now;
        State = State with { Presence = status = next };
        outgoing = null;
        Rebuild();
    }

    internal void Accept(Snapshot snapshot)
    {
        if (!snapshot.CanAccept(Profile, Now)) { note = "Preview expired or superseded."; return; }
        var wasReady = Profile.Partner is { State.Presence: Presence.Ready } p && p.Fresh(Now);
        var previous = new Planning(Profile, status, Rows.Values, Now);
        Profile.Partner = snapshot;
        Profile.SelectedFriend = Guid.Empty;
        incoming = null;
        Changed();
        note = "Partner snapshot saved on this device.";
        if (snapshot.State.Presence == Presence.Ready && !wasReady && snapshot.Fresh(Now))
            Alert("Your partner marked ready in this snapshot.");
        var gained = Profile.Wishes.Count(id => previous.Partner(id) == false && board.Partner(id) == true);
        if (gained > 0) Alert($"Your partner collected {gained} wishlist item(s).");
    }

    private void Alert(string message)
    {
        if (Profile.Alerts)
            notifications?.AddNotification(new Notification { Title = "Sentinel Duo", Content = message });
    }
}
