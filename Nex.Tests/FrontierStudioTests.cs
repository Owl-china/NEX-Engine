#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        var anchors=Read(beta)+"\n[ModelLayout]\ngtnk=T:0.25,0.1,0.15/R:0.3,0,0.06\ncarrier=H:0.42,0.2,0.35|-0.5,0,0.42\n";
        var seats=Change(art,"CARRIER","VoxelDeckPad0","1.22,-0.13,0.55");
        var setup=draft.Apply(new(4,new(){{beta,anchors},{art,seats}}));
        t.Check(setup.Accepted,setup.Message);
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
        t.Check(originals.All(x=>File.ReadAllBytes(PathOf(x.Key)).SequenceEqual(x.Value)),"正式文件未改变");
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
                        BattleRules.Active!.Seconds(profile.Cost!.Value,profile.BuildTimeMultiplier);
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
