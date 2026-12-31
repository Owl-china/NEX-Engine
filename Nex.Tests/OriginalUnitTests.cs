#if NEX_BETA
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Nex.App;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static class OriginalUnitTests
{
    public static void Run(TestRunner t)
    {
        var dir = Environment.GetEnvironmentVariable("RA2_DIR");
        using var assets = dir != null && File.Exists(Path.Combine(dir,"ra2.mix")) ? Ra2AssetLibrary.Open(dir) : null;
        Ra2Game.LoadRules(assets);
        var db = OriginalUnits.Active ?? throw new InvalidOperationException("Beta 原版单位表未安装");
        var actors = db.Entries.Where(u=>!u.Variant).ToArray();
        t.Equal(133, actors.Length, "非尤里实体总数");
        t.Equal(56, actors.Count(u=>u.Family=="InfantryTypes"), "步兵、平民、动物");
        t.Equal(67, actors.Count(u=>u.Family=="VehicleTypes"), "载具、舰船、旋翼机");
        t.Equal(10, actors.Count(u=>u.Family=="AircraftTypes"), "固定翼与飞行子体");
        t.Equal(3, db.Entries.Count(u=>u.Variant && u.Family=="AircraftTypes"), "两种舰载机和一款陆基战机继承基础数据");
        t.Equal(ProductCatalog.RaptorType,MapScenario.EngineName("F22"),"地图 F22 对应独立战机");
        foreach (string code in "YURI YURIPR YENGINEER INIT BRUTE VIRUS SLAV YDOG YADOG LTNK YHVR PCV SMIN SMON YTNK TELE CAOS BSUB MIND DISK CMISL YDUM APACHE DeathDummy".Split(' '))
            t.Check(db.Excluded(code) && db.FindCode(code)==null && db.FindType(code)==null, code+" 未登记为单位");
        t.Check(WeaponRules.Get("SuperMindControl") == null && WeaponRules.Get("MindControl") != null,
            "旧表不加载尤里专属远程武器，保留心灵突击队的共享武器");
        t.Check(!db.Sections["Special"].ContainsKey("Side"),"占位弹头不导入同名阵营资料");
        t.Check(WarheadRules.Get("Virus")!=null && InfantryRules.Get("VIRUS")==null, "同名 IFV 弹头没有引入尤里步兵");
        t.Equal("gtnk", MapScenario.EngineName("MTNK"), "原版灰熊映射");
        t.Equal("mtnk", MapScenario.EngineName("APOC"), "原版天启映射");
        t.Equal("harv", MapScenario.EngineName("CMIN"), "原版超时空采矿车映射");
        t.Equal("warminer", MapScenario.EngineName("HARV"), "原版武装采矿车映射");
        t.Equal("horv",Ra2Game.UnloadModel(db,"warminer")??"","武装采矿车按 UnloadingClass 查找卸货车身");
        if(assets!=null)
        {
            var media=new MediaRules(assets.Media);
            foreach(var (code,image) in new[]{("HARV","harv"),("HORV","horv"),("CMIN","cmin")})
                t.Check(media.Items.Any(item=>item.Id==code && item.Image==image) && assets.Contains(image+".vxl"),
                    code+" 车型对应独立的体素资源");
            t.Check(assets.Contains("harvtur.vxl"),"武装矿车原版炮塔");
        }
        Wildlife(t,db);
        foreach (var u in db.Entries.Where(u=>InfantryRules.Get(u.Type)?.Wildlife!=true))
        {
            var raw=u.Original;
            var row=u.Effective;
            string id=u.Id;
            var stats=u.Type==ProductCatalog.RaptorType ? row : raw;
            float Number(string field) => float.Parse(stats[field], CultureInfo.InvariantCulture);
            t.Check(!raw.Keys.Any(k=>k.StartsWith("JumpJet",StringComparison.OrdinalIgnoreCase) ||
                k.Equals("Locomotor",StringComparison.OrdinalIgnoreCase)),id+" 不用旧运动控制器");
            var world=new GameWorld(32,32);
            var a=world.SpawnProfile(u.Type,0,12,12,1);
            t.Equal(u.Type,a.ProfileType,id+" 精确生成");
            t.Equal(u.Family!="InfantryTypes",a.IsVehicle,id+" 规则家族");
            t.EqualFloat(Number("Strength"),a.MaxHp,id+" 原版生命");
            t.EqualFloat(Number("Sight"),FogOfWar.SightRadiusForUnit(u.Type),id+" 视野含零视野");
            float speed=Math.Min(255,(int)Number("Speed")*256/100)*45f/256f;
            t.EqualFloat(speed,UnitRules.Get(u.Type)?.Speed ?? InfantryRules.Get(u.Type)!.Speed,id+" 原版速度换算");
            t.Equal(int.Parse(row["Armor"]),a.ArmorTier,id+" 护甲列");
            t.Check(a.Ability!=null,id+" 能力表");
            foreach (var (key,sound) in new (string,string?)[]{
                ("VoiceSelect",UnitSounds.Select(u.Type)), ("VoiceMove",UnitSounds.Move(u.Type)),
                ("VoiceAttack",UnitSounds.Attack(u.Type)), ("DieSound",UnitSounds.Death(u.Type)),
                ("MoveSound",UnitSounds.MoveLoop(u.Type)) })
                if (raw.TryGetValue(key,out var cue) && cue.Length>0) t.Equal(cue,sound,id+" "+key);
            t.Equal(row.TryGetValue("Primary",out var first) ? first : null,a.WeaponName,id+" 武器无旧表串入");
            if (a.WeaponName is {} weapon)
                t.Check(WeaponRules.Get(weapon)!=null, id+" 主武器引用 "+weapon);
            else
                t.EqualFloat(0,a.AttackDamage,id+" 无武器不出现通用火力");
            if (raw.TryGetValue("Passengers",out var capacity))
                t.Equal(int.Parse(capacity),a.CargoCapacity,id+" 载员容量");
            if (stats.TryGetValue("Cost",out var price) && ProductCatalog.Get(u.Type) is {} product)
                t.Equal(int.Parse(price),product.Cost,id+" 原版价格");
        }

        string folder=Path.Combine(AppContext.BaseDirectory,"rules");
        var snapshot=File.ReadAllText(Path.Combine(folder,"OriginalUnits.beta.ini"));
        var local=File.ReadAllText(Path.Combine(folder,"rulesmd.beta.ini"));
        var sections=UnitRules.ParseSections(snapshot);
        foreach (string id in sections["OriginalWeaponTypes"].Values)
        {
            var w=WeaponRules.Get(id);
            t.Check(w!=null && WarheadRules.Get(w.Warhead)!=null && ProjectileRules.Get(w.Projectile)!=null,
                id+" 主副、驻军、精英、死亡与分裂武器的弹体和弹头");
        }
        foreach (var id in sections["OriginalWarheadTypes"].Values)
            t.Check(WarheadRules.Get(id)!=null,id+" 弹头");
        foreach (var id in sections["OriginalProjectileTypes"].Values)
            t.Check(ProjectileRules.Get(id)!=null,id+" 弹体");
        Raptor(t);
        Combat(t);
        Garrison(t);
        Production(t);
        Siege(t);
        Detonation(t);
        try
        {
            var edited=OriginalUnits.Compose(snapshot,local+
                "\n[GTNK] ; local\nStrength=777\nCost=123\nVoiceSelect=TestSelect\n[GTNK]\nSight=11\n[SHAD]\nFlightAltitude=6.75\n"+
                "[TerrorBomb]\nDamage=99\nRange=1.25\n[TerrorBombWH]\nCellSpread=3\n");
            edited.Install();
            UnitRules.LoadFromSections(edited.Sections);
            InfantryRules.LoadFromSections(edited.Sections);
            WeaponRules.LoadFromSections(edited.Sections);
            WarheadRules.LoadFromSections(edited.Sections,WeaponRules.ReferencedWarheads);
            var w=new GameWorld(32,32);
            var tank=w.Spawn("gtnk",0,12,12,1);
            t.Equal("TestSelect",UnitSounds.Select(w.VoiceTypeOf(tank)),"本地声音覆盖原始事件");
            t.EqualFloat(777,tank.MaxHp,"重复段仅覆盖同名键");
            t.EqualFloat(11,FogOfWar.SightRadiusForUnit("gtnk"),"后段视野生效");
            t.Equal(123,ProductCatalog.Grizzly.Cost,"目录价格随局内规则重载");
            t.EqualFloat(6.75f,w.Spawn("shad",0,3,3,1).FlightAltitude,"NEX 悬停高度可配置");
            var bomb=w.Spawn("terror",0,10,10,1);
            t.Check(bomb.DeathExplosionDamage==99 && bomb.DeathExplosionRadius==3 && bomb.AttackRange==1.25f,
                "原版武器修改同时传递给攻击与阵亡爆炸");
        }
        finally { Ra2Game.LoadRules(assets); }
        t.EqualFloat(225,new GameWorld(32,32).Spawn("terror",0,6,6,1).DeathExplosionDamage,"规则重载清除临时爆炸设置");
        t.Equal(700,ProductCatalog.Grizzly.Cost,"恢复目录价格");
    }

    private static void Combat(TestRunner t)
    {
        var w=new GameWorld(48,48);
        var miner=w.Spawn("harv",1,15,15,1);
        var unarmed=w.Spawn("harv",0,6,6,1);
        t.Check(UnitSounds.Select(w.VoiceTypeOf(miner))=="WarMinerSelect" &&
            UnitSounds.Select(w.VoiceTypeOf(unarmed))=="ChronoMinerSelect","采矿车分别使用实际原版语音");
        t.Check(AlliedPresentation.Active.Field("HARV","VoiceSelect")=="WarMinerSelect" &&
            AlliedPresentation.Active.Field("CMIN","VoiceSelect")=="ChronoMinerSelect","表现资料按原始段名分离");
        t.Check(miner.Type=="harv" && miner.ProfileType=="warminer" && miner.WeaponName=="20mmRapid" &&
            unarmed.Type=="harv" && unarmed.WeaponName==null,"采矿共用入口按阵营取武器");
        t.Check(w.Spawn("engineer",1,25,25,1).ProfileType=="sengineer" &&
            w.Spawn("adog",1,24,25,1).WeaponName=="BadTeeth","苏军工程师和军犬独立资料");
        t.Check(w.HarvestVoice(miner,false)=="WarMinerHarvest" && w.HarvestVoice(miner,true)=="WarMinerMove" &&
            w.HarvestVoice(unarmed,false)=="ChronoMinerHarvest" && w.HarvestVoice(unarmed,true)=="ChronoMinerReturn",
            "采矿和交货按各自原版事件回应");
        t.Check(w.AttackVoice(w.Spawn("engineer",0,4,34,1),true)=="EngAllAttackCommand" &&
            w.AttackVoice(w.Spawn("engineer",1,32,9,1),true)=="EngSovAttackCommand","两阵营工程师占领回应");
        w.OrderAttack(new[]{miner},unarmed);
        w.OrderAttack(new[]{unarmed},miner);
        t.Check(miner.Target==unarmed && unarmed.Target==null,"仅武装矿车接受攻击命令");
        var aa=w.Spawn("flakt",1,23,23,1);
        var heli=w.Spawn("shad",0,22,23,1);
        t.Check(heli.IsAircraft && heli.IsHelicopter && heli.InfiniteAmmo && heli.FlightAltitude==3.5f,
            "直升机使用原生悬停与弹仓");
        t.Check(aa.UsesAntiAirWeapon(heli) && aa.AntiAirName=="FlakGuyAAGun" && aa.WeaponName=="FlakGuyGun",
            "防空步兵副武器独立于地面武器");
        t.Check(!aa.UsesAntiAirWeapon(miner),"打地面不切防空");
        var v3=w.Spawn("v3",1,30,20,1);
        var dread=w.Spawn("dred",1,32,22,1);
        t.Check(v3.AttackDamage==200 && v3.AttackRange==18 && v3.Warhead?.Name=="V3WH" && !v3.CanLaunchAsw,
            "V3 使用原版载荷而非虚拟发射器伤害");
        t.Check(dread.AttackDamage==300 && dread.AttackRange==25 && dread.SalvoCount==2 &&
            dread.Warhead?.Name=="DMISLWH" && !dread.CanLaunchAsw,"无畏级使用弹头载荷和原版双发");
        t.Check(w.Spawn("dest",0,19,19,1).CanLaunchAsw,"保留驱逐舰反潜子机");
        var vehicle=w.Spawn("mtnk",1,38,38,1);
        t.Check(vehicle.WeaponName=="120mmx" && vehicle.AntiAirName=="MammothTusk","天启火炮及防空导弹");
        t.Check(w.Spawn("v3rocket",1,32,34,1).ArmorTier==11 && WarheadRules.Get("AP")?.Verses.Length==11,
            "特殊护甲与完整弹头倍率");
    }

    private static void Raptor(TestRunner t)
    {
        var world=new GameWorld(64,64){PlayerFaction=Faction.Allied};
        var port=world.PlaceStructure(BuildingCatalog.Airfield,0,16,28,3,2,0)!;
        world.AddCredits(0,5000);
        t.Check(world.EnqueueProduction(port,ProductCatalog.RaptorType),"盟军机场可下单 F-22");
        Unit? plane=null;
        for(int i=0;i<3600 && plane==null;i++)
        {
            world.Update(1f/30);
            plane=world.Units.FirstOrDefault(u=>u.Type==ProductCatalog.RaptorType);
        }
        t.Check(plane is {IsAircraft:true, IsAirborne:false, MaxHp:185, GroundAmmo:1, AirAmmo:4}
            && plane.HomeAirfieldId==port.Id,"F-22 停靠母机场，携带 1 发对地弹、4 发对空弹");
        if(plane==null)return;
        var rules=UnitRules.Get(plane.Type)!;
        t.Check(rules.Speed>UnitRules.Get("beag")!.Speed && rules.Speed>UnitRules.Get("orca")!.Speed
            && rules.PrimaryWeapon==UnitRules.Get("orca")!.PrimaryWeapon
            && rules.SecondaryWeapon==UnitRules.Get("beag")!.SecondaryWeapon,"F-22 更快，复用入侵者对地和黑鹰对空武器");
        var surface=world.Spawn("htnk",1,32,24,0,5000);
        world.OrderAttack([plane],surface);
        for(int i=0;i<900 && plane.GroundAmmo>0;i++)world.Update(1f/30);
        t.Check(plane is {GroundAmmo:0, AirAmmo:4, IsAirborne:true},"F-22 对地打击后保留制空弹量");
        var air=world.Spawn("zep",1,42,25,0,5000);
        air.TakeOff();
        for(int i=0;i<90 && air.Altitude<2.5f;i++)world.Update(1f/30);
        world.OrderAttack([plane],air);
        for(int i=0;i<1950 && plane.AirAmmo>0;i++)world.Update(1f/30);
        t.Check(plane.AirAmmo==0,"F-22 完成四发空中拦截");
        for(int i=0;i<2250 && (plane.IsAirborne || plane.Ammo<5);i++)world.Update(1f/30);
        t.Check(plane is {GroundAmmo:1,AirAmmo:4,IsAirborne:false} && plane.HomeAirfieldId==port.Id,
            "F-22 用尽两类弹药后自动返回机场补满");
    }

    private static void Production(TestRunner t)
    {
        t.EqualFloat(43.2f,ProductCatalog.Grizzly.Time,"灰熊原版造价×倍率后每步 12 帧");
        t.EqualFloat(46.8f,ProductCatalog.Rhino.Time,"犀牛原版造价×倍率后每步 13 帧");
        foreach (var (id,lab) in new[]{("tany",BuildingCatalog.BattleLab),("boris",BuildingCatalog.SovietBattleLab)})
        {
            var w=new GameWorld(48,48){PlayerFaction=id=="boris"?Faction.Soviet:Faction.Allied};
            string barracks=id=="boris"?BuildingCatalog.SovietBarracks:BuildingCatalog.Barracks;
            var first=w.PlaceStructure(barracks,0,6,6,3,3,0)!;
            var second=w.PlaceStructure(barracks,0,15,6,3,3,0)!;
            w.PlaceStructure(lab,0,24,6,3,3,0);
            w.AddCredits(0,5000);
            t.Check(w.EnqueueProduction(first,id) && !w.EnqueueProduction(second,id),id+" 全部兵营共用一个生产上限");
            w.CancelProduction(0,id);
            var hero=w.Spawn(id,0,11,16,1);
            t.Check(!w.EnqueueProduction(second,id),id+" 已在场不重复生产");
            w.DamageUnit(hero,hero.MaxHp);
            t.Check(w.EnqueueProduction(second,id),id+" 阵亡释放上限");
        }
        foreach (var side in new[]{Faction.Allied,Faction.Soviet})
        {
            bool road=side==Faction.Soviet;
            var w=new GameWorld(40,40) { PlayerFaction=side };
            w.AddOreField(26,26,1,500);
            var truck=w.Spawn("harv",0,26.5f,26.5f,1);
            int before=w.Credits;
            int capacity=road?40:20;
            t.Equal(capacity,GameWorld.HarvesterCapacity(truck),side+" 原版仓容");
            t.Equal(road,SkillCatalog.Supports(truck,SkillCommand.Attack),side+" 矿车攻击命令");
            w.OrderHarvest(truck,26,26);
            for(int i=0;i<600 && w.HarvesterCargoOf(truck)<capacity;i++)w.Update(1f/30);
            t.Equal(capacity,w.HarvesterCargoOf(truck),side+" 实际采满仓容");
            var site=w.PlaceStructure(road?BuildingCatalog.SovietRefinery:BuildingCatalog.Refinery,0,5,5,4,3,0)!;
            w.Update(1f/30);
            t.Equal(!road,w.IsUnloadingAt(site),side+" 仅超时空矿车直接返回精炼厂");
            bool unload=false;
            for(int i=0;i<1300 && w.Credits==before;i++)
            {
                w.Update(1f/30);
                unload|=w.IsUnloadingAt(site);
            }
            t.Check(unload && w.Credits>before,side+" 自动选择本方精炼厂并交货");
        }
    }

    private static void Siege(TestRunner t)
    {
        var w=new GameWorld(48,48);
        var gun=w.Spawn("schp",0,12,12,1);
        var target=w.SpawnProfile("harv",1,20,12,1,2000);
        t.Equal("SeigeChopperAttackAir",w.AttackVoice(gun),"武装直升机飞行武器回应");
        gun.TakeOff();
        for(int i=0;i<200 && gun.Altitude<3.9f;i++)w.Update(1f/30);
        t.Check(gun.IsAirborne && gun.WeaponName=="BlackHawkCannon" && gun.ToggleHelicopterLanding(),"武装直升机悬停并切入手动降落");
        for(int i=0;i<350 && !gun.IsManualLanded;i++)w.Update(1f/30);
        t.Check(gun.IsLandedArtillery && !gun.IsAirTarget && gun.WeaponName=="160mm" && gun.AttackRange==12,
            "部署到地面自动使用原版副炮");
        t.Equal("SeigeChopperAttackLand",w.AttackVoice(gun),"武装直升机落地炮击回应");
        w.OrderAttack(new[]{gun},target);
        for(int i=0;i<120 && target.Hp==target.MaxHp;i++)w.Update(1f/30);
        t.Check(gun.IsLandedArtillery && target.Hp<target.MaxHp && gun.Altitude==0,"落地开炮不会自动起飞");
        target.SetPosition(35,12);
        float x=gun.X,y=gun.Y;
        for(int i=0;i<30;i++)w.Update(1f/30);
        t.Check(gun.X==x && gun.Y==y && gun.IsLandedArtillery,"落地炮架不滑行追击");
        t.Check(gun.ToggleHelicopterLanding() && gun.WeaponName=="BlackHawkCannon" && gun.IsAirTarget,
            "再次起飞恢复机炮");
    }

    private static void Garrison(TestRunner t)
    {
        foreach(var (type,normal,elite) in new[] { ("gi","UCPara","UCElitePara"), ("cons","UCM1Carbine","UCEliteM1Carbine") })
        foreach (bool promoted in new[] { false,true })
        {
            var w=new GameWorld(40,40);
            var def=BuildingCatalog.Get(BuildingCatalog.SovietBunker);
            var site=w.PlaceStructure(BuildingCatalog.SovietBunker,0,11,10,def.Width,def.Height,0)!;
            var infantry=w.SpawnProfile(type,0,5,10.5f,1);
            if(promoted) for(int k=0;k<Unit.EliteKillCount;k++) infantry.RegisterKill();
            w.OrderAttack(new[]{infantry},site);
            for(int i=0;i<150 && !infantry.IsLoaded;i++) w.Update(1f/30);
            string expected=promoted ? elite : normal;
            t.Check(infantry.IsLoaded && w.GarrisonSize(site)==1,expected+" 驻军入楼");
            var target=w.Spawn("smcv",1,15,10.5f,1);
            Shell? fired=null;
            for(int i=0;i<100 && fired==null;i++)
            {
                w.Update(1f/240);
                fired=w.Shells.FirstOrDefault(s=>s.Shooter==infantry && s.Target==target);
            }
            var weapon=WeaponRules.Get(expected)!;
            // OccupyDamageMultiplier=1.2；军衔已用于选择枪械，开火主体是建筑。
            int expectedDamage=expected switch { "UCPara"=>36,"UCElitePara"=>48,"UCM1Carbine"=>24,_=>36 };
            t.Check(fired!=null && fired.FiredWeapon==expected && fired.Damage==expectedDamage &&
                fired.Warhead?.Name==weapon.Warhead,expected+" 驻军武器使用 YR 建筑乘数，不重复乘个人经验");
        }
    }

    private static void Wildlife(TestRunner t,OriginalUnits db)
    {
        var animals=db.Entries.Where(u=>InfantryRules.Get(u.Type)?.Wildlife==true).ToArray();
        t.Equal(23,animals.Length,"中立动物步兵种类");
        string art=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"rules","artmd.ini"));
        InfantryArtRules.LoadFromIni(art);
        using var json=System.Text.Json.JsonDocument.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory,"Assets","Wildlife","species.json")));
        var world=new GameWorld(32,32);
        var gi=world.Spawn("gi",0,10,10,1);
        world.Fog.FullVisibility=true;
        world.Fog.Recompute(world,gi.Owner);
        int actions=0;
        foreach(var a in animals)
        {
            var u=world.SpawnProfile(a.Type,GameWorld.NeutralOwner,11,10,1);
            t.Check(a.Family=="InfantryTypes" && UnitCatalog.IsInfantry(a.Type) && !u.IsVehicle &&
                u.Owner==-1 && u.IsWildlife && u.Selectable && u.AttackDamage==0 && u.WeaponName==null &&
                gi.CanTargetUnit(u) && !u.CanTargetUnit(gi) && ProductCatalog.Get(a.Type)==null,a.Id+" 中立且不可生产");
            t.EqualFloat(float.Parse(a.Effective["Strength"],CultureInfo.InvariantCulture),u.MaxHp,a.Id+" 生命值");
            t.EqualFloat(InfantryRules.Get(a.Type)!.Speed,u.Speed,a.Id+" 行进速度");
            var image=InfantryArtRules.ImageFor(a.Type);
            var clips=json.RootElement.EnumerateArray().Single(k=>k.GetProperty("Atlas").GetString()==image)
                .GetProperty("Clips").EnumerateArray().ToArray();
            var standard=InfantryArtRules.SequencesFor(a.Type);
            t.Check(InfantryArtRules.TryAction(a.Type,"Idle",out var idle) && standard.Ready==idle &&
                InfantryArtRules.TryAction(a.Type,"Fall",out var fall) && standard.Die1==fall && standard.Die2==fall &&
                InfantryArtRules.TryAction(a.Type,image is "Mallard" or "FishSchool" ? "Swim" : "Walk",out var gait)
                && standard.Walk==gait,a.Id+" 通用步兵序列引用动物动作");
            int offset=0,frames=clips.Sum(c=>c.GetProperty("Count").GetInt32());
            WildlifeInteraction(t,world,u,gi,image,frames);
            foreach(var c in clips)
            {
                var name=c.GetProperty("Tag").GetString()!;
                int count=c.GetProperty("Count").GetInt32();
                t.Check(InfantryArtRules.TryAction(a.Type,name,out var seq) &&
                    seq==new InfantrySequence(offset,count,frames),a.Id+" "+name+" 动作帧");
                offset+=count;
                actions++;
            }
        }
        t.Equal(343,actions,"完整动物动作表");
        world.Update(.1f);
        t.Check(world.AllUnits.Count()==24 && world.NeutralInfantry.Count==23 && world.Units.Count==1 &&
            gi.Target==null && !world.HasUnitAt(11,10),"动物不触发警戒攻击，不占用作战位置");
        foreach(var u in world.NeutralInfantry.ToArray())world.RemoveNeutralInfantry(u);
        t.Check(world.NeutralInfantry.Count==0 && world.SelectedUnits.Count==0,"清理中立动物及选择无残留");
        var fox=db.FindCode("NXREDFOX")!;
        try
        {
            InfantryRules.LoadFromIni("[NXREDFOX]\nStrength=1000\nTargetable=no");

            var body=world.SpawnProfile(fox.Type,GameWorld.NeutralOwner,17,16,1);
            t.Check(!gi.CanTargetUnit(body) && body.Selectable,"关闭点名后仍能选中动物");
            t.EqualFloat(1000,body.Hp,"修改动物 INI 后按新生命值生成");
            var bomb=world.Spawn("terror",0,16,16,1);
            world.DamageUnit(bomb,bomb.MaxHp);
            float damage=225*.75f*body.DamageMultiplierFor(bomb.DeathExplosionWarhead);
            t.EqualFloat(1000-damage,body.Hp,"中立步兵受到一次衰减后的爆炸伤害");
            world.DamageUnit(body,body.Hp);
            t.Check(body.IsDead,"中立动物用步兵生命值判死");
            InfantryArtRules.LoadFromIni("[NXREDFOX]\nImage=RedFox\nSequence=Custom\n[Custom]\nIdle=2,3,6");
            t.Check(InfantryArtRules.TryAction(fox.Type,"Idle",out var seq) && seq==new InfantrySequence(2,3,6)
                && !InfantryArtRules.TryAction(fox.Type,"Fall",out _),"动物动作覆盖无旧表残留");
        }
        finally
        {
            InfantryRules.LoadFromSections(db.Sections);
            InfantryArtRules.LoadFromIni(art);
        }
    }

    private static void WildlifeInteraction(TestRunner t,GameWorld world,Unit animal,Unit gi,string image,int frames)
    {
        t.Check(world.GetUnit(animal.Id)==animal && world.GetUnit(-1)==null,image+" 实体编号");
        var frame=new UnitPickFrame();
        var hits=new System.Collections.Generic.HashSet<Unit>();
        foreach(var sheet in new[]{"far","near0"})
        {
            var file=Path.Combine(AppContext.BaseDirectory,"Assets","Wildlife",image+"."+sheet+".nxa");
            using var atlas=new WildlifeAtlas(file,frames,UnitPickRules.Active);
            var pose=atlas.Project(0,100,100,sheet=="far"?1:2);
            frame.Begin(world);
            atlas.Register(frame,animal,pose);
            var found=false;
            for(int y=(int)pose.Y;y<=pose.Y+pose.H&&!found;y++)
            for(int x=(int)pose.X;x<=pose.X+pose.W;x++)
                if(frame.Pick(world,gi.Owner,x,y,0)==animal){found=true;break;}
            t.Check(found && frame.Pick(world,gi.Owner,1,1,0)==null,image+" "+sheet+" 点击实体帧");
            frame.CollectBox(world,gi.Owner,hits,5,5,195,195);
            t.Check(hits.SetEquals(new[]{animal}),image+" 可框选");
            world.SelectMany(hits);
            t.Check(world.IsSelected(animal),image+" 进入选择队列");
            frame.Sprite(gi,new Nex.Engine.PixelCoverage(1,1,new byte[]{255,255,255,255}),15,15,5,5);
            frame.CollectBox(world,gi.Owner,hits,5,5,195,195);
            t.Check(hits.SetEquals(new[]{gi}),image+" 混合框选优先己方");
        }
        // Exercise the actual order and projectile chain in isolation, including neutral negative IDs.
        var battle=new GameWorld(32,32);
        battle.Fog.FullVisibility=true;
        var shooter=battle.Spawn("gi",0,12,12,1);
        var victim=battle.SpawnProfile(animal.ProfileType,GameWorld.NeutralOwner,14,12,1);
        battle.Select(victim);
        battle.OrderAttack(new[]{shooter},victim);
        t.Check(shooter.Target==victim && battle.AttackFlashOf(victim)>0,image+" 接受步兵攻击指令及闪光反馈");
        for(int i=0;i<1800 && !victim.IsDead;i++)battle.Update(1f/30);
        t.Check(victim.IsDead && !victim.Selectable && !battle.IsSelected(victim) && shooter.Kills==0,
            image+$" 实弹击杀后自动取消选中，无刷击杀 HP={victim.Hp} kills={shooter.Kills}");
        battle.RemoveNeutralInfantry(victim);
        t.Check(battle.GetUnit(victim.Id)==null,image+" 清除死亡编号");
    }

    private static void Detonation(TestRunner t)
    {
        var parsed=UnitRules.ParseSections("[TERROR]\nPrimary=TerrorBomb\n[YURI] ; comment\nPrimary=MindControl\n[YURIPR] // comment\nPrimary=SuperMindControl\n[broken ;]\nC4=yes");
        t.Check(parsed["TERROR"]["Primary"]=="TerrorBomb" && parsed["YURI"]["Primary"]=="MindControl" &&
            parsed["YURIPR"]["Primary"]=="SuperMindControl" && !parsed["YURIPR"].ContainsKey("C4"),
            "带注释及损坏的段名截断上一节");
        var w=new GameWorld(48,48);
        var u=w.Spawn("terror",0,10,10,1);
        var target=w.SpawnProfile("harv",1,18,10,1,2000);
        target.CanRetreat=false;
        t.Check(u.WeaponName=="TerrorBomb" && u.MaxHp==75 && u.AttackRange==1.5f && u.AttackDamage==225 &&
            !u.HasC4 && !u.IsMindController && !u.IsInfiltrator && !u.CanPromote,"恐怖分子没有继承其他单位技能");
        t.Check(u.DeathExplosionWarhead?.Name=="TerrorBombWH" && u.DeathExplosionRadius==2,
            "恐怖分子阵亡武器继承相同弹头");
        w.OrderAttack(new[]{u},target);
        for(int i=0;i<15;i++)w.Update(1f/30);
        t.Check(!u.IsDead && target.Hp==target.MaxHp && w.Shells.All(s=>s.Shooter!=u),"接近途中无远程攻击");
        for(int i=0;i<240 && !u.IsDead;i++)w.Update(1f/30);
        var distance=u.ContactDistance(target);
        t.Check(u.IsDead && distance<=1.5f && target.Hp<target.MaxHp && w.Shells.All(s=>s.Shooter!=u),
            "接触后自爆且无第二枚炮弹");
        float expected=225*(1-distance*.5f/2)*target.DamageMultiplierFor(u.DeathExplosionWarhead);
        t.Check(Math.Abs(target.MaxHp-target.Hp-expected)<.002f,"攻击爆炸只算一次并按距离衰减");
        t.Check(!u.TryConsumeDeathExplosion(out _,out _,out _),"死亡爆炸已消费");
        var w2=new GameWorld(48,48);
        var b=w2.Spawn("terror",0,10,10,1);
        var victim=w2.SpawnProfile("harv",1,12,10,1,1000);
        var air=w2.Spawn("shad",1,10,10,1);
        w2.DamageUnit(b,b.Hp);
        w2.DamageUnit(b,b.MaxHp);
        t.EqualFloat(1000-225*.5f*.5f,victim.Hp,"被击毙时在爆炸边界只结算一次，含中甲修正");
        t.EqualFloat(air.MaxHp,air.Hp,"地面自爆不会炸伤飞机");
        var w3=new GameWorld(48,48);
        var truck=w3.Spawn("dtruck",0,9.5f,10.5f,1);
        var site=w3.PlaceStructure(BuildingCatalog.Barracks,1,10,10,3,3,0)!;
        float prior=site.Hp;
        w3.OrderAttack(new[]{truck},site);
        for(int i=0;i<120 && !truck.IsDead;i++)w3.Update(1f/30);
        t.Check(truck.IsDead && site.Hp<prior && truck.DeathExplosionRadius==8,"自爆卡车按建筑边界接触并伤害建筑");
    }
}
#endif
