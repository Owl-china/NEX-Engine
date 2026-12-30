#if NEX_BETA
using System;
using System.Numerics;
using System.IO;
using System.Linq;
using Nex.Studio;
using Nex.Core;
using Nex.App;

namespace Nex.Tests;

internal static class GyreCycleTests
{
    internal static void Run(TestRunner t,Func<GameWorld> fixture,FrontierRules config,bool[] cells)
    {
        NavalRules Rules(string extra)
        {
            var r=new NavalRules();
            r.Apply(UnitRules.ParseSections("[GyreSpawn]\nSeed=84873\n"+extra));
            return r;
        }
        var rules=Rules("FirstDelay=1\nLifeMin=4\nLifeMax=4\nFade=.75\nGapMin=2\nGapMax=2\nMinShift=18");
        GameWorld Map(NavalRules r)
        {
            var w=fixture();
            FrontierMap.PrepareViews(w,config);
            FrontierMap.StartGyres(w,config,cells,r);
            return w;
        }
        static void Advance(GameWorld w,int steps)
        {
            for(int i=0;i<steps;i++)w.Update(1f/30);
        }

        var a=Map(rules);
        var b=Map(rules);
        var sa=a.Sea!;
        var sb=b.Sea!;
        var cycle=sa.Gyres!;
        t.Check(cycle.Seed==84873 && cycle.Number==0 && cycle.Phase==GyrePhase.Waiting &&
            sa.Gyre==null && cycle.CandidateCount>1,"首次等待与前哨开阔海面候选");
        Advance(a,15);Advance(b,15);
        float remaining=cycle.Remaining;
        a.Update(0);
        t.Check(sa.Gyre==null && remaining==cycle.Remaining && remaining>0,"对局暂停不会提前刷新");
        Advance(a,18);Advance(b,18);
        t.Check(sa.Gyre is {Strength:>0 and <1} && cycle.Phase==GyrePhase.Forming && cycle.Number==1,"涡眼缓慢出现");
        var first=sa.Gyre!.Center;
        Advance(a,30);Advance(b,30);
        t.Check(cycle.Phase==GyrePhase.Active && sa.Gyre.Strength==1,"吸力与外观同步达到峰值");
        Advance(a,73);Advance(b,73);
        t.Check(cycle.Phase==GyrePhase.Fading && sa.Gyre!.Strength is >0 and <1,"到期淡出");
        Advance(a,16);Advance(b,16);
        t.Check(sa.Gyre==null && cycle.PreviousCenter==first && cycle.Phase==GyrePhase.Waiting &&
            cycle.Remaining>1.8f,"两次出现之间海面与吸力一起清空");
        Advance(a,62);Advance(b,62);
        t.Check(cycle.Number==2 && sa.Gyre!=null && Vector2.Distance(first,sa.Gyre.Center)>=18,"无手动请求也能定时更换位置");
        Console.WriteLine($"Frontier automatic: seed={cycle.Seed} sites={cycle.CandidateCount} first={first} second={sa.Gyre?.Center}");
        bool open=true,repeat=true,spacing=true,ships=true,berths=true,cap=true;
        int count=0;
        for(int turn=0;turn<80;turn++)
        {
            if(turn>0)
            {
                sa.Gyres!.RequestRefresh();sb.Gyres!.RequestRefresh();
                // Graphics randomness must not perturb the per-match scheduler.
                _=Random.Shared.Next();
                Advance(a,1);Advance(b,1);
            }
            repeat&=sa.Gyre?.Center==sb.Gyre?.Center && cycle.Checks==sb.Gyres!.Checks &&
                cycle.Remaining==sb.Gyres.Remaining && cycle.Number==sb.Gyres.Number;
            cap&=cycle.Checks<=rules.Spawn.Attempts;
            if(sa.Gyre is not {} live)continue;
            count++;
            var p=live.Center;
            int x=(int)p.X,y=(int)p.Y;
            spacing&=cycle.PreviousCenter is {} was && Vector2.Distance(p,was)>=rules.Spawn.MinShift;
            open&=sa.DepthAt(p.X,p.Y)>=rules.Spawn.MinDepth && sa.KindAt(x,y)!=WaterKind.Shallow;
            for(int j=y-11;j<=y+11;j++)
            for(int i=x-11;i<=x+11;i++)
                if(live.TouchesCell(i,j))
                {
                    bool okay=a.IsInside(i,j) && cells[i+j*a.Width] && !sa[i,j].Pond && sa[i,j].ChannelEdges==0 &&
                        a.TerrainAt(i,j)==TerrainType.Water && sa.Speed(i,j,MarineAccess.LargeShip)>0;
                    if(open && !okay)Console.WriteLine($"Gyre edge mismatch: eye {p}, cell {i},{j} offset {i-x},{j-y} ground {a.TerrainAt(i,j)} band {sa.KindAt(i,j)}");
                    open&=okay;
                }
            foreach(var u in a.Units)
                if(u.Ship.Class!=ShipClass.None && !u.IsDead && !u.IsLoaded)
                    ships&=Vector2.Distance(new(u.X,u.Y),p)>rules.Radius+rules.Spawn.ShipGap;
            for(int s=-1;s<=1;s++)
            {
                int k=s*config.TrialSpacing;
                berths&=!live.TouchesCell(config.TrialX+k,config.TrialY-k) &&
                        !live.TouchesCell(config.DeepTrialX+k,config.DeepTrialY-k);
            }
        }
        t.Check(repeat && count>70,"独立种子跨 80 轮复现坐标和持续时间");
        t.Check(spacing && cap,"换点距离和选点次数上限生效");
        t.Check(open && ships && berths,"完整作用圆避开岸线、浮冰、内陆水、原有舰艇与沉船演示位置");
        var off=Map(Rules("Enabled=no"));
        t.Check(off.Sea is {Gyres:null,Gyre:null},"关闭刷新总开关不留固定吸力或涡眼");
        var fixedEye=Map(Rules("Randomize=no"));
        Advance(fixedEye,30);
        t.Check(fixedEye.Sea!.Gyres==null && fixedEye.Sea.Gyre?.Center==new Vector2(config.GyreX+.5f,config.GyreY+.5f),
            "固定模式仍可按原图坐标验收受力");
        var noWater=fixture();
        FrontierMap.StartGyres(noWater,config,cells,rules,(_,_)=>true);
        Advance(noWater,62);
        t.Check(noWater.Sea!.Gyres is {CandidateCount:0,Checks:0,Phase:GyrePhase.NoWater} && noWater.Sea.Gyre==null,
            "只有内陆水时不选点、不轮询全图");
        var never=Map(Rules("Chance=0\nGapMin=0\nGapMax=0"));
        Advance(never,91);
        t.Check(never.Sea!.Gyre==null && never.Sea.Gyres is {Checks:0,Number:0,Remaining:>0},"概率为零不会逐帧尝试");
        var blocked=Map(Rules("ShipGap=100\nAttempts=2\nRetry=3"));
        t.Check(blocked.Sea!.Gyre==null && blocked.Sea.Gyres is {Checks:2,Phase:GyrePhase.Blocked,Remaining:3},
            "已有舰队覆盖所选海域时放弃生成，等待重试");
        var liveWorld=Map(Rules("LifeMin=3\nLifeMax=3\nGapMin=1\nGapMax=1\nFade=0"));
        var sea=liveWorld.Sea!;
        var home=sea.Gyre!.Center;
        var large=liveWorld.Spawn("dred",Scenario.PlayerOwner,home.X-.6f,home.Y,2);
        var small=liveWorld.Spawn("hyd",Scenario.PlayerOwner,home.X+.6f,home.Y,2);
        Advance(liveWorld,7);
        t.Check(sea.Gyre.Captured==2 && sea.Gyre.Affected==2 && small.GyreExposure>0,"调试数据按实际受流和内圈状态计数");
        Advance(liveWorld,56);
        t.Check(small.LostInGyre && small.LossEye==home+new Vector2(.5f) && !large.IsDead && large.GyreStrength>0,"沉没时锁定原涡眼");
        Advance(liveWorld,29);
        t.Check(sea.Gyre==null && large.GyreExposure==0 && large.GyreStrength==0 && large.Hp==large.MaxHp,
            "消退后大船无损脱困，恢复动力");
        var free=new Vector2(large.X,large.Y);
        Advance(liveWorld,33);
        t.Check(sea.Gyre!=null && sea.Gyre.Center!=home && small.LossEye==home+new Vector2(.5f) &&
            Vector2.DistanceSquared(new(large.X,large.Y),free)<.01f,"下一处涡眼不牵移上一处的残影和脱困舰艇");
        var instant=Map(Rules("GapMin=0\nGapMax=0\nLifeMin=1\nLifeMax=1\nFade=0"));
        var prior=instant.Sea!.Gyre!.Center;
        var destroyer=instant.Spawn("dest",Scenario.PlayerOwner,prior.X,prior.Y,2);
        Advance(instant,24);
        bool trapped=destroyer.GyreExposure>0;
        Advance(instant,8);
        t.Check(trapped && instant.Sea.Gyres!.Number==2 && destroyer.GyreStrength==0 && destroyer.GyreExposure==0 && !destroyer.IsDead,
            "零间隔换点不会把受困时间带到下一处");
        const string travel="LifeMin=100\nLifeMax=100\nFade=1\nGapMin=2\nGapMax=2\n[GyreDrift]\n";
        const string quick="Chance=100\nHoldMin=.8\nHoldMax=1.2\nSpeedMin=.6\nSpeedMax=.7\nDistanceMin=2\nDistanceMax=3\nRange=7";
        var options=Rules(travel+quick);
        var moving=Map(options);
        var twin=Map(options);
        var ocean=moving.Sea!;
        var route=ocean.Gyres!;
        var eye=ocean.Gyre!;
        var start=eye.Center;
        var before=start;
        bool stopped=false,travelled=false,exact=true,within=true,clear=true,projected=true,waited=true,paused=false,curved=false;
        int stops=0,starts=0;
        float top=0,farthest=0;
        var legStart=start;
        var midway=start;
        for(int i=0;i<2985;i++)
        {
            Advance(moving,1);Advance(twin,1);
            var p=eye.Center;
            float step=Vector2.Distance(before,p);
            top=MathF.Max(top,step*30);
            farthest=MathF.Max(farthest,Vector2.Distance(p,start));
            if(route.Drifting && !travelled){starts++;legStart=p;midway=p;}
            if(route.Drifting && Vector2.DistanceSquared(legStart,p)<1)midway=p;
            if(!route.Drifting && travelled)
            {
                var left=midway-legStart;var right=p-legStart;
                curved|=MathF.Abs(left.X*right.Y-left.Y*right.X)>.015f;
                stops++;
            }
            travelled=route.Drifting;
            if(!route.Drifting && stops>0 && p==before)stopped=true;
            waited&=i>=50 || p==start;
            exact&=p==twin.Sea!.Gyre!.Center && route.Drifting==twin.Sea.Gyres!.Drifting &&
                   route.DriftRemaining==twin.Sea.Gyres.DriftRemaining;
            within&=route.Speed<=options.Drift.SpeedMax+.001f && (route.Phase==GyrePhase.Active || step==0);
            projected&=eye.SurfaceCenter==p+new Vector2(.5f) && eye.Local(eye.SurfaceCenter)==Vector2.Zero;
            if(!paused && route.Speed>.2f)
            {
                float left=route.DriftRemaining;
                moving.Update(0);
                paused=eye.Center==p && left==route.DriftRemaining;
            }
            if(step>0)
            {
                for(int y=(int)p.Y-11;y<=(int)p.Y+11;y++)
                for(int x=(int)p.X-11;x<=(int)p.X+11;x++)
                {
                    float dx=MathF.Max(0,MathF.Abs(x+.5f-p.X)-.5f),dy=MathF.Max(0,MathF.Abs(y+.5f-p.Y)-.5f);
                    if(!eye.TouchesCell(x,y) && dx*dx+dy*dy>options.Radius*options.Radius)continue;
                    clear&=moving.IsInside(x,y) && cells[y*moving.Width+x] && moving.TerrainAt(x,y)==TerrainType.Water &&
                        ocean.Speed(x,y,MarineAccess.LargeShip)>0 && !ocean[x,y].Pond && ocean[x,y].ChannelEdges==0;
                }
            }
            before=p;
        }
        Console.WriteLine($"Gyre drift: moves={route.Moves} starts={starts} stops={stops} maxRange={farthest:F3} speed={top:F3} clear={clear} repeat={exact} curved={curved}");
        t.Check(eye==ocean.Gyre && stopped && waited && route.Moves>=3 && stops==route.Moves && curved,
            "同一涡眼先停留再沿弧线漂移，减速停留后可再次起漂");
        t.Check(exact && paused,"漂移路径按独立种子复现，暂停对局时保持原位和剩余时长");
        t.Check(within && top<=.702f && top>.59f && farthest<=7.001f && farthest>1.9f,"限速、漂移半径、渐入和消退静止生效");
        t.Check(projected && clear,"逐帧核验移动中的吸力、水面投影、岸滩与暗礁边界");
        var last=eye.Center;
        Advance(moving,19);
        t.Check(ocean.Gyre==null && route is {Drifting:false,Speed:0,DriftRemaining:0} &&
            route.PreviousCenter==last,"消退时清空漂移状态，记录实际终点");
        Advance(moving,62);
        t.Check(ocean.Gyre is {} renewed && renewed.Center==renewed.Origin && Vector2.Distance(renewed.Center,last)>=options.Spawn.MinShift,
            "漂移后重新出现的位置满足与上一终点的间距");
        foreach(string disable in new[]{"Enabled=no","Chance=0","Range=.25"})
        {
            var stay=Map(Rules(travel+quick+"\n"+disable));
            Advance(stay,600);
            t.Check(stay.Sea!.Gyres is {Moves:0,Drifting:false} && stay.Sea.Gyre!.Center==stay.Sea.Gyre.Origin,
                "关闭、零概率或无安全航程时原地停留 "+disable);
        }
        var towing=Map(options);
        var tracked=towing.Sea!.Gyre!;
        var dread=towing.Spawn("dred",Scenario.PlayerOwner,start.X-.6f,start.Y,2);
        var hyd=towing.Spawn("hyd",Scenario.PlayerOwner,start.X+.6f,start.Y,2);
        Advance(towing,480);
        float miss=Vector2.Distance(tracked.Center,new(dread.X,dread.Y));
        t.Check(towing.Sea.Gyres!.Moves>0 && !dread.IsDead && dread.Hp==dread.MaxHp && miss<options.Core &&
            hyd.LostInGyre && hyd.LossEye==tracked.SurfaceCenter,"漂移时小型船卷入，重型船围绕移动中心受困");
        towing.Sea.Gyres.RequestRefresh();
        Advance(towing,240);
        t.Check(towing.Sea.Gyre!=tracked && hyd.LossEye==tracked.SurfaceCenter && dread.GyreStrength==0,
            "强制换点后残影留在原涡眼，原受困舰船脱离");
        var limits=Rules("[GyreDrift]\nHoldMin=0\nHoldMax=.1\nDistanceMin=4\nDistanceMax=2\nSpeedMin=NaN\nBend=100\nAttempts=0");
        t.Check(GyreDriftRules.Settings.Length==11 && limits.Drift is {HoldMin:.25f,HoldMax:.25f,DistanceMax:4,SpeedMin:.35f,Bend:60,Attempts:1},
            "共用漂移参数定义，异常值回退并约束上下界");
        var layered=Rules("GapMin=9\nGapMax=2\nLifeMin=4\nSeed=2147483647");
        layered.Apply(UnitRules.ParseSections("[GyreSpawn]\nAttempts=-7\nFirstDelay=NaN\nLifeMax=2\nFade=-12\nSeed=1.2"));
        t.Check(layered.Spawn is {Seed:int.MaxValue,FirstDelay:0,LifeMin:4,LifeMax:4,GapMax:9,Fade:0,Attempts:1},
            "随机刷新配置分层覆盖、异常值回退与上下界约束");
        t.Check(GyreSpawnRules.Settings.Length==18 && Rules("").Spawn.Seed!=Rules("Seed=102").Spawn.Seed,
            "面板与游戏共用 18 个刷新参数定义");
        Console.WriteLine($"Gyre rotation: {count}/80 eyes, matched={repeat} water={open} shipClear={ships} berths={berths}");
    }

