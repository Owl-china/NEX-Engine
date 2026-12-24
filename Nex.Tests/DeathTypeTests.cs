#if NEX_BETA
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Nex.Core;

namespace Nex.Tests;

internal static class DeathTypeTests
{
    private const string Catalog = """
    {
      "Bindings":{"$fixed":["Test"],"$rotor":["Test"],"gtnk":["Ground"],"extra":["Child"]},
      "Types":{
        "Child":{"Base":"Test","Fall":{"RollRate":4},"OnDeath":[]},
        "Test":{
          "Vxl":"Scheduled",
          "Release":[{"Part":"Tail","Seconds":0.12},{"Part":"Port","Bounce":1}],
          "Fall":{"RollRate":2,"SpinDirection":1,"Restitution":[0.5],"SlideTime":0.35},
          "Fragments":{"Spin":0,"Restitution":0},
          "OnDeath":[{"Animation":"s_bang48","Scale":1.3},{"Weapon":"DeathTest","Target":"Killer"}],
          "OnImpact":[{"Animation":"Explosion"},{"Weapon":"DeathTest","Target":"DeathPosition"},
                      {"Weapon":"DeathTest","Target":"ImpactPosition"}]
        },
        "Ground":{"Vxl":"Impact","OnDeath":[{"Animation":"Impact"}],
                  "OnImpact":[{"Weapon":"DeathTest","Target":"Killer"}]}
      }
    }
    """;

