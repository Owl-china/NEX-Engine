using System.Globalization;
using Nex.Core;

namespace Nex.Tools;

// The editor compiles the engine's definitions instead of maintaining its own copy of the ranges.
static class NavalTuning
{
    public const string Category="海洋与舰船";
    static readonly string[] Sections=[GyreSpawnRules.Section,GyreDriftRules.Section,"SeaGyre",GyreAudioRules.Section,
        "ShipWeights","ShipSinking","ShipBreakup","NavalAudio"];
    public static int Order(string section)=>Array.FindIndex(Sections,s=>Store.Eq.Equals(section,s));
    public static bool Owns(string section)=>Order(section)>=0;
    public sealed record Entry(string Group,string Help);

    static string Group(string section,string key)=>section switch
    {
        GyreSpawnRules.Section=>key switch
        {
            "Enabled" or "Randomize" or "Matches" or "Campaigns" or "Seed"=>"刷新模式与地图",
            "MinDepth" or "ShoreGap" or "ShipGap" or "MinShift" or "Attempts" or "Retry"=>"选址与避让",
            _=>"出现与消退"
        },
        GyreDriftRules.Section=>key switch
        {
            "Enabled" or "Chance" or "HoldMin" or "HoldMax"=>"起漂与停留",
            "SpeedMin" or "SpeedMax" or "DistanceMin" or "DistanceMax"=>"速度与距离",
            _=>"路线与边界"
        },
        GyreAudioRules.Section=>key switch
        {
            "Enabled" or "Master" or "Surface" or "Undertow" or "MovingBoost"=>"旋流水声",
            "Open" or "Surge" or "Settle" or "Close"=>"形成、漂移和消退",
            "Contact" or "StrainSeconds" or "RepeatSeconds" or "MaxShots" or "FadeSeconds"=>"触发与混音限制",
            _=>"舰船受力与脱困"
        },
        "SeaGyre" when key is "Enabled" or "AffectHover" or "AffectSubmerged" or "AffectDisabled"=>"吸力与适用对象",
        "SeaGyre" when key is "MediumAt" or "LargeAt"=>"舰船分级",
        "SeaGyre" when key is "Radius" or "Core" or "Capture" or "Orbit"=>"涡眼范围",
        "SeaGyre" when key.Contains('.')=>key.Split('.')[0] switch{"Small"=>"小型船","Medium"=>"中型船",_=>"大型船"},
        "ShipWeights"=>"相对排水量",
        "Frontier"=>"漩涡试航",
        _=>"水流与操舵"
    };

    public static void Bind(Source beta)
    {
        var rows=beta.Fields.ToLookup(f=>f.Section,Store.Eq);
        void Schema(string section,GyreSpawnRules.Setting[] schema)
        {
            foreach(var s in schema)
            {
                var f=rows[section].LastOrDefault(x=>Store.Eq.Equals(x.Key,s.Name));
                if(f==null)
                {
                    f=new Field(beta,section,s.Name,"",-1,0,s.Help);
                    beta.Fields.Add(f);
                }
                f.Tunable=true;
                f.Caption=s.Label;
                f.DefaultText=s.Initial;
                f.Naval=new(Group(section,s.Name),s.Help);
                f.Whole=s.Type==GyreSpawnRules.Kind.Integer;
                f.Switch=s.Type==GyreSpawnRules.Kind.Switch;
                if(f.Switch)f.Menu=["yes","no"];
                else { f.Minimum=s.Min; f.Maximum=s.Max; }
            }
        }
        Schema(GyreSpawnRules.Section,GyreSpawnRules.Settings);
        Schema(GyreDriftRules.Section,GyreDriftRules.Settings);
        Schema(GyreAudioRules.Section,GyreAudioRules.Settings);
        foreach(var f in rows["ShipWeights"])
        {
            f.Naval=new("相对排水量","只影响海流受力和沉船分级。0 排除水生生物，不改变载重、碰撞和寻路。");
            f.Minimum=0;f.Maximum=100;
        }
        foreach(var f in rows["Frontier"].Where(x=>x.Key is "Gyre" or "GyreX" or "GyreY"))
        {
            f.Naval=new("漩涡试航",f.Key=="Gyre"?"允许五境前哨生成海洋漩涡，仍受全局开关控制。":
                "仅在关闭随机位置与刷新后使用，坐标必须位于可航行水面。");
            if(f.Key!="Gyre"){f.Whole=true;f.Minimum=1;f.Maximum=197;}
        }
        foreach(var f in rows["SeaGyre"])
        {
            string name=f.Key.Split('.')[^1];
            if(name=="Enabled")f.Caption="启用舰船吸力";
            (double min,double max,string hint) rule=name switch
            {
                "Enabled"=>(0,1,"控制舰船受力。关闭后仍显示涡眼。"),
                "MediumAt"=>(.1,99,"达到该重量的舰船归入中型。"),
                "LargeAt"=>(.2,100,"达到该重量的舰船归入大型，至少比中型起点高 0.1。"),
                "Radius"=>(3,14,"最外侧作用半径，选址和移动按此范围避开岸滩。"),
                "Core"=>(.5,13.5,"船进入内圈后累计受困时间，比作用半径至少小半格。"),
                "Capture"=>(.5,14,"满强度水流的半径，介于内圈和作用半径之间。"),
                "Orbit"=>(0,10.8,"受困船只的稳定绕心距离，不超过内圈半径的 80%。"),
                "Pull"=>(0,12,"朝涡眼中心牵引的基础速度。"),
                "Swirl"=>(0,16,"沿涡眼外围旋转的基础速度。"),
                "Inertia"=>(0,1,"值越大，轻型船和重型船随流速度差越明显。"),
                "Response"=>(.1,30,"船只接近目标流速的快慢，单位为每秒。"),
                "Release"=>(0,20,"离开内圈后，每秒消去的受困秒数。"),
                "Helm"=>(0,1,"有动力的船驶离内圈时，按保留动力抵消部分水流。"),
                "Thrust"=>(0,1,"进入涡眼后保留的动力比例。0 表示失去自主推进能力。"),
                "SinkAfter"=>(0,120,"内圈累计受困达到该秒数后沉没。设为 0 仅受困，不被漩涡卷沉。"),
                "TurnRate"=>(0,12,"随水流转向的最大角速度。"),
                "Variant"=>(0,3,"0 按船号轮换沉船款式，1 至 3 固定一种。"),
                _=>(0,1,"开启后该类舰船也受到海洋漩涡影响。")
            };
            f.Naval=new(Group(f.Section,f.Key),rule.hint);
            f.Whole=name=="Variant";
            if(!f.Boolean){f.Minimum=rule.min;f.Maximum=rule.max;}
        }
    }

