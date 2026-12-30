using System;
using System.Collections.Generic;
using System.Globalization;

namespace Nex.Core;

// Shared by the simulation and the editor. Angles on disk are in degrees.
internal sealed class FlightTuning
{
    internal sealed record Setting(string Key,float Default,float Min,float Max,string Kind,string Label,string Hint);
    internal static readonly Setting[] Settings =
    [
        new("Flight.TurnRate",0f,0f,8000f,"全","飞行转向速度（度/秒）","0沿用单位转向系数，指定半径时由半径优先。"),
        new("Flight.TurnRadius",0f,0f,128f,"全","转弯半径（格）","0按速度和转速计算，正数按当前速度除以半径求角速度。"),
        new("Flight.BankDegrees",29.793806f,0f,89f,"全","最大倾侧角（度）",""),
        new("Flight.PitchDegrees",20.053522f,0f,89f,"全","最大俯仰角（度）",""),
        new("Flight.BankResponse",6f,0.01f,120f,"全","倾侧响应（每秒）",""),
        new("Flight.PitchResponse",5f,0.01f,120f,"全","俯仰响应（每秒）",""),
        new("Flight.BankGain",0.16f,0f,10f,"全","转向倾侧增益",""),
        new("Flight.ParkingTurnRate",180f,1f,3600f,"全","停机转速（度/秒）",""),
        new("Flight.LandingTurnRate",360f,1f,3600f,"全","进近转速（度/秒）",""),
        new("Flight.LandingSpeedFactor",0.45f,0.01f,2f,"全","进近速度倍率",""),
        new("Flight.LandingCompleteRadius",0.3f,0.01f,4f,"全","着陆吸附半径（格）",""),
        new("Flight.AircraftClimbRate",4f,0.01f,100f,"固","爬升速度（格/秒）",""),
        new("Flight.OrbitRadius",0f,0f,256f,"固","盘旋半径（格）","0自动，指定值不小于当前最小转弯半径。"),
        new("Flight.OrbitRingSpacing",1.2f,0f,64f,"固","盘旋圈间距（格）",""),
        new("Flight.OrbitBankBoost",1.7f,0f,10f,"固","盘旋倾侧倍率",""),
        new("Flight.OrbitCorrection",2f,0.01f,20f,"固","盘旋径向修正",""),
        new("Flight.ArrivalFactor",1.8f,1f,10f,"固","航点转弯提前量（倍）",""),
        new("Flight.LandingPitch",0.5f,0f,1f,"固","进近低头比例",""),
        new("Flight.HelicopterClimbRate",1.2f,0.01f,100f,"旋","垂直升降速度（格/秒）",""),
        new("Flight.HelicopterManualLandingRate",0.5f,0.01f,100f,"旋","手动降落速度（格/秒）",""),
        new("Flight.HelicopterMovePitchFactor",0.7f,0f,1f,"旋","前飞低头比例",""),
        new("Flight.HelicopterArriveRadius",0.05f,0.001f,4f,"旋","悬停到达半径（格）",""),
        new("Flight.CaptureFactor",0.5f,0.01f,10f,"旋","末段收敛半径倍率",""),
        new("Flight.ApproachFactor",0.5f,0.01f,1f,"旋","末段平移速度倍率",""),
        new("Flight.HelicopterRotorSlowSpeed",0.22f,0f,1f,"旋","旋翼慢转比例",""),
        new("Flight.HelicopterRotorFullRevolutionsPerSecond",2f,0.01f,80f,"旋","旋翼全速（圈/秒）",""),
        new("Flight.HelicopterTakeoffSpinSeconds",1f,0.01f,60f,"旋","起飞预转时间（秒）",""),
        new("Flight.HelicopterRotorStopDelaySeconds",1f,0f,60f,"旋","旋翼停转延迟（秒）",""),
        new("Flight.HelicopterRotorStopDecay",0.15f,0.01f,10f,"旋","旋翼减速率（每秒）",""),
        new("Flight.HelicopterReverseAngle",150f,90f,180f,"旋","掉头触发角（度）","从当前飞行方向量起，达到此角度才使用反向制动和停顿。"),
        new("Flight.HelicopterReverseBrakeSeconds",-1f,-1f,5f,"旋","掉头制动时间（秒）","满速到停稳的时间。负值沿用原制动，0 立即消除反向速度。"),
        new("Flight.HelicopterReversePauseSeconds",0.3f,0f,5f,"旋","掉头停顿时间（秒）","刹停后保持位置的时间，默认 0.3 秒。机头仍可转动，0 不额外停顿。"),
    ];
    internal static readonly FlightTuning Default = new(null);
    readonly float[] values=new float[Settings.Length];
    readonly float reverseCosine;
    internal readonly bool ExplicitTurn;
    internal FlightTuning(Dictionary<string,string>? section, FlightTuning? defaults = null)
    {
        bool hasRate = false, hasRadius = false;
        for(int i=0;i<Settings.Length;i++)
        {
            var s=Settings[i];
            if (section!=null && section.TryGetValue(s.Key,out string? raw) &&
                float.TryParse(raw,NumberStyles.Float,CultureInfo.InvariantCulture,out float v) && v>=s.Min && v<=s.Max)
            {
                values[i]=v;
                if (i == 0) hasRate = true;
                if (i == 1) hasRadius = true;
            }
            else values[i] = defaults?.values[i] ?? s.Default;
        }
        // Compare both the timed reversal and the velocity steering against
        // the same threshold. A live rules edit builds a fresh tuning object.
        reverseCosine = MathF.Cos(ReverseAngle * (MathF.PI / 180)) + 1e-6f;
        // A per-unit editor override selects the regular turn controls as a pair.
        ExplicitTurn = hasRate || hasRadius;
        if (defaults != null && ExplicitTurn)
        {
            if (!hasRate) values[0] = 0;
            if (!hasRadius) values[1] = 0;
        }
    }
    internal float TurnRate => values[0];
    internal float TurnRadius => values[1];
    internal float BankDegrees => values[2];
    internal float PitchDegrees => values[3];
    internal float BankResponse => values[4];
    internal float PitchResponse => values[5];
    internal float BankGain => values[6];
    internal float ParkingTurnRate => values[7];
    internal float LandingTurnRate => values[8];
    internal float LandingSpeedFactor => values[9];
    internal float LandingCompleteRadius => values[10];
    internal float AircraftClimbRate => values[11];
    internal float OrbitRadius => values[12];
    internal float OrbitRingSpacing => values[13];
    internal float OrbitBankBoost => values[14];
    internal float OrbitCorrection => values[15];
    internal float ArrivalFactor => values[16];
    internal float LandingPitch => values[17];
    internal float HelicopterClimbRate => values[18];
    internal float HelicopterManualLandingRate => values[19];
    internal float HelicopterMovePitchFactor => values[20];
    internal float HelicopterArriveRadius => values[21];
    internal float CaptureFactor => values[22];
    internal float ApproachFactor => values[23];
    internal float HelicopterRotorSlowSpeed => values[24];
    internal float HelicopterRotorFullRevolutionsPerSecond => values[25];
    internal float HelicopterTakeoffSpinSeconds => values[26];
    internal float HelicopterRotorStopDelaySeconds => values[27];
    internal float HelicopterRotorStopDecay => values[28];
    internal float ReverseAngle => values[29];
    internal float ReverseBrake => values[30];
    internal float ReversePause => values[31];
    internal bool TuneReversal => ReversePause > 0 || ReverseBrake >= 0;
    internal bool IsReversal(float cosine) => cosine <= reverseCosine;
    internal float Value(Setting setting) => values[Array.IndexOf(Settings,setting)];
    internal float BankLimit => BankDegrees * (MathF.PI/180f);
    internal float PitchLimit => PitchDegrees * (MathF.PI/180f);
    internal float AngularSpeed(float speed,float fallback) => TurnRadius>0 && speed>0 ? speed/TurnRadius :
        TurnRate>0 ? TurnRate*(MathF.PI/180f) : fallback;
}

