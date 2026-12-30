#if NEX_BETA
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Collections.Generic;
using Nex.App;
using Nex.Engine.Formats;
using Burst= Nex.App.VolcanicTerrain.SeaBurst;
using Field= Nex.App.VolcanicTerrain.SeaEruptions;

namespace Nex.Tests;

internal static class SeaEruptionTests
{
    internal static void Run(TestRunner t)
    {
        const int seed=315239;
        var layout=FrontierVolcano.Load()??throw new InvalidDataException("烬冠火山");
        var deployment=new FrontierRules().Apply(layout.Sections);
        var material=layout.Material(new VolcanicRules()) with {SeaSeed=seed};
        GraphicsQuality Quality(QualityLevel q)=>GraphicsQuality.Resolve(q,0,1920,1080);
        var low=Quality(QualityLevel.VeryLow);
        var high=Quality(QualityLevel.Ultra);
        string folder=Path.Combine(AppContext.BaseDirectory,"Volcanic");
        var settings=TerrainActivityRules.Parse(File.ReadAllText(Path.Combine(folder,"terrain-activity.ini"))).Eruptions;
        CheckPrimitives(t);
        bool Group(int i,SeaPlume id,float min,float max,params (SeaPlume,int)[] choices)
        {
            var group=settings.Groups[i];
            return group.Id==id && group.Period==new EffectRange(min,max) &&
                group.Variants.SequenceEqual(choices);
        }
        t.Check(settings.Runs(true,100) && settings.Limit==12 && settings.Groups.Count==3 &&
            Group(0,SeaPlume.Spire,5,12,(SeaPlume.Spire,100)) &&
            Group(1,SeaPlume.Arc,15,30,(SeaPlume.Veil,42),(SeaPlume.Arc,58)) &&
            Group(2,SeaPlume.Fan,45,90,(SeaPlume.Fan,100)),
            "随包 INI 的三组时序与四款权重");

        var tiny=new Dictionary<SeaPlume,SeaAtlas>();
        var full=new Dictionary<SeaPlume,SeaAtlas>();
        foreach(var k in Enum.GetValues<SeaPlume>())
        {
            var a=SeaAtlas.Load(folder,k,low,_=>{},_=>{});
            var b=SeaAtlas.Load(folder,k,high,_=>{},_=>{});
            t.Check(a!=null && b!=null && a.SourceSize[0]==256 && b.SourceSize[0]==512 &&
                a.Duration==b.Duration && a.Travel==b.Travel && a.LandingFrameHint==b.LandingFrameHint &&
                a.Footprint.SequenceEqual(b.Footprint) &&
                a.PreviewWidth==b.PreviewWidth && a.Frames.Length==b.Frames.Length && a.Fps==30,
                k+" 两档完整，时长、落点和喷溅范围不变");
            if(a==null || b==null)return;
            tiny.Add(k,a);full.Add(k,b);
            var root=new Vector2(805.5f,433);
            bool fixedRoot=true;
            foreach(var sheet in new[]{a,b})
            foreach(float z in new[]{.31f,1,3.7f,1,.31f})
            for(int n=0;n<sheet.Frames.Length;n++)
            {
                var f=sheet.Frames[n];
                var left=sheet.Place(n,root,z*sheet.PreviewWidth,false);
                var right=sheet.Place(n,root,z*sheet.PreviewWidth,true);
                float scale=z*sheet.PreviewWidth/sheet.SourceSize[0];
                fixedRoot &= MathF.Abs(left.X+right.X+left.Width-root.X*2)<.001f &&
                    MathF.Abs(left.Y+(sheet.Pivot[1]-f.Dy)*scale-root.Y)<.001f &&
                    MathF.Abs(left.X+(sheet.Pivot[0]-f.Dx)*scale-root.X)<.001f &&
                    left.Width==right.Width && left.Height==right.Height;
            }
            t.Check(fixedRoot && !(a with {Pivot=[float.NaN,0]}).Valid(a.Id,256) &&
                !(a with {Frames=[a.Frames[0],a.Frames[1] with {X=a.Width}]}).Valid(a.Id,256),
                k+" 裁边、镜像、平移缩放折返保持喷口锚点，坏图不越界");
        }
        CheckFallback(t,folder,low,high);
        using var terrain=new VolcanicTerrain(material,low,layout,deployment);
        using var other=new VolcanicTerrain(material with {SeaSeed=seed+1},high,layout,deployment);
        CheckAudio(t,folder,terrain,settings,tiny);
        var regular=new Field(terrain,settings,k=>tiny[k]);
        var skipped=new Field(terrain,settings,k=>full[k]);
        var shuffled=new Field(other,settings,k=>full[k]);
        bool same=true,legal=true,different=false;
        var shots=new HashSet<(double,Vector2)>();
        var kinds=new HashSet<SeaPlume>();
        var directions=new HashSet<bool>();
        for(int i=0;i<=480;i++)
        {
            double at=i*.25;
            regular.Advance(at);
            legal &= regular.Active.Count<=settings.Limit;
            foreach(var b in regular.Active)
            {
                legal &= b.Start<=at && b.Start+b.Atlas.Duration>at;
                if(!shots.Add((b.Start,b.Root)))continue;
                kinds.Add(b.Kind);directions.Add(b.Mirror);
                legal &= regular.OpenSea(b) && terrain.Distance(b.Root.X,b.Root.Y)<=-settings.Clearance
                    && terrain.Distance(b.Landing.X,b.Landing.Y)<=-settings.Clearance;
            }
            if(i%12==0)
            {
                skipped.Advance(at);
                shuffled.Advance(at);
                same &= Match(regular,skipped);
                different |= !Match(regular,shuffled);
            }
        }
        t.Check(legal && kinds.Count==4 && directions.Count==2 && shots.Count>0,
            "四款在五境前哨自然起喷，喷口、落点、前景崖面和并发均通过检查");
        t.Check(same && different,"同种子跨画质、跨帧率复现喷发，新海面种子改变喷发");
        var snap=regular.Active.ToArray();
        regular.Advance(120);
        bool still=snap.SequenceEqual(regular.Active);
        regular.Advance(0);
        still &= regular.Active.Count==0;
        regular.Advance(120);
        t.Check(still && snap.SequenceEqual(regular.Active),"同刻重绘、重置时钟和回放不重复抽样");
        var overrideRules=TerrainActivityRules.Parse("""
            [SeaEruptions]
            Mirror=100
            Limit=1
            LeadIn=0
            ScaleMin=1
            ScaleMax=1
            [SeaEruptions.Arc]
            Min=3
            Max=2
            Veil=100
            """).Eruptions;
        int seen=0;
        var one=new Field(terrain,overrideRules,k=>{seen++;return tiny[k];});
        bool only=seen==1 && overrideRules.Groups.Single().Period==new EffectRange(3,3);
        int found=0;
        for(int j=0;j<80;j++){
            one.Advance(j*.5);
            only &= one.Active.Count<=1;
            foreach(var b in one.Active){
                found++;
                only &= b.Kind==SeaPlume.Veil && b.Mirror && b.Width==b.Atlas.PreviewWidth;
            }
        }
        t.Check(only && found>0,"INI 单独启用双层火幕，约束方向、间隔、缩放和上限");
        foreach(var cfg in new[]{settings with {Enabled=false},settings with {Limit=0}})
        {
            var off=new Field(terrain,cfg,_=>throw new InvalidDataException("关闭时不读取图集"));
            off.Advance(90);
            t.Check(off.Active.Count==0,"关闭喷发时不分配图集或触发事件");
        }
        var broken=TerrainActivityRules.Parse("""
            [SeaEruptions]
            Region=-1
            Limit=120
            Heat=590
            ScaleMax=Infinity
            Mirror=-7
            [SeaEruptions.Spire]
            Min=NaN
            Spire=100
            [SeaEruptions.Arc]
            Min=0
            Arc=100
            [SeaEruptions.Veil]
            Min=30
            Invalid=100
            Veil=0
            """).Eruptions;
        t.Check(broken.Groups.Count==0 && broken.Region==640 && broken.Limit==48 &&
            broken.Heat==2 && broken.Scale==settings.Scale && broken.Mirror==0 && !broken.Runs(true,100),
            "禁用、空组、未知素材和非有限参数不产生无效计时器");
        var mix=TerrainActivityRules.Parse("""
            [SeaEruptions]
            Mirror=0
            LeadIn=0
            [SeaEruptions.Veil]
            Min=1
            Max=2
            Fan=50
            Spire=50
            [SeaEruptions.Arc]
            Min=2
            Spire=20
            Arc=80
            """).Eruptions;
        int loads=0;
        var mixed=new Field(terrain,mix,k=>{loads++;return k==SeaPlume.Arc?null:tiny[k];});
        var picked=new HashSet<SeaPlume>();
        bool valid=true;
        for(int i=0;i<100;i++)
        {
            mixed.Advance(i*.25);
            foreach(var b in mixed.Active)
            {
                valid &= !b.Mirror;
                picked.Add(b.Kind);
            }
        }
        t.Check(loads==3 && valid && picked.SetEquals([SeaPlume.Fan,SeaPlume.Spire]),
            "计时器按配置跨组组合，重复素材只加载一次，缺失的选项不占权重");
        t.Check(!mix.Runs(true,0) && !mix.Runs(false,100) && mix.Runs(true,100) &&
            !terrain.ClearSeaStrip(-terrain.HalfSpan-1,2,0,10,26) &&
            !terrain.ClearSeaStrip(2,8,-terrain.HalfSpan,10,26),
            "地形关闭与零流速禁用喷发，地图边界外禁止落点");
    }

