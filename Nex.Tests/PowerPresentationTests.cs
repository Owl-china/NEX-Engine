#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Nex.Core;
using Nex.Engine;
using Nex.App;

namespace Nex.Tests;

internal static class PowerPresentationTests
{
    public static void Quality(TestRunner t)
    {
        var custom=new RuleRow(new Dictionary<string,string>{
            ["Style"]="b",["IntensityA"]="59%",["IntensityB"]="1.58",
            ["CloudLift"]="215",["TransferSeconds"]="2.3",["HistoryLimit"]="1",
            ["PlumeScale"]="500",["Refraction"]="no",["SwitchChord"]="0"
        });
        var settings=new PowerSettings(custom);
        t.Check(settings.StartB && settings.StrengthA==.59f && settings.StrengthB==1.58f &&
            settings.Lift==215 && settings.ShiftSeconds==2.3f && settings.Chord==0 &&
            settings.PlumeScale==2 && !settings.Refract && settings.Limit==16,
            "超武外观读取本地 INI，异常值钳位");
        var noise=PowerView.Noise();
        t.Check(noise.Length==256*256*4 && noise.AsSpan().SequenceEqual(PowerView.Noise()) &&
            noise[1]==noise[(17*256+37)*4],"超武体积噪声可复现，不依赖外部贴图");
        t.Check(PowerTrial.Order(new RuleRow(new Dictionary<string,string>{{"Sequence","Iron,Storm,Storm,Nuke"}}))
            .SequenceEqual(new[]{"Storm","Chrono","Nuke","Iron"}),"重复的播放列表回退完整四组");
        var p=new FirePoint(4,5,120);
        int last=0;
        for(int i=1;i<=5;i++)
        {
            var q=GraphicsQuality.Resolve((QualityLevel)i,0,1920,1080);
            var w=new GameWorld(32,32);
            using var normal=new PowerView(w,settings,q,true);
            using var disabled=new PowerView(w,new PowerSettings(new RuleRow(
                new Dictionary<string,string>{{"Enabled","no"}})),q,true);
            using var fallback=new PowerView(w,settings,q,false);
            int count=q.PowerBranches(9);
            t.Check(normal.Enabled && normal.B && !disabled.Enabled && !fallback.Enabled &&
                q.PowerRefraction==(i>=4) && q.PowerDetail==i-1 && count>=last && (count==0)==(i==1),
                "超武缺着色器或主动关闭保留原效果，分档只调额外光效 "+i);
            last=count;
            Vector2 Center(float x,float y,float z)=>Ra2Game.ProjectWeaponPoint(p,x,y,21,z);
            Vector2 a=Center(640,480,1.5f), b=Center(941,234,1.5f);
            _=Center(-1234,521,3);
            normal.B=false;
            t.Check(b-a==new Vector2(301,-246) && a==Center(640,480,1.5f) &&
                normal.Strength==settings.StrengthA && normal.Events.Count==0,
                "平移、缩放、切版和折返不移动超武地面锚点 "+i);
        }
        t.Check(PowerCurves.At([0f,.5f,1f],-.1f)==0 && PowerCurves.At([1f,3f],.75f)==2.5f &&
            PowerCurves.At([0f,.5f,1f],1.2f)==1f,"时序包络端点与插值");
    }

    public static void World(TestRunner t,BattleRules rules)
    {
        var options=new PowerSettings(rules.Row("SuperPowerFX"));
        var q=GraphicsQuality.Resolve(QualityLevel.Ultra,0,1920,1080);
        for(int i=0;i<4;i++)
        {
            var w=new GameWorld(64,64);
            var stage=new PowerTrial(w,rules,i);
            string name=stage.Name;
            var events=new List<PowerSignal>();
            w.PowerPresented+=events.Add;
            using var a=new PowerView(w,options,q,true,false);
            using var b=new PowerView(w,options,GraphicsQuality.Resolve(QualityLevel.VeryLow,0,1280,720),true,true);
            using var silent=new PowerView(w,options,q,false);
            int maxCoats=0,pairs=0;
            bool equivalent=true, charged=false,visible=false,dupe=false,missile=false,noDamage=true;
            var initial=stage.Team.Select(u=>u.Hp).ToArray();
            for(int frame=1;frame<=MathF.Round(stage.Length*60);frame++)
            {
                bool first=!stage.Fired;
                stage.BeforeStep(frame*BattleClock.Step);
                if(first && stage.Fired)
                {
                    charged=!stage.Source.IsSuperWeaponReady;
                    dupe=w.FireSuperWeapon(stage.Source,stage.Target.X,stage.Target.Y);
                    visible=w.Fog.IsVisible(stage.Target.X,stage.Target.Y);
                }
                w.Update(BattleClock.Step);
                missile|=w.MissileFlights.Count!=0;
                a.Advance();b.Advance();
                if(frame%23==0){a.B=!a.B;b.B=!b.B;}
                equivalent &= a.Events.SequenceEqual(b.Events) && a.Protected.Count==b.Protected.Count &&
                    a.Protected.All(pair=>b.Protected.TryGetValue(pair.Key,out var c) && c==pair.Value);
                maxCoats=Math.Max(maxCoats,a.Protected.Count);
                pairs=Math.Max(pairs,a.Events.Count(e=>e.Beat==PowerBeat.Transfer));
                for(int j=0;j<stage.Team.Count;j++)
                    if(stage.Team[j].IsInvulnerable && stage.Team[j].Hp<initial[j])noDamage=false;
            }
            int Count(PowerBeat beat)=>events.Count(x=>x.Beat==beat);
            t.Check(stage.Fired && !stage.Rejected && charged && !dupe && Count(PowerBeat.Discharge)==1,
                name+" 真实发射只扣一次充能，未就绪不触发表现");
            t.Check(visible,name+" 试玩基地卫星提供真实视野");
            t.Check(equivalent && silent.Events.Count==0 && silent.Protected.Count==0,
                name+" 最低与最高画质、运行中切换两版共用一次事件和时钟");
            switch(stage.Number)
            {
                case 0:
                    t.Check(w.WeatherStrikeVersion>0 && stage.Skipped>0 && Count(PowerBeat.Detonation)==0,
                        "天气控制器发起真实风暴和落雷");
                    break;
                case 1:
                    t.Check(stage.Team.Count==4 && pairs==4 && Count(PowerBeat.Transfer)==4 &&
                        events.Where(x=>x.Beat==PowerBeat.Transfer).All(x=>x.ToX>x.X+5 && x.ToY<x.Y-5),
                        "传送事件保留四辆车各自的起点与实际落点");
                    break;
                case 2:
                    t.Check(missile && Count(PowerBeat.Detonation)==1 &&
                        events.Single(e=>e.Beat==PowerBeat.Detonation).Time>=stage.Fire+GameWorld.NukeTravelTime-.06f,
                        "发射后升空、返回、单次命中再启动蘑菇云");
                    break;
                case 3:
                    t.Check(Count(PowerBeat.Curtain)==1 && maxCoats==4 && Count(PowerBeat.Blocked)>0 &&
                        noDamage && a.Protected.Count==0 && stage.Team.All(u=>!u.IsInvulnerable),
                        "铁幕四辆车跟随，实弹触发反馈，不扣血且按时解除");
                    break;
            }
            a.Dispose();
            t.Check(a.Events.Count==0 && a.Protected.Count==0,name+" 离场清除全部呈现状态");
        }
    }
}
#endif