    public static string Range(Field f)
    {
        string hint=f.Minimum is {} min?$"范围 {min} 至 {f.Maximum}"+(f.Whole?"，只填整数。":"。"):"";
        if(f.DefaultText!="")hint+="默认"+(f.Switch?(f.DefaultText=="yes"?"开启":"关闭"):" "+f.DefaultText)+"。";
        if(f.Section==GyreAudioRules.Section)return hint+"支持实时调音，保留涡眼、航迹和剩余时间。";
        if(f.Section==GyreDriftRules.Section)return hint+"实时调试时从当前位置重新计时。";
        if(f.Section==GyreSpawnRules.Section || f.Section=="SeaGyre"&&f.Key=="Radius")
            return hint+"实时调试时会重新选址。";
        return hint+(f.Section=="Frontier"?"输出到 NEX 后重新开局生效。":"支持五境前哨实时调试。");
    }
    public static void Validate(Source file)
    {
        if(!file.Fields.Any(f=>f.Naval!=null&&f.Changed))return;
        var rows=file.Fields.Where(f=>f.Naval!=null).ToLookup(f=>f.Section,Store.Eq);
        double Number(string section,string key,double fallback)
        {
            var f=rows[section].LastOrDefault(x=>Store.Eq.Equals(x.Key,key));
            if(f==null)return fallback;
            return double.TryParse(f.Present?f.Value:f.DefaultText,NumberStyles.Float,CultureInfo.InvariantCulture,out double n)?n:fallback;
        }
        void Pair(string section,string prefix,string label)
        {
            if(rows[section].Any(f=>f.Changed && f.Key.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)) &&
               Number(section,prefix+"Min",0)>Number(section,prefix+"Max",double.MaxValue))
                throw new ArgumentException($"漩涡的{label}最小值不能高于最大值。");
        }
        Pair(GyreSpawnRules.Section,"Life","持续时间");
        Pair(GyreSpawnRules.Section,"Gap","刷新间隔");
        Pair(GyreDriftRules.Section,"Hold","停留时间");
        Pair(GyreDriftRules.Section,"Speed","峰值速度");
        Pair(GyreDriftRules.Section,"Distance","单次漂移距离");
        if(!rows["SeaGyre"].Any(f=>f.Changed))return;
        var defaults=new NavalRules();
        double Get(string key,double fallback)=>Number("SeaGyre",key,fallback);
        var radius=Get("Radius",defaults.Radius);
        var core=Get("Core",defaults.Core);
        var capture=Get("Capture",defaults.Capture);
        if(core+.5>radius || capture<core || capture>radius || Get("Orbit",defaults.Orbit)>core*.8+1e-6)
            throw new ArgumentException("请检查漩涡半径。内圈至少比吸力半径小半格，捕获圈需在二者之间，绕心距离不超过内圈的 80%。");
        if(Get("LargeAt",defaults.LargeAt)<Get("MediumAt",defaults.MediumAt)+.1-1e-6)
            throw new ArgumentException("大型船的重量起点需比中型船至少高 0.1。");
    }
}
