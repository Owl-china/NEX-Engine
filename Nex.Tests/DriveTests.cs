#if NEX_BETA
using System;
using System.Linq;
using System.Numerics;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static partial class DriveTests
{
    private const float Tick = 1f / 60;
    private static readonly string[] Pilots = ["gtnk","robo","dest","orca","f22","shad","zep"];
    private static Vector2 At(Unit u) => new(u.X, u.Y);
    private static void RunFor(Unit u, int ticks) { for (int i = 0; i < ticks; i++) u.Update(Tick); }

    private static Unit Spawn(string type)
    {
        var world = new GameWorld(100, 100);
        if (Fleet.Contains(type)) world.FillTerrain(0, 0, 100, 100, TerrainType.Water);
        var u = world.Spawn(type, 0, 40.5f, 40.5f, 0);
        if (u.IsAircraft) u.TakeOff();
        u.SetBodyAngle(0);
        return u;
    }

    public static void Run(TestRunner t)
    {
        Ra2Game.LoadRules(null);
        try
        {
            var profiles = MotionRoster.Profiles().ToArray();
            var active = profiles.Where(type => UnitRules.Get(type)?.Drive != null).Order().ToArray();
            t.Check(active.SequenceEqual(Fleet.Concat(Cushions).Concat(["orca","f22","shad","zep"]).Order()),
                "只启用常规水面船只、三种悬浮载具和四种飞行样本");
            GroundDefaults(t);
            FleetAndDrift(t);
            FrontierAiTrials.DriveCoast(t);
            Reversals(t);
            // Test the dormant ground options only in this process. Reloading
            // the actual rules in finally also restores the normal ground drivers.
            Ra2Game.LoadRules(null);
            var trial = UnitRules.ParseSections(MotionTests.ReadBetaRules()!);
            trial["NexDrive"]["GroundKeepSpeedDegrees"] = "30";
            trial.Remove("DriveBindings");
            trial.Remove("Drive.lcrf");
            trial["Drive.gtnk"]["Enabled"] = "yes";
            trial["Drive.robo"] = new() {
                ["Enabled"]="yes", ["StopToTurn"]="yes", ["TrackTolerance"]="6",
                ["AccelerationSeconds"]="0.38", ["BrakeSeconds"]="0.42"
            };
            UnitRules.LoadFromSections(trial);
            t.Check(profiles.Where(type => UnitRules.Get(type)?.Drive != null).Order().SequenceEqual(Pilots.Order()),
                "显式启用地面试验后仅保留七个指定样本");
            foreach (var fps in new[] { 30, 60, 144 })
            {
                Straight(t, "gtnk", .55f, .3f, fps);
                Straight(t, "robo", .38f, .42f, fps);
                Straight(t, "shad", .75f, .65f, fps);
                Straight(t, "zep", 3, 2.5f, fps);
            }
            foreach (string type in new[] { "gtnk", "robo" })
            {
                Pivot(t, type);
                TurnSpeed(t, type);
            }
            Surface(t);
            Jet(t);
            Hover(t);
            Combat(t);
            Handoffs(t);
            Controls(t);
        }
        finally { Ra2Game.LoadRules(null); }
    }

    private static void GroundDefaults(TestRunner t)
    {
        foreach (string type in new[] { "gtnk", "robo" })
        {
            var u = Spawn(type);
            var start = At(u);
            u.MoveTo(start.X + 10, start.Y);
            u.Update(Tick);
            float first = (u.X - start.X) / Tick;
            int ticks = 1;
            while (u.State == UnitState.Moving && ticks < 600) { u.Update(Tick); ticks++; }
            Console.WriteLine($"Default {type}: first {first:F4} cells/s, 10 cells {ticks*Tick:F3}s");
            t.Check(u.HasDrive == (type=="robo") && u.DrivePitch == 0 && MathF.Abs(first-u.Speed)<.001f &&
                At(u)==start+new Vector2(10,0) && MathF.Abs(ticks*Tick-10/u.Speed)<=Tick,
                type + " 默认首步全速，无额外动力俯仰和末段制动");
            var pos = At(u);
            u.MoveTo(u.X+10,u.Y+3);
            u.Update(Tick);
            t.Check(u.BodyAngle>0 && At(u)!=pos, type + " 恢复原有小角度行进转向");
            pos=At(u);
            u.MoveTo(u.X,u.Y+10);
            u.Update(Tick);
            t.Check(u.TurnsWhileMoving == (type=="robo") && (At(u)!=pos)==(type=="robo"),
                type + " 恢复原有大角度转向方式");
        }
    }

    private static void Straight(TestRunner t, string type, float rise, float stop, int fps)
    {
        var u = Spawn(type);
        var start = At(u);
        float dt = 1f / fps, cap = u.Speed, peak = 0, first = 0, last = 0;
        bool braking = false, bounded = true, detour = false;
        int i = 0;
        u.MoveTo(start.X + 10, start.Y);
        while (u.State == UnitState.Moving && i < 18 * fps)
        {
            Vector2 before = At(u);
            u.Update(dt);
            float step = u.X - before.X;
            if (++i == 1) first = step;
            detour |= u.NeedsDetour;
            bounded &= step >= 0 && step <= dt * cap + .00002f && u.Y == start.Y;
            braking |= u.DriveSpeed < last && u.DriveSpeed > 0;
            peak = MathF.Max(peak, u.DriveSpeed);
            last = u.DriveSpeed;
        }
        string sample = type + " " + fps + "Hz";
        float expected = 10 / cap + (rise + stop) / 2;
        if (fps == 60) Console.WriteLine(FormattableString.Invariant(
            $"drive {type} 10 cells {i * dt:F3}s first {first:F6} peak {peak:F4} nominal {expected:F3}s"));
        t.Check(MathF.Abs(first - (rise>0 ? .5f*cap*dt*dt/rise : cap*dt)) < .00001f, sample + " 首步速度符合配置");
        t.Check(bounded && braking && !detour && MathF.Abs(peak - cap) < .0001f, sample + " 平稳加减速，保持最高速度");
        t.Check(At(u) == start + new Vector2(10, 0) && u.State == UnitState.Idle &&
            u.DriveSpeed == 0 && MathF.Abs(i * dt - expected) <= dt + .002f,
            $"{sample} 到点停稳和总用时 {i*dt:F4}/{expected:F4} 末速 {u.DriveSpeed:F4}");
    }

    private static void Pivot(TestRunner t, string type)
    {
        var u = Spawn(type);
        t.Check(!u.TurnsWhileMoving, type + " 有效驾驶状态与停车转向配置一致");
        u.MoveAlong([(42.5f,40.5f),(42.5f,40.5f),(45.5f,40.5f),(45.5f,44.5f)]);
        bool turned = false, overlap = false, seamless = false, corner = false;
        for (int i = 0; i < 480 && u.State == UnitState.Moving; i++)
        {
            var pos = At(u);
            float angle = u.BodyAngle;
            u.Update(Tick);
            if (u.BodyAngle != angle)
            {
                turned = true;
                overlap |= pos != At(u) || u.DriveSpeed > 0;
                corner |= u.X == 45.5f && u.Y == 40.5f;
            }
            if (u.X == 42.5f) seamless |= u.DriveSpeed > .99f * u.Speed;
        }
        t.Check(seamless && corner && turned && !overlap && At(u) == new Vector2(45.5f,44.5f),
            $"{type} 同向航点保持速度 {seamless}，拐角 {corner}，转向 {turned}，同时移动 {overlap}，终点 {At(u)}");
        u.MoveTo(45.5f,58); RunFor(u, 45);
        float before = u.DriveSpeed;
        u.MoveTo(45.5f,61); u.Update(Tick);
        t.Check(before > 0 && u.DriveSpeed >= before, type + " 同向重下命令不清速度");
        var stop = At(u);
        u.MoveTo(43,63); u.Update(Tick);
        t.Check(At(u) == stop && u.DriveSpeed == before, type + " 小角改令原地转头并保留车速");
        u.Stop(); RunFor(u, 60);
        t.Check(At(u) == stop && u.DriveSpeed == 0, type + " 停止取消剩余转向与起步");

        u = Spawn(type);
        var moving = new Unit(99,"htnk",1,41,55,0);
        u.Attack(moving);
        bool fired = false;
        for (int i = 0; i < 720; i++)
        {
            var pos = At(u);
            float angle = u.BodyAngle;
            moving.SetPosition(moving.X + .6f * Tick, moving.Y);
            u.Update(Tick);
            overlap |= At(u) != pos && u.BodyAngle != angle;
            if (u.TakePendingShot() != null) { fired = true; break; }
        }
        t.Check(fired && !overlap, $"{type} 横移追击 fired={fired} overlap={overlap} distance={Vector2.Distance(At(u),At(moving)):F4}/{u.AttackRange} v={u.DriveSpeed:F4}");
    }

    private static void TurnSpeed(TestRunner t, string type)
    {
        foreach (int hz in new[] {30,60,144})
        foreach (int degrees in new[] {-31,-30,-29,29,30,31})
            CheckTurn(t,type,hz,degrees,Math.Abs(degrees) <= 30);

        var u = Spawn(type);
        u.MoveTo(70,40.5f); RunFor(u,10);
        var pos = At(u);
        float partial = u.DriveSpeed;
        Vector2 goal = pos + MotionKinematics.Forward(MathF.PI/6,12);
        u.MoveTo(goal.X,goal.Y);
        bool unchanged = partial > 0 && partial < u.Speed;
        for (int i=0; i<20 && At(u)==pos; i++)
        {
            u.Update(Tick);
            if (At(u)==pos) unchanged &= u.DriveSpeed == partial;
        }
        t.Check(unchanged && u.DriveSpeed > partial && u.DriveSpeed < u.Speed,
            type + " 半速改令保留当前进度，转头期间不加速");

        u = Spawn(type);
        u.MoveTo(70,40.5f); RunFor(u,60);
        pos = At(u);
        goal = pos + MotionKinematics.Forward(.43f,12);
        u.MoveTo(goal.X,goal.Y); RunFor(u,3);
        goal = pos + MotionKinematics.Forward(.7f,12);
        u.MoveTo(goal.X,goal.Y); u.Update(Tick);
        t.Check(At(u)==pos && u.DriveSpeed==0, type + " 转头中连续改令按原行驶方向判断总角度");

        // Two nearby 25-degree bends are both legal, even though the total is 50.
        u = Spawn(type);
        Vector2 a = new(46.5f,40.5f), b = a + MotionKinematics.Forward(25*MathF.PI/180,.28f);
        Vector2 c = b + MotionKinematics.Forward(50*MathF.PI/180,8);
        u.MoveAlong([(a.X,a.Y),(a.X,a.Y),(b.X,b.Y),(c.X,c.Y)]);
        bool atA = false, atB = false, steady = true;
        for(int i=0; i<520 && u.State==UnitState.Moving; i++)
        {
            pos = At(u);
            float old = u.BodyAngle;
            u.Update(Tick);
            atA |= At(u)==a;
            atB |= At(u)==b;
            if(u.X >= a.X-1 && u.X <= b.X+.3f) steady &= u.DriveSpeed >= .999f*u.Speed;
            if(u.BodyAngle!=old) steady &= At(u)==pos;
        }
        t.Check(atA && atB && steady && At(u)==c && u.State==UnitState.Idle && u.DriveSpeed==0,
            type + " 连续小折线逐段保速，精确通过每个拐点并在终点停稳");

        u = Spawn(type);
        u.MoveTo(70,40.5f); RunFor(u,60);
        pos = At(u);
        var target = new Unit(99,"htnk",1,pos.X+18,pos.Y+6,0);
        u.Attack(target);
        RunFor(u,2);
        bool retained = At(u)==pos && u.DriveSpeed==u.Speed;
        RunFor(u,8);
        t.Check(retained && u.IsChasing && At(u)!=pos && u.DriveSpeed==u.Speed, type+" 直追小角度纠偏保持原速");
        pos = At(u);
        u.MoveTo(pos.X+16,pos.Y+10);
        u.ColumnSpeed = .6f;
        RunFor(u,12);
        t.Check(At(u)!=pos && u.DriveSpeed<=.6001f, type+" 小角度转正后仍遵守车队限速");
    }

    private static void CheckTurn(TestRunner t,string type,int hz,int degrees,bool keep)
    {
        var u=Spawn(type);
        float dt=1f/hz;
        // Both ±30-degree cases cross the wrap boundary.
        float heading = MathF.CopySign(170*MathF.PI/180,degrees);
        u.SetBodyAngle(heading);
        Vector2 ahead = At(u) + MotionKinematics.Forward(heading,18);
        u.MoveTo(ahead.X,ahead.Y);
        for (int i=0;i<hz;i++) u.Update(dt);
        var start = At(u);
        float speed = u.DriveSpeed;
        Vector2 goal = start + MotionKinematics.Forward(u.BodyAngle+degrees*MathF.PI/180,14);
        u.MoveTo(goal.X,goal.Y);
        bool valid = speed > 0;
        int frames=0;
        for (;frames<hz;frames++)
        {
            float before=u.BodyAngle;
            u.Update(dt);
            if (At(u)!=start)
            {
                valid &= u.BodyAngle==before;
                break;
            }
            valid &= u.DriveSpeed == (keep ? speed : 0);
        }
        float first = Vector2.Distance(start,At(u))/dt;
        bool resumed = keep ? MathF.Abs(first-speed)<.003f : first>0 && first<speed*.1f;
        t.Check(valid && frames>0 && frames<hz && resumed,
            $"{type} {hz}Hz {degrees}° 保速={keep} 转前={speed:F4} 转后首步={first:F4}");
    }

    private static void Surface(TestRunner t)
    {
        var u = Spawn("gtnk");
        u.MoveTo(52,40.5f); u.ColumnSpeed = .4f; RunFor(u, 240);
        t.Check(u.DriveSpeed <= .401f && u.X < 42.1f && !u.NeedsDetour, "慢速列队不触发误绕行");
        u.TeleportTo(4,7); RunFor(u, 20);
        t.Check(At(u) == new Vector2(4,7) && u.DriveSpeed == 0, "传送清除上一次的推进");
        u.MoveTo(16,7); RunFor(u, 10);
        t.Check(u.DrivePitch > 0, "灰熊起步抬头");
        u.MoveTo(6,7);
        float minimum = 0;
        for (int i = 0; i < 100; i++) { u.Update(Tick); minimum = MathF.Min(minimum,u.DrivePitch); }
        t.Check(minimum < 0 && MathF.Abs(u.DrivePitch) < .001f, "制动点头后悬挂复位");
        var ship = Spawn("dest");
        ship.MoveTo(70,40.5f); RunFor(ship, 120);
        ship.MoveTo(70,43); var at = At(ship); ship.Update(Tick);
        t.Check(ship.BodyAngle > 0 && At(ship) != at && ship.MustFaceTarget,
            "驱逐舰保留小角度行进转舵与舰艏瞄准");
        u = Spawn("gtnk");
        u.MoveTo(60,40.5f);
        u.BlockedByUnit = (float x, float _, out Unit? block) => { block = null; return x > 43; };
        RunFor(u, 180);
        t.Check(u.X <= 43 && u.DriveSpeed == 0 && u.NeedsDetour, "真阻挡仍触发绕行和停车");
        u.BlockedByUnit = null;
        u.Update(Tick);
        t.Check(u.DriveSpeed > 0 && u.DriveSpeed < .1f, "解除阻挡后不带着满速冲出");
    }

    private static void Jet(TestRunner t)
    {
        var jet = Spawn("orca");
        jet.MoveAlong([(46.5f,40.5f),(46.5f,55.5f)]);
        jet.Update(Tick);
        t.Check(jet.WaypointIndex == 0 && MathF.Abs(jet.TurnRadius - 4.5f) < .001f, "放大转弯半径不能跳过前方六格的航点");
        float minimum = 100, peakBank = 0;
        for (int i = 0; i < 450; i++)
        {
            var pos = At(jet);
            jet.Update(Tick);
            minimum = MathF.Min(minimum, (At(jet) - pos).Length() / Tick);
            peakBank = MathF.Max(peakBank, MathF.Abs(jet.BankAngle));
        }
        t.Check(jet.IsOrbiting && minimum > .99f * jet.Speed && peakBank > .3f, "穿越中间航点、压翼和盘旋都持续前飞");

        jet = Spawn("orca");
        jet.MoveTo(4.5f,40.5f);
        float turn = 0, previous = 0;
        int frames = 0;
        for (; frames < 360 && turn < MathF.PI; frames++)
        {
            jet.Update(Tick);
            turn += MathF.Abs(MotionKinematics.Wrap(jet.BodyAngle - previous));
            previous = jet.BodyAngle;
        }
        Console.WriteLine(FormattableString.Invariant($"orca 180 {frames*Tick:F3}s, min speed {minimum:F4}, peak bank {peakBank*180/MathF.PI:F1}"));
        t.Check(frames * Tick > 2.3f && frames * Tick < 2.7f, "入侵者持续前飞掉头");
        jet = Spawn("orca");
        jet.MoveTo(40.5f,80.5f); RunFor(jet, 32);
        float left = jet.BankAngle;
        jet.MoveTo(55,10); jet.Update(Tick);
        float after = jet.BankAngle;
        RunFor(jet, 46);
        t.Check(left > .2f && after > 0 && jet.BankAngle < -.1f, "反向压翼经过回平");
        bool passed = true;
        foreach (float d in new float[]{ 1.3f, 2, 4, 5, 6, 10 })
        {
            var u = Spawn("orca");
            u.MoveAlong([(40.5f,40.5f+d),(71,55)]);
            for (int i=0; i<900 && u.WaypointIndex == 0 && u.State == UnitState.Moving; i++) u.Update(Tick);
            passed &= u.WaypointIndex == 1 && Vector2.Distance(At(u), new(40.5f,40.5f+d)) < 1.4f;
        }
        t.Check(passed, "转弯圆内的侧向途经点可重入，不能提前跳点或绕死");
    }

    private static void Hover(TestRunner t)
    {
        var heli = Spawn("shad");
        RunFor(heli, 190);
        heli.MoveTo(40.5f,42); RunFor(heli, 24);
        t.Check(heli.X == 40.5f && heli.Y > 40.5f && heli.BodyAngle == 0 && heli.BankAngle > .03f,
            "夜鹰短程侧移机头不变，机身侧倾");
        RunFor(heli, 110);
        heli.MoveTo(39,42); RunFor(heli, 24);
        t.Check(heli.X < 40.5f && heli.Y == 42 && heli.BodyAngle == 0 && heli.PitchAngle > .03f,
            "夜鹰近距离倒飞机头上仰");
        RunFor(heli, 100);
        t.Check(At(heli) == new Vector2(39,42) && heli.ToggleHelicopterLanding(), "夜鹰短移后对位垂降");
        RunFor(heli, 480);
        t.Check(heli.IsManualLanded && heli.ToggleHelicopterLanding(), "手动降落保留旋翼启动");
        RunFor(heli, 30);
        t.Check(heli.Altitude == 0 && heli.RotorSpeed > 0 && At(heli) == new Vector2(39,42), "预转期间机体不平移");

        var z = Spawn("zep");
        z.MoveTo(70.5f,40.5f); RunFor(z, 210);
        var pivot = At(z);
        z.MoveTo(12.5f,40.5f); RunFor(z, 48);
        t.Check(z.X > pivot.X && MathF.Abs(z.BodyAngle) < .5f && !z.IsHelicopter, "飞艇掉头时旧速度逐渐消退");
        float rotation = MathF.Abs(z.BodyAngle), prev = z.BodyAngle;
        int frames = 48;
        for (; frames < 540 && rotation < MathF.PI - .001f; frames++)
        {
            z.Update(Tick);
            rotation += MathF.Abs(MotionKinematics.Wrap(z.BodyAngle - prev));
            prev = z.BodyAngle;
        }
        Console.WriteLine(FormattableString.Invariant($"zep 180 {frames * Tick:F3}s"));
        t.Check(frames * Tick > 5 && frames * Tick < 6.5f, "飞艇转向约五秒以上");
        RunFor(z, 1300);
        var hold = At(z);
        float alt = z.Altitude;
        RunFor(z, 120);
        t.Check(hold == new Vector2(12.5f,40.5f) && At(z) == hold && !z.IsOrbiting && z.Altitude == alt &&
            MathF.Abs(z.DriveBob(0) - z.DriveBob(2)) > .01f && MathF.Abs(z.DriveBob(1)) <= .15f, "飞艇定点浮动仅影响画面");
    }

    private static void Combat(TestRunner t)
    {
        foreach (string type in Pilots)
        {
            var u = Spawn(type);
            var target = new Unit(99,"htnk",1,40.5f,56.5f,0,2000);
            u.Attack(target);
            bool hit = false, rolling = false;
            for (int i = 0; i < 1800; i++)
            {
                var pos = At(u);
                float heading = u.BodyAngle;
                u.Update(Tick);
                if (At(u) != pos && heading != u.BodyAngle) rolling = true;
                if (u.TakePendingShot() != null) { hit = true; break; }
            }
            t.Check(hit && (type is not ("robo" or "gtnk") || !rolling), type + " 追击进入射程并开火，地面转向不滑动");
            if (type is "orca" or "f22" or "zep")
            {
                var before = At(u);
                u.Update(Tick);
                t.Check(At(u) != before && u.IsBombingEscape, type + " 投弹后继续向前脱离");
            }
        }
    }

    private static void Handoffs(TestRunner t)
    {
        foreach (var type in new[]{"orca","shad","zep"})
        {
            var u = Spawn(type);
            u.MoveTo(70.5f,40.5f);
            RunFor(u, 200);
            if (type=="shad") { u.Stop(); u.MoveTo(u.X,u.Y+1.8f); }
            else u.MoveTo(20,64);
            RunFor(u, 22);
            var pos = At(u);
            u.Update(Tick);
            var velocity = (At(u) - pos) / Tick;
            float bank = u.BankAngle, heading = u.BodyAngle;
            u.TakeDamage(u.MaxHp);
            var inherited = new Vector2(u.FailureVelocity.X, u.FailureVelocity.Y);
            t.Check(u.IsCrashing && Vector2.Distance(velocity,inherited) < .001f &&
                bank == u.BankAngle && heading == u.BodyAngle,
                $"{type} 生前实际位移和姿态交接坠毁 {velocity} / {inherited}");
        }
    }

    private static void Controls(TestRunner t)
    {
        var foot = MotionRoster.Profiles().Where(UnitCatalog.IsInfantry).ToArray();
        var enabled = foot.Select(Spawn).ToArray();
        var existing = Spawn("orca");
        UnitRules.LoadFromIni("[NexDrive]\nEnabled=no");
        int matching = 0;
        for (int n = 0; n < foot.Length; n++)
        {
            var a = enabled[n];
            var b = Spawn(foot[n]);
            bool same = !a.HasDrive && !b.HasDrive && a.Driver == b.Driver;
            for (int frame = 0; frame < 240; frame++)
            {
                if (frame == 0) { a.MoveTo(45,42); b.MoveTo(45,42); }
                if (frame == 90) { a.MoveTo(37,40); b.MoveTo(37,40); }
                if (frame == 180) { a.Stop(); b.Stop(); }
                a.Update(Tick); b.Update(Tick);
                same &= At(a) == At(b) && a.Altitude == b.Altitude && a.BodyAngle == b.BodyAngle &&
                    a.AnimTime == b.AnimTime && a.State == b.State && a.NeedsDetour == b.NeedsDetour;
            }
            if (same) matching++;
            t.Check(same, "动力开关前后步兵逐帧相同 " + foot[n]);
        }
        Console.WriteLine($"Infantry traces: {matching}/{foot.Length} x 240");
        t.Check(Pilots.All(type => !Spawn(type).HasDrive) && existing.HasDrive && Spawn("orca").TurnRadius < 2,
            "总开关回退六个单位，已生成单位保留快照");
        var old = Spawn("gtnk");
        old.MoveTo(55.5f,40.5f); RunFor(old,60);
        t.Check(MathF.Abs(old.X - 43.48828125f) < .001f, "关闭动力后原版首秒位移");
        old.MoveTo(55,43); var pos = At(old); old.Update(Tick);
        t.Check(old.BodyAngle > 0 && pos != At(old), "关闭动力后沿用原小角度行进转向");
        UnitRules.LoadFromIni("[NexDrive]\nEnabled=yes\n[Drive.gtnk]\nEnabled=yes\nAccelerationSeconds=2\nBrakeSeconds=NaN\n[Drive.robo]\nEnabled=no\n[Drive.gi]\nEnabled=yes");
        var slow = Spawn("gtnk");
        slow.MoveTo(60,40.5f); RunFor(slow, 60);
        t.Check(MathF.Abs(slow.DriveSpeed / slow.Speed - .5f) < .001f && !Spawn("gi").HasDrive &&
            !Spawn("robo").HasDrive && UnitRules.Get("gtnk")!.Drive!.Braking == 0,
            "INI 改加速实际生效，非法制动回退、独立关闭、步兵排除");
        string custom = "[NexDrive]\nEnabled=yes\nGroundKeepSpeedDegrees=12\n[Drive.gtnk]\nEnabled=yes\nStopToTurn=yes\nAccelerationSeconds=.55";
        UnitRules.LoadFromIni(custom);
        CheckTurn(t,"gtnk",60,12,true);
        CheckTurn(t,"gtnk",60,13,false);
        UnitRules.LoadFromIni(custom.Replace("Degrees=12","Degrees=0"));
        CheckTurn(t,"gtnk",60,8,false);
    }
}
#endif
