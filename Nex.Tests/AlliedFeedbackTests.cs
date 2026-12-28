#if NEX_BETA
using System;
using System.Linq;
using Nex.Core;
using Nex.App;
namespace Nex.Tests;
internal static class AlliedFeedbackTests
{
    internal static void Run(TestRunner t)
    {
        var previous=AlliedPresentation.Active;
        try
        {
            var cfg=AlliedPresentation.Active=new();
            cfg.Apply(UnitRules.ParseSections("""
                [AlliedPresentation]
                Enabled=yes
                SwimTypes=tany,ghost
                ProneTypes=gi,ggi
                SuppressionSeconds=1.5
                RippleColors=194,195
                [AlliedActors]
                gi=E1
                fv=FV
                power=GAPOWR
                [AlliedWeaponMedia]
                Names=M60,HoverMissile,CRMP5,HornetBomb
                [M60]
                Anim=N,NE,E,SE,S,SW,W,NW
                [HoverMissile]
                Report=SeawolfAttack
                [CRMP5]
                Report=SealAttack
                [HornetBomb]
                Report=HornetAttack
                [FV]
                EnterTransportSound=IFVTransform
                LeaveTransportSound=IFVTransform
                [GAPOWR]
                DieSound=PowerPlantDie
                [E1]
                VoiceFeedback=GIFear
                [InvisibleLow]
                Inviso=yes
                """));
            t.Check(cfg.Hidden("InvisibleLow")&& !cfg.Hidden("Cannon"),"隐形弹体与有形炮弹分开");
            t.Check(cfg.Report("HoverMissile","wrong")=="SeawolfAttack"&&cfg.Report("CRMP5","wrong")=="SealAttack"&&
                cfg.Report("HornetBomb","wrong")=="HornetAttack","车载武器与舰载机按实际武器发声");
            t.Check(cfg.Flash("M60",1,1)=="S"&&cfg.Flash("M60",-1,-1)=="N"&&
                cfg.Flash("M60",1,-1)=="E"&&cfg.Flash("M60",-1,1)=="W","炮口使用屏幕方向");
            t.Check(cfg.Ripple[194]&&cfg.Ripple[195]&&!cfg.Ripple[196],"游泳亮纹索引");
            for(int k=1;k<=5;k++)
                t.Equal(k-1,GraphicsQuality.Resolve((QualityLevel)k,0,1920,1080).BeamGlowLayers,"全档保留光束主体，附加光晕分级");
            var w=new GameWorld(42,42);
            var gi=w.Spawn("gi",0,12,12,3);
            var vehicle=w.Spawn("fv",0,12.2f,12.25f,4);
            w.OrderLoad(new[]{gi},vehicle);
            for(int i=0;i<90&&!gi.IsLoaded;i++)w.Update(.033f);
            t.Check(gi.IsLoaded&&w.SoundCues.Count(s=>s.Name=="IFVTransform")==1,"真正上车才触发一次换装");
            w.OrderUnloadAll(vehicle);
            for(int i=0;i<90&&gi.IsLoaded;i++)w.Update(.033f);
            t.Check(!gi.IsLoaded&&w.SoundCues.Count(s=>s.Name=="IFVTransform")==2,"下车复原炮塔触发一次");
            var foe=w.Spawn("amcv",1,30,32,3);
            w.DamageUnit(gi,1,foe);w.DamageUnit(gi,1,foe);
            t.Check(w.SoundCues.Count(s=>s.Name=="GIFear")==1&&
                AlliedPoses.Action(gi,w.MatchSeconds,float.PositiveInfinity,out _,out _)=="Down","遇袭卧倒，连续命中不叠恐惧声");
            var power=w.PlaceStructure(BuildingCatalog.PowerPlant,0,4,4,2,2,800,true)!;
            power.TakeDamage(10000);w.Update(.03f);
            t.Check(w.SoundCues.Any(s=>s.Name=="PowerPlantDie"),"电厂专属损毁音效");
            cfg.Apply(UnitRules.ParseSections("[CRMP5]\nReport=changed\n[AlliedPresentation]\nSuppressionSeconds=0"));
            t.Check(cfg.Report("CRMP5",null)=="changed"&&cfg.Number("SuppressionSeconds",1)==0,"叠加规则可更换声音并停用卧倒");
            cfg.Apply(UnitRules.ParseSections("[AlliedPresentation]\nEnabled=no"));
            t.Check(!cfg.Hidden("InvisibleLow")&&cfg.Report("CRMP5","fallback")=="fallback"&&
                cfg.Cue("fv","EnterTransportSound")==null,"禁用后回退");
        }
        finally {AlliedPresentation.Active=previous;}
    }
}
#endif

