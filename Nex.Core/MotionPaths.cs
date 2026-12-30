#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using Table = System.Collections.Generic.Dictionary<string, System.Collections.Generic.Dictionary<string, string>>;

namespace Nex.Core;

internal enum MotionMode { ReachTarget, Speed, MoveTo, Circle, Freeze, Bezier, Field }
internal enum MotionOrigin { Target, Source, Self, Launcher }
internal enum MotionBasis { Target, FromSource, World, Facing, Turret }

/// <summary>One resolved INI section. Active paths retain their complete graph across a rules reload.</summary>
public sealed class MotionPlan
{
    internal MotionPlan(string name) => Name = name;
    public string Name { get; }
    public int LandingSearch { get; internal init; }
    internal MotionMode Mode { get; init; }
    internal MotionField? Field { get; init; }
    internal bool ContainsField => Field != null || Next?.ContainsField == true || Center?.ContainsField == true;
    // Aircraft keep their navigation. No timed landing, absolute path or teleport segment
    // can accidentally gain control by following a field in a chain.
    internal bool SupportsFlight => Field is { AffectAir: true } && (Next?.SupportsFlight ?? true);
    internal MotionOrigin Origin { get; init; }
    internal MotionBasis Basis { get; init; }
    internal MotionPlan? Next { get; init; }
    internal MotionPlan? Center { get; init; }
    internal int Size => 1 + (Next?.Size ?? 0) + (Center?.Size ?? 0);
    internal float Duration { get; init; }
    internal float Fraction { get; init; }
    internal bool LockFrame { get; init; }
    internal bool SyncFacing { get; init; }
    internal bool SyncFacing3D { get; init; }
    internal Vector3 TargetFLH { get; init; }
    internal Vector3 MoveTo { get; init; }
    internal Vector3? Control1 { get; init; }
    internal Vector3? Control2 { get; init; }
    internal float Speed { get; init; }
    internal float Acceleration { get; init; }
    internal float MaxTurnRate { get; init; }
    internal float ArcHeight { get; init; }
    internal float Peak { get; init; }
    internal float Rotation { get; init; }
    internal float Spread { get; init; }
    internal float Radius { get; init; }
    internal float RadiusGrow { get; init; }
    internal float AngularSpeed { get; init; }
    internal float Phase { get; init; }
    internal Vector3 Normal { get; init; }
    internal bool Envelope { get; init; }
}

public static class MotionPaths
{
    // Budget the expanded graph, including shared sub-paths, rather than just its depth.
    private const int MaxSegments = 32;
    private static readonly Table Sections = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, MotionPlan> Plans = new(StringComparer.OrdinalIgnoreCase);

    public static void Reset()
    {
        Sections.Clear();
        Plans.Clear();
    }

    public static MotionPlan? Get(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : Plans.GetValueOrDefault(name.Trim());

    public static void Apply(Table sections)
    {
        bool changed = false;
        foreach (var (name, fields) in sections)
        {
            foreach (var (key, value) in fields)
            {
                if (!key.StartsWith("Motion.", StringComparison.OrdinalIgnoreCase)) continue;
                if (!Sections.TryGetValue(name, out var row))
                    Sections[name] = row = new(StringComparer.OrdinalIgnoreCase);
                string field = key[7..];
                if (field.Equals("Duration", StringComparison.OrdinalIgnoreCase)) row.Remove("Fraction");
                if (field.Equals("Fraction", StringComparison.OrdinalIgnoreCase)) row.Remove("Duration");
                row[field] = value.Trim();
                changed = true;
            }
        }
        if (!changed) return;
        // Late declarations and fixes in higher-priority layers can repair earlier references.
        Plans.Clear();
        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in Sections.Keys) Resolve(name, visiting);
    }

