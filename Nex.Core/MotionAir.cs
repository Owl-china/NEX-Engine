using System;
using System.Numerics;

namespace Nex.Core;

public sealed partial class Unit
{
    // Cruise and attack runs use the same yaw budget. Final hover correction and
    // vertical descent intentionally do not consume another forward step.
    private void FlyTowards(float bearing, float dt, float range = float.PositiveInfinity)
    {
#if NEX_BETA
        if (_drive is {} drive)
        {
            // A point inside the turn circle cannot be intercepted by tightening
            // the same turn. Extend the run until an approach is possible.
            if (float.IsFinite(range) && !IsHelicopter)
                bearing = InterceptHeading(bearing, range);
            SteerFlight(bearing, dt);
            FlyForward(drive.Step(Speed, float.PositiveInfinity, dt), dt);
            return;
        }
#endif
        _bodyAngle = RotateTowards(_bodyAngle, bearing, BodyStepRate * dt);
        float course = _bodyAngle;
#if NEX_BETA
        // Conventional rotors normally fly nose-first. During an immediate
        // reversal the fuselage catches up to the new course while in motion.
        if (_reversal is { Aligning: true } rotor)
        {
            course = bearing;
            rotor.Aligning = !IsAligned(bearing);
        }
#endif
        FlyAlong(course, Speed * dt, dt);
    }

    private void FlyForward(float distance, float dt) => FlyAlong(_bodyAngle, distance, dt);

    private void FlyAlong(float course, float distance, float dt)
    {
        var delta = MotionKinematics.Forward(course, distance);
#if NEX_BETA
        if (_drive != null && dt > 0) _drive.Velocity = delta / dt;
#endif
        Translate(delta);
        AnimTime += dt;
    }

    private void UpdateAirIdle(float dt)
    {
        if (IsLanding)
        {
            UpdateLanding(dt);
        }
        else if (IsAirborne)
        {
#if NEX_BETA
            if (_drive != null && UpdateBombRunEscape(dt)) return;
            if (HoldsAltitude) return;
#endif
            // 直升机悬停：停在原地等指令；固定翼飞机才绕目标盘旋
            if (!IsHelicopter)
                UpdateOrbit(dt);
        }
        else if (!IsHelicopter)
        {
            // 固定翼停在机场要统一朝停放方向；直升机保留空中的机头朝向落地
            _bodyAngle = RotateTowards(_bodyAngle, ParkedFacing,
                ParkingTurnRate * (float)Math.PI / 180f * dt);
        }
    }

    /// <summary>
    /// 盘旋：用“切向 + 径向修正”的引导场飞在目标格周围的圆上。
    /// 在圆内时稍微朝外拉、在圆外时稍微朝内收，到了圆上就只剩切向，
    /// 因此从任意方向切入都不会瞬移、急转，也不会一圈圈来回摆。
    /// </summary>
    private void UpdateOrbit(float dt)
    {
        _orbiting = true;

        var radius = OrbitRadius;
        var dx = X - GoalX;
        var dy = Y - GoalY;
        var distance = MathF.Sqrt(dx * dx + dy * dy);

        float normalX;
        float normalY;
        if (distance > 0.001f)
        {
            normalX = dx / distance;
            normalY = dy / distance;
        }
        else
        {
            normalX = MathF.Cos(_bodyAngle);
            normalY = MathF.Sin(_bodyAngle);
        }

        var normal = new Vector2(normalX, normalY);
        // Keep the chosen orbit direction until the order changes.
        var tangent = MotionKinematics.Tangent(normal);
        if (_orbitDirection == 0)
            _orbitDirection = MathF.Cos(_bodyAngle) * tangent.X + MathF.Sin(_bodyAngle) * tangent.Y >= 0f ? 1 : -1;

        // 径向修正：离圆越远修正越强，贴上圆后归零
        var radialError = (radius - distance) / radius;
        var radialGain = Math.Clamp(radialError * _flight.OrbitCorrection, -1.5f, 1.5f);
#if NEX_BETA
        // Inside the ring, the existing turn already carries a fast jet outward.
        // Do not roll away from the center before reversing back into the turn.
        if (_drive != null && radialGain > 0) radialGain = 0;
#endif

        var desired = MotionKinematics.Polar(normal, radialGain, _orbitDirection);
#if NEX_BETA
        if (_drive != null)
        {
            FlyTowards(MathF.Atan2(desired.Y, desired.X), dt);
            LoiterTime += dt;
            return;
        }
#endif
        if (MathF.Abs(desired.X) + MathF.Abs(desired.Y) > 0.0001f)
            _bodyAngle = RotateTowards(_bodyAngle, MathF.Atan2(desired.Y, desired.X), BodyStepRate * dt);
        FlyForward(Speed * dt, dt);
        LoiterTime += dt;
    }

