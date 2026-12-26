using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Nex.Core;

public enum DeathEvent
{
    OnDeath, OnFallStart, OnPartDetach, OnAltitude, OnFirstContact, OnBounce, OnSlide,
    OnImpact, OnWaterEntry, OnWreck, OnWreckExpire
}

#if NEX_BETA
internal enum DeathSurfaceEffect { Dust, Splash, ClearDecoration }

internal sealed record DeathEventRule
{
    internal required DeathEvent Trigger;
    internal required int Seed;
    internal required string[] Types;
    internal required string[] Units;
    internal required string[] Conditions;
    internal AirPart? Part;
    internal int? Bounce;
    internal float Altitude, MinHeight, MaxHeight, MinEnergy, MaxEnergy, Chance;
    internal bool? KillerAlive;
    internal float Delay, Interval;
    internal int Count;
    internal required DeathAction Action;
    internal string? Sound, SpawnUnit;
    internal int SpawnRadius;
    internal AirPart? Detach;
    internal EffectKind? Particles;
    internal int ParticleCount;
    internal float ParticleSpeed, ParticleLift, ParticleSpin;
    internal DeathSurfaceEffect? Surface;
    internal SplashTier SplashTier;
    internal bool? LeaveWreck;
    internal bool ReleasePassengers, FollowSlide, FollowFall;

    internal bool Matches(Unit u) =>
        (Types.Length==0 || Types.Contains(u.DeathTypeId,StringComparer.OrdinalIgnoreCase)) &&
        (Conditions.Length==0 || Conditions.Contains(u.MatchedDeathRule,StringComparer.OrdinalIgnoreCase)) &&
        (Units.Length==0 || Units.Contains(u.Type,StringComparer.OrdinalIgnoreCase));
}

// 一节代表一个动作组合。解析整表成功后才替换活动配置，已开始的死亡过程持有原来的规则。
public static class DeathEvents
{
    private static DeathEventRule[] _rules = [];
    internal static bool SuppressWaterImpactAnimations { get; private set; }
    internal static string CurrentText { get; private set; } = "";
    public static IEnumerable<string> Animations => _rules.Select(r=>r.Action.Animation)
        .OfType<string>().Where(n=>n is not ("Impact" or "Explosion")).Distinct(StringComparer.OrdinalIgnoreCase);

    internal static DeathEventRule[] Bind(Unit unit) =>
        _rules.Length==0 ? [] : _rules.Where(r=>r.Matches(unit)).ToArray();

    public static void Load(string? path) => LoadText(path!=null && File.Exists(path) ? File.ReadAllText(path) : "");

