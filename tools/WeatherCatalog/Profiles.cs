using Nex.App;
namespace WeatherCatalog;

sealed record WeatherInfo(
    string Id,string Label,int EnumValue,int MenuIndex,bool Enabled,string? Section,
    string? AvionicsLabel,float? ButtonIntensity,float CliIntensity,string[] CliNames,
    float? MinIntensity,float? MaxIntensity,float? MinSeconds,float? MaxSeconds,
    string Surface,bool Warn,int SightPenalty,string RadarMode,
    Dictionary<string,int> Tickets,int RainLevel,int SnowLevel,float? RainDensity,
    float? RainSpeed,float? RainImpacts,float? SnowDensity,float LensMoisture,
    float FlightWindFactor,float WaveTarget,float[] AmbientRgb,WeatherBed[] SoundLayers);
sealed record RuntimeItem(string Id,string Label,string Kind,object? Default,object? Min,object? Max,
    string Unit,string[] Options,string Binding,string Description);
sealed record CodeItem(string Id,string Group,string Label,object Value,string Unit,string Reader);
static class Profiles
{
    static readonly Type overlay=Readers.ViewType("WeatherOverlay");
    static readonly string[] theaters=[..Settings.Theaters,"LUN"];
    static readonly string[] compass=["上","右上","右","右下","下","左下","左","左上"];

    // 用原排程器取随机区间两端。在导出进程中替换这一个临时实例的随机数源。
    // 单精度乘法会有末位误差，和声明数值对照后保留配置值或六位小数。
    sealed class Endpoint(bool high):Random(0)
    {
        public override double NextDouble()=>high?Math.BitDecrement(1d):0;
    }
    static (float Seconds,float Intensity) Range(WeatherType type,bool high)
    {
        var sim=new WeatherScheduler(0);
        var cls=typeof(WeatherScheduler);
        cls.GetField("_random",Readers.Any)!.SetValue(sim,new Endpoint(high));
        cls.GetField("_theater",Readers.Any)!.SetValue(sim,"TEM");
        cls.GetField("_next",Readers.Any)!.SetValue(sim,type);
        var req=sim.Update(.01f,"TEM")??sim.Update(WeatherScheduler.WarningSeconds+1,"TEM");
        if(req?.Type!=type)throw new InvalidDataException("排程未返回预期天气 "+type);
        float seconds=(float)cls.GetField("_eventLeft",Readers.Any)!.GetValue(sim)!;
        if(WeatherEvents.Find(type) is {} p)
        {
            float want=high?p.MaxSeconds:p.MinSeconds,power=high?p.MaxIntensity:p.MinIntensity;
            if(MathF.Abs(seconds-want)>.0001f || MathF.Abs(req.Value.Intensity-power)>.000001f)
                throw new InvalidDataException("排程区间与配置不符 "+type);
            return(want,power);
        }
        return(seconds,MathF.Round(req.Value.Intensity,6));
    }
    static Dictionary<string,string[]> Names(Inputs inputs)
    {
        var code=inputs.Text("Nex.Game/Ra2Game.cs");
        int begin=code.IndexOf(" ParseWeather(string?",StringComparison.Ordinal);
        var segment=code[begin..code.IndexOf("private void ApplyRequestedWeather",begin,StringComparison.Ordinal)];
        var names=Regex.Matches(segment,"\"([^\"\\r\\n]+)\"\\s*(?:or|=>)").Select(m=>m.Groups[1].Value)
            .Append("clear").Distinct(StringComparer.OrdinalIgnoreCase);
        return names.GroupBy(n=>(((WeatherType Type,float Intensity))Readers.Call(Readers.Game,"ParseWeather",n)).Type.ToString())
            .ToDictionary(g=>g.Key,g=>g.ToArray());
    }
    static Dictionary<string,int> Tickets(WeatherType t,bool land=true,bool water=true)=>
        theaters.ToDictionary(s=>s,s=>WeatherRules.ForTheater(s,land,water).Count(x=>x==t));
    public static object[] Pools() =>
        (from region in theaters from land in new[]{true,false} from water in new[]{true,false}
         let pool=WeatherRules.ForTheater(region,land,water)
         select new {theater=region,land,water,total=pool.Count,
            tickets=pool.GroupBy(t=>t).ToDictionary(g=>g.Key.ToString(),g=>g.Count())}).ToArray();

