using Nex.Core;
using System.Globalization;

namespace Nex.Tools;

static class Tuning
{
    public static readonly Dictionary<string,string> Titles=new(Store.Eq)
    {
        ["LavaDamage"]="岩浆伤害",
        ["LavaTracks"]="载具拖浆",
        ["LavaFlow"]="岩浆流场",
        ["VolcanicRocks"]="飞石物理",
        ["SummitSnow"]="山顶积雪",
        ["ImpactShake"]="屏幕震动",
        ["FlightAltitude"]="巡航高度（格）",["JetHeight"]="喷气背包高度（格）",["ROT"]="转向系数",["TurretRot"]="炮塔转向系数",
        ["IdleTurretRot"]="待机炮塔转向系数",["CollisionScale"]="碰撞体缩放",["FootprintWidth"]="占地宽（格）",["FootprintLength"]="占地长（格）",
        ["ArriveRadius"]="到达半径（格）",["BombRunDistance"]="投弹脱离距离（格）",["BombReleaseCone"]="投弹锥角（弧度）",
        ["LoiterSeconds"]="盘旋等待（秒）",["RollingTurnDegrees"]="行进转向角（度）",["TurnWhileMoving"]="边转向边前进",
        ["Helicopter"]="旋翼悬停模式",["Aircraft"]="空中单位",["FramesPerSecond"]="运动帧率（帧/秒）",
        ["FireOnMove"]="行进开火",["FireWindup"]="开火前摇（秒）",["FireRecovery"]="开火后摇（秒）",
        ["DamageSmokeTime"]="受损冒烟（秒）",["Regeneration"]="生命恢复",["SupportBuilding"]="支援建筑",
        ["CargoDoorOffset"]="舱门偏移",["CargoDoor"]="舱门布局",["CushionWash"]="气垫尾流",["AirAmmo"]="对空弹药",
        ["FireShake"]="射击震动幅度",["FireShakeTime"]="射击震动（秒）",["ShowInfiniteAmmo"]="显示无限弹药",
        ["Motion.Skills"]="单位位移技能",["Motion.Impacts"]="命中位移",["Motion.Interceptors"]="自动拦截",["Motion.Projectiles"]="弹体轨迹绑定",
        ["ScatterTargets"]="防空分射目标数",["CanPassiveAcquire"]="自动搜寻目标",["IsSelectableCombatant"]="按战斗单位选取",["RamsTargets"]="撞击目标",
        ["PreventAttackMove"]="禁止攻击移动",["DeployedCrushable"]="部署后可被碾压",["OmniCrushResistant"]="抵抗强力碾压",
        ["UnitPicking"]="单位点选",["HvaUnitsPerVoxel"]="模型动画平移",["EdgePixels"]="点选容差（像素）",["FootShadowIndex"]="脚影色板索引",
        ["ORCA_CV"]="舰载入侵者",["BEAG_CV"]="舰载黑鹰"
    };
    public static bool IsMotion(Field f)=>f.Section.StartsWith("Motion.") || f.Key.StartsWith("Motion.");
    public static bool IsMovement(Field f)=>IsMotion(f)||f.OptionalFlight||f.Key.StartsWith("Flight.")||
        f.Key is "FlightAltitude" or "JetHeight" or "ROT" or "TurretRot" or "IdleTurretRot" or "CollisionScale" or
        "FootprintWidth" or "FootprintLength" or "ArriveRadius" or "BombRunDistance" or "BombReleaseCone" or "LoiterSeconds" or
        "RollingTurnDegrees" or "TurnWhileMoving" or "Helicopter" or "Aircraft" or "FramesPerSecond" or "FireOnMove" or "CushionWash" or
        "Swim" or "Underwater" or "Teleporter" or "MustFaceTarget" ||
        f.Key is "Speed" or "SpeedType" or "MovementZone" or "Hover" or "Acceleration" or "Weight" or "JumpJet" or "Naval";
    public static void Extend(List<Source> files)
    {
        var beta=files.FirstOrDefault(s=>s.Name=="rulesmd.beta.ini");
        var units=files.FirstOrDefault(s=>s.Name=="OriginalUnits.beta.ini");
        if(files.FirstOrDefault(s=>Store.Eq.Equals(s.Name,VolcanoTuning.FileName)) is {} volcano)BindVolcano(volcano);
        if(beta!=null)NavalTuning.Bind(beta);
        if(beta==null||units==null)return;
        foreach(var f in files.SelectMany(s=>s.Fields))
        {
            if(f.Section=="NexMotion" && f.Key=="FramesPerSecond"){f.Minimum=1;f.Maximum=120;}
            if(f.Section=="HvaUnitsPerVoxel"){f.Minimum=1;f.Maximum=256;}
            if(f.Section=="UnitPicking" && f.Key=="EdgePixels"){f.Minimum=0;f.Maximum=4;}
            if(f.Section=="UnitPicking" && f.Key=="FootShadowIndex"){f.Minimum=-1;f.Maximum=255;}
        }
        var local=beta.Fields.ToLookup(f=>f.Section,Store.Eq);
        var origin=units.Fields.ToLookup(f=>f.Section,Store.Eq);
        string Map(string tab,string id)=>local[tab].LastOrDefault(f=>Store.Eq.Equals(f.Key,id))?.Value??id;
        string section="";
        var known=new HashSet<string>(Store.Eq);
        Field? Add(string key,string title="",string fallback="",double? min=null,double? max=null,string[]? options=null,string hint="")
        {
            var f=local[section].LastOrDefault(row=>Store.Eq.Equals(key,row.Key));
            if(f==null)
            {
                if(!known.Add(section+"|"+key))return null;
                f=new Field(beta,section,key,"",-1,0,hint);
                beta.Fields.Add(f);
            }
            f.Tunable=true;
            f.Caption=title.Length>0?title:Titles.GetValueOrDefault(key)??"";
            f.DefaultText=fallback;f.Minimum=min;f.Maximum=max;
            if(options!=null)f.Menu=options;
            return f;
        }
        var actors=origin["InfantryTypes"].Concat(origin["VehicleTypes"]).Concat(origin["AircraftTypes"]).ToList();
        var runtime=new HashSet<string>(Store.Eq);
        foreach(var item in actors.Concat(local["NexUnitVariants"]))
        {
            bool variant=item.Section=="NexUnitVariants";
            string id=item.Value;
            section=variant?item.Key:Map("NexUnitSections",id);
            string type=variant?item.Key.ToLowerInvariant():Map("NexUnitTypes",id).ToLowerInvariant();
            runtime.Add(type);
            var baseRows=origin[id].Concat(variant?local[Map("NexUnitSections",id)]:Array.Empty<Field>()).ToList();
            var rows=baseRows.Concat(local[section]).ToList();
            string? Read(string key)=>rows.LastOrDefault(x=>Store.Eq.Equals(x.Key,key))?.Value;
            bool infantry=origin["InfantryTypes"].Any(x=>Store.Eq.Equals(x.Value,id));
            bool air=!infantry && (origin["AircraftTypes"].Any(x=>Store.Eq.Equals(x.Value,id))||
                Store.Eq.Equals(Read("MovementZone"),"Fly")||FlightControls.On(Read("ConsideredAircraft"))||
                FlightControls.On(Read("Aircraft"))||FlightControls.On(Read("Helicopter")));
            bool rotor=FlightControls.On(Read("Helicopter")??Read("JumpJet"));
            void Number(string key,string fallback,double min=0,double max=10000)
            {
                if(!variant && Read(key)!=null && !local[section].Any(x=>x.Key==key))return;
                Add(key,"",variant?Read(key)??fallback:fallback,min,max);
            }
            void Flag(string key)
            {
                if(Read(key)==null)Add(key,"","",options:["yes","no"]);
            }
            if(variant && infantry)continue;
            Number("Speed","",0,100);
            Number("Sight","",0,512);
            Number("Strength","",1,10000000);
            Number("Regeneration","0");
            Number("AirRangeBonus","0");
            Number("Size","1",1);
            Number("DeathExplosionDamage","",.001,10000000);
            Number("DeathExplosionRadius","",.001,512);
            if(Read("DeathExplosionWarhead")==null)Add("DeathExplosionWarhead");
            foreach(string key in new[]{"Primary","Secondary","Armor","Targets"})
                if(Read(key)==null)Add(key);
            foreach(string key in new[]{"Selectable","PreventAttackMove","IsSelectableCombatant","DetectDisguise","ImmuneToPsionics",
                "Crusher","Crushable","DeployedCrushable","OmniCrushResistant","SelfHealing","Trainable","AntiAirSecondary"})
                Flag(key);
            if(Read("CanPassiveAquire")==null)Flag("CanPassiveAcquire");
            if(infantry)
            {
                Number("JetHeight","0",0,256);
                foreach(string key in new[]{"C4","Teleporter","Infiltrate","JumpJet","Hover","Swim","Deployer"})Flag(key);
                continue;
            }
            Number("Salvo","1",1);
            Number("Ammo","",-1,10000);Number("AirAmmo","",0,10000);
            Number("ScatterTargets","",1);
            foreach(string key in new[]{"InfiniteAmmo","ShowInfiniteAmmo","CanPromote","AirTargetsOnly","AntiSubOnly","AntiSub","RamsTargets"})
                Flag(key);
            if(Read("Spawns")!=null){Number("SpawnsNumber","",0,4);Number("SpawnRegenRate","",.001,1000000);}
            Number("Passengers","0");
            if(!air || Read("Passengers")!=null)
            {
                Flag("PassengersInfantryOnly");Flag("OpenTopped");
                Number("PassengerRangeBonus","0");
                Number("CargoDoorOffset","",.1,1.8);
                Add("CargoDoor",options:["Rear","Sides"]);
            }
            Number("ROT","",0,127);
            Number("Weight","3.5",.1);
            Number("CollisionScale","0.7",.001,1);
            Number("FootprintWidth","",.01,16);Number("FootprintLength","",.01,16);
            Number("FireRecovery","0",0,2);Number("FireWindup","",0,2);
            Number("FireShake","1.1");Number("FireShakeTime","0.16");
            Number("DamageSmokeTime","");
            Flag("FireOnMove");Flag("MustFaceTarget");
            if(!air)
            {
                Number("RollingTurnDegrees","0",0,45);
                Number("TurretRot","",0,127);Number("IdleTurretRot","0",0,127);
                Flag("TurnWhileMoving");Flag("Hover");
                Flag("Turret");Flag("Naval");Flag("Underwater");
                if(Read("Naval")=="yes")Number("CushionWash","",0,1.5);
                continue;
            }
            Flag("AirportBound");
            Number("FlightAltitude","3",.5,256);
            Number("LoiterSeconds","8",0,3600);
            Number("BombRunDistance","3.2",0,256);Number("BombReleaseCone","0.45",.001,Math.PI);
            if(!rotor)Number("ArriveRadius","1.2",.001,128);
            FlightControls.Attach(beta,local,baseRows,section,type,rotor,
                spec=>Add(spec.Key,spec.Label,"",spec.Min,spec.Max,hint:spec.Hint));
        }
        var paths=local.Where(g=>g.Any(f=>f.Key=="Motion.Mode")).Select(g=>g.Key).ToArray();
        var nodes=local.Where(g=>g.Any(f=>f.Key.StartsWith("Motion."))).Select(g=>g.Key).ToArray();
        string[] Menu(string map)=>["none",..nodes.Where(n=>map switch{
            "Motion.Interceptors"=>local[n].Any(f=>f.Key=="Motion.Range"),
            "Motion.Skills" or "Motion.Impacts"=>local[n].Any(f=>f.Key=="Motion.TimeLimit"),
            _=>paths.Contains(n)})];
        void Bind(string map,IEnumerable<string> keys)
        {
            section=map;
            foreach(var key in keys.Concat(local[map].Select(x=>x.Key)).Distinct(Store.Eq))
                Add(key,options:Menu(map));
        }
        var sites=files.FirstOrDefault(s=>s.Name=="OriginalBuildings.beta.ini");
        IEnumerable<string> Site(string label)=>sites?.Fields.Where(f=>f.Section==label).Select(f=>f.Value)??[];
        Bind("Motion.Skills",runtime);Bind("Motion.Interceptors",runtime);
        Bind("Motion.Projectiles",origin["OriginalProjectileTypes"].Select(x=>x.Value).Concat(Site("OriginalSiteProjectiles")).Concat(beta.Fields.Where(x=>x.Key=="Projectile").Select(x=>x.Value)).ToArray());
        Bind("Motion.Impacts",origin["OriginalWeaponTypes"].Select(x=>x.Value).Concat(Site("OriginalSiteWeapons")));
        foreach(string path in nodes)
        {
            section=path;
            void Scalar(string k,string label,double min=-10000,double max=10000,string value="0")=>Add("Motion."+k,label,value,min,max);
            void Toggle(string k,string label)=>Add("Motion."+k,label,options:["yes","no"]);
            Scalar("Range","作用半径（格）",0,256);Scalar("Cooldown","冷却（秒）",0,3600);
            if(!paths.Contains(path))continue;
            Add("Motion.Mode","轨迹模式",options:Enum.GetNames<MotionMode>());
            Add("Motion.Origin","原点",options:Enum.GetNames<MotionOrigin>());
            Add("Motion.Basis","坐标基准",options:Enum.GetNames<MotionBasis>());
            Add("Motion.Next","下一段轨迹",options:["none",..paths.Where(x=>x!=path)]);
            Add("Motion.Origin.UseVector","原点跟随轨迹",options:["none",..paths.Where(x=>x!=path)]);
            Scalar("MaxTurnRate","最大转速（度/秒）",0);Scalar("Speed","速度（格/秒）",0);
            Scalar("Acceleration","加速度（格/秒²）");
            Scalar("ArcHeight","弧顶高度（格）");Scalar("ArcPeakPercent","弧顶进度（%）",.01,99.99,"50");
            Scalar("ArcRotation","弧线旋转角（度）");Scalar("Spread","侧向分散（格）");
            Scalar("CircleRadius","旋转半径（格）",0);Scalar("CircleAngle","旋转角速度（度/秒）");
            Scalar("Phase","初始相位（度）");Scalar("RadiusGrow","半径增速（格/秒）");
            Scalar("FlightTime","弹体飞行时间（秒）",0,300);Scalar("LaunchHeight","发射高度（格）",0,256,"");
            Scalar("SampleTime","采样间隔（秒）",0,1);Scalar("CollisionRadius","扫掠半径（格）",0,16,"");
            Scalar("HitRadius","末端命中半径（格）",0,16,"");
            Scalar("TimeLimit","位移时限（秒）",0,300);Scalar("Distance","推拉距离（格）",-256,256);
            Scalar("LandingSearch","落点搜索半径（格）",0,24,"6");
            Scalar("Duration","分段时长（秒）",.0001,86400,"");Scalar("Fraction","分段时间占比",.0001,1,"");
            Toggle("OriginNoUpdate","锁定原点");Toggle("SyncFacing","同步朝向");Toggle("SyncFacing3D","同步三维朝向");
            Toggle("Envelope","收束轨迹两端");Toggle("Interceptable","允许拦截");Toggle("Airborne","允许腾空");
            Toggle("Splash","溅射触发位移");Toggle("FriendlyFire","影响友军");
            foreach(var (k,n) in new[]{("Control1","第一控制点"),("Control2","第二控制点"),("NormalVector","旋转法向量"),("MoveTo","移动偏移"),("TargetFLH","目标偏移")})
                if(Add("Motion."+k,n,hint:"依次为前、左、高，用英文逗号分隔。") is {} v)v.Vector=true;
        }
    }

