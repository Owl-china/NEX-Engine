#if NEX_BETA
using System;
using System.IO;
using System.Linq;
using Nex.App;
using Nex.Core;
using Nex.Engine;
using static Nex.App.SkillCommand;

namespace Nex.Tests;

internal static class SkillPanelTests
{
    public static void Run(TestRunner t)
    {
        var catalog = SkillCatalog.Load();
        KratosPanels(t, catalog);
        var dir = Path.Combine(AppContext.BaseDirectory,"rules");
        InfantryRules.LoadFromIni(File.ReadAllText(Path.Combine(dir,"rulesmd.ini")));
        float range = InfantryRules.Get("gi")!.DeployedRange;
        InfantryRules.LoadFromIni(MotionTests.ReadBetaRules() ?? throw new FileNotFoundException("Beta 单位表"));
        t.Check(InfantryRules.Get("gi") is { CanDeploy:true } after && after.DeployedRange == range &&
            InfantryRules.Get("ggi") is { CanDeploy:true }, "移动参数覆盖后保留部署与副武器");
        var world = new GameWorld(32,32);
        var gi = world.Spawn("gi",0,3,4,2);
        var enemy = world.Spawn("gi",1,4,4,2);
        t.Check(catalog.CanExecute(gi,0,Deploy) && !catalog.CanExecute(enemy,0,Deploy),"部署只授权给己方");
        t.Check(catalog.For("GI",false).Single(x => x.Command == Deploy).Key == 'D',"读取类型与快捷键");
        gi.ToggleDeploy();
        t.Check(!catalog.CanExecute(gi,0,Move),"部署中阻止移动");
        var vehicle = world.Spawn("test_transport",0,5,6,2);
        vehicle.ConfigureTransport(false,5);
        t.Check(SkillCatalog.Supports(vehicle,Unload) && !catalog.CanExecute(vehicle,0,Unload),"空载时卸载可见但禁用");
        var passenger = world.Spawn("gi",0,5,5,2);
        passenger.EnterTransport(vehicle);
        t.Check(!catalog.CanExecute(passenger,0,Move),"载员不参与面板");
        var harv = world.Spawn("harv",0,8,8,2);
        t.Check(catalog.CanExecute(harv,0,Harvest) && !catalog.CanExecute(harv,0,Attack),"采矿车专属技能");
        var yard = new Structure(1,"nacnst",0,1,1,4,4,500);
        var factory = new Structure(2,"naweap",0,7,7,4,4,500);
        t.Check(SkillCatalog.Supports(yard,Pack) && !SkillCatalog.Supports(yard,Rally),"建造场打包");
        t.Check(SkillCatalog.Supports(factory,Rally) && !SkillCatalog.Supports(factory,Pack),"苏军工厂识别");
        var baseWorld = new GameWorld(32,32);
        baseWorld.PlaceStructure(BuildingCatalog.ConstructionYard,0,2,2,4,4,0);
        baseWorld.PlaceStructure(BuildingCatalog.PowerPlant,0,6,2,2,2,0);
        var a = baseWorld.PlaceStructure(BuildingCatalog.Barracks,0,2,7,3,2,0)!;
        var b = baseWorld.PlaceStructure(BuildingCatalog.Barracks,0,8,7,3,2,0)!;
        t.Check(baseWorld.QueueSidebarUnit(a,"gi") && baseWorld.QueueSidebarUnit(b,"engineer") &&
            baseWorld.QueueSidebarUnit(b,"gi"),"两座兵营可以独立下单");
        t.Check(baseWorld.ActiveBill(a,"gi") != null && baseWorld.ActiveBill(b,"gi") == null,
            "只显示本厂队首进度");
        t.Check(baseWorld.CancelProduction(b,"gi") && baseWorld.ProductionQueueCount(a,"gi")==1,
            "撤单不影响另一座兵营");
        foreach (var product in ProductCatalog.All)
            t.Check(catalog.For(product.UnitType,false).Any(x => x.Command == Move),product.UnitType+" 有移动按钮");
        foreach (var faction in new[]{Faction.Allied,Faction.Soviet})
        foreach (var tab in new[]{BuildTab.Structures,BuildTab.Defenses})
        foreach (var item in BuildTabCatalog.Items(tab,faction))
            t.Check(catalog.For(item.StructureType!,true).Any(x => x.Command == Repair),item.StructureType+" 有维修按钮");
        var restricted = new SkillCatalog("""
            [gi]
            Skills=Other
            UI.CommandSets=Custom
            [Custom]
            UI.Buttons=Btn
            [Btn]
            UI.Skill=Walk
            [Walk]
            Skill.Name=前进
            Skill.Command=Move
            """);
        t.Check(restricted.For("gi",false).Count==0,"未授予的技能不能仅凭配置按钮出现");
        var input = new InputState();
        input.RecordButton(BattleButton.Hotkey,12,14,'D');
        input.RecordButton(BattleButton.LeftDown,3,7);
        int calls=0;
        input.DispatchBattleButtons(button =>
        {
            if (button==BattleButton.Hotkey) t.Check(input.EventKey=='D' && calls++==0,"热键入队保留顺序");
            else t.Check(calls==1 && input.EventKey==0,"后续鼠标事件不复用按键");
        });
    }

