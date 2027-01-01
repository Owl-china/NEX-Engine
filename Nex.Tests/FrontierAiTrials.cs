#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Nex.App;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.Tests;

/// <summary>独立进程运行，避免改动前哨默认布景或污染其他试验的规则。</summary>
internal static partial class FrontierAiTrials
{
    // 对局中的 1 号始终由世界主循环驱动，0 号可选静态守方或另一个电脑。
    public static int Run(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            string Arg(string key,string fallback)
            {
                int index=Array.IndexOf(args,"--"+key);
                if(index<0)return fallback;
                if(index+1==args.Length || args[index+1].StartsWith("--"))
                    throw new ArgumentException("Missing value for --"+key);
                return args[index+1].ToLowerInvariant();
            }
            int Number(string key,int fallback,int min,int max)
            {
                int value=int.Parse(Arg(key,fallback.ToString()));
                return value>=min && value<=max ? value : throw new ArgumentOutOfRangeException(key);
            }
            var enemy=Arg("enemy","allied") switch
            {
                "allied"=>Faction.Allied,"soviet"=>Faction.Soviet,
                _=>throw new ArgumentException("--enemy allied|soviet")
            };
            var difficulty=Arg("difficulty","hard") switch
            {
                "easy"=>AiDifficulty.Easy,"normal" or "medium"=>AiDifficulty.Normal,"hard"=>AiDifficulty.Hard,"nightmare"=>AiDifficulty.Nightmare,
                _=>throw new ArgumentException("--difficulty easy|normal|hard|nightmare")
            };
            string scenario=Arg("case","opening");
            bool recovery=scenario is "yard" or "miners";
            string mode=Arg("ai",recovery?"sandbox":"enemy");
            if(mode is not ("both" or "enemy" or "sandbox"))throw new ArgumentException("--ai both|enemy|sandbox");
            bool both=mode=="both",sandbox=mode=="sandbox";
            bool squadTrial=scenario is "squads" or "escort" or "regroup" or "cover" or "standoff";
            if(!recovery && !squadTrial && scenario is not ("outpost" or "command" or "opening" or "raid" or "blackout" or "special" or "intel" or "coast" or "shield"))throw new ArgumentException("--case outpost|command|opening|raid|blackout|special|intel|coast|shield|yard|miners|squads|escort|regroup|cover|standoff");
            if(scenario=="special" && sandbox)throw new ArgumentException("Special operations need an opposing base.");
            int interval=Number("interval",60,1,86400),eventAt=Number("event",scenario=="yard"?650:180,1,86400);
            int length=squadTrial?150:scenario is "intel" or "coast" or "shield"?20:recovery?eventAt+300:600;
            int seconds=Number("seconds",length,1,86400),hz=Number("hz",15,1,120),credits=Number("credits",10000,0,999999);
            if(recovery && (!sandbox || seconds<=eventAt))throw new ArgumentException("Use --ai sandbox with --seconds greater than --event.");
            var expect=Arg("expect","").Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
            var t=new TestRunner();
            string root=Ra2AssetLibrary.FindGameDirectory()??throw new DirectoryNotFoundException("Set RA2_DIR to assets/YR.");
            using var library=Ra2AssetLibrary.Open(root);
            var cfg=new FrontierRules();
            Ra2Game.LoadRules(library,sections=>cfg=cfg.Apply(sections));
            if(BattleRules.Active==null)throw new InvalidOperationException("Missing Beta rules.");
            var w=Terrain(library,root,cfg);
            FrontierBridge.Read()?.Place(w);
            var sides=new[]{enemy==Faction.Allied?Faction.Soviet:Faction.Allied,enemy};
            FrontierMap.Deploy(w,sides[0],cfg with {Base=false,Tanks=0,Fleet=false,Credits=credits});
            w.AddCredits(1,credits-w.CreditsFor(1));
            w.Fog.FullVisibility=cfg.Reveal;
            w.TrackOutcome=!sandbox;
            var first=both?new SkirmishAi(w,0,sides[0],difficulty):null;
            var second=new SkirmishAi(w,1,enemy,difficulty);
            w.EnemyAi=second;
            if(!second.UsesStrategy || first is {UsesStrategy:false})
                throw new InvalidOperationException("Beta strategy inactive. Check rules/SkirmishAi.beta.ini.");
            Console.WriteLine($"AI omniscient={second.Omniscient} playerReveal={w.Fog.FullVisibility}");
            var home=new[]{FindBase(w,67,126),FindBase(w,99,99)};
            if(new Pathfinder(w).FindPath(home[0].X,home[0].Y,home[1].X,home[1].Y) is not {Count:>0})
                throw new InvalidOperationException("Frontier starting positions disconnected.");
            Console.WriteLine($"FRONTIER case={scenario} ai={mode} p0={sides[0]}@{home[0]} p1={sides[1]}@{home[1]} difficulty={difficulty} seed={cfg.Seed} seconds={seconds} hz={hz} credits={credits} event={eventAt}");
            var policy=second.Doctrine;
            Console.WriteLine($"POLICY think={policy.Value("ThinkSeconds")} opening={policy.Value("OpeningSeconds")} interval={policy.Value("WaveSeconds")} maxTeams={policy.Int("ConcurrentTeams")} income={policy.Int("IncomePercent")} roles={string.Join(',',policy.List("SquadPlans"))}");
            if(scenario=="command")
            {
                if(mode!="enemy" || expect.Length!=0)throw new ArgumentException("Use --case command --ai enemy without --expect.");
                return CommandTrial(w,second,home,hz,seconds,t);
            }
            if(squadTrial)
            {
                if(mode!="enemy" || expect.Length!=0)throw new ArgumentException("Squad fixtures check their own expectations. Use --ai enemy.");
                return Squads(w,second,home,hz,seconds,t,scenario);
            }
            if(scenario=="intel")
            {
                if(both || expect.Any(key=>key is not ("intel" or "full" or "fog"))) throw new ArgumentException("Use --case intel --ai enemy [--expect full|fog].");
                if(expect.Contains("full"))t.Check(second.Omniscient,"读取全图情报配置");
                if(expect.Contains("fog"))t.Check(!second.Omniscient,"读取视野限制配置");
                return Intel(w,second,home,hz,seconds,t);
            }
            if(scenario=="coast")
            {
                if(both || expect.Any(key=>key!="shorehit"))throw new ArgumentException("Use --case coast --ai enemy [--expect shorehit].");
                return Coast(w,second,hz,seconds,t);
            }
            if(scenario=="shield")
            {
                if(both || expect.Any(key=>key!="shield"))throw new ArgumentException("Use --case shield --ai enemy [--expect shield].");
                return Shield(w,second,home,hz,seconds,t);
            }
            for(int p=sandbox?1:0;p<2;p++)
            {
                var (x,y)=home[p];
                if(scenario!="special")
                {
                    var mcv=w.Spawn(sides[p]==Faction.Soviet?"smcv":"amcv",p,x,y,1.5f);
                    if(p==0 && !both)mcv.Deploy();
                }
                int ox=x+8,oy=y+5;
                for(int j=oy-2;j<=oy+2;j++)
                for(int i=ox-2;i<=ox+2;i++)
                    if(Math.Abs(i-ox)+Math.Abs(j-oy)<=2 && w.TerrainAt(i,j)==TerrainType.Clear)
                        w.AddOreField(i,j,0,200);
            }
            if(scenario=="outpost")
            {
                if(!sandbox)throw new ArgumentException("Use --case outpost --ai sandbox");
                for(int j=-3;j<=3;j++)for(int i=-3;i<=3;i++)
                {
                    int x=home[0].X+i,y=home[0].Y+j;
                    if(w.TerrainAt(x,y)==TerrainType.Clear)w.AddOreField(x,y,0,600);
                }
            }
            Special? special=scenario=="special"?new Special(w,enemy,home):null;
            w.Fog.Recompute(w,0);
            int tick=0;
            float dt=1f/hz;
            void Log(int p,string kind,string message)=>Console.WriteLine($"t={tick*dt:F2} p={p} {kind} {message}");
            var commands=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            second.Trace=(kind,msg)=>{commands.Add(kind); Log(1,"AI."+kind,msg);};
            if(first!=null)first.Trace=(kind,msg)=>Log(0,"AI."+kind,msg);
            var stats=new[]{new Record(0),new Record(1)};
            var restoration=recovery?new Recovery(scenario=="yard",enemy):null;
            var raiders=new List<Unit>();
            Structure? defendingYard=null;
            bool taken=false;
            int? originalYard=null;
            bool checkedHome=false,keptHome=true;
            bool injected=false,outage=false,recovered=false,repelled=false;
            foreach(var r in stats)r.Sample(w,home[1-r.Owner],Log);
            for(tick=1;tick<=seconds*hz;tick++)
            {
                if(tick==eventAt*hz && restoration!=null)
                    injected=restoration.Remove(w,stats[1],Log,t);
                if(scenario is "raid" or "blackout" && tick==eventAt*hz)
                {
                    if(scenario=="blackout")
                    {
                        var plants=w.Structures.Where(s=>s.Owner==1 && !s.IsDead && !s.IsUnderConstruction &&
                            BuildingCatalog.Get(s.Type).Power>0 && !BuildingCatalog.IsConstructionYard(s.Type)).ToArray();
                        int before=w.PowerFor(1);
                        foreach(var plant in plants)plant.TakeDamage(plant.MaxHp);
                        injected=plants.Length>0;
                        outage=before>=0 && w.PowerFor(1)<0;
                        Log(1,"BLACKOUT",$"plants={plants.Length} power={before}->{w.PowerFor(1)}");
                    }
                    else
                    {
                        var yard=w.Structures.FirstOrDefault(s=>s.Owner==1 && !s.IsDead && BuildingCatalog.IsConstructionYard(s.Type))
                            ??throw new InvalidOperationException("No yard at raid time.");
                        for(int j=-3;j<=3 && raiders.Count<3;j+=3)
                        {
                            int x=home[1].X-11,y=home[1].Y+j;
                            if(w.TerrainAt(x,y)==TerrainType.Clear && !w.IsOccupied(x,y))
                                raiders.Add(w.Spawn(sides[0]==Faction.Allied?"gtnk":"htnk",0,x+.5f,y+.5f,1.8f));
                        }
                        w.OrderAttack(raiders,yard);
                        injected=raiders.Count>0;
                        Log(1,"RAID",$"attackers={raiders.Count} target={yard.Type}#{yard.Id}");
                    }
                }
                first?.Update(dt);
                w.Update(dt);
                if(!sandbox && scenario=="opening")
                {
                    originalYard??=second.HeadquartersId;
                    defendingYard??=w.Structures.FirstOrDefault(s=>s.Owner==0 && !s.IsDead &&
                        BuildingCatalog.IsConstructionYard(s.Type));
                    if(!taken && defendingYard is {Owner:1,IsDead:false} && commands.Contains("Capture") &&
                       w.GetStructure(defendingYard.Id)==defendingYard)
                    {
                        taken=true;
                        Log(1,"TAKEOVER",$"{defendingYard.Type}#{defendingYard.Id} owner=0->1");
                    }
                    if(taken && defendingYard is {Owner:1,IsDead:false} && originalYard is int id &&
                        w.GetStructure(id) is {Owner:1,IsDead:false,IsPacking:false} && id!=defendingYard.Id)
                    {
                        checkedHome=true;
                        keptHome&=second.HeadquartersId==id;
                    }
                }
                special?.Sample(w,Log);
                foreach(var r in stats)r.Sample(w,home[1-r.Owner],Log);
                if(injected && restoration!=null)restoration.CheckProgress(w,stats[1],Log);
                if(outage && !recovered && w.PowerFor(1)>=0 && w.Structures.Any(s=>s.Owner==1 && !s.IsDead &&
                    !s.IsUnderConstruction && BuildingCatalog.Get(s.Type).Power>0 && !BuildingCatalog.IsConstructionYard(s.Type)))
                {
                    recovered=true;
                    Log(1,"RESTORED",$"power={w.PowerFor(1)} delay={tick*dt-eventAt:F2}");
                }
                if(!repelled && raiders.Count>0 && raiders.All(u=>u.IsDead) && w.HasBase(1))
                {
                    repelled=true;
                    Log(1,"REPELLED",$"delay={tick*dt-eventAt:F2}");
                }
                bool done=w.Outcome!=SkirmishOutcome.Ongoing || tick==seconds*hz || restoration is {Restored:true};
                if(done || tick%(interval*hz)==0)
                    foreach(var r in stats)Log(r.Owner,done?"FINAL":"STATE",r.Describe(w));
                if(done)break;
            }
            Console.WriteLine($"RESULT t={tick*dt:F2} outcome={w.Outcome} injected={injected} outage={outage} restored={recovered || restoration is {Restored:true}} repelled={repelled}");
            foreach(var r in stats)
            {
                t.Check(!r.Negative,"资金为非负 p"+r.Owner);
                if(seconds>=10 && (!sandbox || r.Owner==1))t.Check(r.Yard,"完成基地车展开 p"+r.Owner);
            }
            if(scenario is "raid" or "blackout")t.Check(injected,"事件按计划执行");
            if(scenario=="blackout")t.Check(outage,"从供电正常变为缺电");
            if(scenario=="raid")t.Check(raiders.Count==3,"三辆来袭坦克全部到位");
            restoration?.Verify(t);
            if(scenario=="outpost")
                t.Check(commands.Contains("Outpost") && w.Structures.Count(s=>s.Owner==1 && !s.IsDead &&
                    !s.IsUnderConstruction && BuildingCatalog.IsConstructionYard(s.Type))>=2 &&
                    w.Structures.Any(s=>s.Owner==1 && !s.IsDead && BuildingCatalog.IsConstructionYard(s.Type) &&
                       Math.Abs(s.CenterX-home[0].X)+Math.Abs(s.CenterY-home[0].Y)<22),"新基地车实际在远矿区展开");
            foreach(string key in expect)
                t.Check(key switch
                {
                    "economy"=>stats[1].Delivered>0,
                    "takeover"=>taken,
                    "home"=>checkedHome && keptHome,
                    "resolved"=>w.Outcome!=SkirmishOutcome.Ongoing,
                    "tech"=>stats[1].Tech,
                    "attack"=>stats[1].Attack,
                    "combat"=>stats[0].Damaged,
                    "defense"=>repelled,
                    "power"=>recovered,
                    "yard" or "miners"=>key==scenario && restoration is {Restored:true},
                    "production"=>stats[1].Armed>0,
                    "support"=>special is {Strike:true,Armor:true} && commands.Contains("Support"),
                    "capture"=>special is {Captured:true} && commands.Contains("Capture"),
                    "spy"=>special is {Infiltrated:true} && commands.Contains("Infiltrate"),
                    "transport"=>special is {Unloaded:true} && commands.Contains("Raid"),
                    "fleet"=>special is {Fleet:true} && commands.Contains("Fleet"),
                    "air"=>special is {Air:true} && commands.Contains("Air"),
                    "takeoff"=>special is {Takeoff:true} && commands.Contains("Air"),
                    "airhit"=>special is {AirHit:true} && commands.Contains("Air"),
                    "fleethit"=>special is {FleetHit:true} && commands.Contains("Fleet"),
                    "shiphit"=>special is {ShipHit:true},
                    "shorehit"=>special is {ShoreHit:true},
                    "scout"=>commands.Contains("Scout"),
                    "full"=>second.Omniscient && !commands.Contains("Scout"),
                    "fog"=>!second.Omniscient,
                    "sight"=>commands.Contains("Sight"),
                    "wave"=>commands.Contains("Wave"),
                    "squad"=>commands.Contains("SquadForm"),
                    "legacy"=>commands.Contains("Wave") && !commands.Contains("SquadForm"),
                    "reinforce"=>commands.Contains("SquadFill"),
                    "recoverteam"=>commands.Contains("SquadReform"),
                    "defend"=>commands.Contains("Defend"),
                    _=>throw new ArgumentException("Unknown expectation "+key)
                },"p1 "+key);
            return t.Report();
        }
        catch(Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 2;
        }
    }

    // 从正常展开、采矿和生产开始。事件只移除现有资产，不更改科技、库存、生产队列或资金。
    private sealed class Recovery(bool yard,Faction side)
    {
        private readonly string vehicle=yard?(side==Faction.Allied?"amcv":"smcv"):ProductCatalog.HarvesterType;
        private int before,built=-1;
        private float nextReport;
        private int reports;
        private string? lastReport;
        private bool queued;
        public bool Restored {get;private set;}

        public bool Remove(GameWorld w,Record data,Action<int,string,string> log,TestRunner t)
        {
            var sites=w.Structures.Where(s=>s.Owner==1 && !s.IsDead && !s.IsUnderConstruction).ToArray();
            var units=w.Units.Where(u=>u.Owner==1 && !u.IsDead && u.Type==vehicle).ToArray();
            bool factory=sites.Any(s=>BuildingCatalog.FactoryKind(s.Type)==BuildingCatalog.WarFactory);
            bool depot=sites.Any(s=>s.Type==(side==Faction.Allied?BuildingCatalog.ServiceDepot:BuildingCatalog.SovietServiceDepot));
            before=data.Delivered;
            int inQueue=w.QueuedCountFor(1,vehicle);
            log(1,"LOSS",$"vehicle={vehicle} live={units.Length} queued={inQueue} factory={factory} depot={depot} credits={w.CreditsFor(1)} power={w.PowerFor(1)} delivered={before}");
            if(yard)
            {
                var bases=sites.Where(s=>BuildingCatalog.IsConstructionYard(s.Type)).ToArray();
                t.Check(factory && depot,"建造厂被摧毁前已自行完成重工与维修厂");
                t.Check(units.Length==0 && inQueue==0,"事前没有备用或正在生产的基地车");
                if(bases.Length==1)bases[0].TakeDamage(bases[0].MaxHp);
                bool gone=bases.Length==1 && bases[0].IsDead;
                t.Check(gone,"摧毁唯一建造厂");
                return gone;
            }
            t.Check(before>0,"矿车损失前已有卸货收入");
            foreach(var u in units)u.TakeDamage(2*u.MaxHp);
            bool empty=units.Length>0 && units.All(u=>u.IsDead);
            t.Check(empty,"已消灭全部现役矿车");
            return empty;
        }

        public void CheckProgress(GameWorld w,Record data,Action<int,string,string> log)
        {
            if(!queued && w.QueuedCountFor(1,vehicle)>0)
            {
                queued=true;
                log(1,"QUEUED",$"{vehicle} credits={w.CreditsFor(1)}");
            }
            if(built<0 && w.Units.FirstOrDefault(u=>u.Owner==1 && u.Type==vehicle && !u.IsDead) is {} next)
            {
                built=next.Id;
                log(1,"REPLACEMENT",$"{vehicle}#{built} credits={w.CreditsFor(1)}");
            }
            if(built<0)return;
            if(yard && reports<4 && w.MatchSeconds>=nextReport && w.GetUnit(built) is {} mcv)
            {
                nextReport=w.MatchSeconds+5;
                var d=BuildingCatalog.Get(mcv.DeployInto??BuildingCatalog.ConstructionYard);
                int x=(int)MathF.Floor(mcv.X-d.Width*.5f+.5f),y=(int)MathF.Floor(mcv.Y-d.Height*.5f+.5f);
                var site=w.CheckBuildSite(x,y,d.Width,d.Height,allowDecorations:true);
                string blockers=string.Join(',',w.Units.Where(u=>!u.IsDead && u!=mcv && u.X>=x && u.X<x+d.Width &&
                    u.Y>=y && u.Y<y+d.Height).Select(u=>u.Type+"#"+u.Id));
                var report=$"{mcv.State} at={mcv.X:F2},{mcv.Y:F2} dest={mcv.TargetX:F2},{mcv.TargetY:F2} "+
                    $"path={mcv.HasRemainingPath} blocked={mcv.BlockedDuration:F2} site={x},{y}:{site} units=[{blockers}]";
                if(reports==0)log(1,"SITE",Nearby(w,mcv,d.Width,d.Height));
                if(report!=lastReport)
                {
                    log(1,"MCV",report);
                    lastReport=report;
                    reports++;
                }
            }
            Restored=yard ? w.Structures.Any(s=>s.Owner==1 && !s.IsDead && !s.IsUnderConstruction &&
                BuildingCatalog.IsConstructionYard(s.Type)) : data.Delivered>before;
            if(Restored)log(1,"RECOVERED",$"{vehicle}#{built} yard={yard} delivered={data.Delivered} credits={w.CreditsFor(1)}");
        }

        // 仅在新车出厂时独立检查可用地基和路径，避免用诊断命令替电脑开车。
        private static string Nearby(GameWorld w, Unit mcv, int width, int height)
        {
            int sx=(int)mcv.X,sy=(int)mcv.Y;
            var finder=new Pathfinder(w);
            finder.UseMover(mcv);
            string? nearest=null;
            for(int r=1;r<=24;r++)
            for(int dy=-r;dy<=r;dy++)
            for(int dx=-r;dx<=r;dx++)
            {
                if(Math.Max(Math.Abs(dx),Math.Abs(dy))!=r)continue;
                int cx=sx+dx,cy=sy+dy,x=cx+1-(width+1)/2,y=cy+1-(height+1)/2;
                if(w.CheckBuildSite(x,y,width,height,allowDecorations:true)!=BuildSiteStatus.Ready ||
                    w.TerrainAt(cx,cy)!=TerrainType.Clear || w.Units.Any(u=>!u.IsDead && u!=mcv &&
                    u.X>=x && u.X<x+width && u.Y>=y && u.Y<y+height))continue;
                nearest??=$"{cx},{cy}@{r}";
                if(finder.FindPath(sx,sy,cx,cy,mcv.CanCrushDecorations,mcv.IsHovering,mcv.IsNaval,mcv.PathClearance) is {Count:>0})
                    return $"nearest={nearest} reachable={cx},{cy}@{r}";
            }
            return $"nearest={nearest??"none"} reachable=none radius=24";
        }

        public void Verify(TestRunner t)
        {
            if(yard)t.Check(queued,"自行下达基地车生产指令");
            t.Check(built>=0,yard?"新的基地车实际出厂":"损失后重新拥有矿车");
            t.Check(Restored,yard?"新建造厂重新展开并完工":"新矿车已继续卸货");
        }
    }

    private static Structure Put(GameWorld w,string type,int p,int x,int y)
    {
        var def=BuildingCatalog.Get(type);
        return w.PlaceStructure(type,p,x,y,def.Width,def.Height,0)??throw new InvalidOperationException(type);
    }

    // 先验证无预警时不空放护盾，再由对手实际发射核弹，观察生效、命中与停电代价。
    private static int Shield(GameWorld w,SkirmishAi ai,(int X,int Y)[] home,int hz,int seconds,TestRunner t)
    {
        bool red=ai.Faction==Faction.Soviet;
        var yard=Put(w,red?"nacnst":"gacnst",1,97,97);
        Put(w,red?"napowr":"power",1,101,97);
        var lab=Put(w,red?"natech":"gatech",1,97,102);
        var (x,y)=home[0];
        var silo=Put(w,"namisl",0,x-4,y-4);
        Put(w,"nanrct",0,x,y);
        lab.AdvanceSuperWeapon(1);
        silo.AdvanceSuperWeapon(1);
        bool order=false,protectedAtImpact=false,blackout=false;
        int tick=0;
        ai.Trace=(kind,msg)=>
        {
            if(kind=="Support" && msg=="ForceShield")order=true;
            Console.WriteLine($"t={(float)tick/hz:F2} p=1 AI.{kind} {msg}");
        };
        for(tick=1;tick<=hz*seconds;tick++)
        {
            if(tick==3*hz)
            {
                t.Check(!order && lab.IsSuperWeaponReady && w.SupportPowered(lab),"无威胁时保留可用力场护盾");
                t.Check(w.FireSuperWeapon(silo,yard.CenterX,yard.CenterY),"敌军向建造厂实际发射核弹");
            }
            bool incoming=w.MissileFlights.Count>0;
            w.Update(1f/hz);
            blackout|=w.InBlackout(1);
            if(incoming && w.MissileFlights.Count==0)
            {
                protectedAtImpact=yard.IsInvulnerable && yard.Hp==yard.MaxHp;
                Console.WriteLine($"SHIELD t={(float)tick/hz:F2} order={order} protected={protectedAtImpact} hp={yard.Hp} blackout={blackout}");
                break;
            }
        }
        t.Check(order && !lab.IsSuperWeaponReady,"电脑使用力场护盾且消耗充能");
        t.Check(protectedAtImpact,"核弹落下时建造厂处于保护中且未受损");
        t.Check(blackout,"使用力场护盾产生停电代价");
        return t.Report();
    }

    // 唯一的作战单位为舰船，唯一的敌方目标为真正的陆地建筑，排除空军及船坞干扰。
    private static int Coast(GameWorld w,SkirmishAi ai,int hz,int seconds,TestRunner t)
    {
        bool red=ai.Faction==Faction.Soviet;
        Put(w,red?"nacnst":"gacnst",1,97,97);
        Put(w,red?"napowr":"power",1,101,97);
        Put(w,"gaspysat",1,97,102);
        string name=red?"power":"napowr";
        var baseSize=BuildingCatalog.Get(name);
        (int X,int Y,int ShipX,int ShipY) Positions()
        {
            for(int x=52;x<=98;x++)
            for(int y=128-x;y<=159-x;y++)
            {
                if(!w.CanPlace(x,y,baseSize.Width,baseSize.Height))continue;
                int d=red?10:4;
                int sx=x-d,sy=y-d;
                if(w.TerrainAt(sx,sy)==TerrainType.Water && !w.Sea![sx,sy].Pond &&
                    w.Sea.Speed(sx,sy,MarineAccess.LargeShip)>0)return(x,y,sx,sy);
            }
            throw new InvalidOperationException("No coastal firing position.");
        }
        var (x,y,sx,sy)=Positions();
        var target=Put(w,name,0,x,y);
        var ship=w.Spawn(red?"dred":"dest",1,sx+.5f,sy+.5f,2);
        Console.WriteLine($"COAST ship={ship.Type}@{sx},{sy} land={target.Type}@{x},{y} hp={target.Hp}");
        int tick=0;
        bool order=false,shot=false;
        ai.Trace=(kind,msg)=>
        {
            if(kind=="Fleet" && msg.StartsWith(name+" "))order=true;
            Console.WriteLine($"t={(float)tick/hz:F2} p=1 AI.{kind} {msg}");
        };
        for(tick=1;tick<=hz*seconds;tick++)
        {
            w.Update(1f/hz);
            if(!shot && w.Shells.Any(s=>s.Shooter==ship && s.Target==target))
            {
                shot=true;
                Console.WriteLine($"t={(float)tick/hz:F2} p=1 LAUNCH {ship.Type} -> {target.Type}");
            }
            if(target.Hp<target.MaxHp)break;
        }
        Console.WriteLine($"COAST t={(float)Math.Min(tick,hz*seconds)/hz:F2} hp={target.MaxHp}->{target.Hp} order={order} fired={shot}");
        t.Check(order,"舰队主动选择陆岸目标");
        t.Check(shot,"舰船发射了指向陆地建筑的实弹");
        t.Check(target.Hp<target.MaxHp,"岸上目标耐久实际降低");
        return t.Report();
    }

    // 用独立视野表复核每个阶段的实际可见性，不读取电脑内部的建筑或侦察缓存。
    private static int Intel(GameWorld w,SkirmishAi ai,(int X,int Y)[] home,int hz,int seconds,TestRunner t)
    {
        if(seconds<18)throw new ArgumentException("--case intel requires at least 18 seconds.");
        w.TrackOutcome=false;
        var (x,y)=home[0];
        var type=w.PlayerFaction==Faction.Allied?BuildingCatalog.PowerPlant:BuildingCatalog.SovietPowerPlant;
        var d=BuildingCatalog.Get(type);
        var site=w.PlaceStructure(type,0,x,y,d.Width,d.Height,0)??throw new InvalidOperationException("No intel target.");
        var remote=w.Spawn("adog",0,x+8.5f,y+4.5f,2);
        w.Fog.FullVisibility=false;
        w.Spawn(ai.Faction==Faction.Allied?"amcv":"smcv",1,home[1].X,home[1].Y,1.5f);
        var check=new FogOfWar(w.Width,w.Height);
        var seen=new List<int>();
        var forgotten=new List<int>();
        int tick=0;
        ai.Trace=(kind,msg)=>
        {
            Console.WriteLine($"t={(float)tick/hz:F2} p=1 AI.{kind} {msg}");
            if(kind=="Sight" && msg==$"{type} #{site.Id}")seen.Add(tick);
            if(kind=="Forget" && msg==site.Id.ToString())forgotten.Add(tick);
        };
        Unit Observe()=>w.Spawn("adog",1,x-1.5f,y+.5f,2);
        Unit? scout=null;
        bool visibility=true,remoteSeen=false;
        for(tick=1;tick<=seconds*hz;tick++)
        {
            if(tick==3*hz || tick==15*hz)scout=Observe();
            if(tick==2*hz)remote.TakeDamage(remote.MaxHp*2);
            if(tick==6*hz)scout!.TakeDamage(2*scout.MaxHp);
            if(tick==9*hz)site.TakeDamage(site.MaxHp);
            w.Update(1f/hz);
            if(tick==1)remoteSeen=ai.HasContact(remote);
            if(tick<=16*hz)
            {
                check.Recompute(w,1);
                bool visible=check.IsVisible(site);
                bool exposed=tick>=3*hz && tick<6*hz || tick>=15*hz;
                visibility&=visible==exposed && check.IsVisible(site.CenterX,site.CenterY)==exposed;
                if(tick==1 || tick% (3*hz)==0)
                    Console.WriteLine($"t={(float)tick/hz:F2} INTEL id={site.Id} sight={visible} dead={site.IsDead} learned={seen.Count} forgotten={forgotten.Count}");
            }
        }
        t.Check(visibility,"独立照明检查覆盖未发现、已发现、失去视野与复查四个阶段");
        t.Check(!w.Fog.FullVisibility,"未更改玩家全图开关");
        t.Check(remoteSeen==ai.Omniscient && !ai.HasContact(remote),"敌军单位的发现及失效符合情报模式");
        t.Check(seen.Count==1 && (ai.Omniscient ? seen[0]==1 : seen[0]>=3*hz && seen[0]<6*hz),"建筑发现时机符合情报模式");
        t.Check(site.IsDead && w.GetStructure(site.Id)==null,"视野外目标从世界中移除");
        int when=ai.Omniscient?9:15;
        t.Check(!forgotten.Any(v=>v<when*hz),"目标记忆不会提前清除");
        t.Check(forgotten.Count==1 && forgotten[0]>=when*hz && forgotten[0]<=(when+2)*hz,"获知目标消失后清除旧记录");
        return t.Report();
    }

    // 预置就绪支援和作战单位，隔离行动测试，不用这些条件推断常规开局的科技或生产表现。
    private sealed class Special
    {
        private readonly Structure strike,armor;
        private readonly Structure[] objectives;
        private readonly Unit? spy;
        private readonly Unit party,carrier;
        private readonly List<Unit> parked=new();
        private readonly List<(Unit Tank,float X,float Y)> armorPositions=new();
        private readonly List<(Shell Shot,Unit Gun,IDamageable Target,float Hp)> airborne=new();
        private bool loaded;
        public bool Strike,Armor,Captured,Infiltrated,Unloaded,Fleet,Air;
        public bool Takeoff,AirHit,FleetHit,ShipHit,ShoreHit;

        public Special(GameWorld w,Faction faction,(int X,int Y)[] home)
        {
            bool red=faction==Faction.Soviet;
            var (x,y)=home[1];
            var (a,b)=home[0];
            Structure Site(int p,string type,int sx,int sy)
            {
                var d=BuildingCatalog.Get(type);
                for(int r=0;r<=30;r++)
                for(int j=-r;j<=r;j++)
                for(int i=-r;i<=r;i++)
                {
                    if(Math.Max(Math.Abs(i),Math.Abs(j))!=r)continue;
                    int tx=sx+i,ty=sy+j;
                    if(!w.CanPlace(tx,ty,d.Width,d.Height,d.NeedsWater))continue;
                    if(d.NeedsWater && w.Sea![tx,ty].Pond)continue;
                    if(w.PlaceStructure(type,p,tx,ty,d.Width,d.Height,0) is {} s)return s;
                }
                throw new InvalidOperationException("No foundation for "+type);
            }
            Unit Troop(int p,string type,int sx,int sy,bool naval=false)
            {
                for(int r=0;r<20;r++)
                for(int j=-r;j<=r;j++)
                for(int i=-r;i<=r;i++)
                {
                    if(Math.Max(Math.Abs(i),Math.Abs(j))!=r)continue;
                    int tx=sx+i,ty=sy+j;
                    if(!w.IsInside(tx,ty)||w.TerrainAt(tx,ty)!=(naval?TerrainType.Water:TerrainType.Clear)||
                       w.IsOccupied(tx,ty) || w.Units.Any(u=>(int)u.X==tx && (int)u.Y==ty))continue;
                    if(naval && (w.Sea![tx,ty].Pond || w.Sea.Speed(tx,ty,MarineAccess.LargeShip)<=0))continue;
                    return w.Spawn(type,p,tx+.5f,ty+.5f,2);
                }
                throw new InvalidOperationException("No deployment cell for "+type);
            }
            Site(0,red?"gacnst":"nacnst",a-2,b-2);
            Site(0,red?"warfactory":"naweap",a+2,b-2);
            Site(0,red?"gatech":"natech",a-4,b+2);
            Site(0,red?"refinery":"narefn",a-5,b-3);
            Site(0,red?"power":"napowr",x-7,y+7);
            Site(0,red?"barracks":"nahand",x-3,y+7);
            Site(1,red?"nacnst":"gacnst",x-2,y-2);
            Site(1,red?"natech":"gatech",x+2,y-2);
            Site(1,red?"narefn":"refinery",x+2,y+2);
            Site(1,red?"nahand":"barracks",x-2,y+2);
            Site(1,red?"naweap":"warfactory",x+6,y-2);
            if(red)Site(1,"nanrct",x-2,y-7);
            else for(int i=0;i<5;i++)Site(1,"power",x-8+i*3,y-7);
            // 只给受测一方预置已通电的间谍卫星，保证支援测试不依赖侦察时机。
            Site(1,"gaspysat",x+6,y-6);
            var airfield=Site(1,red?"naradr":"gaairc",x-6,y-2);
            strike=Site(1,red?"namisl":"gaweat",x-6,y+2);
            armor=Site(1,red?"nairon":"gacsph",x+2,y-6);
            strike.AdvanceSuperWeapon(1);
            armor.AdvanceSuperWeapon(1);
            if(!w.SupportPowered(strike) || !w.SupportPowered(armor))throw new InvalidOperationException("Insufficient fixture power.");
            var dock=Site(1,red?"nayard":"gayard",60,69);
            var foeDock=Site(0,red?"gayard":"nayard",84,45);
            objectives=w.Structures.Where(s=>s.Owner==0).ToArray();
            for(int i=0;i<2;i++)
            {
                var tank=Troop(1,red?"htnk":"gtnk",x-8,y+3+i);
                armorPositions.Add((tank,tank.X,tank.Y));
            }
            if(!red)spy=Troop(1,"spy",x-7,y+6);
            Troop(1,"engineer",x-3,y+6);
            carrier=Troop(1,red?"htk":"shad",x+7,y+7);
            party=Troop(1,red?"ivan":"tany",x+8,y+7);
            Troop(1,red?"dred":"dest",dock.X+5,dock.Y,true);
            Troop(1,red?"hyd":"dest",dock.X+6,dock.Y+1,true);
            Troop(0,red?"dest":"hyd",foeDock.X-4,foeDock.Y+3,true);
            if(!red)
            {
                for(int i=0;i<2;i++)
                {
                    var jet=w.SpawnParkedAircraft("orca",airfield);
                    if(jet is not {ParkedPadIndex:>=0,IsAirborne:false})throw new InvalidOperationException("No parked aircraft.");
                    parked.Add(jet);
                }
            }
            else Troop(1,"zep",x-7,y+1);
            Console.WriteLine($"SPECIAL prebuilt=yes charged=yes satellite=1 power={w.PowerFor(1)} fleet={dock.X},{dock.Y} foeDock={foeDock.X},{foeDock.Y}");
        }

        public void Sample(GameWorld w,Action<int,string,string> log)
        {
            void Once(ref bool status,bool active,string eventName)
            {
                if(status || !active)return;
                status=true;
                log(1,"CONFIRMED",eventName);
            }
            if(!Strike && !strike.IsDead && strike.Owner==1 && !strike.IsSuperWeaponReady)
            {
                bool active=strike.Type==BuildingCatalog.WeatherControl
                    ? w.WeatherStorms.Any(s=>s.Owner==1):w.MissileFlights.Any(m=>m.Owner==1);
                Once(ref Strike,active,strike.Type+" in progress");
            }
            if(!Armor)
            {
                bool curtain=armor.Type==BuildingCatalog.SovietIronCurtain;
                int affected=0;
                for(int i=0;i<armorPositions.Count;i++)
                {
                    var (tank,x,y)=armorPositions[i];
                    if(!tank.IsDead && (curtain?tank.IsInvulnerable:MathF.Abs(tank.X-x)+MathF.Abs(tank.Y-y)>5))affected++;
                    armorPositions[i]=(tank,tank.X,tank.Y);
                }
                Once(ref Armor,!armor.IsDead && armor.Owner==1 && !armor.IsSuperWeaponReady && affected>=2,
                    armor.Type+(curtain?" shielded ":" shifted ")+affected+" tanks");
            }
            Once(ref Captured,objectives.Any(s=>s.Owner==1),"site changed owner");
            Once(ref Infiltrated,spy!=null && !spy.IsDead && w.GetUnit(spy.Id)==null,"spy consumed");
            Once(ref loaded,party.IsLoaded && carrier.Cargo.Contains(party),"passenger boarded");
            Once(ref Unloaded,loaded && !party.IsLoaded && !party.IsDead && !carrier.IsDead,"passenger disembarked");
            if(!Takeoff)
                foreach(var jet in parked)
                    if(!jet.IsDead && jet.IsAirborne && jet.ParkedPadIndex<0 && jet.Target is {Owner:0})
                        Once(ref Takeoff,true,$"{jet.Type}#{jet.Id} left pad altitude={jet.Altitude:F2}");
            // 用前一步的弹体、目标和血量交叉检查。仅有目标或命令不代表攻击已经命中。
            foreach(var (shot,gun,target,hp) in airborne)
            {
                if(w.Shells.Contains(shot) || shot.Target!=target || target.Owner!=0 || target.Hp>=hp)continue;
                string hit=$"{gun.Type}#{gun.Id} {shot.FiredWeapon} -> {target.Type}#{target.Id} hp={hp:F1}->{target.Hp:F1}";
                if(gun.IsNaval)
                {
                    Once(ref FleetHit,true,"fleet hit "+hit);
                    Once(ref ShipHit,target is Unit {IsNaval:true},"ship hit "+hit);
                    Once(ref ShoreHit,target is Structure,"structure hit "+hit);
                }
                else Once(ref AirHit,true,"air hit "+hit);
            }
            airborne.Clear();
            foreach(var shot in w.Shells)
            {
                if((shot.Originator??shot.Shooter) is not Unit {Owner:1,IsSpawned:false} gun ||
                    !(gun.IsNaval || gun.IsAircraft && gun.IsAirborne) || shot.Damage<=0 ||
                    shot.Target is not {Owner:0,IsDead:false} target)continue;
                airborne.Add((shot,gun,target,target.Hp));
            }
            if(Air && Fleet)return;
            foreach(var u in w.Units)
            {
                if(u.Owner!=1 || u.IsDead || u.IsSpawned || u.Target is not {Owner:0})continue;
                Once(ref Fleet,u.IsNaval,"naval target");
                Once(ref Air,u.IsAircraft && u.IsAirborne,"aircraft attacking");
            }
        }
    }

    private sealed class Record(int owner)
    {
        public readonly int Owner=owner;
        public bool Yard,Tech,Attack,Damaged,Negative;
        public int Delivered,Armed;
        private readonly Dictionary<int,int> cargo=new();
        private readonly HashSet<int> observed=new(),built=new();
        private readonly Dictionary<int,float> hp=new();

        public void Sample(GameWorld w,(int X,int Y) target,Action<int,string,string> log)
        {
            Negative|=w.CreditsFor(Owner)<0;
            foreach(var s in w.Structures)
            {
                if(s.Owner!=Owner || s.IsUnderConstruction)continue;
                if(!Damaged && hp.TryGetValue(s.Id,out float prior) && s.Hp<prior)
                {
                    Damaged=true;
                    log(Owner,"HIT",$"{s.Type}#{s.Id} hp={prior:F1}->{s.Hp:F1}");
                }
                hp[s.Id]=s.Hp;
                if(s.IsDead || !built.Add(s.Id))continue;
                Yard|=BuildingCatalog.IsConstructionYard(s.Type);
                Tech|=s.Type is BuildingCatalog.BattleLab or BuildingCatalog.SovietBattleLab;
                log(Owner,"SITE",$"{s.Type}#{s.Id} at={s.X},{s.Y} credits={w.CreditsFor(Owner)} power={w.PowerFor(Owner)}");
            }
            foreach(var u in w.Units)
            {
                if(u.Owner!=Owner || u.IsDead)continue;
                bool armed=u.AttackDamage>0 && u.Type!=ProductCatalog.HarvesterType &&
                    u.Type!=ProductCatalog.EngineerType && !u.IsInfiltrator;
                if(observed.Add(u.Id))
                {
                    if(armed)Armed++;
                    log(Owner,"UNIT",$"{u.Type}#{u.Id} at={u.X:F1},{u.Y:F1}");
                }
                if(u.Type==ProductCatalog.HarvesterType)
                {
                    int current=w.HarvesterCargoOf(u);
                    if(cargo.TryGetValue(u.Id,out int last) && last>current)
                    {
                        if(Delivered==0)log(Owner,"UNLOAD",$"first={u.Id} credits={w.CreditsFor(Owner)}");
                        Delivered+=last-current;
                    }
                    cargo[u.Id]=current;
                }
                if(!Attack && armed && u.Target is {} enemy && enemy.Owner!=Owner &&
                    Math.Abs(enemy.CenterX-target.X)+Math.Abs(enemy.CenterY-target.Y)<20)
                {
                    Attack=true;
                    log(Owner,"ATTACK",$"{u.Type}#{u.Id} -> {enemy.Type}#{enemy.Id}");
                }
            }
        }

        public string Describe(GameWorld w)
        {
            var sites=w.Structures.Where(s=>s.Owner==Owner && !s.IsDead).ToArray();
            var units=w.Units.Where(u=>u.Owner==Owner && !u.IsDead).GroupBy(u=>u.Type);
            return $"credits={w.CreditsFor(Owner)} power={w.PowerFor(Owner)} delivered={Delivered} tech={Tech} attack={Attack} hit={Damaged} "+
                $"lost={w.UnitsLost(Owner)}/{w.StructuresLost(Owner)} armedSeen={Armed} queued={sites.Sum(s=>w.ProductionQueueCount(s))} "+
                "sites="+string.Join(',',sites.Select(s=>s.Type+(s.IsUnderConstruction?"*":"")))+
                " units="+string.Join(',',units.Select(g=>g.Key+"*"+g.Count()));
        }
    }

    // 仅挪动出生点，不修改地图坡度或通行性。预留基地车展开与第一圈建筑用地。
    private static (int X,int Y) FindBase(GameWorld w,int x,int y)
    {
        for(int width=11;width>=5;width-=2)
        for(int r=0;r<=11;r++)
        for(int i=-r;i<=r;i++)
        for(int j=-r;j<=r;j++)
            if(Math.Max(Math.Abs(i),Math.Abs(j))==r && w.CanPlace(x+i-width/2,y+j-width/2,width,width))
                return(x+i,y+j);
        throw new InvalidOperationException($"No playable starting spot near {x},{y}.");
    }

    internal static GameWorld Terrain(Ra2AssetLibrary library,string root,FrontierRules cfg)
    {
        TileSetCatalog Load(string ini,string ext)=>TileSetCatalog.Load(library,ini,ext)
            ??TileSetCatalog.Load(library,"temperat.ini",ext)??throw new InvalidDataException(ini);
        TileSetCatalog[] sets=[Load("desert.ini",".des"),Load("temperat.ini",".tem"),Load("snow.ini",".sno")];
        var city=new FrontierCity(sets[1]);
        var map=FrontierMap.Generate(sets,city,cfg,out _,new List<CliffPlateau>());
        if(map.Tiles.Count!=19900)throw new InvalidDataException("Frontier tile count changed.");
        const int n=FrontierMap.Width;
        var w=new GameWorld(n,n);
        w.FillTerrain(0,0,n,n,TerrainType.Rock);
        var height=new byte[n*n];
        var cells=new bool[n*n];
        var foundation=new FoundationKind[n*n];
        foreach(var c in map.Tiles)
        {
            int x=c.X,y=c.Y,k=y*n+x;
            var catalog=sets[FrontierMap.Zone(x,y)];
            if(!catalog.TryResolveTile(c.TileIndex,out int set,out int variant))
                throw new InvalidDataException($"Unresolved tile at {x},{y}.");
            var land=set==catalog.WaterSet?TerrainType.Water:set==catalog.CliffSet?TerrainType.Rock:TerrainType.Clear;
            if(land==TerrainType.Clear)
            {
                var image=catalog.GetTileVariant(set,variant,0)?.Images[c.SubTileIndex];
                if(image is {IsEmpty:false,TerrainType:15} && (CliffTerrainRules.Active.IsCliffSet(catalog.GetSet(set)?.FileName) || BridgeApproach.IsSupport(catalog.GetSet(set)?.FileName)))
                    land=TerrainType.Rock;
                if(set==catalog.RampBase || image is {RampType:>0})foundation[k]=FoundationKind.Slope;
            }
            height[k]=c.Level;
            cells[k]=true;
            w.FillTerrain(x,y,1,1,land);
        }
        w.SetTileLevels(height,foundation);
        city.Block(w);
        Mountain(16,FrontierMap.Volcano,cfg.VolcanoScale);
        Mountain(2,FrontierMap.Mountain,cfg.MountainScale);
        w.PrepareSea(cells);
        return w;

        void Mountain(int id,(int X,int Y) center,int percent)
        {
            string path=LabRanges.Asset($"{id}.mask");
            if(!File.Exists(path))path=Path.Combine(root,"..","..","Nex.Game","Assets","LabMountains",$"{id}.mask");
            var mask=File.ReadAllBytes(path);
            float scale=percent*.01f;
            for(int i=0;i<mask.Length;i+=2)
            {
                int x=center.X+(int)MathF.Round(unchecked((sbyte)mask[i])*scale);
                int y=center.Y+(int)MathF.Round(unchecked((sbyte)mask[i+1])*scale);
                if(w.IsInside(x,y) && w.TerrainAt(x,y)!=TerrainType.Water)w.FillTerrain(x,y,1,1,TerrainType.Rock);
            }
        }
    }
}
#endif
