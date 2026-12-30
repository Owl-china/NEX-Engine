using System.Globalization;
using Nex.Core;

namespace Nex.Tools;

// Unit values inherit from their parent, then the active drive. Drive sections
// are keyed by runtime type and are never copied to carrier variants.
static class FlightControls
{
    internal static string? DriveCaption(string key)
    {
        var flight=Array.Find(FlightTuning.Settings,s=>s.Key==key) ??
            Array.Find(FlightDriveTuning.Settings,s=>s.Key==key);
        return flight?.Label ?? key switch
        {
            "Enabled"=>"启用动力配置","HoldPosition"=>"到点定点悬空","StopToTurn"=>"停车转向",
            "TrackTolerance"=>"跟踪容差（度）","StartPitch"=>"起步俯仰（度）","BrakePitch"=>"制动俯仰（度）",
            "CruisePitch"=>"巡航俯仰（度）","SuspensionSeconds"=>"回弹周期（秒）",
            "GroundKeepSpeedDegrees"=>"停车转向保速角（度）","DriftDip"=>"漂移压身（格）",
            "DriftPitch"=>"漂移俯仰（度）","DriftResponseSeconds"=>"压身与回弹响应（秒）",_=>null
        };
    }
    internal static bool On(string? s)=>s?.Trim().ToLowerInvariant() is "yes" or "true" or "1" or "on";
    static string Text(float value)=>value.ToString("G8",CultureInfo.InvariantCulture);
    internal static void Attach(Source beta, ILookup<string,Field> local, List<Field> baseRows,
        string unit, string type, bool rotor, Func<FlightTuning.Setting,Field?> add)
    {
        string section="Drive."+type;
        string kind=rotor?"旋":"固";
        var rows=local[section].ToList();
        Field? Find(IEnumerable<Field> list,string key)=>list.LastOrDefault(f=>Store.Eq.Equals(f.Key,key));
        var master=Find(local["NexDrive"],"Enabled");
        Field Bind(string key,string label,string hint,string fallback, double? min=null,double? max=null)
        {
            var f=Find(rows,key);
            if(f==null)
            {
                f=new Field(beta,section,key,"",-1,0,hint);
                beta.Fields.Add(f);
                rows.Add(f);
            }
            f.DriveOwner=unit;
            f.Caption=label; f.Tunable=true; f.DefaultText=fallback;
            f.Minimum=min;f.Maximum=max;
            if(min==null){f.Switch=true;f.Menu=["","yes","no"];}
            return f;
        }
        var enabled=Bind("Enabled","启用飞行动力","动力总开关打开时生效。","no");
        if(!rotor)Bind("HoldPosition","到点定点悬空","开启后以定点悬空取代固定翼巡航盘旋。","no");
        foreach(var spec in FlightDriveTuning.Settings.Where(s=>s.Kind=="全"||s.Kind==kind))
            Bind(spec.Key,spec.Label,spec.Hint,Text(spec.Default),spec.Min,spec.Max);
        var unitFlight=new List<(Field f,FlightTuning.Setting spec)>();
        foreach(var spec in FlightTuning.Settings.Where(s=>s.Kind=="全"||s.Kind==kind))
            if(add(spec) is {} f)unitFlight.Add((f,spec));
        // A field being cleared should display its fallback before saving.
        var inherited=baseRows.Where(f=>f.Key.StartsWith("Flight.",StringComparison.OrdinalIgnoreCase)).ToList();
        var defaults=rows.Where(f=>f.Key.StartsWith("Flight.",StringComparison.OrdinalIgnoreCase)).ToList();
        static Dictionary<string,string> Values(IEnumerable<Field> fields)
        {
            var values=new Dictionary<string,string>(Store.Eq);
            foreach(var f in fields)if(f.Present)values[f.Key]=f.Value;
            return values;
        }
        foreach(var (f,spec) in unitFlight)
        {
            f.FlightFallback=()=>
            {
                var baseline=On(master?.Value)&&On(enabled.Value)?new FlightTuning(Values(defaults)):null;
                var values=Values(inherited);
                if(spec.Key is "Flight.TurnRate" or "Flight.TurnRadius")
                    foreach(var (other,entry) in unitFlight)
                        if(other!=f && other.Present && entry.Key is "Flight.TurnRate" or "Flight.TurnRadius")
                            values[entry.Key]=other.Value;
                return Text(new FlightTuning(values,baseline).Value(spec));
            };
        }
    }
}
