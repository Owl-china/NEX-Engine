#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using Nex.Core;

namespace Nex.Tests;

internal static partial class FrontierAiTrials
{
    private static Unit SpawnFree(GameWorld w,string name,int owner,int tx,int ty)
    {
        for(int r=0;r<=8;r++)
        for(int j=-r;j<=r;j++)
        for(int i=-r;i<=r;i++)
        {
            if(Math.Max(Math.Abs(i),Math.Abs(j))!=r)continue;
            int px=tx+i,py=ty+j;
            if(w.IsPassable(px,py) && !w.HasUnitAt(px,py))
                return w.Spawn(name,owner,px+.5f,py+.5f,2);
        }
        throw new InvalidOperationException("No free cell for "+name);
    }

    // P1 全程由世界内的电脑指挥。试验只调整初始兵力、战损或 P0 方的威胁。
    private static int Squads(GameWorld w,SkirmishAi ai,(int X,int Y)[] home,int hz,int seconds,
        TestRunner t,string scenario)
    {
        if(scenario is "standoff" or "cover")return SquadWeapons(w,ai,home,hz,seconds,t,scenario=="standoff");
        bool escort=scenario=="escort", regroup=scenario=="regroup", red=ai.Faction==Faction.Soviet;
        var (x,y)=home[1];
        var (a,b)=home[0];
        int tick=0;
        void Log(string what,string detail)=>Console.WriteLine($"t={(float)tick/hz:F2} p=1 {what} {detail}");
        var tank=red?"htnk":"gtnk";
        var yard=Put(w,red?"nacnst":"gacnst",1,x-2,y-2);
        Put(w,red?"gacnst":"nacnst",0,a-2,b-2);
        Unit Spawn(string name,int owner,int tx,int ty)=>SpawnFree(w,name,owner,tx,ty);
        Unit? miner=null,raider=null;
        if(escort)
        {
            // 远离所有基地设施，在可供双方坦克直接通行的矿区附近布置伏击。
            (int X,int Y) Mine()
            {
                for(int dx=26;dx>=-26;dx--)
                for(int dy=-26;dy<=26;dy++)
                {
                    int d=dx*dx+dy*dy;
                    if(d<25*25 || d>27*27 || dx<0)continue;
                    // 可行驶的斜坡也可以作战，不要求整块区域能铺设同一栋建筑的地基。
                    bool open=true;
                    for(int px=x+dx-5;open && px<=x+dx+6;px++)
                    for(int py=y+dy-3;py<=y+dy+3;py++)
                        if(!w.IsPassable(px,py) || w.TerrainAt(px,py)!=TerrainType.Clear ||
                            !w.CanStep(px,py,px+1,py) || !w.CanStep(px,py,px,py+1))
                        { open=false; break; }
                    if(open)return (x+dx,y+dy);
                }
                throw new InvalidOperationException("No isolated mine near the base.");
            }
            var (mx,my)=Mine();
            w.AddOreField(mx,my,0,200);
            miner=Spawn(ProductCatalog.HarvesterType,1,mx,my);
            for(int dy=-3;dy<=3;dy+=2)Spawn(tank,1,mx-4,my+dy);
            raider=Spawn(red?"gtnk":"htnk",0,mx+5,my);
            w.OrderAttack([raider],miner);
            t.Check(raider.Target==miner,"敌方坦克实际锁定野外矿车");
            Log("AMBUSH",$"miner=#{miner.Id}@{mx},{my} raider=#{raider.Id} home={yard.CenterX},{yard.CenterY}");
        }
        else
        {
            Put(w,red?"power":"napowr",0,a+2,b-2);
            Put(w,red?"refinery":"narefn",0,a-4,b+2);
            // 让六人攻城编制有可识别的目标，不硬指定电脑的战术选择。
            if(regroup)Put(w,red?"gapill":"nalasr",0,a-5,b-4);
            w.AddOreField(a+6,b+5,0,200);
            Spawn(ProductCatalog.HarvesterType,0,a+6,b+5);
            string[] row=[tank,tank,red?"cons":"gi",red?"htk":"fv",red?"flakt":"ggi",red?"v3":"prism"];
            for(int j=0;j<3;j++)
            for(int i=0;i<row.Length;i++)Spawn(row[i],1,x-4-j*2,y-4+i*2);
            Log("FORCE",$"3 x [{string.Join(',',row)}]");
        }

        int first=-1,oldLeader=-1,guard=-1;
        int marched=-1;
        bool damaged=false,returned=false,reformOrder=false,remarched=false,leaderBack=false;
        float beforeReturn=0;
        int[] original=[];
        bool exclusive=true,legal=true,promoted=false,fillOrder=false,filled=false,mixed=false;
        bool coordinated=false,hit=false,guardLocked=false,released=false;
        var previous=new List<(Shell Shot,Unit Gun,IDamageable Target,float Hp,int Squad)>();
        var phases=new Dictionary<int,string>();
        ai.Trace=(kind,msg)=>
        {
            if(kind=="SquadFill" && first>=0 && msg.Contains($"id={first} "))fillOrder=true;
            if(kind=="SquadReform" && first>=0 && msg.Contains($"id={first} "))reformOrder=true;
            if(kind.StartsWith("Squad") || kind is "Focus" or "Defend" or "Wave")Log("AI."+kind,msg);
        };
        for(tick=1;tick<=seconds*hz;tick++)
        {
            w.Update(1f/hz);
            var squads=ai.Squads.ToArray();
            var assigned=new Dictionary<int,int>();
            foreach(var squad in squads)
            {
                if(!phases.TryGetValue(squad.Id,out var last) || last!=squad.Phase)
                {
                    Log("SQUAD",$"id={squad.Id} {squad.Role} {squad.Phase} leader={squad.Leader} members={string.Join(',',squad.Members)}");
                    phases[squad.Id]=squad.Phase;
                }
                foreach(int id in squad.Members)
                {
                    exclusive&=assigned.TryAdd(id,squad.Id);
                    if(w.GetUnit(id) is {} u)
                        legal&=u.Owner==1 && u.Type!=ProductCatalog.HarvesterType && u.Type is not ("amcv" or "smcv");
                }
                var live=squad.Members.Select(w.GetUnit).OfType<Unit>().Where(u=>!u.IsDead).ToArray();
                if(live.GroupBy(u=>u.Target).Any(g=>g.Key is {Owner:0} && g.Count()>=2))coordinated=true;
                if(escort)
                {
                    if(squad.Role!="Guard")continue;
                    if(guard<0 && live.Length>=2 && squad.Target==raider)guard=squad.Id;
                    if(guard==squad.Id && live.Any(u=>u.Target==raider))guardLocked=true;
                    continue;
                }
                if(squad.Role=="Guard")continue;
                mixed|=live.Select(u=>u.Type).Distinct().Count()>=2;
                if(first<0 && live.Length>=(regroup?6:3) && live.FirstOrDefault(u=>u.Id==squad.Leader) is {} leader)
                {
                    (first,oldLeader,original)=(squad.Id,squad.Leader,squad.Members.ToArray());
                    marched=tick;
                    if(!regroup)
                    {
                        leader.TakeDamage(leader.MaxHp*2);
                        t.Check(leader.IsDead,"首支作战队队长确实阵亡");
                        Log("LOSS",$"id={first} leader={oldLeader}");
                    }
                }
                if(squad.Id!=first)continue;
                if(regroup)
                {
                    if(!damaged && tick>=marched+7*hz && w.GetUnit(oldLeader) is {} commander)
                    {
                        beforeReturn=commander.ContactDistance(yard);
                        foreach(var u in live.Where(u=>u.Id!=oldLeader).Skip(1))u.TakeDamage(u.MaxHp*2);
                        damaged=live.Count(u=>!u.IsDead)==2;
                        Log("LOSS",$"id={first} surviving={live.Count(u=>!u.IsDead)}/{original.Length} baseDistance={beforeReturn:F1}");
                    }
                    if(damaged && squad.Phase=="Regroup")returned=true;
                    if(returned && reformOrder && !remarched && squad.Phase is "Rally" or "Engage" &&
                        squad.Leader==oldLeader && w.GetUnit(oldLeader) is {} survivor)
                    {
                        float after=survivor.ContactDistance(yard);
                        leaderBack=after<=12 && beforeReturn-after>=2;
                        Log("RETURN",$"id={first} leader={oldLeader} baseDistance={beforeReturn:F1}->{after:F1}");
                    }
                    if(returned && reformOrder && squad.Phase is "Rally" or "Engage" &&
                        live.Any(u=>u.State==UnitState.Moving || u.Target is {Owner:0}))remarched=true;
                }
                else if(squad.Members.Contains(oldLeader))continue;
                else if(!promoted && live.Any(u=>u.Id==squad.Leader))
                {
                    promoted=true;
                    Log("SUCCESSOR",$"id={first} leader={oldLeader}->{squad.Leader}");
                }
                if(!filled && fillOrder && live.Any(u=>!original.Contains(u.Id)))
                {
                    filled=true;
                    Log("REPLACEMENT",$"id={first} members={string.Join(',',squad.Members)}");
                }
            }
            // 投射物消失、目标未变和真实扣血要发生在同一模拟步。排除非队员发射的炮弹。
            foreach(var (shot,gun,target,hp,id) in previous)
            {
                if(hit || w.Shells.Contains(shot) || shot.Target!=target || target.Owner!=0 || target.Hp>=hp)continue;
                if(escort && (id!=guard || target!=raider))continue;
                hit=true;
                Log("SQUAD_HIT",$"id={id} {gun.Type}#{gun.Id} -> {target.Type}#{target.Id} hp={hp:F1}->{target.Hp:F1}");
            }
            previous.Clear();
            foreach(var shot in w.Shells)
                if((shot.Originator??shot.Shooter) is Unit {Owner:1} gun && assigned.TryGetValue(gun.Id,out int id)
                    && shot.Damage>0 && shot.Target is {Owner:0,IsDead:false} target)
                    previous.Add((shot,gun,target,target.Hp,id));
            if(escort && guard>=0 && raider!.IsDead && squads.All(s=>s.Id!=guard))
            {
                released=true;
                Log("RELEASE",$"id={guard} minerHp={miner!.Hp:F1}");
                break;
            }
            if(w.Outcome!=SkirmishOutcome.Ongoing)break;
        }
        t.Check(exclusive,"每个单位同时至多归属一支小队");
        t.Check(legal,"小队不吸纳对手、矿车或基地车");
        t.Check(coordinated,"同队至少两人同时锁定同一敌方目标");
        t.Check(hit,"小队成员实际命中并造成伤害");
        if(escort)
        {
            t.Check(guard>=0 && guardLocked,"护卫小队实际接战来袭坦克");
            t.Check(raider!.IsDead && !miner!.IsDead,"消灭袭击者并保住矿车");
            t.Check(released,"威胁解除后释放护卫小队");
        }
        else
        {
            t.Check(first>=0 && mixed,"自主组建混合兵种作战小队");
            if(regroup)
            {
                t.Check(damaged && returned,"小队损失至两人后撤回重组");
                t.Check(leaderBack,"原队长实际回到基地周边后才重新出击");
                t.Check(remarched,"重组后同编号小队重新进军或接战");
            }
            else t.Check(promoted,"原队长阵亡后在同一队号内接替");
            t.Check(filled,"原小队下达补员命令并纳入原编制外的新成员");
        }
        return t.Report();
    }

