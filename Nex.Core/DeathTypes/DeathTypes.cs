using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Nex.Core;

public enum VxlMode { Intact, Impact, Scheduled, Immediate }
public enum DeathTarget { DeathPosition, ImpactPosition, Killer }
public enum ReleasePart { Cabin, Port, Starboard, Tail, Center, FirstWing, OtherWing }

public sealed record Release
{
    public required ReleasePart Part { get; init; }
    public float? Seconds { get; init; }
    public float? Progress { get; init; }
    public int? Bounce { get; init; }
    public float? SlideSeconds { get; init; }
}

public sealed record DeathAction
{
    public string? Animation { get; init; }
    public float? Scale { get; init; }
    public float Size { get; init; } = 1;
    public float Duration { get; init; } = 2.4f;
    public float SpeedScale { get; init; }
    public string? Weapon { get; init; }
    public DeathTarget? Target { get; init; }
}

public sealed record FallMotion
{
    public float TimeScale { get; init; } = 1;
    // 旧 JSON 未声明时保留原行为。Beta 的 INI 默认启用实测惯性。
    public float LinearInertia { get; init; }
    public float VerticalInertia { get; init; }
    public float AngularInertia { get; init; }
    public float AngularDamping { get; init; } = 2;
    public float WingLiftLoss { get; init; } = .47f;
    public float WingDrag { get; init; } = .095f;
    public float WingTorque { get; init; }
    public float TailStability { get; init; } = 1;
    public float TailPitchTorque { get; init; }
    public float TailYawTorque { get; init; }
    public float WindResponse { get; init; }
    public float Mass { get; init; }
    public float ReferenceMass { get; init; } = 3.5f;
    public float MaxAirTime { get; init; } = 30;
    public float StepSeconds { get; init; } = 1f/60f;
    public float MaxStepDistance { get; init; } = .25f;
    public float BounceBank { get; init; } = .42f;
    public float RepeatBank { get; init; } = -.32f;
    public float MinBouncePitch { get; init; } = -.32f;
    public float MaxBouncePitch { get; init; } = .49f;
    public float SpeedScale { get; init; } = .95f;
    public float MinSpeed { get; init; } = 2.2f;
    public float Sink { get; init; } = .68f;
    public float Gravity { get; init; } = 3.55f;
    public float Lift { get; init; }
    public float LiftDecay { get; init; }
    public float Drag { get; init; } = .3f;
    public float VerticalDrag { get; init; } = .058f;
    public float? InitialDrag { get; init; }
    public float InitialDragTime { get; init; }
    public float PullUp { get; init; }
    public float PullUpTime { get; init; }
    public float Turn { get; init; }
    public int SpinDirection { get; init; }
    public float YawRate { get; init; }
    public float YawGain { get; init; }
    public float YawRamp { get; init; } = 1;
    public float YawVariation { get; init; }
    public float BankTurn { get; init; }
    public float? Bank { get; init; }
    public float? TornBank { get; init; }
    public float BankSpeed { get; init; } = 1;
    public float RollRate { get; init; }
    public float RollGain { get; init; }
    public float RollDelay { get; init; }
    public float RollRamp { get; init; } = 1;
    public float RollWave { get; init; }
    public float RollFrequency { get; init; }
    public float? Pitch { get; init; }
    public float? InitialPitch { get; init; }
    public float InitialPitchTime { get; init; }
    public float PitchWave { get; init; }
    public float PitchFrequency { get; init; }
    public float PitchRate { get; init; }
    public float PitchRamp { get; init; } = 1;
    public float PitchSpeed { get; init; } = 1.9f;
    public float Flare { get; init; }
    public float FlareHeight { get; init; } = 1;
    public float[] Restitution { get; init; } = [];
    public float BounceThreshold { get; init; } = .95f;
    public float BounceRetention { get; init; } = .76f;
    public float BouncePitch { get; init; }
    public float SlideTime { get; init; }
    public float Friction { get; init; } = 1.23f;
    public float SlideYaw { get; init; } = .88f;
    public float SlideBank { get; init; } = .19f;
}

