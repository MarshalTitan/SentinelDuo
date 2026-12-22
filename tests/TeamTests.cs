namespace SentinelDuo;

internal static class TeamTests
{
    internal static void Run(Action<bool,string> check)
    {
        const long now=1800000000;
        var ticks=new TeamSettings();
        long tue=new DateTimeOffset(2026,12,22,8,0,0,TimeSpan.Zero).ToUnixTimeSeconds();
        ticks.Tick(1,tue-1);ticks.Tick(10,tue-1);ticks.Tick(11,tue-1);
        ticks.Reset();
        ticks=System.Text.Json.JsonSerializer.Deserialize<TeamSettings>(System.Text.Json.JsonSerializer.Serialize(ticks))!;
        check(ticks.Done==3074,"Checks persist without transient requests");
        ticks.Roll(tue);check(ticks.Done==1026,"Weekly boundary at Tuesday 08 UTC");
        ticks.Roll(tue+7*3600);check(ticks.Done==2,"Daily boundary at 15 UTC");
        var f=new Friend();
        var mine=f.Planner;
        int key=Entry.KeyFor(Group.Mounts,31);
        int goal=Entry.KeyFor(Group.Achievements,18);
        var src=new SharedData(Availability.Available,Wishes:[key]);
        FarmFact farm=new(122,7,100,13,50,31);
        TeamPacket? Send()=>src.For(f,now:now,farm:farm,roadmap:[goal]).Team;
        check(Send()==null,"Planner off by default");
        foreach(var grant in Enum.GetValues<TeamGrant>())
        {
            mine.Grants=[grant];
            var data=Send()!;
            check(data.Valid(now) && data.Fresh(now) && !data.Fresh(now+31),"Time boundary "+grant);
            check((data.Farm!=null)==(grant==TeamGrant.Farm) &&
                (data.Objectives?.Contains(key)==true)==(grant==TeamGrant.Mounts) &&
                (data.Objectives?.Contains(goal)==true)==(grant==TeamGrant.Roadmap) &&
                (data.Checklist!=null)==(grant==TeamGrant.Checklist) && (data.Daily!=null)==(grant==TeamGrant.Daily) &&
                (data.Weekly!=null)==(grant==TeamGrant.Weekly) && (data.Scheduler!=null)==(grant==TeamGrant.Scheduler) &&
                (data.Hub!=null)==(grant==TeamGrant.Hub),"Independent fields "+grant);
        }
        mine.Grants=[..Enum.GetValues<TeamGrant>()];
        mine.StartedActivity=1; mine.Started=now-360; mine.Finish(1,now);
        check(TogetherRules.Estimate(mine,1)==6 && mine.Done==2,"Complete one activity");
        mine.Offer=new(1,now);
        var msg=src.For(f,now:now,farm:farm,roadmap:[goal]);
        var wire=SharedData.Parse(msg.Encode(),f.Id,now)!.Value.Data.Team!;
        check(wire.Best is [{Seconds:360}] && wire.Invite?.Activity==1,"Approved timer and invitation round trip");
        check(TogetherRules.Accepted(mine,wire,now)==null,"Invitation is not acceptance");
        var reply=wire with {Invite=null, Reply=new(now,true)};
        check(TogetherRules.Accepted(mine,reply,now)==1 && TogetherRules.Accepted(mine,reply,now+31)==null,
            "Accepted proposal expires with peer freshness");
        check(TogetherRules.Accepted(mine,reply with {Reply=new(now,false)},now)==null,"An explicit decline is final");
        check(TogetherRules.Accepted(mine,reply with {Reply=new(now-1,true)},now)==null,"Stale reply is ignored");
        check(!(reply with {Checklist=-1}).Valid(now) && !(reply with {Objectives=[key,key]}).Valid(now)
            && !(reply with {Farm=farm with {Duty=0}}).Valid(now),"Reject malformed data");
        f.Mode=Availability.Unavailable;
        check(Send()==null,"Withdraw entire board");
        f.Close(true);
        check(f.Planner.Grants.Count==0 && f.Planner.Sessions.Count==0,"Disconnect erases board");
    }
}
