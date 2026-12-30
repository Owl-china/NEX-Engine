#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;

namespace Nex.Core;

/// <summary>The simulation uses unit feet. Water mesh vertices use tile corners, half a tile away.</summary>
public sealed class SeaGyre(Vector2 center, NavalRules rules)
{
    public Vector2 Origin { get; } = center;
    public Vector2 Center { get; internal set; } = center;
    internal const float SurfaceOffset=.5f;
    public Vector2 SurfaceCenter => Center + new Vector2(SurfaceOffset);
    public NavalRules Rules { get; internal set; } = rules;
    public float Strength {get;internal set;}=1;
    public int Affected {get;internal set;}
    public int Captured {get;internal set;}
    // Black-eye texture coordinates are measured along the two isometric diagonals.
    public float Scale { get; } = 17.5f / (1.41421356f * rules.Radius);
    public Vector2 Local(Vector2 vertex)
    {
        var r=(vertex-SurfaceCenter)*Scale;
        return new(r.X-r.Y,r.X+r.Y);
    }
    internal static bool Touches(float x,float y,float radius)
    {
        float dx=Max(0,Abs(x)-.5f),dy=Max(0,Abs(y)-.5f);
        return dx*dx+dy*dy<=radius*radius;
    }
    public bool TouchesCell(int x,int y)=>Touches(x+.5f-SurfaceCenter.X,y+.5f-SurfaceCenter.Y,Rules.Radius);
}

public sealed partial class WaterDepthMap
{
    public SeaGyre? Gyre { get; internal set; }
    public GyreCycle? Gyres {get;private set;}
    public void SetGyre(Vector2 center,NavalRules rules)
    {
        Gyres=null;
        Gyre=new(center,rules);
    }

    public void StartGyres(GameWorld world,NavalRules rules,bool[]? cells,Vector2? fixedPoint,
                           Func<int,int,bool>? inland=null,Func<int,int,bool>? reserved=null)
    {
        Gyres=null;
        Gyre=null;
        if(!rules.Spawn.Enabled)return;
        if(rules.Spawn.Randomize)
        {
            Gyres=new GyreCycle(world,this,rules,cells,inland,reserved);
            return;
        }
        if(fixedPoint is not {} p || !world.Vortex.Suitable(world,p,true))return;
        int x=(int)p.X,y=(int)p.Y;
        if(cells!=null && !cells[y*world.Width+x] || inland?.Invoke(x,y)==true ||
           KindAt(x,y)==WaterKind.None || this[x,y].Pond || Speed(x,y,MarineAccess.LargeShip)<=0)return;
        SetGyre(p,rules);
    }
    // Studio swaps the entire binding between simulation steps. Only a change to
    // placement or radius invalidates the candidate mask and lifetime of the old eye.
    public void RebindGyres(GameWorld world,NavalRules naval,bool replace,bool drift,bool force)
    {
        if(replace || force)
            foreach(var unit in world.Units)unit.CurrentContact=null;
        if(replace)
        {
            Gyres=null;
            Gyre=null;
            return;
        }
        if(Gyre is {} eye)eye.Rules=naval;
        Gyres?.Rebind(world,naval,drift);
    }

    internal void TickGyres(GameWorld world,float dt)
    {
        Gyres?.Step(world,this,dt);
        if(Gyre is {} eye)eye.Affected=eye.Captured=0;
    }
}

public sealed partial class Unit
{
    public Displacement Ship { get; private set; }
    internal GyreContact? CurrentContact;
    public float GyreStrength => CurrentContact?.Strength ?? 0;
    public float GyreExposure => CurrentContact?.Seconds ?? 0;
    public bool InGyreCore => CurrentContact?.Inside ?? false;
    public bool LostInGyre { get; internal set; }
    public SeaGyre? LossSite {get;internal set;}
    public Vector2 LossEye=>LossSite?.SurfaceCenter??default;
    public bool SankOnDeck { get; private set; }
}

