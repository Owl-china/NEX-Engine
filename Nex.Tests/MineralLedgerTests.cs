#if NEX_BETA
using Nex.Core;
using Entry = Nex.Core.GameWorld.LedgerEntry;

namespace Nex.Tests;

internal static class MineralLedgerTests
{
    public static void Run(TestRunner t)
    {
        var saved = DrawerRules.Active;
        try
        {
            DrawerRules.Active = new DrawerRules { HistorySeconds = 60 };
            OpeningAndTransfers(t);
            RollingWindow(t);
            Refunds(t);
            DrawerRules.Active = saved.Apply(UnitRules.ParseSections("[AlliedDrawer]\nHistorySeconds=10\n"));
            var shortWindow = new GameWorld(16, 16);
            shortWindow.Update(1);
            shortWindow.AddCredits(0, 25, Entry.Mining);
            shortWindow.Update(9);
            t.Equal(150d, shortWindow.Ledger.MiningPerMinute, "配置十秒窗口按一分钟折算");
            shortWindow.Update(1);
            t.Equal(0d, shortWindow.Ledger.MiningPerMinute, "配置窗口到期后自动排除旧交易");
        }
        finally { DrawerRules.Active = saved; }
    }

    private static void CheckBalance(TestRunner t, GameWorld w)
    {
        var b = w.Ledger;
        t.Equal((long)w.Credits, b.Opening + b.Mining + b.Stolen + b.Refunds + b.Other
            - b.Spending - b.Raided, "各类实际收支之和等于玩家余额");
    }

    private static void OpeningAndTransfers(TestRunner t)
    {
        var w = new GameWorld(16, 16);
        int enemy = w.CreditsFor(1);
        w.AddCredits(0, 50000 - w.Credits, Entry.Opening);
        w.AddCredits(1, 400, Entry.Mining);
        t.Check(w.Ledger.Opening == 50000 && w.Ledger.Mining == 0 && w.Ledger.Spending == 0,
            "开局增资与其他阵营卸货均不计入玩家收入");
        w.TransferStolen(1, 0, 1000);
        w.TransferStolen(0, 1, 250);
        int before = w.Credits;
        w.TransferStolen(0, 1, before + 1);
        w.TransferStolen(0, 0, 90);
        w.TransferStolen(1, 0, 0);
        w.Update(2);
        var b = w.Ledger;
        t.Check(w.Credits == 50750 && w.CreditsFor(1) == enemy + 400 - 750
            && b.Stolen == 1000 && b.Raided == 250, "实际窃取和失窃分列，越额与无效转账不记账");
        t.Check(b.MiningPerMinute == 0 && b.SpendingPerMinute == 0, "窃款与失窃不污染采矿或支出速率");
        w.AddCredits(0, 8);
        w.AddCredits(0, -3);
        t.Check(w.Ledger.Other == 8 && w.Ledger.Spending == 3, "资金转移后恢复正常收支分类");
        CheckBalance(t, w);
        var fresh = new GameWorld(16, 16);
        fresh.AddCredits(0, 100 - fresh.Credits, Entry.Opening);
        fresh.Update(2);
        var reset = fresh.Ledger;
        t.Check(reset.Opening == 100 && reset.Spending == 0 && reset.Raided == 0 && reset.Stolen == 0
            && reset.SpendingPerMinute == 0, "同一时刻切换世界不串账，开局减资不算支出");
        CheckBalance(t, fresh);
    }

    private static void RollingWindow(TestRunner t)
    {
        var w = new GameWorld(16, 16);
        w.Update(1);
        w.AddCredits(0, 25, Entry.Mining);
        w.AddCredits(0, 50, Entry.Mining);
        w.AddCredits(0, -20);
        w.AddCredits(0, 20, Entry.Refund);
        w.Update(9);
        var first = w.Ledger;
        t.Check(first.WindowSeconds == 10 && first.MiningPerMinute == 450 && first.SpendingPerMinute == 120,
            "无面板也记录同帧多次入账，未满一分钟按已过模拟时间折算");
        t.Equal(first, w.Ledger, "同一模拟时刻重复读账不重复结算");
        w.Update(1);
        w.AddCredits(0, 25, Entry.Mining);
        w.AddCredits(0, -30);
        w.Update(49);
        t.Check(w.Ledger.MiningPerMinute == 100 && w.Ledger.SpendingPerMinute == 50,
            "满一分钟按实际采矿与付费计算");
        w.Update(1);
        t.Check(w.Ledger.MiningPerMinute == 25 && w.Ledger.SpendingPerMinute == 30,
            "窗口左边界交易仅过期一次");
        w.Update(10);
        var end = w.Ledger;
        t.Check(end.MiningPerMinute == 0 && end.SpendingPerMinute == 0 && end.Mining == 100
            && end.Spending == 50 && end.Refunds == 20, "无交易时滚动速率归零，本局累计仍保留");
        CheckBalance(t, w);
    }

    private static void Refunds(TestRunner t)
    {
        var w = new GameWorld(32, 32);
        w.PlaceStructure(BuildingCatalog.ConstructionYard, 0, 2, 2, 4, 4, 0);
        w.PlaceStructure(BuildingCatalog.PowerPlant, 0, 8, 2, 2, 2, 0);
        var def = BuildingCatalog.Get(BuildingCatalog.Barracks);
        var site = w.PlaceStructure(def.Type, 0, 2, 9, def.Width, def.Height, def.Cost)!;
        t.Check(w.QueueSidebarUnit(site, "gi"), "账本验证订单已入队");
        w.Update(1);
        int paid = w.ActiveBill(0, "gi")?.Paid ?? 0;
        t.Check(paid > 0 && w.CancelActiveBill(0, "gi") && !w.CancelActiveBill(0, "gi"),
            "取消订单只退一次实付金额");
        int sale = w.SellRefund(site);
        t.Check(w.Sell(site) && !w.Sell(site), "售楼只返款一次");
        var b = w.Ledger;
        t.Check(b.Spending == def.Cost + paid && b.Refunds == paid + sale && b.Mining == 0
            && b.MiningPerMinute == 0, "建造与生产按实际支出入账，退单和售楼单列");
        CheckBalance(t, w);
    }
}
#endif
