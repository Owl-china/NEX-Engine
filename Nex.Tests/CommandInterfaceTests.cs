#if NEX_BETA
using System;
using System.Numerics;
using Nex.App;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static class CommandInterfaceTests
{
    internal static void Run(TestRunner t)
    {
        var profile=new ConsoleProfile("[Orbit]\nLongitude=75\nLatitude=15\nDrift=2\n[Motion]\nHover=300\nTransfer=240\nStartInRelief=yes");
        t.Check(profile.StartInRelief && profile.Hover==.3f,"读取菜单偏好和时序");
        t.Check(new ConsoleProfile("[Orbit]\nLatitude=999\nDrift=NaN").Latitude==75,"非法参数钳制");
        t.Check(new ConsoleProfile("[Orbit]\nDrift=NaN").Drift==1.65f,"非法旋转速度回退");
        var cam=new OrbitCamera(profile);
        var no=new InputState();
        cam.Update(new OpsCanvas(no,1440,810),no,1,true,false,1,true);
        t.EqualFloat(77,cam.Longitude,"INI 改变实际旋转角度");
        t.EqualFloat(2,OrbitCamera.Wrap(-358),"日期变更线取短弧");
        foreach(var (lon,lat) in new[]{(120f,47f),(-170f,-35f),(0f,0f)})
        {
            var v=Vector3.TransformNormal(CommandGlobe.Geo(lon,lat),CommandGlobe.Basis(lon,lat));
            t.Check(Vector3.Distance(v,Vector3.UnitZ)<.0001f,"地面坐标与卫星视角投影一致");
        }
        var keys=new OpsKeys();
        foreach(var (w,h) in new[]{(1440,810),(1280,1024),(1024,768),(2560,1080),(1920,1080)})
        {
            var desk=new OrbitalConsole(profile);
            var g=new OpsCanvas(no,w,h);
            for(int i=0;i<3;i++)
            {
                var box=desk.Card(g,i);
                var input=new InputState();
                input.RecordButton(BattleButton.LeftDown,(int)(box.Mid*g.S),(int)((box.Y+box.H*.5f)*g.S));
                var click=new OpsCanvas(input,w,h);
                t.Equal(i,desk.Hit(click),"不同宽高比的指令命中 "+i);
                t.Equal(i,desk.Update(click,input,keys,.01f,false),"精简动效即时响应 "+i);
                t.Check(desk.Card(g,0).Y+desk.Card(g,0).H<desk.Card(g,1).Y &&
                    desk.Card(g,1).Y+desk.Card(g,1).H<desk.Card(g,2).Y,"展开时不重叠");
                t.Check(desk.Card(g,2).Y+desk.Card(g,2).H<=g.H-95,"底部留白");
            }
        }
        var main=new OrbitalConsole(profile);
        var tap=new InputState();
        tap.RecordButton(BattleButton.LeftDown,990,192);
        t.Equal(-1,main.Update(new(tap,1440,810),tap,keys,.01f,true),"先转场");
        t.Equal(-1,main.Update(new(no,1440,810),no,keys,.06f,true),"转场中不重复选择");
        t.Equal(0,main.Update(new(no,1440,810),no,keys,.06f,true),"转场后一次性提交");
        t.Equal(-1,main.Update(new(no,1440,810),no,keys,.06f,true),"不穿透");
        var orbit=new OrbitalConsole(profile);
        tap=new InputState();
        tap.RecordButton(BattleButton.LeftDown,380,380);
        orbit.Update(new(tap,1440,810),tap,keys,.1f,true);
        t.Check(orbit.Expanded,"点地球展开");
        orbit.Reset();
        t.Check(!orbit.Expanded,"返回还原");
        var lunarClick=new InputState();
        lunarClick.RecordButton(BattleButton.LeftDown,651,196);
        var lunarCanvas=new OpsCanvas(lunarClick,1440,810);
        t.Equal(OrbitalConsole.Moon,orbit.Hit(lunarCanvas),"月球单独命中");
        orbit.Update(lunarCanvas,lunarClick,keys,.1f,false);
        t.Check(orbit.Expanded&&orbit.Lunar,"月面可单独展开");
        orbit.Reset();
        t.Check(!orbit.Lunar&&!orbit.Expanded,"退出月球恢复双星视角");
        t.EqualFloat(-4,new ConsoleProfile("[Orbit]\nCloudDrift=-5").CloudDrift,"云层相对速度限制");
        t.EqualFloat(.87f,new ConsoleProfile("").CloudOpacity,"实测云图基础透明度");
        t.Check(CampaignOrbit.Site.Read("越界,181,0")==null && CampaignOrbit.Site.Read("异常,0,NaN")==null,"无效战区不会错配");
        var map=new MapEntry("demo",true,1,default,Array.Empty<byte>());
        var back=new MapEntry("demo",true,2,default,Array.Empty<byte>());
        var moon=new MapEntry("demo",true,3,default,Array.Empty<byte>());
        var catalog=new ConsoleProfile("[Orbit]\nLongitude=0\nLatitude=0\n[CampaignSites]\ndemo.1=正面,0,0\ndemo.2=背面,180,0\ndemo.3=月面,Moon");
        var layer=new CampaignOrbit([map,back,moon],catalog);
        var pointer=new InputState();
        pointer.RecordButton(BattleButton.LeftDown,703,405);
        var canvas=new OpsCanvas(pointer,1440,810);
        t.Equal(1,layer.Pick(canvas,[1,0,2]),"列表过滤后按实际索引选取正面战区");
        t.Check(layer.Marker(canvas,1)==null,"球背不能选取");
        layer.Focus(1);layer.Update(canvas,pointer,.2f,false,false);
        t.Equal(0,layer.Pick(canvas,[1,0,2]),"列表选择后转向目标");
        t.Check(layer.Marker(canvas,0)==null && layer.Marker(canvas,2)!=null,"背面裁切不影响月面入口");
        var moonPointer=new InputState();
        moonPointer.RecordButton(BattleButton.LeftDown,437,170);
        var moonCanvas=new OpsCanvas(moonPointer,1440,810);
        t.Equal(1,layer.Pick(moonCanvas,[0,2]),"月球点击关联月面任务");
        t.Equal(-1,layer.Pick(moonCanvas,[0]),"筛选后隐藏的月面任务不能点选");
        var available=ConsoleProfile.Active.CampaignSites;
        for(int i=1;i<=14;i++)t.Check(CampaignOrbit.Site.Read(available?.ReadString("mapsmd03.mix."+i))!=null,"战区编号 "+i);
    }
}
#endif