    private static MotionPlan? Resolve(string name, HashSet<string> visiting)
    {
        if (Plans.TryGetValue(name, out var cached)) return cached;
        if (!Sections.TryGetValue(name, out var fields) || visiting.Count >= MaxSegments || !visiting.Add(name))
            return null;

        bool valid = true;
        MotionPlan? Reference(string key)
        {
            if (!fields.TryGetValue(key, out string? id) || id.Length == 0 ||
                id.Equals("none", StringComparison.OrdinalIgnoreCase)) return null;
            var linked = Resolve(id, visiting);
            if (linked == null) valid = false;
            return linked;
        }
        T Choice<T>(string key, T fallback) where T : struct, Enum
        {
            if (!fields.TryGetValue(key, out var raw)) return fallback;
            if (Enum.TryParse<T>(raw, true, out var parsed) && Enum.IsDefined(parsed) &&
                raw.Equals(parsed.ToString(), StringComparison.OrdinalIgnoreCase)) return parsed;
            valid = false;
            return fallback;
        }
        float Scalar(string raw, float min, float max)
        {
            if (float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) &&
                number >= min && number <= max) return number;
            valid = false;
            return 0;
        }
        float Read(string key, float fallback = 0, float min = -10000, float max = 10000) =>
            fields.TryGetValue(key, out var raw) ? Scalar(raw, min, max) : fallback;
        Vector3 Vector(string key, Vector3 fallback = default)
        {
            if (!fields.TryGetValue(key, out var raw)) return fallback;
            if (raw.Split(',') is [var f, var l, var h])
                return new(Scalar(f,-10000,10000), Scalar(l,-10000,10000), Scalar(h,-10000,10000));
            valid = false;
            return default;
        }
        bool Flag(string key, bool fallback)
        {
            if (!fields.TryGetValue(key, out var raw)) return fallback;
            switch (raw.ToLowerInvariant())
            {
                case "yes": case "true": case "1": return true;
                case "no": case "false": case "0": return false;
                default: valid = false; return false;
            }
        }

        var mode = Choice("Mode", MotionMode.ReachTarget);
        float search = Read("LandingSearch", 6, 0, 24);
        var plan = new MotionPlan(name)
        {
            Mode = mode,
            Field = mode == MotionMode.Field ? new MotionField(
                Read("Pull", 0, -256, 256), Read("Swirl", 0, -256, 256), Read("Lift", 0, -256, 256),
                Read("FieldRadius", 0, 0, 256), Read("FullRadius", 0, 0, 256),
                Read("CoreRadius", 1, .01f, 256), Read("OrbitRadius", 0, 0, 256),
                Read("ResponseSeconds", .15f, 0, 60), Read("WeightPower", .5f, 0, 2),
                Read("ReferenceWeight", 1, .01f, 256), Read("WeightBias", .45f, 0, 128),
                Read("MaxSpeed", 32, .01f, 256), Read("LiftShear", 0, 0, 1),
                Read("HeightLimit", 64, 0, 256), Flag("AffectAir", false)) : null,
            LandingSearch = (int)search,
            Next = Reference("Next"),
            Center = valid ? Reference("Origin.UseVector") : null,
            Duration = Read("Duration", 0, .0001f, 86400),
            Fraction = Read("Fraction", 0, .0001f, 1),
            Origin = Choice("Origin", mode == MotionMode.Circle ? MotionOrigin.Self : MotionOrigin.Target),
            Basis = Choice("Basis", MotionBasis.Target),
            LockFrame = Flag("OriginNoUpdate", false),
            SyncFacing = Flag("SyncFacing", true),
            SyncFacing3D = Flag("SyncFacing3D", true),
            TargetFLH = Vector("TargetFLH"),
            MoveTo = Vector("MoveTo"),
            Control1 = fields.ContainsKey("Control1") ? Vector("Control1") : null,
            Control2 = fields.ContainsKey("Control2") ? Vector("Control2") : null,
            Speed = Read("Speed", 0, 0),
            Acceleration = Read("Acceleration"),
            MaxTurnRate = Read("MaxTurnRate", 0, 0) * (MathF.PI / 180),
            ArcHeight = Read("ArcHeight"),
            Peak = Read("ArcPeakPercent", 50, .01f, 99.99f) / 100,
            Rotation = Read("ArcRotation") * (MathF.PI / 180),
            Spread = Read("Spread"),
            Radius = Read("CircleRadius", 0, 0),
            RadiusGrow = Read("RadiusGrow"),
            AngularSpeed = Read("CircleAngle") * (MathF.PI / 180),
            Phase = Read("Phase") * (MathF.PI / 180),
            Normal = Vector("NormalVector", mode == MotionMode.Circle ? Vector3.UnitZ : Vector3.UnitX),
            Envelope = Flag("Envelope", mode != MotionMode.Circle)
        };
        visiting.Remove(name);
        if (!valid || !fields.ContainsKey("Mode") || search != plan.LandingSearch || plan.Size > MaxSegments ||
            plan.Normal.LengthSquared() < 1e-10f || plan.Field is { Valid: false } ||
            (mode == MotionMode.Speed && plan.Speed <= 0 && plan.Acceleration <= 0) ||
            (mode == MotionMode.MoveTo && !fields.ContainsKey("MoveTo"))) return null;
        return Plans[name] = plan;
    }
}
#endif
