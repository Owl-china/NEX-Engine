#if NEX_BETA
using System;
using System.Linq;
using System.Numerics;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static partial class VortexInteractionTests
{
    private const float Tick=1f/60;
    private static void Config(string text)=>WeatherEvents.Apply(UnitRules.ParseSections(text));
    private static GameWorld Scene(WeatherType type,string options="",bool water=false)
    {
        WeatherEvents.Reset();
        Config($"[Weather.{type}]\nRiseSeconds=.2\nTravel=0\n{options}");
        var w=new GameWorld(32,32);
        if (water) w.FillTerrain(0,0,32,32,TerrainType.Water);
        w.SetWeather(type,1);
        w.Weather.SnapToTarget();
        if(!w.Vortex.RequestSite(w,type,new(16.5f,16.5f)))throw new Exception("风柱选点");
        return w;
    }

    private static void Advance(GameWorld w,int n)
    {
        for(int k=0;k<n;k++) w.Update(Tick);
    }

    public static void Run(TestRunner t)
    {
        try
        {
            var w=Scene(WeatherType.Tornado,Face("Side"));
            var a=w.Spawn("htnk",0,16.5f,16.5f,2,400);
            a.ConfigureSizeAndWeight(2,4.5f);
            var outside=w.Spawn("gtnk",0,24,19,2,400);
            float peak=0,roll=0;int lifts=0,drops=0;
            for(int k=0;k<253;k++)
            {
                w.Update(Tick);
                peak=Math.Max(peak,a.VortexHeight);
                roll=Math.Max(roll,MathF.Abs(a.VortexRoll));
                lifts+=w.VortexImpacts.Count(c=>c.Kind==VortexContact.Lift && c.Object==a.Id);
                drops+=w.VortexImpacts.Count(c=>c.Kind==VortexContact.Drop && c.Object==a.Id);
                if(k==65)
                {
                    t.Check(a.LiftedByVortex && a.Suspended && roll>.12f,$"卷起的重坦有翻滚并停用地面武器 {a.LiftedByVortex}/{a.Suspended}/{roll:F2}");
                    t.Check(!w.HasVehicleAt((int)a.X,(int)a.Y),"升空时释放地面占格");
                }
            }
            t.Check(lifts==1 && drops==1 && peak>60 && !a.LiftedByVortex && a.Hp<400 && a.Hp>0,
                $"重坦卷起和甩落各一次，最高 {peak:F1}，落地剩 {a.Hp:F1}，次数 {lifts}/{drops}");
            t.Check(w.HasVehicleAt((int)a.X,(int)a.Y) && w.IsPassable((int)a.X,(int)a.Y),"落地后重建车辆占格");
            t.Check(outside.Hp==400 && outside.X==24 && outside.Y==19,"作用范围外不动");
            w=Scene(WeatherType.Tornado);
            a=w.Spawn("gtnk",0,17.7f,16.5f,2,400);
            a.ConfigureSizeAndWeight(2,12);
            Advance(w,60);
            t.Check(!a.LiftedByVortex && a.X<17.65f && MathF.Abs(a.VortexLean)>.01f,"超重载具受侧向力但不离地");

            w=Scene(WeatherType.Tornado,"ForceRadius=4\nCoreRadius=2");
            a=w.Spawn("gtnk",0,16.5f,16.5f,2,400);
            a.ConfigureSizeAndWeight(2,1.5f);
            Advance(w,85);
            t.Check(a.LiftedByVortex,"换天气前已离地");
            w.SetWeather(WeatherType.Clear,0);w.Weather.SnapToTarget();
            Advance(w,60);
            t.Check(!w.Vortex.Active && !a.LiftedByVortex && w.IsInside(a.X,a.Y),"转晴后仍按重力落地");
            w.OrderMove(a,24,24);
            t.Check(a.HasPath && a.State==UnitState.Moving,"落地即接受移动指令并建立路径");
            // 车头沿用着陆方向，按原有每秒 75 度给足最大半圈的转向时间。
            var from=new Vector2(a.X,a.Y);Advance(w,144+60);
            t.Check(Vector2.Distance(from,new(a.X,a.Y))>.1f,"落地后能重新寻路");

            w=Scene(WeatherType.FireWhirl,"LiftWeight=0");
            a=w.Spawn("gtnk",0,16.5f,16.5f,2,300);
            Advance(w,30);
            float hp=a.Hp;
            t.Check(a.VortexFire>0 && hp<300 && hp>0,"火龙卷按接触时间灼伤车辆");
            w.SetWeather(WeatherType.Clear,0);w.Weather.SnapToTarget();
            Advance(w,210);
            t.Check(a.Hp<hp && a.VortexFire==0 && !a.IsDead,"离开火焰后余火衰减而非永久扣血");
            var saved=a.Hp;Advance(w,45);
            t.Check(a.Hp==saved,"余火熄灭后伤害停止");

            w=Scene(WeatherType.FireWhirl);
            a=w.Spawn("gtnk",0,16.5f,16.5f,2,75);
            Advance(w,60);
            t.Check(a.IsDead && !a.LiftedByVortex,"持续受热进入现有死亡流程");

            w=Scene(WeatherType.DustDevil);
            a=w.Spawn("gtnk",0,17.5f,16.5f,2,400);
            Advance(w,45);
            t.Check(a.X<17.5f && !a.LiftedByVortex && a.Hp==400,"尘卷风卷沙使车偏移，不击毁车辆");

            w=Scene(WeatherType.Waterspout,"",true);
            a=w.Spawn("dest",0,17.5f,16.5f,2,400);
            Advance(w,60);
            t.Check(a.IsNaval && !a.LiftedByVortex && a.X<17.5f && a.Hp==400,"海龙卷改变水面舰船漂移，舰船仍在水面");
            w.FillTerrain(3,3,1,1,TerrainType.Clear);
            t.Check(!w.Vortex.RequestSite(w,WeatherType.Waterspout,new(3.5f,3.5f)),"拒绝把海龙卷放在陆地");

            w=Scene(WeatherType.FireWhirl,"Interaction=no");
            a=w.Spawn("gtnk",0,16.5f,16.5f,2,90);
            Advance(w,120);
            t.Check(w.Vortex.Active && !w.Vortex.HasForce && a.Hp==90 && a.X==16.5f,"关闭交互保留风柱");

            w=Scene(WeatherType.Tornado,"MaxLifted=0\nPullSpeed=0\nSwirlSpeed=0");
            a=w.Spawn("gtnk",0,16.7f,16.5f,2,400);
            Advance(w,90);
            t.Check(!a.LiftedByVortex && a.X==16.7f && a.Y==16.5f,"卷起上限和两路速度可置零");

            w=Scene(WeatherType.Tornado,"Travel=42");
            var sky=new WeatherOverlay();
            var sky2=new WeatherOverlay();
            for(int i=0;i<160;i++)
            {
                Advance(w,1);
                sky.SetView(w,400,-130,1,viewWidth:850,viewHeight:620);
                sky.Update(Tick,WeatherType.Tornado,1,850,620);
                sky2.SetView(w,8000-i,-470,3,viewWidth:1900,viewHeight:900);
                sky2.Update(Tick,WeatherType.Tornado,1,1900,900);
            }
            t.Check(sky.VortexPosition==sky2.VortexPosition &&
                sky.VortexPosition==VortexField.Project(w,w.Vortex.Center),"镜头、缩放和绘制次数不改变世界路径");
            Landings(t);
            Vegetation(t);
            WindReach(t);
            WindLoads(t);
            WindPlants(t);
            WindFire(t);
            WindCrash(t);
            WindLanding(t);
            WindMotion(t);
            WindAircraft(t);
            Lab(t);
            WeatherEvents.Reset();Thunder(t);
        }
        finally { WeatherEvents.Reset(); }
    }
    private static void Landings(TestRunner t)
    {
        const string locked="CrashWeight=0\nCarrySeconds=.75\nLiftShear=0\nPullSpeed=0\nSwirlSpeed=0\nLandingSearch=2";
        var w=Scene(WeatherType.Tornado,locked);
        w.FillTerrain(0,0,32,32,TerrainType.Water);
        w.FillTerrain(16,16,1,1,TerrainType.Clear);
        var u=w.Spawn("gtnk",0,16.5f,16.5f,2,400);
        u.ConfigureDeployment(8,10,1);
        var carrier=w.Spawn("gtnk",0,9,8,2,400);
        carrier.ConfigureTransport(false,10);
        t.Check(carrier.CanCarry(u),"起飞前载具可进入运输工具");
        Advance(w,31);
        u.Deploy();
        t.Check(u.LiftedByVortex && !u.IsDeployTransactional && !carrier.CanCarry(u),"空中不部署或装载");
        Advance(w,85);
        t.Check(!u.LiftedByVortex && (int)u.X==16 && (int)u.Y==16 && u.Hp<400,"海岛拒绝非法水面落点");
        w=Scene(WeatherType.Tornado,locked);
        u=w.Spawn("gtnk",0,16.5f,16.5f,2,400);
        Advance(w,31);
        w.FillTerrain(0,0,32,32,TerrainType.Water);
        w.FillTerrain(6,6,1,1,TerrainType.Clear);
        Advance(w,85);
        t.Check(!u.LiftedByVortex && (int)u.X==6 && (int)u.Y==6,"空中地形改变后仍找到合法落点");
        w=Scene(WeatherType.Tornado,locked+"\nMaxLifted=1");
        w.FillTerrain(0,0,32,32,TerrainType.Water);
        w.FillTerrain(16,16,1,1,TerrainType.Clear);
        u=w.Spawn("gtnk",0,16.5f,16.5f,2,400);
        Advance(w,31);
        var block=w.Spawn("gtnk",0,16.5f,16.5f,2,400);
        block.ConfigureSizeAndWeight(1,20);
        Advance(w,85);
        t.Check(!u.LiftedByVortex && !u.Suspended && !u.IsDead && !block.IsDead,"唯一空地被占时不会永久挂起");
        w=Scene(WeatherType.Tornado);
        u=w.Spawn("gtnk",0,16.5f,16.5f,2,400);
        Advance(w,35);
        u.TakeDamage(1000);
        Advance(w,3);
        t.Check(u.IsDead && !u.LiftedByVortex && !u.Suspended,"空中死亡释放悬挂状态");
        w=Scene(WeatherType.Tornado,"DriftSeconds=0\nEyeRadius=.8\nVehicles=no\nInfantry=no");
        u=w.Spawn("gtnk",0,16.5f,16.5f,2,400);
        var man=w.Spawn("e1",0,17.5f,16.5f,1,150);
        Advance(w,70);
        t.Check(!u.LiftedByVortex && !man.LiftedByVortex && u.Hp==400 && man.Hp==150,"车辆和步兵开关有效");
        var center=w.Vortex.Center;
        t.Check(w.Vortex.GroundFlow(center,1)==Vector2.Zero &&
            w.Vortex.GroundFlow(center+new Vector2(.04f,0),1).Length()<.2f*
            w.Vortex.GroundFlow(center+Vector2.UnitX,1).Length(),"风眼内侧连续减速");
        var rim=w.Vortex.Profile!.Impact.CoreRadius-.03f;
        t.Check(!VortexFlight.CanLift(w.Vortex,rim,4) && VortexFlight.CanLift(w.Vortex,.15f,4),
            "升力随到核心的距离衰减");
        w=Scene(WeatherType.Waterspout,"SurfaceShips=no",true);
        u=w.Spawn("dest",0,17.5f,16.5f,2,500);
        Advance(w,60);
        t.Check(u.X==17.5f && u.Y==16.5f && u.VortexLean==0,"禁用水面舰船受力");
        w=Scene(WeatherType.FireWhirl);
        Advance(w,30);
        VortexHeat fire=default;
        fire.Advance(w.Vortex,.1f,Tick);
        fire.Advance(w.Vortex,0,Tick);
        t.Check(fire.Level>0 && fire.Level<=.1f,"擦过火缘后余火不能突然变强");
    }

    private static void Vegetation(TestRunner t)
    {
        var w=Scene(WeatherType.Tornado,"StripCount=1\nStripInterval=.2");
        w.FillTerrain(16,16,2,1,TerrainType.Decoration);
        w.RegisterWindPlant(16,16,17,true);
        w.RegisterWindPlant(16,16,18,false);
        int tree=0,grass=0;
        for(int i=0;i<115;i++)
        {
            w.Update(Tick);
            foreach(var e in w.VortexImpacts)
            {
                if(e.Kind==VortexContact.Tree && e.Object==17)tree++;
                if(e.Kind==VortexContact.Cover && e.Object==18)grass++;
            }
            if(i==11)t.Check(tree==1 && grass==0,"植被每步优先处理有占格的树木");
        }
        t.Check(tree==1 && grass==1 && w.WindPlantRemoved(16,16,false) && w.WindPlantRemoved(16,16,true),
            "同一株植物只移除一次");
        t.Check(w.IsPassable(16,16) && !w.IsPassable(17,16),"拔树打通路径，未登记的石块保持阻挡");
        w=Scene(WeatherType.DustDevil,"StripRadius=2\nUprootTrees=no");
        w.FillTerrain(16,16,1,1,TerrainType.Decoration);
        w.RegisterWindPlant(16,16,19,true);
        w.RegisterWindPlant(16,16,20,false);
        Advance(w,90);
        t.Check(!w.IsPassable(16,16) && w.WindPlantRemoved(16,16,true),"关闭尘卷风的树木交互时只清理松散草木");
        w=Scene(WeatherType.DustDevil);
        w.FillTerrain(16,16,1,1,TerrainType.Decoration);
        w.RegisterWindPlant(16,16,19,true);
        tree=0;
        for(int i=0;i<100;i++)
        {
            w.Update(Tick);
            tree+=w.VortexImpacts.Count(c=>c.Kind==VortexContact.Tree);
        }
        t.Check(tree==1 && w.IsPassable(16,16) && w.Vortex.Profile?.Impact.WoodPieces==2,
            "尘卷风默认也可折木，清障和接触事件各一次");
    }

    private static void Lab(TestRunner t)
    {
        var w=Scene(WeatherType.Tornado);
        var sky=new WeatherOverlay();
        sky.SetView(w,420,-180,1,viewWidth:900,viewHeight:600);
        Vector2 q=new(12.5f,12.5f);
        var hit=VortexField.Project(w,q)+new Vector2(420,-180);
        bool ok=sky.PlaceVortex(hit.X,hit.Y,WeatherType.Tornado);
        Advance(w,1);
        t.Check(ok && Vector2.Distance(w.Vortex.Center,q)<.01f,"试验场屏幕选点转换到地面");
        t.Check(!sky.PlaceVortex(hit.X,hit.Y,WeatherType.Waterspout),"陆地不能放置海龙卷");
        Config("[Weather.Tornado]\nLabPlacement=no\nForceRadius=1.7\nCoreRadius=8\nLandingSearch=88\nLiftShear=-1\nDriftSeconds=NaN");
        var f=WeatherEvents.Find(WeatherType.Tornado)!.Impact;
        t.Check(!sky.PlaceVortex(hit.X,hit.Y,WeatherType.Tornado) && f.CoreRadius==1.7f &&
            f.LandingSearch==24 && f.LiftShear==0 && float.IsFinite(f.DriftSeconds),"交互规则覆盖、禁用及限幅");
    }

    private static void Thunder(TestRunner t)
    {
        Config("[Weather.ElectromagneticStorm]\nFirstLightning=.25\nThunderDelay=.2\nThunderMaxDelay=.2\nLightningMin=4\nLightningMax=4");
        var sky=new WeatherOverlay();
        sky.SetView(new GameWorld(26,26),460,-100,1,viewWidth:900,viewHeight:600);
        void Run(WeatherType type,int n){for(int i=0;i<n;i++)sky.Update(Tick,type,1,900,600);}
        Run(WeatherType.ElectromagneticStorm,18);
        t.Check(sky.StrikeVersion==1 && sky.ThunderVersion==0,"电磁风暴先闪电再滚雷");
        Run(WeatherType.ElectromagneticStorm,50);
        t.Check(sky.ThunderVersion==1 && sky.ThunderVolume>0 && sky.PulseVersion==0,"环境雷声与电流脉冲独立");
        Run(WeatherType.ElectromagneticStorm,198);
        t.Check(sky.StrikeVersion==2 && sky.ThunderVersion==1,"第二次雷声还在传播中");
        Run(WeatherType.Clear,180);
        t.Check(sky.ThunderVersion==1,"离开电磁风暴撤销未到达的雷声");
        Config("[Weather.ElectromagneticStorm]\nLightning=no");
        Run(WeatherType.ElectromagneticStorm,180);
        t.Check(sky.StrikeVersion==2 && sky.ThunderVersion==1 && sky.PulseVersion==2,"关闭环境落雷仍有原有脉冲");
    }
}
#endif