    sealed class Ear : ILocalListener
    {
        public float Range=1;
        public Vector2 Point;
        public readonly List<(string Name,Vector2 Point,float Level)> Calls=new();
        public int Stops;
        public float Gain(Vector2 at,Nex.Core.Unit? source){Point=at;return Range;}
        public int Start(string name,bool loop,float level)
        {
            if(loop)throw new Exception("喷发不能成为常驻循环");
            Calls.Add((name,Point,level));
            return Calls.Count;
        }
        public bool Set(int handle,float level)=>true;
        public void Stop(int handle,float fade)=>Stops++;
    }

    static void CheckAudio(TestRunner t,string folder,VolcanicTerrain terrain,SeaEruptionRules settings,
        Dictionary<SeaPlume,SeaAtlas> sheets)
    {
        var config=settings.Audio;
        var field=new Field(terrain,settings,k=>sheets[k]);
        var center=new Vector2(terrain.Origin/30f+.5f);
        SoundClip Read(string key)
        {
            var pcm=File.ReadAllBytes(Path.Combine(folder,key+".s16"));
            var samples=new short[pcm.Length/2];
            Buffer.BlockCopy(pcm,0,samples,0,pcm.Length);
            return new SoundClip(samples,22050);
        }
        var clips=new Dictionary<string,SoundClip[]>();
        var player=VolcanicTerrain.SeaSoundPlayer.Prepare(config,field,center,Read,
            (name,variants,gain,repeat)=>clips.Add(name,variants));
        bool trackData=config.Cues.Count==8 && clips.Count==8 && player!=null;
        foreach(var (kind,sheet) in sheets)
        {
            trackData &= sheet.LandingFrameHint>0 && sheet.LandingFrameHint<sheet.Frames.Length &&
                config.Cues.Count(x=>x.Kind==kind && x.Landing)==1 &&
                config.Cues.Count(x=>x.Kind==kind && !x.Landing)==1;
            foreach(string suffix in new[]{"Rise","Fall"})
            {
                if(!clips.TryGetValue("Sea.Lava"+kind+suffix,out var a)){trackData=false;continue;}
                trackData &= a.Length==3 && a[0].SampleRate==22050 && a[1].SampleRate<a[0].SampleRate &&
                    a[2].SampleRate>a[0].SampleRate && a.All(s=>s.Samples==a[0].Samples) &&
                    a[0].Samples.Any(v=>Math.Abs((int)v)>2000) &&
                    Math.Abs((int)a[0].Samples[0])<20 && Math.Abs((int)a[0].Samples[^1])<20;
            }
        }
        t.Check(trackData,"四款喷发各有起喷、回落采样，三档音高共用原始波形，首尾无突变");
        if(player==null)return;

        // Place one isolated event in the same field, before the region timers can fire.
        var ear=new Ear();
        var atlas=sheets[SeaPlume.Arc];
        Burst arc=new(SeaPlume.Arc,atlas,new(210,50),atlas.PreviewWidth,true,0);
        field.Active.Add(arc);
        void Step(double at)
        {
            field.Advance(at);
            field.Active.RemoveAll(b=>b.Root!=arc.Root);
            player.Step(ear,field,1f/30);
        }
        double touch=atlas.LandingFrameHint/(double)atlas.Fps;
        Step(0);Step(0);Step(.01);Step(touch-.001);
        t.Check(ear.Calls.Count==1 && ear.Calls[0].Name=="Sea.LavaArcRise",
            "进入起喷帧只发声一次，重复刷新和落点前一帧不补播");
        Step(touch);Step(touch+.01);
        Vector2 Project(Vector2 pos)=>new((pos.X-pos.Y)*30,(pos.X+pos.Y-1)*15-terrain.Origin);
        t.Check(ear.Calls.Count==2 && ear.Calls[1].Name=="Sea.LavaArcFall" &&
            Vector2.Distance(Project(ear.Calls[0].Point),arc.Root)<.002f &&
            Vector2.Distance(Project(ear.Calls[1].Point),arc.Landing)<.002f,
            "镜像火拱在图集指定帧由实际另一侧落点发声");
        ear.Range=0;
        Step(touch+.08);
        ear.Range=1;
        Step(touch+.09);
        t.Check(ear.Stops==2 && ear.Calls.Count==2,"离屏淡出已有声音，折返时不重播");
        Step(0);
        field.Active.Add(arc with {Start=.08});
        ear.Range=0;
        Step(.10);
        ear.Range=1;
        Step(.12);
        t.Check(ear.Calls.Count==2,"战雾中或听区外发生的起喷不会积压到重新可见时");
        Step(.08+touch+.01);
        t.Check(ear.Calls.Count==3 && ear.Calls[^1].Name=="Sea.LavaArcFall",
            "起喷在听区外，回落前移入允许单独听见落点");
        player.Silence(ear);
        Step(.08+touch+.01);
        t.Check(ear.Stops==3 && ear.Calls.Count==3,"暂停清理，恢复同一时刻不会重复发声");
        var marker=new AnimationMarker(.5);
        t.Check(!marker.Crossed(1,1,2,.1f) && marker.Crossed(1,1.45,1.53,.1f) &&
            !marker.Crossed(1,1.5,1.56,.1f),"快进跳过过期声音，正常跨帧保留且只触发一次");

        foreach(var silent in new[]{config with{Enabled=false},config with{Master=0},config with{MaxShots=0}})
            t.Check(VolcanicTerrain.SeaSoundPlayer.Prepare(silent,field,center,
                _=>throw new InvalidOperationException(),(_,_,_,_)=>{})==null,"静音时不加载音效");
        var custom=TerrainActivityRules.Parse("""
            [SeaEruptionAudio]
            Master=35
            Pitch=0
            MaxShots=1
            RepeatSeconds=3.2
            [SeaEruptionAudio.Arc]
            LavaArcRise=Start,3,25,50,1
            LavaMissing=Landing,0,100,50,1
            LavaInvalid=Other,0,100,50,2
            LavaIgnored=Start,1200,0,80,0
            Lava../Outside=Start,2,0,20,2
            LavaMuted=Landing,0,100,0,0
            """).Eruptions.Audio;
        clips.Clear();
        var customPlayer=VolcanicTerrain.SeaSoundPlayer.Prepare(custom,field,center,Read,
            (name,variants,_,_)=>clips.Add(name,variants));
        t.Check(customPlayer!=null && custom.Cues.Count==3 && clips.Count==1 &&
            clips["Sea.LavaArcRise"].Length==1 && custom.MaxShots==1 && custom.RepeatSeconds==3.2f,
            "无效或缺失采样只跳过该项，配置可关闭音高变化和调节频率");
        if(customPlayer==null)return;
        field.Advance(0);field.Active.Add(arc);
        var testEar=new Ear();
        field.Advance(.09);customPlayer.Step(testEar,field,.09f);
        bool delayed=testEar.Calls.Count==0;
        field.Advance(.11);customPlayer.Step(testEar,field,.02f);
        t.Check(delayed && testEar.Calls.Count==1 && Math.Abs(testEar.Calls[0].Level-.175f)<.0001f &&
            Vector2.Distance(Project(testEar.Calls[0].Point),Vector2.Lerp(arc.Root,arc.Landing,.25f))<.002f,
            "配置帧偏移、主音量、分段增益和沿弧位置生效");
    }

