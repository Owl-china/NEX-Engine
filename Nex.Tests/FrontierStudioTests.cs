#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using Nex.App;
using Nex.Core;
using Nex.Studio;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static class FrontierStudioTests
{
    internal static void Run(TestRunner t)
    {
        string token=Guid.NewGuid().ToString("N");
        var config=new FrontierRules{StudioLive=true};
        t.Check(FrontierStudio.Allowed("frontier",true,false,config,token),"专用前哨");
        t.Check(!FrontierStudio.Allowed("skirmish",true,false,config,token),"禁用遭遇战");
        t.Check(!FrontierStudio.Allowed("frontier",false,false,config,token),"拒绝错误世界");
        t.Check(!FrontierStudio.Allowed("frontier",true,true,config,token),"拒绝火山布局");
        t.Check(!FrontierStudio.Allowed("frontier",true,false,config,null),"拒绝普通前哨");
        t.Check(!FrontierStudio.Allowed("frontier",true,false,new(),token),"默认关闭");
        t.Check(!StudioProtocol.Live("rulesmd.beta.ini","Frontier","Seed"),"禁止热改地图");
        const string units="OriginalUnits.beta.ini",beta="rulesmd.beta.ini",ai="SkirmishAi.beta.ini",art="artmd.ini";
        string PathOf(string name)=>Path.Combine("rules",name);
        var originals=StudioProtocol.Files.ToDictionary(n=>n,n=>File.ReadAllBytes(PathOf(n)));
        string Read(string name)=>File.ReadAllText(PathOf(name));
        string Change(string file,string section,string key,string value)
        {
            var pattern=new Regex(@"(?mi)(^\["+Regex.Escape(section)+@"\]\s*\r?\n(?:[^\[\r\n]*\r?\n)*?"+Regex.Escape(key)+@"=)[^;\r\n]*");
            string old=Read(file);
            if(!pattern.IsMatch(old))throw new Exception(section+"."+key);
            return pattern.Replace(old,m=>m.Groups[1].Value+value,1);
        }
        Ra2Game.LoadRules(null);
        UnitArtRules.LoadFromIni(Read(art));
        var world=new GameWorld(FrontierMap.Width,FrontierMap.Width);
        FrontierMap.Deploy(world,Faction.Allied,config);
        var tank=world.Units.First(u=>u.Type=="gtnk");
        var heli=world.Spawn("shad",Scenario.PlayerOwner,102,105,1);
        FlightChanges(t,world,new FrontierStudio(world,config,null,Read),Read(beta));
        var session=new FrontierStudio(world,config,AiDifficulty.Hard,Read);
        float hp=tank.MaxHp,baseDamage=tank.AttackDamage,alt=heli.FlightAltitude;
        tank.TakeDamage(hp*.25f);
        var fraction=tank.Hp/hp;
        float lens=WeatherEvents.LensStrength,scale=UnitArtRules.ModelScaleFor("shad");
        var changed=Change(units,"MTNK","Strength","823");
        var result=session.Apply(new(1,new(){{units,changed},{beta,Change(beta,"SHAD","FlightAltitude","5.75")},
            {ai,Change(ai,"Skirmish","Omniscient","no")},{art,Change(art,"SHAD","ModelScale",".85")}}));
        t.Check(result.Accepted,result.Message);
        t.EqualFloat(823,tank.MaxHp,"场上坦克血量");
        t.EqualFloat(fraction,tank.Hp/tank.MaxHp,"保持伤势");
        t.EqualFloat(5.75f,heli.FlightAltitude,"场上夜鹰巡航");
        t.EqualFloat(.85f/scale,session.ModelRatio("shad"),"模型比例");
        t.Check(world.EnemyAi is {Difficulty:AiDifficulty.Hard,Omniscient:false},"策略覆盖");
        t.Check(!session.Apply(new(1,new())).Accepted&&tank.MaxHp==823,"旧消息没有副作用");
        t.Check(session.Apply(new(2,new(){{units,Change(units,"105mm","Damage","219")},{beta,Change(beta,"Weather.View","LensStrength","0.42")}})).Accepted,"替换覆盖");
        t.EqualFloat(219,tank.AttackDamage,"主武器伤害");
        t.EqualFloat(hp,tank.MaxHp,"撤销上轮血量");
        t.EqualFloat(.42f,WeatherEvents.LensStrength,"天气参数");
        t.EqualFloat(alt,heli.FlightAltitude,"清除飞行覆盖");
        t.EqualFloat(1,session.ModelRatio("shad"),"恢复模型");
        t.Check(!session.Apply(new(3,new(){{units,"[Broken]"}})).Accepted&&tank.AttackDamage==219,"无效输入回退");
        t.Check(session.Apply(new(4,new())).Accepted,"清空测试覆盖");
        t.EqualFloat(baseDamage,tank.AttackDamage,"重置武器");
        t.EqualFloat(lens,WeatherEvents.LensStrength,"重置天气");
        TestProduction(t,world,session,Read(beta));
        var draft=new FrontierStudio(world,config,AiDifficulty.Hard,Read);
        var path=Path.Combine("assets","YR");
        using var library=File.Exists(Path.Combine(path,"ra2.mix"))?Ra2AssetLibrary.Open(path):null;
        var artBody=library==null?null:VoxelUnitArt.Load(library,"shad.vxl","shad.hva",
            library.LoadPalette("unittem.pal")!,null,Unit.Facings,1,limb=>60*scale*(limb.Scale>.0001f?1f/12/limb.Scale:1));
        if(library!=null)t.Check(artBody!=null,"读取夜鹰实际机身");
        var profile=FlightCrashSystem.For("shad",true);
        artBody?.PrepareFailure(profile,"shad");
        var originalTail=AirframeGeometry.Center("shad",AirPart.Tail);
        draft.RefreshCuts=key=>{if(key=="shad")artBody?.PrepareFailure(profile,key);};
        const string sample="B:0,0.6,0|0,-0.6,0/E:-0.8,0,0/P:0.7,0,0.1|0.2,0,0.2/S:-0.42,0,0/4:0,0|0.3,0|0.3,1|0,1";
        string Layout(string value)=>Read(beta)+"\n[ModelLayout]\nshad="+value+"\n";
        var edit=draft.Apply(new(1,new(){{beta,Layout(sample)}}));
        t.Check(edit.Accepted,edit.Message);
        if(artBody!=null)t.Check(originalTail!=null&&AirframeGeometry.Center("shad",AirPart.Tail)!=originalTail,"热更新实际机身分件和质心");
        var model=ModelLayout.For(heli.ProfileType);
        t.Check(model?.Encode()==sample,"夜鹰独立素材配置");
        var door=TransportDoor.For(heli,new(heli.X,heli.Y+2));
        t.EqualFloat(.6f,door.Offset,"单独设置上车点");
        t.EqualFloat(-.8f,model!.Points[ModelLayout.Exit].Single().X,"独立下车点");
        var view=AlliedPresentation.Active;
        float Muzzle(int i,bool secondary=false,int count=2,bool firing=false)
        {
            var fp=view.FirePort(heli,0,0,view.Weapon("BlackHawkCannon"),i,count,-1,secondary,firing);
            return MathF.Sqrt((fp.X-heli.X)*(fp.X-heli.X)+(fp.Y-heli.Y)*(fp.Y-heli.Y));
        }
        t.Check(Math.Abs(Muzzle(0)-.7f)<.00002f&&Math.Abs(Muzzle(1)-.2f)<.00002f&&Math.Abs(Muzzle(0,true)-.42f)<.00002f,"主武器弹序与副武器发射点");
        float Single(bool fire=true)=>Muzzle(0,false,1,fire);
        t.Check(Math.Abs(Single()-.7f)<.00002f&&Math.Abs(Single(false)-.2f)<.00002f&&
            Math.Abs(Muzzle(0,true,1,true)-.42f)<.00002f&&Math.Abs(Single()-.2f)<.00002f&&
            Math.Abs(Single()-.7f)<.00002f,"单发轮换，预览和副武器不占序号");
        t.Check(ModelLayout.Classify(.2f,.5f,0,.32f,.72f,.12f,0,model)==4&&
            ModelLayout.Classify(.2f,.5f,0,.32f,.72f,.12f,0,null)==3,"人工分件覆盖机尾");
        var transport=world.Spawn("shad",Scenario.PlayerOwner,84.5f,88.5f,0);
        var rider=world.Spawn("gi",Scenario.PlayerOwner,84.5f,90.5f,0);
        world.OrderLoad([rider],transport);
        for(int i=0;i<240&&!rider.IsLoaded;i++)world.Update(1f/30);
        t.Check(rider.IsLoaded&&transport.Cargo.Contains(rider),"实际从侧门登机");
        world.OrderUnloadAll(transport);
        for(int i=0;i<240&&rider.IsLoaded;i++)world.Update(1f/30);
        t.Check(!rider.IsLoaded&&(rider.X-transport.X)*MathF.Cos(transport.BodyAngle)+(rider.Y-transport.Y)*MathF.Sin(transport.BodyAngle)<0,"实际从机尾下机");
        t.Check(!draft.Apply(new(2,new(){{beta,Layout("B:0,0,0")}})).Accepted&&ModelLayout.For(heli.ProfileType)?.Encode()==sample,"非法门位回退");
        t.Check(draft.Apply(new(3,new())).Accepted&&ModelLayout.For(heli.ProfileType)?.Encode()==null,"撤回素材操作图");
        if(artBody!=null)t.Check(AirframeGeometry.Center("shad",AirPart.Tail)==originalTail,"恢复机尾质心");
        var deck0=UnitArtRules.DeckPadsFor("carrier")[0];
        var anchors=Read(beta)+"\n[ModelLayout]\ngtnk=T:0.25,0.1,0.15/R:0.3,0,0.06/W:0.9,0.23\ncarrier=H:0.42,0.2,0.35|-0.5,0,0.42\n";
        var seats=Change(art,"CARRIER","VoxelDeckPad0","1.22,-0.13,0.55");
        var setup=draft.Apply(new(4,new(){{beta,anchors},{art,seats}}));
        t.Check(setup.Accepted,setup.Message);
        t.Check(ModelLayout.For("gtnk")?.SnowTracks==new SnowTrackGauge(.9f,.23f)&&ModelLayout.For("mtnk")?.SnowTracks==null,
            "车辙热改仅作用于指定车型");
        t.Check(AlliedPresentation.Active.TurretPosition("gtnk")==new System.Numerics.Vector3(.25f,.1f,.15f)&&
            AlliedPresentation.BarrelPosition("gtnk")==new System.Numerics.Vector3(.3f,0,.06f),"炮塔与炮管挂点");
        t.Check(StudioProtocol.Live(art,"CARRIER","VoxelDeckPad0")&&UnitArtRules.DeckPadsFor("carrier")[0]==(1.22f,-.13f,.55f),"实体甲板机位热改");
        var ship=world.Spawn("carrier",Scenario.PlayerOwner,60.5f,62.5f,0);
        ship.SetBodyAngle(MathF.PI*.5f);
        float ratio=UnitArtRules.ModelScaleFor(ship.Type)/UnitArtRules.DefaultModelScale;
        var bay=GameWorld.StrikePad(ship,0,false);
        var home=GameWorld.StrikePad(ship,2,true);
        t.Check(Math.Abs(bay.X-ship.X+.2f*ratio)<.0001f&&Math.Abs(bay.Y-ship.Y-.42f*ratio)<.0001f&&
            Math.Abs(bay.Height-.35f*ratio)<.0001f&&home.X==bay.X&&home.Y==bay.Y,"旋转母舰的放飞与回收位置");
        for(int i=0;i<3;i++)
        {
            var child=world.SpawnParkedAircraft("beag_cv",ship);
            t.Check(child!=null,"自购甲板位置独立于格纳库");
            if(i==0)t.Check(Math.Abs(child!.Y-ship.Y-1.22f*ratio)<.0001f&&Math.Abs(child.DeckHeight-.55f*ratio)<.0001f,"停机位高度和位置");
        }
        var victim=world.Spawn("gtnk",Scenario.EnemyOwner,67.5f,62.5f,0,maxHpOverride:10000);
        world.OrderAttack([ship],victim);
        Unit? hornet=null;
        for(int i=0;i<240&&hornet==null;i++)
        {
            world.Update(1f/30);
            hornet=world.Units.FirstOrDefault(u=>u.IsStrikeCraft&&u.HomeCarrierId==ship.Id);
        }
        t.Check(hornet!=null&&hornet.StrikeSlot==0&&hornet.Altitude>=.35f*ratio-.001f,"格纳库首架黄蜂实际放飞");
        ship.Stop();
        for(int i=0;i<900&&hornet!=null&&world.Units.Contains(hornet);i++)world.Update(1f/30);
        t.Check(hornet!=null&&!hornet.IsDead&&!world.Units.Contains(hornet),"甲板满员时黄蜂返回格纳库");
        t.Check(draft.Apply(new(5,new())).Accepted&&UnitArtRules.DeckPadsFor("carrier")[0]==deck0&&
            ModelLayout.Bay("carrier",0)==null&&AlliedPresentation.BarrelPosition("gtnk")==default,"恢复预设挂点");
        t.Check(ModelLayout.For("gtnk")?.SnowTracks==null,"撤回自定义车辙时恢复按车体取宽");
        TestParts(t,draft,Read(beta),artBody,originalTail,heli,ship);
        t.Check(originals.All(x=>File.ReadAllBytes(PathOf(x.Key)).SequenceEqual(x.Value)),"正式文件未改变");
    }

    sealed record Scene(IReadOnlyList<ModelPartNode> Nodes):IModelPartSource
    {
        public string Format=>"GLB";
    }
    static void TestParts(TestRunner t,FrontierStudio session,string baseline,VoxelUnitArt? art,
        Vector3? originalTail,Unit heli,Unit ship)
    {
        static bool Near(Vector3 a,Vector3 b,float eps=.0002f)=>Vector3.Distance(a,b)<eps;
        static bool Reject(Action f)
        {
            try{f();return false;}catch(InvalidDataException){return true;}
        }
        var pivot=new Vector3(.12f,.02f,.08f);
        var edit=new PartPose(new(.11f,.03f,0),new(0,0,90),new(.2f,.05f,0),pivot,new(.1f,0,0),new(.3f,.2f,0));
        t.Check(Near(Vector3.Transform(pivot,edit.Local(default)),pivot+new Vector3(.01f,.03f,0)),"旋转轴、装配挂点与平移");
        t.Check((edit with {Reference=null,Mass=null}).Local(default)==edit.Local(default),"参考中心与物理质心不干扰静态姿态");
        t.Check(Near(Vector3.Transform(Vector3.UnitX,PartPose.Rotation(new(0,0,90))),Vector3.UnitY)&&
            Near(Vector3.Transform(Vector3.UnitY,PartPose.Rotation(new(90,0,0))),Vector3.UnitZ)&&
            Near(Vector3.Transform(Vector3.UnitZ,PartPose.Rotation(new(0,90,0))),Vector3.UnitX),"三轴右手旋转与角度单位");
        var root=ModelLayout.GlbKey(7);var joint=ModelLayout.GlbKey(49);
        var adapter=new Scene([
            new(joint,root,"舱盖",default,default,Matrix4x4.CreateTranslation(.4f,0,0),20),
            new(root,"","机身",default,default,Matrix4x4.Identity,40)
        ]);
        var scene=new ModelLayout();
        scene.SetPose(root,new(new(1,0,0),new(0,0,90),null,null,null,null));
        scene.SetPose(joint,edit);
        var encoded=scene.Encode();
        var recovered=ModelLayout.Parse(encoded);
        var resolved=recovered.ResolveNodes(adapter);
        t.Check(recovered.Encode()==encoded&&recovered.Pose(joint)==edit,"GLB 节点六项设置往返");
        t.Check(Near(resolved[joint].Translation,Vector3.Transform(edit.Local(default).Translation+new Vector3(.4f,0,0),resolved[root])),
            "GLB 子节点在父节点之前也能继承旋转与平移");
        t.Check(Reject(()=>scene.ResolveNodes(new Scene([adapter.Nodes[0]])))&&
            Reject(()=>scene.ResolveNodes(new Scene([adapter.Nodes[0],adapter.Nodes[1] with {Parent=joint}])))&&
            Reject(()=>scene.ResolveNodes(new Scene([adapter.Nodes[1],adapter.Nodes[1]]))),"拒绝悬空、循环、重复节点");
        const string one="N:B0|0.1,0,0|0,0,0|-|-|-|-";
        foreach(string bad in new[]{one+"/"+one,one.Replace("B0","B000"),one.Replace("B0","T"),one.Replace("B0","F5"),
            one.Replace("B0","G:0"),one.Replace("0.1","Infinity"),one.Replace("0.1","NaN"),one.Replace("0.1","-8.01"),
            "N:B0|0,0,0|0,0,-361|-|-|-|-","N:B0|0,0,0|0,0,90|-|-|-","N:G1|0,0,0|0,0,0|-|-|-|-"})
            t.Check(Reject(()=>ModelLayout.Parse(bad)),"拦截损坏部件 "+bad);
        var fresh=new ModelLayout();
        fresh.SetPose(root,edit);fresh.SetPose(root,default);
        t.Check(fresh.Encode()=="","清空部件不保留空覆盖");
        t.Check(string.Equals(ModelLayout.SiteBarrelFile("GTGCANTUR.vxl"),"gtgcanbarl.vxl",StringComparison.OrdinalIgnoreCase)&&
            ModelLayout.SiteBarrelFile("laser.vxl")==null,"建筑炮管与炮塔按同名素材配对");
        var siteAssembly=ModelLayout.Parse("R:0.2,0,0/N:T|0,0,0|0,0,90|-|-|-|-");
        t.Check(siteAssembly.ChangesSiteMount&&Near(Vector3.Transform(new Vector3(.6f,0,0),siteAssembly.SiteWeaponFrame()),new(0,.8f,0)),
            "建筑炮管位移和炮口共同跟随炮塔");
        var tank=ModelLayout.Parse("T:0.25,0.1,0.15/R:0.3,0,0.06/N:T|0,0,0|0,0,90|-|0.1,0,0|-|-/N:R|0,0,0|0,0,25|-|-|-|-");
        var anim=Ra2Game.GunPose(tank,default,MathF.PI*.5f);
        var tube=ModelLayout.Pixels(tank.BarrelTransform())*anim;
        t.Check(Near(tube.Translation,new Vector3(.15f,.1f,.21f)*30),"游戏炮管继承偏心炮塔与动态朝向");
        var p=Vector3.UnitX;
        var firing=Vector3.Transform(p,tank.WeaponFrame(default,true,MathF.PI*.5f));
        t.Check(Near(Vector3.Transform(p*30,tube),firing*30),"游戏发射点与炮管三维姿态一致");
        var rest=tank.BarrelTransform();
        t.Check(Near(tank.BarrelTransform(-.1f).Translation-rest.Translation,Vector3.TransformNormal(-.1f*p,rest)),"炮口后坐沿已旋转炮管轴向");
        var layout=new ModelLayout();
        layout.Points[ModelLayout.Primary].Add(new(.4f,0,0));
        layout.SetPose("B",new(new(.2f,0,.03f),new(0,0,90),null,null,null,new(.12f,0,0)));
        layout.SetPose("B0",new(new(.11f,0,0),default,null,null,null,null));
        layout.SetPose("F3",new(new(-.1f,0,0),new(0,0,25),null,new(-.65f,0,0),null,new(-.55f,.05f,.1f)));
        const string key="rulesmd.beta.ini";
        const string mount="P:0.6,0,0.1/T:0.1,-0.05,0.02/N:T|0,0,0|0,0,90|-|-|-|-";
        string[] sites=["gagun","nalasr","naflak","nasam","gtgcan"];
        string FileFor(string text)=>baseline+"\n[ModelLayout]\nshad="+text+"\ngtnk="+tank.Encode()+
            "\ncarrier=H:0.4,0,0.45/N:B|0.2,0,0|0,0,90|-|-|-|-\n"+string.Join("\n",sites.Select(x=>x+"="+mount))+"\n";
        var frame=session.Apply(new(6,new(){{key,FileFor(layout.Encode())}}));
        t.Check(frame.Accepted,"五境前哨实时部件 "+frame.Message);
        t.Check(ModelLayout.For("shad")?.Encode()==layout.Encode(),"实时六项部件数据往返");
        float ratio=UnitArtRules.ModelScaleFor(ship.Type)/UnitArtRules.DefaultModelScale;
        ship.SetBodyAngle(0);
        var bay=GameWorld.StrikePad(ship,0,false);
        t.Check(Near(new(bay.X-ship.X,bay.Y-ship.Y,bay.Height-ship.Altitude),new(.2f,.4f*ratio,.45f*ratio)),"格纳库机位跟随舰体变换");
        var view=AlliedPresentation.Active;
        foreach(var type in sites)
        {
            var section=view.Field("WeaponSiteFallbacks",type)??type;
            t.Check(view.Flag(section,"TurretAnimIsVoxel")&&view.Field(section,"TurretAnim") is {Length:>0},type+" 建筑炮塔映射");
            var site=new Structure(101,type,0,10,12,1,1,150);
            var origin=view.SitePivot(site);
            var fire=view.FirePort(site,site.CenterX+1,site.CenterY,view.Weapon("90mm"));
            t.Check(Near(new(fire.X-origin.X,fire.Y-origin.Y,0),new(.1f,.55f,0)),type+" 建筑炮塔与开火点共享角度和位移");
            var pose=ModelLayout.For(type);
            t.Check(pose?.ChangesSiteMount==true&&Near(Vector3.Transform(new Vector3(18,0,3),
                Ra2Game.GunPose(pose,default,0))/30f,new(.1f,.55f,.12f)),type+" 建筑炮塔模型矩阵");
        }
        heli.SetBodyAngle(0);
        var muzzle=view.FirePort(heli,0,0,view.Weapon("BlackHawkCannon"));
        t.Check(Near(new(muzzle.X-heli.X,muzzle.Y-heli.Y,0),new(.2f,.4f,0)),"自定开火点跟随机身移动与旋转");
        if(art!=null)
        {
            var body=layout.BodyTransform();
            var fragment=layout.Pose("F3");
            var mass=Vector3.Transform(fragment.Mass!.Value,fragment.Local(default)*body);
            t.Check(AirframeGeometry.Center("shad",AirPart.Tail) is {} actual&&Near(actual,mass),"机尾自定义质心使用分件和机体变换");
            t.Check(Near(AirframeGeometry.BodyCenter("shad"),new(.2f,.12f,.03f)),"机身质心参与切向惯性");
            t.Check(art.LimbCount(0)>=3&&art.FrameCount>1,"真实夜鹰多肢体 HVA 动画");
            var base0=art.LimbPlacement(0,0,null);
            t.Check(Near(art.LimbPlacement(0,0,layout).Translation,base0.Translation+new Vector3(3.3f,0,0))
                &&art.LimbPlacement(0,1,layout)==art.LimbPlacement(0,1,null),"只移动第一旋翼，第二旋翼不受影响");
            var custom=base0.Translation/30+new Vector3(.12f,.06f,.04f);
            var animated=new ModelLayout();
            animated.SetPose("B0",new(default,default,null,custom,null,null));
            Matrix4x4.Invert(base0,out var inverse);
            var inLimb=Vector3.Transform(custom*30,inverse);
            bool spins=false;
            for(int i=1;i<art.FrameCount;i++)
            {
                var drawn=art.LimbPlacement(i,0,animated);
                spins|=Vector3.Distance(Vector3.Transform(inLimb,art.LimbPlacement(i,0,null)),custom*30)>.01f;
                t.Check(Near(Vector3.Transform(inLimb,drawn),custom*30,.001f),"旋翼自定义轴心逐帧保持 "+i);
            }
            t.Check(spins,"实测自定义旋翼轴心与原轴心不同");
        }
        t.Check(!session.Apply(new(7,new(){{key,FileFor(one+"/"+one)}})).Accepted&&ModelLayout.For("shad")?.Encode()==layout.Encode(),
            "错误部件实时回退到上一次有效草稿");
        t.Check(session.Apply(new(8,new())).Accepted&&ModelLayout.For("shad")==null&&ModelLayout.For("carrier")==null,"结束试验清空部件覆盖");
        t.Check(sites.All(type=>ModelLayout.For(type)==null),"撤回时恢复未配置的建筑");
        if(art!=null)t.Check(AirframeGeometry.Center("shad",AirPart.Tail)==originalTail&&AirframeGeometry.BodyCenter("shad")==default,"还原真实夜鹰与默认分件质心");
    }

    static void FlightChanges(TestRunner t,GameWorld world,FrontierStudio session,string baseline)
    {
        const string beta="rulesmd.beta.ini";
        const float dt=1f/60;
        var heli=world.Spawn("shad",Scenario.PlayerOwner,91,93,0);
        var jet=world.Spawn("orca",Scenario.PlayerOwner,90,91,0);
        var wing=world.Spawn("orca_cv",Scenario.PlayerOwner,91,91,0);
        var hind=world.Spawn("hind",Scenario.PlayerOwner,88,91,0);
        foreach(string key in new[]{"Enabled","AccelerationSeconds","BrakeSeconds","DriftSeconds","SlideSpeed","SlideDistance","SlideBank","TurnRampSeconds","BobHeight","BobPeriod"})
            t.Check(StudioProtocol.Live(beta,"Drive.shad",key),"允许实时调节 "+key);
        t.Check(!StudioProtocol.Live(beta,"Drive.shad","Unknown"),"忽略未知动力键");
        heli.TakeOff();heli.SetBodyAngle(0);heli.MoveAlong([(138,93),(138,134)]);
        for(int i=0;i<180;i++)heli.Update(dt);
        Vector2 start=new(heli.X,heli.Y);
        float speed=heli.DriveSpeed,loiter=jet.LoiterSeconds;
        string patch=baseline.Replace("Flight.HelicopterReversePauseSeconds=0.3","Flight.HelicopterReversePauseSeconds=0.35")
            .Replace("Flight.HelicopterReverseBrakeSeconds=-1","Flight.HelicopterReverseBrakeSeconds=0")
            .Replace("Flight.TurnRadius=4.5","Flight.TurnRadius=6.25")
            .Replace("[ORCA]","[ORCA]\nLoiterSeconds=17.5")
            .Replace("SlideSpeed=0.5","SlideSpeed=0.25")
            +"\n[Drive.hind]\nEnabled=yes\nAccelerationSeconds=2\n";
        var applied=session.Apply(new(1,new(){{beta,patch}}));
        t.Check(applied.Accepted,applied.Message);
        t.Check(start==new Vector2(heli.X,heli.Y)&&speed==heli.DriveSpeed&&heli.WaypointIndex==0 &&
            heli.TargetX==138 && heli.TargetY==93 && heli.GoalY==134 && heli.State==UnitState.Moving,
            "实时改参保留飞行位置、动量、当前航点及下一航段");
        t.Check(jet.TurnRadius==6.25f && jet.LoiterSeconds==17.5f && !wing.HasDrive && hind.HasDrive,
            "在场飞机切换动力、转弯与返航，舰载机动力仍独立");
        world.OrderMove(heli,70,93);
        for(int i=0;i<20;i++)heli.Update(dt);
        t.Check(new Vector2(heli.X,heli.Y)==start,"已在场夜鹰掉头等待生效");
        for(int i=0;i<3;i++)heli.Update(dt);
        t.Check(heli.X<start.X,"停顿结束自动前飞");
        heli.Stop();
        heli.MoveTo(heli.X,heli.Y+2);
        for(int i=0;i<50;i++)heli.Update(dt);
        t.Check(MathF.Abs(heli.DriveSpeed-heli.Speed*.25f)<.001f,"在场夜鹰采用新的平移速度");
        t.Check(session.Apply(new(2,new())).Accepted && jet.TurnRadius==4.5f && !hind.HasDrive &&
            jet.LoiterSeconds==loiter && heli.State==UnitState.Moving,"清空实时覆盖恢复动力配置和等待时间，保留指令");
        heli.Stop();
        heli.SetBodyAngle(0);
        world.OrderMove(heli,145,heli.Y);
        for(int i=0;i<90;i++)world.Update(dt);
        var east=heli.X;
        world.OrderMoveGroup([heli],70,heli.Y);
        int hold=0;
        for(int i=0;i<120;i++)
        {
            var x=heli.X;
            world.Update(dt);
            if(heli.X==x)hold++;
        }
        t.Check(hold==18 && heli.X<east,"五境前哨还原正式参数后，整队反向停顿 18 个 60 Hz 步长");
        heli.Stop();
        RotorRoute(t,world,heli,dt);
    }

    static void RotorRoute(TestRunner t,GameWorld world,Unit heli,float dt)
    {
        var bend=(X:heli.X+10,Y:heli.Y);
        var goal=(X:bend.X,Y:bend.Y+12);
        world.OrderRoute([heli],[bend,bend,goal],false);
        for(int i=0;i<240 && heli.TargetY==bend.Y;i++)world.Update(dt);
        float entry=heli.DriveSpeed;
        bool active=world.HasTacticalOrder(heli);
        for(int i=0;i<18;i++)world.Update(dt);
        t.Check(active && entry>heli.Speed*.98f && heli.Y-bend.Y>1 && heli.State==UnitState.Moving,
            "五境前哨夜鹰通过重复的直角航点时保留速度并立即改飞");
        for(int i=0;i<240 && world.HasTacticalOrder(heli);i++)world.Update(dt);
        t.Check((heli.X,heli.Y)==goal && heli.State==UnitState.Idle && heli.DriveSpeed==0 && !world.HasTacticalOrder(heli),
            "五境前哨夜鹰只在最终航点停稳并清除计划");
        world.OrderRoute([heli],[bend,(bend.X-10,bend.Y)],false);
        world.OrderMoveGroup([heli],bend.X-10,bend.Y);
        t.Check(!world.HasTacticalOrder(heli) && heli.TargetX==bend.X-10 && heli.Waypoints.Count==1,
            "直接点击原终点时跳过中途航点");
        world.OrderRoute([heli],[bend,goal],false);
        world.Update(dt);
        // Stop cancels the remaining tactical route. Aircraft finish the
        // current leg, unlike ground units that stop in place.
        world.OrderPlayerStop(heli);
        for(int i=0;i<240;i++)world.Update(dt);
        t.Check(bend==(heli.X,heli.Y) && heli.State==UnitState.Idle && !world.HasTacticalOrder(heli),
            "取消飞行计划后只飞完当前一段");
        world.OrderRoute([heli],[goal,bend],false);
        for(int i=0;i<240 && heli.TargetY==goal.Y;i++)world.Update(dt);
        int held=0;
        for(int i=0;i<120;i++)
        {
            var at=(heli.X,heli.Y);
            world.Update(dt);
            if((heli.X,heli.Y)==at)held++;
        }
        Console.WriteLine($"Frontier rotor route reverse hold={held*dt:F3}s return={goal.Y-heli.Y:F3}");
        t.Check(held==18 && heli.Y<goal.Y,"规划航线原路折返仍只停顿 0.3 秒");
        for(int i=0;i<240 && world.HasTacticalOrder(heli);i++)world.Update(dt);
        t.Check((heli.X,heli.Y)==bend && !world.HasTacticalOrder(heli),"折返路线准点收尾");
    }

    static void TestProduction(TestRunner t,GameWorld world,FrontierStudio session,string baseline)
    {
        const string file="rulesmd.beta.ini";
        var owner=Scenario.PlayerOwner;
        var tank=ProductCatalog.Grizzly;
        var factory=world.Structures.First(s=>s.Type==BuildingCatalog.Barracks && s.Owner==owner);
        var defaults=ProductCatalog.All.Select(x=>x.Time).Concat(BuildingCatalog.All.Select(x=>x.BuildSeconds)).ToArray();
        t.Check(StudioProtocol.Live(file,"GTNK","BuildTimeSeconds")&&StudioProtocol.Live(file,"GACNST","DeploySeconds"),"允许工期实时试验");
        string Set(string text,string section,string key,string value)
        {
            var pattern=new Regex(@"(?im)^\["+Regex.Escape(section)+@"\][^\n]*\n");
            string line=key+"="+value+"\n";
            if(!pattern.IsMatch(text))return text+"\n["+section+"]\n"+line;
            var head=pattern.Match(text);
            var tail=text[(head.Index+head.Length)..];
            int end=tail.IndexOf("\n[",StringComparison.Ordinal);
            var body=tail[..(end<0?tail.Length:end+1)];
            return text[..(head.Index+head.Length)]+line+Regex.Replace(body,@"(?im)^"+key+@"\s*=.*\n?","")+tail[body.Length..];
        }
        string patch=baseline;
        foreach(var (id,duration) in new[]{("GTNK","12.5"),("GAPOWR","2.5"),("GAWALL","4.25"),("GAGUN","3.5"),
            ("WARMINER","16.5"),("HARV","10.5"),("ORCA","11"),("ORCA_CV","17.25"),("E1","2")})
            patch=Set(patch,id,"BuildTimeSeconds",duration);
        patch=Set(patch,"GACNST","DeploySeconds","3");
        t.Check(session.Apply(new(5,new(){{file,patch}})).Accepted,"前哨安装工期覆盖");
        t.EqualFloat(12.5f,tank.Time,"单厂秒数不被倍率再次放大");
        t.EqualFloat(12.5f,world.ProductionSecondsFor(owner,tank),"满电工期");
        t.EqualFloat(16.5f,world.ProductionSecondsFor(Scenario.EnemyOwner,ProductCatalog.Harvester),"苏军电脑采矿车使用独立工期");
        t.EqualFloat(10.5f,world.ProductionSecondsFor(owner,ProductCatalog.Harvester),"盟军采矿车使用独立工期");
        t.EqualFloat(17.25f,ProductCatalog.CarrierIntruder.Time,"舰载生产线");
        t.EqualFloat(4.25f,BuildingCatalog.ConcreteWallDef.BuildSeconds,"指定工期已含围墙系数");
        t.EqualFloat(3.5f,BuildingCatalog.GunTurretDef.BuildSeconds,"无原版段的机枪塔");
        var db=BattleRules.Active!;
        t.EqualFloat(25,db.Seconds(700,1.5f,false,.5f,1,12.5f),"低电力仍降速");
        t.EqualFloat(10,db.Seconds(700,1.5f,false,1,2,12.5f),"第二工厂仍加速");
        var plant=BuildingCatalog.PowerPlantDef;
        var power=world.PlaceStructure(plant.Type,owner,20,20,plant.Width,plant.Height,0,false)!;
        t.EqualFloat(2.5f,power.BuildSeconds,"实际电厂施工时长");
        var mcv=world.Spawn("amcv",owner,34,34,2);
        mcv.Deploy();
        int soldiers=world.Units.Count(u=>u.Type=="gi"&&u.Owner==owner);
        t.Check(world.QueueSidebarUnit(factory,"gi"),"前哨兵营下单");
        void Advance(int steps){for(int i=0;i<steps;i++)world.Update(.05f);}
        Advance(20);
        t.Check(power.BuildProgress>.37f&&power.BuildProgress<.43f,"电厂施工一秒进度");
        t.Check(world.ProductionProgress(factory) is >.4f and <.6f,"步兵一秒进度");
        Advance(36);
        t.Check(!power.IsUnderConstruction && world.Units.Count(u=>u.Type=="gi"&&u.Owner==owner)>soldiers,"电厂和步兵完工");
        t.Check(world.Structures.Any(x=>x.Type==BuildingCatalog.ConstructionYard && x.BuildSeconds==3 && x.IsUnderConstruction),"基地展开独立计时");
        t.Check(session.Apply(new(6,new())).Accepted,"重置全部工期");
        t.Check(defaults.SequenceEqual(ProductCatalog.All.Select(x=>x.Time).Concat(BuildingCatalog.All.Select(x=>x.BuildSeconds))),"全目录恢复基准工期");

        // Optional integration check against the desktop panel's generated test snapshot.
        if(Environment.GetEnvironmentVariable("NEX_PANEL_CLOCK_CHECK") is not {} directory)return;
        var rows=File.ReadAllLines(Path.Combine(directory,"expected.tsv")).Select(x=>x.Split('\t')).ToArray();
        void Compare(int column)
        {
            var times=new Dictionary<string,float>(StringComparer.OrdinalIgnoreCase);
            foreach(var p in ProductCatalog.All)
            {
                var a=OriginalUnits.Active!.FindType(p.UnitType)!;
                times[a.Section]=p.Time;
                foreach(var side in new[]{Faction.Allied,Faction.Soviet})
                {
                    var profile=OriginalUnits.Active.FindType(OriginalUnits.Active.Profile(p.UnitType,side))!;
                    if(profile==a)continue;
                    times[profile.Section]=profile.SecondsOverride>0?profile.SecondsOverride:
                        BattleRules.Active!.Seconds(profile.Cost!.Value,profile.BuildTimeMultiplier,infantry:profile.Family=="InfantryTypes");
                }
            }
            foreach(var b in BuildingCatalog.All)times[BattleRules.For(b.Type)?.Id??b.Type]=b.BuildSeconds;
            foreach(string id in new[]{"GACNST","NACNST"})
                times[id]=ProductionClock.Read(BattleRules.Active!.Row(id)["DeploySeconds"]) is >0 and var n?n:ProductionClock.DeployAnimation-ProductionClock.DeploySkip;
            t.Equal(times.Count,rows.Length,"面板与引擎计时项数量");
            foreach(var row in rows)t.EqualFloat(float.Parse(row[column],System.Globalization.CultureInfo.InvariantCulture),times[row[0]],row[0]+" 面板工期对照 "+column);
        }
        Compare(2);
        t.Check(session.Apply(new(7,new(){{file,File.ReadAllText(Path.Combine(directory,file))}})).Accepted,"前哨读取调试台全量工期副本");
        Compare(3);
        t.Check(session.Apply(new(8,new())).Accepted,"全量工期试验重置");
    }
}
#endif