    /// <summary>
    /// 降落进近：机头对准机场中心，减速直飞；高度按剩余距离线性下降，
    /// 贴到中心时正好落地。全程沿机头方向移动，不会出现原地旋转或横移。
    /// </summary>
    private void UpdateLanding(float dt)
    {
        if (IsHelicopter)
        {
            UpdateHelicopterLanding(dt);
            return;
        }

        var dx = _landingX - X;
        var dy = _landingY - Y;
        var distance = MathF.Sqrt(dx * dx + dy * dy);

        if (distance <= LandingCompleteRadius)
        {
            X = _landingX;
            Y = _landingY;
            Altitude = 0f;
            IsLanding = false;
            LoiterTime = 0f;
            return;
        }

        var desired = MathF.Atan2(dy, dx);
        _bodyAngle = RotateTowards(_bodyAngle, desired, LandingTurnRate * (float)Math.PI / 180f * dt);

        var step = MathF.Min(Speed * LandingSpeedFactor * dt, distance);
        Translate(MotionKinematics.Forward(_bodyAngle, step));

        // 高度只在进近过程中按比例下降，避免还没对准机场就先贴地
        float remaining=Math.Clamp(distance/_landingStartDistance,0f,1f);
        Altitude=_landingStartAltitude*remaining;
#if NEX_BETA
        if(IsStrikeCraft&&HomeCarrierId!=null&&BayHeight>0)Altitude+=BayHeight*(1-remaining);
#endif
        AnimTime += dt;
    }

    /// <summary>
    /// 直升机降落：可以悬停垂直下降，不必像固定翼那样沿机头方向滑行。
    /// 先在当前高度平移到机位正上方，再垂直降低高度，落地后把机头转到停放朝向。
    /// </summary>
    private void UpdateHelicopterLanding(float dt)
    {
        var dx = _landingX - X;
        var dy = _landingY - Y;
        var distance = MathF.Sqrt(dx * dx + dy * dy);

        // 水平段：朝机位慢慢平移，机头指向目标；没对准前不下降，避免擦着地面飞
        if (distance > LandingCompleteRadius)
        {
            var desired = MathF.Atan2(dy, dx);
            _bodyAngle = RotateTowards(_bodyAngle, desired, LandingTurnRate * (float)Math.PI / 180f * dt);

            var step = MathF.Min(Speed * LandingSpeedFactor * dt, distance);
            Translate(MotionKinematics.Along(dx, dy, MathF.Max(distance, 0.0001f), step));

            Altitude = MoveTowards(Altitude, _landingStartAltitude, HelicopterClimbRate * dt);
            AnimTime += dt;
            return;
        }

        // 垂直段：已经对准机位，原地降高；手动降落用更慢的速度，落地时旋翼正好降到慢速
        X = _landingX;
        Y = _landingY;
        var descentRate = _manualLanding ? HelicopterManualLandingRate : HelicopterClimbRate;
        Altitude = MoveTowards(Altitude, 0f, descentRate * dt);

        if (Altitude <= 0.01f)
        {
            Altitude = 0f;
            IsLanding = false;
            LoiterTime = 0f;
            IsManualLanded = _manualLanding;
            _manualLanding = false;
#if NEX_BETA
            if (IsLandedArtillery) ApplyAircraftWeapon();
#endif

            // 落地后旋翼保持慢速一秒，再慢慢停转
            _rotorStopDelay = HelicopterRotorStopDelaySeconds;
            RotorSpeed = MathF.Min(RotorSpeed, _flight.HelicopterRotorSlowSpeed);
        }

        AnimTime += dt;
    }

    /// <summary>
    /// 飞机的投弹航路：一直沿机头方向平飞，不悬停。机头对准目标锥角内才投弹，
    /// 返回 true 表示这一帧可以走通用开火流程。
    /// </summary>
    private bool UpdateAircraftBombingPass(float dt, float targetBearing)
    {
        // 脱离段还没飞完：不转向，直着飞
        if (UpdateBombRunEscape(dt))
            return false;

        FlyTowards(targetBearing, dt, Target == null ? float.PositiveInfinity :
            new Vector2(Target.CenterX - X, Target.CenterY - Y).Length());

        // 只有目标落在机头前方的锥角里才投弹：读作「掠过目标上方投弹」，
        // 而不是原地停住、机头随便一歪就把炸弹扔下去
        return MathF.Abs(NormalizeAngle(targetBearing - _bodyAngle)) <= _aircraftBombReleaseCone;
    }

    /// <summary>投弹后的脱离段还没飞完：这段里保持直线，不转向、不掉头。</summary>
    public bool IsBombingEscape => _bombRunRemaining > 0f;

    /// <summary>
    /// 投弹后的脱离平飞：保持机头方向直飞，把剩余脱离距离走完。
    /// 返回 true 表示这一帧由脱离段接管，调用方不要再转向。
    /// </summary>
    private bool UpdateBombRunEscape(float dt)
    {
        if (_bombRunRemaining <= 0f)
            return false;

#if NEX_BETA
        var travel = _drive?.Step(Speed, float.PositiveInfinity, dt) ?? Speed * dt;
#else
        var travel = Speed * dt;
#endif
        var step = _usesMotionRules ? MathF.Min(travel, _bombRunRemaining) : travel;
        FlyForward(step, dt);
        _bombRunRemaining -= step;
        return true;
    }