    internal static void Live(TestRunner t,Func<GameWorld> fixture,FrontierRules config,bool[] cells)
    {
        const string beta="rulesmd.beta.ini";
        string Read(string file)=>File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"rules",file));
        var w=fixture();
        var sea=w.Sea!;
        int resets=0;
        void Restart(){resets++;FrontierMap.StartGyres(w,config,cells,NavalRules.Active);}
        var session=new FrontierStudio(w,config,null,Read){RestartGyres=Restart};
        var original=Read(beta);
        int revision=0;
        void Apply(string? text)
        {
            var frame=new StudioFrame(++revision,new());
            if(text!=null)frame.Tables[beta]=text;
            var result=session.Apply(frame);
            t.Check(result.Accepted,"前哨实时调试 · "+result.Message);
        }
        string Field(string text,string section,string key,string value)
        {
            string prefix="["+section+"]";
            int pos=text.IndexOf(prefix,StringComparison.Ordinal);
            string needle="\n"+key+"=";
            int start=text.IndexOf(needle,pos,StringComparison.Ordinal)+needle.Length;
            int end=text.IndexOfAny(['\n','\r'],start);
            return text[..start]+value+text[end..];
        }
        bool supported=GyreSpawnRules.Settings.All(s=>StudioProtocol.Live(beta,GyreSpawnRules.Section,s.Name)) &&
            GyreDriftRules.Settings.All(s=>StudioProtocol.Live(beta,GyreDriftRules.Section,s.Name));
        t.Check(supported && !StudioProtocol.Live(beta,"Frontier","StudioLive"),"漩涡 29 项实时可调，仍禁止开启调试权限");
        string settings=Field(original,"GyreSpawn","Seed","84873");
        Apply(settings);
        var cycle=sea.Gyres!;
        var eye=sea.Gyre!;
        t.Check(resets==1 && cycle.Seed==84873 && eye!=null,"前哨实时调试按种子重选涡眼");
        if(eye==null)return;
        var hold=Field(settings,"GyreDrift","Enabled","no");
        Apply(hold);
        for(int i=0;i<480;i++)w.Update(1f/30);
        t.Check(sea.Gyre==eye && eye.Center==eye.Origin && !cycle.Drifting && cycle.DriftRemaining==0,
            "关闭漂移保留原位置");
        var accelerated=Field(Field(settings,"GyreDrift","Chance","100"),"GyreDrift","HoldMax","3.5");
        Apply(accelerated);
        for(int i=0;i<480 && !cycle.Drifting;i++)w.Update(1f/30);
        for(int i=0;i<45;i++)w.Update(1f/30);
        t.Check(resets==1 && sea.Gyre==eye && cycle.Drifting && eye.Center!=eye.Origin,"恢复漂移原地起步");
        float remaining=cycle.Remaining,motion=cycle.DriftRemaining;
        Apply(Field(accelerated,"Weather.View","LensStrength","0.543"));
        t.Check(resets==1 && sea.Gyre==eye && cycle.Remaining==remaining && cycle.DriftRemaining==motion &&
            cycle.Drifting,"其他调试项不打断当前路线与生命周期");
        t.Check(GyreAudioRules.Settings.All(s=>StudioProtocol.Live(beta,GyreAudioRules.Section,s.Name)),
            "全部漩涡音效字段支持五境前哨临时调试");
        var mix=Field(Field(accelerated,"GyreAudio","Enabled","no"),"GyreAudio","Surface","0.415");
        Apply(mix);
        t.Check(eye.Rules.Audio is {Enabled:false,Surface:.415f} && resets==1 && sea.Gyre==eye &&
            cycle.Remaining==remaining && cycle.DriftRemaining==motion && cycle.Drifting,
            "即时调音保持涡眼位置、剩余时间与路线");
        Apply(accelerated);
        t.Check(eye.Rules.Audio.Enabled && eye.Rules.Audio.Surface!=.415f && resets==1,"撤回即时调音");
        Apply(Field(accelerated,"SeaGyre","Pull","3.45"));
        t.Check(eye==sea.Gyre && eye.Rules.Pull==3.45f && cycle.Drifting,"实时调节吸力不重选址");
        var disabled=Field(settings,"GyreSpawn","Enabled","no");
        Apply(disabled);
        t.Check(sea.Gyre==null && sea.Gyres==null && resets==2,"关停涡眼立即清除作用区");
        Apply(null);
        t.Check(resets==3 && sea.Gyres!=null && original==Read(beta),"撤销试验局参数，正式文件未改动");
    }
}
#endif
