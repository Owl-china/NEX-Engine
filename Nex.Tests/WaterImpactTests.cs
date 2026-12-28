#if NEX_BETA
using System;
using System.Linq;
using Nex.Core;

namespace Nex.Tests;

internal static class WaterImpactTests
{
    public static void Run(TestRunner t)
    {
        var torpedo=new Shell(0,0,100,.1f,null){FiredWeapon="SubTorpedo"};
        var charge=new Shell(0,0,90,.1f,null,projectile:new ProjectileRule {Name="DepthCharge"});
        var round=new Shell(0,0,100,.1f,null);
        t.Check(WaterImpact.Blast(torpedo,SplashTier.Heavy,true)==WaterImpact.DepthBlast &&
            WaterImpact.Blast(charge,SplashTier.Bomb)==WaterImpact.DepthBlast,"鱼雷击中舰体和深水炸弹使用水下爆炸");
        t.Check(WaterImpact.Blast(round,SplashTier.Bullet)==null && WaterImpact.Blast(round,SplashTier.Autocannon)==null &&
            WaterImpact.Blast(round,SplashTier.Heavy,true)==null,"机枪、机炮和普通船壳命中不误播落水爆炸");
        t.Check(WaterImpact.Blast(round,SplashTier.Shell)==WaterImpact.ShellBlast &&
            WaterImpact.Blast(round,SplashTier.Heavy)==WaterImpact.HeavyBlast &&
            WaterImpact.Blast(round,SplashTier.Bomb)==WaterImpact.BombBlast,"落水炮弹、重弹和炸弹分档");
        void Check(ProjectileKind kind,float damage,SplashTier tier,string name="")
        {
            var shot = new Shell(0,0,damage,.1f,null,projectile:new ProjectileRule {Kind=kind,Name=name});
            t.Check(WaterImpact.Classify(shot)==tier,$"{kind} {damage} {name} 水花量级");
        }
        Check(ProjectileKind.Bullet,15,SplashTier.Bullet);
        Check(ProjectileKind.Bullet,40,SplashTier.Autocannon);
        Check(ProjectileKind.Shell,30,SplashTier.Autocannon);
        Check(ProjectileKind.Shell,80,SplashTier.Shell);
        Check(ProjectileKind.Arcing,75,SplashTier.Shell);
        Check(ProjectileKind.Shell,120,SplashTier.Heavy);
        Check(ProjectileKind.Missile,80,SplashTier.Heavy);
        Check(ProjectileKind.Missile,300,SplashTier.Bomb);
        Check(ProjectileKind.Bomb,150,SplashTier.Bomb);
        Check(ProjectileKind.Shell,50,SplashTier.Bomb,"DepthCharge");
        Check(ProjectileKind.Shell,100,SplashTier.Heavy,"Torpedo");
        t.Check(WaterImpact.Classify(new Shell(0,0,15,.1f,null,true))==SplashTier.Bullet,"默认曳光弹");
        t.Check(WaterImpact.Classify(new Shell(0,0,80,.1f,null,warhead:new WarheadRule{Name="Tesla"}))==null,"电击不发射实弹");
        var air = new GameWorld(16,16);
        var jet = air.Spawn(ProductCatalog.IntruderType,Scenario.PlayerOwner,4.5f,4.5f,2f);
        jet.ConfigureAircraft(3f,2,2);
        jet.TakeOff();
        for(int i=0;i<20;i++) air.Update(.05f);
        t.Check(jet.IsAirborne && WaterImpact.Classify(new Shell(0,0,75,.1f,jet))==null,"空中命中不溅水");

        foreach (var kind in Enum.GetValues<ProjectileKind>())
        {
            var world=new GameWorld(16,16);
            world.FillTerrain(7,5,1,1,TerrainType.Water);
            var tank=world.Spawn("gtnk",Scenario.PlayerOwner,3.5f,5.5f,3f);
            tank.CanRetreat=false;
            tank.ConfigureWeapon(new ProjectileRule { Kind=kind,Speed=50 },null);
            world.OrderAttackGround(new[]{tank},7.5f,5.5f);
            int seen=0, last=-1;
            for (int i=0; i<800 && seen<3; i++)
            {
                world.Update(.025f);
                foreach (var e in world.Effects)
                {
                    if(e.Kind!=EffectKind.WaterSplash || e.Id<=last) continue;
                    last=e.Id;
                    t.Equal(seen%3,e.Splash.Variant,"同点连射切换水花");
                    t.Check(e.Splash.Tier<SplashTier.Shell ? e.Sound==null : e.Sound!=null,"炮弹落水音效随实际水花事件送出");
                    t.Check(e.X==7.5f && e.Y==5.5f && e.Duration==e.Splash.Duration,"水花锚定命中点");
                    seen++;
                }
            }
            t.Check(seen>=3 && !world.Effects.Any(e=>e.Kind==EffectKind.Impact),$"{kind} 只溅水不造弹坑");
            world.FillTerrain(7,5,1,1,TerrainType.Clear);
            bool dry=false;
            for(int i=0;i<240;i++)
            {
                world.Update(.025f);
                dry |= world.Effects.Any(e=>e.Kind==EffectKind.Impact);
            }
            t.Check(dry && !world.Effects.Any(e=>e.Kind==EffectKind.WaterSplash),"旧水花消失，陆地仍产生普通命中");
        }
    }
}
#endif
