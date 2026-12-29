using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nex.Core;

// 默认按单位类别选取。不同机型可以独立调断面、烟源和阻力。
public sealed record CrashProfile
{
    public float Rear { get; init; } = .25f;
    public float Front { get; init; } = .64f;
    public float HalfWidth { get; init; } = .18f;
    public float RootSweep { get; init; }
    public float ExhaustSpacing { get; init; }
    public float ExhaustX { get; init; } = -.57f;
    public float DragScale { get; init; } = 1;
    internal bool Valid => Rear is >0 and <.48f && Front is >.5f and <1 &&
        HalfWidth is >.02f and <.49f && MathF.Abs(RootSweep)<.5f &&
        ExhaustSpacing is >=0 and <=1 && MathF.Abs(ExhaustX)<=2 &&
        DragScale is >=.2f and <=3;
}

public static class FlightCrashSystem
{
    public const string Codes = "ABCDFGHIJK";
    private static readonly CrashProfile Fixed = new();
    private static readonly CrashProfile Rotor = new() { Rear=.32f };
    private static Dictionary<string,CrashProfile> _config = new(StringComparer.OrdinalIgnoreCase);

    public static void Load(string? file)
    {
        var next = new Dictionary<string,CrashProfile>(StringComparer.OrdinalIgnoreCase);
        if (file != null && File.Exists(file))
        {
            var rows = JsonSerializer.Deserialize<Dictionary<string,CrashProfile>>(File.ReadAllText(file),
                new JsonSerializerOptions { UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow });
            if (rows == null) throw new InvalidDataException("缺少飞行器坠毁配置");
            foreach(var (key,profile) in rows)
            {
                if (profile == null || !profile.Valid)
                    throw new InvalidDataException($"飞行器坠毁配置无效 {key}");
                next.Add(key,profile);
            }
        }
        _config=next;
        AirframeGeometry.Clear();
    }

    public static CrashProfile For(string type, bool helicopter) =>
        _config.GetValueOrDefault(type) ?? _config.GetValueOrDefault(helicopter ? "$rotor" : "$fixed")
        ?? (helicopter ? Rotor : Fixed);

    public static bool TryMode(string token, out CrashKind mode)
    {
        mode=default;
        if (token.Length==0) return false;
        char c = token.Length==1 ? char.ToUpperInvariant(token[0]) : '\0';
        // 旧抓帧编号按字母顺序，从 0 开始。已撤销的编号直接报错。
        if (int.TryParse(token, out int n) && n>=0 && n<=10) c=(char)('A'+n);
        int k=Codes.IndexOf(c);
        if(k<0) return false;
        mode=(CrashKind)k;
        return true;
    }

    internal static CrashKind Select(uint seed, string codes) =>
        (CrashKind)Codes.IndexOf(codes[(int)(seed % (uint)codes.Length)]);
}

public sealed partial class Unit
{
    public CrashProfile FailureProfile { get; private set; } = FlightCrashSystem.For("$fixed",false);
    private CrashKind? _previewMode;
    private string? _previewProfile;

    public void SetCrashPreview(CrashKind mode, string? profile=null)
    {
        if (!IsAircraft || IsDead || !Enum.IsDefined(mode)) throw new InvalidOperationException();
        _previewMode=mode;
        _previewProfile=profile;
    }

    private void StartFailure()
    {
        FailureProfile=FlightCrashSystem.For(_previewProfile ?? Type,IsHelicopter);
        var motion = ActiveDeath!.Fall;
        // 仅保留旧回放编号。物理行为完全取自本次死亡快照。
        if (FlightCrashSystem.TryMode(DeathTypeId!,out var legacy)) CrashMode=legacy;
        if (motion.SpinDirection != 0) _crashSpin = motion.SpinDirection;
        LaunchFromMotion();
        _yawMultiplier = _crashSpin * (1 + motion.YawVariation * ((Hash(Id,47)&255)/255f - .5f)*2);
        _parts=new(5);
        _motes=new(144);
        _debrisSeed=unchecked((uint)Id+3001);
        CrashRoll=-BankAngle;
        if(_exitImpulse!=null)TrackBreakupSpin(_angularVelocity);
        EmitDeath(DeathEvent.OnFallStart);
        if (ActiveDeath.Vxl == VxlMode.Immediate) Scatter(false);
        ReleaseDue();
        Spray(CrashPosition,14,false);
    }

    private void AdvanceFailure(float dt)
    {
        // 只有从空中坠毁的单位记录了起始高度。落地后飞散的部件沿用同一倍率。
        float rate = _crashStartAltitude > 0 ? Motion.TimeScale : 1f;
        for(float left=dt*rate;left>0;)
        {
            float step=MathF.Min(left,Motion.StepSeconds);
            // 高速时加密沿途采样，避免一步跨过整格建筑、甲板或树木。
            float speed=MathF.Sqrt(_crashVelocityX*_crashVelocityX+_crashVelocityY*_crashVelocityY);
            if (IsCrashing && speed*step>Motion.MaxStepDistance)
                step=MathF.Min(step,MathF.Max(.0001f,Motion.MaxStepDistance/speed));
            left-=step;
            StepDebris(step,step/rate);
            if (IsCrashing) StepAirframe(step);
        }
    }
}
