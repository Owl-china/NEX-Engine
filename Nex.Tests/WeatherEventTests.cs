#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class WeatherEventTests
{
    private static readonly WeatherType[] Vortices =
        [WeatherType.Tornado, WeatherType.DustDevil, WeatherType.FireWhirl, WeatherType.Waterspout];

    public static void Run(TestRunner t)
    {
        WeatherEvents.Reset();
        try
        {
            Layers(t);
            WeatherEvents.Reset();
            Scheduling(t);
            WeatherEvents.Reset();
            Surfaces(t);
            Electric(t);
            WeatherEvents.Reset();
            WindTransitions(t);
            WeatherEvents.Reset();
            Lens(t);
            VortexProjection(t);
            WeatherEvents.Reset();
            LayeredWind(t);
            WeatherEvents.Reset();
            VortexInteractionTests.Run(t);
        }
        finally { WeatherEvents.Reset(); }
    }

    private static void Apply(string value) => WeatherEvents.Apply(UnitRules.ParseSections(value));

    private static void LayeredWind(TestRunner t)
    {
        var jet=new Nex.Engine.UnitLight(Vector3.UnitZ,1,Vector3.UnitZ,Vector3.Zero);
        var sky=new WeatherOverlay();
        foreach(var kind in Vortices)
        {
            var rule=WeatherEvents.Find(kind)!;
            t.Check(rule.FlowDetail==1 && rule.SkirtDensity==1,"四种风柱缺配置时保留完整光学主体 "+kind);
            var map=new GameWorld(56,56);
            if(rule.Water) map.FillTerrain(0,0,56,56,TerrainType.Water);
            Apply($"[Weather.{kind}]\nTravel=0");
            var field=new VortexField();
            field.RequestSite(map,kind,new(25,26));
            field.Step(map,kind,1,2,.618f);
            var prior=field.RenderPhase(1);
            field.Step(map,kind,1,6,1/60f);
            var middle=field.RenderPhase(.5f);
            t.Check(field.RenderPhase(0)==prior && field.RenderPhase(1).Path==field.Path() &&
                MathF.Abs(middle.Age-.5f*(prior.Age+field.Age))<.00001f &&
                MathF.Abs(middle.Spin-.5f*(prior.Spin+field.Spin))<.00001f &&
                Vector2.Distance(middle.Wind,.5f*(prior.Wind+field.Wind))<.00001f &&
                middle.Path.At(0)==Vector2.Zero && middle.Path!=prior.Path && middle.Path!=field.Path(),
                "高刷新率下云带、弯曲轴线与单位共用插值进度 "+kind);
            field.RequestSite(map,kind,new(11,13));
            field.Step(map,kind,1,6,1/60f);
            var restarted=field.RenderPhase(0);
            t.Check(restarted.Spin==0 && restarted.Age==0 && field.Previous==new Vector2(11,13),
                "重新定位风柱不会把上一根风柱的相位带入新位置 "+kind);
            Set(sky,map);
            for(int i=0;i<70;i++) sky.Update(1/30f,kind,1,1040,690);
            var q=sky.VortexPosition!.Value;
            float x=(q.X-30)/60+q.Y/30, y=(30-q.X)/60+q.Y/30;
            var light=sky.WindLight(jet,x,y,0);
            t.Check(light.Direct<jet.Direct && light.Radiance.LengthSquared()>.0001f &&
                MathF.Abs(light.LocalDirection.LengthSquared()-1)<.0002f &&
                (rule.Water ? light.Radiance.Z>light.Radiance.X : light.Radiance.X>light.Radiance.Z),
                "车体受风场局部光照，材质色温随介质变化 "+kind);
            t.Check(sky.WindLight(jet,x+90,y,0)==jet,"风场外的照明保持原样 "+kind);
            float plane=sky.VortexDepth;
            var far=SceneItem.Point(x-.4f,y,-2,5);
            var near=SceneItem.Point(x+.4f,y,-2);
            var building=new SceneItem(x-.5f,y-.5f,1,1,null,null,-1);
            t.Check(WeatherOverlay.WindDepth(far,plane,30/rule.Height)<0 &&
                WeatherOverlay.WindDepth(near,plane,30/rule.Height)>0 &&
                MathF.Abs(WeatherOverlay.WindDepth(building,plane,30/rule.Height))<.0001f,
                "离地排序偏移和建筑占地不会反转风柱相对深度 "+kind);
            Apply($"[Weather.{kind}]\nFlowDetail=0\nSkirtDensity=.37");
            Apply($"[Weather.{kind}]\nFlowDetail=NaN\nSkirtDensity=Infinity");
            var noDetail=WeatherEvents.Find(kind)!;
            t.Check(sky.WindLight(jet,x,y,0)==jet && noDetail.FlowDetail==0 &&
                noDetail.SkirtDensity==.37f && noDetail.Impact==rule.Impact,
                "覆盖与非法值回退不改变卷吸参数 "+kind);
            Apply($"[Weather.{kind}]\nFlowDetail=17\nSkirtDensity=-1");
            t.Check(WeatherEvents.Find(kind) is { FlowDetail:1.5f, SkirtDensity:0 },
                "悬沙浓度和卷流细节各自钳位 "+kind);
            sky.Update(.02f,WeatherType.Clear,0,1040,690);
            t.Check(sky.WindLight(jet,x,y,0)==jet && float.IsPositiveInfinity(sky.VortexDepth),
                "风柱消散后不残留受光和遮挡 "+kind);
            sky.ReleaseWeatherTextures();
        }
    }

    private static void Layers(TestRunner t)
    {
        var original=WeatherRules.ForTheater(".tem");
        t.Equal(3,original.Count(v=>v==WeatherType.Tornado),"默认常温龙卷风三票");
        t.Check(!WeatherRules.ForTheater("lun").Any(), "月面没有随机电磁风暴或风柱");
        t.Check(!WeatherRules.ForTheater("TEM",true,false).Contains(WeatherType.Waterspout),
            "纯陆地自动排程排除海龙卷");
        t.Check(!WeatherRules.ForTheater(".des",false,true).Any(v=>Vortices.Contains(v) && v!=WeatherType.Waterspout),
            "沙漠纯水域不能抽到地面风柱");
        t.Check(!WeatherRules.ForTheater("TEM",false,true).Contains(WeatherType.Tornado),
            "未找到陆地时排除龙卷风");
        Apply("""
            [weather.tornado]
            Theaters=URB, .SNO
            Weight.SNO=-1
            Weight=19
            Rotation=-1.25
            Height=350
            Sound=.55
            ResponseRadius=99
            FocusInLab=no
            [Weather.Waterspout]
            Enabled=no
            """);
        Apply("""
            [Weather.Tornado]
            weight=180
            Travel=-900
            HEIGHT=NaN
            Rotation=-Infinity
            MinSeconds=15
            MaxSeconds=13
            MinIntensity=.9
            MaxIntensity=.8
            WaveStrength=.83
            Response=-10
            Warn=no
            [Weather.ElectromagneticStorm]
            DischargeSeconds=0
            """);
        var p=WeatherEvents.Find(WeatherType.Tornado)!;
        t.Check(p.Weight==100 && p.Rotation==-1.25f && p.Height==350 && p.Travel==0,
            "覆盖顺序、大小写、数值越界和非有限数");
        t.Check(p.MinSeconds==15 && p.MaxSeconds==15 && p.MaxIntensity==.9f && p.MinIntensity==.9f,
            "持续时间和强度上限不能低于下限");
        t.Check(!p.FocusInLab && p.Response==0 && p.ResponseRadius==99 && !WeatherRules.IsExtreme(p.Type),
            "试验场定位、局地反馈和预警开关可以覆盖");
        t.Check(!WeatherRules.ForTheater("tem").Contains(p.Type) &&
            WeatherRules.ForTheater(".urb").Count(v=>v==p.Type)==100 &&
            WeatherRules.ForTheater("SNO").Count(v=>v==p.Type)==100,
            "改剧场或权重后旧票池失效");
        t.Check(!WeatherRules.ForTheater(".sno").Contains(WeatherType.Waterspout) &&
            !WeatherEvents.Find(WeatherType.Waterspout)!.Enabled,"总开关禁用自动和手动天气");
        t.EqualFloat(.83f,SeaWaves.TargetStrength(p.Type,1),"海况沿用波浪系统并跟随 INI");
        t.EqualFloat(3,WeatherEvents.Find(WeatherType.ElectromagneticStorm)!.DischargeSeconds,"主放电最短间隔");
        var beds=new List<WeatherBed>();
        WeatherAudioPlan.Collect(new(p.Type,1),beds);
        t.Check(beds.Count==2 && MathF.Abs(beds[0].Volume-.65f*.55f)<.0001f, "风柱环境音按 INI 缩放");
        Apply("[Weather.Tornado]\nWeight=0\nEnabled=yes");
        t.Check(WeatherEvents.Find(p.Type)!.Enabled && !WeatherRules.ForTheater("urb").Contains(p.Type),
            "零权重只停用自动排程");
    }

    private static void Scheduling(TestRunner t)
    {
        Apply("""
            [Weather.ElectromagneticStorm]
            Theaters=SNO
            Weight=64
            MinSeconds=4
            MaxSeconds=4
            MinIntensity=.624
            MaxIntensity=.624
            """);
        bool seen=false;
        for(int seed=0;seed<64 && !seen;seed++)
        {
            var scheduler=new WeatherScheduler(seed);
            int seconds=0;
            for(int tick=0;tick<300;tick++)
            {
                var request=scheduler.Update(1,".sno",true,false);
                if (scheduler.Warning?.Type==WeatherType.ElectromagneticStorm) seconds++;
                if (request is not { } value) continue;
                if (value.Type!=WeatherType.ElectromagneticStorm) break;
                seen=true;
                t.Equal(WeatherScheduler.WarningSeconds,seconds,"电磁风暴预警有完整倒计时");
                t.EqualFloat(.624f,value.Intensity,"INI 的强度区间进入实际排程");
                t.Check(scheduler.Update(3,".sno",true,false)==null &&
                    scheduler.Update(1,".sno",true,false)?.Type==WeatherType.Clear,"INI 四秒持续时间到点收晴");
                break;
            }
        }
        t.Check(seen,"极端天气可以按新权重出现");
    }

    private static void Set(WeatherOverlay sky,GameWorld world) =>
        sky.SetView(world,520,-292,1,viewWidth:1040,viewHeight:690);

    private static void WindTransitions(TestRunner t)
    {
        Apply("""
            [weather.view]
            WindResponseSeconds=.02
            LensStrength=2.7
            [Weather.ElectromagneticStorm]
            ArcStrength=-2
            GaleStrength=7
            """);
        Apply("[Weather.View]\nwindresponseseconds=NaN\nLensStrength=Infinity");
        t.Check(WeatherEvents.WindResponseSeconds==.25f && WeatherEvents.LensStrength==1.5f,
            "风响应与镜头倍率限幅，非法覆盖保留前一层");
        var em=WeatherEvents.Find(WeatherType.ElectromagneticStorm)!;
        t.Check(em.GaleStrength==1.5f && em.ArcStrength==0,"狂风和电弧分别限幅");
        Apply("[Weather.View]\nWindResponseSeconds=7\nLensStrength=-1");
        t.Check(WeatherEvents.WindResponseSeconds==5 && WeatherEvents.LensStrength==0,"最长响应时间和镜头总开关");
        Apply("[Weather.View]\nWindResponseSeconds=1\nLensStrength=1");
        var world=new GameWorld(32,32);
        var sky=new WeatherOverlay();
        sky.SetView(world,400,-160,1,viewWidth:800,viewHeight:520);
        sky.Update(.05f,WeatherType.ElectromagneticStorm,1,800,520);
        t.Check(sky.ElectricGale==1.5f && sky.ElectricCurrent==0,"电流可独立关闭");
        Apply("[Weather.ElectromagneticStorm]\nGaleStrength=0\nArcStrength=.4");
        sky.Update(.05f,WeatherType.ElectromagneticStorm,1,800,520);
        t.Check(sky.ElectricGale==0 && sky.ElectricCurrent==.4f,"狂风可独立关闭");
        sky.Update(.01f,WeatherType.Aurora,1,800,520);
        t.Check(sky.ElectricGale==0 && sky.ElectricCurrent==0,"离开电磁风暴清除电场");

        Vector2 Turn(int fps,int direction,WeatherType type,out bool stable)
        {
            var overlay=new WeatherOverlay { WindDirection=direction };
            overlay.SetView(world,400,-160,1,viewWidth:800,viewHeight:520);
            float dt=1f/fps;
            overlay.Update(dt,type,1,800,520);
            var initial=overlay.WindVelocity;
            var travel=overlay.WindTravel;
            overlay.WindDirection=direction-4;
            overlay.Update(0,type,1,800,520);
            stable=MathF.Abs(initial.LengthSquared()-1)<.0001f &&
                overlay.WindVelocity==initial && overlay.WindTravel==travel;
            float dot=1;
            for (int j=0;j<fps;j++)
            {
                overlay.Update(dt,type,1,800,520);
                var v=overlay.WindVelocity;
                float next=Vector2.Dot(initial,v);
                stable &= MathF.Abs(initial.X*v.Y-initial.Y*v.X)<.0001f && next<=dot+.00001f &&
                    dot-next<3.1f*dt && Vector2.Distance(travel,overlay.WindTravel)<290*dt;
                dot=next;
                travel=overlay.WindTravel;
            }
            stable &= MathF.Abs(dot+.8f)<.0002f;
            return overlay.WindVelocity;
        }
        WeatherType[] types=[WeatherType.Wind,WeatherType.Blizzard,WeatherType.Storm,
            WeatherType.Rain,WeatherType.Snow,WeatherType.Sandstorm,WeatherType.HeavyRain,WeatherType.Hail];
        for(int i=0;i<8;i++)
        {
            var speed30=Turn(30,i,types[i],out var a);
            var speed60=Turn(60,i,types[i],out var b);
            var speed120=Turn(120,i,types[i],out var c);
            t.Check(a && b && c && Vector2.Distance(speed30,speed60)<.0001f &&
                Vector2.Distance(speed30,speed120)<.0001f,
                "换成反向风先减速过零，横向不扫过，30/60/120 Hz 同时完成九成变化 "+types[i]);
        }
        bool bound=true;
        for(int i=0;i<176;i++)
        {
            sky.WindDirection=(7*i/5)%8;
            var before=sky.WindVelocity;
            sky.Update(1f/60,WeatherType.Rainstorm,1,800,520);
            bound &= sky.WindVelocity.LengthSquared()<1.001f && Vector2.Distance(before,sky.WindVelocity)<.062f;
        }
        t.Check(bound,"连续快速改向仍保持有限速度且不跳转");
        var clear=new WeatherOverlay { WindDirection=6 };
        Set(clear,world);
        bool gentle=true;
        for(int i=0;i<300;i++)
        {
            if (i==90) clear.WindDirection=2;
            var old=clear.CloudShear;
            clear.Update(1f/60,WeatherType.Clear,0,1040,690);
            gentle &= Vector2.Distance(clear.CloudShear,old)<.104f && clear.CloudShear.Y==0;
        }
        t.Check(gentle && clear.CloudShear.X>.54f,"晴天反向不翻转云体，尾缘剪切先减弱再改变方向");
    }

    private static void Lens(TestRunner t)
    {
        var world=new GameWorld(32,32);
        var sky=new WeatherOverlay();
        void View(float x,float y,float z) => sky.SetView(world,x,y,z,viewWidth:2320,viewHeight:600);
        void Step(WeatherType type,int frames,float intensity=1)
        {
            for (int i=0;i<frames;i++) sky.Update(1f/30,type,intensity,2320,600);
        }
        View(830,-90,1);
        Step(WeatherType.Rainstorm,155);
        t.Check(sky.LensCount>0 && sky.LensCount<=GraphicsQuality.Active.LensDropLimit,
            "超宽屏上真实水珠和尾迹残珠共用画质上限");
        var initial=Enumerable.Range(0,sky.LensCount).Select(sky.LensLocation).ToArray();
        View(-2270,-714,3.5f);
        sky.WindDirection=2;
        sky.Update(0,WeatherType.Rainstorm,1,2320,600);
        t.Check(initial.SequenceEqual(Enumerable.Range(0,sky.LensCount).Select(sky.LensLocation)),
            "滚屏、缩放和零时间切风不移动水珠");
        View(830,-90,1);
        Step(WeatherType.Clear,2,0);
        t.Check(sky.LensCount>0,"初晴暂留水痕");
        Step(WeatherType.Clear,96,0);
        t.Check(sky.LensCount==0,"转晴自动清理水痕");
        Step(WeatherType.AcidRain,45);
        t.Check(sky.LensCount>0,"酸雨独立产生有色水珠");
        Step(WeatherType.Aurora,1);
        t.Check(sky.LensCount==0,"极光镜头不残留上一场雨的镜头水珠");
        Step(WeatherType.Rain,8);
        int light=sky.LensCount;
        Apply("[Weather.View]\nLensStrength=0");
        Step(WeatherType.Rainstorm,31);
        t.Check(light>0 && sky.LensCount==0,"镜头倍率为零不会继续分配水滴");
        Apply("[Weather.View]\nLensStrength=1");
        Step(WeatherType.Hail,17);
        int hail=sky.LensCount;
        Set(sky,new GameWorld(32,32));
        t.Check(hail>0 && sky.LensCount==0,"更换地图立即清除旧镜头和水珠");
        Step(WeatherType.LightRain,32);
        light=sky.LensCount;
        Step(WeatherType.Rainstorm,63);
        t.Check(light>0 && light<sky.LensCount,"镜头粒子密度跟随雨量");
    }

    private static void VortexProjection(TestRunner t)
    {
        var plateau=new GameWorld(40,40);
        plateau.SetTileLevels(Enumerable.Repeat((byte)4,1600).ToArray());
        var sky=new WeatherOverlay();
        sky.SetView(plateau,464,-123,1,4,viewWidth:920,viewHeight:650);
        sky.Update(.03f,WeatherType.Tornado,1,920,650);
        var path=sky.PathOfVortex();
        t.Check(sky.VortexPosition is {} q && MathF.Abs(sky.VortexDepth-q.Y/15-4)<.001f &&
            path.At(0)==Vector2.Zero,"风柱下端固定在地表并恢复地格高度用于近景遮挡");
        bool stable=true;
        for (int i=0;i<210;i++)
        {
            sky.WindDirection=(i/27)%8;
            sky.Update(1/60f,WeatherType.Tornado,1,920,650);
            var next=sky.PathOfVortex();
            stable &= next.At(0)==Vector2.Zero && Vector2.Distance(next.At(1),path.At(1))<.017f &&
                      Vector2.Distance(next.At(.37f),path.At(.37f))<.013f;
            path=next;
        }
        t.Check(stable,"上部云底与卷起的碎屑连续随风弯曲");
        sky.Update(.01f,WeatherType.Clear,0,920,650);
        t.Check(float.IsPositiveInfinity(sky.VortexDepth),"无风柱时不插入深度绘制");
    }

    private static void Surfaces(TestRunner t)
    {
        var dry=new GameWorld(48,48);
        var lake=new GameWorld(48,48);
        lake.FillTerrain(0,0,48,48,TerrainType.Water);
        var river=new GameWorld(48,48);
        river.FillTerrain(21,0,3,48,TerrainType.Water);
        var sky=new WeatherOverlay();
        foreach (var type in Vortices)
        {
            bool sea=type==WeatherType.Waterspout;
            Set(sky,sea?dry:lake);
            sky.Update(.016f,type,1,1040,690);
            t.Check(!sky.HasVortexSurface(type) && sky.VortexPosition==null,"错误地形不生成 "+type);
            Set(sky,river);
            bool legal=true;
            for (int frame=0;frame<520;frame++)
            {
                sky.WindDirection=(frame/65)%8;
                sky.Update(1/30f,type,1,1040,690);
                if (sky.VortexPosition is not { } q) { legal=false;break; }
                int x=(int)MathF.Floor((q.X-30)/60+q.Y/30);
                int y=(int)MathF.Floor((30-q.X)/60+q.Y/30);
                if ((uint)x>=48 || (uint)y>=48 || (river.TerrainAt(x,y)==TerrainType.Water)!=sea)
                { legal=false;break; }
            }
            t.Check(legal,"窄河八向风下落点不跨岸 "+type);
            sky.Update(.016f,WeatherType.Clear,0,1040,690);
            t.Check(sky.VortexPosition==null, "转晴立即回收风柱 "+type);
        }
        Apply("[Weather.DustDevil]\nTravel=0\nLifetime=6");
        Set(sky,dry);
        sky.Update(.01f,WeatherType.DustDevil,1,1040,690);
        var start=sky.VortexPosition;
        for (int frame=0;frame<110;frame++) sky.Update(.05f,WeatherType.DustDevil,1,1040,690);
        t.Check(sky.LabFrameCorrection()==Vector2.Zero,"风柱完整时不移动试验镜头");
        t.Check(start.HasValue && start==sky.VortexPosition,"Travel=0 时只旋转不移动");
        sky.SetView(dry,840,-292,1,viewWidth:1040,viewHeight:690);
        var correction=sky.LabFrameCorrection();
        t.Check(correction.X>0,"风柱靠边时的取景校正方向");
        sky.SetView(dry,840-correction.X,-292-correction.Y,1,viewWidth:1040,viewHeight:690);
        t.Check(sky.LabFrameCorrection()==Vector2.Zero && sky.VortexPosition==start,
            "取景只校正一次，世界落点不变");
        sky.SetView(dry,840,-292,1,viewWidth:1040,viewHeight:690);
        Apply("[Weather.DustDevil]\nFocusInLab=no");
        t.Check(sky.LabFrameCorrection()==Vector2.Zero,"INI 关闭自动取景");
        for(int i=0;i<20;i++) sky.Update(.05f,WeatherType.DustDevil,1,1040,690);
        t.Check(sky.VortexPosition.HasValue && start!=sky.VortexPosition,"寿命结束才进入下一轮选点");
        sky.WindDirection=2;
        for(int i=0;i<90;i++)sky.Update(.05f,WeatherType.Wind,1,1040,690);
        t.Check(sky.CrownMotion(400,345).X>0,"右风带动树冠向右");
        sky.WindDirection=6;
        for(int i=0;i<90;i++)sky.Update(.05f,WeatherType.Wind,1,1040,690);
        t.Check(sky.CrownMotion(400,345).X<0,"反向风平滑换向");
    }

    private static void Electric(TestRunner t)
    {
        var sky=new WeatherOverlay();
        var map=new GameWorld(24,24);
        sky.SetView(map,400,0,1,viewWidth:800,viewHeight:600);
        void Run(WeatherType type, int frames)
        {
            for (int i=0;i<frames;i++) sky.Update(.05f,type,1,800,600);
        }
        Run(WeatherType.Aurora,160);
        t.Check(sky.PulseVersion==0 && sky.StrikeVersion==0,"极光不放电、不触发打雷");
        Apply("[Weather.ElectromagneticStorm]\nDischargeSeconds=3");
        Run(WeatherType.ElectromagneticStorm,100);
        t.Check(sky.PulseVersion==2 && sky.StrikeVersion==1,"主放电间隔三秒，另有首轮环境落雷");
        Run(WeatherType.Aurora,100);
        t.Check(sky.PulseVersion==2 && sky.VortexPosition==null,"从电磁风暴切到极光不会继续计时");
        Apply("[Weather.ElectromagneticStorm]\nDischargeSeconds=12");
        Run(WeatherType.ElectromagneticStorm,100);
        t.Equal(3,sky.PulseVersion,"增大放电间隔实际减少触发");
        Apply("[Weather.ElectromagneticStorm]\nEnabled=no");
        Run(WeatherType.ElectromagneticStorm,360);
        t.Equal(3,sky.PulseVersion,"停用后不再触发放电");
    }
}
#endif
