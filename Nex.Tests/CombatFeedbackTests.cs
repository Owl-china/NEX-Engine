#if NEX_BETA
using Nex.Core;

namespace Nex.Tests;

internal static partial class StockParityTests
{
    // Invoked after loading actual Beta data, including the original unit and superweapon tables.
    private static void CombatFeedback(TestRunner t)
    {
        foreach (int owner in new[]{0,1})
        {
            var sale=World();
            var f=Put(sale,"naweap",12,12,owner);
            int before=sale.CreditsFor(owner), refund=sale.SellRefund(f);
            f.IsInvulnerable=true;
            t.Check(!sale.CanSell(f) && !sale.Sell(f) && !sale.Sell(f) &&
                sale.CreditsFor(owner)==before && !sale.WasDismantled(f.Id) && !f.IsDead,"保护出售拒绝且无副作用 "+owner);
            f.IsInvulnerable=false;
            t.Check(sale.Sell(f) && !sale.Sell(f) && sale.CreditsFor(owner)==before+refund &&
                sale.GetStructure(f.Id)==null,"拆除后只退款一次 "+owner);

            foreach (var type in new[]{BuildingCatalog.ConcreteWall,BuildingCatalog.SovietWall})
            {
                var last=World();
                last.TrackOutcome=true;
                Put(last,type,5,5,owner);
                Put(last,"power",40,40,1-owner);
                last.Update(.05f);
                t.Check(last.RemainingBaseTargets(owner)=="无" && !last.HasBase(owner) &&
                    last.Outcome==(owner==0?SkirmishOutcome.Defeat:SkirmishOutcome.Victory),
                    type+" 单独残留时及时判胜负 "+owner);
            }
        }
        var tie=World();
        tie.TrackOutcome=true;
        tie.Update(.05f);
        t.Equal(SkirmishOutcome.Defeat,tie.Outcome,"双方同时失守沿用玩家判负");
        var site=World();
        Put(site,"power",20,20).BeginConstruction();
        site.Spawn("smcv",1,30,30,1);
        t.Check(site.HasBase(0) && site.HasBase(1) && site.RemainingBaseTargets(0)=="工地" &&
            site.RemainingBaseTargets(1)=="基地车","工地及两种归属存续信息");

        var blast=GameWorld.NuclearGuide();
        t.Check(blast.Radius==10 && blast.RadiationRadius==10 && blast.FriendlyFire &&
            blast.InnerRadius>5 && blast.InnerRadius<5.2f && GameWorld.SupportImpactRadius("gatech")==4,
            "实际核爆衰减与辐射外缘、力场护盾的作用半径");

        var cover=World();
        var lab=Put(cover,"gatech",10,10);
        var reactor=Put(cover,"nanrct",30,30);
        lab.AdvanceSuperWeapon(1);
        float x=reactor.CenterX,y=reactor.CenterY;
        var guide=cover.PreviewCover(lab,x,y);
        t.Check(guide.Friendly==1 && guide.Seconds>33 && guide.Blackout>66 &&
            !reactor.IsInvulnerable && lab.IsSuperWeaponReady,"护盾预览不消耗充能");
        t.Check(cover.FireSuperWeapon(lab,x,y) && reactor.IsInvulnerable && !cover.Sell(reactor) &&
            cover.ProtectionLeft(0).Protection>33 && cover.ProtectionLeft(0).Blackout>66,"真实护盾倒计时与出售拦截");
        Advance(cover,34);
        t.Check(cover.ProtectionLeft(0).Protection==0 && cover.ProtectionLeft(0).Blackout>31,"护盾与停电分开到期");

        var trans=World();
        var source=Put(trans,"gacsph",4,4);
        var human=trans.Spawn("gi",0,24.5f,24.5f,1);
        var tank=trans.Spawn("gtnk",0,25.5f,24.5f,1);
        var immune=trans.Spawn("cleg",0,24.5f,25.5f,1);
        var risk=trans.PreviewAreaLanding(source,24,24,56,56);
        t.Check(risk.Hazard==1 && risk.Unknown==2 && !human.IsDead &&
            trans.PreviewSelectedLanding(human,0,56,56)==LandingRisk.Hazard &&
            !GameWorld.ChronoHazard(tank) && !GameWorld.ChronoHazard(immune),"步兵风险与未探索落点分开，超时空兵豁免");
        var curtain=Put(trans,"nairon",12,12);
        var protection=trans.PreviewCover(curtain,24,24);
        t.Check(protection.Exposed>=1 && protection.Friendly>=1 && protection.Seconds==50 &&
            !tank.IsInvulnerable && !human.IsDead,"铁幕提前预告伤亡与受益者");

        var range=World();
        var launcher=range.Spawn("v3",0,10,10,1);
        var close=range.Spawn("smcv",1,13,10,1);
        var far=range.Spawn("smcv",1,20,10,1);
        range.OrderAttack(new[]{launcher},far);
        range.OrderAttack(new[]{launcher},close);
        t.Check(launcher.Target==far && launcher.InsideMinimumRange(close,13,10) &&
            !launcher.InsideMinimumRange(null,15,10),"拒绝近距盲区不破坏原订单，正好五格可开火");
    }
}
#endif