    public static List<WeatherInfo> Read(Inputs inputs,List<Setting> settings)
    {
        var menu=((string Label,WeatherType Type,float Intensity)[])Readers.Static(Readers.Game,"WeatherLabButtons");
        var shortcuts=(int[])Readers.Static(Readers.Game,"SkyChoices");
        var shortcutLabels=(string[])Readers.Static(Readers.Game,"SkyNames");
        var names=Names(inputs);
        var result=new List<WeatherInfo>();
        foreach(var t in Readers.Types)
        {
            string id=t.ToString();
            var p=WeatherEvents.Find(t);
            int idx=Array.FindIndex(menu,x=>x.Type==t), shortcut=Array.IndexOf(shortcuts,idx);
            var choice=menu.Single(x=>x.Type==t);
            var cli=((WeatherType Type,float Intensity))Readers.Call(Readers.Game,"ParseWeather",id);
            if(cli.Type!=t || !names.ContainsKey(id))throw new InvalidDataException("缺少启动参数 "+t);
            int rain=WeatherRules.RainLevel(t),snow=WeatherRules.SnowLevel(t);
            bool clear=t==WeatherType.Clear, enabled=p?.Enabled??true;
            var low=clear?default:Range(t,false);
            var high=clear?default:Range(t,true);
            var state=new WeatherState();
            state.Set(t,1);
            state.SnapToTarget();
            var rgb=((float R,float G,float B))Readers.Call(Readers.Game,"WeatherAmbient",(1f,1f,1f),state);
            List<WeatherBed> sounds=[];
            WeatherAudioPlan.Collect(new WeatherAudioInput(t,state.Intensity),sounds);
            float Amount(string method,object v)=>(float)Readers.Call(overlay,method,v);
            string radar=(string)settings.Single(x=>x.Id=="AlliedRadar/"+t).Value!;
            result.Add(new(id,choice.Label,(int)t,idx,enabled,p==null?null:"Weather."+t,
                shortcut<0?null:shortcutLabels[shortcut],enabled?p?.Preview??choice.Intensity:null,
                enabled?p?.Preview??cli.Intensity:0,names[id],
                clear?null:low.Intensity,clear?null:high.Intensity,clear?null:low.Seconds,clear?null:high.Seconds,
                p is not {Vortex:true}?"any":p.Water?"water":"land",
                WeatherRules.IsExtreme(t),WeatherRules.SightPenalty(t),clear?"Online":radar,
                Tickets(t),rain,snow,rain<0?null:Amount("RainDensity",rain),rain<0?null:Amount("RainSpeed",t),
                rain<0?null:Amount("ImpactRate",rain),snow<0?null:Amount("SnowDensity",snow),
                Amount("Moisture",t),WindForces.Strength(t,.5f)*2,SeaWaves.TargetStrength(t,state.Intensity),
                [rgb.R,rgb.G,rgb.B],sounds.ToArray()));
        }
        if(menu.Length!=result.Count)throw new InvalidDataException("天气按钮与枚举数量不一致。");
        return result.OrderBy(x=>x.MenuIndex).ToList();
    }

