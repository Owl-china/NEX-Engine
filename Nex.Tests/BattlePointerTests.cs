#if NEX_BETA
using Nex.App;
using Nex.Core;
namespace Nex.Tests;

internal static class BattlePointerTests
{
    public static void Run(TestRunner t)
    {
        // 句柄低字既可以不是 1，也可能刚好是 1。高字携带 WM_MOUSEMOVE。
        System.IntPtr hwnd = (System.IntPtr)0x42ff, other = (System.IntPtr)0x10001;
        System.IntPtr client = (System.IntPtr)0x02000001, border = (System.IntPtr)0x0200000a;
        t.Check(Nex.Engine.GameWindow.OwnsClientHit(hwnd,hwnd,client,hwnd,false) &&
            !Nex.Engine.GameWindow.OwnsClientHit(other,other,border,other,false),
            "移动时按 lParam 低字接管客户区，边框继续用系统光标");
        t.Check(!Nex.Engine.GameWindow.OwnsClientHit(hwnd,other,client,hwnd,false) &&
            !Nex.Engine.GameWindow.OwnsClientHit(hwnd,hwnd,client,other,false) &&
            !Nex.Engine.GameWindow.OwnsClientHit(hwnd,hwnd,client,hwnd,true),
            "子窗口、切走、显式系统模式均不接管");
        t.Check(PointerRules.ResolveFrame(BattlePointer.Enter,.1f,5,out int missing)==BattlePointer.Arrow &&
            missing==0 && PointerRules.ResolveFrame(BattlePointer.Unload,0,120,out int unload)==BattlePointer.Unload &&
            unload==110, "游戏缺帧时仅回退到游戏箭头，保留可用的下车指针");
        var ini = SkillCatalog.Load();
        var off = new SkillCatalog("[BattlePointer]\nClickUnload=no\nSpyAppearance=no\nActionLineFrames=0");
        var on = new SkillCatalog("[BattlePointer]\nSpyAppearance=yes\nCopyFriendly=yes\nActionLineFrames=9");
        const int owner = Scenario.PlayerOwner;
        var map=new GameWorld(40,40);
        var first=map.PlaceStructure(BuildingCatalog.Barracks,owner,3,3,3,2,0)!;
        var next=map.PlaceStructure(BuildingCatalog.Barracks,owner,12,3,3,2,0)!;
        var enemyFactory=map.PlaceStructure(BuildingCatalog.Barracks,owner+1,23,3,3,2,0)!;
        var unfinished=map.PlaceStructure(BuildingCatalog.Barracks,owner,3,16,3,2,0,complete:false)!;
        var power=map.PlaceStructure(BuildingCatalog.PowerPlant,owner,14,16,2,2,0)!;
        var quiet=new SkillCatalog("[BattlePointer]\nPrimaryExitCursor=no\nPrimaryExitSound=MenuClick\nPrimaryExitVolume=0");
        t.Check(PointerRules.Factory(ini,map,first)==null,"未选中建筑保持普通选择指针");
        map.SelectStructure(first);
        t.Check(PointerRules.Factory(ini,map,first)==BattlePointer.PrimaryExit &&
            PointerRules.Factory(ini,map,next)==null && PointerRules.Factory(quiet,map,first)==null,
            "只有选中的可切换建筑显示主厂光标，指针提示可关闭");
        t.Check(ini.PrimaryExitSound=="EVA_PrimaryBuildingSelected" && ini.PrimaryExitVolume>0 &&
            quiet.PrimaryExitSound=="MenuClick" && quiet.PrimaryExitVolume==0,"主厂语音事件和音量可配置");
        t.Check(map.SetPrimaryExit(first) && !map.SetPrimaryExit(first) &&
            PointerRules.Factory(ini,map,first)==null,"当前主厂不重复触发指针或切换成功通知");
        foreach(var site in new[]{enemyFactory,unfinished,power})
        {
            map.SelectStructure(site);
            t.Check(PointerRules.Factory(ini,map,site)==null && !map.SetPrimaryExit(site),
                "敌方、施工中或非生产建筑不能指定主厂 "+site.Id);
        }
        map.SelectStructure(next);
        t.Check(PointerRules.Factory(ini,map,next)==BattlePointer.PrimaryExit && map.SetPrimaryExit(next)
            && !first.PrimaryExit && next.PrimaryExit,"同类第二座兵营可以接替主厂");
        t.Check(PointerRules.Frame(BattlePointer.PrimaryExit,0)==110 &&
            PointerRules.Frame(BattlePointer.PrimaryExit,.56f)==118 &&
            PointerRules.Frame(BattlePointer.PrimaryExit,.61f)==110 &&
            PointerRules.ResolveFrame(BattlePointer.PrimaryExit,0,110,out _)==BattlePointer.Arrow,
            "主厂使用部署九帧并正确回绕，缺帧回退到游戏箭头");
        var spy = new Unit(1,"spy",owner,2,2,3);
        spy.ConfigureInfiltrator(true);
        var foe = new Unit(2,"cons",owner+1,3,3,3);
        var gi = new Unit(3,"gi",owner,4,4,3);
        var car = new Unit(4,"fv",owner,5,5,3);
        car.ConfigureTransport(false,1);
        var group = new[] { spy };
        t.Check(PointerRules.Special(ini,group,foe,owner,false)==BattlePointer.Disguise &&
            PointerRules.Special(off,group,foe,owner,false)==null,"间谍复制外观遵循技能配置");
        t.Check(PointerRules.Special(ini,group,gi,owner,false)==null &&
            PointerRules.Special(on,group,gi,owner,false)==BattlePointer.Disguise,"友军默认仍可点选");
        t.Check(PointerRules.Special(ini,new[]{spy,gi},foe,owner,false)==null &&
            PointerRules.Special(ini,group,spy,owner,true)==BattlePointer.Disguise,"混编不变身，单选可以还原");
        t.Check(PointerRules.Special(ini,new[]{car},car,owner,false)==null &&
            PointerRules.CanBoard(gi,car) && !PointerRules.CanBoard(foe,car),"空车不提示卸载，只允许友军登车");
        car.Cargo.Add(gi);
        t.Check(!PointerRules.CanBoard(spy,car) &&
            PointerRules.Special(ini,new[]{car},car,owner,false)==BattlePointer.Unload &&
            PointerRules.Special(off,new[]{car},car,owner,false)==null,"满载不可再上车，原地卸车遵循配置");
        var enemy = new Structure(7,BuildingCatalog.Refinery,owner+1,3,3,4,3,100);
        var plant = new Structure(8,BuildingCatalog.PowerPlant,owner+1,3,3,2,2,100);
        t.Check(PointerRules.Infiltrate(enemy,owner)==BattlePointer.Spy &&
            PointerRules.Infiltrate(plant,owner)==BattlePointer.SpyPower &&
            PointerRules.Infiltrate(enemy,owner+1)==BattlePointer.NoEnter,"敌方建筑、电厂、己方建筑指针区分");
        spy.MoveTo(6,6);
        t.Check(PointerRules.ShowLine(spy,1,ini.ActionLineFrames) && !PointerRules.ShowLine(spy,1,on.ActionLineFrames)
            && !PointerRules.ShowLine(spy,0,off.ActionLineFrames) && !PointerRules.ShowLine(spy,2,ini.ActionLineFrames),
            "直达命令的指令线遵循逻辑帧数，支持关闭");
        t.Check(PointerRules.Frame(BattlePointer.Enter,0)==89 && PointerRules.Frame(BattlePointer.Enter,.61f)==98 &&
            PointerRules.Frame(BattlePointer.Enter,.69f)==89 && PointerRules.Frame(BattlePointer.NoEnter,10)==99,
            "上车动画不会越到禁止帧");
    }
}
#endif
