#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;

namespace Nex.Core;

/// <summary>The simulation uses unit feet. Water mesh vertices use tile corners, half a tile away.</summary>
public sealed class SeaGyre(Vector2 center, NavalRules rules)
{
    public Vector2 Center { get; } = center;
    public Vector2 SurfaceCenter { get; } = center + new Vector2(.5f);
    public NavalRules Rules { get; } = rules;
    // Black-eye texture coordinates are measured along the two isometric diagonals.
    public float Scale { get; } = 17.5f / (1.41421356f * rules.Radius);
    public Vector2 Local(Vector2 vertex)
    {
        var r=(vertex-SurfaceCenter)*Scale;
        return new(r.X-r.Y,r.X+r.Y);
    }
    public bool TouchesCell(int x,int y)
    {
        float dx=Max(0,Abs(x-Center.X)-.5f),dy=Max(0,Abs(y-Center.Y)-.5f);
        return dx*dx+dy*dy <= Rules.Radius*Rules.Radius;
    }
}

public sealed partial class WaterDepthMap
{
    public SeaGyre? Gyre { get; private set; }
    public void SetGyre(Vector2 center,NavalRules rules) => Gyre=new(center,rules);
}

public sealed partial class Unit
{
    public Displacement Ship { get; private set; }
    internal GyreContact? CurrentContact;
    public float GyreStrength => CurrentContact?.Strength ?? 0;
    public float GyreExposure => CurrentContact?.Seconds ?? 0;
    public bool LostInGyre { get; internal set; }
    public bool SankOnDeck { get; private set; }
}

// Allocate only for hulls inside a current. No per-frame list, map search or zeroing distant units.
internal sealed class GyreContact(float response)
{
    public readonly float Mobility=response;
    public float SpeedFactor;
    public float Thrust=1, Seconds, Strength;
}

public sealed partial class GameWorld
{
    private void StepSeaGyre(Unit ship, SeaGyre gyre, float dt)
    {
        var rules=gyre.Rules;
        var at=new Vector2(ship.X,ship.Y);
        var offset=at-gyre.Center;
        float square=offset.LengthSquared();
        if (!rules.Enabled || square>=rules.Radius*rules.Radius || ship.IsDead || ship.IsLoaded ||
            ship.IsAircraft || ship.IsAirTarget || ship.MovementControlled || ship.BeingErased || ship.PhaseDelay>0 ||
            ship.IsDeployed || ship.IsDeployTransactional || ship.IsFlipped || ship.Suspended ||
            (ship.IsHovering && !rules.AffectHover) || (ship.IsSubmerged && !rules.AffectSubmerged) ||
            (ship.Disabled && !rules.AffectDisabled) || TerrainAt((int)ship.X,(int)ship.Y)!=TerrainType.Water)
        {
            ship.CurrentContact=null;
            return;
        }
        var profile=rules[ship.Ship.Class];
        var state=ship.CurrentContact ??= new(Pow(rules.MediumAt/ship.Ship.Weight,rules.Inertia));
        float d=Sqrt(square);
        Vector2 normal=d>.0001f ? offset/d : Vector2.UnitX;
        var tangent=new Vector2(-normal.Y,normal.X);
        float strength=Math.Clamp((rules.Radius-d)/(rules.Radius-rules.Capture+.0001f),0,1);
        state.Strength=strength*strength*(3-2*strength);
        state.Thrust=float.Lerp(1,profile.Thrust,state.Strength);
        // Fade the radial component at a stable orbit. Use a tangential velocity instead of
        // rotating coordinates directly: collision, the coast and other hulls still block the pull.
        float target=rules.Orbit;
        float radial=Math.Clamp((d-target)/rules.Core,-1,1);
        float spin=Min(1,d/rules.Core);
        // Smooth speed in the rotating frame. Retaining last tick's world direction would
        // throw light boats into a stable orbit outside the eye at high angular velocity.
        float drift=state.Strength*state.Mobility;
        // Only a powered course out of the eye can oppose the current. Disabled engines,
        // a stop order and the zero-thrust classes get no assistance.
        if (profile.Thrust>0 && !ship.Disabled && ship.State==UnitState.Moving &&
            Vector2.DistanceSquared(new(ship.GoalX,ship.GoalY),gyre.Center)>rules.Core*rules.Core)
            drift*=1-profile.Thrust*rules.Helm;
        state.SpeedFactor=float.Lerp(state.SpeedFactor,drift,1-Exp(-rules.Response*dt));
        // At the eye match the rate of turn to the helm. A restrained heavy cruiser
        // must not yaw back and forth as the current crosses the stern.
        float around=rules.Swirl*spin*state.SpeedFactor;
        if (d<rules.Core)
            around=float.Lerp(Min(around,profile.TurnRate*d),around,Math.Clamp((d-rules.Orbit)/(rules.Core-rules.Orbit),0,1));
        var flow=around*tangent-rules.Pull*radial*state.SpeedFactor*normal;
        var step=flow*dt;
        // Substeps prevent an unusually fast light hull from tunnelling through a narrow bank.
        int pieces=Math.Max(1,(int)Ceiling(step.Length()/.25f));
        step/=pieces;
        for(int i=0;i<pieces;i++)
        {
            var from=new Vector2(ship.X,ship.Y);
            var to=from+step;
            if (step==default || !Vortex.OnMap(this,to) || TerrainAt((int)to.X,(int)to.Y)!=TerrainType.Water ||
                !TryDrift(ship,from,step))
            {
                state.SpeedFactor=0;
                break;
            }
        }
        if ((ship.State!=UnitState.Moving || state.Thrust<=0) && flow.LengthSquared()>.0001f)
        {
            float yaw=IEEERemainder(Atan2(flow.Y,flow.X)-ship.BodyAngle,Tau);
            float turn=profile.TurnRate*dt*state.Strength;
            ship.SetBodyAngle(IEEERemainder(ship.BodyAngle+Math.Clamp(yaw,-turn,turn),Tau));
        }
        if (profile.SinkAfter<=0) return;
        var final=new Vector2(ship.X,ship.Y);
        state.Seconds=Vector2.DistanceSquared(final,gyre.Center)<=rules.Core*rules.Core
            ? state.Seconds+dt : Max(0,state.Seconds-rules.Release*dt);
        if (state.Seconds<profile.SinkAfter || ship.IsInvulnerable) return;
        DamageUnit(ship,ship.Hp,null,new DamageOrigin(DeathCause.Whirlpool,(gyre.Center.X,gyre.Center.Y)));
        ship.LostInGyre=ship.IsDead;
    }
}
#endif
