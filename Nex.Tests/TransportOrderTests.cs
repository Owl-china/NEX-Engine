#if NEX_BETA
using System.Linq;
using Nex.Core;

namespace Nex.Tests;

internal static class TransportOrderTests
{
    private static (GameWorld World, Unit Ship, Unit A, Unit B, Unit Far) Dock()
    {
        var w = new GameWorld(16, 16);
        w.FillTerrain(8, 0, 8, 16, TerrainType.Water);
        Unit Tank(float x, float y) => w.Spawn("gtnk", Scenario.PlayerOwner, x, y, 2f);
        return (w, w.Spawn("lcrf", Scenario.PlayerOwner, 10.5f, 5.5f, 1f),
            Tank(7.5f, 5.5f), Tank(7.5f, 6.5f), Tank(1.5f, 1.5f));
    }

    internal static void Run(TestRunner t)
    {
        {
            var (w, ship, a, b, far) = Dock();
            w.OrderLoad([b, a, far], ship);
            t.Check(w.BoardingQueueOf(ship).SequenceEqual(new[] { a, b, far }), "默认候乘按世界顺序");
            t.Check(w.ReversePassengerOrder(ship, true) && w.ResetPassengerOrder(ship, true)
                && w.BoardingQueueOf(ship)[0] == a, "恢复候乘顺序");
            t.Check(w.MovePassenger(ship, b, 0, true) && w.MovePassenger(ship, far, 0, true),
                "连续调整候乘位置");
            w.SelectMany([a, b]);
            w.AssignControlGroup(2);
            w.Update(.05f);
            t.Check(b.IsLoaded && !far.IsLoaded && !a.IsLoaded && ship.Cargo.Count == 1,
                "远处队首不阻挡已经到达的优先乘员");
            t.Check(w.IsSelected(a) && !w.IsSelected(b) && w.ControlGroupIndexOf(a) == 2
                && w.ControlGroupIndexOf(b) == 0, "仅实际登船者退出选中和编队");
            w.Update(.05f);
            t.Check(!a.IsLoaded, "换序不跳过进舱间隔");
            w.OrderStop(far);
            t.Check(w.BoardingQueueOf(ship).SequenceEqual(new[] { a }), "取消候乘立即移出");
            for (int i = 0; i < 20 && !a.IsLoaded; i++) w.Update(.05f);
            t.Check(a.IsLoaded && w.BoardingQueueOf(ship).Count == 0, "后续乘员正常进入并清空队列");
        }
        {
            var (w, ship, a, b, c) = Dock();
            w.OrderLoad([b, c], ship);
            w.ReversePassengerOrder(ship, true);
            w.OrderLoad([a, b], ship);
            t.Check(w.BoardingQueueOf(ship).SequenceEqual(new[] { c, b, a }), "新候乘者追加，重复指令不插队");
            var enemy = w.Spawn("gtnk", Scenario.PlayerOwner + 1, 2, 12, 2);
            w.OrderLoad([enemy, ship], ship);
            t.Check(enemy.BoardingTransport == null && !w.MovePassenger(ship, enemy, 0, true)
                && !w.MovePassenger(ship, ship, 0, true) && !w.MovePassenger(ship, b, -1, true)
                && !w.MovePassenger(ship, b, 3, true) && !w.MovePassenger(ship, b, 0, false)
                && !new GameWorld(16, 16).ReversePassengerOrder(ship, true), "拒绝跨阵营、自载、越界和无效名单");
            c.TakeDamage(c.MaxHp * 2);
            t.Check(w.BoardingQueueOf(ship).SequenceEqual(new[] { b, a }), "候乘者阵亡后自动清理");
        }
        {
            var (w, ship, a, b, c) = Dock();
            foreach (var u in new[] { a, b, c })
            {
                ship.Cargo.Add(u);
                u.EnterTransport(ship);
            }
            t.Check(ship.PassengerAtExit(0) == c && w.MovePassenger(ship, a, 0, false)
                && ship.PassengerAtExit(1) == c && w.ResetPassengerOrder(ship, false)
                && ship.PassengerAtExit(0) == c, "卸载可恢复后进先出");
            t.Check(w.ReversePassengerOrder(ship, false) && w.MovePassenger(ship, b, 0, false)
                && ship.Cargo.SequenceEqual(new[] { a, b, c }) && !ship.IsUnloading,
                "自定义卸载不重排武器座位，不自行卸车");
            var d = w.Spawn("gtnk", Scenario.PlayerOwner, 7.5f, 5.5f, 2f);
            w.OrderLoad([d], ship);
            w.Update(.05f);
            t.Check(d.IsLoaded && ship.PassengerAtExit(3) == d, "新上车者追加到自定义卸载队尾");
            w.OrderUnloadAll(ship);
            w.Update(.05f);
            t.Check(b.IsLoaded && w.MovePassenger(ship, c, 0, false), "卸载间隔中允许调整下一位");
            for (int i = 0; i < 8; i++) w.Update(.05f);
            t.Check(!c.IsLoaded && ship.Cargo.SequenceEqual(new[] { a, b, d })
                && ship.PassengerAtExit(0) == b, "实际放出指定乘员，其余座位顺序不变");
            for (int i = 0; i < 40; i++) w.Update(.05f);
            t.Check(ship.Cargo.Count == 0 && !ship.IsUnloading && ship.ExitOrder == null,
                "全部卸载后释放自定义卸载表");
        }
    }
}
#endif
