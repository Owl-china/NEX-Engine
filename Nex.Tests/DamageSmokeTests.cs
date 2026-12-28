#if NEX_BETA
using System;
using System.IO;
using Nex.App;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static class DamageSmokeTests
{
    private static Unit Tank() => new GameWorld(32,32).Spawn("gtnk",0,10,10,1,200);

    public static void Run(TestRunner t)
    {
        string? dir = Environment.GetEnvironmentVariable("RA2_DIR");
        using var assets = dir!=null && File.Exists(Path.Combine(dir,"ra2.mix")) ? Ra2AssetLibrary.Open(dir) : null;
        Ra2Game.LoadRules(assets);
        t.EqualFloat(.5f,UnitRules.DamageSmoke.Threshold,"受损烟沿用 ConditionYellow");
        t.EqualFloat(8,UnitRules.DamageSmoke.DurationSeconds,"整轮上限按游戏秒");
        var anchor=Ra2Game.VehicleSmokeOrigin(100,20,180,120);
        t.EqualFloat(140,anchor.X,"烟源位于实际绘制范围水平中心");
        t.EqualFloat(58,anchor.Y,"烟源贴合单位上部");
        var zoomed=Ra2Game.VehicleSmokeOrigin(190,43,350,243);
        t.EqualFloat(anchor.Y*2+3,zoomed.Y,"缩放和平移后烟源仍贴合单位");
        if (assets!=null)
            t.Check(assets.LoadShp(UnitRules.DamageSmoke.Image.ToLowerInvariant()+".shp")?.Frames.Count==20,
                "受损小灰烟使用原版 20 帧 SHP");
        Categories(t);
        Crossings(t);
        Timing(t);
        try { Overrides(t); }
        finally { Ra2Game.LoadRules(assets); }
        var fresh=Tank();
        fresh.TakeDamage(100);
        t.Check(fresh.IsSmoking && fresh.DamageSmokeLeft==8,"重载恢复阈值、开关和默认时长");
    }

    private static void Categories(TestRunner t)
    {
        foreach (var item in OriginalUnits.Active!.Entries)
        {
            var w=new GameWorld(32,32);
            var u=w.SpawnProfile(item.Type,0,10,10,1,200);
            // 步兵表含飞行兵和动物。潜艇出生时在水下，导弹使用独立尾迹。
            bool expected=item.Family!="InfantryTypes" && item.Id is not ("SUB" or "DLPH" or "SQD" or "V3ROCKET" or "DMISL");
            w.DamageUnit(u,100);
            t.Check(u.IsSmoking==expected && (u.DamageSmokeLeft>0)==expected,item.Id+" 半血受损烟分类");
        }
        // 直接构造的模拟对象没有绑定武器能力表，分类仍取同一份原版属性。
        foreach (string code in new[]{"V3ROCKET","DMISL","DLPH","SQD"})
        {
            var raw=new Unit(1,OriginalUnits.Active!.FindCode(code)!.Type,0,10,10,1,200);
            raw.TakeDamage(100);
            t.Check(!raw.IsSmoking,code+" 未绑定能力表时也没有机械载具烟");
        }
        var sea=new GameWorld(32,32);
        sea.FillTerrain(1,1,29,29,TerrainType.Water);
        var sub=sea.Spawn("sub",0,12,12,1,200);
        sub.TakeDamage(105);
        sub.ToggleDive();
        sub.Update(3);
        t.Check(!sub.IsSubmerged && !sub.IsSmoking,"潜航中受损不会上浮补烟");
        sub.Heal(90);
        sub.TakeDamage(90);
        t.Check(sub.IsSmoking,"上浮后重新跨线可以冒烟");
        sub.ToggleDive();
        sub.Update(2);
        t.Check(sub.IsSubmerged && !sub.IsSmoking,"水下不显示烟雾");
        var air=sea.Spawn("beag",0,18,18,1,200);
        air.TakeOff();
        air.Update(1);
        air.TakeDamage(100);
        t.Check(air.IsAircraft && air.IsSmoking,"飞机半血冒烟");
        air.TakeDamage(100);
        t.Check(air.IsDead && !air.IsSmoking && air.DamageSmokeLeft==0,"坠机与受损烟分开");
    }

    private static void Crossings(TestRunner t)
    {
        var u=Tank();
        u.IsInvulnerable=true;
        u.TakeDamage(150);
        t.Check(!u.IsSmoking && u.Hp==200,"无敌不触发");
        u.IsInvulnerable=false;
        u.TakeDamage(99);
        t.Check(!u.IsSmoking,"超过半血不冒烟");
        u.TakeDamage(1);
        t.Check(u.IsSmoking && u.DamageSmokeLeft==8 && u.DamageSmokeAge==0,"恰好半血点燃第一轮");
        u.Update(3);
        u.TakeDamage(60);
        u.Heal(60);
        u.TakeDamage(1);
        t.Check(u.Hp==99 && u.DamageSmokeLeft==5,"跌进红血和修回恰好半血均不续时");
        u.Update(5);
        u.TakeDamage(1);
        t.Check(!u.IsSmoking && u.DamageSmokeLeft==0,"计时结束后低血再挨打不点燃");
        u.Heal(2);
        u.TakeDamage(50);
        t.Check(!u.IsSmoking,"修复到 50% 再掉血不重播");
        for(int i=0;i<3;i++)
        {
            u.Heal(101-u.Hp);
            t.Check(!u.IsSmoking && u.DamageSmokeLeft==0,"修到半血以上立即熄灭");
            u.TakeDamage(75);
            t.Check(u.IsSmoking && u.DamageSmokeLeft==8,"反复修复再重伤每次恰好一轮");
            u.Update(2);
        }
        u.TakeDamage(u.Hp);
        t.Check(!u.IsSmoking && u.DamageSmokeLeft==0,"致死清除计时");
        var lethal=Tank();
        lethal.TakeDamage(300);
        t.Check(!lethal.IsSmoking && lethal.DamageSmokeLeft==0,"一击致死不点燃");
    }

    private static void Timing(TestRunner t)
    {
        var w=new GameWorld(32,32);
        foreach (int hz in new[]{15,20,25,30,45,50,60,90,100,120,144,240})
        {
            var x=Tank();
            x.TakeDamage(100);
            for (int step=1;step<8*hz;step++) x.Update(1f/hz);
            t.Check(x.IsSmoking,hz+" Hz 最后一步之前仍有烟");
            x.Update(1f/hz);
            t.Check(!x.IsSmoking && x.DamageSmokeLeft==0,hz+" Hz 恰好 8 秒时停烟");
        }
        var u=w.Spawn("gtnk",0,8,8,1,1000);
        Span<Ra2Game.SmokePuff> puffs=stackalloc Ra2Game.SmokePuff[32];
        t.Equal(0,Ra2Game.VehicleSmokePuffs(u,puffs),"未受损不画烟");
        u.TakeDamage(500);
        t.Check(Ra2Game.VehicleSmokePuffs(u,puffs)==1 && puffs[0].Age==0,"烟团从第一帧开始");
        w.Update(0);
        t.EqualFloat(8,u.DamageSmokeLeft,"暂停不耗时");
        for(int i=0;i<300;i++)
        {
            w.DamageUnit(u,1);
            w.Update(1f/30);
            if (i==119)
                t.Check(Ra2Game.VehicleSmokePuffs(u,puffs) is >=5 and <=7 && u.IsSmoking,
                    "持续挨打仍按原节奏发烟");
            if (i==224)
                t.Check(Ra2Game.VehicleSmokePuffs(u,puffs)>0 && puffs[0].Alpha is >0 and <=.26f,
                    "即将结束时烟团淡出");
            if (i==239)
                t.Check(!u.IsSmoking && Ra2Game.VehicleSmokePuffs(u,puffs)==0,"240 个 30Hz 步后不再出烟");
        }
        t.Check(!u.IsSmoking && u.Hp==200,"持续受击十秒无续时");
        u.Heal(400);
        u.TakeDamage(180);
        t.Check(Ra2Game.VehicleSmokePuffs(u,puffs)==1 && puffs[0].Age==0,"重新跨线从首帧播放");
        u.EnterCargo(10,10);
        t.Check(!u.IsSmoking && Ra2Game.VehicleSmokePuffs(u,puffs)==0,"载入后隐藏受损烟");
        for(int i=0;i<250;i++)w.Update(1f/30);
        u.ExitTransport(11,11);
        t.Check(!u.IsSmoking && u.DamageSmokeLeft==0,"装载期间继续计时，卸载不会重播");
        u.Heal(200);
        u.TakeDamage(200);
        u.Grappled=true;
        w.Update(.5f);
        t.EqualFloat(7.5f,u.DamageSmokeLeft,"行动暂停时仍计时且不重复扣时");
    }

    private static void Overrides(TestRunner t)
    {
        UnitRules.LoadFromIni("[AudioVisual]\nConditionYellow=60%\n[NexDamageSmoke]\nDurationSeconds=2.5\n");
        UnitRules.LoadFromIni("[NexDamageSmoke]\nOriginFromTop=25%\n");
        t.EqualFloat(45,Ra2Game.VehicleSmokeOrigin(100,20,180,120).Y,"烟源高度按 INI 调整");
        var u=Tank();
        u.TakeDamage(80);
        t.Check(u.IsSmoking && u.DamageSmokeLeft==2.5f,"修改 ConditionYellow 及全局持续时间后生效");
        UnitRules.LoadFromIni("[NexDamageSmoke]\nThreshold=0.35\n[GTNK]\nDamageSmokeTime=1.25\n");
        var overrideTank=Tank();
        overrideTank.TakeDamage(129);
        t.Check(!overrideTank.IsSmoking,"独立设置不会继续用半血");
        overrideTank.TakeDamage(1);
        t.Check(overrideTank.DamageSmokeLeft==1.25f,"单位时长覆盖优先");
        overrideTank.Update(1.25f);
        t.Check(!overrideTank.IsSmoking,"单位时间结束");
        UnitRules.LoadFromIni("[GTNK]\nDamageSmokeTime=0\n");
        var disabled=Tank();
        disabled.TakeDamage(150);
        t.Check(!disabled.IsSmoking,"0 秒关闭单个车型");
        UnitRules.LoadFromIni("[NexDamageSmoke]\nSurfaceShips=no\nAircraft=no\n");
        var w=new GameWorld(32,32);
        bool Trigger(string type)
        {
            var x=w.Spawn(type,0,17,17,1,100);
            x.TakeDamage(80);
            return x.IsSmoking;
        }
        t.Check(Trigger("htnk") && !Trigger("dest") && !Trigger("shad"),"飞机与舰船独立开关");
        UnitRules.LoadFromIni("[NexDamageSmoke]\nGroundVehicles=no\nSurfaceShips=yes\nAircraft=yes\n");
        t.Check(!Trigger("htnk") && Trigger("dest") && Trigger("shad"),"地面载具独立开关");
        UnitRules.LoadFromIni("[NexDamageSmoke]\nEnabled=no\nGroundVehicles=yes\n[GTNK]\nDamageSmokeTime=8\n");
        t.Check(!Trigger("gtnk") && !Trigger("beag") && !Trigger("dest"),"总开关优先于单车覆盖");
        UnitRules.LoadFromIni("[NexDamageSmoke]\nDurationSeconds=Infinity\nThreshold=NaN\n[SmallGreySSys]\nParticleCap=9999\nSpawnFrames=0\n");
        var cfg=UnitRules.DamageSmoke;
        t.Check(cfg.DurationSeconds==2.5f && cfg.Threshold==.35f && cfg.ParticleCap==32 && cfg.SpawnFrames==1,
            "非有限参数回退，发烟间隔与粒子上限限制在安全范围");
    }
}
#endif