    static void BindVolcano(Source source)
    {
        var rows=source.Fields.ToLookup(f=>f.Section,Store.Eq);
        foreach(var setting in VolcanoTuning.Settings)
        {
            var f=rows[setting.Section].LastOrDefault(f=>Store.Eq.Equals(f.Key,setting.Key));
            if(f==null)
            {
                f=new Field(source,setting.Section,setting.Key,"",-1,0);
                source.Fields.Add(f);
            }
            f.Tunable=true;
            f.Caption=setting.Label;
            f.DefaultText=setting.Initial;
            f.Minimum=setting.Min;f.Maximum=setting.Max;f.Whole=setting.Whole;
        }
    }

    internal static void Validate(Source source)
    {
        if(Store.Eq.Equals(source.Name,VolcanoTuning.FileName))
        {
            foreach(var f in source.Fields.Where(f=>f.Tunable && f.Changed && f.Included))f.Check(f.Value);
            return;
        }
        if(source.Name!="rulesmd.beta.ini")return;
        NavalTuning.Validate(source);
        var all=source.Fields.Where(f=>f.Included).ToArray();
        foreach(var row in all.Where(x=>x.Key is "FootprintWidth" or "FootprintLength").GroupBy(f=>f.Section))
            if(row.Any(x=>x.Changed) && row.Select(x=>x.Key).Distinct().Count()!=2)
                throw new ArgumentException("请同时填写占地宽和占地长。");
        if(!all.Any(f=>f.Changed&&IsMotion(f)))return;
        var rows=new Dictionary<string,Dictionary<string,string>>(Store.Eq);
        foreach(var f in all.Where(f=>f.Key.StartsWith("Motion.")))
        {
            if(!rows.TryGetValue(f.Section,out var row))rows[f.Section]=row=new(Store.Eq);
            row[f.Key]=f.Value;
        }
        MotionPaths.Reset();MotionPaths.Apply(rows);
        foreach(var (name,row) in rows)
        {
            if(!row.ContainsKey("Motion.Mode"))continue;
            if(row.ContainsKey("Motion.Duration")&&row.ContainsKey("Motion.Fraction"))
                throw new ArgumentException("分段时长和时间占比只能设置其中一个。");
            if(MotionPaths.Get(name)==null)
                throw new ArgumentException("轨迹无效，请检查速度、位移向量、法向量和循环引用。对象为 "+name);
        }
    }
}
