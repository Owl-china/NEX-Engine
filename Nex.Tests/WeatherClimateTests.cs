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
            t.Check(builtin.Pairs.SequenceEqual(beta.Pairs) && builtin.Settings==beta.Settings,"规则文件与缺省组合及时序一致");
            Eligibility(t,beta);
            Pairs(t,beta);
            CliffMotion(t);
            VolcanicCliffs(t);
            Mixed(t);
            Timers(t);
        }
        finally { WeatherEvents.Reset(); }
    }
    static void Eligibility(TestRunner t,WeatherTimetable table)
    {
        (T Type,int[] Tickets,int Start,int End)[] source=[
            (T.Clear,[22,34,23,25],0,24),
            (T.Wind,[16,21,14,25],0,24),
            (T.LightRain,[18,2,0,0],0,24),
            (T.Rain,[14,1,0,0],0,24),
            (T.HeavyRain,[8,0,0,0],0,24),
            (T.Rainstorm,[4,0,0,0],12,23),
            (T.LightSnow,[0,0,22,0],0,24),
            (T.Snow,[0,0,17,0],0,24),
            (T.HeavySnow,[0,0,9,0],0,24),
            (T.Blizzard,[0,0,5,0],0,24),
            (T.Storm,[5,0,0,0],13,23),
            (T.Sandstorm,[0,13,0,0],9,20),
            (T.Smog,[5,0,0,14],4,10),
            (T.Heat,[2,20,0,25],10,18),
            (T.Aurora,[0,0,7,0],20,5),
            (T.Hail,[2,0,1,0],12,20),
            (T.AcidRain,[1,0,0,0],0,24),
            (T.Tornado,[1,0,0,0],13,22),
            (T.DustDevil,[0,6,0,5],10,18),
            (T.FireWhirl,[0,1,0,4],11,19),
            (T.Waterspout,[1,0,1,0],6,20),
            (T.ElectromagneticStorm,[1,2,1,2],0,24),
        ];
        t.Equal(Enum.GetValues<T>().Length,source.Length,"全部天气有归属");
        C[] climates=[C.Temperate,C.Desert,C.Snow,C.Volcanic];
        for(int k=0;k<climates.Length;k++)
        {
            var c=climates[k];
            t.Equal(100,table.Pool(c).Count,c+" 全天基础票合计");
            foreach(var (type,tickets,begin,end) in source)
            {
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
    static void Pairs(TestRunner t,WeatherTimetable table)
    {
        (T Root,C Climate,T Second,int Percent)[] pairs=[
            (T.LightSnow,C.Snow,T.Aurora,25),
            (T.Snow,C.Snow,T.Aurora,12),
            (T.Heat,C.Desert,T.DustDevil,20),
            (T.Heat,C.Desert,T.FireWhirl,5),
            (T.Sandstorm,C.Desert,T.DustDevil,14),
            (T.Sandstorm,C.Desert,T.FireWhirl,4),
            (T.Heat,C.Volcanic,T.DustDevil,12),
            (T.Heat,C.Volcanic,T.FireWhirl,20),
            (T.Storm,C.Temperate,T.Tornado,8),
            (T.Storm,C.Temperate,T.Waterspout,6),
        ];
        t.Equal(pairs.Length,table.Pairs.Count,"全部伴随组合");
        foreach(var (root,c,child,p) in pairs)
        {
            int hour=child==T.Aurora?23:14;
            var rolls=Enumerable.Range(0,100).Select(r=>table.Accompany(root,c,true,true,hour,r)).ToArray();
            t.Equal(p,rolls.Count(x=>x==child),$"{c} {root} + {child} 条件概率");
            var sky=new WeatherState();
            sky.Set(Ra2Game.PreviewWeather(root+"+"+child));
            sky.SnapToTarget();
            t.Equal(root,sky.Type,"组合预览主天气");
            t.Equal(child,sky.Companion,"组合预览伴随天气");
            t.Check(child==T.Aurora?sky.AuroraIntensity>0:sky.ColumnType==child && sky.ColumnIntensity>0,"伴随天气有独立强度");
            var sounds=new List<WeatherBed>();
            WeatherAudioPlan.Collect(new(root,1),sounds);
            WeatherAudioPlan.AddCompanion(new(child,1),sounds);
            t.Check(sounds.Count==sounds.Select(b=>b.Key).Distinct().Count(),"伴随天气不重复叠加声道");
            sky.Set(T.Clear);sky.Update(2);
            t.Check(sky.Type==T.Clear && sky.Companion==T.Clear,"主次天气一并淡出");
        }
        t.Equal(T.Clear,table.Accompany(T.LightSnow,C.Snow,true,true,12,0),"白天降雪无极光");
        t.Equal(T.Clear,table.Accompany(T.Storm,C.Temperate,true,false,14,9),"没有开阔水域时不转赠海龙卷概率");
        t.Equal(T.Clear,table.Accompany(T.Heat,C.Desert,true,false,14,0,false),"已有风柱时不叠加第二根");
        t.Equal(T.Clear,Ra2Game.PreviewWeather("heat+snow").Companion,"无矛盾组合");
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
        C[] expected=[C.Temperate,C.Desert,C.Snow,C.Temperate,C.Volcanic,C.Snow];
        for(int i=0;i<expected.Length;i++)
        {
            var v=FrontierMap.LandViews[i];
            t.Equal(expected[i],FrontierMap.Climate(v.X,v.Y),"五境前哨 "+v.Label);
        }
        var world=new GameWorld(32,32);
        world.FillTerrain(2,2,3,3,TerrainType.Water);
        world.FillTerrain(26,24,1,2,TerrainType.Water);
        world.ConfigureClimates(C.Temperate,null,(x,y)=>x<16?C.Temperate:C.Volcanic,17);
        var map=world.Climates!;
        t.Check(map.Default.HasOpenWater && !map.For(C.Volcanic)!.HasOpenWater,"3×3 连片水面才可能生成海龙卷");
        var wet=world.Spawn("gi",Scenario.PlayerOwner,9.5f,11.5f,2);
        var dry=world.Spawn("gi",Scenario.PlayerOwner,22.5f,11.5f,2);
        foreach(var k in new[]{T.LightRain,T.Rain,T.HeavyRain,T.Rainstorm,T.Storm,T.AcidRain,T.Hail,
            T.LightSnow,T.Snow,T.HeavySnow,T.Blizzard,T.Waterspout})
        {
            world.SetWeather(k,1);world.SnapWeather();
            t.Equal(k,world.WeatherAt(9,11).Type,"非火山可强制预览 "+k);
            t.Equal(T.Clear,world.WeatherAt(22,11).Type,"火山阻止手动降水 "+k);
        }
        world.SetWeather(T.AcidRain);world.SnapWeather();
        for(int i=0;i<60;i++)world.Update(1f/60);
        t.Check(wet.Hp<wet.MaxHp && dry.Hp==dry.MaxHp,"酸雨伤害按单位所在格结算");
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
        t.Equal(1,map.All.Count(z=>z.Sky.ColumnType!=T.Clear),"同一地图一次只有一个物理风柱");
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
        Apply("[Weather.Heat]\nPair.DES.DustDevil=100\nPair.DES.FireWhirl=100\n");
        t.Equal(50,Enumerable.Range(0,100).Count(r=>WeatherEvents.Schedule.Accompany(T.Heat,C.Desert,true,false,14,r)==T.FireWhirl),
            "伴随概率超额按比例分配");
        Apply("[Weather.Schedule]\nCompanions=no\n");
        t.Equal(T.Clear,WeatherEvents.Schedule.Accompany(T.Heat,C.Desert,true,false,14,0),"可关闭伴随天气");
        ReadBeta();
        var all=new HashSet<(T,C,T)>();
        foreach(var c in new[]{C.Temperate,C.Desert,C.Snow,C.Volcanic})
        {
            var timeline=new WeatherScheduler(141+(int)c);
            bool valid=true,unexpected=false;
            (T,T)? announced=null;
            T current=T.Clear;
            for(int tick=0;tick<600000;tick++)
            {
                float hour=(tick%480)*.05f;
                var req=timeline.Update(.5f,c,true,true,hour,.1f);
                if(timeline.Warning is {} warning)announced=(warning.Type,warning.Companion);
                else if(announced!=null)
                {
                    unexpected|=req==null || announced!=(req.Value.Type,req.Value.Companion);
                    announced=null;
                }
                if(req is not {} next)continue;
                if(next.Type!=T.Clear && current!=next.Type)
                {
                    valid&=WeatherEvents.Schedule.Weight(next.Type,c,true,true,hour)>0;
                    if(next.Companion!=T.Clear)
                    {
                        all.Add((next.Type,c,next.Companion));
                        valid&=WeatherEvents.Schedule.Weight(next.Companion,c,true,true,hour)>0;
                    }
                }
                current=next.Type;
            }
            t.Check(valid,c+" 实际到达时仍满足时间窗");
            t.Check(!unexpected,c+" 预警后兑现相同组合");
        }
        foreach(var pair in WeatherEvents.Schedule.Pairs)
            t.Check(all.Contains((pair.Main,pair.Climate,pair.Companion)),pair.Key+" 可自然排出");
    }
}
#endif
