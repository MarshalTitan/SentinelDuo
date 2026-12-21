namespace SentinelDuo;

// Game APIs, settings and rendering stay on the framework thread. Work items only hold
// immutable, explicitly selected values. Coalesce rapid updates and discard stale work.
internal sealed class PeerChannel
{
    private readonly LiveLink link;
    private readonly string purpose;
    private readonly Guid id;
    private readonly object gate = new();
    private SharedData? sent;
    private Task<Receipt?>? reading;
    private bool stopped, worker;
    private int revision;
    private static readonly byte[] Empty = SharedData.Paused.Encode();

    public string Status => link.Status;
    public bool Online => link.Online;
    public bool Failed => link.Failed;
    public bool Revoked => link.Revoked;
    internal sealed record Receipt(SharedData Data, Snapshot View, string Sealed, long Revision = 0);
    internal bool IsCurrent(long stamp) => link.IsCurrent(stamp);

    internal PeerChannel(LiveLink link, string character, Guid id)
    {
        this.link = link;
        this.id = id;
        purpose = Purpose(character, id);
    }

    private static string Purpose(string character, Guid id) => $"received/{character}/{id:N}";

    internal static Task<Receipt?> Restore(string character, Guid id, string cache, long time) =>
        Task.Run(() => SharedData.Parse(LiveVault.Unprotect(Purpose(character, id), cache), id, time)
            is { } parsed ? new Receipt(parsed.Data, parsed.View, cache) : null);

    internal Receipt? Read(long now)
    {
        if (reading is { IsCompleted: false }) return null;
        var result = reading is { IsCompletedSuccessfully: true } ? reading.Result : null;
        reading = null;
        if (link.Take(out var stamp) is { } payload)
            reading = Task.Run(() =>
            {
                if (SharedData.Parse(payload, id, now) is not { } parsed) return null;
                return new Receipt(parsed.Data, parsed.View, LiveVault.Protect(purpose, payload) ?? "", stamp);
            });
        return result;
    }

    internal void Withdraw() => Send(SharedData.Paused);

    internal void Send(SharedData allowed)
    {
        lock (gate)
        {
            if (stopped || Equals(sent, allowed)) return;
            bool lostProvider = (sent?.Live?.Workflow != null && allowed.Live?.Workflow == null) ||
                (sent?.Live?.Estimate != null && allowed.Live?.Estimate == null) ||
                (sent?.Live?.Achievement?.Current != null && allowed.Live?.Achievement?.Current == null) ||
                (sent?.AtlasAt != null && allowed.AtlasAt == null) ||
                (sent?.Goals != null && allowed.Goals == null) ||
                (sent?.Resets != null && allowed.Resets == null);
            revision++;
            sent = allowed;
            // Clear the old replacement immediately, including the one retained for reconnect.
            if (lostProvider || allowed.Mode == Availability.Unavailable) link.Publish(Empty);
            if (worker || allowed.Mode == Availability.Unavailable) return;
            worker = true;
        }
        _ = Task.Run(EncodeLatest);
    }

    private void EncodeLatest()
    {
        while (true)
        {
            int ticket;
            SharedData? value;
            lock (gate)
            {
                if (stopped) return;
                value = sent;
                ticket = revision;
            }
            byte[] bytes;
            try { bytes = value?.Encode() ?? Empty; }
            catch (Exception) { bytes = Empty; }
            lock (gate)
            {
                if (stopped) return;
                if (ticket != revision) continue;
                link.Publish(bytes);
                worker = false;
                return;
            }
        }
    }

    internal void Close(bool revoke)
    {
        lock (gate)
        {
            if (stopped) return;
            stopped = true;
            sent = null;
        }
        if (revoke) link.Revoke();
        else link.Dispose();
    }
}
