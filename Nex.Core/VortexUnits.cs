#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using static System.MathF;

namespace Nex.Core;

public enum VortexContact { Lift, Drop, Burn, Tree, Cover, Ash, Eject }
public readonly record struct VortexImpact(VortexContact Kind,WeatherType Source,Vector2 Point,
    float Power,float Height=0,int Object=-1,float Life=0)
{
    public VortexLanding Landing { get; init; }
    public bool FatalCapture { get; init; }
}

public sealed partial class Unit
{
    internal VortexFlight? CarriedByWind,SettlingByWind;
    // 不消耗战斗随机数。相同对局可重放，同一辆车再次被抛出也会重新取样。
    internal uint VortexSample(int generation,float seconds) =>
        Hash(Id,unchecked(generation*397 ^ BitConverter.SingleToInt32Bits(seconds)));
    internal VortexHeat Exposure;
    internal float WindRecovery,LastLift;
    internal VortexSlip Slip;
    internal bool ReducedToAsh => !IsVehicle && Exposure.AshOnDeath && LethalHit?.Origin.Cause==DeathCause.FireWhirl;
    internal bool LostInVortex => LethalHit?.Origin.Cause==DeathCause.VortexCapture;
    internal bool SkipGroundBody => LostInVortex || ReducedToAsh;
    public WeatherType VortexSource=>CarriedByWind?.Source??WeatherType.Clear;
    public bool LiftedByVortex => CarriedByWind!=null && !IsDead;
    public float VortexHeight => LiftedByVortex ? CarriedByWind!.LocalHeight(this) : 0;
    public float RenderWindHeight(float fraction) =>
        LiftedByVortex ? float.Lerp(LastLift,VortexHeight,fraction) : RenderMotionHeight(fraction);
    public float VortexTumble => LiftedByVortex ? CarriedByWind!.Tumble : 0;
    // 飞机直接写入飞行姿态，模型和武器均使用实际航高，不能叠加地面载具的升程。
    private VortexFlight? WindPose => IsDead || IsAircraft ? null : CarriedByWind ?? SettlingByWind;
    public bool RightingAfterVortex => SettlingByWind!=null && !IsDead;
    public VortexPose RenderVortexPose(float fraction) => WindPose?.RenderPose(fraction) ?? RenderMotionPose(fraction);
    public float VortexYaw => WindPose?.Yaw ?? 0;
    public float VortexPitch => WindPose?.Pitch ?? 0;
    public float VortexRoll => WindPose?.Roll ?? 0;
    public float VortexLean { get; internal set; }
    public float VortexFire => IsDead ? 0 : IsAircraft ? CarriedByWind?.AirFire??0 :
        IsVehicle ? Sqrt(Exposure.Level) : Exposure.Level;
}

public sealed partial class GameWorld
{
    private bool _windRecovery;
    private readonly List<VortexImpact> _vortexImpacts=new();
    public IReadOnlyList<VortexImpact> VortexImpacts => _vortexImpacts;

    private bool CanTouch(Unit u,VortexTuning f)
    {
        if(u.IsAircraft || u.IsAirTarget || u.IsSubmerged || u.IsDockedOnCarrier || u.IsSpawned) return false;
        if(u.IsNaval && (!u.IsHovering || TerrainAt((int)u.X,(int)u.Y)==TerrainType.Water)) return f.SurfaceShips;
        return u.IsVehicle ? f.Vehicles : f.Infantry;
    }

    private Vector2 FindFooting(Unit u,VortexFlight flight) =>
        FindFooting(u,flight.Target,flight.Start,flight.LandingSearch);

    private void MoveCarried(Unit u,VortexFlight flight,float dt)
    {
        u.LastLift=flight.Height;
        bool falling=flight.Falling,landed=flight.Step(VortexFor(flight.Source),dt,u,MatchSeconds);
        if (!falling && flight.Falling && !landed)flight.LandAt(FindFooting(u,flight));
        if(!landed)
        {
            var q=flight.Position;
            if(!Vortex.OnMap(this,q))q=flight.SlideOnBoundary(this,new(u.X,u.Y));
            u.SetPosition(q.X,q.Y);
            return;
        }
        var at=FindFooting(u,flight);
        u.CarriedByWind=null;
        u.LastLift=0;
        u.WindRecovery=MatchSeconds+flight.Recovery;
        SettleUnit(u,at);
        bool crash=flight.ExplodesOnLanding;
        float damage=crash ? Max(u.Hp,flight.Damage) : flight.Damage;
        _vortexImpacts.Add(new(VortexContact.Drop,flight.Source,at,damage,0,u.Id){Landing=flight.Landing});
        if(damage>0)DamageUnit(u,damage,null,new DamageOrigin(DeathCause.VortexImpact,(at.X,at.Y)));
        if(u.IsDead)
        {
            // 有自爆弹头或自定义死亡事件时沿用原单位效果，不制造第二次爆炸或额外范围伤害。
            if(crash && u.ActiveDeath==null && !(u.DeathExplosionDamage>0 && u.DeathExplosionRadius>0))
                _effects.Add(new Effect(EffectKind.Explosion,at.X,at.Y,flight.CrashSize,flight.CrashSeconds)
                    { VisualOnly=true });
            return;
        }
        flight.TransferHeading(u);
        // 回正只改变模型姿态，触地当步即恢复占格和控制。
        if(flight.Landing!=VortexLanding.None)
        {
            flight.BeginRighting();
            u.SettlingByWind=flight;
        }
        // 同一步内可能有多辆车落地，后落的车辆必须看到这个落点已经被占用。
        AddUnitToBuckets(u);
    }

