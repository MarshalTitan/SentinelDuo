using System.Text.Json;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Interface.ImGuiNotification;
using SentinelCore.UI;
using SentinelCore.Ipc;
using static SentinelCore.UI.Obsidian;
using Canvas = SentinelCore.UI.ObsidianCanvas;
using Icon = SentinelCore.UI.ObsidianIcon;

namespace SentinelDuo;

internal sealed partial class Feature
{
    private bool plannerOpen, masked;
    private FarmFact? farm;
    private int[]? roadmap;
    private PlanningPort? planning;
    private ICallGateProvider<string>? forScheduler,forFarms;
    private readonly Dictionary<uint,long?> windows = new();
    private long windowsAt;
    private bool Safe => framework?.IsInFrameworkUpdateThread==true && game?.Available==true &&
        connected && !suspended && !loading && character!=0 && player?.ContentId==character &&
        ipc!=null && !PlanningPort.Private(ipc);

    private TeamPacket? Latest(Friend f) =>
        !masked && f.Sending && f.Fresh(Now) && f.Channel?.IsCurrent(f.LiveRevision)==true &&
        f.Received?.Team is {} packet && packet.Fresh(Now) ? packet : null;

    private void ConnectPlan(IDalamudPluginInterface pi)
    {
        try
        {
            planning=new PlanningPort(pi,"SentinelDuo",Offers,
                snapshot:()=>framework?.IsInFrameworkUpdateThread==true ? DisplayBackup.Capture(settings) : "",
                restore:(json,apply)=>{
                    if(framework?.IsInFrameworkUpdateThread!=true || !DisplayBackup.Restore(settings,json,apply))return false;
                    if(apply)SaveFriends();
                    return true;
                });
            forScheduler=pi.GetIpcProvider<string>("Sentinel.SentinelDuo.Plan.v1");
            forScheduler.RegisterFunc(CalendarPlan);
            forFarms=pi.GetIpcProvider<string>("Sentinel.SentinelDuo.PartnerFarm.v1");
            forFarms.RegisterFunc(()=> Safe && Selected is {} f && f.Planner.Grants.Contains(TeamGrant.Farm) &&
                Latest(f)?.Farm is {} other ? JsonSerializer.Serialize(other) : "");
        }
        catch { /* Optional local views. */ }
    }
    private void DisconnectPlan()
    {
        try { planning?.Dispose(); } catch { }
        try { forScheduler?.UnregisterFunc(); } catch { }
        try { forFarms?.UnregisterFunc(); } catch { }
    }
    private string CalendarPlan()
    {
        if (!Safe || Selected is not {} f || !f.Planner.Grants.Contains(TeamGrant.Scheduler) ||
            Latest(f) is not { Scheduler:true } packet || TogetherRules.Accepted(f.Planner,packet,Now) is not {} id) return "";
        int minutes=TogetherRules.Estimate(f.Planner,id);
        if (minutes>Math.Min(f.Planner.Minutes,packet.Minutes??720)) return "";
        return JsonSerializer.Serialize(new {Minutes=minutes,Ready=f.Planner.Grants.Contains(TeamGrant.Ready) &&
            f.Planner.Ready(Now)!=null && packet.ReadyUntil>Now, Activity=Planning.Caption((Plan)id),Accepted=true});
    }
    private IEnumerable<ActivityOffer> Offers()
    {
        if (!Safe || Selected is not {} f || !f.LiveSummary(Now) || f.Mode!=Availability.Available ||
            f.Received?.Mode!=Availability.Available || !f.Planner.Grants.Contains(TeamGrant.Hub) ||
            Latest(f) is not {Hub:true} peer) return [];
        if (TogetherRules.Accepted(f.Planner,peer,Now) is {} agreed)
        {
            int minutes=TogetherRules.Estimate(f.Planner,agreed);
            if (minutes<=Math.Min(f.Planner.Minutes,peer.Minutes??720))
                return [new("Duo",Planning.Caption((Plan)agreed),"Both players accepted this activity","Shared session",minutes,70,70)];
        }
        return board.Picks.Where(x=>x.Plan!=0 && board.Common.Contains(x.Plan))
            .Select(x=>new ActivityOffer("Duo",Planning.Caption(x.Plan),"Available partner with shared interests",
                "Work toward a shared objective",TogetherRules.Estimate(f.Planner,(int)x.Plan),20,55))
            .Where(x=>x.Minutes<=Math.Min(f.Planner.Minutes,peer.Minutes??720)).Take(4).ToArray();
    }
    private void ReadFarm()
    {
        farm=null;
        roadmap=null;
        if (masked) return;
        bool Wants(TeamGrant g)=>Profile.Friends.Exists(f=>f.Sending && f.Planner.Grants.Contains(g));
        try
        {
            if (Wants(TeamGrant.Farm) && ReadLocal("Sentinel.SentinelFarms.Progress.v1") is { Length: >0 and <=512 } info &&
                JsonSerializer.Deserialize<FarmFact>(info) is {Valid:true} value) farm=value;
        } catch {}
        try
        {
            if (Wants(TeamGrant.Roadmap) && ReadLocal("Sentinel.SentinelGoals.Roadmap.v1") is {Length: >0 and <=2048} rows &&
                JsonSerializer.Deserialize<int[]>(rows) is {} ids)
                roadmap=ids.Where(n=>n is >0 and <Entry.Stride).Take(24).Select(n=>Entry.KeyFor(Group.Achievements,(uint)n)).ToArray();
        } catch {}
    }
    private void CheckTogether(Friend f)
    {
        bool both=f.Mode==Availability.Available && f.Received?.Mode==Availability.Available && f.Fresh(Now) && !masked;
        if (f.Planner.Notify && both && !f.Planner.Together)
            try { notifications?.AddNotification(new Notification {Title="Sentinel Duo",Content="You and a friend are both available."}); } catch {}
        f.Planner.Together=both;
    }