public sealed record FragmentMotion
{
    public float WindResponse { get; init; }
    public float WingMass { get; init; } = .14f;
    public float TailMass { get; init; } = .12f;
    public float CabinMass { get; init; } = .22f;
    public float CenterMass { get; init; } = .38f;
    public float LaunchRetention { get; init; } = .86f;
    public float ImpactRetention { get; init; } = .63f;
    public float TangentRetention { get; init; } = .64f;
    public float BounceThreshold { get; init; } = .92f;
    public float BounceSpin { get; init; } = .52f;
    public float SpinFriction { get; init; } = 7;
    public float LevelRate { get; init; } = 10;
    public float MaxLevelSpeed { get; init; } = 3.2f;
    public float RestSpeed { get; init; } = .1f;
    public float RestSpin { get; init; } = .2f;
    public float ContactMargin { get; init; } = .015f;
    public float TangentialInertia { get; init; }
    public float UseCentroids { get; init; }
    public float SideArm { get; init; } = .55f;
    public float TailArm { get; init; } = -.61f;
    public float CabinArm { get; init; } = .54f;
    public float BodyArm { get; init; } = -.08f;
    public float LongitudinalSpread { get; init; } = 1.6f;
    public float EjectSpeed { get; init; } = .45f;
    public float EjectVariation { get; init; } = 1.1f;
    public float ImpactEjectSpeed { get; init; } = .6f;
    public float ImpactEjectVariation { get; init; } = 1.3f;
    public float Gravity { get; init; } = 4.8f;
    public float Drag { get; init; } = .06f;
    public float WingDrag { get; init; } = .23f;
    public float TailDrag { get; init; } = .145f;
    public float Spin { get; init; } = 1;
    public float SpinDrag { get; init; } = .26f;
    public float Spread { get; init; } = 1.65f;
    public float Restitution { get; init; } = .26f;
    public float Friction { get; init; } = 4.5f;
}

public sealed record DeathType
{
    public VxlMode Vxl { get; init; }
    public Release[] Release { get; init; } = [];
    public FallMotion Fall { get; init; } = new();
    public FragmentMotion Fragments { get; init; } = new();
    public DeathAction[] OnDeath { get; init; } = [];
    public DeathAction[] OnImpact { get; init; } = [];