#if NEX_BETA
// Drive sections are keyed by runtime type, separate from inherited unit sections.
// Use the same bounds and fallbacks in the rule reader, editor and trial protocol.
public static class FlightDriveTuning
{
    internal static readonly FlightTuning.Setting[] Settings =
    [
        new("AccelerationSeconds",0,0,30,"全","起步加速时间（秒）","从静止到巡航速度的时间，0 立即起步。"),
        new("BrakeSeconds",0,0,30,"全","到点制动时间（秒）","悬停或定点悬空时，从满速到停稳的时间。连续前飞不制动。"),
        new("TurnRampSeconds",0,0,5,"全","转向渐入时间（秒）","建立角速度的时间。单位段手动指定转速或半径时，沿用直接转向。"),
        new("DriftSeconds",0,0,5,"全","横向余速衰减时间（秒）","悬停或定点悬空时消除侧向余速的响应时间，0 立即消除。"),
        new("SlideDistance",0,0,12,"全","短距平移范围（格）","悬停或定点悬空时，在此范围内起步可保持机头方向。0 关闭。"),
        new("SlideSpeed",.5f,.05f,1,"全","短距平移速度倍率","短距平移时的最高速度占巡航速度的比例。"),
        new("SlideBank",0,0,45,"旋","侧移倾角（度）","侧向平移时附加的倾角，仍受最大倾侧角限制。"),
        new("BobHeight",0,0,.5f,"全","空中起伏幅度（格）","仅改变模型起伏，不改变飞行高度与命中判定。0 关闭。"),
        new("BobPeriod",5,.5f,30,"全","空中起伏周期（秒）","完成一次上下起伏的时间。")
    ];

    public static bool Supports(string key) => key is "Enabled" or "HoldPosition" ||
        Array.Exists(Settings, s => s.Key.Equals(key,StringComparison.OrdinalIgnoreCase));
    internal static float Read(Dictionary<string,string> values,string key)
    {
        var field=Array.Find(Settings,s=>s.Key==key)!;
        return values.TryGetValue(key,out var text) &&
            float.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out var n) &&
            n>=field.Min && n<=field.Max ? n : field.Default;
    }
}
#endif
