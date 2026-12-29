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
        foreach(string type in new[]{"gaweat","gacsph","namisl","nairon"})
        {
            var w=new GameWorld(64,64);
            Structure Place(string code,int x,int y)
            {
                var def=BuildingCatalog.Get(code);
                return w.PlaceStructure(code,Scenario.PlayerOwner,x,y,def.Width,def.Height,0)
                    ?? throw new InvalidOperationException($"无法放置测试建筑 {code}");
            }
            Place("nanrct",3,3);
            var source=Place(type,10,10);
            var cells=new[]{(X:23.5f,Y:23.5f),(X:25.5f,Y:23.5f),(X:23.5f,Y:25.5f),(X:25.5f,Y:25.5f)};
            var tanks=cells.Select(p=>w.Spawn("gtnk",Scenario.PlayerOwner,p.X,p.Y,1)).ToArray();
            var events=new List<PowerSignal>();
            w.PowerPresented+=events.Add;
            using var a=new PowerView(w,options,q,true,false);
            using var b=new PowerView(w,options,GraphicsQuality.Resolve(QualityLevel.VeryLow,0,1280,720),true,true);
            using var silent=new PowerView(w,options,q,false);
            source.AdvanceSuperWeapon(1);
            bool fired=type=="gacsph"?w.FireChronoFrom(source,24,24,41,41):w.FireSuperWeapon(source,24.5f,24.5f);
            bool charged=!source.IsSuperWeaponReady;
            bool dupe=type=="gacsph"?w.FireChronoFrom(source,41,41,24,24):w.FireSuperWeapon(source,24.5f,24.5f);
            if(type=="nairon")w.Spawn("htnk",Scenario.EnemyOwner,28.5f,23.5f,1).Attack(tanks[1]);

            int maxCoats=0,pairs=0;
            bool equivalent=true,missile=false,noDamage=true;
            float seconds=type switch {
                "gaweat"=>20f,"namisl"=>GameWorld.NukeTravelTime+.25f,"nairon"=>51f,_=>1f};
            for(int frame=1;frame<=MathF.Ceiling(seconds/BattleClock.Step);frame++)
            {
                w.Update(BattleClock.Step);
                missile|=w.MissileFlights.Count!=0;
                a.Advance();b.Advance();
                if(frame%23==0){a.B=!a.B;b.B=!b.B;}
                equivalent &= a.Events.SequenceEqual(b.Events) && a.Protected.Count==b.Protected.Count &&
                    a.Protected.All(pair=>b.Protected.TryGetValue(pair.Key,out var c) && c==pair.Value);
                maxCoats=Math.Max(maxCoats,a.Protected.Count);
                pairs=Math.Max(pairs,a.Events.Count(e=>e.Beat==PowerBeat.Transfer));
                foreach(var tank in tanks)
                    if(tank.IsInvulnerable && tank.Hp<tank.MaxHp)noDamage=false;
            }
            int Count(PowerBeat beat)=>events.Count(x=>x.Beat==beat);
            t.Check(fired && charged && !dupe && Count(PowerBeat.Discharge)==1,
                type+" 真实发射只扣一次充能，未就绪不触发表现");
            t.Check(equivalent && silent.Events.Count==0 && silent.Protected.Count==0,
                type+" 最低与最高画质、运行中切换两版共用一次事件和时钟");
            switch(type)
            {
                case "gaweat":
                    t.Check(w.WeatherStrikeVersion>0 && Count(PowerBeat.Detonation)==0,
                        "天气控制器发起真实风暴和落雷");
                    break;
                case "gacsph":
                    t.Check(pairs==cells.Length && Count(PowerBeat.Transfer)==cells.Length &&
                        cells.All(p=>events.Any(e=>e.Beat==PowerBeat.Transfer && e.X==p.X && e.Y==p.Y &&
                            e.ToX==p.X+17 && e.ToY==p.Y+17)),
                        "传送事件保留四辆车各自的起点与实际落点");
                    break;
                case "namisl":
                    t.Check(missile && Count(PowerBeat.Detonation)==1 &&
                        events.Single(e=>e.Beat==PowerBeat.Detonation).Time>=GameWorld.NukeTravelTime-.06f,
                        "发射后升空、返回、单次命中再启动蘑菇云");
                    break;
                case "nairon":
                    t.Check(Count(PowerBeat.Curtain)==1 && maxCoats==tanks.Length && Count(PowerBeat.Blocked)>0 &&
                        noDamage && a.Protected.Count==0 && tanks.All(u=>!u.IsInvulnerable),
                        "铁幕四辆车跟随，实弹触发反馈，不扣血且按时解除");
                    break;
            }
            a.Dispose();
            t.Check(a.Events.Count==0 && a.Protected.Count==0,type+" 离场清除全部呈现状态");
        }
    }
}
#endif
