#if NEX_BETA
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class VolcanoTests
{
    private static void Presets(TestRunner t)
    {
        string cfg=Path.Combine(AppContext.BaseDirectory,"Volcanic","eruption-pulses.ini");
        string[] data=File.ReadAllLines(cfg);
        var modes=Ra2Game.WaveTrain.Load(data,out int initial);
        t.Equal("Medium",modes[initial].Preset,"综合试验场初始中喷");
        t.Check(modes.Select(m=>m.Beats.Count).SequenceEqual(new[]{4,7,11,16,28}),"四档通用和持续狂暴脉冲数量");
        t.Check(modes.Select(m=>m.Bombs).SequenceEqual(new[]{24,40,60,96,112}),"五档主飞石数量");
        var extra=modes.Single(m=>m.Preset=="Sustained");
        var ordinary=modes.Single(m=>m.Preset=="Frenzy");
        t.Check(extra.OnlyShape==3 && extra.End==modes[initial].End && extra.Tail>extra.End*.85f &&
                extra.Warning==modes[initial].Warning && extra.Shake>ordinary.Shake &&
                extra.Beats.Count(b=>b.Feed)==9 && extra.MaxRadius>ordinary.MaxRadius,
                "大盆持续狂暴沿用中喷时长，连续喷射并补浆");
        var a=extra.ProfileFor(14);var b=ordinary.ProfileFor(14);
        t.Check(extra.StoneScale>1 && extra.StoneScale<1.2f && a.Flight>b.Flight && a.Jet>b.Jet &&
                a.Fan>b.Fan && a.Width>b.Width && a.Lift>b.Lift && a.Runout>b.Runout &&
                b.Flight==.76f && b.Width==1.78f && ordinary.FloorPressure==0,
                "新档单独抬高弹道、增加抛石半径和溢流，普通大盆参数不受影响");
        var legacy=Ra2Game.WaveTrain.Load(data.TakeWhile(s=>s.Trim()!="[Sustained]")
            .Concat(data.SkipWhile(s=>s.Trim()!="[Shape01]")).ToArray(),out int start);
        t.Check(legacy.Length==4 && start==1 && Ra2Game.WaveTrain.Next(legacy,3,14)==0,"兼容无专属档的旧配置");
        var custom=Ra2Game.WaveTrain.Load(data.Concat(new[]{"[Sustained]","OnlyShape=2",
            "FlightScale=1.3","StoneScale=1.05","FloorPressure=0.72","LaunchJitter=0.1","MaxRadius=1.25"}).ToArray(),out _)[^1];
        t.Check(custom.Supports(13) && !custom.Supports(14) && custom.ProfileFor(13).Flight==1.3f &&
                custom.Shapes[2].Flight==.76f && custom.StoneScale==1.05f && custom.FloorPressure==.72f &&
                custom.LaunchJitter==.1f && custom.MaxRadius==1.25f,"专属档参数按 INI 覆盖并隔离山型");
        foreach(string bad in new[]{"OnlyShape=0","StoneScale=NaN","LaunchJitter=0.5","FloorPressure=2","FlightScale=2"}){
            bool invalid=false;
            try{Ra2Game.WaveTrain.Load(data.Concat(new[]{"[Sustained]",bad}).ToArray(),out _);}
            catch(InvalidDataException){invalid=true;}
            t.Check(invalid,"拒绝无效持续喷发参数 "+bad);
        }
        foreach(var m in modes)
        {
            t.Check(m.Tail+m.CoolingDelay<m.End && m.Beats[0].Feed &&
                    m.Pressure(-1)==0 && m.Pressure(m.End)==0,m.Preset+" 预警与冷却无误喷");
            int index=0;
            foreach(var p in m.Beats)
            {
                t.Check(m.BeatFor(index)==p && m.BeatFor(index+p.Count-1)==p &&
                        m.Pressure(p.Time+.25f*p.Span)>0,m.Preset+" 飞石分批对应喷口压力 "+index);
                index+=p.Count;
            }
        }
        var changed=Ra2Game.WaveTrain.Load(data.Concat(new[]{
            "[Rhythm]","DefaultPreset=Long","Warning=4","FrontDelay=0.6","Afterheat=35",
            "[Ash]","Grains=272","Column=0.92","[Craters]","Join=0.75","[Surface]","CrustShare=0.41"
        }).ToArray(),out int selected);
        t.Check(changed[selected].Preset=="Long" && changed.All(p=>p.Warning==4 && p.FrontDelay==.6f &&
                p.Afterheat==35 && p.Grains==272 && p.Column==.92f && p.Join==.75f && p.CrustShare==.41f),
                "新增 INI 键覆盖所有档位");
        t.Equal(820,modes[initial].Grains,"重读参数不污染既有喷发快照");
        bool rejected=false;
        try{Ra2Game.WaveTrain.Load(data.Concat(new[]{"[Short]","Pulse=1,1,1,3,1"}).ToArray(),out _);}
        catch(InvalidDataException){rejected=true;}
        t.Check(rejected,"禁止倒序重叠脉冲");
    }

    private static void AllMouths(TestRunner t)
    {
        var random=new Random(528);
        int[] mouths=[1,2,1,3];
        var forms=Enumerable.Range(0,4).Select(i=>new Ra2Game.MoltenLake.Geometry(i,mouths[i])).ToArray();
        var world=new GameWorld(WeatherLabMap.WorldSize,WeatherLabMap.WorldSize);
        for(int site=12;site<LabRanges.Count;site++)
        {
            var shape=site%4;
            int[] fields=File.ReadAllText(LabRanges.Asset($"{site}.txt")).Trim().Split(' ',StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
            t.Equal(mouths[shape],fields[0],"喷口数量 "+site);
            var lake=new Ra2Game.MoltenLake(forms[shape],.3f);
            var vents=new (int X,int Y,int H,int R)[fields[0]];
            for(int i=0;i<vents.Length;i++)
            {
                int pos=1+4*i;
                var v=vents[i]=(fields[pos],fields[pos+1],fields[pos+2],fields[pos+3]);
                bool fit=true;
                var starts=new System.Collections.Generic.HashSet<Vector3>();
                for(int j=0;j<40;j++){
                    float radius=8+j%13;
                    var p=lake.LaunchPoint(random,i,v,radius,.83f);
                    starts.Add(p);
                    fit&=p.Z==v.H && new Vector2(p.X-v.X,p.Y-v.Y).Length()<=v.R*.83f-radius+.001f;
                }
                t.Check(fit && starts.Count>24,"飞石在实际喷口范围内分散起飞 "+site+"/"+i);
            }
            var (x,y)=LabRanges.Center(site);
            world.AddVolcano(site,x,y,vents,File.ReadAllBytes(LabRanges.Asset($"{site}.mask")));
            var vent=world.Volcanoes[site];
            vent.WarningTime=4;vent.CoolingTime=6;
            t.Check(vent.Begin((_,_)=>0) && vent.Age==-4,"读取各山独立预警时间 "+site);
            var front=vent.EmitLavaFront(new(0,0,1),new(100,100),.2f);
            t.Check(!front.HasCollisionBox && front.Supply.SourceId==site,"先锋来源及无碰撞属性 "+site);
            vent.Stop();
        }
        t.Equal(12,world.Volcanoes.Count,"三种气候四种造型全部登记");
        var a=world.Volcanoes[13];var b=world.Volcanoes[21];
        a.Begin((_,_)=>0);
        for(int i=0;i<310;i++)world.Update(1f/30);
        t.Check(a.Phase==VolcanoPhase.Cooling && b.Phase==VolcanoPhase.Dormant,
                "同造型不同气候不共用喷发时钟");
        a.Stop();
        var rule=new OverlayRule("LAVA",.36f,5);
        world.GenerateOverlay(rule,a.X+18,a.Y,origin:a.Id,impact:true);
        world.GenerateOverlay(rule,b.X+18,b.Y,origin:b.Id,impact:true);
        t.Check(world.SurfaceOverlays.Values.Any(t=>t.Impact.Any(x=>x)),"飞石保留撞击来源");
        world.CoolSource(a.Id);
        t.Check(!world.MoltenAt(a.X+18,a.Y) && world.MoltenAt(b.X+18,b.Y),"冷却只清除对应山的热源");
    }
    private static void Outlets(TestRunner t)
    {
        var ini=File.ReadAllLines(Path.Combine(AppContext.BaseDirectory,"Volcanic","eruption-pulses.ini"));
        var modes=Ra2Game.WaveTrain.Load(ini,out _);
        for(int site=12;site<LabRanges.Count;site++){
            var file=File.ReadAllText(LabRanges.Asset($"{site}.txt"));
            var spec=file.Trim().Split(' ',StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
            var vents=new (int X,int Y,int H,int R)[spec[0]];
            for(int j=0;j<vents.Length;j++){
                int k=4*j+1;vents[j]=(spec[k],spec[k+1],spec[k+2],spec[k+3]);
            }
            if(site<16){
                int shape=site%4;
                float spread=modes[0].Shapes[shape].SmokeSpread;
                var layout=new Ra2Game.MoltenLake.Geometry(shape,vents.Length,spread);
                if(shape==2){
                    var roots=layout.SmokeRoots[0];var pool=layout.Mouths[0];
                    t.Check(roots.Length>2 && roots.All(q=>q.Weight>=224 && pool.Contains(q)) &&
                          roots[^1].X-roots[0].X>=(pool.Max(q=>q.X)-pool.Min(q=>q.X))*.78f,
                          "大盆烟根横跨实测湖面，采样点均在熔岩内");
                    t.Check(roots.All(q=>q.Y<(pool.Max(p=>p.Y)+pool.Min(p=>p.Y))*.5f),
                          "大盆常态烟根保留前沿亮纹");
                }else t.Check(layout.SmokeRoots.All(v=>v.Length==0),"其他火山沿用原烟根 "+site);
            }
            // The first bank point is in local coordinates. Read the real
            // channel heads so a re-exported vent cannot lose its lava feed.
            var fed=new bool[vents.Length];
            for(int lane=0;lane<(site%2==0?2:4);lane++){
                string path=Path.Combine(AppContext.BaseDirectory,"Volcanic",$"{12+site%4}-{lane}-0.channel");
                using var ch=new BinaryReader(File.OpenRead(path));ch.BaseStream.Position=32;
                fed[Ra2Game.VentSequence.ClosestMouth(vents,ch.ReadSingle(),ch.ReadSingle())]=true;
            }
            t.Check(fed.All(x=>x),"各喷口均接到实际山沟 "+site);
            bool basin=site%4==2;
            t.Check(modes.Count(m=>m.Supports(site))==(basin?5:4) &&
                Ra2Game.WaveTrain.Next(modes,3,site)==(basin?4:0) &&
                Ra2Game.WaveTrain.Next(modes,4,site)==0,"档位按地形轮换且不泄漏 "+site);
            foreach(var mode in modes){
                if(!mode.Supports(site))continue;
                string tag=site+" "+mode.Preset;
                var plan=new Ra2Game.VentSequence(mode,site,vents,0,4);
                bool time=true,sweep=true,signals=true,ash=true,quota=true,matched=true;
                int rocks=0;
                for(int i=0;i<mode.Beats.Count;i++){
                    var wave=mode.Beats[i];var list=plan.Beats[i];
                    float end=i+1<mode.Beats.Count?mode.Beats[i+1].Time:mode.Tail+mode.CoolingDelay;
                    foreach(var slot in list){
                        time&=slot.At>=wave.Time && slot.Span>0 && slot.At+slot.Span<=end+.0001f;
                        signals&=plan.Buildup(slot.Mouth,slot.At-.5f*slot.Lead)>0 &&
                                 plan.Power(slot.Mouth,slot.At+.25f*slot.Span)>0;
                        float cx=MathF.Cos(plan.Bearing(slot,.5f));
                        sweep&=list.Length<=1||slot.Rank==0||cx>MathF.Cos(plan.Bearing(list[slot.Rank-1],.5f));
                    }
                    float span=plan.AshDuration(i,wave.Span*1.16f+1.27f);
                    int last=-1;
                    for(int band=0;band<16;band++){
                        float dt=span*band/16;
                        int mouth=plan.AshOutlet(i,band,dt);
                        ash&=list.Any(q=>q.Mouth==mouth && q.At<=wave.Time+dt+.0001f);
                        if(site%4==3){
                            int rank=Array.FindIndex(list,q=>q.Mouth==mouth);
                            ash&=rank>=last && rank<=last+1;
                            last=rank;
                            if(band==15)ash&=rank==2;
                        }
                    }
                    for(int j=0;j<wave.Count;j++){
                        var q=list[j%list.Length];
                        float when=mode.Release(q,plan.Profile,j,wave.Count,1);
                        matched&=plan.Power(q.Mouth,when)>0;rocks++;
                    }
                    if(site%4==0){
                        matched&=list.Length==1 && list[0].Mouth==0 && list[0].Span==wave.Span &&
                             list[0].At==wave.Time && plan.Fronts[i]==(wave.Feed?4:0);
                        float sample=wave.Time+.28f*wave.Span;
                        matched&=MathF.Abs(plan.Power(0,sample)-mode.Pressure(sample))<.00001f &&
                            MathF.Abs(plan.Buildup(0,wave.Time-.15f)-mode.BuildUp(wave.Time-.15f))<.00001f;
                    }else if(site%4==1){
                        matched&=i==mode.Beats.Count-1 ?
                            list.Length==2 && list[0].At==list[1].At :
                            list.Length==1 && list[0].Mouth==i%2 &&
                            plan.Power(1-list[0].Mouth,wave.Time+.4f*wave.Span)==0 &&
                            MathF.Cos(plan.Bearing(list[0],.5f))*(list[0].Mouth==0?-1:1)>0;
                    }else if(site%4==2){
                        var f=plan.Profile;
                        matched&=(mode.Preset=="Sustained"?f.Flight>1:f.Flight<1) &&
                            f.Jet<1 && f.Lift>0 && f.Width>1 && f.Runout<1;
                    }else{
                        matched&=list.Length==3 && list[0].Mouth==0 && list[1].Mouth==2 &&
                            list[2].Mouth==1 && list[0].At<list[1].At && list[1].At<list[2].At;
                    }
                }
                if(mode.Preset=="Sustained"){
                    bool continuous=plan.Fronts.Sum()==36;
                    float prevEarly=0,prevLate=0;
                    for(int i=0;i<plan.Beats.Length;i++){
                        var slot=plan.Beats[i][0];int n=mode.Beats[i].Count;
                        for(int j=0;j<n;j++){
                            float early=mode.Release(slot,plan.Profile,j,n,0),late=mode.Release(slot,plan.Profile,j,n,1);
                            continuous&=early>prevLate && late-prevEarly<.43f && late<mode.Tail;
                            prevEarly=early;prevLate=late;
                        }
                    }
                    for(int frame=0;frame<mode.Tail*60;frame++)continuous&=plan.Power(0,frame/60f)>=1;
                    t.Check(continuous && plan.Power(0,-.01f)==0 &&
                        plan.Power(0,mode.Tail+mode.CoolingDelay+.01f)==0,"持续狂暴无喷压断档和飞石长间隔 "+site);
                }
                foreach(int fronts in new[]{1,3,4,24}){
                    var second=new Ra2Game.VentSequence(mode,site,vents,1,fronts);
                    quota&=second.Fronts.Sum()==fronts*mode.Beats.Count(q=>q.Feed);
                    if(site%4==1)quota&=second.Beats[0][0].Mouth==1 && plan.Beats[0][0].Mouth==0;
                }
                t.Check(quota && rocks==mode.Bombs,"分口不增加先锋或飞石 "+tag);
                t.Check(time && signals && ash,"预热、喷射与灰柱按同一喷口时钟触发 "+tag);
                t.Check(matched && sweep,"山型节奏、弹道和落点扇区 "+tag);
            }
        }
        var edited=Ra2Game.WaveTrain.Load(ini.Concat(new[]{"[Shape02]","Order=1,0","FinalTogether=0",
            "[Shape03]","Runout=0.8","Width=1.2","Lift=6","SmokeSpread=0.41","[Shape04]","Delay=0.19"}).ToArray(),out _);
        var swapped=new Ra2Game.VentSequence(edited[0],13,new[]{(-10,1,1,3),(10,1,1,2)},0,4);
        t.Check(swapped.Beats[0][0].Mouth==1 && swapped.Beats[^1].Length==1 &&
            MathF.Cos(swapped.Bearing(swapped.Beats[0][0],.5f))>0,"轮换顺序改动不颠倒实际左右");
        t.Check(edited.All(q=>q.Shapes[2].Runout==.8f && q.Shapes[2].Width==1.2f &&
            q.Shapes[2].Lift==6 && q.Shapes[2].SmokeSpread==.41f && q.Shapes[3].Delay==.19f),"山型覆盖不依赖档位");
        var adjusted=edited[^1].ProfileFor(22);
        t.Check(adjusted.Runout==.8f*1.36f && adjusted.Width==1.2f*1.21f && adjusted.Lift==6*1.35f &&
            adjusted==edited[^1].ProfileFor(18),"专属倍率在山型覆盖后仅应用一次");
        foreach(string error in new[]{"Order=1,1","Order=0,3","Delay=NaN","Sector=1.4",
            "Mode=Unknown","SmokeSpread=1.05","Landing=1,2,700,600","LaunchWindow=0.9,0.4"}){
            bool invalid=false;
            try{Ra2Game.WaveTrain.Load(ini.Concat(new[]{"[Shape02]",error}).ToArray(),out _);}
            catch(InvalidDataException){invalid=true;}
            t.Check(invalid,"拒绝异常山型配置 "+error);
        }
    }
    public static void Run(TestRunner t)
    {
        VolcanoTuningTests.Run(t);
        VentClimateTests.Run(t);
        Presets(t);
        Outlets(t);
        AllMouths(t);
        var world = new GameWorld(32, 32);
        var plant = world.PlaceStructure(BuildingCatalog.PowerPlant, 0, 14, 14, 2, 2, 0)!;
        var source = new LavaSupply(12, 80);
        var start = new Vector2(5.5f, 15);
        var goal = new Vector2(24.5f, 15);
        var flow = new LavaFlowField(start, goal, 1, source);
        t.Check(flow.Refresh(world) && flow.Bends > 0, "流场沿发电厂外缘分流");
        t.Check(!flow.Refresh(world), "障碍未变化时复用流场");
        var lava = new OverlayRule("LAVA", .6f, 30);
        for(float d = 0; d < flow.Length; d += .08f)
        {
            var p = flow.At(d);
            world.GenerateOverlay(lava, p.X, p.Y, source);
        }
        world.GenerateOverlay(lava, 13.9f, 15, source);
        bool clear = true;
        for(int y = 14; y < 16; y++)
            for(int x = 14; x < 16; x++)
                clear &= !world.SurfaceOverlays.ContainsKey(y * world.Width + x);
        t.Check(clear, "存活建筑的地基内无熔体");
        for(int n = 0; n < 600 && !plant.IsDead; n++)world.Update(1f / 30);
        t.Check(plant.IsDead && world.CharredFoundations == 1, "边缘接触持续灼烧建筑");
        t.Check(flow.Refresh(world) && flow.Bends == 0, "建筑消失后流场恢复直通");
        int count = source.Laid.Count;
        flow.Reconnect(world);
        t.Check(flow.Redirecting && flow.Distance > 0 && flow.Distance < 9, "从连续热流末端继续推进");
        t.Equal(count, source.Laid.Count, "改道保留消耗记录");
        t.Check(!world.MoltenAt(15, 15), "地基焦痕本身不产生岩浆");
        for(float d = flow.Distance; d < flow.Length; d += .08f)
        {
            var p = flow.At(d);
            world.GenerateOverlay(lava, p.X, p.Y, source);
        }
        t.Check(world.MoltenAt(15, 15), "改道后熔体流过空出的地基");
        world.CoolSource(12);
        t.Check(!world.MoltenAt(15, 15) && world.BasaltCells.Contains(15 * world.Width + 15),
            "停止喷发后固化为岩床");
        var guided = new LavaFlowField(start, goal, 1, new LavaSupply(14, 80),
            [new Vector2(9, 17),new Vector2(14, 16),new Vector2(20, 14)]);
        t.Check(guided.Refresh(world) && guided.Guided && guided.Bends == 3, "开阔地面沿第二版弯曲河床流动");
        world.PlaceStructure(BuildingCatalog.PowerPlant, 0, 13, 15, 2, 2, 0);
        t.Check(guided.Refresh(world) && !guided.Guided, "河道受阻时转入实时分流");
        bool dry = true;
        for(float d = 0; d < guided.Length; d += .04f)
        {
            var p = guided.At(d);
            if(p.X >= 13 && p.X < 15 && p.Y >= 15 && p.Y < 17)dry=false;
        }
        t.Check(dry && guided.Length > 0, "改道避开存活建筑占地");
        world.ClearStructures(0);
        t.Check(guided.Refresh(world) && guided.Guided, "障碍移除后恢复原河道");
        var bedCount = world.BasaltCells.Count;
        for (int tick = 0; tick < 3600; tick++)world.Update(1f/60);
        t.Check(bedCount > 0 && world.BasaltCells.Count == bedCount
            && world.SurfaceOverlays[15 * world.Width + 15].Name == "BASALT", "本局岩床不会随时间消失");
        var nextMatch = new GameWorld(32,32);
        t.Check(nextMatch.SurfaceOverlays.Count == 0 && nextMatch.BasaltCells.Count == 0,
            "新对局不继承岩床和烧痕");
        var limited = new LavaSupply(13, 3);
        for(int x = 2; x < 12; x++)world.GenerateOverlay(lava, x, 6, limited);
        t.Check(limited.Empty && limited.Laid.Count == 3, "单个先锋不超出覆盖格数上限");
    }
}
#endif
