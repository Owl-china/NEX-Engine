#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class MotionIntegrationTests
{
    private static void Load(string ini) => MotionBindings.Apply(UnitRules.ParseSections(ini));

    public static void Run(TestRunner t)
    {
        Ra2Game.LoadRules(null);
        try
        {
            CheckPresets(t);
            CheckAirDefense(t);
            CheckSkill(t);
            CheckContact(t);
        }
        finally { Ra2Game.LoadRules(null); }
    }

    private static void CheckPresets(TestRunner t)
    {
        var w = new GameWorld(64,64);
        var v3 = w.Spawn("v3",0,8,12,1);
        var dread = w.Spawn("dred",0,8,30,1);
        var media = AlliedPresentation.Active;
        t.Check(v3.Projectile?.Name=="V3Rocket" && MotionBindings.HasPath(v3.Projectile.Name),"V3 实战弹体绑定");
        t.Check(dread.Projectile?.Name=="DreadMissileProj" && MotionBindings.HasPath(dread.Projectile.Name),"无畏级实战弹体绑定");
        t.Check(media.Weapon("DredLauncher") is { Hidden:false,SilentHit:false,Projectile:"DreadMissileProj" } &&
            media.Weapon("V3Launcher") is {Hidden:false,Projectile:"V3Rocket"},"发射器不再遮蔽模型及命中");
        t.Check(MotionBindings.HasPath("AAHeatSeeker") && MotionBindings.HasPath("AAHeatSeeker2"),"防空弹型号");
        t.Check(!MotionBindings.HasPath("CannonShell") && !MotionBindings.HasInterceptors,"旧炮弹与拦截默认值");

        var top = w.Spawn("amcv",1,22,12,0,5000);
        var bottom = w.Spawn("amcv",1,24,30,0,5000);
        w.OrderAttack(new[]{v3},top);
        w.OrderAttack(new[]{dread},bottom);
        // The launch pool staggers shots. Compare at each projectile's own flight phase,
        // and keep the health baseline from before the first missile was launched.
        float startTop=top.Hp,startBottom=bottom.Hp;
        var volley = new HashSet<Shell>();
        var midpoints = new Dictionary<Shell,(float Y,float Altitude)>();
        bool lifted=false,tracked=false;
        for(int i=0;i<500;i++)
        {
            w.Update(.01f);
            foreach(var shot in w.Shells)
            {
                if(shot.Shooter!=v3 && shot.Shooter!=dread)continue;
                bool first=volley.Add(shot);
                if(shot.Shooter==v3)
                {
                    if(first)lifted=shot.Altitude>0 && Math.Abs(shot.X-shot.StartX)<.01f;
                    if(!tracked && shot.MotionProgress>=.5f && shot.MotionProgress<1)
                        tracked=shot.MotionSamples is {Count:>1 and <=24} && shot.MotionSamples[^1].Position==shot.Motion?.Position;
                }
                else if(shot.MotionProgress>=.5f)midpoints.TryAdd(shot,(shot.Y,shot.Altitude));
            }
            if(volley.Count>=3 && !w.Shells.Any(volley.Contains))break;
        }
        var rocket = volley.FirstOrDefault(s=>s.Shooter==v3);
        var pair = volley.Where(s=>s.Shooter==dread).ToArray();
        t.Check(volley.Count==3 && rocket?.Motion!=null && pair.Length==2 && pair.All(s=>s.Motion!=null),"实际发射一枚 V3 和两枚无畏导弹");
        if (rocket==null || pair.Length!=2) return;
        t.Check(lifted,"V3 首段只抬升");
        t.Check(midpoints.Count==2 && MathF.Abs(midpoints[pair[0]].Y-midpoints[pair[1]].Y)>1.4f &&
            pair.All(s=>midpoints[s].Altitude>1),"双弹分向展开");
        t.Check(tracked,"新弹道仅记录真实路径");
        float expectedTop = startTop - rocket.Damage*top.DamageMultiplierFor(rocket.Warhead);
        float expectedBottom = startBottom - pair.Sum(s=>s.Damage*bottom.DamageMultiplierFor(s.Warhead));
        t.EqualFloat(expectedTop,top.Hp,"V3 恰好结算一次");
        t.EqualFloat(expectedBottom,bottom.Hp,"无畏级每弹只结算一次");
        t.Check(volley.All(s=>s.Motion is {Finished:true,ReachedTarget:true}),"三枚弹全部准时到达");

        Load("""
            [Motion.Projectiles]
            V3Rocket=none
            """);
        t.Check(!MotionBindings.HasPath("V3Rocket") && MotionBindings.HasPath("DreadMissileProj"),"逐项禁用不影响其他弹种");
    }

    private static void CheckAirDefense(TestRunner t)
    {
        var w = new GameWorld(48,48);
        void Place(string type,int x,int y)
        {
            var def = BuildingCatalog.Get(type);
            w.PlaceStructure(type,Scenario.PlayerOwner,x,y,def.Width,def.Height,0,true);
        }
        Place(BuildingCatalog.Patriot,10,10);
        Place(BuildingCatalog.PowerPlant,1,1);
        var jet=w.Spawn(ProductCatalog.IntruderType,1,19,10,2,2000);
        jet.TakeOff();
        Shell? missile=null;
        for(int i=0;i<100 && missile?.Motion==null;i++)
        {
            w.Update(.02f);
            missile=w.Shells.FirstOrDefault(s=>s.FiredWeapon=="RedEye2");
        }
        t.Check(missile?.Motion!=null && missile.MotionStartHeight==.84f,"爱国者保留离架高度");
        if (missile?.Motion==null) return;
        var before=missile.MotionAim;
        jet.TeleportTo(20,11);
        w.Update(.03f);
        t.Check(missile.MotionAim != before && missile.MotionAim.Z==jet.Altitude &&
            missile.MotionSamples![0].Aim==before,"追踪移动飞机且保留烟尾历史");
        for(int i=0;i<60 && w.Shells.Contains(missile);i++) w.Update(.02f);
        t.Check(jet.Hp<2000 && missile.Motion.ReachedTarget,"防空实弹抵达目标");
    }

    private static void CheckSkill(TestRunner t)
    {
        var world = new GameWorld(40,40);
        var tank = world.Spawn("htnk",0,10.5f,10.5f,3);
        var panel = SkillCatalog.Load();
        t.Check(!tank.HasMotionSkill && !panel.CanExecute(tank,0,SkillCommand.MotionSkill),"未授权时隐藏位移");
        Load("""
            [Motion.Skills]
            htnk=NexJump
            """);
        t.Check(panel.CanExecute(tank,0,SkillCommand.MotionSkill) && !panel.CanExecute(tank,1,SkillCommand.MotionSkill),"技能授权及阵营");
        t.Check(!world.UseMotionSkill(tank,20,10.5f) && world.UseMotionSkill(tank,14.5f,10.5f),"技能范围");
        world.Update(.3f);
        t.Check(tank.InMotion && tank.MotionHeight>1 && !world.UseMotionSkill(tank,12,10),"跳跃中无法重入");
        for(int i=0;i<12;i++) world.Update(.05f);
        t.Check(!tank.InMotion && Math.Abs(tank.X-14.5f)<.01f && world.MotionCooldown(tank)>0 &&
            !world.UseMotionSkill(tank,12,10),"触地与冷却");
    }

    private static void CheckContact(TestRunner t)
    {
        t.EqualFloat(.4f,GameWorld.EntryTime(Vector3.Zero,new(10,0,0),new(5,0,0),1),"扫掠首次交点");
        t.Check(float.IsPositiveInfinity(GameWorld.EntryTime(Vector3.Zero,new(10,0,0),new(5,0,2),1)),"高差避开");
        Load("""
            [Motion.Projectiles]
            TestPath=TestSweep
            TestChase=TestSlow
            TestOffset=TestOffsetPath
            TestLocked=TestNoUpdate
            [TestOffsetPath]
            Motion.Mode=ReachTarget
            Motion.TargetFLH=2,0,0
            [TestNoUpdate]
            Motion.Mode=ReachTarget
            Motion.OriginNoUpdate=yes
            Motion.HitRadius=.2
            [TestSweep]
            Motion.Mode=ReachTarget
            Motion.CollisionRadius=0.05
            Motion.Interceptable=yes
            [TestSlow]
            Motion.Mode=Speed
            Motion.Speed=1
            [Motion.Impacts]
            TestPush=NexShock
            """);
        var w = new GameWorld(40,40);
        var source = w.Spawn("amcv",0,2,10,0,5000);
        var blocker = w.Spawn("amcv",1,12,10,0,5000);
        var target = w.Spawn("amcv",1,20,10,0,5000);
        var rounds = (List<Shell>)w.Shells;
        Shell Fire(string id,string weapon)
        {
            var shot = new Shell(2,10,30,.1f,target,shooter:source,
                projectile:new ProjectileRule { Name=id, Homing=true, Kind=ProjectileKind.Missile, Trail=true })
                {FiredWeapon=weapon};
            rounds.Add(shot);
            return shot;
        }
        var shot = Fire("TestPath","TestPush");
        w.Update(.1f);
        t.Check(shot.Target==blocker && blocker.Hp<5000 && target.Hp==5000 && shot.X<12,"高速弹命中前方单位，不穿透");
        t.Check(blocker.InMotion,"命中触发位移");
        for(int i=0;i<7;i++) w.Update(.05f);
        t.Check(!blocker.InMotion && blocker.X>13,"击退结束");
        float hp = blocker.Hp;
        Load("""
            [Motion.Interceptors]
            amcv=NexShield
            """);
        Fire("TestPath","Test");
        w.Update(.1f);
        t.Check(rounds.Count==0 && blocker.Hp==hp && target.Hp==5000 && blocker.InterceptReadyAt>w.MatchSeconds,
            "拦截成功不再结算伤害");
        Fire("TestPath","Test");
        w.Update(.1f);
        t.Check(blocker.Hp<hp && target.Hp==5000,"冷却期间无法再次拦截");
        var slow = Fire("TestChase","Test");
        w.Update(.1f);
        t.Check(slow.Target==null && target.Hp==5000 && slow.X<3,"追踪超时不远程伤害");
        var offset = Fire("TestOffset","Test");
        w.Update(.1f);
        t.Check(offset.Target==null && target.Hp==5000 && offset.X>21,"偏移到目标以外时只在实际落点爆炸");
        var locked = Fire("TestLocked","Test");
        w.Update(.04f);
        target.TeleportTo(22,11);
        w.Update(.06f);
        t.Check(locked.Target==null && target.Hp==5000 && locked.X==20,"目标可以躲过锁点炮弹");
        var lost = Fire("TestLocked","Test");
        w.Update(.04f);
        target.TakeDamage(10000);
        w.Update(.06f);
        t.Check(rounds.Count==0 && lost.X==22 && lost.Y==11,"追踪对象死亡保留最后落点");
        target=w.Spawn("amcv",1,23,10,0,5000);
        var old = Fire("Legacy","Test");
        w.Update(.1f);
        t.Check(old.Motion==null && old.Target==target && target.Hp<5000,"不绑定轨迹时保留原命中规则");
    }
}
#endif