    // 脱离地图，直接在干地、饱和地面和积雪地面上分别推进一秒。
    // 只调用标量更新函数，不建图、不调用绘制入口。
    public static object[] SurfaceData()=>Readers.Types.Select(t=>
    {
        float power=t==WeatherType.Clear?0:1;
        var instance=Activator.CreateInstance(overlay,true)!;
        void Set(string name,object value)=>overlay.GetField(name,Readers.Any)!.SetValue(instance,value);
        float Read(string name)=>(float)overlay.GetField(name,Readers.Any)!.GetValue(instance)!;
        float Round(float v)=>MathF.Round(v,6);
        void Run(float wet,float cover,float sun)
        {
            Set("_wet",wet);
            Set("_cover",cover);
            Set("_poolLevel",0f);
            Set("_intensity",power);
            overlay.GetProperty("Daylight",Readers.Any)!.SetValue(instance,sun);
            overlay.GetMethod("AdvanceSurface",Readers.Any)!.Invoke(instance,[1f,t]);
        }
        Run(0,0,1);
        float wetGain=Read("_wet"),snowGain=Read("_cover");
        Run(0,1,1);
        float melt=1-Read("_cover");
        Run(1,0,1);
        float dayLoss=1-Read("_wet");
        Run(1,0,0);
        float nightLoss=1-Read("_wet");
        bool reflected=(bool)Readers.Call(overlay,"SurfaceReflection",t);
        return (object)new{
            id=t.ToString(),wetGain=Round(wetGain),snowGain=Round(snowGain),melt=Round(melt),
            dayLoss=Round(dayLoss),nightLoss=Round(nightLoss),
            pool10=Round(RainPools.Advance(0,t,power,10,1)),
            pool30=Round(RainPools.Advance(0,t,power,30,1)),
            pool60=Round(RainPools.Advance(0,t,power,60,1)),
            reflected
        };
    }).ToArray();

    public static RuntimeItem[] Runtime()=>[
        new("type","当前天气","choice","Clear",null,null,"枚举",Settings.All,"GameWorld.SetWeather(type, intensity)",
            "按枚举名绑定。手动切换前检查 Enabled 和地表条件。切换至晴朗会逐渐淡出。"),
        new("intensity","目标强度","number",0,0,1,"比例",[],"GameWorld.SetWeather(type, intensity)",
            "0 到 1。晴朗强制为 0。同类型重复调用会向新强度平滑过渡。"),
        new("direction","八向风向","integer",new WeatherState().WindDirection,0,7,"档",compass,"GameWorld.WindDirection",
            "按屏幕坐标顺时针。0 向上，2 向右，4 向下，6 向左。切换只更新目标风向。"),
        new("snap","立即达到目标强度","action",null,null,null,"操作",[],"WeatherState.SnapToTarget()",
            "先设置天气，后触发一次。抓帧还需同步 SeaWaves.SnapToTarget(type, intensity)。"),
        new("manual","航电手动气象","boolean",false,null,null,"开关",[],"Ra2Game._avManual / UpdateWeatherSchedule",
            "属于航电控制器。手动时暂停自动排程。使用 --weather 启动也会禁用自动排程。"),
        new("site","风柱落点","point",null,null,null,"地图格",Readers.Vortices,"GameWorld.Vortex.RequestSite(world, type, point)",
            "先判断 LabPlacement、Enabled 和地图边界。海龙卷选水面，其余选陆地。失败时保留原选点。"),
        new("shadows","显示晴天云影","boolean",true,null,null,"开关",[],"WeatherOverlay.ShowShadows",
            "需启用 NexClouds，受当前画质限制，中档起有效。"),
        new("shafts","显示穿云光","boolean",true,null,null,"开关",[],"WeatherOverlay.ShowShafts",
            "高档起可用。仅在晴天并满足光照条件时可见。")];

    public static object[] Quality() => Enum.GetValues<QualityLevel>().Where(level=>level!=QualityLevel.Auto)
        .Select(level=>{
            var q=GraphicsQuality.Resolve(level,0,1920,1080);
            int Count(string name)=>q.WeatherCount((int)Readers.Static(overlay,name));
            if(level!=q.Level)throw new InvalidDataException("画质枚举映射异常。");
            return (object)new{level=level.ToString(),q.ParticlePercent,q.LensDropLimit,q.AuroraSamples,q.ColumnSamples,
                q.WindShedCount,q.WindTrailDetail,q.CloudShadows,q.CloudRelief,q.LightShafts,q.CloudDetail,
                drops=Count("MaxDrops"),flakes=Count("MaxFlakes"),gusts=Count("MaxGusts")};
        }).ToArray();

