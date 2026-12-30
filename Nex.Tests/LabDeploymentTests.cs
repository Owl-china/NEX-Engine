#if NEX_BETA
using System.Linq;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class LabDeploymentTests
{
    internal static void Run(TestRunner t)
    {
        if(BattleRules.Active==null)Ra2Game.LoadRules(null);
        const int c=WeatherLabMap.Center;
        // 仅分配能容纳观测站的空世界，不加载地形和美术资源。
        var empty=new GameWorld(c+12,c+12);
        WeatherLabMap.Populate(empty,Faction.Soviet,startBase:false,tanks:0,fleet:false);
        t.Check(empty.PlayerFaction==Faction.Soviet && empty.Units.Count==0 && empty.Structures.Count==0,
            "关闭观测站、坦克和舰队后保留阵营与空场");
        WeatherLabMap.Populate(empty,Faction.Soviet,startBase:false,tanks:10,fleet:false);
        t.Check(empty.Structures.Count==0 && empty.Units.Count==10 && empty.Units.All(u=>
            u.Type=="htnk" && u.Owner==Scenario.PlayerOwner && u.Y==c+2.5f &&
            WeatherLabMap.Ground((int)u.X-(int)u.Y,(int)u.X+(int)u.Y-2*c)>0) &&
            empty.Units.Select(u=>u.X).Distinct().Count()==10,"十辆苏军坦克独立部署，不重叠、不入海");

        var station=new GameWorld(c+12,c+12);
        WeatherLabMap.Populate(station,Faction.Allied);
        var tanks=station.Units.Where(u=>u.Type=="gtnk").ToArray();
        t.Check(station.Structures.Count==3 && tanks.Length==3 &&
            tanks.Select(u=>u.X).SequenceEqual(new[]{c-1.5f,c+.5f,c+2.5f}) &&
            tanks.All(u=>u.Y==c+2.5f) && station.Units.Count(u=>!u.IsAircraft)==8,
            "观测站默认保留三座建筑、原位三辆坦克与五艘舰船");
    }
}
#endif
