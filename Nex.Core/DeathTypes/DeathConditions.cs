using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Nex.Core;

// 伤害通道是事实记录；通道、武器、弹头与死亡表现的映射仅在 DeathConditions.ini 中。
internal enum DeathCause { Direct, Shell, Splash, Defense, DeathExplosion, Crush, Flip,
    Nuclear, Lightning, AcidRain, Hail, TransportLoss,
#if NEX_BETA
    VortexImpact, FireWhirl, VortexCapture, Whirlpool,
#endif
}

internal readonly record struct DamageOrigin(DeathCause Cause, (float X, float Y)? Point = null,
    string? Weapon = null, string? Warhead = null, ProjectileKind? Projectile = null, float? Applied = null)
{
    internal static DamageOrigin FromShell(Shell shell, bool splash) =>
        new(splash ? DeathCause.Splash : DeathCause.Shell,
            splash ? (shell.TargetX,shell.TargetY) : (shell.StartX,shell.StartY),
#if NEX_BETA
            shell.FiredWeapon,
#else
            null,
#endif
            shell.Warhead?.Name, shell.Projectile?.Kind);
}

internal enum HitDirection { Unknown, Front, Port, Starboard, Rear }
internal sealed record FatalHit(DamageOrigin Origin, string? Source, HitDirection Direction,
    float Damage, float DamageRatio, float Overkill);

public sealed partial class Unit
{
    internal int HitWingSign { get; set; }
    internal FatalHit? LethalHit { get; private set; }
    internal string? MatchedDeathRule { get; set; }

    private void RecordFatalHit(DamageOrigin hit, IDamageable? killer, float amount, float remaining)
    {
        // 爆炸取爆心，直击取发射点，避免移动中的击杀者改变来袭方向。
        var point = hit.Point;
        if (!point.HasValue && killer != null && killer != this) point = (killer.CenterX,killer.CenterY);
        var side = HitDirection.Unknown;
        if (point is {} p && (p.X != X || p.Y != Y))
        {
            float dx = p.X-X, dy = p.Y-Y;
            float forward = dx*MathF.Cos(BodyAngle) + dy*MathF.Sin(BodyAngle);
            float lateral = dy*MathF.Cos(BodyAngle) - dx*MathF.Sin(BodyAngle);
            side = MathF.Abs(lateral) > MathF.Abs(forward)
                ? (lateral < 0 ? HitDirection.Port : HitDirection.Starboard)
                : (forward >= 0 ? HitDirection.Front : HitDirection.Rear);
        }
        float applied = hit.Applied ?? amount;
        // 掀翻的致死扣血不是弹头伤害；只记录导致翻车的真实冲击。
        float excess = hit.Applied.HasValue ? 0 : MathF.Max(0,-remaining);
        LethalHit = new(hit,killer?.Type,side,applied,MaxHp > 0 ? applied/MaxHp : 0,
            MaxHp > 0 ? excess/MaxHp : 0);
    }
}

public static class DeathConditions
{
    private enum Victim { Fixed, Rotor, Parked, Vehicle, Infantry }
    private enum Wing { Default, Near, Far, Port, Starboard }

    private readonly record struct Range(float Min, float Max)
    {
        public bool Includes(float v) => v >= Min && v <= Max;
    }

    private sealed record Rule(string Name, Victim[] Types, string[] Units, string[] Sources,
        string[] Weapons, string[] Warheads, ProjectileKind[] Projectiles, DeathCause[] Causes,
        HitDirection[] Directions, Range Altitude, Range Damage, Range DamageRatio, Range Overkill,
        Wing HitWing, bool OverrideBinding, (string Id, int Weight)[] Modes, uint Total)
    {
        public bool Matches(Unit unit, string key, Victim target, FatalHit hit, bool bound) =>
            (!bound || OverrideBinding) && Includes(Types,target) && MatchesId(Units,key) &&
            MatchesId(Sources,hit.Source) && MatchesId(Weapons,hit.Origin.Weapon) &&
            MatchesId(Warheads,hit.Origin.Warhead) && Includes(Causes,hit.Origin.Cause) &&
            (Projectiles.Length == 0 || hit.Origin.Projectile is {} p && Includes(Projectiles,p)) &&
            Includes(Directions,hit.Direction) && Altitude.Includes(unit.Altitude) &&
            Damage.Includes(hit.Damage) && DamageRatio.Includes(hit.DamageRatio) && Overkill.Includes(hit.Overkill);

        private static bool Includes<T>(T[] choices,T value) =>
            choices.Length == 0 || Array.IndexOf(choices,value) >= 0;
        private static bool MatchesId(string[] choices,string? value) =>
            choices.Length == 0 || (value != null && choices.Contains(value,StringComparer.OrdinalIgnoreCase));

        public string Pick(uint seed)
        {
            uint ticket = seed % Total;
            foreach (var (id,weight) in Modes)
            {
                if (ticket < weight) return id;
                ticket -= (uint)weight;
            }
            throw new InvalidOperationException(Name);
        }
    }

    private static Rule[] _rules = [];

    public static void Load(string? path) =>
        LoadText(path != null && File.Exists(path) ? File.ReadAllText(path) : null);