    internal static void LoadText(string ini)
    {
        var next = new List<DeathEventRule>();
        bool suppressWater = false;
        foreach (var (section,row) in UnitRules.ParseSections(ini))
        {
            InvalidDataException Invalid(string field) => new($"DeathEvents.ini [{section}] {field} 无效");
            string? Take(string key)
            {
                if (!row.Remove(key,out var raw)) return null;
                if (raw.Length==0) throw Invalid(key);
                return raw;
            }
            string[] Pool(string key)
            {
                string? value = Take(key);
                if (value is null or "*") return [];
                var ids = value.Split(',',StringSplitOptions.TrimEntries);
                if (ids.Any(string.IsNullOrEmpty)) throw Invalid(key);
                return ids;
            }
            T? Choice<T>(string key) where T:struct,Enum
            {
                if (Take(key) is not {} text) return null;
                if (!Enum.TryParse<T>(text,true,out var value) || !value.ToString().Equals(text,StringComparison.OrdinalIgnoreCase))
                    throw Invalid(key);
                return value;
            }
            float Number(string key,float fallback=0,float min=0,float max=float.MaxValue)
            {
                if (Take(key) is not {} text) return fallback;
                if (!float.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out float number) ||
                    !float.IsFinite(number) || number<min || number>max) throw Invalid(key);
                return number;
            }
            int Integer(string key,int fallback,int min,int max)
            {
                if (Take(key) is not {} text) return fallback;
                if (!int.TryParse(text,NumberStyles.Integer,CultureInfo.InvariantCulture,out int number) ||
                    number<min || number>max) throw Invalid(key);
                return number;
            }
            bool? Flag(string key) => Take(key)?.ToLowerInvariant() switch
            {
                "yes" or "true" or "1"=>true,
                "no" or "false" or "0"=>false,
                null=>null,
                _=>throw Invalid(key)
            };
            if (section.Equals("DeathEvents",StringComparison.OrdinalIgnoreCase))
            {
                suppressWater=Flag("SuppressWaterImpactAnimations")??false;
                if (row.Count>0) throw Invalid(row.Keys.First());
                continue;
            }
            if (Flag("Enabled")==false) continue;
            int seed=0;
            foreach (var c in section) seed=unchecked(seed*31+char.ToUpperInvariant(c));
            var trigger=Choice<DeathEvent>("Trigger") ?? throw Invalid("Trigger");
            var r = new DeathEventRule
            {
                Trigger=trigger, Seed=seed, Types=Pool("Types"), Units=Pool("Units"), Conditions=Pool("Conditions"),
                Part=Choice<AirPart>("Part"), Bounce=row.ContainsKey("Bounce") ? Integer("Bounce",1,1,int.MaxValue) : null,
                Altitude=Number("Altitude",-1), MinHeight=Number("MinHeight"), MaxHeight=Number("MaxHeight",float.MaxValue),
                MinEnergy=Number("MinEnergy"), MaxEnergy=Number("MaxEnergy",float.MaxValue),
                KillerAlive=Flag("KillerAlive"), Chance=Number("Chance",1,0,1),
                Delay=Number("Delay"), Interval=Number("Interval"), Count=Integer("Count",1,1,1024),
                Action=new DeathAction
                {
                    Animation=Take("Animation"), Weapon=Take("Weapon"), Target=Choice<DeathTarget>("Target"),
                    Duration=Number("Duration",2.4f,float.Epsilon), Size=Number("Size",1,float.Epsilon),
                    Scale=row.ContainsKey("Scale") ? Number("Scale",1,float.Epsilon) : null, SpeedScale=Number("SpeedScale")
                },
                Sound=Take("Sound"), SpawnUnit=Take("SpawnUnit")?.ToLowerInvariant(),
                SpawnRadius=Integer("SpawnRadius",3,0,64), Detach=Choice<AirPart>("Detach"),
                ReleasePassengers=Flag("ReleasePassengers")==true, LeaveWreck=Flag("LeaveWreck"),
                FollowSlide=Flag("FollowSlide")==true, FollowFall=Flag("FollowFall")==true,
                Particles=Choice<EffectKind>("Particles"), ParticleCount=Integer("ParticleCount",1,1,1024),
                ParticleSpeed=Number("ParticleSpeed",1), ParticleLift=Number("ParticleLift",1),
                ParticleSpin=Number("ParticleSpin",1,-float.MaxValue),
                Surface=Choice<DeathSurfaceEffect>("SurfaceEffect"), SplashTier=Choice<SplashTier>("SplashTier") ?? SplashTier.Shell
            };
            if (row.Count>0) throw Invalid(row.Keys.First());
            if ((r.Altitude>=0)!=(trigger==DeathEvent.OnAltitude) || r.MinHeight>r.MaxHeight ||
                r.MinEnergy>r.MaxEnergy || r.Part!=null && trigger!=DeathEvent.OnPartDetach ||
                r.Bounce!=null && trigger!=DeathEvent.OnBounce) throw Invalid("触发条件");
            if (r.Particles is not (null or EffectKind.WingShard or EffectKind.Casing)) throw Invalid("Particles");
            if (r.FollowSlide && trigger!=DeathEvent.OnSlide) throw Invalid("FollowSlide");
            if (r.FollowFall && trigger!=DeathEvent.OnFallStart) throw Invalid("FollowFall");
            if (r.SpawnUnit!=null && UnitRules.Get(r.SpawnUnit)==null && InfantryRules.Get(r.SpawnUnit)==null)
                throw Invalid("SpawnUnit "+r.SpawnUnit);
            if (r.ReleasePassengers && (trigger!=DeathEvent.OnDeath || r.Delay>0 || r.Count!=1))
                throw Invalid("ReleasePassengers 需立即在 OnDeath 执行");
            if (r.LeaveWreck!=null && (trigger is not (DeathEvent.OnDeath or DeathEvent.OnImpact) || r.Delay>0 || r.Count!=1))
                throw Invalid("LeaveWreck 需立即在 OnDeath 或 OnImpact 执行");
            if (r.Action.Animation==null && r.Action.Weapon==null && r.Sound==null && r.SpawnUnit==null &&
                r.Particles==null && r.Surface==null && !r.ReleasePassengers && r.LeaveWreck==null && r.Detach==null)
                throw Invalid("缺少动作");
            if ((r.Action.Weapon==null)!=(r.Action.Target==null) ||
                r.Action.Target==DeathTarget.ImpactPosition && trigger is not (DeathEvent.OnImpact or DeathEvent.OnWreck or DeathEvent.OnWreckExpire))
                throw Invalid("Target");
            if (r.Action.Weapon!=null && WeaponRules.Get(r.Action.Weapon) is not { Damage:>=0 })
                throw Invalid("Weapon "+r.Action.Weapon);
            next.Add(r);
        }
        _rules = next.ToArray();
        SuppressWaterImpactAnimations = suppressWater;
        CurrentText = ini;
    }
}
#endif
