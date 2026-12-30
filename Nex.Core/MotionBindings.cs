#if NEX_BETA
using System;
using System.Collections.Generic;
using Row = System.Collections.Generic.Dictionary<string,string>;
using Table = System.Collections.Generic.Dictionary<string,System.Collections.Generic.Dictionary<string,string>>;

namespace Nex.Core;

/// <summary>Names are projectile ids, fired weapon ids, and runtime unit ids respectively.
/// The four namespaces stay separate even when an actor and a projectile share a name.</summary>
public static class MotionBindings
{
    internal sealed record Flight(MotionPlan Plan, float Lifetime, float LaunchHeight,
        float Sweep, float HitRadius, bool Interceptable, float SampleTime);
    internal sealed record Action(string Path, float Seconds, bool Airborne, float Distance,
        float Range, float Cooldown, bool Splash, bool FriendlyFire, bool CenterOnImpact, float AreaRadius, int MaxTargets)
    {
        // A remote cast never lifts the caster. Only the selected recipients need that permission.
        internal bool LiftsCaster => AreaRadius <= 0 && Airborne;
    }
    internal sealed record Defense(float Radius, float Cooldown);
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    private static readonly Table Layers = new(Names);
    private static readonly Dictionary<string,float> Weights = new(Names);

    // Velocity resistance is independent of damage, cargo capacity and targeting.
    internal static float WeightFor(Unit unit) =>
        Weights.TryGetValue(unit.ProfileType, out float weight) ? weight :
        unit.Ship.Class != ShipClass.None ? unit.Ship.Weight : unit.IsVehicle ? unit.Weight : 1f;
    private static readonly Dictionary<string,Flight> Flights = new(Names);
    private static readonly Dictionary<string,Action> Impacts = new(Names);
    private static readonly Dictionary<string,Action> Skills = new(Names);
    private static readonly Dictionary<string,Defense> Defenses = new(Names);

    public static bool HasPath(string? projectile) => projectile != null && Flights.ContainsKey(projectile);
    internal static Flight? ForProjectile(string? id) => id == null ? null : Flights.GetValueOrDefault(id);
    internal static Action? Impact(string? id) => id == null ? null : Impacts.GetValueOrDefault(id);
    internal static Action? Skill(string type) => Skills.GetValueOrDefault(type);
    internal static Defense? Interceptor(string type) => Defenses.GetValueOrDefault(type);
    internal static bool HasInterceptors => Defenses.Count != 0;

    public static void Reset()
    {
        Layers.Clear();
        Weights.Clear();
        Flights.Clear();
        Impacts.Clear();
        Skills.Clear();
        Defenses.Clear();
        MotionPaths.Reset();
    }

    public static void Apply(Table sections)
    {
        MotionPaths.Apply(sections);
        foreach (var (name, fields) in sections)
        {
            bool binding = name.StartsWith("Motion.",StringComparison.OrdinalIgnoreCase);
            foreach (var (key,value) in fields)
            {
                if (!binding && !key.StartsWith("Motion.",StringComparison.OrdinalIgnoreCase)) continue;
                if (!Layers.TryGetValue(name,out var row)) Layers[name] = row = new(Names);
                row[key] = value.Trim();
            }
        }
        // Compile again after each layer so forward references and overrides have identical semantics.
        Flights.Clear();
        Impacts.Clear();
        Skills.Clear();
        Defenses.Clear();
        Weights.Clear();
        if (Layers.TryGetValue("Motion.Weights", out var weights))
            foreach (var id in weights.Keys)
                if (UnitRules.TryParseFloat(weights, id, out float number) && number is >= .01f and <= 256)
                    Weights[id] = number;
        ReadMap("Motion.Projectiles", (id, path, row) =>
        {
            if (MotionPaths.Get(path) is not {} plan) return;
            Flights[id] = new(plan, Value(row,"FlightTime",0,0,300), Value(row,"LaunchHeight",-1,0,256),
                Value(row,"CollisionRadius",-1,0,16), Value(row,"HitRadius",-1,0,16),
                Flag(row,"Interceptable"), Value(row,"SampleTime",0,0,1));
        });
        ReadMap("Motion.Impacts",(id,path,row)=> BindAction(Impacts,id,path,row));
        ReadMap("Motion.Skills",(id,path,row)=> BindAction(Skills,id,path,row));
        ReadMap("Motion.Interceptors",(id,_,row)=>
        {
            var radius = Value(row,"Range",0,0,256);
            if (radius > 0) Defenses[id] = new(radius,Value(row,"Cooldown",0,0,3600));
        });
    }

    private static void BindAction(Dictionary<string,Action> actions,string id,string path,Row row)
    {
        if (MotionPaths.Get(path) == null) return;
        float time = Value(row,"TimeLimit",0,0,300);
        if (time <= 0) return;
        // Invalid area settings must not turn a remote force into a self-cast dash.
        float area = row.ContainsKey("Motion.AreaRadius") ? Value(row,"AreaRadius",-1,0,256) : 0;
        float cap = row.ContainsKey("Motion.MaxTargets") ? Value(row,"MaxTargets",-1,1,65536) : 65536;
        if (area < 0 || cap < 1 || cap != (int)cap) return;
        actions[id] = new(path,time,Flag(row,"Airborne"), Value(row,"Distance",0,-256,256),
            Value(row,"Range",0,0,256), Value(row,"Cooldown",0,0,3600),
            Flag(row,"Splash"), Flag(row,"FriendlyFire"),
            Flag(row,"CenterOnImpact"), area, (int)cap);
    }

    private static void ReadMap(string name, System.Action<string,string,Row> read)
    {
        if (!Layers.TryGetValue(name,out var bindings)) return;
        foreach (var (id,path) in bindings)
            if (!Names.Equals(path,"none") && Layers.TryGetValue(path,out var row)) read(id,path,row);
    }

    private static float Value(Row row,string key,float fallback,float min,float max) =>
        UnitRules.TryParseFloat(row,"Motion."+key,out var value) && value>=min && value<=max ? value : fallback;
    private static bool Flag(Row row,string key) =>
        UnitRules.TryParseFlag(row,"Motion."+key,out bool enabled) && enabled;
}
#endif