    internal static string? CurrentText { get; private set; }
    internal static void LoadText(string? text)
    {
        _rules = text == null ? [] : Parse(UnitRules.ParseSections(text));
        CurrentText = text;
    }

    internal static (string?,DeathType?) Resolve(Unit unit, string key, bool flying, bool rotor, uint seed, CrashKind? preview)
    {
        if (!preview.HasValue && unit.LethalHit is {} hit && _rules.Length > 0)
        {
            var kind = flying ? (rotor ? Victim.Rotor : Victim.Fixed) :
                unit.IsAircraft ? Victim.Parked : unit.IsVehicle ? Victim.Vehicle : Victim.Infantry;
            bool bound = DeathTypes.HasBinding(key);
            foreach (var rule in _rules)
            {
                if (!rule.Matches(unit,key,kind,hit,bound)) continue;
                int side = hit.Direction switch { HitDirection.Port => 1, HitDirection.Starboard => -1, _ => 0 };
                unit.HitWingSign = rule.HitWing switch
                {
                    Wing.Near => side, Wing.Far => -side, Wing.Port => 1, Wing.Starboard => -1, _ => 0
                };
                unit.MatchedDeathRule = rule.Name;
                return DeathTypes.Named(rule.Pick(seed));
            }
        }
        return DeathTypes.Resolve(key,flying,rotor,seed,preview);
    }

    private static Rule[] Parse(Dictionary<string,Dictionary<string,string>> ini)
    {
        string section = "DeathConditions";
        InvalidDataException Invalid(string key) => new($"DeathConditions.ini [{section}] {key} 缺失或无效");
        if (!ini.TryGetValue(section,out var row)) throw Invalid(section);

        string[] List(string key)
        {
            if (!row.TryGetValue(key,out var s)) return [];
            var names=s.Split(',',StringSplitOptions.TrimEntries);
            if (names.Any(string.IsNullOrEmpty)) throw Invalid(key);
            return names;
        }
        T[] Select<T>(string key) where T : struct, Enum =>
            List(key).Select(s => Enum.GetNames<T>().Contains(s,StringComparer.OrdinalIgnoreCase)
                ? Enum.Parse<T>(s,true) : throw Invalid(key)).ToArray();
        bool Flag(string key, bool fallback) => row.TryGetValue(key,out var value) ?
            value.ToLowerInvariant() switch
            {
                "yes" or "true" or "1" => true, "no" or "false" or "0" => false, _ => throw Invalid(key)
            } : fallback;
        float Number(string key,float fallback) => !row.ContainsKey(key) ? fallback :
            UnitRules.TryParseFloat(row,key,out var n) && float.IsFinite(n) && n >= 0 ? n : throw Invalid(key);
        Range Bounds(string key)
        {
            var r = new Range(Number("Min"+key,0),Number("Max"+key,float.MaxValue));
            return r.Min <= r.Max ? r : throw Invalid(key);
        }
        void CheckKeys(string allowed)
        {
            var names = allowed.Split(' ');
            foreach (var key in row.Keys)
                if (!names.Contains(key,StringComparer.OrdinalIgnoreCase)) throw Invalid(key);
        }

        CheckKeys("Enabled Order");
        if (!Flag("Enabled",true)) return [];
        var order=List("Order");
        if (order.Length == 0 || order.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=order.Length)
            throw Invalid("Order");
        var result = new List<Rule>();
        foreach (var name in order)
        {
            section=name;
            if (!ini.TryGetValue(section,out row)) throw Invalid(section);
            CheckKeys("Enabled Type Unit Source Weapon Warhead Projectile Cause Direction HitWing OverrideBinding Modes " +
                "MinAltitude MaxAltitude MinDamage MaxDamage MinDamageRatio MaxDamageRatio MinOverkill MaxOverkill");
            if (!Flag("Enabled",true)) continue;
            var types=Select<Victim>("Type");
            var wings=Select<Wing>("HitWing");
            if (types.Length == 0) throw Invalid("Type");
            if (wings.Length > 1) throw Invalid("HitWing");
            var modes=new List<(string,int)>();
            uint total=0;
            foreach (string entry in List("Modes"))
            {
                var pair=entry.Split(':',StringSplitOptions.TrimEntries);
                int weight=1;
                if (pair.Length > 2 || !DeathTypes.Contains(pair[0]) ||
                    (pair.Length == 2 && !int.TryParse(pair[1],NumberStyles.None,CultureInfo.InvariantCulture,out weight)) ||
                    weight <= 0 || (uint)weight > uint.MaxValue-total) throw Invalid("Modes "+entry);
                modes.Add((pair[0],weight));
                total += (uint)weight;
            }
            if (total == 0) throw Invalid("Modes");
            result.Add(new Rule(name,types,List("Unit"),List("Source"),List("Weapon"),List("Warhead"),
                Select<ProjectileKind>("Projectile"),Select<DeathCause>("Cause"),Select<HitDirection>("Direction"),
                Bounds("Altitude"),Bounds("Damage"),Bounds("DamageRatio"),Bounds("Overkill"),
                wings.FirstOrDefault(),Flag("OverrideBinding",false),modes.ToArray(),total));
        }
        return result.ToArray();
    }
}