    static void CheckPrimitives(TestRunner t)
    {
        var schedule=new EffectSchedule<int>(1,_=>.5f);
        schedule.Add(2,new(2,2),7);
        schedule.Add(3,new(2,2),15);
        schedule.Add(9,new(0,0),5);
        var draws=new List<EffectSchedule<int>.Tick>();
        while(schedule.TryTake(4,out var tick))draws.Add(tick);
        schedule.Reset(_=>{});
        var again=new List<EffectSchedule<int>.Tick>();
        for(int i=0;i<=40;i++)while(schedule.TryTake(i*.1,out var tick))again.Add(tick);
        t.Check(draws.Select(x=>x.Source).SequenceEqual([2,3,2,3]) && draws.SequenceEqual(again),
            "重复计时器跳过无效间隔，同刻触发保持稳定次序，分帧与直接到达一致");
        var options=new EffectChoices<string>();
        options.Add("skip",0);
        options.Add("first",42);
        options.Add("second",58);
        t.Check(options.Pick(0)=="first" && options.Pick(.419f)=="first" &&
            options.Pick(.42f)=="second" && options.Pick(.9999f)=="second",
            "权重区间覆盖全部采样值并忽略零权重");
        bool unique=true;
        for(int n=1;n<=96;n++)
        {
            var order=new SiteOrder(n,.97f,.84f);
            var indices=new HashSet<int>();
            for(int i=0;i<n;i++)unique &= order[i]>=0 && order[i]<n && indices.Add(order[i]);
        }
        t.Check(unique,"候选点遍历在任意大小区域内无重复、无遗漏");
    }

