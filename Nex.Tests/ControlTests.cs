#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using Nex.App;
using Nex.Core;
using Nex.Engine;

namespace Nex.Tests;

internal static class ControlTests
{
    public static void Run(TestRunner t)
    {
        Events(t);
        Selection(t);
        Clock(t);
        Steering(t);
        MovingGun(t);
        Formation(t);
    }

    private static void Selection(TestRunner t)
    {
        var world = new GameWorld(40,40);
        var a = world.Spawn("gi",0,5,5,1);
        var b = world.Spawn("gi",0,8,5,1);
        var c = world.Spawn("gtnk",0,12,5,1);
        var d = world.Spawn("gi",0,14,5,1);
        var dead = world.Spawn("gi",0,16,5,1);
        var loaded = world.Spawn("gi",0,18,5,1);
        dead.TakeDamage(dead.MaxHp);
        loaded.EnterTransport(c);
        world.SelectMany(new[] {a,b});
        world.AssignControlGroup(3);
        var keys = KeyBindings.Current;
        t.Equal(SelectionChange.Toggle,keys.Selection(false,true,true,false),"Shift 单击反选");
        t.Equal(SelectionChange.Toggle,keys.Selection(true,true,true,false),"Shift 拖框反选");
        t.Equal(SelectionChange.Toggle,keys.Selection(true,true,false,false),"先松 Shift 仍按按下时处理");
        t.Equal(SelectionChange.Toggle,keys.Selection(true,false,true,false),"拖动途中按 Shift 生效");
        t.Equal(SelectionChange.Replace,keys.Selection(true,false,false,false),"普通框选仍替换");
        t.Equal(SelectionChange.Add,keys.Selection(true,false,false,true),"保留 Ctrl 的选择后备处理");
        var hits = new[] {b,c,c,d,dead,loaded};
        var first = world.ModifySelection(hits,true);
        t.Check(first==c && world.SelectedUnits.SequenceEqual(new[] {a,c,d}),
            "框内成员仅切换一次，跳过阵亡和载员，保留框外成员与顺序");
        world.ModifySelection(hits,true);
        t.Check(world.SelectedUnits.SequenceEqual(new[] {a,b}),"相同框反选两次恢复成员");
        world.ModifySelection(Array.Empty<Unit>(),true);
        t.Check(world.SelectedUnits.SequenceEqual(new[] {a,b}),"Shift 空框不清选");
        t.Check(world.ModifySelection(new[] {a},true)==null && world.SelectedUnits.Single()==b,
            "Shift 减选不触发新语音");
        world.ModifySelection(new[] {b},true);
        t.Check(world.SelectedUnits.Count==0,"允许移除最后一个单位");
        t.Check(world.ControlGroup(3).SequenceEqual(new[]{a,b}),"反选不修改已保存编队");
        world.ModifySelection(new[] {b,c,b},false);
        world.ModifySelection(new[] {b,d},false);
        t.Check(world.SelectedUnits.SequenceEqual(new[] {b,c,d}),"追加选项不重复添加");
        world.ModifySelection(world.SelectedUnits,true);
        t.Check(world.SelectedUnits.Count==0,"可以安全移出整个选择列表");
    }

    private static void Events(TestRunner t)
    {
        var input = new InputState();
        var observed = new List<(BattleButton, int, int, bool)>();
        for (var i = 0; i < 16; i++)
        {
            input.RecordButton(BattleButton.LeftDown, i, 100);
            input.RecordButton(BattleButton.LeftUp, i, 101);
        }
        input.RecordButton(BattleButton.RightDown, -4, 25);
        input.RecordButton(BattleButton.RightUp, 2, 80);
        input.DispatchBattleButtons(b => observed.Add((b,input.MouseX,input.MouseY,input.LeftDown)));
        t.Equal(34, observed.Count, "低帧率下的连续点击无丢失");
        for (var i = 0; i < 16; i++)
            t.Check(observed[i*2] == (BattleButton.LeftDown,i,100,true) &&
                    observed[i*2+1] == (BattleButton.LeftUp,i,101,false), $"第 {i+1} 次按键坐标和先后顺序");
        t.Check(observed[32].Item2 == -4 && !input.RightDown && input.MouseY == 80, "窗口外坐标和最终位置");
        input.DispatchBattleButtons(_ => t.Fail("已消费事件不会重复"));
        input.RecordButton(BattleButton.LeftDown, 1, 2);
        input.RecordButton(BattleButton.Cancel, 3, 4);
        input.DispatchBattleButtons(b => t.Check(b == BattleButton.Cancel && !input.LeftDown, "失焦取消未完成操作"));
        t.Check(!InputState.IsBoxDrag(7, 2, true) && InputState.IsBoxDrag(11, 2, true) &&
            InputState.IsBoxDrag(6, 1, false), "近期连点防抖仍允许拖框");
    }

