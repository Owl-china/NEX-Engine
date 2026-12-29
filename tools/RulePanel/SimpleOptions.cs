using System.Globalization;
namespace Nex.Tools;

// Add an optional key to its actual reader's INI section. Blank means absent,
// including when a previously saved override is cleared.
static class SimpleOptions
{
    public static void Extend(List<Source> files)
    {
        Source? FileOf(string filename)=>files.FirstOrDefault(s=>s.Name==filename);
        var beta=FileOf("rulesmd.beta.ini");
        var units=FileOf("OriginalUnits.beta.ini");
        var sites=FileOf("OriginalBuildings.beta.ini");
        if(beta==null||units==null||sites==null)return;
        var layer=beta.Fields.ToLookup(f=>f.Section,Store.Eq);
        var combined=units.Fields.Concat(sites.Fields).ToLookup(f=>f.Section,Store.Eq);
        string Map(string table,string id)=>layer[table].LastOrDefault(f=>Store.Eq.Equals(f.Key,id))?.Value??id;
        var existing=files.ToDictionary(s=>s,s=>s.Fields.ToLookup(x=>x.Section,Store.Eq));
        var added=new HashSet<string>(Store.Eq);
        Source source=beta;
        string section="",category="",title="";
        void Add(string key,string caption,string help,double? min,double? max,bool whole=false)
        {
            if(!added.Add(source.Name+"|"+section+"|"+key))return;
            var f=existing[source][section].LastOrDefault(x=>Store.Eq.Equals(x.Key,key));
            if(f==null)
            {
                f=new(source,section,key,"",-1,0);
                source.Fields.Add(f);
            }
            f.SimpleGroup=category;f.SimpleTitle=title;f.SimpleHelp=help;f.Caption=caption;
            f.Minimum=min;f.Maximum=max;f.Whole=whole;f.Tunable=true;
            if(min==null){f.Switch=true;f.Menu=["","yes","no"];}
        }
        void Toggle(string key,string name,string help)=>Add(key,name,help,null,null);
        void Num(string key,string name,string help,double min=0,double max=1e7,bool whole=false)=>Add(key,name,help,min,max,whole);
        if(FileOf("DeathTypes.ini") is {} types)
            foreach(var f in types.Fields.Where(f=>f.Key=="Fall.TimeScale"))
            {f.Caption="坠机运动倍率";f.Minimum=.25;f.Maximum=3;}
        category="战斗";section="NexDamageSmoke";
        Num("Threshold","冒烟血量比例","血量跌破该比例时触发受损烟雾。填 0.5 表示最大生命值的 50%，留空沿用黄血线。",0,1);
        var weapons=combined["OriginalWeaponTypes"].Concat(combined["OriginalSiteWeapons"]);
        foreach(var entry in weapons)
        {
            section=entry.Value;
            if(layer["NexRocketLaunchers"].Any(x=>Store.Eq.Equals(x.Key,section)))continue;
            if(!combined[section].Any(x=>x.Key is "Warhead" or "Projectile" or "Burst" or "RearmTime"))continue;
            source=entry.File;
            Num("EliteDamage","精英基础伤害","使用本武器的精英单位在计算军衔加成前采用此伤害。若精英改用另一把武器，请修改对应武器。");
        }
        source=beta;
        foreach(string family in new[]{"InfantryTypes","VehicleTypes","AircraftTypes","OriginalBuildingTypes"})
        foreach(var entry in combined[family])
        {
            string id=entry.Value;
            bool site=family=="OriginalBuildingTypes";
            string runtime=Map(site?"NexSiteTypes":"NexUnitTypes",id);
            section=site?id:Map("NexUnitSections",id);
            var rows=combined[id].Concat(layer[section]).Where(f=>f.Present).ToArray();
            if(!site && !rows.Any(f=>f.Key=="NavalTargeting") && rows.Any(f=>f.Key is "Primary" or "Secondary"))
            {
                category="战斗";
                Toggle("CanDiveAttack","允许对潜攻击","未设置海军目标模式时，可开启对潜目标的攻击能力。武器仍要具备对应的目标类型。");
            }
            category="开火表现";
            // TargetPoint and UseBarrel look up runtime IDs directly. PresentationSections
            // restores original IDs. Never bind a remapped name to another unit's row.
            bool armed=rows.Any(f=>f.Key is "Primary" or "Secondary" or "Weapon1");
            if(Store.Eq.Equals(id,runtime))
            {
                Num("ImpactLift","命中点抬升","调整受击点相对单位或建筑底部的视觉高度。正值向上，负值向下。",-128,512);
                if(armed)Toggle("BarrelTip","炮口末端开火","主武器优先使用模型测得的炮管末端。没有可测炮管时仍采用原有挂点。");
            }
            if(!armed)continue;
            string name=Catalog.Named(id)??rows.FirstOrDefault(f=>f.Key=="Name")?.Value??id;
            string prefix="";
            if(!Store.Eq.Equals(id,runtime))
            {
                section="WeaponPorts";
                prefix=runtime.ToLowerInvariant()+".";
            }
            else name="";
            string label=name==""?"":name+" · ";
            if(rows.Any(f=>f.Key=="Turret"&&f.Value.Equals("yes",StringComparison.OrdinalIgnoreCase)) ||
                layer["WeaponPresentation"].Any(f=>f.Key=="BarrelTypes"&&f.Value.Split(',').Contains(runtime,Store.Eq)))
                Num(prefix+"TurretOffset",label+"炮塔轴心偏移","沿车体方向移动炮塔旋转中心。256 表示前移一格，负值向后。",-2048,2048);
            Num(prefix+"FireHeight",label+"发射点高度","未从模型测得炮口时，使用该高度修正发射点。不会改变武器伤害。",-256,512);
        }
        if(FileOf("DeathConditions.ini") is {} conditions)
        {
            source=conditions;category="死亡条件";
            foreach(var row in existing[source].Where(g=>g.Any(f=>f.Key=="Modes")))
            {
                section=row.Key;
                Toggle("OverrideBinding","覆盖专用死亡绑定","开启后，即便此单位已绑定专用坠毁方案，也可以命中本条规则。");
                Num("MinAltitude","最低高度（格）","低于该高度时跳过本条件。填 2 表示至少离地两格。");
                Num("MinDamage","最小致死伤害","致死一击达到此伤害才可触发。");
                Num("MaxDamage","最大致死伤害","致死一击超过此值时跳过本条件。");
                Num("MinDamageRatio","最小伤害比例","以最大生命值为基准。0.25 表示致死一击至少达到满血的四分之一。");
                Num("MaxDamageRatio","最大伤害比例","限定致死一击占最大生命值的最高比例。1 表示满血。");
                Num("MaxOverkill","过量伤害比例上限","超出剩余生命的伤害与最大生命的比值上限。0.5 表示最多额外造成半条血。");
            }
        }
        if(FileOf("DeathEvents.ini") is {} events)
        {
            source=events;category="死亡事件";
            foreach(var row in existing[source])
            {
                if(row.FirstOrDefault(f=>f.Key=="Trigger")?.Value is not {} trigger)continue;
                section=row.Key;
                if(trigger=="OnBounce")Num("Bounce","触发弹跳次数","填写第几次弹跳才触发。填 2 表示仅第二次弹跳。",1,int.MaxValue,true);
                if(trigger=="OnAltitude")Num("Altitude","触发高度（格）","只适用于高度触发器，坠落到指定高度时执行动作。");
                Num("MaxHeight","最大高度（格）","高于此高度时不执行本事件。");
                Num("MinEnergy","最低能量","能量不足此值时不执行本事件。");
                Num("MaxEnergy","最高能量","能量超过此值时不执行本事件。");
                Toggle("KillerAlive","击杀者是否存活","是要求击杀者存活，否要求击杀者已死亡。沿用默认时不限制。");
                if(row.Any(f=>f.Key=="Animation"))Num("SpeedScale","速度对尺寸的影响","按等效速度增大效果尺寸。填 0 取消速度加成，尺寸增量最高为 0.9。");
                if(trigger=="OnDeath")Toggle("ReleasePassengers","释放乘员","仅适用于立即执行一次的死亡事件。开启后尝试释放乘员。");
                if(trigger is "OnDeath" or "OnImpact")Toggle("LeaveWreck","保留残骸","仅适用于立即执行一次的死亡或撞击事件。选择否可明确禁止留下残骸。");
            }
        }
        if(FileOf("Skills.ini") is {} skills)
        {
            source=skills;category="指令组";
            foreach(var row in existing[source].Where(g=>g.Any(f=>f.Key=="UI.Buttons"||f.Key.StartsWith("UI.Slot"))))
            {
                section=row.Key;
                Num("UI.Spacing","按钮间距（像素）","指令按钮之间的距离。默认 4，填 8 可让按钮之间多出 4 像素。",0,32,true);
                Toggle("UI.IsGlobal","标记为全局指令组","开启后单位指令菜单会跳过这组按钮。请保留至少一组可用的单位指令。");
            }
        }
        if(FileOf("artmd.ini") is not {} art)return;
        source=art;
        category="单位模型";
        foreach(string id in "GTNK HTNK MTNK TTNK FV HARV RTNK SREF ROBO LCRF FALC BEAG SHAD ORCA_CV BEAG_CV CARRIER DEST ASW SUB V3 DRON HTK ZEP SCHP DTRUCK SMCV HIND SAPC HYD DRED SQD SPYP".Split(' '))
        {
            section=id;
            title=id switch{"MTNK"=>"天启坦克","HARV"=>"盟军超时空采矿车","RTNK"=>"幻影坦克",_=>Catalog.Named(id)??""};
            Toggle("Voxel","使用体素模型","开启时允许载入体素外观。关闭前请确认有替代图像，独立网格模型仍按原来的方式加载。");
            if(id is "GTNK" or "HTNK" or "MTNK")Toggle("Barrel","显示独立炮管","控制独立炮管模型的加载。需要匹配的炮管素材，不会自动生成炮管。");
        }
        category="弹体图像";
        foreach(var (id,name) in new Dictionary<string,string>{{"DRAGON","导弹"},{"120MM","炮弹"},{"MEDUSA","神盾导弹"},{"SUBT","鱼雷"},{"ZBOMB","空投炸弹"},{"NKMSLDN","核弹下降"},{"NKMSLUP","核弹升空"}})
        {
            section=id;title=name+" · 弹体图像";
            Num("Facings","弹体方向数","仅对已启用旋转的多帧弹体图像生效，实际方向数不超过素材帧数。",1,256,true);
        }
        category="武器动画";
        var refs=beta.Fields.Concat(units.Fields).Concat(sites.Fields)
            .Where(r=>r.Key is "Anim" or "AnimList" or "OccupantAnim" or "NukeTakeOff" || r.Section=="WeaponDefaultImpacts")
            .SelectMany(f=>f.Value.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries))
            .Select(x=>x.Split(" - ")[0].Trim()).Distinct(Store.Eq);
        foreach(string id in refs)
        {
            if(!ClipTitles.TryGetValue(id,out var clip))continue;
            section=id;title=clip;
            Toggle("Translucent","半透明显示","使用全局默认透明度。素材自身的透明度设置优先。");
            Toggle("AltPalette","替换色板","启用后优先选用单位色板。与使用单位色板任一开启即可。");
            Toggle("UseUnitPalette","使用单位色板","使用单位色板绘制，关闭时还需检查替换色板开关。");
            Toggle("Crater","生成弹坑","当动画作为命中特效使用时，允许引擎绘制弹坑。");
            Num("End","结束帧（不含）","播放到指定帧之前结束，最多取到素材末尾。填 8 表示不含第 8 帧。",1,65535,true);
            Num("LoopStart","循环起始帧","从此帧开始循环，不得晚于循环结束帧。",0,65535,true);
            Num("LoopEnd","循环结束帧","循环片段的结束边界，不能超过动画结束帧。",0,65535,true);
            Num("LoopCount","循环次数","设置额外重复次数，填 0 不重复播放。",0,64,true);
            Num("Rate","播放速率","数值越高播放越快。填 0 使用默认时间，指定每帧秒数时优先使用秒数。",0,5000);
            Num("FrameSeconds","每帧秒数","覆盖播放速率。例如 0.05 表示每秒播放 20 帧。",.01,1);
            Num("XOffset","水平偏移（像素）","正值向右，负值向左。",-1024,1024);
            Num("YOffset","垂直偏移（像素）","正值向下，负值向上。",-1024,1024);
        }
    }
    static readonly Dictionary<string,string> ClipTitles=new(Store.Eq)
    {
        ["APMUZZLE"]="天启炮口闪光",["APOCEXP"]="天启炮弹爆炸",["CDGAS"]="气体扩散",["CRIVEXP"]="超时空伊文爆炸",
        ["DEMTEXP"]="自爆卡车爆炸",["EXPLOLRG"]="大型爆炸",["EXPLOMED"]="中型爆炸",["EXPLOSML"]="小型爆炸",
        ["GCMUZZLE"]="巨炮炮口闪光",["GUNFIRE"]="枪口火光",["HTRKPUFF"]="防空炮烟团",["INITFIRE"]="点燃火光",
        ["IRONFX"]="铁幕效果",["KTSTLEXP"]="电击爆炸",["MININUKE"]="小型核爆",["NUKEANIM"]="核爆动画",
        ["NUKETO"]="核弹起飞",["PIFF"]="单发命中",["PIFFPIFF"]="连发命中",["RING1"]="声波环",["SMKPUFF"]="烟团",
        ["S_BRNL58"]="燃烧火焰",["S_CLSN16"]="碰撞爆炸 16",["S_CLSN22"]="碰撞爆炸 22",["S_CLSN30"]="碰撞爆炸 30",
        ["S_CLSN42"]="碰撞爆炸 42",["S_CLSN58"]="碰撞爆炸 58",["TSTIMPCT"]="电击命中",["TWLT070"]="爆炸闪光 70",
        ["UCCONS"]="驻军开火",["UCFLASH"]="驻军枪口闪光",["VTEXPLOD"]="坦克炮弹爆炸",["VTMUZZLE"]="坦克炮口闪光",
        ["XGRYMED1"]="中型灰烟一",["XGRYMED2"]="中型灰烟二",["XGRYSML1"]="小型灰烟一",["XGRYSML2"]="小型灰烟二",
        ["YURICNTL"]="心灵控制光效"
    };
    static SimpleOptions()
    {
        foreach(var (id,name) in new Dictionary<string,string>{{"E","东"},{"W","西"},{"N","北"},{"S","南"},{"NE","东北"},{"NW","西北"},{"SE","东南"},{"SW","西南"}})
        {
            ClipTitles["MGUN-"+id]="机枪开火 · "+name;
            ClipTitles["SQDG_"+id]="巨型乌贼攻击 · "+name;
        }
    }

    internal static void Validate(Source source)
    {
        if(source.Name is not ("DeathEvents.ini" or "DeathConditions.ini" or "artmd.ini"))return;
        foreach(var row in source.Fields.GroupBy(x=>x.Section,Store.Eq).Where(g=>g.Any(f=>f.Changed)))
        {
            string? V(string key)=>row.LastOrDefault(f=>f.Present&&Store.Eq.Equals(f.Key,key))?.Value;
            double N(string key,double def=0)=>double.TryParse(V(key),NumberStyles.Float,CultureInfo.InvariantCulture,out var n)?n:def;
            void Pair(string low,string high,string message)
            {
                if(N(low)>N(high,double.PositiveInfinity))throw new ArgumentException("["+row.Key+"] "+message);
            }
            if(source.Name=="DeathConditions.ini")
                foreach(string k in new[]{"Damage","DamageRatio","Altitude","Overkill"})
                    Pair("Min"+k,"Max"+k,"死亡条件下限不能超过上限。");
            if(source.Name=="DeathEvents.ini")
            {
                Pair("MinHeight","MaxHeight","高度下限不能超过上限。");
                Pair("MinEnergy","MaxEnergy","能量下限不能超过上限。");
                var trigger=V("Trigger")?.ToLowerInvariant();
                if((V("Altitude")!=null)!=(trigger=="onaltitude") || V("Bounce")!=null && trigger!="onbounce")
                    throw new ArgumentException("["+row.Key+"] 触发高度或弹跳次数与当前触发器不匹配。");
                bool immediate=N("Delay")==0&&N("Count",1)==1;
                if(V("ReleasePassengers")?.ToLowerInvariant() is "yes" or "true" or "1" && (trigger!="ondeath"||!immediate))
                    throw new ArgumentException("释放乘员要求死亡时立即执行一次。");
                if(V("LeaveWreck")!=null && (!immediate||trigger is not ("ondeath" or "onimpact")))
                    throw new ArgumentException("残骸开关要求死亡或撞击时立即执行一次。");
            }
            if(source.Name=="artmd.ini"&&row.Any(x=>x.SimpleGroup=="武器动画"))
            {
                Pair("LoopStart","LoopEnd","循环开始不能晚于循环结束。");
                Pair("LoopStart","End","循环开始不能晚于动画结束。");
                Pair("LoopEnd","End","循环结束不能晚于动画结束。");
            }
        }
    }
}