    internal void Validate(string name)
    {
        void Require(bool valid, string field)
        {
            if (!valid) throw new InvalidDataException($"DeathTypes.{name}.{field} 配置无效");
        }
        ArgumentNullException.ThrowIfNull(Fall);
        ArgumentNullException.ThrowIfNull(Fragments);
        var m = Fall;
        var f = Fragments;
        Require(m.TimeScale is >=.25f and <=3f, "Fall.TimeScale");
        Require(m.LinearInertia is >=0 and <=1 && m.VerticalInertia is >=0 and <=1 &&
            m.AngularInertia is >=0 and <=1 && m.AngularDamping>=0 && m.WingLiftLoss is >=0 and <=.5f &&
            m.WingDrag>=0 && m.TailStability is >=0 and <=1 && m.Mass>=0 && m.ReferenceMass>0 &&
            m.WindResponse>=0 && m.MinBouncePitch<=m.MaxBouncePitch && m.MaxAirTime>0 &&
            m.StepSeconds is >=.001f and <=.05f && m.MaxStepDistance is >=.01f and <=1, "Fall.Inertia");
        Require(f.WindResponse>=0 && f.WingMass>0 && f.TailMass>0 && f.CabinMass>0 && f.CenterMass>0 &&
            f.LaunchRetention>=0 && f.ImpactRetention>=0 && f.TangentRetention is >=0 and <=1 &&
            f.BounceSpin is >=0 and <=1 && f.BounceThreshold>=0 && f.SpinFriction>=0 && f.LevelRate>=0 &&
            f.MaxLevelSpeed>=0 && f.RestSpeed>=0 && f.RestSpin>=0 && f.ContactMargin>=0 &&
            f.TangentialInertia is >=0 and <=1 && f.UseCentroids is >=0 and <=1, "Fragments.Motion");
        Require(m.Gravity > 0 && m.MinSpeed >= 0 && m.SpeedScale >= 0 && m.Drag >= 0 &&
            m.VerticalDrag >= 0 && m.InitialDrag is not < 0 && m.LiftDecay >= 0 &&
            m.InitialPitchTime >= 0 && m.PullUpTime >= 0 && m.InitialDragTime >= 0 && m.RollDelay >= 0 &&
            m.Turn >= 0 && m.YawRamp > 0 && m.RollRamp > 0 && m.PitchRamp > 0 &&
            m.SpinDirection is >= -1 and <= 1 && m.FlareHeight > 0 && m.BankSpeed >= 0 &&
            m.PitchSpeed >= 0 && m.YawVariation is >= 0 and <= 1 &&
            m.SlideTime >= 0 && m.Friction >= 0 && m.BounceThreshold >= 0 &&
            m.BounceRetention is >= 0 and <= 1 && m.Restitution is {Length: <= 16} &&
            m.Restitution.All(x => x is > 0 and <= 1), "Fall");
        Require(f.Gravity > 0 && f.Drag >= 0 && f.WingDrag >= 0 && f.TailDrag >= 0 &&
            f.SpinDrag >= 0 && f.Friction >= 0 && f.Restitution is >= 0 and <= 1, "Fragments");
        Require(Release != null && (Vxl == VxlMode.Scheduled || Release.Length == 0), "Vxl/Release");
        foreach (var r in Release!)
        {
            Require(r != null && r.Seconds is not < 0 && r.Progress is not (< 0 or > 1) &&
                r.SlideSeconds is not < 0 && r.Bounce is not < 1 &&
                (r.Seconds != null || r.Progress != null || r.Bounce != null || r.SlideSeconds != null), "Release");
        }
        CheckActions(OnDeath, false);
        CheckActions(OnImpact, true);
        void CheckActions(DeathAction[] actions, bool impact)
        {
            string phase = impact ? "OnImpact" : "OnDeath";
            ArgumentNullException.ThrowIfNull(actions);
            foreach (var a in actions)
            {
                ArgumentNullException.ThrowIfNull(a);
                Require((a.Animation != null || a.Weapon != null) && a.Scale is not <= 0 &&
                    a.Size > 0 && a.SpeedScale >= 0 && a.Duration > 0 &&
                    (a.Animation == null || !string.IsNullOrWhiteSpace(a.Animation)), phase);
                Require((a.Weapon == null) == (a.Target == null) &&
                    (impact || a.Target != DeathTarget.ImpactPosition), phase + ".Target");
                if (a.Weapon != null)
                    Require(WeaponRules.Get(a.Weapon) is { Damage: >= 0 }, phase + ".Weapon " + a.Weapon);
            }
        }
    }
}