    private void StepVortexUnits(float dt)
    {
        _vortexImpacts.Clear();
        if(!Vortex.HasForce && !SecondVortex.HasForce && !_windRecovery && _windLosses.Count==0)return;
        _windRecovery=false;
        bool dual=SecondVortex.HasForce;
        // 已经阵亡的步兵只剩空中动作，仍占用本次风柱的携带名额。
        AdvanceWindLosses(dt);
        int firstHeld=0,secondHeld=0;
        if(Vortex.HasForce || dual)
        {
            foreach(var loss in _windLosses)
                if(dual && loss.Source==SecondVortex.Type)secondHeld++;else firstHeld++;
            foreach(var carried in _units)
                if(carried.LiftedByVortex)
                {
                    if(dual && carried.VortexSource==SecondVortex.Type)secondHeld++;else firstHeld++;
                }
        }
        foreach(var u in _units)
        {
            if(u.IsDead || u.IsLoaded)
            {
                u.CarriedByWind=u.SettlingByWind=null;
                u.Exposure=default;
                u.VortexLean=0;
                u.Slip=default;
                continue;
            }
            if(u.IsAircraft)
            {
                StepWindAircraft(u,dt,ref firstHeld,ref secondHeld);
                _windRecovery|=u.LiftedByVortex;
                continue;
            }
            if(u.SettlingByWind is {} settling && settling.AdvanceRighting(dt))u.SettlingByWind=null;
            var point=new Vector2(u.X,u.Y);
            var field=u.CarriedByWind is {} hold ? VortexFor(hold.Source):VortexAt(point);
            var tuning=field.HasForce ? field.Profile!.Impact : null;
            ref int held=ref (field==SecondVortex ? ref secondHeld:ref firstHeld);
            if(tuning==null && u.CarriedByWind==null && u.SettlingByWind==null && !u.Exposure.Active && u.VortexLean==0 && !u.Slip.Moving)continue;
            float distance=tuning!=null ? Vector2.Distance(point,field.Center) : float.MaxValue;
            float local=tuning!=null && distance<tuning.ForceRadius && CanTouch(u,tuning)
                ? field.ForceAt(distance) : 0;
            float weight=local>0 ? WeatherEvents.UnitWeight(u,tuning!) : 1;
            if(local>0 || u.Exposure.Active || u.CarriedByWind!=null)
            {
                float damage=u.IsVehicle ? u.Exposure.Advance(field,local,dt,true) :
                    u.Exposure.AdvanceLiving(field,local,dt,u.CarriedByWind);
                if(damage>0)
                {
                    DamageUnit(u,damage,null,new DamageOrigin(DeathCause.FireWhirl,(point.X,point.Y),Warhead:"Fire"));
                    if (u.IsDead)
                    {
                        var kind=u.ReducedToAsh ? VortexContact.Ash : VortexContact.Burn;
                        _vortexImpacts.Add(new(kind,WeatherType.FireWhirl,point,u.IsVehicle ? u.Exposure.Level : 1,
                            u.CarriedByWind?.Height??0,u.Id,u.Exposure.Remaining));
                        u.CarriedByWind=null;
                        continue;
                    }
                }
            }
            bool mobile=!u.InMotion && !u.IsDeployed && !u.IsDeployTransactional && !u.IsFlipped &&
                !u.BeingErased && u.PhaseDelay<=0 && (!u.Disabled || tuning?.MoveDisabled==true);
            if (u.CarriedByWind==null && mobile && local>0 && MatchSeconds>=u.WindRecovery && tuning!=null
                && held<tuning.MaxLifted && (!u.IsNaval || u.IsHovering) && (!u.IsVehicle || tuning.LiftVehicles)
                && VortexFlight.CanLift(field,distance,weight))
            {
                // 保存当前自行移动和上一步滑移的合速度，再停用地面控制。
                var takeoff=new VortexFlight(field,point,weight,u,dt);
                u.Slip=default;
                u.Stop();
                u.StopUnload();
                u.BoardingTransport=null;
                u.SettlingByWind=null;
                u.CarriedByWind=takeoff;
                held++;
                bool lost=tuning.FatalCapture(u);
                _vortexImpacts.Add(new(VortexContact.Lift,field.Type,point,local,0,u.Id){FatalCapture=lost});
                if(lost)
                {
                    LoseInfantry(u,takeoff,tuning,point,dt);
                    continue;
                }
            }
            if (u.CarriedByWind is {} flight)
                MoveCarried(u,flight,dt);
            else if (mobile && (local>0 || u.Slip.Moving))
            {
                var step=u.Slip.Step(field,point,dt,weight,local>0);
                if(step!=default && !TryDrift(u,point,step))u.Slip=default;
            }
            else u.Slip=default;
            float lean=mobile ? field.Handedness*local/WeatherEvents.WindLoad.Inertia(weight) : 0;
            u.VortexLean=float.Lerp(u.VortexLean,lean,1-Exp(-dt*7));
            if(Abs(u.VortexLean)<.0001f)u.VortexLean=0;
            _windRecovery|=u.LiftedByVortex || u.SettlingByWind!=null || u.Exposure.Active || u.VortexLean!=0 || u.Slip.Moving;
        }
    }

}
#endif
