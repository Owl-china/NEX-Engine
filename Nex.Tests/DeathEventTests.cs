#if NEX_BETA
using System;
using System.IO;
using System.Linq;
using Nex.Core;

namespace Nex.Tests;

internal static class DeathEventTests
{
    public static void Run(TestRunner t)
    {
        var prior=DeathEvents.CurrentText;
        var priorConditions=DeathConditions.CurrentText;
        try
        {
            DeathEvents.LoadText("""
                [DeathEvents]
                SuppressWaterImpactAnimations=yes
                [start]
                Trigger=OnDeath
                Animation=death
                Duration=15
                [fall]
                Trigger=OnFallStart
                Sound=fall
                Detach=Tail
                [tail]
                Trigger=OnPartDetach
                Part=Tail
                Animation=tail
                Duration=15
                [height]
                Trigger=OnAltitude
                Altitude=0.15
                Animation=cross
                Duration=15
                [touch]
                Trigger=OnFirstContact
                Animation=touch
                Duration=15
                [bounce]
                Trigger=OnBounce
                Bounce=2
                Animation=second
                Duration=15
                Particles=WingShard
                ParticleCount=3
                [slide]
                Trigger=OnSlide
                Animation=slide
                Count=2
                Interval=0.2
                FollowSlide=yes
                Duration=15
                [water]
                Trigger=OnWaterEntry
                Animation=entry
                Duration=15
                [impact]
                Trigger=OnImpact
                Animation=final
                Duration=15
                [wreck]
                Trigger=OnWreck
                Animation=wreck
                Duration=15
                [expire]
                Trigger=OnWreckExpire
                Delay=0.2
                Animation=expire
                Count=2
                Interval=0.1
                [never]
                Trigger=OnDeath
                Chance=0
                Animation=never
                Duration=15
                """);
            foreach (var invalid in new[]{"Trigger=OnSlide\nChance=2\nSound=test","Trigger=OnBounce\nBounc=1\nSound=x",
                "Trigger=OnDeath\nTarget=ImpactPosition\nWeapon=none","Trigger=OnAltitude\nSound=x",
                "Trigger=OnFallStart\nFollowFall=yes\nFollowSlide=yes\nSound=x"})
            {
                bool rejected=false;
                try { DeathEvents.LoadText("[bad]\n"+invalid); }
                catch (InvalidDataException) { rejected=true; }
                t.Check(rejected,"拒绝错误事件配置，保留上一份有效配置");
            }
            static (GameWorld World, Unit Plane) Flight(CrashKind mode,bool water=false)
            {
                var world=new GameWorld(64,64);
                if (water) world.FillTerrain(0,0,64,64,TerrainType.Water);
                var plane=world.Spawn(ProductCatalog.IntruderType,Scenario.PlayerOwner,32,32,4);
                plane.TakeOff();
                for (int i=0;i<50;i++) world.Update(.05f);
                world.ClearSoundCues();
                plane.SetCrashPreview(mode);
                plane.TakeDamage(plane.MaxHp);
                world.Update(.02f);
                return (world,plane);
            }
            static int Count(GameWorld w,string name)=>w.Effects.Count(e=>e.Anim==name);
            static void Land(GameWorld w,Unit u)
            {
                for (int i=0;i<300 && u.IsCrashing;i++) w.Update(.02f);
            }
            var (w,k)=Flight(CrashKind.Skip);
            t.Check(k.Detached(AirPart.Tail) && Count(w,"tail")==1 && Count(w,"death")==1 &&
                w.SoundCues.Count(c=>c.Name=="fall")==1,"失控事件分离部件并触发一次部件动作和音效");
            t.Check(Count(w,"never")==0 && Count(w,"final")==0,"零概率动作和未发生的撞击不执行");
            Land(w,k);
            t.Check(k.GroundBounces==2 && Count(w,"touch")==1 && Count(w,"second")==1 &&
                Count(w,"cross")==1,"首次接触、指定反弹、重复越过高度分别只触发一次");
            t.Check(Count(w,"final")==1 && Count(w,"wreck")==1 && Count(w,"tail")==1,
                "最终撞击与残骸事件独立执行，部件不重复脱落");
            for (int i=0;i<810 && w.Units.Contains(k);i++) w.Update(.01f);
            t.Check(!w.Units.Contains(k) && Count(w,"expire")==0,"回收残骸时不会提前执行延迟事件");
            w.Update(.21f);
            t.Equal(1,Count(w,"expire"),"残骸移除后延迟动作仍能执行");
            w.Update(.15f);
            t.Equal(2,Count(w,"expire"),"延迟重复次数符合 INI");

            var (skid,h)=Flight(CrashKind.Skid);
            Land(skid,h);
            var slides=skid.Effects.Where(e=>e.Anim=="slide").ToArray();
            t.Check(slides.Length==2 && (slides[0].X!=slides[1].X || slides[0].Y!=slides[1].Y),
                "滑行动作按间隔跟随残骸位置");
            var (sea,a)=Flight(CrashKind.Glide,true);
            Land(sea,a);
            t.Check(Count(sea,"entry")==1 && Count(sea,"final")==1 && !sea.Effects.Any(e=>e.Kind==EffectKind.Explosion),
                "入水动作与撞击动作均执行，并禁用预设地面火球");

            DeathEvents.LoadText("""
                [rescue]
                Trigger=OnDeath
                Units=orca
                ReleasePassengers=yes
                SpawnUnit=gtnk
                [cancel]
                Trigger=OnImpact
                LeaveWreck=no
                """);
            var rescue=new GameWorld(64,64);
            var ship=rescue.Spawn("orca",Scenario.PlayerOwner,32,32,4);
            ship.TakeOff();
            for (int i=0;i<50;i++) rescue.Update(.05f);
            var passenger=rescue.Spawn("gi",Scenario.PlayerOwner,31,32,2);
            passenger.EnterTransport(ship);
            ship.Cargo.Add(passenger);
            ship.TakeDamage(ship.MaxHp);
            rescue.Update(.02f);
            t.Check(!passenger.IsDead && !passenger.IsLoaded && ship.Cargo.Count==0 &&
                rescue.Units.Count(u=>u.Type=="gtnk")==1,"乘客先脱离再结算运输工具损失，同时生成单位");
            Land(rescue,ship);
            t.Check(!rescue.Units.Contains(ship),"关闭已有残骸后按原规则移除");

            DeathConditions.LoadText("""
                [DeathConditions]
                Enabled=yes
                Order=Fire,Nuclear
                [Fire]
                Type=Fixed
                Warhead=Fire
                Modes=A
                [Nuclear]
                Type=Fixed
                Cause=Nuclear
                Modes=A
                """);
            DeathEvents.LoadText("""
                [Flame]
                Trigger=OnFallStart
                Conditions=Laser,Fire
                FollowFall=yes
                Count=2
                Interval=0.15
                Animation=flame
                Duration=5
                [Delay]
                Trigger=OnFallStart
                Conditions=Fire
                FollowFall=yes
                Delay=10
                Animation=tooLate
                [Wing]
                Trigger=OnDeath
                Conditions=Nuclear
                Detach=Port
                """);
            static (GameWorld World,Unit Plane) Fatal(DamageOrigin cause)
            {
                var g=new GameWorld(64,64);
                var plane=g.Spawn("orca",Scenario.PlayerOwner,32,32,4);
                plane.TakeOff();
                for (int i=0;i<50;i++) g.Update(.05f);
                plane.TakeDamage(plane.MaxHp,null,cause);
                g.Update(.02f);
                return (g,plane);
            }
            var (fire,jet)=Fatal(new DamageOrigin(DeathCause.Shell,Warhead:"Fire"));
            fire.Update(.16f);
            var flames=fire.Effects.Where(e=>e.Anim=="flame").ToArray();
            t.Check(flames.Length==2 && flames[1].X==jet.X && flames[1].Y==jet.Y &&
                flames[1].Altitude==jet.Altitude && !jet.Detached(AirPart.Port),"火焰跟随机体，按致死规则筛选同类型事件");
            for(int i=0;i<210;i++) fire.Update(.05f);
            t.Check(!fire.Effects.Any(e=>e.Anim=="tooLate"),"落地后取消尚未执行的跟随坠落动作");
            var (nuclear,jet2)=Fatal(new DamageOrigin(DeathCause.Nuclear));
            t.Check(jet2.Detached(AirPart.Port) && !nuclear.Effects.Any(e=>e.Anim=="flame"),
                "相同死亡模式按 Nuclear 条件提前分离指定部件");
        }
        finally
        {
            DeathEvents.LoadText(prior);
            DeathConditions.LoadText(priorConditions);
        }
    }
}
#endif