    private static readonly string[] GrantLabels = ["Available minutes","Proposals and responses","Ready check",
        "Activity checklist","Mount wishlist","Achievement wishes and Goals roadmap","Other collection wishes",
        "Fishing targets and countdowns","Daily check","Weekly check","12 recent timed activities and dates",
        "Best times by activity","Farms duty, clears, mount and token counts","Suggestions in Hub","Accepted plan to Scheduler",
        "Completed activity milestones"];
    private static readonly int[] Budgets=[15,30,45,60,90,120,180,240,360,480];

    private void TogetherPage(Canvas c)
    {
        Title(c,"Together Planner",160);
        if (c.Button("back","Back",c.Width-130,11,130,44)) plannerOpen=false;
        float y=90;
        void Line(string value,uint? color=null)
        {
            c.Text(value,9,y,18,c.Width-18,color??Silver);
            y+=31;
        }
        void Header(string value)
        {
            y+=14; c.Line(4,y-16,c.Width-4,y-16);
            c.Text(value,9,y+6,23,c.Width-18,Mint,true); y+=50;
        }
        if (Selected is not {} f)
        {
            Line("Select a live friend on Together first.");
            if(c.Button("issue","Report Issue",4,y,220,40) && ipc!=null)PlanningPort.Report(ipc,"SentinelDuo");
            y+=56;
            c.At(0,0,c.Width,y+30).Finish();
            return;
        }
        var mine=f.Planner;
        mine.Roll(Now);
        var other=Latest(f);
        int available=Math.Min(mine.Minutes,other?.Minutes??720);
        bool has(TeamGrant g)=>mine.Grants.Contains(g);
        void Save(){ nextSample=nextCheck=0;SaveFriends(); }
        Line(f.Nickname+"  ·  "+f.Display+"  ·  "+(other==null?"No fresh planner data":"Live planner"),Ink);
        Line("Suggestions only. Each person controls their own game.");
        if (c.Button("budget",$"My time · {mine.Minutes} min",4,y,215,41))
        {
            mine.Minutes=Budgets.FirstOrDefault(m=>m>mine.Minutes,Budgets[0]);
            Save();
        }
        c.Text(other?.Minutes is {} mins?$"Together · up to {available} min":"Friend's time private",236,y+20,18,c.Width-245,Silver);
        y+=62;
        if (has(TeamGrant.Ready))
        {
            if (c.Button("ready",mine.Ready(Now)!=null?"Clear ready":"Ready for 15 min",4,y,215,41))
            {mine.ReadyUntil=mine.Ready(Now)!=null?0:Now+900;Save();}
            LineAt(236,other?.ReadyUntil>Now?"Friend ready":"Ready unconfirmed");
            y+=56;
        }
        void LineAt(float x,string s)=>c.Text(s,x,y+20,18,c.Width-x-6,Silver);
        if (has(TeamGrant.Invitations) && other?.Invites==true)
        {
            if (other.Invite is {} incomingPlan && incomingPlan.Fresh(Now))
            {
                Line("Invitation · "+Planning.Caption((Plan)incomingPlan.Activity),Mint);
                if (mine.Answer==incomingPlan.At) Line(mine.Accepted?"Accepted":"Declined");
                else
                {
                    bool accept=c.Button("accept","Accept",4,y,165,40,color:Mint);
                    if (c.Button("decline","Decline",182,y,165,40) || accept)
                    {mine.Answer=incomingPlan.At;mine.Accepted=accept;if(accept)mine.Offer=null; Save();}
                    y+=60;
                }
            }
            if (mine.Offer is {} sent && sent.Fresh(Now))
            {
                var outcome=other.Reply?.At!=sent.At?"Awaiting reply":other.Reply.Accepted?"Accepted":"Declined";
                Line(Planning.Caption((Plan)sent.Activity)+" · "+outcome);
                if (c.Button("withdraw","Withdraw invitation",4,y,235,40)) {mine.Offer=null;Save();}
                y+=60;
            }
        }
        else Line("Both friends must enable proposals to exchange invitations.");
        Header("Activity checklist");
        Line("Times use recent timers or estimated starter lengths. Click a row to mark done.");
        Line("Daily checks reset at 15:00 UTC. Weekly checks reset Tuesday at 08:00 UTC.");
        var joint=other!=null ? board.Common : new HashSet<Plan>();
        foreach(int id in Enumerable.Range(1,11).OrderByDescending(i=>joint.Contains((Plan)i)))
        {
            int mask=1<<id;
            bool? partner=id switch {10=>other?.Daily,11=>other?.Weekly,_=>other?.Checklist is int bits?(bits&mask)!=0:null};
            int length=TogetherRules.Estimate(mine,id);
            var label=id==10?"Daily tasks":id==11?"Weekly tasks":Planning.Caption((Plan)id);
            var fit=length<=available;
            var done=(mine.Done&mask)!=0;
            if (c.Button("done"+id,(done?"✓  ":"")+label,4,y,c.Width-158,39,color:done?Mint:Ink))
            {mine.Tick(id,Now);Save();}
            if (id<=9 && has(TeamGrant.Invitations) && other?.Invites==true && Now-mine.LastProposal>=10 &&
                c.Button("invite"+id,"Propose",c.Width-142,y,136,39,color:Mint))
            {mine.Offer=new(id,Now);mine.LastProposal=Now;mine.Answer=0; Save();}
            y+=60;
            Line((joint.Contains((Plan)id)?"Both interested · ":"")+$"~{length} min"+(fit?"":" · Over budget")+
                (partner==true?" · Friend done":partner==false?" · Friend pending":""),fit?Silver:Gold);
        }
        if (mine.Started>0)
        {
            if (c.Button("finish","Finish shared timer",4,y,220,40,color:Mint))
            {mine.Finish(mine.StartedActivity,Now);Save();}
            if (c.Button("cancelTimer","Discard",238,y,144,40)) mine.Started=mine.StartedActivity=0;
            y+=62;
        }
        else if (other!=null && TogetherRules.Accepted(mine,other,Now) is int chosen)
        {
            if (c.Button("log","Start timer · "+Planning.Caption((Plan)chosen),4,y,c.Width-8,40,color:Mint))
            {mine.Started=Now;mine.StartedActivity=chosen;}
            y+=62;
        }
        if (c.Button("clear","Clear my checklist",4,y,240,40)) {mine.Done=0;Save();}
        y+=60;
        if (other!=null)
        {
            Header("Shared goals");
            if (windowsAt!=Now/175){windows.Clear();windowsAt=Now/175;}
            var aims=other.Objectives??[];
            foreach (var key in aims)
            {
                var e=Rows.GetValueOrDefault(key);
                string name=e?.Name??$"{Entry.GroupOf(key)} #{key%Entry.Stride}";
                bool together=Profile.Wishes.Contains(key) || roadmap?.Contains(key)==true;
                string extra=together?"Both selected":"Friend selected";
                if (e!=null && e.Owned==false && board.Partner(key)==false) extra+=" · Both missing";
                Line(name+" · "+extra,together?Mint:Silver);
                if (e is {Group: Group.Mounts} && Routes.Trials.TryGetValue(e.Id,out var source)) Line(source);
                if (e is {Group: Group.BigFish or Group.Fishing})
                {
                    if (!windows.TryGetValue(e.Id,out var open)) windows[e.Id]=open=TogetherRules.NextWindow(e.Id,Now);
                    Line(open==null?"No known opening in the next week": open<=Now?"Window open":$"Opens in {TimeSpan.FromSeconds(open.Value-Now):g}");
                }
            }
            if (aims.Length==0) Line("No shared wishlist or roadmap rows.");
            if (other.Farm is {} remote)
            {
                Line($"Friend · Duty {remote.Duty} · {remote.Clears} clears · mount {remote.Mount?.ToString()??"unknown"}");
                if (farm?.Duty==remote.Duty && remote.Token!=null && farm.Token==remote.Token)
                    Line($"Token {farm.Token} · You {farm.Held?.ToString()??"?"} · Friend {remote.Held?.ToString()??"?"}");
            }
            if (other.Milestones is int milestones)
                foreach(int id in Enumerable.Range(1,9).Where(i=>(milestones & 1<<i)!=0 && mine.Sessions.Any(s=>s.Activity==i)))
                    Line("Both logged · "+Planning.Caption((Plan)id),Mint);
            foreach(var best in other.Best??[])
            {
                int personal=mine.Sessions.Where(s=>s.Activity==best.Activity).Select(s=>s.Seconds).DefaultIfEmpty(0).Min();
                Line(Planning.Caption((Plan)best.Activity)+$" · Friend best {best.Seconds}s · Your best "+(personal>0?$"{personal}s":"unknown"));
            }
            foreach(var run in other.Sessions??[]) Line($"Friend · {Time(run.At)} · {Planning.Caption((Plan)run.Activity)} · {run.Seconds}s");
        }
        foreach(var run in mine.Sessions.Take(12)) Line($"You · {Time(run.At)} · {Planning.Caption((Plan)run.Activity)} · {run.Seconds}s");
        Header("Share with "+f.Nickname);
        Line("Update both clients first. Changed permissions withdraw the previous live update.");
        Line("Wishes include selected IDs. Hub also requires mutual live activity permission.");
        foreach(var grant in Enum.GetValues<TeamGrant>())
        {
            bool enabled=has(grant);
            if (Switch(c,"grant"+grant,GrantLabels[(int)grant],y,enabled))
            {
                if (!enabled) mine.Grants.Add(grant);
                else
                {
                    mine.Grants.Remove(grant);
                    if (grant==TeamGrant.Invitations) {mine.Offer=null;mine.Answer=0;}
                    if (grant==TeamGrant.Ready) mine.ReadyUntil=0;
                }
                ApplyPrivacy(f);
            }
            y+=47;
        }
        if (Switch(c,"both","Local alert when both become available",y,mine.Notify)) {mine.Notify=!mine.Notify;Save();}
        y+=48;
        if (c.Button("report","Report Issue",4,y,220,40) && ipc!=null) PlanningPort.Report(ipc,"SentinelDuo");
        c.At(0,0,c.Width,y+66).Finish();
    }
}
