#if NEX_BETA
using System;
using System.IO;
using System.Linq;
using Nex.App;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static partial class FrontierAiTrials
{
    internal static void RunMining(TestRunner t)
    {
        string? root=Ra2AssetLibrary.FindGameDirectory();
        using var library=root==null ? null : Ra2AssetLibrary.Open(root);
        var cfg=new FrontierRules();
        Ra2Game.LoadRules(library,sections=>cfg=cfg.Apply(sections));
        string Read(string name)
        {
            string file=Path.Combine("rules",name+".beta.ini");
            return File.ReadAllText(File.Exists(file)?file:Path.Combine(AppContext.BaseDirectory,file));
        }
        string actors=Read("OriginalUnits")+"\n"+Read("OriginalBuildings"), overlay=Read("rulesmd");
        void Tune(string extra)
        {
            var rules=OriginalUnits.Compose(actors,overlay+"\n"+extra);
            rules.Install();
            UnitRules.LoadFromSections(rules.Sections);
        }
        const int n=FrontierMap.Width;
        GameWorld World(Faction side=Faction.Allied,bool deploy=false)
        {
            var w=library==null?new GameWorld(n,n):Terrain(library,root!,cfg);
            FrontierMap.Deploy(w,side,cfg with {Base=deploy,Tanks=0,Fleet=false,Credits=50000});
            return w;
        }
        static void Advance(GameWorld w,float seconds)
        {
            for(int i=0;i<(int)MathF.Round(seconds*60);i++)w.Update(BattleClock.Step);
        }
        static Structure Site(GameWorld w,string type,int x,int y)
        {
            var def=BuildingCatalog.Get(type);
            return w.PlaceStructure(type,0,x,y,def.Width,def.Height,0)
                ??throw new InvalidOperationException($"无法放置 {type} @ {x},{y}");
        }
        static Structure Build(GameWorld w,string type)
        {
            var def=BuildingCatalog.Get(type);
            for(int x=104;x>=89;x--)
            for(int y=100;y>=88;y--)
                if(w.PlaceStructure(type,0,x,y,def.Width,def.Height,def.Cost,false) is {} b) return b;
            throw new InvalidOperationException("前哨基地没有矿场位置");
        }
        try
        {
            foreach(var faction in new[]{Faction.Allied,Faction.Soviet})
            {
                var w=World(faction,true);
                t.Check(w.OreCells().Count()==13 && w.Ledger.Opening==50000 && w.Ledger.Mining==0,
                    faction+" 前哨开局资金独立于采矿");
                var mine=Build(w,faction==Faction.Allied?"refinery":"narefn");
                Advance(w,mine.BuildSeconds+1);
                var miner=w.Units.Single(u=>u.Type=="harv");
                int capacity=faction==Faction.Allied?20:40;
                t.Check(GameWorld.HarvesterCapacity(miner)==capacity && w.SellRefund(mine)==600,
                    faction+" 赠车与退款上限");
                Advance(w,45);
                t.Check(w.Ledger.Mining>=capacity*25 && w.Credits==48000+w.Ledger.Mining,
                    faction+" 赠车自动连续采矿及入账 "+w.Ledger.Mining);
                t.Check(w.Sell(mine) && w.Ledger.Refunds==600 && w.Units.Contains(miner),faction+" 卖厂保留车且无法套利");
            }

            var blocked=World(deploy:true);
            var plant=Build(blocked,"refinery");
            for(int y=plant.Y-1;y<=plant.Y+plant.Height;y++)
            for(int x=plant.X-1;x<=plant.X+plant.Width;x++)
                if(!plant.Contains(x,y))blocked.FillTerrain(x,y,1,1,TerrainType.Rock);
            Advance(blocked,plant.BuildSeconds+2);
            t.Check(blocked.AwaitingFreeUnit(plant) && blocked.Credits==48000 && !blocked.Units.Any(u=>u.Type=="harv"),
                "堵门等待，未重复折现");
            blocked.FillTerrain(plant.X,plant.Y+plant.Height,1,1,TerrainType.Clear);
            Advance(blocked,3);
            t.Check(!blocked.AwaitingFreeUnit(plant) && blocked.Units.Count(u=>u.Type=="harv")==1 &&
                blocked.SellRefund(plant)==600,"打开出口后只补一辆车");

            Tune("[NexMineralGrowth]\nEnabled=no\n");
            var mix=World();
            Site(mix,"refinery",96,96);
            Site(mix,"power",91,96);
            var truck=mix.Spawn("harv",0,105.5f,104.5f,2);
            mix.AddGemField(105,104,0,10);
            mix.AddOreField(106,104,0,10);
            int peak=0;
            for(int i=0;i<1200;i++)
            {
                mix.Update(BattleClock.Step);
                peak=Math.Max(peak,mix.CargoValue(truck));
            }
            t.Check(peak==750 && mix.Ledger.Mining==750 && mix.Credits==50750,"混装预估与逐份实收相符");
            var partial=World();
            Site(partial,"refinery",96,96);
            partial.AddOreField(105,104,0,10);
            partial.Spawn("harv",0,105.5f,104.5f,2);
            Advance(partial,15);
            t.Equal(250L,partial.Ledger.Mining,"仅余半车时主动回厂");

            var sale=World();
            var sold=Site(sale,"refinery",96,96);
            Site(sale,"power",91,96);
            sale.AddGemField(105,104,0,20);
            var interrupted=sale.Spawn("harv",0,105.5f,104.5f,2);
            for(int i=0;i<900 && sale.Ledger.Mining==0;i++)sale.Update(BattleClock.Step);
            t.Equal(50L,sale.Ledger.Mining,"首份宝石到账");
            sale.Sell(sold);
            Advance(sale,6);
            t.Check(sale.Ledger.Mining==50 && sale.HarvesterCargoOf(interrupted)==19,"卖厂后未卸矿物留在车里");
            Site(sale,"refinery",96,96);
            Advance(sale,8);
            t.Check(sale.Ledger.Mining==1000 && sale.HarvesterCargoOf(interrupted)==0,"重建后继续交矿");

            var queued=World();
            Site(queued,"refinery",96,96);
            Site(queued,"power",91,96);
            queued.AddOreField(105,104,0,20);
            queued.AddOreField(107,104,0,20);
            var a=queued.Spawn("harv",0,105.5f,104.5f,2);
            var b=queued.Spawn("harv",0,107.5f,104.5f,2);
            queued.OrderHarvest(a,105,104);
            queued.OrderHarvest(b,105,104);
            Advance(queued,2);
            t.Check(queued.OreAt(105,104)<20 && queued.OreAt(107,104)<20,"同点命令自动分配空矿位");
            int max=0,waiting=0;
            for(int i=0;i<1000;i++)
            {
                queued.Update(BattleClock.Step);
                max=Math.Max(max,queued.Units.Count(u=>queued.HarvestStatusOf(u).Phase==GameWorld.HarvestPhase.Unloading));
                waiting=Math.Max(waiting,Math.Max(queued.DockQueuePosition(a),queued.DockQueuePosition(b)));
            }
            t.Check(max==1 && waiting==1 && queued.Ledger.Mining==1000,"单泊位串行，两车均可交货");

            var priced=World();
            priced.AddOreField(102,104,0,40);
            priced.AddGemField(110,104,0,40);
            var picker=priced.Spawn("harv",0,105.5f,104.5f,2);
            Advance(priced,7);
            t.Check(priced.HarvesterGemsOf(picker)>0 && priced.OreAt(102,104)==40,"按货值和可达路程选择宝石");
            priced.OrderHarvest(picker,102,104);
            Advance(priced,7);
            t.Check(priced.OreAt(102,104)<40,"手动指定矿种优先");

            var captured=World();
            var before=Site(captured,"refinery",96,96);
            Site(captured,"power",91,96);
            captured.AddGemField(105,104,0,20);
            var courier=captured.Spawn("harv",0,105.5f,104.5f,2);
            for(int i=0;i<900 && captured.Ledger.Mining==0;i++)captured.Update(BattleClock.Step);
            before.Capture(1);
            Advance(captured,3);
            t.Check(captured.Ledger.Mining==50 && captured.HarvesterCargoOf(courier)==19 &&
                captured.CreditsFor(1)==10000,"被占后停止交矿，车上货物不转让");

            var purifier=World();
            Site(purifier,"refinery",96,96);
            Site(purifier,"gaorep",91,96);
            purifier.AddGemField(105,104,0,20);
            var precious=purifier.Spawn("harv",0,105.5f,104.5f,2);
            Advance(purifier,12);
            t.Check(purifier.Ledger.Mining==1250 && purifier.CargoValue(0,0,20)==1250 &&
                purifier.HarvesterCargoOf(precious)==0,"精炼器含小数整车结算，满仓估值一致");

            var path=World();
            path.FillTerrain(106,102,3,5,TerrainType.Rock);
            path.FillTerrain(107,104,1,1,TerrainType.Clear);
            path.AddGemField(107,104,0,20);
            path.AddOreField(102,104,0,20);
            path.Spawn("harv",0,105.5f,104.5f,2);
            Advance(path,5);
            t.Check(path.OreAt(107,104)==20 && path.OreAt(102,104)<20,"放弃不可达的高价值矿格");

            Tune("[NexMineralGrowth]\nEnabled=no\n[NexHarvest]\nValueWeight=0\n[GAREFN]\nNumberOfDocks=2\n");
            var two=World();
            Site(two,"refinery",96,96);
            Site(two,"power",91,96);
            two.AddOreField(102,104,0,40);
            two.AddGemField(110,104,0,40);
            two.Spawn("harv",0,105.5f,104.5f,2);
            Advance(two,5);
            t.Check(two.OreAt(102,104)<40 && two.OreAt(110,104)==40,"价值权重关闭后优先近矿");
            two.ClearUnits(0);
            two.Update(BattleClock.Step);
            two.AddOreField(102,104,0,0);
            two.AddOreField(110,104,0,0);
            two.AddOreField(105,104,0,20);
            two.AddOreField(107,104,0,20);
            two.Spawn("harv",0,105.5f,104.5f,2);
            two.Spawn("harv",0,107.5f,104.5f,2);
            int concurrent=0;
            for(int i=0;i<1200;i++)
            {
                two.Update(BattleClock.Step);
                concurrent=Math.Max(concurrent,two.Units.Count(u=>two.HarvestStatusOf(u).Phase==GameWorld.HarvestPhase.Unloading));
            }
            t.Check(concurrent==2 && two.Ledger.Mining==1000,"双泊位可同时交货，库存按厂级速率清算");

            Tune("[NexMineralGrowth]\nEnabled=no\n[NexEconomy]\nRefineryNeedsPower=yes\nRefineryRate=1\n[GAREFN]\nStorage=2\n[NexHarvest]\nMineSeconds=0.05\nUnloadSeconds=0.05\n");
            var low=World();
            var small=Site(low,"refinery",96,96);
            low.AddOreField(105,104,0,20);
            var fast=low.Spawn("harv",0,105.5f,104.5f,2);
            Advance(low,2);
            t.Check(low.HarvesterCargoOf(fast)==20 && low.Ledger.Mining==0,"INI 采集提速，断电不得交货");
            Site(low,"power",91,96);
            Advance(low,2);
            t.Check(low.StoredMinerals(small)==2 && low.HarvesterCargoOf(fast)>0 &&
                low.StoredMinerals(small)+low.HarvesterCargoOf(fast)+low.Ledger.Mining/25==20,"限速矿仓装满时反压，不丢货");
            Advance(low,30);
            t.Check(low.StoredMinerals(small)==0 && low.Ledger.Mining==500,"复电后矿仓逐份清算");

            Tune("[NexMineralGrowth]\nCycleSeconds=1\nOreChance=100%\nOreGain=4\nOreSpread=100%\nOreRegrowSeconds=2\nOreSeedAmount=3\nTreeAmount=7\nTreeRadius=1\n");
            var cycle=World();
            cycle.AddOreField(100,100,0,40);
            cycle.AddOreField(106,104,0,37);
            cycle.AddGemField(109,104,0,8);
            cycle.AddOreField(110,106,0,1);
            cycle.ExtractOre(110,106,1);
            cycle.RegisterOreTree(93,98);
            Advance(cycle,1.1f);
            t.Check(cycle.OreAt(106,104)==40 && cycle.OreAt(109,104)==8 &&
                cycle.OreCells().Any(c=>Math.Abs(c.X-100)+Math.Abs(c.Y-100)==1 && c.Amount==3),
                "普通矿增长封顶、宝石默认不增长、满格向外扩散");
            t.Check(cycle.OreAt(93,98)==0 && cycle.OreCells().Any(c=>Math.Abs(c.X-93)+Math.Abs(c.Y-98)==1 && c.Amount==7),
                "矿树产矿");
            t.Check(cycle.OreAt(110,106)==0,"冷却中不生矿");
            Advance(cycle,2);
            t.Check(cycle.OreAt(110,106)>=3,"原矿耗尽后按 INI 补种");
        }
        finally { Ra2Game.LoadRules(library); }
    }
}
#endif
