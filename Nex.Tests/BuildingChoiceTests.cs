#if NEX_BETA
using System;
using System.IO;
using System.Linq;
using Nex.App;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static partial class FrontierAiTrials
{
    internal static void RunBuildingChoice(TestRunner t)
    {
        string? root=Ra2AssetLibrary.FindGameDirectory();
        using var assets=root==null?null:Ra2AssetLibrary.Open(root);
        var cfg=new FrontierRules();
        Ra2Game.LoadRules(assets,rows=>cfg=cfg.Apply(rows));
        const int n=FrontierMap.Width, me=Scenario.PlayerOwner, enemy=Scenario.EnemyOwner;
        const string type=BuildingCatalog.PowerPlant, defense=BuildingCatalog.Pillbox;
        var def=BuildingCatalog.Get(type);
        GameWorld Base(Faction faction=Faction.Allied)
        {
            var w=assets==null?new GameWorld(n,n):Terrain(assets,root!,cfg);
            FrontierMap.Deploy(w,faction,cfg with {Base=true,Tanks=0,Fleet=false,Credits=10000});
            w.Fog.FullVisibility=false;
            w.Fog.Recompute(w,me);
            return w;
        }
        var field=Base();
        var before=new FogOfWar(n,n);
        before.Recompute(field,me);
        var edge=field.Structures.Max(s=>s.X+s.Width);
        Structure? site=null;
        for(int x=edge+1;x>=edge-1&&site==null;x--)
        for(int y=FrontierMap.Center-4;y<=FrontierMap.Center+3&&site==null;y++)
            site=field.PlaceStructure(type,me,x,y,def.Width,def.Height,def.Cost,false);
        if(site==null)throw new InvalidOperationException("五境前哨基地东侧没有合法电厂位置");
        field.Fog.Recompute(field,me);
        float radius=FogOfWar.SightRadiusForStructure(type);
        int added=0,wrong=0,probeX=-1,probeY=-1;
        for(int y=0;y<n;y++)
        for(int x=0;x<n;x++)
        {
            if(before.IsVisible(x,y))continue;
            float dx=x+.5f-site.CenterX,dy=y+.5f-site.CenterY;
            bool visible=field.Fog.IsVisible(x,y);
            if(visible){added++;probeX=x;probeY=y;}
            if(visible!=(dx*dx+dy*dy<=radius*radius))wrong++;
        }
        t.Check(site.IsUnderConstruction&&added>0&&wrong==0,"现场开工即按原版半径提供己方视野");
        var hostile=new FogOfWar(n,n);
        hostile.Recompute(field,enemy);
        t.Check(!hostile.IsVisible(site),"未侦察的敌方看不见工地");
        field.Spawn("gi",enemy,site.X+site.Width+.5f,site.Y+.5f,2);
        hostile.Recompute(field,enemy);
        t.Check(hostile.IsVisible(site),"敌军侦察到工地后可见");

        var w=Base();
        int cash=w.Credits,count=w.Structures.Count,power=w.PowerFor(me);
        t.Check(w.OrderBuilding(me,type,false)&&!w.OrderBuilding(me,BuildingCatalog.Barracks,false)&&
            w.OrderBuilding(me,defense,true),"建筑与防御独立占槽，同类不得并发");
        t.Check(w.Credits==cash&&w.Structures.Count==count,"预制下单尚未扣款或占地");
        w.Update(1f);
        var bill=w.BuildingBill(me,type)!;
        var guard=w.BuildingBill(me,defense)!;
        t.Check(bill.Paid>0&&guard.Paid>0&&cash-w.Credits==bill.Paid+guard.Paid,"两条预制线按进度实扣");
        t.Check(w.CancelBuilding(me,defense)&&!w.CancelBuilding(me,defense)&&w.Credits==cash-bill.Paid,
            "取消仅退已付金额一次");
        t.Check(w.PlaceReadyBuilding(me,type,site.X,site.Y)==null,"未完成不得放置");
        for(int i=0;i<1800&&!bill.Ready;i++)w.Update(.1f);
        t.Check(bill.Ready&&bill.Paid==def.Cost&&w.Credits==cash-def.Cost&&w.PowerFor(me)==power&&
            w.Structures.Count==count,"预制完成仍不占地、不供电，费用仅付一次");
        w.Fog.Recompute(w,me);
        t.Check(probeX>=0&&!w.Fog.IsVisible(probeX,probeY),"侧栏成品不提前提供视野");
        var occupied=w.Structures.First();
        t.Check(w.PlaceReadyBuilding(me,type,occupied.X,occupied.Y)==null&&w.BuildingBill(me,type)==bill&&bill.Ready,
            "受阻保留已付清成品");
        w.AddCredits(me,-w.Credits);
        var preview=BuildPlacement.Evaluate(w,def,site.X+(def.Width-1)/2+.5f,site.Y+(def.Height-1)/2+.5f);
        t.Check(preview.CanPlace&&preview.OriginX==site.X&&preview.OriginY==site.Y,"已付清成品的预览跳过资金判定");
        var placed=w.PlaceReadyBuilding(me,type,site.X,site.Y);
        t.Check(placed is {IsUnderConstruction:false}&&w.PowerFor(me)==power+def.Power&&w.Credits==0&&
            w.Structures.Count==count+1,"零余额可放已付成品，落地立即供电");
        w.Fog.Recompute(w,me);
        t.Check(probeX>=0&&w.Fog.IsVisible(probeX,probeY),"成品落地后才获得同一位置的视野");
        float duration=BattleRules.Active!.PlacementBuildupSeconds;
        t.Check(duration>0 && placed is {BuildProgress:1f} && placed.Hp==placed.MaxHp &&
            placed.SidebarPlacedAt==w.MatchSeconds && Ra2Game.PlacementFraction(placed,w.MatchSeconds)==0 &&
            w.ConstructionCount(me)==0,"落地动画首帧建筑满血可用，不占施工名额");
        t.EqualFloat(.5f,Ra2Game.PlacementFraction(placed!,w.MatchSeconds+duration*.5f),"动画按对局时钟推进");
        t.Check(Ra2Game.PlacementFraction(placed!,w.MatchSeconds+duration+.1f)==1 &&
            Ra2Game.PlacementFraction(site,field.MatchSeconds)==1 && Ra2Game.PlacementFraction(occupied,w.MatchSeconds)==1,
            "动画只播一次，预置建筑和现场施工不触发");
        t.Check(w.BuildingBill(me,type)==null&&!w.CancelBuilding(me,type)&&w.Credits==0,"消费后不能重复退款");
        t.Check(placed!=null&&w.Sell(placed)&&w.PlaceReadyBuilding(me,type,site.X,site.Y)==null,
            "原址腾空后不能重复放置同一份成品");

        const string refinery=BuildingCatalog.Refinery;
        w.AddCredits(me,-w.Credits);
        t.Check(w.OrderBuilding(me,refinery,false),"余额不足时也能开始侧栏订单");
        var mine=w.BuildingBill(me,refinery)!;
        w.Update(.25f);
        t.Check(mine.Waiting&&mine.Paid==0&&mine.Progress==0,"缺钱等待不透支");
        w.AddCredits(me,10000);
        int units=w.Units.Count;
        for(int i=0;i<1800&&!mine.Ready;i++)w.Update(.1f);
        t.Check(mine.Ready&&w.Units.Count==units,"补款续造，精炼厂在侧栏不派车");
        Structure? landed=null;
        for(int x=FrontierMap.Center-9;x<=FrontierMap.Center+8&&landed==null;x++)
        for(int y=FrontierMap.Center-9;y<=FrontierMap.Center+8&&landed==null;y++)
            landed=w.PlaceReadyBuilding(me,refinery,x,y);
        t.Check(landed!=null&&w.Units.Count==units+1&&w.PlaceReadyBuilding(me,refinery,site.X,site.Y)==null,
            "精炼厂放置后只交付一辆矿车");

        const string barracks=BuildingCatalog.Barracks;
        t.Check(w.OrderBuilding(me,barracks,false),"侧栏预制兵营");
        for(int i=0;i<1800&&w.BuildingBill(me,barracks) is {Ready:false};i++)w.Update(.1f);
        Structure? training=null;
        for(int x=FrontierMap.Center-9;x<=FrontierMap.Center+8&&training==null;x++)
        for(int y=FrontierMap.Center-9;y<=FrontierMap.Center+8&&training==null;y++)
            training=w.PlaceReadyBuilding(me,barracks,x,y);
        t.Check(training!=null&&w.EnqueueProduction(training,ProductCatalog.GiType),"兵营落地当帧可立即下单");
        w.Update(.1f);
        t.Check(training!=null&&Ra2Game.PlacementFraction(training,w.MatchSeconds)<1 &&
            w.ProductionProgress(training)>0,"搭建动画期间步兵已在生产");

        var red=Base(Faction.Soviet);
        const string plant=BuildingCatalog.SovietPowerPlant;
        var yard=red.Structures.First(b=>BuildingCatalog.IsConstructionYard(b.Type));
        t.Check(red.OrderBuilding(me,plant,false),"苏军建造场可下单");
        red.Update(.25f);
        var ticket=red.BuildingBill(me,plant)!;
        float done=ticket.Progress;
        red.AllowMcvRedeploy=true;
        t.Check(red.BeginPackStructure(yard,yard.X,yard.Y),"收起最后一座建造场");
        red.Update(.25f);
        t.Check(done>0&&ticket.Progress==done&&red.CancelBuilding(me,plant)&&red.Credits==10000,
            "失去建造场停止扣款并保留退款权");

        try
        {
            string Read(string file)=>File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"rules",file+".beta.ini"));
            string original=Read("OriginalUnits")+"\n"+Read("OriginalBuildings");
            OriginalUnits.Compose(original,Read("rulesmd")+
                "\n[NexParity]\nConstructionChoice=no\nStaticConstruction=no\nPlacementBuildupMs=0\n[NexIntel]\nConstructionSight=no\n").Install();
            t.Check(training!=null&&Ra2Game.PlacementFraction(training,w.MatchSeconds)==1 &&
                !training.IsUnderConstruction,"关闭落地动画只取消画面过渡");
            field.Fog.Recompute(field,me);
            t.Check(!field.Fog.IsVisible(probeX,probeY)&&!field.OrderBuilding(me,type,false)&&
                BattleRules.Active is {StaticConstruction:false},"关闭开关恢复完工后视野和直接选址");
            OriginalUnits.Compose(original,Read("rulesmd")+"\n[NexParity]\nSplitBuildingLines=no\n").Install();
            t.Check(field.OrderBuilding(me,type,false)&&!field.OrderBuilding(me,defense,true),"关闭分栏后两类共用一单");
        }
        finally {Ra2Game.LoadRules(assets);}
    }
}
#endif