    public static List<CodeItem> Code(Inputs inputs)
    {
        List<CodeItem> result=[];
        void Group(Type type,string file,string group,string labels)
        {
            foreach(var entry in labels.Split('|'))
            {
                var a=entry.Split(',');
                object value=Readers.Static(type,a[0]);
                _=inputs.Locate(file,a[0]);
                result.Add(new(type.Name+"/"+a[0],group,a[1],value,a[2],file));
            }
        }
        const string core="Nex.Core/Weather.cs", view="Nex.Game/Modes/WeatherOverlay";
        Group(typeof(WeatherState),core,"天气过渡","IntensityRate,强度过渡速率,强度/秒|IdleThreshold,收晴阈值,比例");
        Group(typeof(WeatherScheduler),core,"公共排程",
            "FirstGapMin,首场最短等待,秒|FirstGapMax,首场最长等待,秒|GapMin,后续最短晴天间隔,秒|GapMax,后续最长晴天间隔,秒|"+
            "DurationMin,常规天气最短时长,秒|DurationMax,常规天气最长时长,秒|SandstormDurationMin,沙尘暴最短时长,秒|"+
            "SandstormDurationMax,沙尘暴最长时长,秒|WarningSeconds,极端天气预警时长,秒");
        Group(typeof(GameWorld),"Nex.Core/GameWorld.cs","满强度持续伤害",
            "AcidRainInfantryDamage,酸雨对未装载步兵,生命/秒|AcidRainStructureDamage,酸雨对建筑,生命/秒|"+
            "HailInfantryDamage,冰雹对未装载步兵,生命/秒|HailHelicopterDamage,冰雹对空中直升机,生命/秒");
        Group(typeof(WindForces),"Nex.Core/WindForces.cs","飞行受风",
            "TailwindSpeedFactor,满风顺风速度,倍率|HeadwindSpeedFactor,满风逆风速度,倍率");
        Group(typeof(SeaWaves),"Nex.Core/SeaWaves.cs","海浪过渡",
            "CalmStrength,平静海面基准,强度|StrengthRate,波强过渡速率,强度/秒");
        Group(Readers.Game,"Nex.Game/Ra2Game.cs","声音","WeatherBedFadeSeconds,持续天气声淡出时间,秒");
        Group(typeof(CloudLight),view+".Clouds.cs","晴天云层",
            "MaxShadow,云影基础上限,比例|MaxShafts,穿云光基础上限,比例");
        Group(overlay,view+".cs","画面基准预算",
            "MaxDrops,雨丝,条|MaxHails,冰雹,颗|MaxFlakes,雪花,片|MaxGusts,风纹,条|GustSegments,单条风纹,段|"+
            "MaxDebris,风中碎屑,粒|MaxLeaves,飘叶,片|MaxStones,滚石,颗|MaxPuffs,扬尘,团|MaxSand,沙粒,粒|"+
            "MaxGrit,近景沙团,团|MaxSplashes,溅水,处|MaxRipples,水面涟漪,处|RingSegments,涟漪圆环,段|"+
            "GroundSquash,地面投影纵向压缩,倍率|BoltPoints,闪电主干,点|BranchPoints,闪电分支,点|"+
            "MaxHeatPatches,热浪区域,块|MaxHeatDust,热尘,粒");
        Group(overlay,view+".Tracks.cs","地表","TrackLife,痕迹持续时间,秒");
        Group(overlay,view+".Map.cs","落雷","ViewStrikeChance,常规落雷优先落在视野内,比例");
        Group(overlay,view+".Clouds.cs","晴天云层","CloudMargin,云场外延,投影像素");
        Group(overlay,view+".CloudTerrain.cs","晴天云层","ReliefPitch,云影地形采样间距,投影像素");
        Group(overlay,view+".Snow.cs","地表","SnowTiles,积雪图块,块|SnowPasses,积雪绘制遍数,遍");
        Group(overlay,view+".Pools.cs","地表",
            "PoolW,水洼纹理宽度,像素|PoolH,水洼纹理高度,像素|PoolCols,水洼图集列数,列|PoolRows,水洼图集行数,行");
        return result;
    }
}
