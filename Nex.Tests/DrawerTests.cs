#if NEX_BETA
using System.Collections.Generic;
using System.Linq;
using Nex.Core;

namespace Nex.Tests;

internal static class DrawerTests
{
    public static void Run(TestRunner t)
    {
        var screen=Nex.App.ScopeView.Full.Scale(.21f,.72f,3,8);
        var cursor=screen.At(.21f,.72f);
        t.Check(System.Math.Abs(cursor.X-.21f)<.00001f&&System.Math.Abs(cursor.Y-.72f)<.00001f,"光标锚定缩放");
        var edge=screen.Scale(.25f,.67f,100,8).Place(-2,5);
        t.Check(edge.Zoom==8&&edge.X==0&&edge.At(1,1).Y==1&&edge.Scale(.25f,.7f,.001f,8)==Nex.App.ScopeView.Full,"倍率与边界钳制、全图复位");
        var radarCfg=new DrawerRules().Apply(UnitRules.ParseSections("[AlliedDrawer]\nZoomLimit=20\nWheelRows=3\nScopeSweep=no\nZoomStepPct=50"));
        int rest=0;
        t.Check(radarCfg.ZoomLimit==12&&!radarCfg.ScopeSweep&&radarCfg.ZoomStepPct==50&&
            Nex.App.Ra2Game.WheelRows(ref rest,-40,radarCfg.WheelRows)==0&&
            Nex.App.Ra2Game.WheelRows(ref rest,-80,radarCfg.WheelRows)==3&&
            Nex.App.Ra2Game.WheelRows(ref rest,240,radarCfg.WheelRows)==-6,"触控板小步累计、滚轮行数与 INI 配置");
        var options=new DrawerRules().Apply(UnitRules.ParseSections(
            "[AlliedDrawer]\nReserve=350\nHoldMs=1\nKeyDrawer=120\nTraceLimit=50000\nRecentMs=2000\nPollMs=100\n"));
        t.Check(options.HoldMs==120&&options.KeyDrawer==120&&options.TraceLimit==1500,"读取副屏参数并限制范围");
        var legacy=new GameWorld(48,48);
        legacy.EnableDrawer(options);
        t.Check(legacy.Drawer==null&&legacy.DispatchProduct("gi")==null,"非航电局不注册副屏");
        legacy.Avionics=new();
        legacy.EnableDrawer(options.Apply(UnitRules.ParseSections("[AlliedDrawer]\nEnabled=no\n")));
        t.Check(legacy.Drawer==null,"INI 总开关禁用副屏");
        GameWorld NewWorld()
        {
            var world=new GameWorld(48,48){Avionics=new()};
            world.EnableDrawer(options);
            world.PlaceStructure(BuildingCatalog.ConstructionYard,0,2,2,4,4,0);
            world.PlaceStructure(BuildingCatalog.PowerPlant,0,2,8,2,2,0);
            return world;
        }
        var w=NewWorld();
        const string hut=BuildingCatalog.Barracks;
        var a=w.PlaceStructure(hut,0,9,10,3,2,0)!;
        var b=w.PlaceStructure(hut,0,9,16,3,2,0)!;
        var enemy=w.PlaceStructure(hut,1,32,35,3,2,0)!;
        t.Check(!w.SetCircuit(enemy,true)&&!w.PrioritizeCircuit(enemy)&&!enemy.Disconnected,"不能干预敌方供电");
        w.AssignedFactory["gi"]=b.Id;
        var first=w.DispatchProduct("gi",(22,17))!;
        var next=w.DispatchProduct("gi")!;
        t.Check(w.ProductionQueueCount(a)==0&&w.ProductionQueueCount(b)==2&&first.Destination==(22f,17f)&&
            next.Destination==null&&!b.HasRally&&w.DispatchProduct("gi",(-2,3))==null,"固定工厂，单笔目的地，不改集结点，拒绝越界");
        int before=w.PowerUsageFor(0);
        t.Check(w.SetCircuit(b,true)&&w.PowerUsageFor(0)<before&&w.PowerOutputFor(0)-w.PowerUsageFor(0)==w.PowerFor(0),"断开单路后负载及电力余量一致");
        w.Update(.3f);
        t.Check(first.Paid==0&&w.SetCircuit(b,false),"断电工厂不推进订单");
        w.ProductionReserve=w.Credits-3;
        w.Update(.5f);
        t.Check(first.Paid==3&&first.Waiting&&w.Credits==w.ProductionReserve,"生产不得动用预留资金");
        w.ProductionReserve=0;
        t.Check(w.Expedite(next)&&w.ActiveBill(b,"gi")==next&&first.Paid==3,"插队保留原进度");
        int cash=w.Credits;
        t.Check(w.WithdrawOrder(first)&&!w.Expedite(first)&&w.Credits==cash+3,"撤单仅退实付，失效订单无法插队");
        next.Watched=true;
        for(int i=0;i<150&&w.Releases.Count==0;i++)w.Update(.1f);
        t.Check(w.Releases.TryDequeue(out var release)&&release.Bill==next&&w.Built.GetValueOrDefault("gi")==1,"跟拍只返回预约的成品");
        var soldier=w.Spawn("gi",0,20,20,2);
        w.SelectMany(new[]{soldier});w.AssignControlGroup(1);
        soldier.TakeDamage(soldier.MaxHp);
        w.Update(.2f);
        t.Check(w.Lost.GetValueOrDefault("gi")==1&&w.MissingMembers(1).Sum(m=>m.Count)==1,"保存编制，统计阵亡缺额");
        w.AutoTeams.Add(1);w.Update(.3f);
        t.Check(w.QueuedCountFor(0,"gi")==1&&w.RefillTeam(1)==0&&!w.MissingMembers(1).Any(),"自动补员扣除待产，不重复下单");
        for(int i=0;i<150&&w.ControlGroup(1).Count==0;i++)w.Update(.1f);
        t.Check(w.ControlGroup(1).Count==1&&w.QueuedCountFor(0,"gi")==0,"补员自动入队");
        w.Loops.Add("gi");w.Update(.3f);w.Update(.2f);
        t.Check(w.QueuedCountFor(0,"gi")==1,"循环仅补一笔在途订单");
        w.Loops.Clear();
        a.TakeDamage(a.MaxHp*.5f);w.RepairAt=80;w.Update(.2f);
        t.Check(w.IsRepairing(a)&&w.RepairAll(true)>0&&!w.IsRepairing(a)&&w.RepairAt==0,"自动维修按阈值启动，全停关闭阈值");
        a.TakeDamage(a.MaxHp);w.Update(.2f);
        t.Check(w.Ruins.Count==1&&w.Ruins[0].X==a.X&&w.Ruins[0].Type==hut,"战损保留原址");
        w.Update(2.5f);
        t.Check(w.Ruins.Count==0,"遵循 INI 原址保留时间");
        var grid=NewWorld();
        var loads=new List<Structure>();
        for(int i=0;i<9;i++)loads.Add(grid.PlaceStructure(BuildingCatalog.WarFactory,0,10,i*5+2,5,3,0)!);
        t.Check(grid.PowerFor(0)<0,"配电测试包含建造厂发电量并确实过载");
        var important=loads[^1];grid.PrioritizeCircuit(important);
        grid.SetLoadShedding(true);
        t.Check(grid.PowerFor(0)>=0&&!important.Disconnected&&loads.Any(s=>s.Shed),"缺电先切除低优先级负载");
        grid.PlaceStructure(BuildingCatalog.PowerPlant,0,5,10,2,2,0);
        grid.Update(.2f);
        t.Check(loads.All(s=>!s.Disconnected),"发电充足后自动恢复供电");
    }
}
#endif