    /// <summary>飞机当前速度下的最小转弯半径（格）。</summary>
    public float TurnRadius =>
        BodyStepRate > 0f && BodyStepRate < float.MaxValue ? Speed / BodyStepRate : 0f;

    /// <summary>
    /// 固定翼飞机的飞行：机身始终沿当前机头方向前进，只能按转向速度慢慢调整机头，
    /// 因此想掉头就必须先划出一个转弯半径，不会原地旋转或横着平移。
    /// </summary>
    private void UpdateFlight(float dt)
    {
        var dx = TargetX - X;
        var dy = TargetY - Y;
        var distance = MathF.Sqrt(dx * dx + dy * dy);

        // 到达判定要明显大于最小转弯半径：飞机提前开始拐弯切入盘旋，
        // 否则目标点太近时只能在最后一刻急转，会向外甩出很大一圈
        var arriveRadius = MathF.Max(_aircraftArriveRadius, TurnRadius * _flight.ArrivalFactor);
#if NEX_BETA
        if (_drive != null)
        {
            // A wider turn is not permission to skip an order. Consume close
            // intermediate waypoints without losing a full tick of flight.
            arriveRadius = _aircraftArriveRadius;
            while (distance <= arriveRadius && _pathIndex + 1 < _path.Count)
            {
                AdvanceWaypoint();
                dx = TargetX - X;
                dy = TargetY - Y;
                distance = MathF.Sqrt(dx * dx + dy * dy);
            }
            // Only the final loiter order can be captured from its ring. Enter
            // it at most one turn radius early, never at the old 1.8x lookahead.
            if (_pathIndex + 1 >= _path.Count)
                arriveRadius = MathF.Max(arriveRadius, TurnRadius);
        }
#endif

        // 到达目标格附近就转入盘旋；同一帧直接接着盘旋，避免停顿一帧
        if (distance <= arriveRadius)
        {
            AdvanceWaypoint();
            if (State == UnitState.Idle)
                UpdateOrbit(dt);
            return;
        }

        var desired = MathF.Atan2(dy, dx);
#if NEX_BETA
        if (_drive != null && _pathIndex + 1 >= _path.Count && TurnRadius > 0)
        {
            // Join the final orbit on a tangent. Aim slightly inside the ring to
            // leave space to roll in. Intermediate points remain exact fly-bys.
            float inset = MathF.Max(0, TurnRadius - Speed * TurnRamp * .5f);
            int direction = _orbitDirection == 0 ? 1 : _orbitDirection;
            if (distance <= TurnRadius * (1 + _flight.ArrivalFactor))
                desired -= direction * MathF.Asin(MathF.Min(1, inset / distance));
        }
#endif
        FlyTowards(desired, dt, _pathIndex + 1 < _path.Count ? distance : float.PositiveInfinity);
    }

    /// <summary>
    /// 常规直升机通常沿机头方向飞行，零停顿掉头时可以先换航向再转正机头。
    /// 动力悬停单独控制速度方向。两者都在到达目标后悬停。
    /// </summary>
    private void UpdateHoverFlight(float dt)
    {
#if NEX_BETA
        if (_drive != null)
        {
            MoveToHover(TargetX, TargetY, dt, false);
            return;
        }
#endif
        var dx = TargetX - X;
        var dy = TargetY - Y;
        var distance = MathF.Sqrt(dx * dx + dy * dy);

        if (distance <= HelicopterArriveRadius)
        {
            X = TargetX;
            Y = TargetY;
            AdvanceWaypoint();
            return;
        }

        var desired = MathF.Atan2(dy, dx);

        // 进入末段收敛圈：不再绕圆弧，直接对准落点缓慢平移，避免绕着目标点打转
        var captureRadius = MathF.Max(HelicopterArriveRadius, TurnRadius * _flight.CaptureFactor);
        if (distance <= captureRadius)
        {
            _bodyAngle = RotateTowards(_bodyAngle, desired, BodyStepRate * dt);

            var finalStep = MathF.Min(Speed * _flight.ApproachFactor * dt, distance);
            Translate(MotionKinematics.Along(dx, dy, distance, finalStep));
            _hoverTranslating = finalStep > 0.001f;
            AnimTime += dt;

            if (distance - finalStep <= HelicopterArriveRadius)
            {
                X = TargetX;
                Y = TargetY;
                AdvanceWaypoint();
            }

            return;
        }

        // 远处：一边前进一边按小转弯半径修正机头，轨迹会自然形成一段小圆弧
        FlyTowards(desired, dt);
        _hoverTranslating = true;
    }

    /// <summary>直升机到达目标点的判定半径（格）：进圈就直接停在原地。</summary>
    private float HelicopterArriveRadius => _flight.HelicopterArriveRadius;
}
