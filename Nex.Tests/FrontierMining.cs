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
            int[] bands={5,4,3,2,1,0,7,6};
            for(int i=0;i<8;i++)
            {
                int Frame(float age)=>Ra2Game.DirectionalFrame(i*Unit.Facings/8,age,1f/15,120);
                int startFrame=bands[i]*15;
                t.Check(Frame(0)==startFrame && Frame(.98f)==startFrame+14 && Frame(1.01f)==startFrame,
                    "吸矿动画单方向循环 "+i);
            }
            if(library!=null)
            {
                var oreClip=library.LoadShp("oregath.shp");
                t.Check(oreClip?.Frames.Count==120 && oreClip.Frames.All(f=>f.Pixels.Any(p=>p!=0)),
                    "原版吸矿八向素材可解码");
                foreach(string value in new[]{"","missing-gather.shp","oregath.shp"})
                {
                    Tune("[NexHarvest]\nGatherAnim="+value+"\nGatherFPS=10\n");
                    var clip=Ra2Game.GatherClip(library,BattleRules.Active?.Row("NexHarvest"));
                    t.Check(value=="oregath.shp"?clip?.Rate==.1f:clip==null,"吸矿配置及回退 "+value);
                }
                Tune("");
            }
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
                bool began=false, stopped=false;
                for(int tick=0;tick<45*60;tick++)
                {
                    w.Update(BattleClock.Step);
                    if(w.MiningAge(miner) is float age) began |= age>.3f;
                    else if(began && w.HarvesterCargoOf(miner)==capacity) stopped=true;
                }
                t.Check(began && stopped,faction+" 连续装矿不重置动画，满载停播");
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

            const string search="[NexMineralGrowth]\nEnabled=no\n[NexHarvest]\nSearchRadius=3\nExtendedSearchRadius=";
            foreach (int radius in new[]{0,3,4})
            {
                Tune(search+radius+"\n");
                var limited=World();
                limited.AddGemField(110,104,0,40);
                var idle=limited.Spawn("harv",0,105.5f,104.5f,2);
                Advance(limited,2);
                t.Check(!limited.HarvestStatusOf(idle).HasTarget && limited.OreAt(110,104)==40,
                    $"扩搜半径 {radius} 不会自动认领 5 格外的矿");
                if (radius==0)
                {
                    limited.OrderHarvest(idle,110,104);
                    Advance(limited,7);
                    t.Check(limited.HarvesterGemsOf(idle)>0,"关闭扩搜时手动指定远矿仍然优先");
                }
            }

            Tune(search+"5\n");
            var rings=World();
            rings.AddOreField(102,104,0,40);
            rings.AddGemField(110,104,0,40);
            var nearby=rings.Spawn("harv",0,105.5f,104.5f,2);
            Advance(rings,4);
            t.Check(rings.HarvesterCargoOf(nearby)>0 && rings.OreAt(110,104)==40,
                "内圈边界普通矿优先于外圈高收益宝石");
            var spare=rings.Spawn("harv",0,105.5f,104.5f,2);
            Advance(rings,7);
            t.Check(rings.HarvesterGemsOf(spare)>0,"近矿被同阵营认领后空车采集扩搜边界的远矿");

            var shortLoad=World();
            Site(shortLoad,"refinery",96,96);
            shortLoad.AddOreField(105,104,0,10);
            shortLoad.AddGemField(110,104,0,40);
            var half=shortLoad.Spawn("harv",0,105.5f,104.5f,2);
            for(int i=0;i<600 && shortLoad.HarvestStatusOf(half).Phase!=GameWorld.HarvestPhase.Hauling;i++)
                shortLoad.Update(BattleClock.Step);
            t.Check(shortLoad.HarvestStatusOf(half).Phase==GameWorld.HarvestPhase.Hauling &&
                shortLoad.HarvesterCargoOf(half)==10 && shortLoad.OreAt(110,104)==40,"半载时直接返厂，不扩搜");

            Tune("[NexMineralGrowth]\nEnabled=no\n[NexHarvest]\nSearchRadius=2\nExtendedSearchRadius=3\nPathProbes=1\nRetrySeconds=1\n");
            var wall=World();
            wall.FillTerrain(106,102,3,5,TerrainType.Rock);
            wall.FillTerrain(107,104,1,1,TerrainType.Clear);
            wall.AddGemField(107,104,0,20);
            wall.AddOreField(102,104,0,20);
            var scout=wall.Spawn("harv",0,105.5f,104.5f,2);
            Advance(wall,.5f);
            t.Check(!wall.HarvestStatusOf(scout).HasTarget,"内圈用完本轮路径预算后，外圈等下一轮重试");
            Advance(wall,5);
            t.Check(wall.OreAt(107,104)==20 && wall.OreAt(102,104)<20,"近矿封闭时空车扩搜可达远矿");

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

            {
                Tune("[NexMineralGrowth]\nEnabled=no\n[NexHarvest]\nAssignedRadius=2\nSearchRadius=3\nExtendedSearchRadius=24\n");
                var field=World();
                Site(field,"refinery",96,96);
                Site(field,"power",91,96);
                field.AddOreField(110,104,0,20);
                field.AddOreField(108,104,0,5);
                field.AddGemField(105,104,0,20);
                var pickerA=field.Spawn("harv",0,105.5f,104.5f,2);
                field.OrderHarvest(pickerA,110,104);
                Advance(field,45);
                t.Check(field.AssignedMineOf(pickerA)==(110,104) && field.OreAt(110,104)==0 &&
                    field.OreAt(108,104)==0 && field.OreAt(105,104)==20 && field.Ledger.Mining==625,
                    "指定矿区跨越返厂行程，挖空后等待，不擅自转采区外宝石");
                field.AddOreField(110,104,0,4);
                Advance(field,20);
                t.Check(field.Ledger.Mining==725 && field.AssignedMineOf(pickerA)==(110,104),
                    "指定矿区恢复可采后继续作业");
                field.OrderHarvest(pickerA);
                Advance(field,18);
                t.Check(field.AssignedMineOf(pickerA)==null && field.Ledger.Mining==1725,
                    "自动采矿命令解除区域限制");
                Tune("[NexMineralGrowth]\nEnabled=no\n[NexHarvest]\nAssignedRadius=0\n");
                var loose=World();
                loose.AddOreField(105,104,0,1);
                loose.AddGemField(110,104,0,20);
                var pickerB=loose.Spawn("harv",0,105.5f,104.5f,2);
                loose.OrderHarvest(pickerB,105,104);
                Advance(loose,8);
                t.Check(loose.AssignedMineOf(pickerB)==null && loose.OreAt(105,104)==0 && loose.OreAt(110,104)<20,
                    "关闭区域限制仍会优先采指定矿格");
            }

            {
                Tune("[NexMineralGrowth]\nEnabled=no\n[NexHarvest]\nStopHolds=yes\nResumeSeconds=0.2\n");
                var orders=World();
                var depot=Site(orders,"refinery",96,96);
                Site(orders,"power",91,96);
                orders.AddOreField(105,104,0,40);
                var worker=orders.Spawn("harv",0,105.5f,104.5f,2);
                Advance(orders,1.2f);
                int held=orders.HarvesterCargoOf(worker);
                t.Check(orders.MiningAge(worker)>0,"采矿中播放吸矿动画");
                orders.OrderPlayerStop(worker);
                Advance(orders,2);
                t.Check(orders.MiningAge(worker)==null,"停止隐藏吸矿动画");
                t.Check(held>0 && orders.MiningPaused(worker) && orders.HarvestStatusOf(worker).Interrupted &&
                    orders.HarvesterCargoOf(worker)==held,"玩家停止后超过恢复时限仍暂停，保留载货");
                orders.OrderMove(worker,110.5f,104.5f);
                Advance(orders,.3f);
                orders.OrderHarvest(worker);
                Advance(orders,2);
                t.Check(!orders.MiningPaused(worker) && orders.HarvesterCargoOf(worker)>held,
                    "采矿按钮可以立即接管移动中的矿车并复工");
                orders.OrderGuard(worker,null,5);
                held=orders.HarvesterCargoOf(worker);
                Advance(orders,1);
                t.Check(orders.HasTacticalOrder(worker) && !orders.MiningPaused(worker) &&
                    orders.HarvesterCargoOf(worker)==held,"原地警戒期间自动采矿不会删除计划");
                t.Check(orders.OrderDeliver(worker,depot) && !orders.HasTacticalOrder(worker),
                    "主动交货清理警戒任务");
                Advance(orders,6);
                t.Check(orders.Ledger.Mining>=held*25,"警戒后主动交货按原载货结算");
                orders.OrderPlayerStop(worker);
                orders.OrderHarvest(worker,105,104);
                t.Check(!orders.MiningPaused(worker) && !orders.HarvestStatusOf(worker).Interrupted,
                    "手点矿格可解除停止状态");

                var planned=World();
                planned.AddOreField(105,104,0,40);
                var routed=planned.Spawn("harv",0,105.5f,104.5f,2);
                Advance(planned,1);
                held=planned.HarvesterCargoOf(routed);
                planned.OrderRoute(new[]{routed},new[]{(110.5f,104.5f),(105.5f,104.5f)},false);
                Advance(planned,.4f);
                t.Check(planned.HasTacticalOrder(routed) && planned.HarvestStatusOf(routed).Interrupted &&
                    planned.HarvesterCargoOf(routed)==held,"路径规划优先，离开矿格前也不再采矿");
                Advance(planned,12);
                t.Check(!planned.HasTacticalOrder(routed) && planned.HarvesterCargoOf(routed)>held,
                    "多段路径走完自动复工");
                var mixed=World();
                mixed.AddOreField(105,104,0,40);
                var convoy=mixed.Spawn("harv",0,105.5f,104.5f,2);
                var cover=mixed.Spawn("gtnk",0,103.5f,104.5f,2);
                Advance(mixed,1);
                mixed.OrderMoveGroup(new[]{convoy,cover},110.5f,104.5f);
                t.Check(mixed.HarvestStatusOf(convoy).Interrupted && !mixed.MiningPaused(convoy),
                    "混编移动正确中断矿车，不进入玩家持续暂停");

                Tune("[NexMineralGrowth]\nEnabled=no\n[NexHarvest]\nStopHolds=no\nResumeSeconds=0.2\n");
                var timed=World();
                timed.AddOreField(105,104,0,40);
                var auto=timed.Spawn("harv",0,105.5f,104.5f,2);
                timed.OrderPlayerStop(auto);
                Advance(timed,1);
                t.Check(!timed.MiningPaused(auto) && timed.HarvesterCargoOf(auto)>0,
                    "关闭持续暂停后按配置自动恢复");
                Tune("");
            }

            {
                Tune("[NexMineralGrowth]\nEnabled=no\n[NexHarvest]\nMineSeconds=0.05\nReserveDockCells=yes\nRetryDockCells=yes\n");
                var roads=World(Faction.Soviet);
                var works=Site(roads,"narefn",96,96);
                roads.AddOreField(105,104,0,40);
                roads.AddOreField(107,104,0,40);
                var lead=roads.Spawn("harv",0,105.5f,104.5f,2);
                var tail=roads.Spawn("harv",0,107.5f,104.5f,2);
                Advance(roads,.5f);
                int payload=roads.HarvesterCargoOf(lead)+roads.HarvesterCargoOf(tail);
                roads.AddOreField(105,104,0,0);
                roads.AddOreField(107,104,0,0);
                roads.OrderDeliver(lead,works);
                roads.OrderDeliver(tail,works);
                roads.Update(BattleClock.Step);
                t.Check(payload>0 && lead.State==UnitState.Moving && tail.State==UnitState.Moving &&
                    (lead.GoalX,lead.GoalY)!=(tail.GoalX,tail.GoalY),"同厂地面返程的两车分开认领停靠格");
                t.Check(roads.DockQueuePosition(lead)==0 && roads.DockQueuePosition(tail)==0,"在途车辆尚未占用卸货队列");
                Advance(roads,25);
                t.Check(roads.Ledger.Mining==payload*25 && roads.HarvesterCargoOf(lead)+roads.HarvesterCargoOf(tail)==0,
                    "地面矿车分流后两车货物均完成结算");
            }
            {
                Tune("[NexMineralGrowth]\nEnabled=no\n[NexEconomy]\nRefineryRate=0.01\n[GAREFN]\nStorage=2\n[NexHarvest]\nMineSeconds=0.05\nUnloadSeconds=0.05\nDivertFullRefineries=yes\n");
                var split=World();
                var firstPlant=Site(split,"refinery",96,96);
                split.AddOreField(105,104,0,20);
                var hauler=split.Spawn("harv",0,105.5f,104.5f,2);
                Advance(split,3);
                int left=split.HarvesterCargoOf(hauler);
                t.Check(split.RefineryFull(firstPlant) && left>0,"满仓无替代厂时保留货物");
                var secondPlant=Site(split,"refinery",91,96);
                split.OrderDeliver(hauler,firstPlant);
                Advance(split,2);
                t.Check(split.StoredMinerals(secondPlant)==0 && split.HarvesterCargoOf(hauler)==left,"满仓时仍保留手动指定工厂");
                split.OrderHarvest(hauler);
                Advance(split,3);
                t.Check(split.RefineryFull(secondPlant) && split.HarvesterCargoOf(hauler)<left &&
                    split.Ledger.Mining/25+split.StoredMinerals(firstPlant)+split.StoredMinerals(secondPlant)+
                    split.HarvesterCargoOf(hauler)==20,"自动返厂转送到有空仓的工厂且总量守恒");
            }
            {
                Tune("[NexMineralGrowth]\nEnabled=no\n[NexHarvest]\nExitSearchRadius=2\n");
                var sealedGate=World();
                var platform=Site(sealedGate,"refinery",96,96);
                for(int yy=platform.Y-1;yy<=platform.Y+platform.Height;yy++)
                for(int xx=platform.X-1;xx<=platform.X+platform.Width;xx++)
                    if(!platform.Contains(xx,yy))sealedGate.FillTerrain(xx,yy,1,1,TerrainType.Rock);
                sealedGate.AddOreField(105,104,0,1);
                var leaving=sealedGate.Spawn("harv",0,105.5f,104.5f,2);
                Advance(sealedGate,3);
                t.Check(sealedGate.WaitingForRefineryExit(leaving) && sealedGate.Ledger.Mining==25,"传送卸货后出口全堵，保留泊位不重复入账");
                sealedGate.FillTerrain(platform.DoorX,platform.DoorY+1,1,1,TerrainType.Clear);
                Advance(sealedGate,6);
                t.Check(!platform.Contains((int)leaving.X,(int)leaving.Y) && !sealedGate.WaitingForRefineryExit(leaving) &&
                    sealedGate.Ledger.Mining==25,"传送矿车在出口恢复后自动驶离");
            }

            {
                const string riskRules = "[NexMineralGrowth]\nEnabled=no\n[NexHarvest]\nAvoidThreats=yes\nCheckRouteSafety=yes\nEnemyBaseBuffer=4\nSafetyCheckSeconds=0.1\n";
                Tune(riskRules);
                var hazardWorld=World();
                var hostilePlant=Site(hazardWorld,"refinery",100,99);
                hostilePlant.Capture(1);
                hazardWorld.Fog.FullVisibility=true;
                hazardWorld.Fog.Recompute(hazardWorld,0);
                hazardWorld.AddGemField(110,104,0,20);
                var cautious=hazardWorld.Spawn("harv",0,94.5f,104.5f,2);
                Advance(hazardWorld,.4f);
                t.Check(hazardWorld.MinerWaitingForSafety(cautious) && !hazardWorld.HarvestStatusOf(cautious).HasTarget,
                    "矿点本身安全，但路线穿过可见的敌基地时等待");
                hostilePlant.Capture(0);
                Advance(hazardWorld,1.3f);
                t.Check(!hazardWorld.MinerWaitingForSafety(cautious) && hazardWorld.HarvestStatusOf(cautious).HasTarget,
                    "危险解除后自动恢复出发");
                hostilePlant.Capture(1);
                Advance(hazardWorld,.35f);
                t.Check(hazardWorld.MinerWaitingForSafety(cautious),"行进中重新发现敌基地时及时中止穿越");
                hazardWorld.OrderHarvest(cautious,110,104);
                Advance(hazardWorld,.4f);
                t.Check(hazardWorld.HarvestStatusOf(cautious).HasTarget && !hazardWorld.MinerWaitingForSafety(cautious),
                    "手动指定的矿格优先于自动避险");

                Tune(riskRules+"CheckRouteSafety=no\n");
                var endpointWorld=World();
                Site(endpointWorld,"refinery",100,99).Capture(1);
                endpointWorld.Fog.FullVisibility=true;
                endpointWorld.Fog.Recompute(endpointWorld,0);
                endpointWorld.AddGemField(102,104,0,20);
                endpointWorld.AddOreField(110,104,0,20);
                var endpointTruck=endpointWorld.Spawn("harv",0,94.5f,104.5f,2);
                Advance(endpointWorld,.4f);
                t.Check(endpointWorld.HarvestStatusOf(endpointTruck).HasTarget && !endpointWorld.MinerWaitingForSafety(endpointTruck),
                    "仅检查终点时可以穿过危险路径选择远处的安全矿");
                endpointWorld.AddOreField(110,104,0,0);
                Advance(endpointWorld,.4f);
                t.Check(endpointWorld.MinerWaitingForSafety(endpointTruck),"自动选择仍避开敌基地附近的宝石矿");

                foreach (bool efficient in new[]{true,false})
                {
                    Tune(riskRules+"EfficiencyScoring="+(efficient?"yes":"no")+"\n");
                    var yieldWorld=World();
                    yieldWorld.AddGemField(107,104,0,1);
                    yieldWorld.AddOreField(102,104,0,40);
                    yieldWorld.Spawn("harv",0,105.5f,104.5f,2);
                    Advance(yieldWorld,4);
                    t.Check(efficient ? yieldWorld.OreAt(107,104)==1 && yieldWorld.OreAt(102,104)<40 :
                        yieldWorld.OreAt(107,104)==0,"每秒收益评分开关区分零星宝石与整车普通矿 "+efficient);
                }
                Tune("");
            }

            {
                Tune("[NexMineralGrowth]\nEnabled=no\n[NexHarvest]\nStopHolds=yes\nReserveDockCells=yes\nMineSeconds=.05\nUnloadSeconds=.1\n");
                var holding=World();
                var dock=Site(holding,"refinery",96,96);
                holding.AddOreField(105,104,0,20);
                holding.AddOreField(107,104,0,20);
                var front=holding.Spawn("harv",0,105.5f,104.5f,2);
                var rear=holding.Spawn("harv",0,107.5f,104.5f,2);
                for(int i=0;i<480 && holding.HarvestStatusOf(front).Phase!=GameWorld.HarvestPhase.Unloading;i++)
                    holding.Update(BattleClock.Step);
                holding.OrderPlayerStop(front);
                Advance(holding,3);
                t.Check(holding.MiningPaused(front) && holding.DockQueuePosition(rear)==1 &&
                    holding.HarvesterCargoOf(rear)==20 && !dock.Contains((int)rear.X,(int)rear.Y),
                    "玩家在卸货平台停止，后车不会传送到前车身上");
                holding.OrderDeliver(front,dock);
                Advance(holding,20);
                t.Check(holding.Ledger.Mining==1000 && holding.HarvesterCargoOf(front)==0 &&
                    holding.HarvesterCargoOf(rear)==0,"平台上的原车恢复交货，后车正常接续，不互相占位");
            }
            {
                const string safety="[NexMineralGrowth]\nEnabled=no\n[NexHarvest]\nAvoidThreats=yes\nEnemyBaseBuffer=4\n";
                Tune(safety+"ManualRiskOverride=no\n");
                var risk=World();
                var foe=Site(risk,"refinery",100,99);
                foe.Capture(1);
                risk.Fog.FullVisibility=true;
                risk.Fog.Recompute(risk,0);
                risk.AddOreField(102,104,0,40);
                var guarded=risk.Spawn("harv",0,94.5f,104.5f,2);
                risk.OrderHarvest(guarded,102,104);
                Advance(risk,1);
                t.Check(risk.MinerWaitingForSafety(guarded) && risk.AssignedMineOf(guarded)==(102,104),
                    "禁止手动冒险时仍保存受威胁的作业区，等待安全");
                Tune(safety+"EnemyBaseTypes=GACNST,NACNST\n");
                var selective=World();
                Site(selective,"refinery",100,99).Capture(1);
                selective.Fog.FullVisibility=true;
                selective.Fog.Recompute(selective,0);
                selective.AddOreField(102,104,0,40);
                var willing=selective.Spawn("harv",0,94.5f,104.5f,2);
                Advance(selective,.2f);
                t.Check(selective.HarvestStatusOf(willing).HasTarget && !selective.MinerWaitingForSafety(willing),
                    "修改需避开的基地建筑清单后及时生效");
                Tune(safety);
                var unknown=World();
                Site(unknown,"refinery",100,99).Capture(1);
                unknown.Fog.FullVisibility=false;
                unknown.Fog.Recompute(unknown,0);
                unknown.AddOreField(102,104,0,40);
                var blind=unknown.Spawn("harv",0,82.5f,104.5f,2);
                Advance(unknown,.2f);
                t.Check(unknown.HarvestStatusOf(blind).HasTarget && !unknown.MinerWaitingForSafety(blind),
                    "看不见的敌方建筑不会泄露给采矿调度");
            }

            {
                foreach(bool avoid in new[]{true,false})
                {
                    Tune("[NexMineralGrowth]\nEnabled=no\n[NexHarvest]\nAvoidThreats="+(avoid?"yes":"no")+"\n");
                    var threats=World();
                    threats.Fog.FullVisibility=true;
                    var tank=threats.Spawn("htnk",1,110.5f,103.5f,2);
                    var observer=threats.Spawn("harv",0,94.5f,104.5f,2);
                    threats.AddGemField(110,104,0,40);
                    threats.Fog.Recompute(threats,0);
                    Advance(threats,.2f);
                    t.Check(threats.MinerWaitingForSafety(observer)==avoid && threats.HarvestStatusOf(observer).HasTarget!=avoid,
                        "自动选矿感知能对矿车开火的敌军，避险开关 "+avoid);
                    if (!avoid) continue;
                    threats.AddOreField(96,104,0,40);
                    Advance(threats,3);
                    t.Check(threats.HarvesterCargoOf(observer)>0 && threats.OreAt(110,104)==40 &&
                        !threats.MinerWaitingForSafety(observer),"有安全备选矿格时恢复采集，绕开敌军火力范围");
                }
                Tune("");
            }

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
