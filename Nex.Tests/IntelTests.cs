#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static partial class StockParityTests
{
    static partial void Further(TestRunner t,BattleRules rules)
    {
        var w=World();
        Put(w,"gawall",10,10);
        t.Check(!w.WithinBase(0,11,10,2,2,2),"围墙 BaseNormal=no 不能向外延伸基地");
        t.Check(w.PlaceStructure("power",0,11,10,2,2,800,false)==null,"正式建造检查前置与建造支点");
        var yard=Put(w,"gacnst",22,22);
        int edge=yard.X+yard.Width+rules.Site("power")!.Adjacent;
        t.Check(w.WithinBase(0,edge,22,2,2,2)&&!w.WithinBase(0,edge+1,22,2,2,2),"建造厂到新建筑按边缘间距判定");
        t.Check(w.PlaceStructure("power",0,edge+1,22,2,2,800,false)==null,"下单时拦截超出建造范围的电厂");
        var plant=BuildingCatalog.Get("power");
        t.Check(w.PlaceStructure("power",0,edge,22,plant.Width,plant.Height,plant.Cost,false) is {IsUnderConstruction:true},"建造边界内的电厂可开工");
        var air=World();
        var fog=new FogOfWar(72,72);
        Put(air,"namisl",34,35,1);
        fog.Recompute(air,0);
        t.Check(fog.IsVisible(35,36) && !fog.IsExplored(60,60),"建成核弹井只揭示周围视野");
        fog.Recompute(air,0);
        t.Check(fog.StateAt(35,36)==FogState.Explored,"超武不应持续提供敌军视野");
        Put(air,"gaspysat",3,4);
        t.Check(!air.HasRadar(0),"断电卫星不提供雷达");
        Put(air,"power",9,3);
        t.Check(air.HasRadar(0),"通电卫星提供雷达");
        var shad=air.Spawn("shad",1,38,30,1);
        var beagle=air.Spawn("beag",1,43,30,1);
        fog.Recompute(air,0);
        t.Check(fog.IsVisible(shad) && fog.IsVisible(beagle),"雷达隐形不阻断正常战场视野");
        t.Check(air.OnRadar(shad,1) && !air.OnRadar(shad,0) && air.OnRadar(beagle,0),"夜鹰运输直升机雷达隐形且黑鹰战机正常显示");
        air.FillTerrain(10,20,50,20,TerrainType.Water);
        var sub=air.Spawn("sub",1,28,25,1);
        var squid=air.Spawn("sqd",1,35,25,1);
        var dolphin=air.Spawn("dlph",1,41,25,1);
        fog.Recompute(air,0);
        t.Check(fog.IsVisible(28,25) && !fog.IsVisible(sub) && !fog.IsVisible(squid) && !fog.IsVisible(dolphin),"间谍卫星不能直接发现潜航的潜艇、乌贼、海豚");
        var dd=air.Spawn("dest",0,19.95f,25,1);
        t.Check(air.HiddenInWater(sub,0) && !air.HiddenInWater(sub,1),"声呐范围外潜艇只对敌方隐形");
        dd.SetPosition(20,25);
        t.Check(fog.IsVisible(sub) && air.OnRadar(sub,0) && dd.SensorRadius==8,"驱逐舰刚好八格发现潜艇");
        var plane=air.Units.Single(u=>u.HomeCarrierId==dd.Id);
        for(int i=0;i<42 && plane.Target!=sub;i++)air.Update(1f/30);
        t.Check(plane.Target==sub && plane.ParkedPadIndex<0,"声呐八格边界触发反潜机");
        var sea=World();
        sea.FillTerrain(0,0,72,72,TerrainType.Water);
        var boat=sea.Spawn("sub",1,38,38,1);
        boat.ToggleDive();
        Advance(sea,2.5f);
        t.Check(!sea.HiddenInWater(boat,0),"上浮后可见");
        boat.ToggleDive();
        Advance(sea,2.5f);
        t.Check(boat.IsSubmerged && !sea.HiddenInWater(boat,0),"重新潜入后按 CloakDelay 延迟隐身");
        Advance(sea,2);
        t.Check(sea.HiddenInWater(boat,0),"重新潜入后经过过渡期恢复隐蔽");
        var troops=World();
        var dog=troops.Spawn("adog",0,11,11,1);
        var bot=troops.Spawn("dron",0,15,11,1);
        t.Check(dog.ScanBound(1)==10 && bot.ScanBound(1)==10,"警犬及恐怖机器人按区域警戒与虚拟探测武器搜索");
        t.Check(!troops.IsProductUnlocked(0,"cleg"),"未取得替代科技不能造超时空军团兵");
        NavalAirDefense(t,rules,false);
        NavalAirDefense(t,rules,true);
    }

    private static void NavalAirDefense(TestRunner t,BattleRules rules,bool elite)
    {
        var sea=World();
        sea.FillTerrain(0,0,72,72,TerrainType.Water);
        var aa=sea.Spawn("aegis",0,20,20,1);
        if(elite)for(int i=0;i<Unit.EliteKillCount;i++)aa.RegisterKill();
        var air=Enumerable.Range(0,3).Select(i=>sea.Spawn("jumpjet",1,28,20+2*i,1,5000)).ToArray();
        sea.OrderAttack(new[]{aa},air[0]);
        var shots=new List<int>();
        var seen=new HashSet<Shell>();
        int burst=elite?2:1;
        for(int i=0;i<260 && shots.Count<4*burst;i++)
        {
            sea.Update(1f/60);
            foreach(var shot in sea.Shells)
                if(shot.Shooter==aa && shot.Target is Unit enemy && seen.Add(shot))shots.Add(enemy.Id);
        }
        string kind=elite?"精英神盾":"神盾";
        t.Check(aa.ScatterTargets==1 && aa.DistributedTargets!=null,kind+"使用原版轮射，不成倍复制伤害");
        t.Check(shots.Count==4*burst && shots.Take(3*burst).Distinct().Count()==3 &&
                shots[0]==shots[3*burst] && (!elite || shots.Chunk(2).All(pair=>pair.Distinct().Count()==1)),
            kind+"轮换三个目标，一轮按武器连发数发射，实际 "+string.Join(",",shots));
    }

    private static void CheckIntelChanges(TestRunner t,GameWorld w)
    {
        t.Check(w.IsProductUnlocked(0,"cleg") && w.ProductionRequirements(0,"cleg",false).SequenceEqual(new[]{"power"}),
            "切换 PrerequisiteOverride 后界面与实际前置均使用电厂");
        var lab=World();
        Put(lab,"gawall",4,4);
        t.Check(lab.WithinBase(0,5,4,2,2,2),"关闭支点过滤后围墙也能延伸基地");
        t.Check(lab.OnRadar(lab.Spawn("shad",1,21,22,1),0) && !lab.HiddenInWater(lab.Spawn("sub",1,28,25,1),0),"关闭雷达隐形和潜航隐形");
        t.EqualFloat(15,lab.Spawn("adog",0,7,7,1).ScanBound(1),"INI 变更区域警戒倍率");
    }
}
#endif