    private static void KratosPanels(TestRunner t, SkillCatalog catalog)
    {
        var panel = new LocalCommandPanel();
        var orders = catalog.For("gi",false).Select(b => new PanelCell(b,b.Name,null)).ToList();
        panel.Arrange(orders);
        t.Check(orders.Select(c=>c.Button.Command).SequenceEqual(new[] { Move,Stop,Attack,Deploy }),
            "Orders 面板合并 Special，保留 D 部署");
        var factory = new Structure(8,"barracks",0,5,5,3,2,500);
        var buttons = catalog.For(factory.Type,true).Where(b => SkillCatalog.Supports(factory,b.Command))
            .Select(b=>new PanelCell(b,b.Name,null)).ToList();
        var page = buttons.ToList();
        panel.Arrange(page);
        t.Check(panel.Groups == 2 && panel.Base?.Products == true && page[2].Button.Command == Rally &&
            page[2].Slot == 3, "默认显示生产面板并选择集结点槽位");
        panel.Cycle();
        panel.Arrange(buttons);
        t.Check(panel.Base?.Products == false && buttons[0].Button.Command == Rally,"循环至精简操作面板");
        panel.Reset();
        var custom = new SkillCatalog("""
            [test]
            Skills=Walk,Halt
            UI.CommandSets=Commands,Aux
            [Commands]
            UI.Priority=7
            UI.Combine=Yes
            UI.Slot2=A,B
            UI.Buttons=More
            UI.X=400
            UI.Y=500
            [Aux]
            UI.Buttons=More
            [A]
            UI.Skill=Walk
            [B]
            UI.Skill=Halt
            [Walk]
            Skill.Name=前进
            Skill.Command=Move
            [Halt]
            Skill.Name=停止
            Skill.Command=Stop
            [More]
            UI.Action=OpenSet
            UI.CommandSet=MorePage
            UI.Text=展开
            [MorePage]
            UI.Buttons=Return
            [Return]
            UI.Action=Back
            UI.Text=返回
            """);
        var list = custom.For("test",false).Select(b=>new PanelCell(b,b.Name,b.Command==Move?"禁用":null)).ToList();
        panel.Arrange(list);
        t.Check(list.Count==2 && list[0].Button.Command==OpenSet && list[1].Button.Command==Stop,
            "槽位优先可用候选，合并去重并填空");
        foreach (var (width,height,bar) in new[]{(1024,768,168),(1920,1080,252),(3840,2160,336)})
        {
            var pos = panel.Base!.Position(width-bar,height,396,240);
            t.Check(pos.X+396<width-bar && pos.Y+240<height,"偏移量越界也不会被建造栏遮挡");
        }
        t.Check(panel.Navigate(list[0].Button) && panel.Overlay=="MorePage","压入子面板");
        t.Check(panel.Navigate(custom.For("test",false,panel.Overlay).Single()) && panel.Overlay==null,"返回主面板");
        var disabled=custom.For("test",false).Select(b=>new PanelCell(b,b.Name,"禁用")).ToList();
        panel.Arrange(disabled);
        t.Check(disabled.Count==2 && disabled[1].Button.Command==Move,"候选全部禁用时保留第一个");
    }
}
#endif