    private static void Clock(TestRunner t)
    {
        foreach (var rate in new[] {30, 60, 144})
        {
            var clock = new BattleClock();
            var count = 0;
            for (var i=0; i<rate*10; i++) count += clock.Advance(1f/rate);
            t.Equal(600, count, $"显示帧率 {rate} 时十秒推进 600 步");
            t.Equal(6, clock.Advance(5), "长时间暂停后补步有上限");
        }
        var world = new GameWorld(20,20);
        var u = world.Spawn("gtnk",0,3.5f,5.5f,0);
        world.OrderMove(u,12.5f,5.5f);
        world.Update(BattleClock.Step);
        t.EqualFloat((3.5f + u.X) * 0.5f, u.RenderPosition(0.5f).X, "插值只影响绘制");
        u.SetPosition(14,10);
        t.EqualFloat(14, u.RenderPosition(0).X, "瞬移不会拖影");
    }

    private static void Steering(TestRunner t)
    {
        var w = new GameWorld(32,32);
        var u = w.Spawn("gtnk",0,5.5f,5.5f,0);
        u.MoveTo(15.5f,8.5f);
        u.Update(BattleClock.Step);
        if (u.HasDrive)
            t.Check(u.X == 5.5f && u.Y == 5.5f && u.BodyAngle > 0, "试验车辆小角度改令也要先停车转头");
        else
            t.Check(u.X > 5.5f && u.Y > 5.5f && u.BodyAngle < 0.28f, "小角度改令边转边走");
        for (var i=0; i<300; i++) u.Update(BattleClock.Step);
        t.Check(u.State == UnitState.Idle && u.X == 15.5f && u.Y == 8.5f, "最后一步精确停车");
        u.MoveTo(2.5f,8.5f);
        u.Update(BattleClock.Step);
        t.EqualFloat(15.5f,u.X,"大角度调头不侧滑");
        w.OrderStop(u);
        w.Update(BattleClock.Step);
        t.Check(u.State == UnitState.Idle && !u.HasRemainingPath && !u.NeedsResume, "停止清除旧路线");
    }

