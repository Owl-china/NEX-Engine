#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Nex.App;
using Nex.Core;
using Nex.Engine.Audio;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static class GyreAudioTests
{
    sealed class Listener : ILocalListener
    {
        public float Level=1;
        public readonly Dictionary<int,(string name,bool loop,float level)> Live=new();
        public readonly List<string> Heard=new();
        public int Starts(string name)=>Heard.Count(x=>x==name);
        public float Gain(Vector2 point,Unit? source)=>Level;
        public int Start(string name,bool loop,float level)
        {
            Heard.Add(name);
            int id=Heard.Count;
            Live.Add(id,(name,loop,level));
            return id;
        }
        public bool Set(int handle,float level)
        {
            if(!Live.TryGetValue(handle,out var s))return false;
            Live[handle]=(s.name,s.loop,level);
            return true;
        }
        public void Stop(int handle,float fade)=>Live.Remove(handle);
        public void Finish()
        {
            foreach(var (id,s) in Live)if(!s.loop)Live.Remove(id);
        }
    }

    public static void Run(TestRunner t,Func<GameWorld> fixture,FrontierRules config,bool[] cells)
    {
        const float dt=1f/30;
        var clips=new Dictionary<string,SoundClip[]>();
        GyreAudio.Register((name,set,_,_)=>clips.Add(name,set));
        var all=clips.Values.SelectMany(x=>x).ToArray();
        t.Check(clips.Count==15 && clips["GyreSurge"].Length==2 && all.Length==16 &&
            all.All(c=>c.SampleRate==SoundOutput.SampleRate && c.Samples.Length>c.SampleRate &&
             c.Samples.Max()>5000 && c.Samples.Min()>short.MinValue && c.Samples.Max()<short.MaxValue),
             "漩涡 16 个单声道采样可解码、无静音或截顶");
        foreach(var name in new[]{"GyreSurface","GyreUndertow"})
        {
            var clip=clips[name][0];
            var loop=SoundLoop.MakeSeamless(clip.Samples,clip.SampleRate,.25f);
            t.Check(loop.Length>clip.SampleRate*9 && loop.Length<clip.Samples.Length &&
                loop[0]==clip.Samples[loop.Length] && loop[^1]==clip.Samples[loop.Length-1],"接缝保留连续相邻采样 "+name);
        }
        var naval=new NavalRules();
        void Edit(string text)=>naval.Apply(UnitRules.ParseSections("[GyreAudio]\n"+text));
        Edit("Master=.475\nMaxShots=99\nTouchSmall=-5");
        Edit("Master=NaN\nContact=0\nFadeSeconds=999\nRepeatSeconds=-1\nMaxShots=1.5");
        t.Check(naval.Audio is {Master:.475f,MaxShots:10,TouchSmall:0,Contact:.01f,FadeSeconds:2,RepeatSeconds:0},
            "分层读取音量、非数值回退与范围钳制");
        var onDisk=UnitRules.ParseSections(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"rules","rulesmd.beta.ini")));
        t.Check(GyreAudioRules.Settings.All(s=>onDisk[GyreAudioRules.Section].ContainsKey(s.Name)),
            "Beta 文件包含全部漩涡音效控制项");

        Edit("WreckBlend=.19");
        t.Check(GyreAudio.WreckLevel(true,FloodCue.Strain,naval.Audio)==.19f &&
            GyreAudio.WreckLevel(true,FloodCue.Flood,naval.Audio)==.19f &&
            GyreAudio.WreckLevel(false,FloodCue.Flood,naval.Audio)==1 &&
            GyreAudio.WreckLevel(true,FloodCue.Air,naval.Audio)==1 &&
            GyreAudio.WreckLevel(true,FloodCue.Keel,naval.Audio)==1,"卷沉混合不动普通沉船、排气或触底");
        var listener=new Listener();
        var group=new LocalSoundGroup();
        group.Begin(listener,dt,1,.2f,2,1);
        for(int i=0;i<100;i++)group.Once(listener,"same",.3f,default);
        group.Once(listener,"second",.4f,default);
        group.Once(listener,"third",.4f,default);
        group.Once(listener,"plunge",.5f,default,priority:2);
        t.Check(group.Count==2 && listener.Live.Count==2 && listener.Starts("same")==1 &&
            listener.Starts("third")==0 && listener.Starts("plunge")==1 && listener.Live.Values.All(s=>s.name!="same"),
            "密集编队同音隔离、并发上限与卷入优先级");
        group.Begin(listener,1.1f,.5f,.2f,1,1);
        t.Check(listener.Live.Count==1 && listener.Live.Values.Single() is {name:"plunge",level:.25f},
            "并发上限和总音量即时改变");
        group.Clear(listener);

        var world=fixture();
        var sea=world.Sea!;
        var audio=new GyreAudio();
        naval=new NavalRules();
        listener=new Listener{Level=0};
        void Frame()=>audio.Step(listener,sea,naval,dt);
        Frame();listener.Level=1;Frame();
        t.Check(listener.Starts("GyreOpen")==0 && listener.Live.Count==2,"视野外形成，入镜只恢复两层循环");
        for(int i=0;i<300;i++)Frame();
        long before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<2048;i++)Frame();
        long allocated=GC.GetAllocatedBytesForCurrentThread()-before;
        t.Check(allocated==0,"持续水声 2048 次更新不分配托管内存，实际 "+allocated+" 字节");
        t.Check(listener.Heard.Count==2 && listener.Live.Values.All(s=>s.loop),"持续水流只更新音量");
        Edit("Master=.5\nSurface=.2\nUndertow=.4");
        listener.Level=.5f;Frame();
        t.Check(listener.Live.Values.Single(s=>s.name=="GyreSurface").level==.05f &&
            listener.Live.Values.Single(s=>s.name=="GyreUndertow").level==.1f,"镜头、涡强和层级音量相乘");
        listener.Level=0;Frame();
        t.Check(listener.Live.Count==0,"离开视野后释放声道");
        listener.Level=1;Frame();audio.Silence(listener);
        t.Check(listener.Live.Count==0,"暂停清理全部水声");
        Frame();
        t.Check(listener.Starts("GyreOpen")==0 && listener.Live.Count==2,"恢复不重播形成声");
        Edit("Enabled=no");Frame();
        t.Check(listener.Live.Count==0 && sea.Gyre!=null,"禁用音效不关闭涡眼");
        audio.Silence(listener,true);Edit("Enabled=yes\nMaxShots=0");Frame();
        t.Check(listener.Live.Count==2 && listener.Starts("GyreOpen")==0,"短音上限零保留旋流");
        audio.Silence(listener,true);
        listener=new Listener();
        naval=new NavalRules();
        naval.Apply(UnitRules.ParseSections("[GyreSpawn]\nSeed=71935\nLifeMin=24\nLifeMax=24\nGapMin=2\nGapMax=2\n"+
            "[GyreDrift]\nChance=100\nHoldMin=2\nHoldMax=2"));
        FrontierMap.PrepareViews(world,config);
        FrontierMap.StartGyres(world,config,cells,naval);
        float max=0;
        bool silentGap=false;
        for(int i=0;i<27*30;i++)
        {
            world.Update(dt);Frame();listener.Finish();
            if(sea.Gyre==null && listener.Live.Count==0)silentGap=true;
            foreach(var s in listener.Live.Values)if(s.name=="GyreSurface")max=Math.Max(max,s.level);
        }
        t.Check(listener.Starts("GyreOpen")==2 && listener.Starts("GyreClose")==1 && silentGap,
            "随机刷新、消退各触发一次，换点间无循环残留");
        t.Check(listener.Starts("GyreSurge")>0 && listener.Starts("GyreSettle")>0 &&
            max>naval.Audio.Surface*naval.Audio.Master,"起漂、停留和随速增响");
        t.Check(listener.Heard.All(clips.ContainsKey),"实际触发的水流事件全部有素材");
        audio.Silence(listener,true);

        void Hull(string type,string size,string? lost,bool escape=false,bool hidden=false)
        {
            world=fixture();sea=world.Sea!;naval=sea.Gyre!.Rules;
            var center=sea.Gyre.Center;
            listener=new Listener{Level=hidden ? 0 : 1};
            var u=world.Spawn(type,Scenario.PlayerOwner,center.X+(escape?1:4),center.Y,2);
            for(int i=0;i<540;i++)
            {
                if(escape && i==45)world.OrderMove(u,center.X+11,center.Y-9);
                world.Update(dt);Frame();
                if(u.GyreStrength>0)audio.Observe(listener,u,naval.Audio);
                if(u.IsDead)
                {
                    bool heard=audio.Lost(listener,u,naval.Audio);
                    t.Check(heard==(!hidden && lost!=null),"只在确实播放卷入声时压低旧声 "+type);
                    break;
                }
                listener.Finish();
            }
            if(hidden)
            {
                listener.Level=1;Frame();
                t.Check(listener.Heard.All(name=>name is "GyreSurface" or "GyreUndertow"),"不可见舰船受压、损失不回放");
            }
            else if(escape)
                t.Check(!u.IsDead && listener.Starts("GyreRelease")==1 && audio.Contacts==0,"脱困只触发一次并释放状态");
            else
            {
                t.Check(listener.Starts("GyreTouch"+size)==1 && listener.Starts("GyreStrain"+size)>0 &&
                    (lost==null ? !u.IsDead && listener.Starts("GyreStrainLarge")>1 &&
                        !listener.Heard.Any(c=>c.Contains("Swallow")) : u.LostInGyre && listener.Starts(lost)==1),
                    "漩涡受流、内圈与损失分级 "+type);
                t.Check(listener.Heard.All(clips.ContainsKey),"船级事件绑定完整 "+type);
            }
            audio.Silence(listener,true);
        }
        Hull("hyd","Small","GyreSwallow");
        Hull("dest","Medium","GyreSwallow2");
        Hull("dred","Large",null);
        Hull("dest","Medium",null,escape:true);
        Hull("hyd","Small","GyreSwallow",hidden:true);
        var pressure=new GyrePressure();
        t.Check(pressure.Pulse(true,dt,0) && !pressure.Pulse(true,100,0) && !pressure.Pulse(false,10,0),
            "内圈重复秒数为零时只响一次");
        Console.WriteLine($"Gyre audio: {all.Length} clips / {clips.Count} events, {all.Sum(s=>s.Samples.Length)*2} bytes PCM, peak surface={max:F3}");
    }
}
#endif