    public static void Run(TestRunner t)
    {
        const string ini = "[DeathTest]\nDamage=17\nWarhead=DeathSplash\nBurst=1\n[DeathSplash]\nCellSpread=0.8";
        WeaponRules.LoadFromIni(ini);
        WarheadRules.LoadFromIni(ini);
        try
        {
            DeathTypes.LoadText(Catalog);
            foreach (var invalid in new[]{
                Catalog.Replace("0.5]","1.5]"), Catalog.Replace("DeathTest","MissingWeapon"),
                Catalog.Replace("RollRate","RollTypo"), Catalog.Replace("[\"Test\"]","[\"Bad\"]"),
                Catalog.Replace("Killer","ImpactPosition"), Catalog.Replace("\"Base\":\"Test\"","\"Base\":\"Child\"") })
            {
                bool rejected = false;
                try { DeathTypes.LoadText(invalid); }
                catch (Exception e) when (e is JsonException or InvalidDataException) { rejected=true; }
                t.Check(rejected,"无效死亡类型不覆盖当前规则");
            }

            var (_,child) = DeathTypes.Resolve("EXTRA",true,false,0,null);
            t.Check(child is { Fall.RollRate:4, Fall.SlideTime:.35f, Release.Length:2, OnDeath.Length:0,
                OnImpact.Length:3 },"继承父行为，按标签覆盖运动参数，按数组替换事件");
            var world = new GameWorld(64,64);
            var plane = world.Spawn(ProductCatalog.IntruderType,Scenario.PlayerOwner,32,32,4);
            plane.TakeOff();
            for(int i=0;i<40;i++) world.Update(.05f);
            float x=plane.X,y=plane.Y,z=plane.Altitude;
            var killer = world.Spawn(ProductCatalog.GrizzlyType,Scenario.PlayerOwner,12,12,2);
            world.DamageUnit(plane,1,killer);
            world.DamageUnit(plane,plane.MaxHp,killer);
            plane.TakeDamage(10);
            float initialRoll = plane.CrashRoll;
            world.Update(.05f);
            var shot = world.Shells.Single(s => s.DeathShot);
            t.Check(plane.DeathTypeId=="Test" && shot.Target==killer && shot.Shooter==plane &&
                shot.StartX==x && shot.StartY==y && shot.StartAltitude==z,"死亡武器从生前位置射向致命伤来源");
            var flash = world.Effects.Single(e=>e.Anim=="s_bang48");
            t.Check(flash.X==x && flash.Y==y && flash.Altitude==z && flash.DeathScale==1.3f,
                "自定义死亡动画使用致命帧位置和高度");
            t.Check(plane.Fragments.Count==0,"未到指定时间不解体");
            world.Update(.1f);
            t.Check(plane.Detached(AirPart.Tail) && plane.Fragments.Single().Spin.Length()==0,
                "按时间脱落并关闭碎片自旋");
            t.Check(MathF.Abs(plane.CrashRoll-initialRoll-.3f)<.0001f,
                $"自旋从原倾角继续，0.15 秒旋转 0.3 弧度，实际 {plane.CrashRoll-initialRoll}");
            DeathTypes.Load(null);
            bool delayed = true;
            for (int i=0;i<400 && plane.IsCrashing;i++)
            {
                world.Update(.02f);
                if (plane.IsCrashing && world.Shells.Any(s=>s.DeathShot && s.Target==null)) delayed=false;
            }
            t.Check(delayed && plane.GroundBounces==1 && plane.SkidTrack?.Count>1 && !plane.IsCrashing,
                "回弹与滑行不触发提前撞击，死亡中途换表保持原配置");
            var shells = world.Shells.Where(s=>s.DeathShot).ToArray();
            t.Check(shells.Length==2 && shells.All(s=>s.Target==null && s.StartX==plane.X && s.StartY==plane.Y)
                && shells[0].TargetX==x && shells[0].TargetY==y && shells[1].TargetX==plane.X &&
                shells[1].TargetY==plane.Y && (plane.X!=x || plane.Y!=y),"最终落点和生前坐标独立寻址");
            t.Check(killer.Hp==killer.MaxHp-17 && world.Effects.Count(e=>e.Kind==EffectKind.Explosion)==1,
                "击杀者实际受伤且默认爆炸未重复叠加");
            var victim = world.Spawn(ProductCatalog.GrizzlyType,Scenario.PlayerOwner,plane.X,plane.Y,2);
            world.Update(.03f);
            t.Check(victim.Hp < victim.MaxHp && world.Shells.Count(s=>s.DeathShot)==1,"落点弹头实际结算范围伤害");
            for (int i=0;i<80;i++) world.Update(.02f);
            t.Check(!world.Shells.Any(s=>s.DeathShot) && world.Effects.Count(e=>e.Kind==EffectKind.Explosion)==1,
                "死亡和撞击动作各执行一次");

            DeathTypes.LoadText(Catalog);
            var ground = new GameWorld(24,24);
            var tank = ground.Spawn("gtnk",Scenario.PlayerOwner,10,10,2);
            tank.TakeDamage(tank.MaxHp);
            ground.Update(.02f);
            t.Check(tank.Fragments.Count==5 && !tank.IsCrashing && ground.Shells.Count==0 &&
                ground.Effects.Count(e=>e.Kind==EffectKind.Impact)==1,"地面载具复用死亡行为，缺失击杀者跳过发射");
            var tank2 = ground.Spawn("gtnk",Scenario.PlayerOwner,16,16,2);
            ground.DamageUnit(tank2,tank2.MaxHp,tank);
            ground.Update(.02f);
            t.Check(ground.Shells.Count==0,"已死亡的击杀者不能成为反击目标");
            foreach(string mode in new[]{"Intact","Immediate","Impact"})
            {
                var json = Catalog.Replace("Scheduled",mode);
                int release=json.IndexOf("\"Release\"",StringComparison.Ordinal);
                json = json.Remove(release,json.IndexOf("\"Fall\"",release,StringComparison.Ordinal)-release);
                DeathTypes.LoadText(json);
                var u = new Unit(31,"generic",Scenario.PlayerOwner,8,8,4,100);
                u.ConfigureAircraft(3,1,0);
                u.TakeOff();
                for (int i=0;i<40;i++) u.Update(.05f);
                u.TakeDamage(100);
                int initial=u.Fragments.Count;
                for(int i=0;i<100 && u.IsCrashing;i++) u.Update(.05f);
                t.Check(initial==(mode=="Immediate"?5:0) && u.Fragments.Count==(mode=="Intact"?0:5) &&
                    !u.IsCrashing,"模型解体策略 "+mode);
            }
        }
        finally { DeathTypes.Load(null); }
    }
}
#endif
