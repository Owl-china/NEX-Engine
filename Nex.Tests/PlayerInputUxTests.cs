#if NEX_BETA
using System;
using System.IO;
using System.Linq;
using Nex.App;
using Nex.Core;
using Nex.Engine;

namespace Nex.Tests;

internal static class PlayerInputUxTests
{
    internal static void Run(TestRunner t)
    {
        string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"rules",name));
        string original=Read("keyboardmd.ini"), extra=Read("KeyCommands.ini");
        var keys=new KeyBindings(original,extra);
        var raw=new AvionicsRules();
        var av=keys.Avionics(raw);
        foreach(var (code,action) in new (int,string)[] {
            ('G',"GuardObject"),('X',"ScatterObject"),('Z',"PlanningMode"),('H',"CenterBase"),
            ('P',"CombatantSelect"),('M',"PreviousObject"),(112,"View1"),('C',"AllToCheer") })
            t.Check(keys.Resolve(code)?.Id==action,"保留普通命令 "+action);
        t.Check(av.KeyMark==256+'G' && av.KeyQueue==256+'X' && av.KeyStorm==256+'Z' &&
            av.KeyHide==256+'H' && av.KeyPause==256+'P' && av.KeyMenu==256+112,
            "普通键与航电指令不抢键");
        t.Check(keys.Items.Where(e=>e.Id.StartsWith("NexAv",StringComparison.Ordinal)).All(e=>
            keys[e.Id]!=0 && keys.Resolve(keys[e.Id])==e),"每个航电动作均有唯一可用键");
        t.Check(keys["NexFootprint"]==0 && keys.Resolve(768+'1')?.Id=="TeamClear_1" &&
            keys.Resolve(768+'0')?.Number==10,"调试默认未绑定，清队有独立命令");
        t.Check(keys.CanStoreTeam(2) && !keys.CanStoreTeam(0),"空选和选建筑时不得覆盖编组");
        foreach(int code in new[]{2085,2087})
            t.Check(!keys.BlocksPan(code,false) && keys.BlocksPan(code,true),"方向键与侧栏焦点 "+code);
        foreach(int dx in new[]{5,6,8,10})
            t.Check(InputState.IsBoxDrag(dx,1,keys.RecentOrderDragGuard)==(dx>=6),"刚下令后的框选阈值 "+dx);
        var changed=new KeyBindings(original,extra.Replace("RecentOrderDragGuard=no","RecentOrderDragGuard=yes")
            .Replace("PageAtSidebar=yes","PageAtSidebar=no").Replace("ProtectEmptyTeam=yes","ProtectEmptyTeam=no"),
            raw with{KeyStorm=0});
        t.Check(changed.CanStoreTeam(0) && !InputState.IsBoxDrag(8,1,changed.RecentOrderDragGuard) &&
            changed.BlocksPan(2085,false) && changed.Avionics(raw).KeyStorm==0,"INI 覆盖及旧手感可恢复");
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".ini");
        try
        {
            File.WriteAllText(path,"[Hotkey]\nStopObject="+(256+'G')+"\n");
            var personal=KeyBindings.Load(path);
            t.Check(personal.Resolve(256+'G')?.Id=="StopObject" && personal.Avionics(raw).KeyMark==0 &&
                personal["GuardObject"]=='G',"旧个人存档优先保留已用键");
            var draft=personal.Copy();
            draft["NexAvMark"]='G';
            t.Check(!personal.Save(draft,path),"航电与普通指令冲突时必须先解决");
            draft["NexAvMark"]=256+'Q';
            t.Check(personal.Save(draft,path) && personal.Avionics(raw).KeyMark==256+'Q' &&
                KeyBindings.Load(path).Avionics(raw).KeyMark==256+'Q',"改键立即刷新并可重新载入");
        }
        finally {if(File.Exists(path))File.Delete(path);}
        t.Check(PointerRules.Route(false,true,true,false)==RouteIntent.AttackMove &&
            PointerRules.Route(false,true,false,true)==RouteIntent.Escort &&
            PointerRules.Route(true,true,true,true)==RouteIntent.Plan &&
            PointerRules.Route(false,false,false,true)==RouteIntent.ForceMove &&
            PointerRules.Route(false,true,false,false)==RouteIntent.None,"预览和下令共用修饰键优先级");
        var tank=new Unit(1,"gtnk",0,3,4,2,300);
        var friend=new Unit(2,"gi",0,4,5,2,100);
        var foe=new Unit(3,"gi",1,4,5,2,100);
        Unit[] team={tank};
        t.Check(PointerRules.CanEscort(team,friend,0) && !PointerRules.CanEscort(team,foe,0) &&
            !PointerRules.CanEscort(team,tank,0) && !PointerRules.CanEscort(team,null,0),"护卫只接受其他己方单位");
        var plane=new Unit(4,"orca",0,6,6,4,150);
        plane.ConfigureAircraft(3,1,2);
        plane.TakeOff();
        for(int i=0;i<40;i++)plane.Update(.05f);
        tank.TakeDamage(50);
        Ra2Game.SelectionReadout a=default,b=default;
        a.Include(tank);a.Include(plane);
        b.Include(plane);b.Include(tank);
        t.Check(a==b && a.Returning==1 && a.Injured==1 && a.Ground==1 && a.Air==2,
            "混编返航、伤员和两类弹药均与选择顺序无关");
    }
}
#endif
