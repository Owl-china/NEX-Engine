#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Nex.Core;

// The editor links this file. Bounds, units, defaults and INI names have one source.
public sealed class GyreSpawnRules
{
    public const string Section="GyreSpawn";
    public enum Kind { Number, Integer, Switch }
    public readonly record struct Setting(string Name, string Label, string Help, double Default, double Min, double Max, Kind Type=Kind.Number)
    {
        public string Initial=>Type==Kind.Switch ? Default>0?"yes":"no" : Default.ToString(CultureInfo.InvariantCulture);
        internal double Parse(string raw,double previous)
        {
            if(Type==Kind.Switch)return raw.Trim().ToLowerInvariant() switch
            {
                "yes" or "true" or "1"=>1, "no" or "false" or "0"=>0, _=>previous
            };
            if(!double.TryParse(raw,Type==Kind.Integer?NumberStyles.Integer:NumberStyles.Float,
                CultureInfo.InvariantCulture,out var n) || !double.IsFinite(n))return previous;
            return Math.Clamp(n,Min,Max);
        }
    }
    public static readonly Setting[] Settings=
    [
        new(nameof(Enabled),"生成海洋漩涡","关闭后不生成涡眼。若只想看涡眼但不吸船，请在漩涡受力中关闭吸力。",1,0,1,Kind.Switch),
        new(nameof(Randomize),"随机位置与刷新","开启后在可用海域轮换。关闭后沿用地图配置的固定涡眼，未配置固定点的地图不生成。",1,0,1,Kind.Switch),
        new(nameof(Matches),"对战地图","允许在具有开阔海面的普通地图上生成。五境前哨仍由本图的漩涡开关控制。",1,0,1,Kind.Switch),
        new(nameof(Campaigns),"战役地图","有脚本的战役默认关闭，以免影响任务舰船。",0,0,1,Kind.Switch),
        new(nameof(Seed),"刷新种子","0 为每局随机，正整数可复现同一地图与舰船条件下的刷新序列。独立于战斗随机数。",0,0,int.MaxValue,Kind.Integer),
        new(nameof(FirstDelay),"首次等待（秒）","从开局到第一次选点的对局时间，0 为开局选点。暂停时停止计时。",0,0,3600),
        new(nameof(LifeMin),"最短持续（秒）","从涡眼开始出现到完全消退，包含渐入和渐退。",45,1,3600),
        new(nameof(LifeMax),"最长持续（秒）","每次出现时在持续区间内随机取值。与最短持续相同可锁定时长。",75,1,3600),
        new(nameof(GapMin),"最短间隔（秒）","从上一个涡眼完全消失开始计时。间隔内舰船可自由航行。",12,0,3600),
        new(nameof(GapMax),"最长间隔（秒）","每次消退时随机抽取下一次尝试的等待时间。",24,0,3600),
        new(nameof(Fade),"渐入与渐退（秒）","每端各用这一时长。最多占本次持续时间的一半，漩涡外观和吸力同步变化。",2,0,120),
        new(nameof(Chance),"每次出现概率（%）","100 表示遇到安全位置就生成，0 表示不触发。未命中时等下一轮。",100,0,100),
        new(nameof(MinDepth),"中心最小水深（格）","按海岸水深图选择中心，只允许中海或更深的开阔海面。",9,0,18),
        new(nameof(ShoreGap),"离岸缓冲（格）","涡眼作用半径以外额外保留的净水距离。岸滩、图外、内陆水、冰障和建筑会阻止生成。",0,0,32),
        new(nameof(ShipGap),"避船距离（格）","生成前在吸力半径外再避让这么多格。已有船只不会被新涡眼直接罩住。",1.5,0,100),
        new(nameof(MinShift),"新旧中心最短距离（格）","新中心与上一处至少相隔的距离。即使填 0 也不会连续使用同一个中心。",18,0,1000),
        new(nameof(Attempts),"单轮选点上限","每次只检查有限个候选点，全部被占用时按重试等待重新选点。",36,1,256,Kind.Integer),
        new(nameof(Retry),"重试等待（秒）","选点失败后等待的对局秒数。没有合适海域的地图不会重复全图搜索。",5,1,600)
    ];
    private readonly Dictionary<string,double> _values=new(StringComparer.OrdinalIgnoreCase);
    public GyreSpawnRules(){foreach(var spec in Settings)_values.Add(spec.Name,spec.Default);}
    public bool Enabled=>_values[nameof(Enabled)]!=0;
    public bool Randomize=>_values[nameof(Randomize)]!=0;
    public bool Matches=>_values[nameof(Matches)]!=0;
    public bool Campaigns=>_values[nameof(Campaigns)]!=0;
    public int Seed=>(int)_values[nameof(Seed)];
    public float FirstDelay=>(float)_values[nameof(FirstDelay)];
    public float LifeMin=>(float)_values[nameof(LifeMin)];
    public float LifeMax=>Math.Max(LifeMin,(float)_values[nameof(LifeMax)]);
    public float GapMin=>(float)_values[nameof(GapMin)];
    public float GapMax=>Math.Max(GapMin,(float)_values[nameof(GapMax)]);
    public float Fade=>(float)_values[nameof(Fade)];
    public float Chance=>(float)_values[nameof(Chance)];
    public float MinDepth=>(float)_values[nameof(MinDepth)];
    public float ShoreGap=>(float)_values[nameof(ShoreGap)];
    public float ShipGap=>(float)_values[nameof(ShipGap)];
    public float MinShift=>(float)_values[nameof(MinShift)];
    public int Attempts=>(int)_values[nameof(Attempts)];
    public float Retry=>(float)_values[nameof(Retry)];
    internal void Apply(Dictionary<string,Dictionary<string,string>> sections)
    {
        if(!sections.TryGetValue(Section,out var rows))return;
        foreach(var s in Settings)
            if(rows.TryGetValue(s.Name,out var raw))_values[s.Name]=s.Parse(raw,_values[s.Name]);
    }
}

