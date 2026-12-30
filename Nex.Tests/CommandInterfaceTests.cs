#if NEX_BETA
using System;
using System.Numerics;
using System.IO;
using System.Threading;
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
            var panel=new DeploymentLayout(g);
            t.Check(panel.Directory.W<=250&&panel.Preview.H>=180,"战役目录缩窄，地形预览增高");
            t.Check(panel.Directory.X+panel.Directory.W<panel.View.X &&
                panel.View.X+panel.View.W<panel.Brief.X,"两栏与球面互不遮挡");
            t.Check(panel.Radius>=300&&panel.Center.X-panel.MaxRadius>panel.View.X &&
                panel.Center.X+panel.MaxRadius<panel.Brief.X,"战役地球占比与最大缩放边界");
            t.Check(Vector2.Distance(panel.Center,panel.Moon)>panel.MaxRadius+DeploymentLayout.MoonRadius,
                "月面和最大缩放的地球互不重叠");
            t.Check(panel.Filter(4).X+panel.Filter(4).W<=panel.Directory.X+panel.Directory.W &&
                panel.Row(5).Y+panel.Row(5).H<panel.Page(true).Y,"目录筛选和末行不压翻页");
            t.Check(panel.Narrative.Y+panel.Narrative.H<panel.Faction(0).Y &&
                panel.Difficulty(3).X+panel.Difficulty(3).W<=panel.Deploy.X+panel.Deploy.W &&
                panel.Deploy.Y+panel.Deploy.H<panel.Brief.Y+panel.Brief.H,"简报正文、部署选项和确认键完整");
            foreach(var box in new[]{panel.Directory,panel.View,panel.Narrative})
            {
                var wheel=new InputState{MouseX=(int)(box.Mid*g.S),MouseY=(int)((box.Y+box.H/2)*g.S)};
                var pos=new OpsCanvas(wheel,w,h);
                t.Equal(box==panel.View,CampaignOrbit.Over(pos),"球面滚轮命中与实际边界一致");
            }
            t.Check(desk.Card(g,1).H==0,"右栏不再保留战役卡片");
            foreach(int i in new[]{0,2})
            {
                var box=desk.Card(g,i);
                var input=new InputState();
                input.RecordButton(BattleButton.LeftDown,(int)(box.Mid*g.S),(int)((box.Y+box.H*.5f)*g.S));
                var click=new OpsCanvas(input,w,h);
                t.Equal(i,desk.Hit(click),"不同宽高比的指令命中 "+i);
                t.Equal(i,desk.Update(click,input,keys,.01f,false),"精简动效即时响应 "+i);
                t.Check(desk.Card(g,0).Y+desk.Card(g,0).H<desk.Card(g,2).Y,"展开时不重叠");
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
        t.Equal(-1,orbit.Update(new(tap,1440,810),tap,keys,.1f,true),"点地球启动战役转场");
        t.Check(!orbit.Expanded&&orbit.CampaignPoint!=null,"单击地球记录区域");
        t.Equal(1,orbit.Update(new(no,1440,810),no,keys,.13f,true),"地球转场完成进入战役");
        t.Equal(1,orbit.Update(new(tap,1440,810),tap,keys,.02f,false),"精简模式单击地球直接进入战役");
        t.Check(CommandGlobe.Unproject(101,0,100,0,0)==null,"球外不可选");
        foreach(var (lon,lat) in new[]{(179f,33f),(-85f,12f),(11f,-62f)})
        {
            var expected=CommandGlobe.Geo(lon+18,lat+4);
            var p=Vector3.TransformNormal(expected,CommandGlobe.Basis(lon,lat));
            var point=CommandGlobe.Unproject(200*p.X,-200*p.Y,200,lon,lat);
            t.Check(point is {} actual&&Vector3.Distance(actual.Position,expected)<.0001f,"鼠标反算球面经纬度");
        }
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
        var screen=new DeploymentLayout(1440,810,true);
        pointer.RecordButton(BattleButton.LeftDown,(int)screen.Center.X,(int)screen.Center.Y);
        var canvas=new OpsCanvas(pointer,1440,810);
        t.Equal(1,layer.Pick(canvas,[1,0,2]),"列表过滤后按实际索引选取正面战区");
        t.Check(layer.Marker(canvas,1)==null,"球背不能选取");
        layer.Focus(1);layer.Update(canvas,pointer,.2f,false,false);
        t.Equal(0,layer.Pick(canvas,[1,0,2]),"列表选择后转向目标");
        t.Check(layer.Marker(canvas,0)==null && layer.Marker(canvas,2)!=null,"背面裁切不影响月面入口");
        var moonPointer=new InputState();
        moonPointer.RecordButton(BattleButton.LeftDown,(int)screen.Moon.X,(int)screen.Moon.Y);
        var moonCanvas=new OpsCanvas(moonPointer,1440,810);
        t.Equal(1,layer.Pick(moonCanvas,[0,2]),"月球点击关联月面任务");
        t.Equal(-1,layer.Pick(moonCanvas,[0]),"筛选后隐藏的月面任务不能点选");
        var menu=new MainMenuScene{LoadingMaps=true};
        var cancel=new InputState();
        cancel.RecordButton(BattleButton.LeftDown,720,455);
        t.Check(menu.Update(cancel,.016f,1440,810)==MenuAction.None&&!menu.LoadingMaps,"取消地图加载不能穿透到菜单");
        var directory=Path.Combine(AppContext.BaseDirectory,"Assets","Interface","Orbit");
        foreach(string name in new[]{"earth","moon","lights","clouds"})
        {
            bool surface=name is "moon" or "earth";
            string png=Path.Combine(directory,name+".png");
            t.Check(File.Exists(png),"轨道贴图保留兼容回退 "+name);
            var data=new Bc7Dds(File.ReadAllBytes(Path.ChangeExtension(png,".dds")));
            int width=surface?4096:2048;
            t.Check(data.Width==width&&data.Height==width/2&&data.Levels==(surface?13:12),
                "轨道材质分辨率和完整 mip 链 "+name);
            if(Bc7Dds.Enabled)
            {
                t.Check(CommandGlobe.Material(png,surface)!=null,"默认选择预处理材质 "+name);
                t.Check(CommandGlobe.Material(png,!surface)==null,"分辨率不匹配回退 "+name);
            }
        }
        t.Check(CommandGlobe.Material(Path.Combine(directory,"missing.png"),true)==null,"缺图走基础贴图");
        t.Equal(2,layer.Nearest(new CommandGlobe.SurfacePick(CommandGlobe.Geo(-179,3),170,6),[0,2,1]),
            "按球面距离预选日期变更线附近战区");
        t.Equal(-1,layer.Nearest(new CommandGlobe.SurfacePick(CommandGlobe.Geo(0,0),0,0),[2]),
            "地表点击不误选月面任务");
        var content=new string('北',37)+"。第一段末尾。\r\n第二段文字𠀀"+new string('南',70);
        var wrapped=MissionText.Wrap(content);
        t.Check(wrapped.Count>MissionText.Lines && string.Concat(wrapped)==content.Replace("\r\n","") &&
            wrapped.TrueForAll(line=>line.Length>0&&line[0]!='。'&&!char.IsHighSurrogate(line[^1])),
            "长简报换行不丢字，不拆分补充平面字符");
        t.Check(MissionText.Wrap("   \r\n   ").Count==0,"空白段落不会占用简报页");
        var available=ConsoleProfile.Active.CampaignSites;
        for(int i=1;i<=14;i++)t.Check(CampaignOrbit.Site.Read(available?.ReadString("mapsmd03.mix."+i))!=null,"战区编号 "+i);
        if(Ra2AssetLibrary.FindGameDirectory() is not {} path)return;
        using var maps=MapCatalog.Load(path);
        t.Check(!maps.CampaignScanned,"遭遇战不提前读取战役包");
        var missions=maps.CampaignMaps;
        t.Check(maps.CampaignScanned,"读取战役目录后复用");
        if(missions.Count<2)return;
        var campaign=new MapSelectScene(maps,MapSelectMode.Campaign,Nex.Core.Faction.Allied,Nex.Core.AiDifficulty.Normal);
        var previewLabels=new MenuLabels();
        campaign.DrawDeployment(canvas with {Labels=previewLabels,Passive=true});
        t.Check(previewLabels.Count>=25 && campaign.SelectedMap!=null,"只收集目录和简报文字，无需显卡或地图上传");
        var initial=campaign.SelectedMap;
        var scroll=new InputState{MouseX=(int)screen.Narrative.Mid,MouseY=(int)screen.Narrative.Y+57};
        scroll.OnWheel(-120);
        campaign.Update(scroll,.016f,1440,810);
        t.Check(campaign.SelectedMap==initial,"右栏滚轮翻阅说明不切换地图");
        var listScroll=new InputState{MouseX=(int)screen.Directory.Mid,MouseY=350};
        listScroll.OnWheel(-120);
        campaign.Update(listScroll,.016f,1440,810);
        t.Check(campaign.SelectedMap!=null && campaign.SelectedMap!=initial,"左侧目录滚轮切换关卡");
        var textPane=new MissionText();
        foreach(var selected in missions)
        {
            textPane.Show(selected);
            t.Check(textPane.Page==0&&textPane.Line(0).Length!=0,"每次切换任务都展示新说明的开头");
            textPane.Move(1000);
            t.Check(textPane.Page==textPane.Pages-1&&textPane.Line(0).Length>0,"简报最后一页有正文");
        }
        campaign.CloseArchive();
        var last=missions[1];
        t.Check(!maps.TryPixels(missions[0],out _),"第一次生成预览立即返回");
        DecodedImage? survey=null;
        bool ready=SpinWait.SpinUntil(()=>maps.TryPixels(last,out survey),TimeSpan.FromSeconds(20));
        var extent=MapCatalog.Bounds.From(last.Map);
        int scale=Math.Clamp(740/Math.Max(extent.Span,extent.Rows),1,6);
        t.Check(ready&&survey is {} picture&&picture.Width==extent.Span*scale&&picture.Height==extent.Rows*scale,
            "快速换图只交付最后选中的预览");
        t.Check(!maps.TryPixels(missions[0],out _),"退出时容许预览仍在处理");
    }
}
#endif
