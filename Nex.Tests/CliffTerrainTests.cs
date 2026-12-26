#if NEX_BETA
using System;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class CliffTerrainTests
{
    public static void Run(TestRunner t)
    {
        var saved = CliffTerrainRules.Active;
        try
        {
            var defaults = new CliffTerrainRules();
            var rules = defaults.Apply(UnitRules.ParseSections(
                "[CliffTerrain]\nConnectedExits=no\nExitRadius=99\nPreserveBase=no\nSpecialCliffs=no\nSteepSlopes=no"));
            t.Check(rules == new CliffTerrainRules(false,false,16,false,false),"可逐项关闭悬崖修正并限制出口范围");
            var config = defaults.Apply(UnitRules.ParseSections("[CliffTerrain]\nCliffSets=wcliff, NewCliff"));
            t.Check(config.IsCliffSet("newcliff") && !config.IsCliffSet("ramp") && !rules.IsCliffSet("cliff"),
                "模板覆盖独立于画质和美术替换");
            CliffTerrainRules.Active = defaults;
            for (int i=1;i<=12;i++)
                t.Check(WeatherLabSlope.FromRamp(4,i) == WeatherLabSlope.FromMask(4,WeatherLabSlope.MaskForRamp(i)),
                    "单级坡保持已有角点 "+i);
            WeatherLabSlope[] expected = [new(4,5,6,5),new(5,4,5,6),new(6,5,4,5),new(5,6,5,4)];
            for (int i=13;i<=16;i++)
            {
                var slope = WeatherLabSlope.FromRamp(4,i);
                t.Check(slope == expected[i-13] && slope.Height(.5f,.5f)==5,"双级坡角点与中心 "+i);
                float lift = slope.RayLift(-2,-2);
                t.Check(i==13 ? float.IsNegativeInfinity(lift) : lift==2.5f,"陡坡中央反投影 "+i);
                t.Check(float.IsFinite(slope.ProjectedHeight(30,-60)),"陡坡像素高度有限 "+i);
            }

            var world = new GameWorld(24,24);
            int owner = Scenario.PlayerOwner;
            world.AddCredits(owner,50000);
            Structure? Place(BuildingDefinition def,int x,int y) =>
                world.PlaceStructure(def.Type,owner,x,y,def.Width,def.Height,0,true);
            Place(BuildingCatalog.PowerPlantDef,6,7);
            var site = Place(BuildingCatalog.BarracksDef,8,8);
            if (site == null || !world.EnqueueProduction(site,"gi"))
            {
                t.Check(false,"崖边兵营开始训练");
                return;
            }
            int door = site.X+site.Width/2, y=site.Y+site.Height;
            var levels = new byte[world.Width*world.Height];
            Array.Fill(levels,(byte)TerrainHeight.CliffRise,y*world.Width,levels.Length-y*world.Width);
            world.SetTileLevels(levels);
            void Tick(int n)
            {
                for (int j=0;j<n && world.Units.Count==0;j++) world.Update(1f/60);
            }
            Tick(3600);
            t.Check(world.Units.Count==0,"正面全是四级落差时保留生产订单");
            world.SetTileLevels(new byte[levels.Length]);
            world.FillTerrain(door,y,1,1,TerrainType.Rock);
            CliffTerrainRules.Active = defaults.Apply(UnitRules.ParseSections("[CliffTerrain]\nExitRadius=0"));
            Tick(2);
            t.Check(world.Units.Count==0,"出口搜索范围为零时只检查正门");
            CliffTerrainRules.Active = defaults;
            Tick(2);
            t.Check(world.Units.Count==1,"侧面门格腾空后原订单出兵");
            foreach (var u in world.Units)
                t.Check((int)u.Y==y && Math.Abs((int)u.X-door)==1,"同一侧备用门格避开岩壁");
        }
        finally { CliffTerrainRules.Active = saved; }
    }
}
#endif