public sealed class GyreDriftRules
{
    public const string Section="GyreDrift";
    public static readonly GyreSpawnRules.Setting[] Settings=
    [
        new(nameof(Enabled),"允许间歇漂移","只在随机刷新模式生效。关闭后每个涡眼原地停留，消退后照常换点。",1,0,1,GyreSpawnRules.Kind.Switch),
        new(nameof(Chance),"每次起漂概率（%）","每次停留结束后抽取。未命中或没有安全路线就再停留一轮。",80,0,100),
        new(nameof(HoldMin),"最短停留（秒）","完全形成后先静止。每次移动结束都重新抽取停留时间。",3,.25,600),
        new(nameof(HoldMax),"最长停留（秒）","仅计算对局时间，暂停游戏时停表。",7,.25,600),
        new(nameof(SpeedMin),"最低峰值速度（格/秒）","每段随机选择速度上限，起步和靠停会平滑加减速。",.35,.05,3),
        new(nameof(SpeedMax),"最高峰值速度（格/秒）","吸力与涡纹一起移动。过快时重型舰可能脱离涡眼。",.7,.05,3),
        new(nameof(DistanceMin),"最短漂移（格）","按本段起点到终点的直线距离计算。",2,.5,18),
        new(nameof(DistanceMax),"最长漂移（格）","若剩余活跃时间不足以走完整段，本轮不出发。",5,.5,18),
        new(nameof(Bend),"最大偏角（度）","单段起步方向与起终点连线的最大夹角。左右随机弯曲，0 为直线。",24,0,60),
        new(nameof(Range),"漂移半径（格）","从本次生成点算起的最大偏移距离。0 表示留在原地。",12,0,120),
        new(nameof(Attempts),"每轮试探路线数","沿途避开岸滩、冰障、礁石和建筑。舰船仅在生成时避让，移动中仍可卷入。",16,1,64,GyreSpawnRules.Kind.Integer)
    ];
    private readonly Dictionary<string,double> _values=new(StringComparer.OrdinalIgnoreCase);
    public GyreDriftRules(){foreach(var spec in Settings)_values.Add(spec.Name,spec.Default);}
    public bool Enabled=>_values[nameof(Enabled)]!=0;
    public float Chance=>(float)_values[nameof(Chance)];
    public float HoldMin=>(float)_values[nameof(HoldMin)];
    public float HoldMax=>Math.Max(HoldMin,(float)_values[nameof(HoldMax)]);
    public float SpeedMin=>(float)_values[nameof(SpeedMin)];
    public float SpeedMax=>Math.Max(SpeedMin,(float)_values[nameof(SpeedMax)]);
    public float DistanceMin=>(float)_values[nameof(DistanceMin)];
    public float DistanceMax=>Math.Max(DistanceMin,(float)_values[nameof(DistanceMax)]);
    public float Bend=>(float)_values[nameof(Bend)];
    public float Range=>(float)_values[nameof(Range)];
    public int Attempts=>(int)_values[nameof(Attempts)];
    internal void Apply(Dictionary<string,Dictionary<string,string>> sections)
    {
        if(!sections.TryGetValue(Section,out var rows))return;
        foreach(var s in Settings)
            if(rows.TryGetValue(s.Name,out var raw))_values[s.Name]=s.Parse(raw,_values[s.Name]);
    }
}
#endif