    static bool Match(Field a,Field b)
    {
        if(a.Active.Count!=b.Active.Count)return false;
        for(int i=0;i<a.Active.Count;i++)
        {
            Burst x=a.Active[i],y=b.Active[i];
            if(x.Kind!=y.Kind || x.Start!=y.Start || x.Root!=y.Root || x.Mirror!=y.Mirror ||
                x.Width!=y.Width || x.FrameAt(a.Time)!=y.FrameAt(b.Time))return false;
        }
        return true;
    }

    static void CheckFallback(TestRunner t,string folder,GraphicsQuality low,GraphicsQuality high)
    {
        string staging=Directory.CreateTempSubdirectory("NexSeaAtlas").FullName;
        try
        {
            const SeaPlume type=SeaPlume.Spire;
            int calls=0;
            SeaAtlas? Get(GraphicsQuality q)=>SeaAtlas.Load(staging,type,q,_=>calls++,_=>calls++);
            bool ok=Get(high)==null && calls==0;
            foreach(string ext in new[]{"json","png"})
            {
                string file="LavaSpire.256."+ext;
                File.Copy(Path.Combine(folder,file),Path.Combine(staging,file));
            }
            ok &= Get(high)?.SourceSize[0]==256;
            File.WriteAllText(Path.Combine(staging,"LavaSpire.512.json"),"{");
            ok &= Get(high)?.SourceSize[0]==256 && Get(low)?.SourceSize[0]==256;
            File.Copy(Path.Combine(folder,"LavaSpire.512.json"),Path.Combine(staging,"LavaSpire.512.json"),true);
            File.WriteAllBytes(Path.Combine(staging,"LavaSpire.512.png"),new byte[12]);
            ok &= Get(high)?.SourceSize[0]==256 && calls==4;
            t.Check(ok,"增强图缺失、元数据损坏或 PNG 截断时逐款回退，无图时只跳过该款");
        }
        finally
        {
            foreach(string file in Directory.GetFiles(staging))File.Delete(file);
            Directory.Delete(staging);
        }
    }
}
#endif
