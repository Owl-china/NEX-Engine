#if NEX_BETA
using System;
using System.IO;
using System.Linq;
using Nex.App;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static class GroundBridgeTests
{
    internal static void Run(TestRunner t,Ra2AssetLibrary lib,FrontierRules cfg,FrontierBridge fixture)
    {
        var w=FrontierAiTrials.Terrain(lib,lib.GameDirectory,cfg);
        var bridge=fixture.Place(w)??throw new InvalidDataException("Missing Frontier bridge");
        w.Fog.FullVisibility=true;
        const int lane=87;
        int mid=bridge.X+bridge.Width/2,west=bridge.X-3,east=bridge.X+bridge.Width+3;
        int water=bridge.Y+bridge.Cells/2;

        // The actual north bank has a flat dry shelf and an adjacent graded
        // shoulder. Check the high corner of the slope, not just its base level.
        for(int x=bridge.X;x<bridge.X+bridge.Width;x++)
            t.Check(w.LevelAt(x,lane)==0 && w.TerrainAt(x,lane)==TerrainType.Clear &&
                w.CanDriveBelow(x,lane),$"五境前哨桥下干地可通车 ({x},{lane})");
        t.Check(w.TerrainAt(mid,water)==TerrainType.Water && !w.CanDriveBelow(mid,water,true) &&
            w.IsPassable(mid,water,false,false,true),"桥下航道只供水上单位通行，坦克不可沿海床行驶");
        t.Check(w.TerrainAt(mid,bridge.Y+1)==TerrainType.Clear && w.LevelAt(mid,bridge.Y+1)==2 &&
            !w.CanDriveBelow(mid,bridge.Y+1,true) && w.CanDriveBelow(mid,bridge.Y+2),
            "坡顶净空一级禁止通车，相邻净空两级的坡格允许通行");

        void Tick(int n){for(int i=0;i<n;i++)w.Update(1f/30);}
        static bool At(Unit u,int x,int y) => !u.IsDead && (int)u.X==x && (int)u.Y==y;
        // Check every occupied frame so a shortcut that rises to deck height and
        // drops back to ground before the destination cannot satisfy the trial.
        void Drive(Unit u,int x,int y,bool below,string label)
        {
            // Clicking directly on the span targets its top. Stop a crossing
            // vehicle at the centre using the ordinary stop command.
            bool park=below && x==mid;
            w.OrderMove(u,(park?east:x)+.5f,y+.5f);
            bool entered=false,wrongLayer=false;
            for(int i=0;i<480;i++)
            {
                Tick(1);
                if(park && Math.Abs(u.X-mid-.5f)<.09f)u.Stop();
                if(bridge.Contains((int)u.X,(int)u.Y))
                {
                    entered=true;
                    wrongLayer|=w.OnBridge(u)==below || w.UnderBridge(u)!=below;
                }
                if(i>=15 && u.State!=UnitState.Moving && At(u,x,y))break;
            }
            bool arrived=At(u,x,y) && u.State!=UnitState.Moving;
            t.Check(entered && !wrongLayer && arrived,
                $"{label} 终点 ({u.X:F2},{u.Y:F2}) 进入桥区={entered} 跳层={wrongLayer}");
        }

        var finder=new Pathfinder(w);
        var starts=Enumerable.Repeat((east,lane),20).ToArray();
        var series=finder.FindPathsToSharedGoal(starts,west,lane);
        t.Check(series.All(route=>route!=null && route.Count==east-west && route.All(p=>p.Y==lane)),
            "车队共享反向距离场经地面通过高架桥");
        var upper=w.Spawn("gtnk",0,mid+.5f,bridge.Y-4.5f,2);
        Drive(upper,mid,lane,false,"坦克由北桥头上桥，到干地上方驻车");
        upper.Stop();
        var lower=w.Spawn("htnk",0,east+.5f,lane+.5f,2);
        Drive(lower,west,lane,true,"犀牛从东侧横穿停有灰熊的高桥下方");
        t.Check(At(upper,mid,lane) && w.OnBridge(upper) && !w.UnderBridge(lower),
            "上下层交会无推挤，驶出桥下清除下层标记");
        Drive(lower,mid,lane,true,"从西侧改令驶入桥下，允许与桥上坦克同格停车");
        lower.Stop();
        Tick(30);
        bool Stacked() => At(upper,mid,lane) && w.OnBridge(upper) && !w.UnderBridge(upper) &&
            At(lower,mid,lane) && w.UnderBridge(lower) && !w.OnBridge(lower);
        t.Check(Stacked(),"同格停车一秒仍分属两个高度层");
        Drive(lower,west,lane,true,"在桥下停车后重新下令向原入口折返");
        Drive(lower,mid,lane,true,"折返后再次在桥下驻车");
        lower.Stop();
        t.Check(Stacked(),"断桥前上下两辆坦克在同一格");

        float lowerHp=lower.Hp;
        bool struck=w.DamageBridge(mid,lane,bridge.MaxHp);
        Tick(15);
        t.Check(finder.FindPath(east,lane,west,lane) is {} dry && dry.Any(p=>bridge.Contains(p.X,p.Y)) &&
            !w.IsPassable(mid,lane),"断桥时保留原地面路径，桥面仍不可进入");
        t.Check(struck && !bridge.Intact && upper.IsDead && At(lower,mid,lane) &&
            lower.Hp==lowerHp && !w.OnBridge(lower),"坍塌只伤及桥上坦克，桥下坦克原地无损");
        var engineer=w.Spawn(ProductCatalog.EngineerType,0,mid+3.25f,bridge.Y-2.75f,2);
        bool ordered=w.OrderBridgeRepair(engineer,mid,lane);
        for(int i=0;i<360 && !bridge.Intact;i++)Tick(1);
        Tick(15);
        t.Check(ordered && bridge.Intact && w.GetUnit(engineer.Id)==null && At(lower,mid,lane) &&
            lower.Hp==lowerHp && w.UnderBridge(lower) && !w.OnBridge(lower),
            "工程师修桥后，原地车辆仍在桥下");
        Drive(lower,east,lane-1,true,"修桥后从下层斜向驶出");
        Drive(lower,west,lane,true,"经相邻干地斜穿桥区不跳到桥面");
        var above=w.Spawn("gi",0,mid+.25f,lane+.25f,2);
        Drive(lower,east,lane,true,"上方步兵不阻拦下层横穿");
        t.Check(!above.IsDead && w.OnBridge(above),"车辆不能碾压上层步兵");
        w.FillTerrain(mid,lane,1,1,TerrainType.Rock);
        t.Check(!w.CanDriveBelow(mid,lane,true) && w.IsPassable(mid,lane) &&
            finder.FindPath(east,lane,west,lane) is {} detour && !detour.Contains((mid,lane)),
            "桥下岩地挡车，桥上仍然通行");
        // Rotate an additional test span on the flat centre of the same map.
        // The pathfinder above already owns a cache for the original crossing.
        int c=FrontierMap.Center;
        var rotated=w.AddBridge(c-4,c-1,true,9,3,4,true,true,"High");
        var wide=finder.FindPath(c,c-4,c,c+4,clearance:1);
        t.Check(rotated!=null && wide is {Count:8} && wide.All(p=>p.X==c),
            "新增横向高桥后，三格宽载具可从侧面直行下穿");
        w.FillTerrain(c+1,c,1,1,TerrainType.Rock);
        t.Check(finder.FindPath(c,c-4,c,c+4,clearance:1)?.All(p=>p.X==c)!=true,
            "车辆中心可走但侧边有桥墩时需绕行");
    }
}
#endif
