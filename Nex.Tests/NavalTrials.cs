#if NEX_BETA
using System;
using System.Linq;
using System.Numerics;
using Nex.App;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static class NavalTrials
{
    private static void RunFor(GameWorld w,float seconds,Action? after=null)
    {
        for (int i=0;i<(int)MathF.Round(seconds*30);i++) { w.Update(1f/30); after?.Invoke(); }
    }
    public static void Run(TestRunner t)
    {
        var merged=new NavalRules();
        merged.Apply(UnitRules.ParseSections("[ShipWeights]\nProbe=2\n[SeaGyre]\nMediumAt=3\nSmall.Variant=2\nSmall.TurnRate=2"));
        merged.Apply(UnitRules.ParseSections("[SeaGyre]\nRadius=1\nCore=200\nSwirl=NaN\nSmall.SinkAfter=.2"));
        t.Check(merged.Classify("probe",8).Class==ShipClass.Small && merged.Classify("new",3).Class==ShipClass.Medium &&
            merged.Classify("new",5).Class==ShipClass.Large && merged.Variant(ShipClass.Small,2)==2 &&
            merged[ShipClass.Small] is {SinkAfter:.2f,TurnRate:2} &&
            merged.Radius==3 && merged.Core==2.5f && float.IsFinite(merged.Swirl),"海流规则分层覆盖、边界和新船回退");
        LossPlans(t);
        Endings(t);
        if(Ra2AssetLibrary.FindGameDirectory() is not {} dir) return;
        using var library=Ra2AssetLibrary.Open(dir);
        var cfg=new FrontierRules();
        Ra2Game.LoadRules(library,s=>cfg=cfg.Apply(s));
        var data=OriginalUnits.Active!;
        string[] small=["hyd","tug","lcrf","cdest"],medium=["sapc","sub","dest"],large=["aegis","vlad","dred","cruise","carrier"];
        var naval=data.Entries.Select(r=>r.Type).Where(k=>UnitRules.Get(k)?.Naval==true).Order().ToArray();
        Console.WriteLine("Naval profiles: "+string.Join(", ",naval.Select(k=>k+"="+NavalRules.Active.Classify(k,UnitRules.Get(k)!.Weight))));
        foreach (string id in small.Concat(medium).Concat(large).Concat(["sqd","dlph"]))
        {
            var tier=small.Contains(id)?ShipClass.Small:medium.Contains(id)?ShipClass.Medium:large.Contains(id)?ShipClass.Large:ShipClass.None;
            t.Check(UnitRules.Get(id) is { Naval:true } r && NavalRules.Active.Classify(id,r.Weight).Class==tier,"船只或水生生物分类 "+id);
        }
        t.Check(naval.All(id=>id is "dlph" or "sqd" || NavalRules.Active.Classify(id,UnitRules.Get(id)!.Weight).Class!=ShipClass.None),
            "规则表中的全部舰船均有吨位");
        TileSetCatalog Load(string ini,string ext)=>TileSetCatalog.Load(library,ini,ext)??TileSetCatalog.Load(library,"temperat.ini",ext)!;
        TileSetCatalog[] sets=[Load("desert.ini",".des"),Load("temperat.ini",".tem"),Load("snow.ini",".sno")];
        var map=FrontierMap.Generate(sets,new FrontierCity(sets[1]),cfg,out _,new());
        const int n=FrontierMap.Width;
        var cells=new bool[n*n];
        var terrain=new TerrainType[n*n];
        Array.Fill(terrain,TerrainType.Rock);
        foreach (var c in map.Tiles)
        {
            cells[c.Y*n+c.X]=true;
            var catalog=sets[FrontierMap.Zone(c.X,c.Y)];
            if (catalog.TryResolveTile(c.TileIndex,out int set,out _))
                terrain[c.Y*n+c.X]=set==catalog.WaterSet ? TerrainType.Water : set==catalog.CliffSet?TerrainType.Rock:TerrainType.Clear;
        }
        GameWorld Scene(string? ini=null)
        {
            var w=new GameWorld(n,n);
            for (int i=0;i<terrain.Length;i++) w.FillTerrain(i%n,i/n,1,1,terrain[i]);
            w.Vortex.LimitTo(cells);
            var sea=w.PrepareSea(cells);
            FrontierMap.PrepareViews(w,cfg with {Fleet=false});
            var fixedRules=new NavalRules();
            fixedRules.Apply(UnitRules.ParseSections("[GyreSpawn]\nRandomize=no"));
            FrontierMap.StartGyres(w,cfg,cells,fixedRules);
            if (ini!=null)
            {
                var rules=new NavalRules();
                rules.Apply(UnitRules.ParseSections("[SeaGyre]\n"+ini));
                sea.SetGyre(sea.Gyre!.Center,rules);
            }
            return w;
        }
        GyreAudioTests.Run(t,()=>Scene(),cfg,cells);
        GyreCycleTests.Run(t,()=>Scene(),cfg,cells);
        GyreCycleTests.Live(t,()=>Scene(),cfg,cells);
        Ra2Game.LoadRules(library);
        var world=Scene();
        var site=world.Sea!.Gyre!;
        var fixture=Scene();
        FrontierMap.PrepareViews(fixture,cfg);
        foreach (bool dark in new[]{false,true})
        for(int j=-1;j<=1;j++)
        {
            int x=(dark?cfg.DeepTrialX:cfg.TrialX)+j*cfg.TrialSpacing;
            int y=(dark?cfg.DeepTrialY:cfg.TrialY)-j*cfg.TrialSpacing;
            var sea=fixture.Sea!;
            t.Check(sea.KindAt(x,y)==(dark?WaterKind.Ocean:WaterKind.Coastal) &&
                sea.Speed(x,y,MarineAccess.LargeShip)>0 && Vector2.Distance(new(x+.5f,y+.5f),site.Center)>site.Rules.Radius
                && !fixture.Units.Any(u=>!u.IsAirTarget && Vector2.DistanceSquared(new(u.X,u.Y),new(x+.5f,y+.5f))<1),
                $"演示水格水深正确、避开原有船位和涡眼 {dark} {j}");
        }
        var center=site.Center;
        t.Check(site.Local(center+new Vector2(.5f))==Vector2.Zero && site.TouchesCell(cfg.GyreX,cfg.GyreY) &&
            !site.TouchesCell(cfg.GyreX+20,cfg.GyreY),"黑涡眼投影、模拟中心与可见半径一致");
        Unit Boat(GameWorld w,string type,float x=0,float y=0)=>w.Spawn(type,Scenario.PlayerOwner,center.X+x,center.Y+y,2);
        float Range(Unit ship)=>Vector2.Distance(new(ship.X,ship.Y),center);
        foreach (string type in small.Concat(medium).Concat(large))
        {
            var trial=Scene();
            var boat=Boat(trial,type,4,1);
            Unit? cargo=null;
            if (boat.CargoCapacity>0)
            {
                cargo=trial.Spawn("gi",Scenario.PlayerOwner,boat.X,boat.Y,1);
                cargo.EnterTransport(boat);
                boat.Cargo.Add(cargo);
            }
            if (boat.IsSubmarine && !boat.DiveRequested) boat.ToggleDive();
            float nearest=Range(boat);
            RunFor(trial,13,()=>nearest=Math.Min(nearest,Range(boat)));
            bool sinks=!large.Contains(type);
            t.Check(nearest<site.Rules.Core && boat.IsDead==sinks && boat.LostInGyre==sinks &&
                (sinks || boat.Hp==boat.MaxHp) && (cargo==null || cargo.IsDead && boat.Cargo.Count==0),
                $"五境前哨逐船验证 {type}，最近 {nearest:F2}，沉没 {boat.IsDead}，载员 {cargo?.IsDead}");
        }
        var a=Boat(world,cfg.SmallHull,-4,4);
        var b=Boat(world,cfg.MediumHull,4,-4);
        var deck=world.Units.FirstOrDefault(u=>u.HomeCarrierId==b.Id && u.IsSpawned);
        var c1=Boat(world,cfg.LargeHull,4,4);
        var outside=Boat(world,"hyd",12,-9);
        var bio=Boat(world,"dlph",-5,-2);
        float smallAt=0,mediumAt=0,minDistance=100;
        RunFor(world,15,()=>{
            if (a.IsDead && smallAt==0) smallAt=world.MatchSeconds;
            if (b.IsDead && mediumAt==0) mediumAt=world.MatchSeconds;
            if (!b.IsDead) minDistance=Math.Min(minDistance,Vector2.Distance(new(b.X,b.Y),new(c1.X,c1.Y)));
        });
        Console.WriteLine($"Frontier @ {center} hyd={smallAt:F2}s r={Range(a):F2}, dest={mediumAt:F2}s r={Range(b):F2}, dred={Range(c1):F2} hp={c1.Hp}, gap={minDistance:F2}");
        t.Check(a.LostInGyre && b.LostInGyre && mediumAt>smallAt && smallAt>1,"同一漩涡小船先沉、中船滞留后沉");
        t.Check(deck is {IsDead:true,SankOnDeck:true},"停在驱逐舰上的反潜机随舰沉没，海面无独立残骸");
        t.Check(!c1.IsDead && c1.Hp==c1.MaxHp && Range(c1)<site.Rules.Core && minDistance>.3f,"大船完整困在眼内，船体不重叠");
        t.Check(outside.GyreStrength==0 && bio.GyreStrength==0 && !bio.IsDead,"外圈与海洋生物无船体受力");
        world.OrderMove(c1,center.X+10,center.Y-10);
        RunFor(world,9);
        t.Check(c1.Hp==c1.MaxHp && Range(c1)<site.Rules.Core,"大船下达移动仍只困住，不丢血");
        world.DamageUnit(c1,c1.MaxHp);
        t.Check(c1.IsDead && !c1.LostInGyre,"受困的大船可被常规火力击沉");
        var escape=Scene();
        var mediumBoat=Boat(escape,"dest",1,0);
        RunFor(escape,1.5f);
        escape.OrderMove(mediumBoat,center.X+11,center.Y-9);
        RunFor(escape,10);
        Console.WriteLine($"Escape r={Range(mediumBoat):F2} exposure={mediumBoat.GyreExposure:F2} state={mediumBoat.State}");
        t.Check(!mediumBoat.IsDead && mediumBoat.GyreExposure==0 && Range(mediumBoat)>site.Rules.Core,"及时反向开动的驱逐舰脱困");
        var off=Scene("Enabled=no");
        var unaffected=Boat(off,"hyd",1,0);
        RunFor(off,3);
        t.Check(!unaffected.IsDead && Range(unaffected)==1,"INI 关闭后不再吸入或沉没");
        var guarded=Scene();
        var protectedBoat=Boat(guarded,"hyd",1);
        protectedBoat.IsInvulnerable=true;
        RunFor(guarded,4);
        t.Check(!protectedBoat.IsDead && protectedBoat.Hp==protectedBoat.MaxHp,"漩涡服从防护状态");
        var quiet=Scene("AffectSubmerged=no");
        var sub=Boat(quiet,"sub",1);
        if (!sub.DiveRequested) sub.ToggleDive();
        RunFor(quiet,9);
        t.Check(sub.IsSubmerged && !sub.IsDead && sub.GyreStrength==0 && sub.GyreExposure==0,"配置排除下潜艇只");
        var tuned=Scene("Small.SinkAfter=.2\nAffectHover=no");
        var quick=Boat(tuned,"hyd",.2f);
        var hover=Boat(tuned,"lcrf",2);
        RunFor(tuned,.3f);
        t.Check(quick.LostInGyre && !hover.IsDead && hover.GyreStrength==0,"自定义内圈秒数与气垫艇排除生效");
        var bank=Scene();
        var near=Boat(bank,"lcrf",2);
        bank.FillTerrain((int)center.X-4,(int)center.Y+1,10,1,TerrainType.Clear);
        bool dry=false;
        RunFor(bank,3,()=>dry|=bank.TerrainAt((int)near.X,(int)near.Y)!=TerrainType.Water);
        t.Check(near.GyreStrength>0 && !dry,"两栖船受水流影响但不被拉上陆地");
        var fleet=Scene();
        var light=Boat(fleet,"hyd",5,1);
        var heavy=Boat(fleet,"dred",-5,-1);
        RunFor(fleet,.8f);
        t.Check(Range(light)<Range(heavy) && MathF.Abs(light.Y-center.Y-1)>.3f,"轻艇牵引更强且绕心旋转");
        var locked=Scene("Medium.Thrust=0\nMedium.SinkAfter=2");
        var trapped=Boat(locked,"dest",.6f);
        RunFor(locked,.5f);
        locked.OrderMove(trapped,center.X+11,center.Y-9);
        RunFor(locked,3);
        t.Check(trapped.LostInGyre,"降低中舰舵效与存活时间的配置实际改变脱困结果");
    }

    private static void Endings(TestRunner t)
    {
        var tuning=new ShipSinking().Read(UnitRules.ParseSections(
            "[ShipSinking]\nDeepFade=yes\nDeepFadeStart=.35\nDeepDrop=6.5\n"));
        t.Check(tuning.DeepFade && tuning.DeepDrop==6.5f && tuning.DeepFadeStart==.35f &&
            !tuning.Read(UnitRules.ParseSections("[ShipSinking]\nDeepFade=no\n")).DeepFade,
            "深海开关、淡出起点、下潜距离可分别配置");
        var ocean=new WaterTile(WaterKind.Ocean,15,15,15,15);
        t.Check(Ra2Game.DeepSeaBand(ocean,false) && Ra2Game.DeepSeaBand(ocean with {Kind=WaterKind.Deep},false) &&
            !Ra2Game.DeepSeaBand(ocean with {Kind=WaterKind.Coastal},false) &&
            !Ra2Game.DeepSeaBand(ocean with {Kind=WaterKind.Shallow},false) &&
            !Ra2Game.DeepSeaBand(ocean with {Pond=true},false) && !Ra2Game.DeepSeaBand(ocean,true),
            "深海和大洋淡出，浅海、中海、内陆水面不误判为深渊");
        t.Check(Ra2Game.DeepSeaBand(ocean,false,.78f) && !Ra2Game.DeepSeaBand(ocean,false,.779f)
            && !Ra2Game.DeepSeaBand(ocean,true,.92f),"陆架分段和水深提示使用同一深渊边界");
        var rules=new BreakupRules();
        var pool=new BottomBursts();
        pool.Reset(rules);
        var shape=HullProfile.FromDimensions(2.6f,.74f,4);
        var flat=new ShipMotion(0,0,0,0,0,1,0);
        var spot=new Vector2(12,7);
        var patterns=new System.Collections.Generic.HashSet<string>();
        var labels=new System.Collections.Generic.HashSet<string>();
        var lastHull=new HullResponse();
        foreach(var tier in new[]{ShipClass.Small,ShipClass.Medium,ShipClass.Large})
        for(int id=0;id<3;id++)
        {
            var bed=new HullResponse(tuning);
            var deep=new HullResponse(tuning);
            var profile=new ShipLoss(tier,id+1,id==0);
            pool.Emit(1,true,spot,shape,bed,3,id);
            bool correct=pool.Count==0,partlyVisible=false,falling=true;
            float prev=1,priorHeight=0;
            for(int k=0;k<1200 && bed.Flooding<1;k++)
            {
                bed.Step(flat,shape,1f/60,0,k==0?.8f:0,.8f,true,0,profile);
                deep.Step(flat,shape,1f/60,0,k==0?.8f:0,.8f,true,0,profile with {Deep=true});
                bed.RestOnBed(3f,-.25f);
                deep.RestOnBed(3f,-.25f);
                partlyVisible|=deep.Visibility is >.04f and <.94f;
                correct&=bed.Visibility==1 && bed.Current.Heave>=-2.7501f &&
                    deep.Visibility>=0 && deep.Visibility<=prev && deep.Flooding==bed.Flooding;
                if(deep.Flooding>.51f)falling&=deep.Current.Heave<=priorHeight+.001f;
                priorHeight=deep.Current.Heave;
                prev=deep.Visibility;
            }
            pool.Emit(71,false,spot,shape,deep,3,id);
            t.Check(correct && falling && partlyVisible && deep.Flooding==1 && deep.Visibility==0 &&
                deep.Current.Heave<=-6.499f && pool.Count==0 && bed.Current.Heave==-2.75f,
                $"深海渐隐、跳过海床及爆炸 {tier}/{id+1}");
            pool.Emit(72,true,spot,shape,bed,3,id);
            var b=pool.Live[0];
            var pulses=Enumerable.Range(0,b.PulseCount).Select(b.Pulse).ToArray();
            patterns.Add(string.Join("|",pulses.Select(p=>p.ToString())));
            labels.Add(BottomBurst.Name(tier,b.Variant));
            t.Check(b.Class==tier && b.Variant==id+1 && b.Age==0 && b.Center==spot && b.Depth==2.75f &&
                b.Seconds==rules[tier].Seconds && pulses[0].Delay==0 &&
                pulses.All(p=>p.Power>0 && p.Delay>=0 && p.Delay<1 && float.IsFinite(b.Origin(p).X+b.Origin(p).Y)),
                $"海床触底位置、爆点与时序 {tier}/{id+1}");
            bool jets=true;
            foreach (var pulse in pulses)
            {
                var start=b.SprayPhase(pulse,rules.SplashDelay);
                var middle=b with {Age=b.Seconds*(pulse.Delay+b.SurfaceDelay(1)+.14f)};
                jets&=start<0 && middle.SprayPhase(pulse,1) is >0 and <1 &&
                    (b with {Age=b.Seconds}).SprayPhase(pulse,1)>=.9999f &&
                    (b with {Depth=b.Depth+1}).SurfaceDelay(1)>b.SurfaceDelay(1);
            }
            t.Check(jets && (int)b.Splash==(int)tier+1,$"水柱随爆点与水深延迟，先起后落 {tier}/{id+1}");
            pool.Advance(b.Seconds*.5f);
            bool active=pool.Count==1 && pool.Live[0].Phase==.5f;
            pool.Advance(b.Seconds*.5f);
            t.Check(active && pool.Count==0,$"短效按时回收 {tier}/{id+1}");
            lastHull=bed;
        }
        t.Check(patterns.Count==9 && labels.Count==9,"三档九套爆点组合与演示名称各不相同");
        t.Check(!System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<BottomBurst>(),
            "水下爆炸不持有单位、甲板、模型或纹理引用");
        var cfg=new BreakupRules();
        cfg.Apply(UnitRules.ParseSections("[ShipBreakup]\nLarge.Variant=2\nLarge.Seconds=1.4\nLarge.Radius=1.9\n"));
        cfg.Apply(UnitRules.ParseSections("[ShipBreakup]\nLimit=4\nSplashScale=0\nSplashDelay=4\nMedium.Radius=NaN\nSmall.Variant=-1\n"));
        t.Check(cfg.SplashScale==0 && cfg.SplashDelay==2,"爆炸水花独立关闭和传播延迟限制");
        pool.Reset(cfg);
        for(int id=0;id<10000;id++) pool.Emit(id,false,spot,shape,lastHull,3,0);
        t.Check(pool.Count==4 && pool.Live[0].Id==9996 && pool.Live[3].Id==9999 &&
            pool.Live[3].Variant==2 && pool.Live[3].Seconds==1.4f && pool.Live[3].Radius==1.9f &&
            cfg[ShipClass.Medium].Radius==rules[ShipClass.Medium].Radius && cfg[ShipClass.Small].Variant==0,
            "一万次触底只保留最近四个短效，分层设置和异常值回退生效");
        pool.Reset(cfg);
        t.Check(pool.Count==0,"换图清空短效");
        cfg.Apply(UnitRules.ParseSections("[ShipBreakup]\nEnabled=no\n"));
        pool.Reset(cfg);
        pool.Emit(1,true,spot,shape,lastHull,3,1);
        t.Check(pool.Count==0,"关闭触底爆炸不留残骸或待播记录");
        pool.Reset(rules);
        long before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<10000;i++)
        {
            pool.Emit(i,true,spot,shape,lastHull,3,i);
            pool.Advance(1f/60);
        }
        long allocated=GC.GetAllocatedBytesForCurrentThread()-before;
        Console.WriteLine($"Burst pool: 10000 updates, live={pool.Count}, allocated={allocated} B");
        t.Check(pool.Count==rules.Limit && allocated==0,"持续触底时短效池固定容量，预热后更新路径零托管分配");
        pool.Advance(9);
        t.Equal(0,pool.Count,"大批量舰艇沉没后无常驻爆炸");
    }

    private static void LossPlans(TestRunner t)
    {
        var rules=new NavalRules();
        var variants=new System.Collections.Generic.HashSet<(int,int,int)>();
        var flat=new ShipMotion(0,0,0,0,0,1,0);
        var shape=new HullProfile(1.5f,.45f,1);
        foreach(var tier in new[]{ShipClass.Small,ShipClass.Medium,ShipClass.Large})
        for(int id=0;id<3;id++)
        {
            var p=new ShipLoss(tier,rules.Variant(tier,id),false);
            var pose=p.Apply(flat,shape,.54f,-1);
            variants.Add(((int)(pose.Pitch*100),(int)(pose.Roll*100),(int)(pose.Heave*100)));
            var h=new HullResponse();
            bool finite=true;
            float duration=new ShipSinking().Duration(shape);
            for(int k=0;k<MathF.Ceiling(duration*60)+2;k++)
            {
                var m=h.Step(flat,shape,1f/60,0,k==0?.9f:0,.8f,true,0,k==0?p:default);
                finite&=float.IsFinite(m.Heave+m.Roll+m.Pitch) && MathF.Abs(m.Orientation.GetDeterminant()-1)<.0001f;
            }
            t.Check(p.Variant==id+1 && finite && h.Loss==p && h.SinkDuration==duration && h.Flooding==1 && h.Current.Heave < -3 &&
                p.Apply(flat,shape,0,1)==flat && (p with {Whirlpool=true}).Apply(flat,shape,.54f,-1)!=pose,
                $"三维姿态、旋沉与回收 {tier} {id+1}");
        }
        t.Equal(9,variants.Count,"九套沉没曲线有独立的纵倾、横摇和吃水");
    }
}
#endif