public static partial class DeathTypes
{
    private sealed record Source(Dictionary<string,JsonObject> Types, Dictionary<string,string[]> Bindings);
    private sealed record Catalog(Dictionary<string,DeathType> Types, Dictionary<string,string[]> Bindings);
    private static readonly JsonSerializerOptions Options = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues:false) }
    };
    private static Catalog? _active;
    private static Catalog Active
    {
        get
        {
            if (_active == null) Load(null);
            return _active!;
        }
    }
    internal static string DefaultText()
    {
        using var stream = typeof(DeathTypes).Assembly.GetManifestResourceStream("Nex.DeathTypes.json")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
    public static void Load(string? path)
    {
        if (path != null && File.Exists(path))
        {
            if (path.EndsWith(".ini",StringComparison.OrdinalIgnoreCase)) LoadIni(File.ReadAllText(path));
            else LoadText(File.ReadAllText(path));
            return;
        }
        using var stream = typeof(DeathTypes).Assembly.GetManifestResourceStream("Nex.DeathTypes.ini")!;
        using var reader = new StreamReader(stream);
        LoadIni(reader.ReadToEnd());
    }
    internal static bool HasBinding(string key) => Active.Bindings.ContainsKey(key);
    internal static bool Contains(string id) => Active.Types.ContainsKey(id);
    internal static (string,DeathType) Named(string id) => (id,Active.Types[id]);
    internal static void LoadText(string json) => _active = Parse(json);
    private static Catalog Parse(string json)
    {
        var raw = JsonSerializer.Deserialize<Source>(json,Options) ?? throw new InvalidDataException("缺少 DeathTypes");
        var rows = new Dictionary<string,JsonObject>(raw.Types,StringComparer.OrdinalIgnoreCase);
        var types = new Dictionary<string,DeathType>(StringComparer.OrdinalIgnoreCase);
        var bindings = new Dictionary<string,string[]>(raw.Bindings,StringComparer.OrdinalIgnoreCase);
        // 只在读表时展开继承。子类型覆盖单个运动标签，动作和解体列表整体替换。
        var resolving = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        JsonObject Expand(string id)
        {
            if (!rows.TryGetValue(id,out var row) || row == null || string.IsNullOrWhiteSpace(id))
                throw new InvalidDataException($"找不到 DeathType {id}");
            if (types.ContainsKey(id)) return row;
            if (resolving.Count >= 64 || !resolving.Add(id))
                throw new InvalidDataException($"DeathType {id} 循环继承或继承过深");
            if (row.Remove("Base",out var parent))
            {
                var source = Expand(parent?.GetValue<string>() ?? "");
                foreach (var (field,value) in source)
                {
                    if (!row.ContainsKey(field)) row[field] = value?.DeepClone();
                    else if (row[field] is JsonObject child && value is JsonObject defaults)
                        foreach (var (key,tag) in defaults)
                            if (!child.ContainsKey(key)) child[key] = tag?.DeepClone();
                }
            }
            var type = row.Deserialize<DeathType>(Options)!;
            type.Validate(id);
            types.Add(id,type);
            resolving.Remove(id);
            return row;
        }
        foreach (var id in rows.Keys) Expand(id);
        foreach (var key in bindings.Keys.Append("$fixed").Append("$rotor"))
            if (string.IsNullOrWhiteSpace(key) || !bindings.TryGetValue(key,out var pool) ||
                pool is not { Length: > 0 } || pool.Any(id => id == null || !types.ContainsKey(id)))
                throw new InvalidDataException($"DeathTypes.Bindings.{key} 缺少有效类型");
        return new(types,bindings);
    }
    public static IEnumerable<string> Animations => Active.Types.Values
        .SelectMany(t => t.OnDeath.Concat(t.OnImpact)).Select(a => a.Animation)
        .OfType<string>().Where(a => a is not ("Explosion" or "Impact")).Distinct(StringComparer.OrdinalIgnoreCase);
    internal static (string?,DeathType?) Resolve(string key, bool flying, bool rotor, uint seed, CrashKind? preview)
    {
        var table = Active;
        if (!table.Bindings.TryGetValue(key, out var pool))
        {
            if (!flying) return default;
            pool = table.Bindings[rotor ? "$rotor" : "$fixed"];
        }
        var id = preview.HasValue && !rotor ? FlightCrashSystem.Codes[(int)preview].ToString()
            : pool[seed % (uint)pool.Length];
        if (!table.Types.TryGetValue(id, out var type))
            throw new InvalidDataException($"DeathTypes.Types 缺少预览类型 {id}");
        return (id,type);
    }
}
