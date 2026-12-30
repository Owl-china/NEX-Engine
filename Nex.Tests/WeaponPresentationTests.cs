#if NEX_BETA
using System;
using System.Linq;
using System.Numerics;
using Nex.App;
using Nex.Core;
namespace Nex.Tests;

internal static class WeaponPresentationTests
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
                [WeaponPresentation]
                Enabled=yes
                BarrelTypes=gtnk
                HeightPerCell=32
                VehicleImpactLift=15
                ShipHitAnimation=yes
                [WeaponActors]
                fv=IFV
                bfort=BFRT
                [IFV]
                Weapon1=TestLauncher
                Weapon3=TestGun
                EliteWeapon3=TestGunE
                [TestGun]
                Anim=N,NE,E,SE,S,SW,W,NW
                Warhead=TestShell
                [TestShell]
                DamageStep=20
                AnimList=Small,Medium,Big
                [WeaponAliases]
                Other=TestGun
                [WeaponDefenses]
                gapill=TestGun
                [TestZap]
                IsElectricBolt=yes
                [TestLaser]
                IsLaser=yes
                LaserDuration=3
                [WeaponPorts]
                gapill.PrimaryFireFLH=64,0,128
                """));
            cfg.ApplyWeaponArt(UnitRules.ParseSections("""
                [IFV]
                Weapon1FLH=32,48,160
                Weapon3FLH=96,0,104
                [BFRT]
                AlternateFLH0=64,128,90
                AlternateFLH1=64,-128,90
                AlternateFLH2=-60,140,73
                AlternateFLH3=-60,-140,73
                AlternateFLH4=200,0,122
                [NABNKR]
                MuzzleFlash0=-18,10
                MuzzleFlash1=18,8
                """));
            cfg.ApplyWeaponArt(UnitRules.ParseSections("""
                [Glass]
                Translucent=yes
                [Dust]
                Translucent=yes
                Translucency=50
                [Solid]
                Translucent=no
                """));
            t.EqualFloat(.75f,cfg.ClipOpacity("Glass"),"半透明素材默认保留四分之三不透明度");
            cfg.Apply(UnitRules.ParseSections("[WeaponPresentation]\nDefaultTranslucency=35"));
            t.EqualFloat(.65f,cfg.ClipOpacity("Glass"),"半透明默认值能被 INI 覆盖");
            t.EqualFloat(.5f,cfg.ClipOpacity("Dust"),"美术段独立透明度优先");
            t.EqualFloat(1,cfg.ClipOpacity("Solid"),"不透明素材不受全局回退影响");
            var test=cfg.Weapon("TestGun");
            var world=new GameWorld(40,40);
            var ifv=world.Spawn("fv",0,10,10,2);
            var port=cfg.FirePort(ifv,15,10,test);
            t.EqualFloat(13,port.Lift,"IFV 武器槽与炮塔贴图编号分开");
            var impact = cfg.TargetPoint(ifv, ifv.X, ifv.Y);
            foreach (float zoom in new[] { .75f, 1f, 2.4f })
            {
                foreach (var mount in new[] { port, impact, port.Extend(0, new FireOffset(.2f, 0, 3)) })
                    t.EqualFloat(200 - 30 - mount.Lift * zoom,
                        Ra2Game.ProjectWeaponPoint(mount, 40, 200, 30, zoom).Y,
                        "载具炮口和受击点跟随模型原点，坡面只抬升一次");
            }
            t.EqualFloat(port.Lift,cfg.FirePort(ifv,15,10,cfg.Weapon("TestGunE")).Lift,"精英武器共用同槽炮口");
            var rack=cfg.Weapon("TestLauncher");
            var left=cfg.FirePort(ifv,15,10,rack,0,2);
            var right=cfg.FirePort(ifv,15,10,rack,1,2);
            t.EqualFloat(.375f,Vector2.Distance(new(left.X,left.Y),new(right.X,right.Y)),"双发挂架按原 FLH 镜像");
            t.EqualFloat(10,left.GroundX??0,"炮口在斜坡上沿用车下的地面");
            cfg.ApplyWeaponArt(UnitRules.ParseSections("[IFV]\nWeapon3FLH=80,0,144"));
            t.EqualFloat(18,cfg.FirePort(ifv,15,10,test).Lift,"替换 art 立刻失效旧炮口缓存");
            var fort=world.Spawn("bfort",0,13,13,2);
            fort.SetBodyAngle(MathF.PI/2);
            var a=cfg.FirePort(fort,20,13,test,passenger:0);
            var b=cfg.FirePort(fort,20,13,test,passenger:1);
            t.EqualFloat(1,Math.Abs(a.X-b.X),"乘员随车身旋转并按座位分配窗口");
            t.Equal(5,Enumerable.Range(0,5).Select(seat=>cfg.FirePort(fort,20,13,test,passenger:seat)).Distinct().Count(),
                "五名乘员各用自己的备用射击口");
            var site=world.PlaceStructure(BuildingCatalog.SovietBunker,0,5,5,2,2,0)!;
            t.EqualFloat(-18,cfg.FirePort(site,13,13,test,passenger:0).PixelX,"驻军左侧枪眼");
            t.EqualFloat(18,cfg.FirePort(site,13,13,test,passenger:1).PixelX,"驻军右侧枪眼");
            var hit=cfg.TargetPoint(site,site.CenterX,site.CenterY);
            t.EqualFloat(site.CenterX-.5f,hit.X,"建筑命中点按占地中心投影");
            t.EqualFloat(site.CenterY-.5f,hit.Y,"建筑命中点不下沉半格");
            t.Equal(160,Ra2Game.SpriteAttackFrame(20,1,16,296,0,false,true,0,12),"巨型乌贼待机第一个方向");
            cfg.Apply(UnitRules.ParseSections("""
                [WeaponSpriteIdleFrames]
                dlph=1
                [WeaponSpriteFacings]
                dlph=0,7,6,5,4,3,2,1
                invalid=0,1,2,3,4,5,6,6
                [WeaponSpriteFireLengths]
                dlph=6,6,6,5,6,6,6,6
                invalid=1,1,2
                [WeaponSpriteWaterShadow]
                dlph=1.04,0.34,0.72,5
                invalid=1,1,0,NaN
                bad=1,1,1,0
                off=1,1,1,0
                [WeaponSpriteWake]
                dlph=0.30,0.40,0.35,0,0.70
                invalid=1,1,1,0,1
                bad=1,1,1,6,1
                off=0,1,1,0,1
                """));
            var dolphin=Ra2Game.ReadSpritePose(cfg,"dlph",6,6,232);
            t.Check(dolphin.Wake==new Ra2Game.SpriteWake(.30f,.40f,.35f,0,.70f) &&
                dolphin.StrokeCycle(.49f)<dolphin.StrokeCycle(.51f) &&
                dolphin.StrokeCycle(.51f)==dolphin.StrokeCycle(.98f),"海豚摆尾按游动帧计次");
            foreach(var type in new[]{"invalid","bad","off","sqd"})
                t.Check(Ra2Game.ReadSpritePose(cfg,type,6,6,232).Wake==default,"缺少水线、无效入水帧、关闭或未配置排水 "+type);
            int[] fireStarts={56,97,91,85,79,74,68,62};
            for(int dir=0;dir<8;dir++)
            {
                int bank=(8-dir)%8;
                t.Equal(48+bank,dolphin.Frame(232,dir,false,true,0),"海豚待机方向 "+dir);
                t.Equal(6*bank+2,dolphin.Frame(232,dir,false,false,.18f),"海豚游动方向 "+dir);
                int n=dir==5?5:6;
                for(int tick=0;tick<=n;tick++)
                    t.Equal(fireStarts[dir]+tick%n,dolphin.Frame(232,dir,true,false,(tick+.1f)/12),
                        "海豚攻击方向 "+dir+" 帧 "+tick);
            }
            var fallbackPose=Ra2Game.ReadSpritePose(cfg,"invalid",6,6,232);
            t.Check(dolphin.WaterShadow.Z==.72f && fallbackPose.WaterShadow==default &&
                fallbackPose.Frame(232,6,true,false,0)==84,"舰船投影读取和无效序列回退");
            t.Equal(167,Ra2Game.SpriteAttackFrame(20,1,16,296,7,false,true,0,12),"巨型乌贼待机最后一个方向");
            t.Equal(168,Ra2Game.SpriteAttackFrame(20,1,16,296,0,true,false,0,12),"攻击帧跳过八帧待机图");
            t.Equal(295,Ra2Game.SpriteAttackFrame(20,1,16,296,7,true,false,1.25f,12),"末方向不丢攻击尾帧");
            t.Equal(159,Ra2Game.SpriteAttackFrame(20,1,16,296,7,false,false,1.59f,12),"游动帧与待机帧不串段");
            t.Equal(160,Ra2Game.SpriteAttackFrame(20,0,16,288,0,true,false,0,12),"没有待机段的素材保持原编号");
            cfg.Apply(UnitRules.ParseSections("[WeaponPorts]\nschp.AirbornePrimaryFireFLH=100,0,24\nschp.PrimaryFireFLH=100,0,200"));
            var airTest=new GameWorld(20,20){TrackOutcome=false};
            var helicopter=airTest.Spawn("schp",0,7,7,1,2000);
            helicopter.ConfigureAircraft(3,2,2);
            t.EqualFloat(.5f, helicopter.RenderFootOffset(1), "保留飞行器投影基准");
            t.Check(!cfg.FirePort(helicopter,9,7,test).GroundVehicleAnchor,
                "飞行器不套用地面车辆的炮口偏移");
            t.EqualFloat(25,cfg.FirePort(helicopter,9,7,test).Lift,"未离地时保留地面挂点");
            helicopter.TakeOff();
            for(int step=0;step<10&&!helicopter.IsAirborne;step++)airTest.Update(.1f);
            t.Check(helicopter.IsAirborne,"试验机已离地");
            t.EqualFloat(3+helicopter.Altitude*cfg.CellPixels,cfg.FirePort(helicopter,9,7,test).Lift,"离地挂点只叠加一次飞行高度");
            var bytes=new byte[768];
            bytes[64*3]=63;
            bytes[65*3+2]=63;
            var basis=Nex.Engine.Formats.Palette.Load(bytes);
            var fallback=Nex.Engine.Formats.Palette.Load(new byte[768]);
            var tinted=Ra2Game.WeaponPalette(basis,fallback,"163,64,65/2,65");
            t.Check(tinted.RgbaTable[163*4]==255 && tinted.RgbaTable[164*4+2]==255 &&
                tinted.RgbaTable[2*4+2]==255 && tinted.RgbaTable[3]==0 && basis.RgbaTable[163*4]==0,"按区间给接触动画调色，保持透明色和原单位颜色不变");
            foreach(var invalid in new[]{"0,3","163,1,256","163,0","255,1,2","163","163,1,ab","163,64/0,1"})
                t.Check(Ra2Game.WeaponPalette(basis,fallback,invalid)==fallback,"无效武器色带回退 "+invalid);
            var near=world.Spawn("amcv",1,11,10,1);
            var far=world.Spawn("amcv",1,37,37,1);
            var touch=new Effect(EffectKind.Muzzle,10,10,.45f,4){ Contact=(ifv,near) };
            ifv.Attack(near);
            t.Check(touch.ContactActive,"持续触手要求有目标且在射程内");
            ifv.Attack(far);
            t.Check(!touch.ContactActive,"切换目标不保留旧的接触特效");
            t.Check(!new Effect(EffectKind.Muzzle,10,10,.45f,4){ Contact=(ifv,far) }.ContactActive,
                "射程外不延伸接触特效");
            ifv.Stop();
            t.Check(!touch.ContactActive,"取消进攻后不残留触手");
            touch.Age=.75f;
            ifv.Attack(near);
            t.Check(ifv.Target==near && !touch.ContactActive,"同一帧重选同一目标不接续上一次缠绕");
            var nextTouch=new Effect(EffectKind.Muzzle,10,10,.45f,4){ Contact=(ifv,near) };
            t.Check(nextTouch.ContactActive,"下一次独立发射仍可显示接触动画");
            ifv.Stop();
            var point=new FirePoint(9,5,17);
            t.EqualFloat(11,cfg.FirePort(site,13,13,test,passenger:0).Lift,"驻军窗位减去窗口纵向坐标");
            var light=new Ra2Game.WeaponLights();
            for(int i=4;i>=0;i--)
                light.Collect(new Effect(EffectKind.Impact,9,5,1,.6f){Age=i*.02f},point,cfg);
            t.Equal(1,light.Values.Count,"驻军齐射同一格只收集最亮的一次照明");
            t.EqualFloat(MathF.Sqrt(.6f),light.Values.Single().Item2,"较新的命中替换同格已衰减的光照");
            light.Collect(new Effect(EffectKind.Muzzle,9,5,1,.1f),point,cfg);
            light.Collect(new Effect(EffectKind.Impact,9,6,1,.2f),new(9,6),cfg);
            light.Collect(new Effect(EffectKind.Impact,9,7,1,.2f){Altitude=3},new(9,7),cfg);
            t.Equal(3,light.Values.Count,"不同地格与不同种类分别保留，对空命中不照地面");
            light.Clear();
            cfg.Apply(UnitRules.ParseSections("[WeaponPresentation]\nFlashBrightness=0\nExplosionLightSeconds=0\n[WeaponClipScale]\nUCFLASH=0.4"));
            light.Collect(new Effect(EffectKind.Muzzle,9,5,1,.1f),point,cfg);
            light.Collect(new Effect(EffectKind.Explosion,9,5,1,4),point,cfg);
            t.Equal(0,light.Values.Count,"关闭亮度或时长均不留地面闪光");
            t.EqualFloat(.4f,cfg.ClipScale("UCFLASH"),"驻军枪焰独立缩放");
            t.EqualFloat(1,cfg.ClipScale("GUNFIRE"),"其他枪焰保持原始尺寸");
            for(int i=0;i<8;i++)
            {
                float bearing=i*MathF.PI*.25f;
                var p=point.Extend(bearing,new(.8f,.3f,10));
                float dx=p.X-point.X,dy=p.Y-point.Y;
                t.EqualFloat(.8f,dx*MathF.Cos(bearing)+dy*MathF.Sin(bearing),"八向前伸保持不变 "+i);
                t.EqualFloat(.3f,-dx*MathF.Sin(bearing)+dy*MathF.Cos(bearing),"八向横向保持不变 "+i);
                t.EqualFloat(27,p.Lift,"转向不改变发射高度 "+i);
                t.Equal((i*4)%32,Ra2Game.ShotFacing(-MathF.Sin(bearing),-MathF.Cos(bearing),32),
                    "方向 SHP 以北为零并逆时针排列 "+i);
            }
            t.Equal("E",cfg.Weapon("Other").Flash(1,-1),"武器别名跟随原版闪光方向");
            t.Equal("Small",cfg.Impact(test,null,19),"弹头低伤害档");
            t.Equal("Medium",cfg.Impact(test,null,20),"弹头分档边界");
            t.Equal("Big",cfg.Impact(test,null,2000),"弹头上限");
            t.Equal("Custom",cfg.Impact(test,new WarheadRule {Anim="Custom"},50),"保留模组弹头 Anim 覆盖");
            cfg.RegisterClip("Small",.4f);cfg.RegisterClip("Big",1.56f);
            t.Equal("Small",cfg.Impact(test,null,20),"中档缺图向下回退");
            t.Equal("Big",cfg.Impact(test,null,50),"缺图不重排后续档");
            t.EqualFloat(1.56f,cfg.ClipLife("Big",.4f),"长爆炸不在 0.4 秒被截断");
            var path=new WeaponPath(left,right,rack,false);
            t.EqualFloat(.25f,path.HeightFraction(ProjectileKind.Bomb,.5f),"航空炸弹从实际高度加速落下");
            t.EqualFloat(.5f,path.HeightFraction(ProjectileKind.Missile,.5f),"对空导弹平滑爬升");
            var arc=new ProjectileRule {Kind=ProjectileKind.Arcing,ArcHeight=3};
            t.EqualFloat(0,path.Arch(arc,0),"抛物线首帧在炮口");
            t.EqualFloat(3,path.Arch(arc,.5f),"抛物线保留原弧高");
            t.EqualFloat(0,path.Arch(arc,1),"抛物线末帧抵达实际爆点");
            t.Check(cfg.Weapon("TestZap") is {Beam:WeaponBeam.Electric,Hidden:true},"电弧武器不额外生成通用曳光");
            t.EqualFloat(.2f,cfg.Weapon("TestLaser").BeamLife,"激光按武器时长消退");
            cfg.Apply(UnitRules.ParseSections("[WeaponPresentation]\nBoltSeconds=0.4\n[TestShell]\nDamageStep=50"));
            t.EqualFloat(.4f,cfg.Weapon("TestZap").BeamLife,"覆盖 INI 实际更改电弧寿命");
            t.Equal("Small",cfg.Impact(cfg.Weapon("TestGun"),null,30),"覆盖 INI 实际更改弹头分档");
            cfg.Apply(UnitRules.ParseSections("[WeaponPorts]\nfv.Weapon3FLH=NaN,9,10"));
            var bad=cfg.FirePort(ifv,14,10,test);
            t.Check(float.IsFinite(bad.X+bad.Y+bad.Lift),"异常坐标不进入渲染队列");
            foreach(var q in new[]{QualityLevel.VeryLow,QualityLevel.Ultra})
            {
                var quality=GraphicsQuality.Resolve(q,0,1920,1080);
                t.Check(quality.BeamGlowLayers>=0,"光束基础层保留 "+q);
                var v=Ra2Game.ProjectWeaponPoint(left,12,40,3,1.7f);
                var p=Ra2Game.ProjectWeaponPoint(left,212,390,3,1.7f);
                var back=Ra2Game.ProjectWeaponPoint(left,12,40,3,1.7f);
                t.Check(v==back && Math.Abs(p.X-v.X-200)<.01f&&Math.Abs(p.Y-v.Y-350)<.01f,
                    "炮口随镜头平移折返 "+q);
            }
            var probe=new GameWorld(24,24).Spawn("gtnk",0,10,10,3,4000);
            probe.ConfigureWeaponName("TestGun");
            var testSeat=new Vector2(.16f,-.035f);
            var testPort=new FireOffset(.75f,0,14);
            cfg.RegisterAnchoredBarrel("gtnk",testPort,testSeat);
            var measured=cfg.FirePort(probe,11,11,test);
            var expectedPort=new FirePoint(probe.X,probe.Y)
                .Extend(MathF.Tau*probe.Facing/Unit.Facings,new FireOffset(testSeat.X,testSeat.Y,0))
                .Extend(MathF.Tau*probe.TurretFacing/Unit.TurretFacings,testPort);
            t.EqualFloat(expectedPort.X,measured.X,"实测座圈随车身旋转并保持炮口前伸");
            t.EqualFloat(expectedPort.Y,measured.Y,"实测座圈保留横向偏移");
            cfg.RegisterBarrels("gtnk",testPort);
            var replaced=cfg.FirePort(probe,11,11,test);
            t.Check(MathF.Abs(replaced.X-measured.X)+MathF.Abs(replaced.Y-measured.Y)>.05f,"更换炮口不保留旧座圈偏移");
            CheckVolley(t,cfg);
            CheckMunitions(t,cfg,test);
            CheckSilo(t,cfg);
            CheckDomains(t,cfg);
        }
        finally {AlliedPresentation.Active=previous;}
    }

    private static void CheckVolley(TestRunner t,AlliedPresentation cfg)
    {
        cfg.RegisterBarrels("gtnk",new(.85f,-.1f,14),new(.85f,.1f,14));
        cfg.RegisterClip("Small",1.1f);cfg.RegisterClip("Big",1.1f);cfg.RegisterClip("Medium",1.1f);
        var w=new GameWorld(28,28);
        var gun=w.Spawn("gtnk",0,10,10,3,4000);
        var target=w.Spawn("amcv",1,13,10,0,5000);
        gun.ConfigureWeaponName("TestGun");
        gun.ConfigureSalvo(2);
        gun.ConfigureWeapon(new ProjectileRule {Name="TestRocket",Kind=ProjectileKind.Missile,Speed=8,Trail=true,Homing=true},
            new WarheadRule {Name="TestShell"});
        w.OrderAttack(new[]{gun},target);
        for(int i=0;i<160&&w.Shells.Count==0;i++)w.Update(.02f);
        var shots=w.Shells.Where(s=>s.Shooter==gun).ToArray();
        var flashes=w.Effects.Where(e=>e.Kind==EffectKind.Muzzle&&e.WeaponId=="TestGun").ToArray();
        t.Check(shots.Length==2&&flashes.Length==2,"双炮管每发各带一个闪光");
        if(shots.Length!=2||flashes.Length!=2)return;
        t.Check(shots[0].Visual?.From!=shots[1].Visual?.From,"双管不同实际枪口");
        for(int i=0;i<shots.Length;i++)
        {
            var shot=shots[i];var fx=flashes[i];var path=shot.Visual!.Value;
            t.Check(path.From==fx.Anchor && fx.X==path.From.X&&fx.Y==path.From.Y,"闪光与弹体共用枪口 "+i);
            t.Check(shot.FlightSamples is {Count:>=2} && shot.FlightSamples[0].Progress==0,"尾迹从枪口开始 "+i);
            t.Check(Math.Abs(shot.StartX-gun.X)<.3f && Math.Abs(path.From.X-gun.X)>.5f,
                "画面炮口不更改逻辑弹道 "+i);
            t.EqualFloat(0,fx.Age,"枪口第一帧完整播放 "+i);
        }
        t.Check(flashes.Count(f=>!string.IsNullOrEmpty(f.Sound))<=1,"双管同轮不重复叠加音量");
        var before=shots[0].Visual!.Value;
        target.TeleportTo(13,11);
        w.Update(.02f);
        var endpoint=shots[0].Visual!.Value.To;
        t.Check(before.From==shots[0].Visual!.Value.From && before.To!=endpoint && endpoint.Y==11,
            "追踪弹只更新末端，起点不随目标漂移");
        t.Check(shots[0].FlightSamples is {Count:>=3} samples && samples[0].End==before.To && samples[^1].End==endpoint,
            "拐弯后已经走过的烟迹保留历史落点");
        float expected=target.Hp-shots.Sum(s=>s.Damage*target.DamageMultiplierFor(s.Warhead));
        gun.ConfigureWeaponName("ChangedAfterLaunch");
        for(int i=0;i<50 && target.Hp==5000;i++)w.Update(.02f);
        var hits=w.Effects.Where(e=>e.Kind==EffectKind.Impact&&e.WeaponId=="TestGun").ToList();
        t.Check(hits.Count==2 && hits.All(e=>e.Anchor==endpoint&&e.Duration==1.1f),"换武器后仍使用原弹头和落点");
        t.EqualFloat(expected,target.Hp,"两发伤害各结算一次");
    }

    private static void CheckMunitions(TestRunner t,AlliedPresentation cfg,WeaponStyle style)
    {
        cfg.Apply(UnitRules.ParseSections("""
            [TestSonar]
            IsSonic=yes
            [WeaponMissileArcs]
            Rocket=2.5
            [TestVisual]
            Warhead=TestShell
            [TestQuiet]
            ImpactSilent=yes
            [TestNote]
            AnimList=MiniNuke - added 11/30
            """));
        t.Check(cfg.Weapon("TestSonar") is {Hidden:true,Beam:WeaponBeam.Sonic},"声波独立绘制且不重复画曳光");
        t.Equal("Small",cfg.Impact(cfg.Weapon("TestVisual"),new WarheadRule {Name="Other"},1),
            "显示段选定的弹头不被旧战斗表覆盖");
        t.Check(cfg.Impact(cfg.Weapon("TestQuiet"),new WarheadRule {Anim="Big"},99)==null,"显式禁用命中优先");
        t.Equal("MiniNuke",cfg.Impact(cfg.Weapon(null),new WarheadRule{Name="TestNote"},1),"弹头名剔除编辑备注");
        var missile=new WeaponPath(new(2,5,8),new(8,5,8),style,false,cfg.MissileArc("Rocket"));
        t.Check(Ra2Game.MissilePitch(missile,0)>0 && Ra2Game.MissilePitch(missile,1)<0,"导弹先爬升再俯冲");
        t.EqualFloat(0,Ra2Game.MissilePitch(missile,.5f),"弧顶导弹姿态水平");
        t.EqualFloat(2.5f,missile.Arch(null,.5f),"导弹飞行弧高由 INI 指定");
        var flat=missile with {MissileArc=0};
        t.EqualFloat(-10,Ra2Game.Exhaust(flat,0,Vector2.Zero,10).X,"离架时以导弹中心为锚");
        t.EqualFloat(-20,Ra2Game.Exhaust(flat,1,Vector2.Zero,10).X,"抵达时弹尖落在目标点");
        t.Check(Ra2Game.RackEmpty(0,12,.9f)&&!Ra2Game.RackEmpty(11,12,.9f)&&
            !Ra2Game.RackEmpty(float.MaxValue,12,.9f),"开火后空架，装填完成后恢复");
        var frames=Enumerable.Range(0,10).Select(k=>Ra2Game.WeaponFrameIndex(k,5,1,3,2));
        t.Check(frames.SequenceEqual(new[]{0,1,2,1,2,1,2,3,4,-1}),"中间循环后保留收尾帧，结束后不钉尾帧");
        t.Equal(-1,Ra2Game.WeaponFrameIndex(3,3,1,1,99),"空循环段不延长动画");
    }

    private static void CheckSilo(TestRunner t,AlliedPresentation cfg)
    {
        cfg.Apply(UnitRules.ParseSections("""
            [WeaponPresentation]
            NuclearCarrier=TestCarrier
            NuclearPayload=TestPayload
            [TestCarrier]
            Projectile=TestUp
            [TestPayload]
            Warhead=TestNuke
            Projectile=TestDown
            [TestNuke]
            AnimList=Blast
            [General]
            NukeTakeOff=Ignition
            [WeaponPorts]
            namisl.PrimaryFireFLH=0,0,128
            """));
        cfg.RegisterClip("Ignition",.8f);
        cfg.RegisterClip("Blast",3.3f);
        var world=new GameWorld(40,40){TrackOutcome=false};
        var site=world.PlaceStructure(BuildingCatalog.SovietMissileSilo,0,4,4,3,3,0,true)!;
        var victim=world.Spawn("amcv",1,20,20,0,8000);
        site.AdvanceSuperWeapon(200);
        t.Check(world.FireSuperWeapon(site,20,20) && world.MissileFlights.Count==1,"发射井只创建一枚预警导弹");
        if(world.MissileFlights.Count!=1)return;
        var flight=world.MissileFlights[0];
        t.Check(flight.LaunchSite==site.Id && flight.Launcher=="TestUp" && flight.Payload=="TestPayload",
            "升空、弹头与所属发射井来自同一飞行记录");
        t.Check(world.Effects.Any(e=>e.Anim=="Ignition" && e.Anchor==flight.Port && e.Anchor?.Lift==16),
            "核弹从配置的发射井口起飞");
        float hp=victim.Hp;
        for(int i=0;i<15;i++)world.Update(.1f);
        t.Check(world.MissileFlights.Count==1 && victim.Hp==hp,"预警期间只播画面不提前伤害");
        for(int i=0;i<8;i++)world.Update(.1f);
        t.Check(world.MissileFlights.Count==0 && victim.Hp<hp,"倒计时到点后移除弹体并结算");
        t.Equal(2,world.Effects.Count(e=>e.Kind==EffectKind.Explosion && e.X==20 && e.Y==20),
            "重用核爆的两个地表及声音事件");
        t.Check(world.Effects.Count(e=>e.Kind==EffectKind.Explosion && !e.NoSprite && e.X==20 && e.Y==20)==1 &&
            world.Effects.Any(e=>e.Anim=="Blast" && e.Duration==3.3f),"核爆只绘制一套完整弹头");
    }

    private static void CheckDomains(TestRunner t,AlliedPresentation cfg)
    {
        var world=new GameWorld(32,32){TrackOutcome=false};
        world.FillTerrain(8,8,8,8,TerrainType.Water);
        var ship=world.Spawn("lcrf",1,10.5f,10.5f,0,5000);
        ship.ConfigureTransport(true,4);
        var gun=world.Spawn("gtnk",0,7.5f,10.5f,2,4000);
        gun.ConfigureWeaponName("TestGun");
        gun.ConfigureWeapon(new ProjectileRule {Kind=ProjectileKind.Shell,Speed=20},new WarheadRule{Name="TestShell"});
        world.OrderAttack(new[]{gun},ship);
        for(int i=0;i<200 && ship.Hp==5000;i++)world.Update(.02f);
        t.Check(ship.Hp<5000 && world.Effects.Any(e=>e.Kind==EffectKind.Impact && e.VisualOnly && e.Anchor?.Lift>0)
            && !world.Effects.Any(e=>e.Kind==EffectKind.WaterSplash),"水面舰体命中动画不被空水面水花吞掉");
        cfg.Apply(UnitRules.ParseSections("[WeaponPresentation]\nShipHitAnimation=no"));
        t.Check(!cfg.HullHit(ship),"舰体表现开关支持 INI 覆盖");
        var air=new GameWorld(32,32){TrackOutcome=false};
        var jet=air.Spawn(ProductCatalog.IntruderType,1,13,10,0,5000);
        jet.ConfigureAircraft(3,2,2);jet.TakeOff();
        for(int i=0;i<20;i++)air.Update(.05f);
        var aa=air.Spawn("gtnk",0,10,10,1,4000);
        aa.ConfigureAntiAirWeapon(24,40,1,new ProjectileRule {Kind=ProjectileKind.Missile,Speed=40,Homing=true},
            new WarheadRule{Name="TestShell"},100);
        cfg.Apply(UnitRules.ParseSections("[WeaponAir]\ngtnk=TestGun\n[WeaponPorts]\ngtnk.SecondaryFireFLH=0,0,192"));
        air.OrderAttack(new[]{aa},jet);
        for(int i=0;i<120 && !air.Effects.Any(e=>e.Kind==EffectKind.Impact);i++)air.Update(.02f);
        t.Check(air.Effects.Any(e=>e.Kind==EffectKind.Muzzle && e.WeaponId=="TestGun" && e.Anchor?.Lift==24),
            "对空弹使用副武器挂点");
        t.Check(air.Effects.Any(e=>e.Kind==EffectKind.Impact && e.Altitude>0 && e.Anchor?.Lift>30),
            "命中空中目标按实际飞行高度爆开");
        cfg.Apply(UnitRules.ParseSections("[WeaponPresentation]\nEnabled=no"));
        t.Check(cfg.MissileArc("Rocket")==0 && cfg.Weapon("TestSonar").Beam==WeaponBeam.None,
            "关闭自定义武器表现不残留导弹弧线或声波");
    }
}
#endif
