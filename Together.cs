namespace SentinelDuo;

// Each grant is scoped to one friend and defaults to off. Only typed, bounded facts cross the relay.
public enum TeamGrant { Time, Invitations, Ready, Checklist, Mounts, Roadmap, Collection, Fishing, Daily, Weekly,
    History, Best, Farm, Hub, Scheduler, Milestones }
public sealed record TeamRun(int Activity, long At, int Seconds);
public sealed class TeamSettings
{
    public HashSet<TeamGrant> Grants { get; set; } = [];
    public bool Notify { get; set; }
    public int Minutes { get; set; } = 60;
    public List<TeamRun> Sessions { get; set; } = [];
    internal long ReadyUntil, Answer, LastProposal, Started;
    internal int StartedActivity;
    public int Done { get; set; }
    public long DailyUntil { get; set; }
    public long WeeklyUntil { get; set; }
    internal void Roll(long now)
    {
        Done &= TogetherRules.Checks | (1<<10) | (1<<11);
        if(now>=DailyUntil || DailyUntil>now+86400)Done&=~(1<<10);
        if(now>=WeeklyUntil || WeeklyUntil>now+7*86400)Done&=~(1<<11);
    }
    internal void Tick(int id,long now)
    {
        if(id is <1 or >11)return;
        Roll(now);
        Done^=1<<id;
        // Unix epoch starts on a Thursday. The first Tuesday boundary was five days later.
        if(id==10)DailyUntil=now-(now-15*3600)%86400+86400;
        if(id==11)WeeklyUntil=now-(now-5*86400-8*3600)%(7*86400)+7*86400;
    }
    internal bool Accepted, Together;
    internal Proposal? Offer;
    internal long? Ready(long now) => ReadyUntil > now ? ReadyUntil : null;
    internal void Reset()
    {
        ReadyUntil = Answer = LastProposal = Started = 0;
        Accepted = Together = false;
        StartedActivity = 0;
        Offer = null;
    }

    internal void Finish(int activity, long now)
    {
        if (Started <= 0 || StartedActivity != activity || now - Started is < 1 or > 86400) return;
        Sessions.Insert(0, new(activity, now, (int)(now - Started)));
        if (Sessions.Count > 80) Sessions.RemoveRange(80, Sessions.Count - 80);
        Started = StartedActivity = 0;
        Done |= 1 << activity;
    }

    internal TeamPacket? Share(Friend friend, long now, int[]? wishes, FarmFact? farm)
    {
        if (!friend.Sending || Grants.Count == 0 || now <= 0) return null;
        Roll(now);
        bool Yes(TeamGrant g) => Grants.Contains(g);
        bool invite = Yes(TeamGrant.Invitations);
        var checklist = Done & TogetherRules.Checks;
        int? bits = Yes(TeamGrant.Checklist) ? checklist : null;
        int[]? selected = null;
        if (wishes != null && Grants.Overlaps([TeamGrant.Mounts, TeamGrant.Roadmap, TeamGrant.Collection, TeamGrant.Fishing]))
            selected = wishes.Where(x => Entry.Valid(x) && Yes(TogetherRules.Kind(x))).Distinct().Take(48).ToArray();
        var valid = Sessions.Where(s=>s != null && TogetherRules.CheckRun(s,now)).Take(80);
        return new(now, Yes(TeamGrant.Time) ? Math.Clamp(Minutes, 5, 720) : null,
            invite ? true : null, invite && Offer?.Fresh(now)==true ? Offer : null,
            invite && Answer>0 && now-Answer is >= -30 and <= 900 ? new(Answer,Accepted) : null,
            Yes(TeamGrant.Ready) ? Ready(now) : null, bits, selected,
            Yes(TeamGrant.Daily) ? (Done & (1<<10))!=0 : null,
            Yes(TeamGrant.Weekly) ? (Done & (1<<11))!=0 : null,
            Yes(TeamGrant.History) ? valid.Where(s=>s.Activity<10).Take(12).ToArray() : null,
            Yes(TeamGrant.Best) ? valid.Where(s=>s.Activity<10).GroupBy(x=>x.Activity)
                .Select(g=>new RecordTime(g.Key,g.Min(x=>x.Seconds))).ToArray() : null,
            Yes(TeamGrant.Farm) && farm?.Valid==true ? farm : null,
            Yes(TeamGrant.Hub)?true:null, Yes(TeamGrant.Scheduler)?true:null,
            Yes(TeamGrant.Milestones)?valid.Where(x=>x.Activity<10).Aggregate(0,(m,x)=>m|1<<x.Activity):null);
    }
}

