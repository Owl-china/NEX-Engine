#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

// Resolve the actual registry, including added profiles and shared runtime aliases.
// No separate list of units is maintained in the movement system.
internal static class MotionRoster
{
    internal static IEnumerable<string> Profiles() => UnitRules.RegisteredTypes
        .Concat(InfantryRules.RegisteredTypes)
        .Concat(OriginalUnits.Active!.Entries.Select(r => r.Type))
        .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase);

    internal static bool MissileProfile(Unit u) => BattleRules.Active?.Actor(u.ProfileType).Has("MissileSpawn") == true;

    private static string Mode(Unit u)
    {
        if (u.IsWildlife) return "中立动物";
        if (MissileProfile(u)) return "导弹代理";
        if (u.HasJetpack) return "喷气步兵";
        if (u.IsTeleporter) return "超时空";
        if (u.Driver == MovementDriver.Airship) return "飞艇";
        if (u.IsAircraft) return u.IsHelicopter ? "旋翼悬停" : "固定翼";
        if (u.IsNaval && u.Ship.Class == ShipClass.None) return u.IsSubmarine ? "潜水生物" : "水生单位";
        if (u.IsSubmarine) return "潜航";
        if (GameWorld.AccessOf(u) == MarineAccess.Amphibious) return "两栖";
        if (u.IsHovering) return !u.IsVehicle ? "跨水步兵" : u.IsNaval ? "气垫艇" : "悬浮车";
        if (u.IsNaval) return "舰船";
        return u.IsVehicle ? "地面车" : "步兵";
    }

    internal static void Write()
    {
        Ra2Game.LoadRules(null);
        var w = new GameWorld(100, 100);
        var rows = Profiles().Select(type => w.Spawn(type, 0, 40.5f, 40.5f, 0)).ToArray();
        var inv = CultureInfo.InvariantCulture;
        string Number(float value) => value.ToString("0.###", inv);
        Console.WriteLine("# NEX Beta 单位运动总表\n");
        Console.WriteLine($"从已加载的单位、步兵和原版映射表读取并生成了 {rows.Length} 个独立配置。共享运行代号的变体按配置分别列出。\n");
        Console.WriteLine("速度单位为格每秒，取无风、无晋升、无地表修正的生成值。高度单位为格，分列巡航目标、喷气高度和悬浮显示高度。悬浮高度不释放地面占格。力场重量只用于通用 Field，龙卷风和深海漩涡保留各自的配置。\n");
        Console.WriteLine("驱动表示收到普通航点时的处理方式。传送、动物、乘员、舰载停靠和导弹代理有自己的接管时机。海域列表示通行分类，实际能否进入还取决于地图水深和障碍。导弹代理的运行轨迹由弹体决定。中立动物的活动区域由生态系统管理。\n");
        Console.WriteLine(string.Join("　", rows.GroupBy(Mode).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => $"{g.Key} {g.Count()}")) + "\n");
        Console.WriteLine("|运动类型|配置代号|运行代号|驱动|海域通行|初始速度|高度|舰船分级|力场重量|");
        Console.WriteLine("|---|---|---|---|---|---:|---|---|---:|");
        foreach (var u in rows.OrderBy(Mode, StringComparer.Ordinal).ThenBy(x => x.ProfileType, StringComparer.Ordinal))
        {
            string height = MissileProfile(u) ? "随弹体" : u.IsAircraft ? "巡航 " + Number(u.FlightAltitude) :
                u.HasJetpack ? "喷气 " + Number(u.Altitude) :
                u.IsVehicle && u.IsHovering ? "显示 " + Number(Unit.HoverHeight) : "—";
            string access = u.IsAircraft || u.HasJetpack || u.IsTeleporter || u.IsWildlife || MissileProfile(u) ? "—" : GameWorld.AccessOf(u).ToString();
            string driver = u.IsWildlife ? "Wildlife" : MissileProfile(u) ? "Projectile" : u.IsTeleporter ? "Warp" : u.Driver.ToString();
            string weight = u.IsWildlife || MissileProfile(u) ? "—" : Number(MotionBindings.WeightFor(u));
            string ship = u.Ship.Class == ShipClass.None ? "—" : u.Ship.Class.ToString();
            Console.WriteLine($"|{Mode(u)}|{u.ProfileType}|{u.Type}|{driver}|{access}|{Number(u.Speed)}|{height}|{ship}|{weight}|");
        }
    }
}
#endif