    private static void MovingGun(TestRunner t)
    {
        var w = new GameWorld(40,40);
        var u = w.Spawn("gtnk",0,6.5f,9.5f,0);
        var v = w.Spawn("htnk",1,7.5f,12.5f,0);
        w.OrderMove(u,26.5f,9.5f);
        var fired = false;
        for (int i=0; i<26; i++)
        {
            w.Update(BattleClock.Step);
            if (w.Shells.Any(s=>s.Shooter == u && s.Target == v)) fired = true;
        }
        float elapsed = 26 * BattleClock.Step;
        float ramp = u.HasDrive ? MathF.Min(.55f, elapsed) : 0;
        float run = ramp > 0 ? ramp * ramp / (2 * .55f) + elapsed - ramp : elapsed;
        t.Check(u.FireOnMove && fired && u.MovingTarget == v &&
            MathF.Abs(u.X - (6.5f + 2.98828125f * run)) < .001f && u.State == UnitState.Moving,
            "坦克行进间独立瞄准并发射炮弹");
        v.SetPosition(32,32);
        w.Update(BattleClock.Step);
        t.Check(u.MovingTarget == null && u.GoalX == 26.5f && !u.IsChasing, "脱离射程不追击");
        t.Check(!w.Spawn("prism",0,4,4,0).FireOnMove, "未启用的炮塔不能移动射击");
        v.SetPosition(8.5f,11.5f);
        w.OrderStop(u);
        w.Update(BattleClock.Step);
        t.Check(u.State == UnitState.Idle && u.MovingTarget == null, "停止指令短暂抑制自动索敌");
        var gun = w.Spawn("htnk",0,20.5f,20.5f,0);
        var victim = w.Spawn("cons",1,22.5f,20.5f,0);
        gun.Attack(victim);
        gun.Update(BattleClock.Step);
        t.Check(gun.TakePendingShot() == null, "犀牛遵守开火前摇");
        gun.Update(0.05f);
        t.Check(gun.TakePendingShot() == victim, "前摇结束发射");
        var runner = w.Spawn("htnk",0,28.5f,20.5f,0);
        var near = w.Spawn("gi",1,31.5f,20.5f,0);
        runner.Attack(near);
        runner.Update(BattleClock.Step);
        runner.MoveTo(37.5f,20.5f);
        runner.Update(BattleClock.Step);
        runner.MoveTo(36.5f,20.5f);
        runner.Update(BattleClock.Step);
        t.Check(runner.TakePendingShot() == near, "快速改令保留同一目标的开火前摇");
        victim.SetPosition(gun.X + gun.AttackRange + 0.2f,gun.Y);
        gun.Update(0.05f);
        t.Check(!gun.IsChasing && gun.TakePendingShot() == null, "暂时越界不震荡也不超射程开火");
        gun.Update(0.09f);
        t.Check(gun.IsChasing, "持续越界恢复追击");
        var threats = new GameWorld(24,24);
        var defender = threats.Spawn("gtnk",0,10.5f,10.5f,0);
        threats.Spawn("gtnk",1,13.5f,10.5f,0);
        var hostile = threats.Spawn("gtnk",1,10.5f,14.5f,0);
        hostile.Attack(defender);
        threats.Update(BattleClock.Step);
        t.Check(defender.Target == hostile, "在距离相近时优先还击");
        var crowd = new GameWorld(110,110);
        var front = crowd.Spawn("gtnk",0,6.5f,6.5f,0);
        for (int i = 0; i < 511; i++)
            crowd.Spawn("gtnk",0,20.5f + i%25*3,20.5f + i/25*3,0);
        crowd.Update(BattleClock.Step);
        var newcomer = crowd.Spawn("htnk",1,10.5f,6.5f,0);
        for (int i = 0; i < 6; i++) crowd.Update(BattleClock.Step);
        t.Check(front.Target == newcomer, "超过 512 个单位时在六步内发现新威胁");
        crowd.OrderStop(front);
        crowd.OrderAttack(new[] { front }, newcomer);
        t.Check(front.Target == newcomer, "停止后的手动命令立即生效");
    }

    private static void Formation(TestRunner t)
    {
        var w = new GameWorld(44,30);
        var group = Enumerable.Range(0,6).Select(i => w.Spawn("gtnk",0,5.5f,9.5f+i*2,0)).ToArray();
        w.OrderMoveGroup(group,32.5f,14.5f);
        var priority = group[0].MovePriority;
        w.OrderMoveGroup(group,32.8f,14.2f);
        t.Check(w.ReusedGroupOrders == 1 && group.All(u=>u.MovePriority == priority), "同队重复点格复用行军路线");
        w.FillTerrain(14,6,1,16,TerrainType.Water);
        w.OrderMoveGroup(group,32.5f,14.5f);
        t.Check(w.ReusedGroupOrders == 1 && group.All(u=>u.MovePriority != priority), "新增水障后旧路线失效");
        priority = group[0].MovePriority;
        w.OrderMoveGroup(group,33.5f,16.5f);
        t.Check(group.All(u=>u.MovePriority != priority), "新目的地立即改令");
        t.Equal(group.Length,group.Select(u=>(u.GoalX,u.GoalY)).Distinct().Count(),"编队目标不重叠");
        var lane = new GameWorld(36,24);
        lane.FillTerrain(14,0,3,10,TerrainType.Water);
        lane.FillTerrain(14,13,3,11,TerrainType.Water);
        var convoy = Enumerable.Range(0,5).Select(i=>lane.Spawn("gtnk",0,4.5f,7.5f+2*i,0)).ToArray();
        lane.OrderMoveGroup(convoy,28.5f,11.5f);
        var safe = true;
        for (var i=0; i<1800; i++)
        {
            lane.Update(BattleClock.Step);
            if (convoy.Any(u=>lane.TerrainAt((int)u.X,(int)u.Y)==TerrainType.Water)) safe = false;
        }
        t.Check(safe,"弯道和窄口不会切入水面");
        t.Check(convoy.All(u=>u.X > 24f && u.State == UnitState.Idle), "窄口通行后重新展开并停车");
    }
}
#endif
