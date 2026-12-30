#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Nex.App;
using V=System.Numerics.Vector2;
using Nex.Core;
using T=Nex.Core.WeatherType;
using C=Nex.Core.WeatherClimate;

namespace Nex.Tests;

internal static class WeatherClimateTests
{
    static void Apply(string ini)=>WeatherEvents.Apply(UnitRules.ParseSections(ini));
    static void ReadBeta()
    {
        WeatherEvents.Reset();
        Apply(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"rules","rulesmd.beta.ini")));
    }
    public static void Run(TestRunner t)
    {
        try
        {
            var kinds=Enum.GetValues<T>();
            WeatherEvents.Reset();
            var builtin=WeatherEvents.Schedule;
            ReadBeta();
            var beta=WeatherEvents.Schedule;
            foreach(var kind in kinds)t.Equal(builtin[kind],beta[kind],kind+" 规则文件和缺省排程一致");
            t.Check(builtin.Groups.SequenceEqual(beta.Groups) && builtin.Settings==beta.Settings,"规则文件与缺省组合及时序一致");
            Eligibility(t,beta);
            Groups(t,beta);
            AcidCooldown(t);
            CombinedForces(t);
            CliffMotion(t);
            VolcanicCliffs(t);
            Mixed(t);
            Timers(t);
        }
        finally { WeatherEvents.Reset(); }
    }
    static void Eligibility(TestRunner t,WeatherTimetable table)
    {
        (T Type,int[] Tickets,int Start,int End,int SnowStart,int SnowEnd,int Min,int Max)[] source=[
            (T.Clear,[25,30,15,25],0,24,0,24,25,60),
            (T.Wind,[15,20,10,15],0,24,0,24,28,65),
            (T.LightRain,[13,1,1,0],0,24,11,17,30,65),
            (T.Rain,[8,1,1,0],0,24,12,16,25,52),
            (T.HeavyRain,[5,1,0,0],12,22,12,22,20,42),
            (T.Rainstorm,[4,0,0,0],13,23,13,23,18,36),
            (T.LightSnow,[4,0,25,0],18,9,0,24,35,72),
            (T.Snow,[3,0,15,0],19,8,0,24,30,60),
            (T.HeavySnow,[2,0,10,0],20,7,0,24,24,48),
            (T.Blizzard,[1,0,5,0],20,8,0,24,25,46),
            (T.Storm,[3,0,0,0],13,23,13,23,26,48),
            (T.Sandstorm,[0,10,0,1],10,20,10,20,26,50),
            (T.Smog,[10,0,1,10],4,10,4,10,20,45),
            (T.Heat,[0,20,0,30],10,18,10,18,25,48),
            (T.Aurora,[0,0,10,0],20,5,20,5,35,68),
            (T.Hail,[1,0,2,0],12,20,12,20,12,24),
            (T.AcidRain,[0,0,0,5],0,24,0,24,8,14),
            (T.Tornado,[3,2,1,3],12,22,12,22,26,48),
            (T.DustDevil,[0,7,0,0],10,18,10,18,20,40),
            (T.FireWhirl,[0,7,0,10],11,19,11,19,20,38),
            (T.Waterspout,[3,1,1,0],6,20,6,20,24,46),
            (T.ElectromagneticStorm,[0,0,3,1],0,24,0,24,22,42),
        ];
        t.Equal(Enum.GetValues<T>().Length,source.Length,"全部天气有归属");
        C[] climates=[C.Temperate,C.Desert,C.Snow,C.Volcanic];
        for(int k=0;k<climates.Length;k++)
        {
            var c=climates[k];
            t.Equal(100,table.Pool(c).Count,c+" 全天基础票合计");
            foreach(var (type,tickets,start,stop,snowStart,snowEnd,min,max) in source)
            {
                int begin=c==C.Snow?snowStart:start,end=c==C.Snow?snowEnd:stop;
                t.Check(table[type].MinSeconds==min && table[type].MaxSeconds==max,type+" 默认时长");
                t.Equal(tickets[k],table.Weight(type,c,true,true),c+" "+type+" 基准权重");
                bool all=c==C.Volcanic && type is T.Smog or T.Heat or T.FireWhirl;
                for(int h=0;h<24;h++)
                {
                    bool inWindow=all || (begin<end?h>=begin && h<end:h>=begin || h<end);
                    int n=table.Weight(type,c,true,true,h);
                    t.Equal(inWindow?tickets[k]:0,n,$"{c} {h:00}点 {type}");
                    if(c==C.Temperate)t.Equal(n,table.Weight(type,C.Urban,true,true,h),"城市与常温一致");
                    t.Equal(0,table.Weight(type,C.Lunar,true,true,h),"月面无随机天气");
                }
            }
            const int samples=40000;
            var random=new Random(188+k);
            foreach(var hour in new[]{0,7,14,21})
            {
                var counts=new int[source.Length];
                for(int trial=0;trial<samples;trial++)counts[(int)table.Pick(random,c,true,true,hour)]++;
                var pool=table.Pool(c,true,true,hour);
                foreach(var row in source)
                {
                    double p=pool.Count(x=>x==row.Type)/(double)pool.Count;
                    int n=counts[(int)row.Type];
                    t.Check(p==0?n==0:Math.Abs(n-samples*p)<=6*Math.Sqrt(samples*p*(1-p))+1,
                        $"{c} {hour:00}点 {row.Type} 抽样 {n}/{samples} 与票池一致");
                }
            }
        }
        t.Check(table.Pool(C.Temperate,true,false).All(x=>x!=T.Waterspout),"无水不出现海龙卷");
        t.Check(!table.Pool(C.Desert,false,true).Any(x=>x is T.FireWhirl or T.DustDevil),"纯水域没有陆地风柱");
        t.Equal(C.Volcanic,WeatherClimates.From(".vol"),"火山使用独立地形标识");
        t.Equal(C.Lunar,WeatherClimates.From("LUNAR"),"月面剧场名");
        t.Check(table[T.Aurora].InWindow(C.Snow,23.999f) && table[T.Aurora].InWindow(C.Snow,4.999f) &&
            !table[T.Aurora].InWindow(C.Snow,5),"极光跨午夜且五点整关闭");
    }
    static void Groups(TestRunner t,WeatherTimetable table)
    {
        (T Root,C Climate,int Chance,WeatherMembers Mix,int Hour)[] expected=[
            (T.LightSnow,C.Snow,25,new(T.Aurora),23),
            (T.Snow,C.Snow,12,new(T.Aurora),23),
            (T.Blizzard,C.Snow,20,new(T.ElectromagneticStorm),23),
            (T.Storm,C.Temperate,35,new(T.Tornado,T.Waterspout),14),
            (T.Sandstorm,C.Desert,30,new(T.Heat,T.FireWhirl,T.DustDevil),14)
        ];
        t.Equal(expected.Length,table.Groups.Count,"五组主天气，没有按排列组合逐项抽取");
        foreach(var (root,c,chance,mix,hour) in expected)
        {
            var rolls=Enumerable.Range(0,100).Select(r=>table.Accompany(root,c,true,true,hour,r)).ToArray();
            t.Equal(chance,rolls.Count(x=>x==mix),$"{c} {root} 整组出现的机会");
            t.Equal(100-chance,rolls.Count(x=>x==default),"未命中时没有零散成员");
            var labels=Enumerable.Range(0,3).Select(i=>mix[i]).Where(v=>v!=T.Clear);
            var preview=Ra2Game.PreviewWeather(root+"+"+string.Join("+",labels.Reverse()));
            t.Equal(mix,preview.Members,"乱序预览按同一组生成");
            var sky=new WeatherState();
            sky.Set(preview);sky.SnapToTarget();
            t.Equal(root,sky.Type,"预览保留主天气");
            var sounds=new List<WeatherBed>();
            WeatherAudioPlan.Collect(new(root,1),sounds);
            foreach(var kind in labels)
            {
                t.Check(sky.PowerOf(kind)>0,kind+" 独立强度");
                WeatherAudioPlan.AddCompanion(new(kind,sky.PowerOf(kind)),sounds);
            }
            t.Check(sounds.Count==sounds.Select(b=>b.Key).Distinct().Count(),"组合预览没有重复音轨");
            sky.Set(T.Clear);sky.Update(2);
            t.Check(sky.Type==T.Clear && sky.Members==default,"转晴时所有同场效果退出");
            sky.Set(new WeatherRequest(root,.22f,mix,new(1,1,1)));
            sky.SnapToTarget();
            sky.Set(T.Clear);
            sky.Update(.2f);
            t.Check(sky.Type==root && labels.All(k=>MathF.Abs(sky.PowerOf(k)-.5f)<.001f),
                root+" 强成员按较弱主天气的剩余时间淡出");
            sky.Update(.2f);
            t.Check(sky.Type==T.Clear && sky.Members==default && labels.All(k=>sky.PowerOf(k)==0),
                root+" 晴朗第一帧没有残留成员");
        }
        t.Equal(default(WeatherMembers),table.Accompany(T.LightSnow,C.Snow,true,true,12,0),"白天降雪无极光");
        t.Equal(default(WeatherMembers),table.Accompany(T.Blizzard,C.Temperate,true,true,23,0),"常温暴风雪绝不触发电磁风暴");
        t.Equal(new WeatherMembers(T.Tornado),table.Accompany(T.Storm,C.Temperate,true,false,14,0),"无水只跳过海龙卷");
        t.Equal(new WeatherMembers(T.Clear,T.Waterspout),table.Accompany(T.Storm,C.Temperate,false,true,14,0),"无地只跳过陆龙卷");
        t.Equal(new WeatherMembers(T.Heat),table.Accompany(T.Sandstorm,C.Desert,true,false,14,0,false),"其他区域占用风柱时仍有极热");
        t.Equal(new WeatherMembers(T.Heat,T.Clear,T.DustDevil),table.Accompany(T.Sandstorm,C.Desert,true,false,10,0),"火龙卷时段未到，其他两项不受影响");
        t.Equal(default(WeatherMembers),table.Accompany(T.Sandstorm,C.Volcanic,true,false,14,0),"火山沙尘暴不继承沙漠风柱");
        t.Equal(default(WeatherMembers),table.Accompany(T.Heat,C.Desert,true,false,14,0),"极热不会反向触发混合风柱");
        t.Equal(T.Clear,Ra2Game.PreviewWeather("heat+snow").Companion,"过滤矛盾组合");
    }
    static void AcidCooldown(TestRunner t)
    {
        ReadBeta();
        const string fast="[Weather.Schedule]\nFirstGapMin=0\nFirstGapMax=0\nGapMin=1\nGapMax=1\nWarningSeconds=0\n";
        string acidOnly=string.Concat(Enum.GetValues<T>().Where(x=>x!=T.AcidRain)
            .Select(x=>$"[Weather.{x}]\nWeight=0\n"));
        Apply(acidOnly+fast+"[Weather.Clear]\nMinSeconds=1\nMaxSeconds=1\n");
        var sim=new WeatherScheduler(314);
        var sky=new WeatherState();
        double start=-1000,ended=-1000;
        int count=0;
        bool valid=true;
        for(int i=0;i<6000;i++)
        {
            double now=i*.125;
            if(sim.Update(.125f,C.Volcanic,true,false,14,0) is {} req)
            {
                if(req.Type==T.AcidRain){start=now;valid&=now-ended>=240;count++;}
                else if(req.Type==T.Clear)valid&=now-start is >=8 and <=14.125;
                sky.Set(req);
            }
            bool active=sky.Type==T.AcidRain;
            sky.Update(.125f);
            if(active && sky.Type==T.Clear)ended=now;
            if(i==480)Apply("[Weather.Wind]\nWeight.DES=8");
        }
        t.Check(valid && count>=3,"固定时刻、仅酸雨票池及热更新下，短酸雨结束后至少 240 秒才可再现");
        Apply("[Weather.AcidRain]\nCooldownSeconds=0");
        sim=new WeatherScheduler(314);
        count=0;
        for(int i=0;i<600;i++)if(sim.Update(.125f,C.Volcanic,true,false,14,0)?.Type==T.AcidRain)count++;
        t.Check(count>=4,"关闭冷却后按原始间隔出现");
        ReadBeta();
    }
    static void CombinedForces(TestRunner t)
    {
        ReadBeta();
        Apply("[Weather.FireWhirl]\nTravel=0\nRiseSeconds=.2\n[Weather.DustDevil]\nTravel=0\nRiseSeconds=.2\nLiftWeight=2\n");
        var w=new GameWorld(56,56);
        w.ConfigureClimates(C.Desert);
        var req=Ra2Game.PreviewWeather("sandstorm+heat+firewhirl+dustdevil");
        w.SetWeather(req);
        w.SnapWeather();
        bool placed=w.Vortex.RequestSite(w,T.FireWhirl,new(14.5f,26.5f)) &&
            w.SecondVortex.RequestSite(w,T.DustDevil,new(38.5f,26.5f));
        var tank=w.Spawn("gtnk",0,14.5f,26.5f,2,500);
        var soldier=w.Spawn("gi",0,38.5f,26.5f,2);
        var far=w.Spawn("gi",0,45.5f,42.5f,2);
        int hits=0;
        for(int i=0;i<72;i++)
        {
            w.Update(1f/60);
            hits+=w.VortexImpacts.Count(hit=>hit.Object==soldier.Id && hit.Source==T.DustDevil && hit.Kind==VortexContact.Lift);
        }
        t.Check(placed && w.Weather.Type==T.Sandstorm && w.Weather.HeatIntensity>0 &&
            w.Vortex.Type==T.FireWhirl && w.SecondVortex.Type==T.DustDevil && w.Vortex.Active && w.SecondVortex.Active,
            "同场沙尘暴、极热、火龙卷与尘卷风同时生效");
        t.Check(tank.Hp<500 && hits==1 && soldier.IsDead && far.Hp==far.MaxHp,
            $"两根风柱各自作用，单位不重复更新。火区车辆 {tank.Hp:F1}，尘区卷入 {hits} 次");
        var overlay=new WeatherOverlay();
        overlay.SetView(w,650,-220,1,viewWidth:1400,viewHeight:900);
        overlay.SetLocalSky(w.Weather);
        overlay.Update(.1f,T.Sandstorm,1,1400,900);
        t.Check(overlay.VortexPosition.HasValue && overlay.SecondVortexPosition.HasValue &&
            overlay.VortexPosition!=overlay.SecondVortexPosition,"两根柱各自投影");
        var old=w.SecondVortex;
        int generation=old.Generation;
        var at=old.Center;
        w.SetWeather(Ra2Game.PreviewWeather("sandstorm+dustdevil"));
        w.SnapWeather();w.Update(1f/60);
        t.Check(w.Vortex==old && old.Generation==generation && old.Center==at && !w.SecondVortex.Active,
            "第一根消散后第二根不跳位、不重新生成");
        w.SetWeather(T.Clear);w.SnapWeather();w.Update(.1f);
        t.Check(!w.Vortex.Active && !w.SecondVortex.Active && w.Weather.Members==default,"天气结束清除两根风柱");
        foreach(float axis in new[]{20f,96f})
        foreach(float height in new[]{150f,260f,405f})
        {
            float foot=axis+8.25f;
            var cv=WeatherOverlay.DepthConversion(axis,720,foot,height,1.5f);
            float local=(axis+4.5f-axis)*45/720*cv.X+cv.Y;
            t.Check(Math.Abs(local-(axis+4.5f-foot)*45/height)<.0001f,"共享场景深度转换到各柱局部深度");
        }
        ReadBeta();
        var coastal=new GameWorld(48,48);
        coastal.FillTerrain(24,0,24,48,TerrainType.Water);
        coastal.ConfigureClimates(C.Temperate);
        coastal.SetWeather(Ra2Game.PreviewWeather("storm+tornado+waterspout"));
        coastal.SnapWeather();
        for(int i=0;i<120;i++)coastal.Update(.05f);
        t.Check(coastal.Vortex is {Type:T.Tornado,Active:true} && coastal.SecondVortex is {Type:T.Waterspout,Active:true} &&
            coastal.Vortex.Suitable(coastal,coastal.Vortex.Center,false) &&
            coastal.SecondVortex.Suitable(coastal,coastal.SecondVortex.Center,true),"暴风雨陆龙卷与海龙卷分别在陆地和开阔水面");
        var inland=new GameWorld(24,24);
        inland.FillTerrain(8,8,2,2,TerrainType.Water);
        inland.ConfigureClimates(C.Temperate);
        inland.SetWeather(Ra2Game.PreviewWeather("storm+waterspout+tornado"));
        inland.SnapWeather();inland.Update(.05f);
        t.Check(inland.Weather.Type==T.Storm && inland.Vortex.Active && !inland.SecondVortex.Active &&
            !inland.Weather.Members.Contains(T.Waterspout),"小池塘不足以生成同场海龙卷");
        var snow=new GameWorld(36,36);
        snow.ConfigureClimates(C.Snow);
        snow.SetWeather(Ra2Game.PreviewWeather("blizzard+electromagneticstorm"));
        snow.SnapWeather();
        var em=new WeatherOverlay();
        em.SetView(snow,400,-160,1,viewWidth:800,viewHeight:520);
        em.SetLocalSky(snow.Weather);
        for(int i=0;i<500;i++)em.Update(.05f,T.Blizzard,1,800,520);
        t.Check(snow.Weather.Type==T.Blizzard && snow.Weather.ElectricIntensity>0 && em.PulseVersion>0 &&
            em.StrikeVersion>0 && em.ThunderVersion>0,"暴风雪保留降雪并触发放电、闪电与雷声");
        ReadBeta();
    }
    static void CliffMotion(TestRunner t)
    {
        // Exercise high/low approaches at a regular cadence, coarse ticks and long stalls.
        foreach(var type in new[]{T.Tornado,T.DustDevil,T.FireWhirl,T.Waterspout})
        {
            var stock=WeatherEvents.Find(type)!;
            t.Check(stock.LockToLevel && stock.CliffClearance==.85f,type+" 默认脚点留出离崖距离");
            Apply($"[Weather.{type}]\nTravel=180\nLifetime=60");
            var world=new GameWorld(32,32);
            var levels=new byte[32*32];
            for(int j=0;j<levels.Length;j++)levels[j]=(byte)(j%32<16?0:4);
            world.SetTileLevels(levels);
            world.FillTerrain(0,0,32,32,type==T.Waterspout?TerrainType.Water:TerrainType.Clear);
            var v=world.Vortex;
            t.Check(!v.RequestSite(world,type,new(15.6f,15.5f)) && !v.RequestSite(world,type,new(16.4f,15.5f)),
                type+" 不允许手动放在崖沿");
            foreach(bool below in new[]{true,false})
            foreach(float dt in new[]{1f/60,.2f,1.2f})
            {
                v.Clear();
                var start=new V(below?13.5f:18.5f,15.5f);
                bool safe=v.RequestSite(world,type,start);
                int generation=v.Generation+1;
                float slide=0,nearest=10;
                for(int i=0;i<Math.Ceiling(5/dt);i++)
                {
                    v.Step(world,type,1,below?3:7,dt);
                    safe&=v.Active && v.Generation==generation && v.FloorLevel==(below?0:4);
                    for(int j=0;j<=4;j++)
                    {
                        var q=v.InterpolatedCenter(world,.25f*j);
                        float distance=below?16-q.X:q.X-16;
                        nearest=Math.Min(nearest,distance);
                        slide=Math.Max(slide,Math.Abs(q.Y-start.Y));
                        safe&=distance>=stock.CliffClearance && world.LevelAt((int)q.X,(int)q.Y)==v.FloorLevel;
                    }
                }
                t.Check(safe && nearest<1.30f && slide>2,$"{type} {(below?"下":"上")}层迎崖转向且插值不穿墙 dt={dt:F3}, 距崖 {nearest:F2}, 沿崖 {slide:F2}");
            }
            Apply($"[Weather.{type}]\nCliffClearance=0");
            t.Check(v.RequestSite(world,type,new(15.8f,15.5f)),type+" 允许缩短离崖距离并重新选层");
            v.Step(world,type,1,3,1);
            t.Check(v.Active && v.Center.X<16 && v.FloorLevel==0,type+" 零间距仍不跨层");
            Apply($"[Weather.{type}]\nLockToLevel=no");
            v.Clear();
            bool placed=v.RequestSite(world,type,new(15.8f,15.5f));
            v.Step(world,type,1,3,1);
            t.Check(placed && v.Active && v.Center.X>16,type+" 配置可恢复自由移动");
        }
        ReadBeta();
        var flat=new GameWorld(16,16);
        var slopes=new FoundationKind[256];
        slopes[5*16+5]=FoundationKind.Slope;
        flat.SetTileLevels(new byte[256],slopes);
        flat.FillTerrain(8,8,1,1,TerrainType.Rock);
        t.Check(!flat.Vortex.RequestSite(flat,T.Tornado,new(5.5f,5.5f)) &&
            !flat.Vortex.RequestSite(flat,T.Tornado,new(8.5f,8.5f)),"同高的斜坡与裸露崖壁不作落点");
        var isolated=new GameWorld(12,12);
        isolated.FillTerrain(0,0,12,12,TerrainType.Rock);
        isolated.Vortex.Step(isolated,T.Tornado,1,0,.05f);
        t.Check(!isolated.Vortex.Active,"仅有岩壁的地图不强制生成风柱");
        Apply("[Weather.Tornado]\nCliffClearance=0\nTravel=180");
        var corner=new GameWorld(16,16);
        corner.FillTerrain(0,0,16,16,TerrainType.Clear);
        corner.FillTerrain(8,7,1,1,TerrainType.Rock);
        corner.FillTerrain(7,8,1,1,TerrainType.Rock);
        var field=corner.Vortex;
        bool set=field.RequestSite(corner,T.Tornado,new(7.98f,7.98f));
        field.Step(corner,T.Tornado,1,4,.055f);
        t.Check(set && field.Active && !(field.Center.X>=8 && field.Center.Y>=8),"不能对角穿过紧贴的两块崖壁");
        Apply("[Weather.Clear]\nWeight=100\nWeight.DES=99\nWeight.SNO=98\nWeight.VOL=97");
        var row=WeatherEvents.Schedule[T.Clear];
        t.Check(row.Tickets(C.Temperate)==100 && row.Tickets(C.Desert)==99 &&
            row.Tickets(C.Snow)==98 && row.Tickets(C.Volcanic)==97,"表格四列的 65–100 票完整读入");
        ReadBeta();
    }

    static void VolcanicCliffs(TestRunner t)
    {
        var layout=FrontierVolcano.Load();
        t.Check(layout!=null,"五境前哨火山布局可用");
        if(layout==null)return;
        var rules=layout.Material(new VolcanicRules());
        using var terrain=new VolcanicTerrain(rules,GraphicsQuality.Resolve(QualityLevel.VeryLow,0,1920,1080),
            layout,new FrontierRules().Apply(layout.Sections));
        var world=new GameWorld(FrontierMap.Width,FrontierMap.Width);
        var levels=new byte[world.Width*world.Height];
        var valid=new bool[levels.Length];
        foreach(var cell in terrain.Map.Tiles)
        {
            int k=cell.Y*world.Width+cell.X;
            levels[k]=cell.Level;
            valid[k]=true;
            world.FillTerrain(cell.X,cell.Y,1,1,terrain.TerrainAt(cell.X,cell.Y));
        }
        world.SetTileLevels(levels);
        world.VortexWall=(x,y)=>terrain.At(x,y)==VolcanicTile.Cliff;
        world.ConfigureClimates(C.Volcanic,valid);
        var v=world.Vortex;
        var p=WeatherEvents.Find(T.FireWhirl)!;
        var wall=terrain.Map.Tiles.First(c=>world.VortexWall(c.X,c.Y));
        t.Check(!v.RequestSite(world,p.Type,new(wall.X+.5f,wall.Y+.5f)),"熔河崖壁拒绝火龙卷落点");
        foreach(var kind in new[]{VolcanicTile.Lava,VolcanicTile.Ash})
        {
            int samples=0;
            bool legal=true;
            foreach(var cell in terrain.Map.Tiles.OrderBy(c=>Math.Abs(c.X-FrontierMap.Center)+Math.Abs(c.Y-FrontierMap.Center)))
            {
                int x=cell.X,y=cell.Y;
                if(terrain.At(x,y)!=kind || cell.Level!=(kind==VolcanicTile.Lava?0:rules.Relief))continue;
                int dx=world.VortexWall(x+2,y)?1:world.VortexWall(x-2,y)?-1:0;
                if(dx==0 || !v.CanStart(world,new(x+.5f,y+.5f),p))continue;
                v.Clear();
                legal&=v.RequestSite(world,p.Type,new(x+.5f,y+.5f));
                int generation=v.Generation+1;
                for(int step=0;step<240;step++)
                {
                    v.Step(world,p.Type,1,dx>0?3:7,.05f);
                    legal&=v.Active && v.Generation==generation && v.FloorLevel==cell.Level;
                    for(int j=1;j<=4;j++)
                    {
                        var q=v.InterpolatedCenter(world,.25f*j);
                        int xx=(int)q.X,yy=(int)q.Y;
                        legal&=v.OnMap(world,q) && world.LevelAt(xx,yy)==cell.Level && terrain.At(xx,yy)==kind;
                    }
                }
                if(++samples==16)break;
            }
            t.Check(samples==16 && legal,$"五境前哨火龙卷 {kind} 迎崖行进 12 秒不爬崖，样本 {samples}");
        }
        for(int i=0;i<24;i++)
        {
            v.Clear();
            v.Step(world,p.Type,1,i%8,.05f);
            t.Check(v.Active && !world.VortexWall((int)v.Center.X,(int)v.Center.Y),"火山自动选址避开崖壁 "+i);
        }
    }
    static void Mixed(TestRunner t)
    {
        C[] expected=[C.Temperate,C.Desert,C.Snow,C.Temperate,C.Desert,C.Snow];
        for(int i=0;i<expected.Length;i++)
        {
            var v=FrontierMap.LandViews[i];
            t.Equal(expected[i],FrontierMap.Climate(v.X,v.Y),"五境前哨 "+v.Label);
        }
        var frontier=new GameWorld(FrontierMap.Width,FrontierMap.Width);
        var rules=new FrontierRules();
        frontier.ConfigureClimates(C.Temperate,null,FrontierMap.WeatherZones(rules),17);
        var areas=frontier.Climates!;
        var (_,dx,dy)=FrontierMap.LandViews[1];
        var (vx,vy)=FrontierMap.Volcano;
        var desert=areas.At(dx,dy);
        t.Check(desert.Climate==C.Desert && areas.For(C.Volcanic)==null &&
            ReferenceEquals(desert.Schedule,areas.At(vx,vy).Schedule),"火山和沙漠只排一次天气及预报");
        bool continuous=true;
        for(int i=0;i<=40;i++)
            continuous &= ReferenceEquals(desert,areas.At(dx+(vx-dx)*i/40,dy+(vy-dy)*i/40));
        t.Check(continuous,"沙漠到火山跨过灰土边界时天气区连续");
        foreach(var kind in new[]{T.Sandstorm,T.Heat,T.Wind,T.Clear})
        {
            desert.Sky.Set(kind);
            desert.Sky.SnapToTarget();
            t.Check(frontier.WeatherAt(vx,vy).Type==kind &&
                ReferenceEquals(desert.Sky,frontier.WeatherAt(vx,vy)),"火山实时共用沙漠天气 "+kind);
        }
        var separate=rules.Apply(UnitRules.ParseSections("[Frontier]\nVolcanoSharesDesertWeather=no"));
        t.Equal(C.Volcanic,FrontierMap.WeatherZones(separate)(vx,vy),"可恢复独立灰土气候");
        t.Equal(C.Desert,FrontierMap.WeatherZones(separate)(dx,dy),"恢复后沙漠气候不变");
        var world=new GameWorld(32,32);
        world.FillTerrain(2,2,3,3,TerrainType.Water);
        world.FillTerrain(26,24,1,2,TerrainType.Water);
        world.ConfigureClimates(C.Temperate,null,(x,y)=>x<16?C.Temperate:C.Volcanic,17);
        var map=world.Climates!;
        t.Check(map.Default.HasOpenWater && !map.For(C.Volcanic)!.HasOpenWater,"3×3 连片水面才可能生成海龙卷");
        var wet=world.Spawn("gi",Scenario.PlayerOwner,9.5f,11.5f,2);
        var dry=world.Spawn("gi",Scenario.PlayerOwner,22.5f,11.5f,2);
        foreach(var k in new[]{T.LightRain,T.Rain,T.HeavyRain,T.Rainstorm,T.Storm,T.Hail,
            T.LightSnow,T.Snow,T.HeavySnow,T.Blizzard,T.Waterspout})
        {
            world.SetWeather(k,1);world.SnapWeather();
            t.Equal(k,world.WeatherAt(9,11).Type,"非火山可强制预览 "+k);
            t.Equal(T.Clear,world.WeatherAt(22,11).Type,"火山阻止手动降水 "+k);
        }
        world.SetWeather(T.AcidRain);world.SnapWeather();
        t.Equal(T.AcidRain,world.WeatherAt(22,11).Type,"火山允许独立的酸雨例外");
        Apply("[Weather.Schedule]\nVolcanicAcidRain=no");
        world.SetWeather(T.AcidRain);world.SnapWeather();
        for(int i=0;i<60;i++)world.Update(1f/60);
        t.Check(wet.Hp<wet.MaxHp && dry.Hp==dry.MaxHp,"关闭酸雨例外时按单位所在格结算");
        ReadBeta();
        var moon=new GameWorld(9,9);
        moon.ConfigureClimates(C.Lunar);
        moon.SetWeather(T.Wind);moon.SnapWeather();
        t.Equal(T.Clear,moon.Weather.Type,"月面无法手动刮风");
        Apply("[Weather.Rain]\nTheaters=TEM,VOL\nWeight.VOL=63\n");
        t.Equal(0,WeatherEvents.Schedule.Weight(T.Rain,C.Volcanic,true,true),"火山禁降水优先于高票权");
        Apply("[Weather.Schedule]\nVolcanicDry=no\nOpenWaterCells=2\n");
        t.Equal(63,WeatherEvents.Schedule.Weight(T.Rain,C.Volcanic,true,true),"显式修改干燥开关及地形票权");
        t.Check(map.For(C.Volcanic)!.HasOpenWater,"调整开阔水域门槛无需重建地图");
        ReadBeta();
        // Only two possible columns in separate regions. Both would start at the same instant.
        string off=string.Concat(Enum.GetValues<T>().Where(x=>x!=T.Tornado && x!=T.FireWhirl)
            .Select(x=>$"[Weather.{x}]\nWeight=0\n"));
        Apply(off+"[Weather.Schedule]\nFirstGapMin=0\nFirstGapMax=0\nWarningSeconds=0\n");
        map.Advance(.01f,15,0);
        world.SnapWeather();
        world.Update(.05f);
        t.Equal(1,map.All.Count(z=>z.Sky.ColumnType!=T.Clear),"独立风柱一次只给一个气候区分配名额");
        t.Check(world.Vortex.Active && map.At((int)world.Vortex.Center.X,(int)world.Vortex.Center.Y).Climate==map.ColumnClimate,
            "自动风柱在自己的气候区生成");
        t.Check(!world.Vortex.Suitable(world,new(21,15),false),"自动风柱不能穿出气候区");
    }
    static void Timers(TestRunner t)
    {
        ReadBeta();
        string Only(T kind)=>string.Concat(Enum.GetValues<T>().Where(k=>k!=kind)
            .Select(k=>$"[Weather.{k}]\nWeight=0\n"));
        const string now="[Weather.Schedule]\nFirstGapMin=0\nFirstGapMax=0\nGapMin=1\nGapMax=1\nWarningSeconds=0\n";
        Apply(Only(T.Aurora)+now);
        var sim=new WeatherScheduler(17);
        var sky=new WeatherState();
        bool arrived=false;
        for(int i=0;i<=180;i++)
        {
            float hour=4+i/100f;
            if(sim.Update(.1f,C.Snow,true,false,hour,.1f) is {} req)sky.Set(req);
            sky.Update(.1f);arrived|=sky.IsActive;
            if(hour>=5)t.Equal(T.Clear,sky.Type,"日出之前完成极光淡出");
        }
        t.Check(arrived,"日出前能出现极光");
        sim.Reset();
        t.Equal(T.Aurora,sim.Update(.1f,"SNO",hour:4.99f)?.Type,"锁定时间不提前截短");
        Apply("[Weather.View]\nLensStrength=.9\n");
        t.Check(sim.Update(.1f,"SNO",hour:4.99f)==null,"无关热更新不打断天气");
        Apply("[Weather.Schedule]\nEnabled=no\n");
        t.Equal(T.Clear,sim.Update(.1f,"SNO",hour:4.99f)?.Type,"关闭排程后收晴");
        ReadBeta();
        Apply("[Weather.Sandstorm]\nMix.DES=100\nMixMembers.DES=DustDevil,Heat");
        t.Equal(new WeatherMembers(T.Heat,T.Clear,T.DustDevil),WeatherEvents.Schedule.Accompany(T.Sandstorm,C.Desert,true,false,14,99),
            "单一概率、成员筛选和顺序不随 INI 排列改变");
        Apply("[Weather.Sandstorm]\nMixMembers.DES=Heat,FireWhirl,DustDevil\nMix.DES=0");
        t.Equal(default(WeatherMembers),WeatherEvents.Schedule.Accompany(T.Sandstorm,C.Desert,true,false,14,0),"单组可关闭");
        Apply("[Weather.Schedule]\nCompanions=no\n");
        t.Equal(default(WeatherMembers),WeatherEvents.Schedule.Accompany(T.Storm,C.Temperate,true,true,14,0),"可整体关闭伴随天气");
        ReadBeta();
        var all=new HashSet<(T,C,WeatherMembers)>();
        foreach(var c in new[]{C.Temperate,C.Desert,C.Snow,C.Volcanic})
        {
            var timeline=new WeatherScheduler(141+(int)c);
            bool valid=true,unexpected=false;
            (T,WeatherMembers)? announced=null;
            T current=T.Clear;
            for(int tick=0;tick<600000;tick++)
            {
                float hour=(tick%480)*.05f;
                var req=timeline.Update(.5f,c,true,true,hour,.1f);
                if(timeline.Warning is {} warning)announced=(warning.Type,warning.Members);
                else if(announced!=null)
                {
                    unexpected|=req==null || announced!=(req.Value.Type,req.Value.Members);
                    announced=null;
                }
                if(req is not {} next)continue;
                if(next.Type!=T.Clear && current!=next.Type)
                {
                    valid&=WeatherEvents.Schedule.Weight(next.Type,c,true,true,hour)>0;
                    all.Add((next.Type,c,next.Members));
                    for(int j=0;j<WeatherMembers.Capacity;j++)
                        if(next.Members[j]!=T.Clear)valid&=WeatherEvents.Schedule.Weight(next.Members[j],c,true,true,hour)>0;
                }
                current=next.Type;
            }
            t.Check(valid,c+" 实际到达时仍满足时间窗");
            t.Check(!unexpected,c+" 预警后兑现相同组合");
        }
        foreach(var group in WeatherEvents.Schedule.Groups)
            t.Check(all.Contains((group.Main,group.Climate,group.Members)),group.Main+" "+group.Key+" 可自然同场排出全部成员");
    }
}
#endif
