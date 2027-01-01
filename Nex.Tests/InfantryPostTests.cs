#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Nex.App;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static partial class FrontierAiTrials
{
    internal static void RunInfantryPosts(TestRunner t)
    {
        string? root=Ra2AssetLibrary.FindGameDirectory();
        using var assets=root==null?null:Ra2AssetLibrary.Open(root);
        var cfg=new FrontierRules();
        Ra2Game.LoadRules(assets,rows=>cfg=cfg.Apply(rows));
        const int me=Scenario.PlayerOwner, enemy=Scenario.EnemyOwner;
        GameWorld World()=>assets==null?new GameWorld(FrontierMap.Width,FrontierMap.Width):Terrain(assets,root!,cfg);
        var w=World();
        var (cx,cy)=FindBase(w,67,126);
        float x=cx+.25f, y=cy+.25f;
        Unit Soldier(string type="gi")=>w.Spawn(type,me,x,y,2);
        static (int,int) Cell(Unit u)=>((int)MathF.Floor(2*u.X),(int)MathF.Floor(2*u.Y));
        static bool Separate(IEnumerable<Unit> list)
        {
            var used=new HashSet<(int,int)>();
            return list.All(u=>used.Add(Cell(u)));
        }
        const float dt=1f/30;
        var group=Enumerable.Range(0,24).Select(_=>Soldier()).ToArray();
        var victim=w.Spawn("engineer",enemy,x+2,y,1,100000);
        w.OrderAttack(group,victim);
        bool separate=true, onPost=true;
        var fired=new HashSet<Unit>();
        for(int i=0;i<300;i++)
        {
            if(i==10)w.OrderAttack(group,victim);
            if(i==75)victim.SetPosition(x+5,y+2);
            if(i==150)victim.SetPosition(x-4,y-2);
            w.Update(dt);
            separate &= Separate(group.Where(u=>u.State==UnitState.Attacking&&!u.IsChasing));
            foreach(var u in group.Where(u=>u.TimeSinceShot==0))
            {
                fired.Add(u);
                onPost &= !u.SeekingPost && !u.IsChasing;
            }
        }
        Console.WriteLine($"Frontier infantry: {fired.Count}/{group.Length} fired, {group.Count(u=>u.SeekingPost)} finding space");
        t.Check(separate && onPost,"集火、重发指令和目标转向时，所有射手独占小格，补位中不开火");
        t.Check(fired.Count==group.Length && victim.Hp<victim.MaxHp,"同位出生的 24 名步兵均能到达空位并射击");
        t.Check(group.All(u=>u.Target==victim&&!u.IsChasing)&&Separate(group),"连续追击后仍保留目标且各自站稳");

        w=World();
        var line=Enumerable.Range(0,16).Select(i=>Soldier(i%2==0?"gi":"ggi")).ToArray();
        foreach(var u in line)u.ToggleDeploy();
        bool distinct=true;
        for(int i=0;i<150;i++)
        {
            w.Update(dt);
            distinct &= Separate(line.Where(u=>u.IsDeployed||u.State==UnitState.Deploying));
        }
        t.Check(distinct && line.All(u=>u.IsDeployed),"美国大兵和重装大兵先分开再部署，全程独占小格");
        var fixedLine=line.Select(Cell).ToArray();
        var extra=Soldier();
        w.OrderAttackGround([extra],x+2,y);
        for(int i=0;i<90;i++)w.Update(dt);
        t.Check(fixedLine.SequenceEqual(line.Select(Cell)) && Separate(line.Append(extra)) && extra.TimeSinceShot<3,
            "强制攻击避开已部署步兵，固定火力点不被挤走");
        var cancel=Soldier();
        cancel.Deploy();
        t.Check(cancel.SeekingPost,"重叠时先寻找空位");
        cancel.Stop();
        var redirect=Soldier();
        redirect.Deploy();
        w.OrderMove(redirect,x-3,y-3);
        for(int i=0;i<120;i++)w.Update(dt);
        t.Check(!cancel.IsDeployed && !redirect.IsDeployed && !redirect.SeekingPost && redirect.X<x-2,
            "停止和移动改令取消待部署动作");
        string Read(string file)=>File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"rules",file+".beta.ini"));
        string original=Read("OriginalUnits")+"\n"+Read("OriginalBuildings");
        void Install(string s)
        {
            var data=OriginalUnits.Compose(original,Read("rulesmd")+"\n[NexCombat]\n"+s+"\n");
            data.Install();
            InfantryRules.LoadFromSections(data.Sections);
        }
        try
        {
            Install("InfantryPostSearch=1\nInfantryPostRetry=0.1");
            w=World();
            var anchor=Soldier();
            anchor.Deploy();
            var wait=Soldier();
            w.OrderAttackGround([wait],x+2,y);
            for(int i=0;i<45;i++)w.Update(dt);
            t.Check(wait.SeekingPost && wait.TimeSinceShot>100 && anchor.IsDeployed,"无空位时保留攻击命令且不开火");
            anchor.TakeDamage(100000);
            for(int i=0;i<60;i++)w.Update(dt);
            t.Check(!wait.SeekingPost && wait.TimeSinceShot<2,"占位者死亡后自动补位开火");
            Install("InfantryExclusivePosts=no");
            var legacy=Soldier();
            legacy.Deploy();
            t.Check(legacy.State==UnitState.Deploying,"关闭独占开关恢复原地部署");
        }
        finally{Ra2Game.LoadRules(assets);}
    }
}
#endif
