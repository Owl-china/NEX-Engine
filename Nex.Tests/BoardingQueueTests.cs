#if NEX_BETA
using System;
using System.Linq;
using System.Numerics;
using Nex.Core;

namespace Nex.Tests;

internal static class BoardingQueueTests
{
    internal static void Run(TestRunner t)
    {
        foreach (var angle in new[] {0f, MathF.PI/4, MathF.PI, -MathF.PI/2})
        {
            var world = new GameWorld(36, 36);
            var h = world.Spawn("bfort", 0, 16.5f, 16.5f, 1);
            h.SetBodyAngle(angle);
            h.BoardDelay = 12;
            var rear = TransportDoor.Rear(h);
            var center = new Vector2(h.X, h.Y);
            var side = new Vector2(-rear.Y, rear.X);
            var riders = Enumerable.Range(-2, 5).Select(i =>
            {
                var pos = center - rear*4 + side*i;
                return world.Spawn("gi", 0, pos.X, pos.Y, 2);
            }).ToArray();
            world.OrderLoad(riders, h);
            float Depth(Unit p) => Vector2.Dot(new Vector2(p.X,p.Y) - center, rear);
            t.Check(riders.All(p => Vector2.Dot(new Vector2(p.GoalX,p.GoalY)-center,rear)>0),
                "车头下令时目标全在车尾");
            bool outside = true;
            for (int tick=0; tick<220; tick++)
            {
                world.Update(.05f);
                foreach (var p in riders)
                    if (Depth(p) <= 0)
                        outside &= Vector2.Distance(center,new(p.X,p.Y)) >= TransportSettings.Active.QueueClearance - .05f;
            }
            t.Check(outside, "绕行与路径平滑不横穿车头");
            t.Check(h.Cargo.Count == 0 && riders.All(p=>Depth(p)>0) &&
                riders.Select(p=>(p.X,p.Y)).Distinct().Count()==riders.Length,
                "装载间隔内全员分开在车尾排队");
            for (int tick=0; tick<300 && h.Cargo.Count<riders.Length; tick++) world.Update(.05f);
            t.Check(h.Cargo.Count==riders.Length, "队首依次进舱，尾队补位");
        }

        var w=new GameWorld(32,32);
        var craft=w.Spawn("lcrf",0,15.5f,15.5f,1);
        var a=w.Spawn("gi",0,21.75f,14.25f,2);
        var b=w.Spawn("gi",0,21.75f,16.25f,2);
        craft.SetBodyAngle(0);
        w.OrderLoad([a,b],craft);
        t.Check(a.GoalX > b.GoalX && a.GoalX < craft.X, "艇尾按候乘名单分配队位");
        w.ReversePassengerOrder(craft,true);
        w.Update(.05f);
        t.Check(b.GoalX > a.GoalX, "手工换序后实际队位同步");
        craft.SetBodyAngle(MathF.PI/2);
        w.Update(.05f);
        t.Check(a.GoalY < b.GoalY && b.GoalY < craft.Y, "艇身转向后队列跟随艇尾");
        w.OrderMoveGroup([a,b],26,26);
        w.Update(.5f);
        t.Check(a.BoardingHost==null && b.BoardingHost==null && w.BoardingQueueOf(craft).Count==0 &&
            a.GoalX>craft.X && b.GoalX>craft.X, "新移动指令释放队位，不再被旧指令拉回");

        var heli=w.Spawn("shad",0,12.5f,8.5f,2);
        heli.TakeOff();
        for (int i=0; i<80; i++) w.Update(.05f);
        heli.ToggleHelicopterLanding();
        for (int i=0; i<400 && !heli.IsManualLanded; i++) w.Update(.05f);
        heli.SetBodyAngle(0);
        var soldier=w.Spawn("gi",0,16.75f,8.25f,2);
        w.OrderLoad([soldier],heli);
        bool visitedRear=false;
        for(int i=0;i<300 && !soldier.IsLoaded;i++)
        {
            w.Update(.05f);
            visitedRear |= soldier.X < heli.X-1 && Math.Abs(soldier.Y-heli.Y)<1;
        }
        t.Check(visitedRear && soldier.IsLoaded && Math.Abs(soldier.RenderPosition(1).Y-heli.Y)>.5f,
            "侧门直升机先在机尾集合再从侧面登机");

        var saved=TransportSettings.Active;
        try
        {
            UnitRules.LoadFromIni("[TransportDoors]\nQueueGap=2\nQueueDistance=2.5\nQueueClearance=1.6\nBoardingDrawRange=0");
            var test=new GameWorld(32,32);
            var bus=test.Spawn("bfort",0,16.5f,16.5f,1);
            var first=test.Spawn("gi",0,21.75f,15.25f,2);
            var second=test.Spawn("gi",0,21.75f,17.25f,2);
            bus.SetBodyAngle(0);
            test.OrderLoad([first,second],bus);
            t.Check(first.GoalX <= bus.X-2.25f && first.GoalX-second.GoalX>=2 &&
                first.ApproachObstacle?.Radius>=1.6f && TransportSettings.Active.BoardingDrawRange==0,
                "INI 修改尾距、队距、绕行半径和调序范围");
            UnitRules.LoadFromIni("[TransportDoors]\nRearQueue=no");
            test.OrderLoad([first],bus);
            t.Check(first.ApproachObstacle==null && first.GoalX>bus.X-2, "可按配置恢复直达舱门");
        }
        finally
        {
            UnitRules.LoadFromIni(FormattableString.Invariant($"[TransportDoors]\nRearQueue={saved.RearQueue}\nQueueGap={saved.QueueGap}\nQueueDistance={saved.QueueDistance}\nQueueClearance={saved.QueueClearance}\nBoardingDrawRange={saved.BoardingDrawRange}"));
        }
    }
}
#endif
