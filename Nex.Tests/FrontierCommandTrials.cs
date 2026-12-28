#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using Nex.Core;
namespace Nex.Tests;

internal static partial class FrontierAiTrials
{
    private static int CommandTrial(GameWorld w,SkirmishAi ai,(int X,int Y)[] home,int hz,int seconds,TestRunner t)
    {
        bool red=ai.Faction==Faction.Soviet;
        var d=ai.Doctrine;
        var (x,y)=home[1];var (a,b)=home[0];
        var roles=d.List("SquadPlans");
        Put(w,red?"nacnst":"gacnst",1,x-2,y-2);
        Put(w,red?"gacnst":"nacnst",0,a-2,b-2);
        Put(w,red?"power":"napowr",0,a+2,b-2);
        Put(w,red?"refinery":"narefn",0,a-4,b+2);
        SpawnFree(w,ProductCatalog.HarvesterType,0,a+5,b+5);
        for(int i=0;i<6;i++)SpawnFree(w,red?"gtnk":"htnk",0,a-i,b+7);
        string[] types=red?["htnk","htnk","htk","shk","cons","dron"]:["gtnk","mirage","fv","ggi","gi","gtnk"];
        for(int i=0;i<36;i++)SpawnFree(w,types[i%types.Length],1,x-7-i/6,y-5+(i%6)*2);
        var sample=w.Units.First(u=>u.Owner==1 && u.Type==types[0]);
        Console.WriteLine($"SPAWN type={sample.Type} hp={sample.MaxHp}");
        int tick=0,peak=0,formed=0;float first=-1;
        bool legal=true,exclusive=true,bounds=true;
        var events=new HashSet<string>();
        ai.Trace=(k,msg)=>{
            events.Add(k);
            if(k=="SquadForm" && !msg.Contains("role=Guard "))
            { formed++; if(first<0)first=(float)tick/hz; }
            if(k is "SquadForm" or "Learn" or "Strategy" or "Coordinate" or "SquadBack")
                Console.WriteLine($"t={(float)tick/hz:F2} p=1 AI.{k} {msg}");
        };
        for(tick=1;tick<=seconds*hz && w.Outcome==SkirmishOutcome.Ongoing;tick++)
        {
            w.Update(1f/hz);
            var index=new HashSet<int>();int n=0;
            foreach(var g in ai.Squads)
            {
                foreach(int id in g.Members)exclusive&=index.Add(id);
                if(g.Role=="Guard")continue;
                n++;
                legal&=roles.Contains(g.Role);
                bounds&=g.Members.Length<=d.Int("WaveMax");
            }
            peak=Math.Max(peak,n);
        }
        Console.WriteLine($"COMMAND first={first:F2} formed={formed} peak={peak} stance={ai.Stance}");
        t.Check(first>=d.Value("OpeningSeconds")-1f/hz,"遵守出击下限并实际组队");
        t.Check(peak>0 && peak<=d.Int("ConcurrentTeams"),"同时在场的出击队不超上限");
        t.Check(legal && bounds && exclusive,"编组合法、不超编、不重复占用单位");
        t.Check(events.Contains("Strategy")==d.Has("AdaptiveStrategy"),"动态战略与实际配置一致");
        t.Check(!events.Contains("Learn") || d.Has("LearnRoutes"),"学习开关生效");
        t.Check(!events.Contains("Coordinate") || d.Has("CombinedArms"),"协同开关生效");
        t.Check(!events.Contains("Capture") || d.Has("UseCapture"),"工程师开关生效");
        t.Check(!events.Contains("Infiltrate") || d.Has("UseInfiltration"),"渗透开关生效");
        t.Check(ai.Omniscient==d.Has("Omniscient"),"视野策略一致");
        return t.Report();
    }
}
#endif