internal sealed record FarmFact(uint Duty, int Clears, int? Token, int? Held, int? Goal, uint? Mount)
{
    internal bool Valid => Duty is >0 and <=100000 && Clears is >=0 and <=1000000 &&
        Token is not (<1 or >1000000) && Held is not (<0 or >1000000) &&
        Goal is not (<1 or >1000000) && Mount is not (<1 or >100000) && (Held==null && Goal==null || Token!=null);
}

internal sealed record Proposal(int Activity,long At)
{
    internal bool Fresh(long now) => Activity is >=1 and <=9 && At>0 && now-At is >=-30 and <=900;
}
internal sealed record Response(long At,bool Accepted);
internal sealed record RecordTime(int Activity,int Seconds);
internal sealed record TeamPacket(long At, int? Minutes = null, bool? Invites = null, Proposal? Invite = null,
    Response? Reply = null, long? ReadyUntil = null, int? Checklist = null, int[]? Objectives = null,
    bool? Daily = null, bool? Weekly = null, TeamRun[]? Sessions = null, RecordTime[]? Best = null,
    FarmFact? Farm = null, bool? Hub = null, bool? Scheduler = null, int? Milestones = null)
{
    internal bool Valid(long now) => At>0 && At<=now+60 && Minutes is not (<5 or >720) &&
        Invites!=false && Hub!=false && Scheduler!=false &&
        (Invite==null || Invites==true && Invite.Fresh(At)) &&
        (Reply==null || Invites==true && Reply.At>0 && At-Reply.At is >=-30 and <=900) &&
        (ReadyUntil==null || ReadyUntil>=At && ReadyUntil<=At+900) &&
        ((Checklist ?? 0) & ~TogetherRules.Checks)==0 && ((Milestones ?? 0) & ~TogetherRules.Checks)==0 &&
        (Objectives==null || Objectives.Length<=48 && Objectives.All(Entry.Valid) && Objectives.Distinct().Count()==Objectives.Length) &&
        (Sessions==null || Sessions.Length<=12 && Sessions.All(r=>r!=null && r.Activity<10 && TogetherRules.CheckRun(r,At))) &&
        (Best==null || Best.Length<=9 && Best.All(r=>r is {Activity: >=1 and <=9, Seconds: >=1 and <=86400})) &&
        Farm?.Valid != false;
    internal bool Fresh(long now) => now-At is >=-30 and <=30;
}

internal static class TogetherRules
{
    internal const int Checks = 1022;
    internal static bool CheckRun(TeamRun s,long now) => s.Activity is >=1 and <=11 && s.At>0 && s.At<=now+60 &&
        s.Seconds is >=1 and <=86400;
    internal static TeamGrant Kind(int key) => Entry.GroupOf(key) switch
    {
        Group.Mounts=>TeamGrant.Mounts, Group.Achievements=>TeamGrant.Roadmap,
        Group.Fishing or Group.BigFish=>TeamGrant.Fishing, _=>TeamGrant.Collection
    };
    internal static int? Accepted(TeamSettings mine,TeamPacket peer,long now)
    {
        if (!peer.Fresh(now) || !mine.Grants.Contains(TeamGrant.Invitations) || peer.Invites!=true) return null;
        if (mine.Offer is {} sent && sent.Fresh(now) && peer.Reply is { Accepted:true } reply &&
            reply.At==sent.At) return sent.Activity;
        if (peer.Invite is {} got && got.Fresh(now) && got.At==mine.Answer && mine.Accepted) return got.Activity;
        return null;
    }

    internal static int Estimate(TeamSettings mine,int id)
    {
        var observed=mine.Sessions.Where(s=>s.Activity==id && s.Seconds is >0 and <=86400)
            .Take(8).Select(s=>s.Seconds).Order().ToArray();
        return observed.Length>0 ? (int)Math.Ceiling((observed[(observed.Length-1)/2]+observed[observed.Length/2])/120d) :
            (Plan)id switch { Plan.Trials=>15, Plan.Maps=>30, Plan.Deep=>45, Plan.Variant=>25, _=>20 };
    }
    internal static long? NextWindow(uint fish,long now)
    {
        if (!Routes.Targets.Any(r=>r.Id==fish)) return null;
        if (Routes.Open(fish,now)) return now;
        for (long t=(now/175+1)*175;t<=now+7*86400;t+=175)
            if (Routes.Open(fish,t)) return t;
        return null;
    }
}