// Allocate only for hulls inside a current. No per-frame list, map search or zeroing distant units.
internal sealed class GyreContact(float response)
{
    public readonly float Mobility=response;
    public float SpeedFactor;
    public bool Inside;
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
        if (!rules.Enabled || gyre.Strength<=0 || square>=rules.Radius*rules.Radius || ship.IsDead || ship.IsLoaded ||
            ship.IsAircraft || ship.IsAirTarget || ship.MovementControlled || ship.BeingErased || ship.PhaseDelay>0 ||
            ship.IsDeployed || ship.IsDeployTransactional || ship.IsFlipped || ship.Suspended ||
            (ship.IsHovering && !rules.AffectHover) || (ship.IsSubmerged && !rules.AffectSubmerged) ||
            (ship.Disabled && !rules.AffectDisabled) || TerrainAt((int)ship.X,(int)ship.Y)!=TerrainType.Water)
        {
            ship.CurrentContact=null;
            return;
        }
        var profile=rules[ship.Ship.Class];
        var state=ship.CurrentContact ??= new(MotionKinematics.Mobility(rules.MediumAt,ship.Ship.Weight,rules.Inertia));
        float d=Sqrt(square);
        Vector2 normal=d>.0001f ? offset/d : Vector2.UnitX;
        float strength=Math.Clamp((rules.Radius-d)/(rules.Radius-rules.Capture+.0001f),0,1);
        state.Strength=MotionKinematics.Smooth(strength)*gyre.Strength;
        state.Thrust=float.Lerp(1,profile.Thrust,state.Strength);
        // Fade the radial component at a stable orbit. Use a tangential velocity instead of
        // rotating coordinates directly: collision, the coast and other hulls still block the pull.
        float radial=MotionKinematics.RadialGain(d,rules.Orbit,rules.Core);
        float spin=MotionKinematics.SwirlGain(d,rules.Core);
        // Smooth speed in the rotating frame. Retaining last tick's world direction would
        // throw light boats into a stable orbit outside the eye at high angular velocity.
        float drift=state.Strength*state.Mobility;
        // Only a powered course out of the eye can oppose the current. Disabled engines,
        // a stop order and the zero-thrust classes get no assistance.
        if (profile.Thrust>0 && !ship.Disabled && ship.State==UnitState.Moving &&
            Vector2.DistanceSquared(new(ship.GoalX,ship.GoalY),gyre.Center)>rules.Core*rules.Core)
            drift*=1-profile.Thrust*rules.Helm;
        state.SpeedFactor=float.Lerp(state.SpeedFactor,drift,MotionKinematics.DecayBlend(rules.Response*dt));
        // At the eye match the rate of turn to the helm. A restrained heavy cruiser
        // must not yaw back and forth as the current crosses the stern.
        float around=rules.Swirl*spin*state.SpeedFactor;
        if (d<rules.Core)
            around=float.Lerp(Min(around,profile.TurnRate*d),around,Math.Clamp((d-rules.Orbit)/(rules.Core-rules.Orbit),0,1));
        var flow=MotionKinematics.Polar(normal,-rules.Pull*radial*state.SpeedFactor,around);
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
        bool inside=Vector2.DistanceSquared(new(ship.X,ship.Y),gyre.Center)<=rules.Core*rules.Core;
        gyre.Affected++;
        state.Inside=inside;
        if(inside)gyre.Captured++;
        if (profile.SinkAfter<=0) return;
        state.Seconds=inside ? state.Seconds+dt*gyre.Strength : Max(0,state.Seconds-rules.Release*dt);
        if (state.Seconds<profile.SinkAfter || ship.IsInvulnerable) return;
        DamageUnit(ship,ship.Hp,null,new DamageOrigin(DeathCause.Whirlpool,(gyre.Center.X,gyre.Center.Y)));
        if(ship.IsDead)
        {
            ship.LostInGyre=true;
            ship.LossSite=gyre;
            gyre.Affected--;
            gyre.Captured--;
        }
    }
}
#endif