    // 先等小队进入接敌阶段。只给已锁定地面目标的成员制造近距威胁，
    // 避免把闲置单位的自动索敌误判为小队下达的战术命令。
    private static int SquadWeapons(GameWorld w,SkirmishAi ai,(int X,int Y)[] home,int hz,int seconds,
        TestRunner t,bool standoff)
    {
        bool red=ai.Faction==Faction.Soviet;
        if(standoff && !red)throw new ArgumentException("Use --case standoff --enemy soviet.");
        var (x,y)=home[1];
        var (a,b)=home[0];
        Put(w,red?"nacnst":"gacnst",1,x-2,y-2);
        var enemy=Put(w,red?"gacnst":"nacnst",0,a-2,b-2);
        string aa=red?"htk":"fv",special=standoff?"v3":aa;
        for(int i=0;i<8;i++)
        {
            string type=standoff?(i==0?"v3":aa):i<4?(red?"htnk":"gtnk"):aa;
            SpawnFree(w,type,1,x-4-(i/4)*2,y-3+(i%4)*2);
        }
        int tick=0,team=-1;
        void Log(string what,string detail)=>Console.WriteLine($"t={(float)tick/hz:F2} p=1 {what} {detail}");
        IDamageable? threat=null;
        var ordered=new HashSet<int>();
        var previous=new List<(Shell Shot,Unit Gun,float Hp)>();
        bool locked=false,hit=false;
        ai.Trace=(kind,msg)=>
        {
            if(kind.StartsWith("Squad") || kind is "Wave" or "Focus")Log("AI."+kind,msg);
            if(threat==null || kind!=(standoff?"SquadRange":"SquadCover"))return;
            if(!standoff && (!msg.Contains($"id={team} ") || !msg.EndsWith($"target={threat.Id}")))return;
            foreach(var gun in w.Units)
                if(gun.Owner==1 && gun.Type==special && msg.Contains($"gun={gun.Id} "))ordered.Add(gun.Id);
        };
        for(tick=1;tick<=seconds*hz;tick++)
        {
            w.Update(1f/hz);
            if(w.Outcome!=SkirmishOutcome.Ongoing)break;
            var squad=ai.Squads.FirstOrDefault(s=>s.Id==team ||
                (team<0 && s.Phase=="Engage" && s.Target==enemy && (s.Role=="Siege")==standoff));
            if(squad.Members==null)continue;
            var members=squad.Members.Select(w.GetUnit).OfType<Unit>().Where(u=>u.Type==special && !u.IsDead).ToArray();
            if(threat==null)
            {
                if(members.FirstOrDefault(u=>u.Target==enemy) is not {} gun)continue;
                team=squad.Id;
                if(standoff)
                {
                    // 在发射车旁放一座仅能对空的防御塔，并摧毁原目标，诱发自然转火。
                    for(int i=-3;i<=3 && threat==null;i++)
                    for(int j=-3;j<=3 && threat==null;j++)
                    {
                        if(i*i+j*j is <4 or >9)continue;
                        int px=(int)gun.X+i,py=(int)gun.Y+j;
                        if(w.CanPlace(px,py,1,1) && !w.HasUnitAt(px,py))threat=Put(w,"nasam",0,px,py);
                    }
                    if(threat==null)continue;
                    t.Check(gun.ContactDistance(threat)<gun.MinimumAgainst(threat),"防御塔确实位于 V3 最小射程以内");
                    enemy.TakeDamage(enemy.MaxHp*2);
                }
                else
                {
                    var aircraft=w.Spawn(red?"shad":"zep",0,gun.X-3,gun.Y+2,2);
                    aircraft.TakeOff();
                    threat=aircraft;
                }
                Log("THREAT",$"id={team} gun={special}#{gun.Id} target={threat.Type}#{threat.Id} distance={gun.ContactDistance(threat):F1}");
                continue;
            }
            foreach(var (shot,gun,hp) in previous)
            {
                if(w.Shells.Contains(shot) || shot.Target!=threat || threat.Hp>=hp)continue;
                Log("SQUAD_HIT",$"id={team} {gun.Type}#{gun.Id} -> {threat.Type}#{threat.Id} hp={hp:F1}->{threat.Hp:F1}");
                hit=true;
                break;
            }
            if(hit || threat.IsDead)break;
            previous.Clear();
            foreach(var gun in members)
            {
                if(!ordered.Contains(gun.Id) || gun.Target!=threat || gun.ContactDistance(threat)<gun.MinimumAgainst(threat))continue;
                if(!locked)Log("LOCK",$"id={team} gun={gun.Id} distance={gun.ContactDistance(threat):F1}");
                locked=true;
                foreach(var shot in w.Shells)
                    if((shot.Originator??shot.Shooter)==gun && shot.Target==threat && shot.Damage>0)
                        previous.Add((shot,gun,threat.Hp));
            }
        }
        t.Check(threat!=null,"小队已集结接战，按队员实际位置引入威胁");
        t.Check(ordered.Count>0,standoff?"V3 收到脱离射程盲区的命令":"防空队员收到对空掩护命令");
        t.Check(locked,standoff?"V3 拉开距离后重新锁定防御塔":"同队防空车从地面目标切换至敌机");
        t.Check(hit,standoff?"后撤的 V3 真正命中防御塔":"执行掩护的防空车实际击伤敌机");
        return t.Report();
    }
}
#endif
