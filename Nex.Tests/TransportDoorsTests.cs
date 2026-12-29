#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;

namespace Nex.Tests;

internal static class TransportDoorsTests
{
    internal static void Run(TestRunner t)
    {
        var w=new GameWorld(32,32);
        var h=w.Spawn("fv",0,14.5f,14.5f,2);
        h.SetBodyAngle(MathF.PI/2);
        var p=w.Spawn("gi",0,14.75f,13.25f,2);
        w.OrderLoad([p],h);
        w.Update(.05f);
        t.Check(p.IsLoaded && h.LoadFlash>0 && p.ShowingEntry,"IFV 转向后从车尾进舱，载具闪白");
        var first=p.RenderPosition(1);
        w.Update(.05f);
        var step=p.RenderPosition(1);
        var distance=Vector2.Distance(new(first.X,first.Y),new(step.X,step.Y));
        t.Check(p.WalkingDoor && distance>0 && distance<=p.Speed*.05f+.001f,"进舱最后一段按步速走向门口");
        for(int i=0;i<60&&p.ShowingEntry;i++)w.Update(.05f);
        t.Check(h.LoadFlash==0 && !p.ShowingEntry,"入舱后结束闪白并隐藏乘员");
        w.OrderUnloadAll(h);
        for(int i=0;i<30 && p.IsLoaded;i++)w.Update(.05f);
        t.Check(!p.IsLoaded && p.Y<h.Y && p.RenderPosition(1).Y>p.Y,"IFV 乘员由车尾向外下车");
        var startExit=p.RenderPosition(1);
        w.Update(.05f);
        var nextExit=p.RenderPosition(1);
        t.Check(p.WalkingDoor && Vector2.Distance(new(startExit.X,startExit.Y),new(nextExit.X,nextExit.Y))<=p.Speed*.05f+.001f,
            "下车从舱口步行至合法位置");
        var heli=w.Spawn("shad",0,9.5f,9.5f,2);
        heli.SetBodyAngle(0);
        var left=TransportDoor.For(heli,new(9,8));
        var right=TransportDoor.For(heli,new(9,11));
        t.Check(left.Port.Y<heli.Y && right.Port.Y>heli.Y && left.Normal==-right.Normal,"夜莺按乘客来向选择左右门");
        var tank=w.Spawn("fv",0,21.5f,21.5f,2);
        tank.SetBodyAngle(0);
        var gi=w.Spawn("gi",0,23.25f,21.25f,2);
        w.OrderLoad([gi],tank);
        w.Update(.05f);
        t.Check(!gi.IsLoaded && tank.LoadFlash==0 && gi.GoalX<tank.X,"车头的乘客先绕行，未进舱不闪");
        for(int i=0;i<200 && !gi.IsLoaded;i++)w.Update(.05f);
        t.Check(gi.IsLoaded,"从车头绕到车尾可以完成登车");

        var dock=new GameWorld(24,24);
        dock.FillTerrain(10,0,14,24,TerrainType.Water);
        var boat=dock.Spawn("lcrf",0,11.5f,10.5f,2);
        boat.SetBodyAngle(MathF.PI);
        var rider=dock.Spawn("gtnk",0,9.5f,10.5f,2);
        dock.OrderLoad([rider],boat);
        dock.Update(.05f);
        t.Check(!rider.IsLoaded && boat.LoadFlash==0,"艇尾朝外海时先对准岸边");
        for(int i=0;i<100 && !rider.IsLoaded;i++)dock.Update(.05f);
        t.Check(rider.IsLoaded && MathF.Cos(boat.BodyAngle)>.89f && boat.X==11.5f,"原地转向后从艇尾登船");
        for(int i=0;i<10;i++)dock.Update(.05f);
        boat.SetBodyAngle(MathF.PI);
        dock.OrderUnloadAll(boat);
        for(int i=0;i<110 && rider.IsLoaded;i++)dock.Update(.05f);
        var port=TransportDoor.For(boat,new(rider.X,rider.Y)).Port;
        t.Check(!rider.IsLoaded && rider.X<10 && port.X<boat.X &&
            MathF.Abs(rider.RenderPosition(1).X-port.X)<.01f,"卸载先对岸，再从尾门开到合法陆地");

        var originalSpeed=TransportSettings.Active.WalkSpeedScale.ToString(System.Globalization.CultureInfo.InvariantCulture);
        try
        {
            UnitRules.LoadFromSections(new(){
                {ModelLayout.Section,new(){{"fv","B:-0.8,0,0/E:0,0.8,0"}}},
                {"TransportDoors",new(){{"WalkSpeedScale","0.5"}}}
            });
            var scene=new GameWorld(24,24);
            var bus=scene.Spawn("fv",0,12.5f,12.5f,2);
            var man=scene.Spawn("gi",0,10.75f,12.25f,1);
            bus.SetBodyAngle(0);
            scene.OrderLoad([man],bus);
            for(int i=0;i<150&&!man.IsLoaded;i++)scene.Update(.02f);
            t.Check(man.ShowingEntry,"自定义尾门开始走入");
            scene.OrderUnloadAll(bus);
            var start=man.RenderPosition(1);
            for(int i=0;i<20;i++)scene.Update(.02f);
            var now=man.RenderPosition(1);
            t.Check(Math.Abs(Vector2.Distance(new(start.X,start.Y),new(now.X,now.Y))-man.Speed*.2f)<.001f,
                "INI 步速倍率 0.5 时进舱 0.4 秒行走正常 0.2 秒的距离");
            t.Check(man.ShowingEntry,"立刻卸载仍要走完上车动作");
            for(int i=0;i<200&&man.IsLoaded;i++)scene.Update(.02f);
            var side=man.RenderPosition(1);
            t.EqualFloat(-.5f,man.RenderFootOffset(1),"下车第一帧抵消陆地载具门位的旧半格偏移");
            t.Check(!man.IsLoaded && man.WalkingDoor && MathF.Abs(side.Y-13.8f)<.01f &&
                MathF.Abs(side.X-13f)<.01f && man.Y>side.Y,"下车从独立侧门向外走");
            for(int i=0;i<150&&man.WalkingDoor;i++)scene.Update(.02f);
            t.Check(!man.WalkingDoor && man.RenderPosition(1)==(man.X,man.Y),"走到合法落点后不跳变");
            t.EqualFloat(0,man.RenderFootOffset(1),"下车结束后恢复步兵原脚点");
        }
        finally { UnitRules.LoadFromSections(new(){{"TransportDoors",new(){{"WalkSpeedScale",originalSpeed}}},{ModelLayout.Section,new()}}); }

        var sea=new GameWorld(24,24);
        var field=new WakeField();
        field.Begin(0,new WaterDepthMap(sea));
        field.Cushion(new(10,10),1,1,0);
        t.Check(field.ReleaseCushion(new(11,10),Vector2.UnitX,1,1,0)==0 && field.TileCount==0,"气垫船上陆不喷水");
        sea.FillTerrain(0,0,24,24,TerrainType.Water);
        var depth=new WaterDepthMap(sea);
        field.Begin(0,depth);
        field.Cushion(new(10,10),1,1,0);
        bool ring=true;
        for(int i=0;i<32;i++)
        {
            var (y,x)=MathF.SinCos(MathF.Tau*i/32);
            var sample=field.At(10+x,10+y);
            ring &= sample.Foam>.025f && sample.Height==0;
        }
        t.Check(ring,"气垫排水沿完整圆周分布");
        t.Check(field.At(10,10).Foam==0 && field.At(11,11).Foam<.01f &&
            field.At(9,9).Foam<.01f && field.At(9,11).Foam<.01f && field.At(11,9).Foam<.01f,
            "圆形排水中心与方形四角不积沫");
        t.Check(field.Tile(10,10)!.Sample(1,0).Foam==field.Tile(11,10)!.Sample(0,0).Foam,
            "圆形排水在相邻水格的公共顶点连续");
        field.ReleaseCushion(new(11,10),Vector2.UnitX,1,1,0);
        field.Begin(.5f,depth);
        t.Check(field.At(11.3f,10).Ripple>0,"裙边纹脱离船体后继续外扩");
        field.Begin(2,depth);
        t.Check(field.TileCount==0,"排水停止后短波消退");
    }
}
#endif
