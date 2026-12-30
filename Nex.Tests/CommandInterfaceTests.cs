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
        var profile=new ConsoleProfile("[Orbit]\nLongitude=75\nLatitude=15\nDrift=2\n[Motion]\nHover=300\nTransfer=240\n[Orrery]\nMoonSeconds=41");
        t.Check(profile.MoonPeriod==41 && profile.Hover==.3f,"读取轨道周期和时序");
        t.Check(new ConsoleProfile("[Orbit]\nLatitude=999\nDrift=NaN").Latitude==75,"非法参数钳制");
        t.Check(new ConsoleProfile("[Orbit]\nDrift=NaN").Drift==1.65f,"非法旋转速度回退");
        var assignment=new ConsoleProfile("[CampaignSides]\nALL07SMD.MAP=Soviet\nSOV=Allied\nABC=Soviet");
        t.Check(CampaignRoutes.Resolve(assignment,"ALL07SMD.MAP")==Nex.Core.Faction.Allied &&
            CampaignRoutes.Resolve(assignment,"sov01t.map")==Nex.Core.Faction.Soviet &&
            CampaignRoutes.Resolve(assignment,"ABC") == Nex.Core.Faction.Soviet,
            "原版及资料片锁定所属阵营，附加关卡读配置");
        var cam=new OrbitCamera(profile);
        var no=new InputState();
        cam.Update(new OpsCanvas(no,1440,810),no,1,true,false,1,true);
        t.EqualFloat(73,cam.Longitude,"旋转视角向西，球面自西向东运动");
        var landmark=Vector3.TransformNormal(CommandGlobe.Geo(75,15),CommandGlobe.Basis(cam.Longitude,cam.Latitude));
        t.Check(landmark.X>0,"面对赤道时地标向画面右方移动");
        t.Check(PolarMap.Weight(0)==0&&PolarMap.Weight(55)==0&&PolarMap.Weight(65)==.5f&&
            PolarMap.Weight(75)==1&&PolarMap.Weight(-55)==0&&PolarMap.Weight(-65)==.5f&&
            PolarMap.Weight(-75)==1,"两极在 55° 开始平滑混合，75° 起只用极冠");
        foreach(float sign in new[]{-1f,1f})
        {
            bool monotone=true,roundTrip=true,continuous=true;
            float previous=0;
            for(int i=0;i<=400;i++)
            {
                float lat=50+i*.1f;
                float mix=PolarMap.Weight(sign*lat);
                monotone&=mix>=previous&&mix-previous<.008f;
                previous=mix;
                for(int j=-180;j<=180;j+=15)
                {
                    var dir=CommandGlobe.Geo(j,sign*lat);
                    var uv=PolarMap.Atlas(dir);
                    var backDir=PolarMap.FromAtlas(uv.X,uv.Y);
                    roundTrip&=Vector3.Distance(backDir,dir)<.00001f&&uv.Y>0&&uv.Y<1&&
                        (sign>0?uv.X>0&&uv.X<.5f:uv.X>.5f&&uv.X<1);
                    if(i==400)continuous&=Vector2.Distance(uv,PolarMap.Atlas(sign*Vector3.UnitY))<.000001f;
                }
            }
            t.Check(monotone&&roundTrip&&continuous,"极冠坐标往返、过渡连续、极点不依赖经度 "+sign);
        }
        var sample=new byte[8*4*4];
        for(int j=0;j<4;j++)
        for(int i=0;i<8;i++){int at=(j*8+i)*4;sample[at]=(byte)(j*70);sample[at+3]=255;}
        var caps=PolarMap.Reproject(sample,8,4,5);
        t.Check(caps[22*4]==0&&caps[27*4]==210&&caps[27*4+3]==255,"极冠图集北左南右，极点垂直方向不回卷");
        var clip=new GlobeWindow(0,0,100,100);
        var first=new Vector2(-100,-100);var second=new Vector2(200,200);
        t.Check(clip.Clip(ref first,ref second)&&first==Vector2.Zero&&second==new Vector2(100),
            "放大后航线只显示在视口内");
        first=new(-20,30);second=new(-10,90);
        t.Check(!clip.Clip(ref first,ref second),"完全在视口外的航段不显示");
        var east=CommandGlobe.Geo(179,0);var west=CommandGlobe.Geo(-179,0);
        t.Check(CampaignFlights.Arc(east,west,0,.12f)==east&&CampaignFlights.Arc(east,west,1,.12f)==west&&
            CampaignFlights.Arc(east,west,.5f,.12f).Z<-.99f,"跨日界线航段首尾贴地，沿短弧飞行");
        var antipode=CampaignFlights.Arc(Vector3.UnitZ,-Vector3.UnitZ,.5f,.12f);
        t.Check(MathF.Abs(antipode.Length()-1.12f)<.0001f&&CampaignFlights.Arc(east,east,.5f,.12f)==east,
            "对跖点和重叠坐标不会产生异常航线");
        var arcGroup=CampaignFlights.Chapter([new(CampaignRoutes.Chapter.Base,0,12),
            new(CampaignRoutes.Chapter.Expansion,12,7)],12,19);
        t.Check(!arcGroup.Contains(11)&&arcGroup.Contains(18)&&!new ConsoleProfile("[FlightRoutes]\nEnabled=no").ShowFlights,
            "章节边界不连线，航线可以单独关闭");
        t.Check(CampaignFlights.Leg(arcGroup,12)==(12,13)&&CampaignFlights.Leg(arcGroup,17)==(17,18)&&
            CampaignFlights.Leg(arcGroup,18)==(17,18)&&CampaignFlights.Leg(arcGroup,11)==null&&
            CampaignFlights.Leg(new(CampaignRoutes.Chapter.Additional,20,1),20)==null,
            "每次仅相邻一段，最后一关显示来路，单关或跨章节不连线");
        var centerScreen=new OpsCanvas(no,1440,810);
        var homeStart=OrbitalConsole.HomeFrame(centerScreen,0,profile);
        var homeEnd=OrbitalConsole.HomeFrame(centerScreen,profile.MoonPeriod,profile);
        t.Check(Vector2.Distance(homeStart.Moon,homeEnd.Moon)<.01f&&homeStart.Earth==homeEnd.Earth,
            "月球完整绕行后回到起点，地球中心不漂移");
        foreach(var (phase,id) in new[]{(.25f,OrbitalConsole.Moon),(.75f,OrbitalConsole.Planet)})
        {
            var console=new OrbitalConsole(profile);
            float time=profile.MoonPeriod*phase;
            var frame=OrbitalConsole.HomeFrame(centerScreen,time,profile);
            var mouse=new InputState{MouseX=(int)frame.Moon.X,MouseY=(int)frame.Moon.Y};
            var surface=new OpsCanvas(mouse,1440,810);
            console.Update(surface,mouse,new OpsKeys(),.016f,true,time);
            t.Equal(id,console.Hit(surface),"遮挡与点选共用月球深度 "+phase);
        }
        bool locked=true,unrolled=true,closed=true,smoothMoon=true;
        foreach(float tilt in new[]{-48,0,38,60})
        {
            var props=new ConsoleProfile($"[Orrery]\nMoonTilt={tilt}\nMoonMinor=36");
            var m0=OrbitalConsole.HomeFrame(centerScreen,0,props);
            Quaternion prevRotation=m0.Attitude;
            var homeUp=Vector3.Transform(Vector3.UnitY,prevRotation);
            float degrees=0;
            for(int i=1;i<=360;i++)
            {
                var f=OrbitalConsole.HomeFrame(centerScreen,i*props.MoonPeriod/360,props);
                var z=Vector3.Transform(Vector3.UnitZ,f.Attitude);
                var expected=Vector3.Normalize(new Vector3(f.Earth.X-f.Moon.X,f.Moon.Y-f.Earth.Y,-f.Depth));
                locked&=Vector3.Distance(z,expected)<.00001f;
                var north=Vector3.Transform(Vector3.UnitY,f.Attitude);
                unrolled&=Vector3.Distance(north,homeUp)<.00001f;
                float step=2*MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(prevRotation,f.Attitude)),0,1));
                degrees+=step*180/MathF.PI;
                prevRotation=f.Attitude;
                var layout=new DeploymentLayout(centerScreen);
                var final=f.Travel(layout,1);
                smoothMoon&=MathF.Abs(Quaternion.Dot(final.Attitude,OrbitMotion.MapFacing(layout)))>.99999f;
            }
            closed&=MathF.Abs(Quaternion.Dot(m0.Attitude,prevRotation))>.99999f&&MathF.Abs(degrees-360)<2;
        }
        t.Check(locked&&unrolled,"四种轨道倾角全周 1440 个采样，近月面指向地心且极轴不翻转");
        t.Check(closed&&smoothMoon,"自转一周恰好公转一周，随时切入战役都与月球朝向衔接");
        var star=OrbitMotion.Sun(1440,810,homeStart.Earth,5,profile);
        float previousTransmission=1;
        bool occultation=true;
        for(int j=0;j<=100;j++)
        {
            float distance=homeStart.Radius+star.Radius*(1-j*.02f);
            float light=CelestialTextures.Transmission(star,star.Center+new Vector2(distance,0),homeStart.Radius);
            occultation&=light<=previousTransmission+.0001f&&light>=0&&light<=1;
            previousTransmission=light;
        }
        t.Check(occultation&&previousTransmission<.001f,"日面逐渐被遮挡，太阳消失时镜头辉光熄灭");
        t.Check(profile.AlliedArrow.B>profile.AlliedArrow.R&&profile.SovietArrow.R>profile.SovietArrow.B,
            "单段箭头按盟军蓝与苏军红区分");
        var custom=new ConsoleProfile("[FlightRoutes]\nWidth=99\nHeadLength=2\nAlliedColor=0181E0\nSovietColor=no\n[Orrery]\nSunGlow=0\nSkyExposure=78");
        t.Check(custom.ArrowWidth==8&&custom.ArrowHead==9&&custom.AlliedArrow==(1,129,224)&&
            custom.SovietArrow==profile.SovietArrow&&custom.SunGlow==0&&MathF.Abs(custom.SkyExposure-.78f)<.001f,
            "箭头与星空配置生效，错误颜色安全回退");
        var oldMoon=OrbitalConsole.HomeFrame(centerScreen,0,new ConsoleProfile("[Orrery]\nMoonScale=100"));
        t.Check(Vector2.Distance(oldMoon.Moon,homeStart.Moon)<.01f&&
            MathF.Abs(homeStart.LunarRadius/oldMoon.LunarRadius-.85f)<.0001f,"缩小月球不改变轨迹");
        t.Check(star.Radius is >18 and <21&&profile.SolarExposure<=.83f&&profile.SunGlow<=.4f&&profile.SunSaturation<=.36f,
            "太阳缩小并降低饱和度、发光强度和日面亮度");
        bool crosses=true;
        float lastX=float.NegativeInfinity;
        for(int i=0;i<=18;i++)
        {
            var sun=OrbitMotion.Sun(1440,810,homeStart.Earth,i,profile);
            crosses&=sun.Center.X>lastX&&(i!=0||sun.Center.X<0)&&MathF.Abs(sun.EarthPosition.Length()-1)<.0001f;
            lastX=sun.Center.X;
        }
        t.Check(crosses&&lastX>1440&&!OrbitMotion.Sun(1440,810,homeStart.Earth,40,profile).Visible,
            "锁定地球时太阳从左至右穿过画面，位于观测者后方时隐藏");
        t.EqualFloat(2,OrbitCamera.Wrap(-358),"日期变更线取短弧");
        foreach(var (lon,lat) in new[]{(120f,47f),(-170f,-35f),(0f,0f)})
        {
            var v=Vector3.TransformNormal(CommandGlobe.Geo(lon,lat),CommandGlobe.Basis(lon,lat));
            t.Check(Vector3.Distance(v,Vector3.UnitZ)<.0001f,"地面坐标与卫星视角投影一致");
        }
        var rotating=new OrbitCamera(new ConsoleProfile("[Orbit]\nLock=800"),179,5);
        rotating.Aim(-179,55);
        rotating.Update(new OpsCanvas(no,1440,810),no,.4f,true,false,1,false);
        t.Check(Math.Abs(rotating.Longitude)==180&&rotating.Latitude==30,"镜头跨日期变更线走短弧");
        rotating.Update(new OpsCanvas(no,1440,810),no,.4f,true,false,1,false);
        t.Check(rotating.Longitude==-179&&rotating.Latitude==55,"在配置的锁定时间到达选定战区");
        var baseChapter=new CampaignRoutes.Group(CampaignRoutes.Chapter.Base,0,12);
        var dlc=new CampaignRoutes.Group(CampaignRoutes.Chapter.Expansion,12,7);
        var training=new CampaignRoutes.Group(CampaignRoutes.Chapter.Training,19,2);
        CampaignRoutes.Group[] alliedChapters=[baseChapter,dlc,training],sovietChapters=[baseChapter,dlc];
        var keys=new OpsKeys();
        foreach(var (w,h) in new[]{(1440,810),(1280,1024),(1024,768),(2560,1080),(1920,1080)})
        {
            var desk=new OrbitalConsole(profile);
            var g=new OpsCanvas(no,w,h);
            var panel=new DeploymentLayout(g);
            t.Check(panel.Directory.W<=252&&panel.Preview.H>=180,"战役目录缩窄，地形预览增高");
            t.Check(panel.Directory.X+panel.Directory.W<panel.View.X &&
                panel.View.X+panel.View.W<panel.Brief.X,"两栏与球面互不遮挡");
            t.Check(panel.Radius>=300&&panel.Center.X-panel.Radius>panel.View.X &&
                panel.Center.X+panel.Radius<panel.Brief.X&&panel.MaxRadius>=panel.Radius*3,"全景适配，近景支持三倍以上放大");
            t.Check(panel.SatelliteRadius(panel.Radius)==DeploymentLayout.MoonRadius &&
                panel.SatelliteRadius(panel.MaxRadius)==0,"近景月球退出视口");
            var skirmish=new DeploymentLayout(g,false);
            t.Check(skirmish.Filter(4).X+skirmish.Filter(4).W<=skirmish.Directory.X+skirmish.Directory.W &&
                skirmish.Row(5).Y+skirmish.Row(5).H<skirmish.Page(true).Y,"直接作战保留原筛选和翻页");
            {
                var l=panel;
                t.Check(l.Preview.Y+l.Preview.H<l.TitleY&&l.TitleY<l.Narrative.Y&&
                    l.Narrative.Y+l.Narrative.H<l.Difficulty(0).Y&&
                    l.Difficulty(3).X+l.Difficulty(3).W<=l.Deploy.X+l.Deploy.W &&
                    l.Deploy.Y+l.Deploy.H<l.Brief.Y+l.Brief.H,"地图、简报、部署互不压盖");
                foreach(var chapters in new[]{alliedChapters,sovietChapters})
                {
                    var route=l.Routes(chapters);
                    bool fit=true;
                    for(int group=0;group<chapters.Length;group++)
                    {
                        var b=route.Chapter(group);
                        for(int j=0;j<chapters[group].Count;j++)
                        {
                            var cell=route.Slot(group,j);
                            fit&=cell.X>=l.Directory.X&&cell.X+cell.W<=l.Directory.X+l.Directory.W+.01f&&
                                cell.Y>=b.Y+b.H&&cell.Y+cell.H<l.RouteCaption.Y&&cell.H>=36&&
                                (group==chapters.Length-1||cell.Y+cell.H<route.Chapter(group+1).Y);
                            var cursor=new InputState{MouseX=(int)(cell.Mid*g.S),MouseY=(int)((cell.Y+cell.H*.5f)*g.S)};
                            t.Equal(chapters[group].Start+j,route.Hit(new OpsCanvas(cursor,w,h)),
                                "关卡编号与实际点击命中一致");
                            if(j>0)
                            {
                                var before=route.Slot(group,j-1);
                                fit&=cell.Y>before.Y||cell.Y==before.Y&&cell.X>=before.X+before.W-.01f;
                            }
                        }
                    }
                    t.Check(fit&&route.Slot(1,6).Y==route.Slot(1,5).Y&&
                        route.Slot(0,11).Y>route.Slot(0,7).Y,"逐行从左向右，资料片第七关与第五、第六关同排");
                    var slot=route.Slot(0,0);
                    int seam=(int)MathF.Round((slot.X+slot.W)*g.S);
                    var aimTip=new InputState{MouseX=seam+1,MouseY=(int)((slot.Y+slot.H*.5f)*g.S)};
                    var aimCorner=new InputState{MouseX=seam-1,MouseY=(int)(slot.Y*g.S)+2};
                    t.Check(route.Hit(new(aimTip,w,h))==0&&route.Hit(new(aimCorner,w,h))==1,
                        "箭尖与相邻缺角按斜边命中");
                    var lastCell=route.Slot(chapters.Length-1,chapters[^1].Count-1);
                    t.Check(MathF.Abs(l.RouteCaption.Y-lastCell.Y-lastCell.H-13)<.05f&&
                        MathF.Abs(lastCell.X+lastCell.W-l.Directory.X-l.Directory.W)<.05f,
                        "两个阵营都排满关卡区，末行贴齐右沿");
                }
            }
            var home=OrbitalConsole.HomeFrame(g);
            var prev=home;
            bool smooth=true;
            for(int i=1;i<=40;i++)
            {
                var frame=home.Travel(panel,i/40f);
                smooth&=frame.Earth.X>=prev.Earth.X && frame.Radius>=prev.Radius-.001f
                    && frame.Moon.Y>=frame.LunarRadius && frame.Earth.Y+frame.Radius<g.H;
                prev=frame;
            }
            t.Check(smooth&&Vector2.Distance(prev.Earth,panel.Center)<.01f&&
                Vector2.Distance(prev.Moon,panel.Moon)<.01f&&MathF.Abs(prev.Radius-panel.Radius)<.01f,
                "地月转场连续且末帧与战役端点相同");
            if(w==1440&&h==810)t.Check(home.Radius>275&&home.LunarRadius is >64 and <69,"首页地球占比不变，月球缩小");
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
        var previousKey=new InputState();
        previousKey.OnKeyDown('T');keys.Update(previousKey);
        var main=new OrbitalConsole(profile);
        t.Check(main.Update(new(previousKey,1440,810),previousKey,keys,.01f,true)==-1&&!main.Transferring&&!main.Expanded,
            "旧首页切换键不再触发界面");
        keys.Update(no);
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
        t.Equal(-1,orbit.Update(new(no,1440,810),no,keys,.13f,true),"移动期间不可提前切页");
        t.Equal(1,orbit.Update(new(no,1440,810),no,keys,.12f,true),"地球转场完成进入战役");
        t.Check(orbit.InFlight,"异步读图期间维持相机终点");
        orbit.Reset();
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
        for(int i=0;i<14;i++)layer.Zoom(1);
        layer.Update(canvas,pointer,.5f,false,false);
        t.Check(layer.Pose(0).Zoom==catalog.MaxZoom&&layer.Marker(canvas,2)==null&&
            layer.Marker(canvas,1) is {} anchor&&Vector2.Distance(anchor,screen.Center)<.1f,
            "放大到配置上限，当前关卡仍居中，月球不抢点选");
        layer.CenterOn(1);layer.Update(canvas,pointer,.2f,false,false);
        t.Check(layer.Pose(0).Zoom==1&&layer.Marker(canvas,2)!=null,"重新居中恢复全景");
        var menu=new MainMenuScene{LoadingMaps=true};
        var cancel=new InputState();
        cancel.RecordButton(BattleButton.LeftDown,720,455);
        t.Check(menu.Update(cancel,.016f,1440,810)==MenuAction.None&&!menu.LoadingMaps,"取消地图加载不能穿透到菜单");
        var directory=Path.Combine(AppContext.BaseDirectory,"Assets","Interface","Orbit");
        foreach(var (asset,w,h) in new[]{("milkyway",4096,2048),("sun-hmi",2048,1024),("corona",1024,1024),("solar-bloom",512,512)})
        {
            var raw=new Bc7Dds(File.ReadAllBytes(Path.Combine(directory,asset+".dds")));
            t.Check(raw.Width==w&&raw.Height==h&&raw.Levels==1+BitOperations.Log2((uint)w),"天文材质 "+asset);
        }
        foreach(var (file,width) in new[]{("earth8k",8192),("earth-polar",4096),("moon-polar",2048),
            ("clouds-polar",1024),("lights-polar",1024)})
        {
            var dds=CommandGlobe.Atlas(Path.Combine(directory,file+".png"),width);
            if(Bc7Dds.Enabled)t.Check(dds!=null&&dds.Width==width&&dds.Height==width/2&&
                dds.Levels==1+BitOperations.Log2((uint)width),"客户端高分辨率图集及完整 mip 链 "+file);
        }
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
        void Click(OrbitalConsole.Cell cell)
        {
            var input=new InputState();
            input.RecordButton(BattleButton.LeftDown,(int)cell.Mid,(int)(cell.Y+cell.H*.5f));
            t.Check(campaign.Update(input,0,1440,810)==MapSelectAction.None,"切换选项不误部署");
        }
        if(missions.Count==40 && System.Linq.Enumerable.Any(missions,m=>m.Mission?.Scenario=="ALL07SMD.MAP"))
        {
            var allied=screen.Routes(alliedChapters);
            var soviet=screen.Routes(sovietChapters);
            for(int group=0;group<alliedChapters.Length;group++)
            {
                for(int i=0;i<alliedChapters[group].Count;i++)
                {
                    Click(allied.Slot(group,i));
                    t.Check(campaign.SelectedMap?.Mission?.Scenario is {} code&&
                        code.StartsWith(group==2?"TRN":"ALL",StringComparison.OrdinalIgnoreCase),"盟军选关与训练章命中正确");
                }
            }
            Click(allied.Slot(1,6));
            var chosen=campaign.SelectedMap;
            t.Check(campaign.RouteSize==21&&chosen?.Mission?.Scenario=="ALL07SMD.MAP"&&
                campaign.SelectedFaction==Nex.Core.Faction.Allied,"盟军原版和资料片共 19 关，加 2 关训练，资料片第七关为脑死");
            var oldBrief=new InputState();oldBrief.OnKeyDown('B');
            t.Check(campaign.Update(oldBrief,0,1440,810)==MapSelectAction.None&&campaign.SelectedMap==chosen,
                "移除完整简报快捷键后保持选关");
            var labels=new MenuLabels();
            campaign.DrawDeployment(canvas with {Labels=labels,Passive=true});
            t.Check(labels.Count>=19,"侧栏支持离屏预热");
            Click(screen.Side(1));
            t.Check(campaign.RouteSize==19&&campaign.SelectedFaction==Nex.Core.Faction.Soviet,"苏军可选原版和资料片共 19 关");
            foreach(var (group,count) in new[]{(0,12),(1,7)})
                for(int i=0;i<count;i++)
                {
                    Click(soviet.Slot(group,i));
                    t.Check(campaign.SelectedMap?.Mission?.Scenario.StartsWith("SOV",StringComparison.Ordinal)==true,
                        "苏军路线不混入盟军关卡");
                }
            Click(screen.Side(0));
            t.Check(campaign.SelectedMap==chosen,"切回盟军保留原关卡");
            var original=new InputState();original.OnKeyDown('1');
            campaign.Update(original,0,1440,810);
            t.Check(campaign.SelectedMap?.Mission is {Edition.Expansion:false}&&campaign.SelectedFaction==Nex.Core.Faction.Allied,
                "数字键 1 切换到当前阵营的原版任务");
            var expansion=new InputState();expansion.OnKeyDown('2');
            campaign.Update(expansion,0,1440,810);
            t.Check(campaign.SelectedMap?.Mission is {Edition.Expansion:true}&&campaign.SelectedFaction==Nex.Core.Faction.Allied,
                "数字键 2 切换到当前阵营的资料片任务");
        }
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
