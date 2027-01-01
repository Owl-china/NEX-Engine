using System.Windows;
using System.Text.RegularExpressions;
namespace Nex.Tools;

internal partial class Editor
{
    static readonly Dictionary<string,string> Words=Catalog.ReadNames("Chinese");
    bool rawView;
    static string ModuleName(string key)=>key switch{"Weather"=>"天气","AI"=>"电脑行为","Rules"=>"规则","Art"=>"图像",_=>key};
    static string GroupName(string key)=>key=="AI 指挥"?"电脑指挥":key;
    static string SourceName(string file)=>file switch{
        "OriginalUnits.beta.ini"=>"原版单位","OriginalBuildings.beta.ini"=>"原版建筑","rulesmd.beta.ini"=>"引擎规则",
        "rulesmd.ini"=>"共用规则","artmd.ini"=>"图像与动作","SkirmishAi.beta.ini"=>"遭遇战电脑行为",
        "DeathTypes.ini"=>"死亡类型","DeathTypes.json"=>"死亡类型备用数据","CrashSurfaces.ini"=>"坠毁接触面",
        "FlightCrash.json"=>"飞行器坠毁","DeathConditions.ini"=>"死亡条件","DeathEvents.ini"=>"死亡事件",
        "layout.json"=>"建筑布局","idle.json"=>"建筑待机动画","species.json"=>"动物种类",
        "CommandInterface.ini"=>"指挥界面","Skills.ini"=>"技能","KeyCommands.ini"=>"操作指令","keyboardmd.ini"=>"默认按键",
        "caldera.ini"=>"火山口","cinder-rift.ini"=>"火山裂谷","eruption-climate.ini"=>"火山气候",
        Nex.Core.VolcanoTuning.FileName=>"火山互动",
        "eruption-pulses.ini"=>"喷发节奏","eruption.ini"=>"火山喷发","frontier-volcano.ini"=>"前哨火山",
        "terrain-activity.ini"=>"地形动态",_=>file};
    static string? Word(string id)=>Words.GetValueOrDefault(id)??Catalog.FieldNames.GetValueOrDefault(id)??Labels.GetValueOrDefault(id);
    string? ObjectWord(string id,bool runtime=false)
    {
        if(runtime && data.Index.Runtime(id) is {} actor)return actor.Display;
        return data.Index.Get("武器",id)?.Display??data.Index.Get("弹头",id)?.Display??data.Index.Get("弹体",id)?.Display??
            data.Index.Get("向量轨迹",id)?.Display??Catalog.Named(id)??data.Index.Runtime(id)?.Display;
    }
    static readonly Regex Suffix=new(@"^(.+?)[_]?(\d+)$");
    string Caption(Field f)
    {
        string k=f.Key;
        if(f.Caption!="")return f.Caption;
        if(f.Section=="NexParity"&&k=="CatalogCostTiming")return "扩展项目按目录造价计算工期";
        if(f.File.Name=="CampaignPlay.ini")
        {
            if(Word(f.File.Name+"|"+k) is {} campaign)return campaign;
            if(k.StartsWith("Unit."))return "单位映射 · "+k[5..];
            if(k.StartsWith("Site."))return "建筑映射 · "+k[5..];
            if(k.StartsWith("Landmark."))return "地标映射 · "+k[9..];
            if(int.TryParse(k,out _))return "编号 "+k;
            return k switch
            {
                "PollMilliseconds"=>"检查间隔（毫秒）","LockLimitSeconds"=>"控制锁定上限（秒）","PauseLimitSeconds"=>"暂停上限（秒）",
                "MapSiteRules"=>"采用地图建筑规则","SightRadius"=>"视野半径","ZoneRadius"=>"区域半径","TeleportRadius"=>"传送半径",
                "CellDamage"=>"单格伤害","ExplosionDamage"=>"爆炸伤害","CreditsMultiplier"=>"初始资金换算倍率",
                "MapTechLevel"=>"采用地图科技等级","ShareAllies"=>"友军共享控制","NeutralHouses"=>"中立阵营",
                "CompactSites"=>"允许预置建筑紧凑占地","FallbackSpeed"=>"缺省速度（格/秒）","MemberLimit"=>"小队成员上限",
                "PlacementRadius"=>"增援落点半径","StepSeconds"=>"小队更新间隔（秒）","GuardUnitSeconds"=>"警戒时间单位（秒）",
                "GuardRadius"=>"警戒半径","TransitLimitSeconds"=>"行进时限（秒）","ArrivalRadius"=>"到达半径",
                "AutoIntervalSeconds"=>"自动组队间隔（秒）","AutoTeamLimit"=>"自动小队上限","EmbarkAtOrigin"=>"起点装载乘员",
                "TimeUnitSeconds"=>"计时单位（秒）","RandomDelayPercent"=>"随机延迟浮动百分比","RandomSeed"=>"随机种子",
                "ObjectiveKey"=>"任务目标查看键","Movies"=>"播放影片","Subtitles"=>"显示字幕","MessageSeconds"=>"提示时长（秒）",
                "CaptionSeconds"=>"字幕时长（秒）","SpeechGain"=>"对白增益","EffectGain"=>"音效增益","AmbientGain"=>"环境声增益",
                "AmbientChannels"=>"环境声音轨数","WinVoice"=>"胜利语音","LoseVoice"=>"失败语音","Cheer"=>"欢呼声",
                _=>Word(k)??k
            };
        }
        if(f.File.Name=="CampaignMedia.ini")
            return f.Section switch
            {
                "Coordinates"=>"地图坐标 · "+k,"CampaignDialogue"=>"对白 · "+k,
                _=>k switch{
                    "Library"=>"游戏资料目录","Localization"=>"本地化资料目录","IncludeExternalMaps"=>"包含外部地图",
                    "PlayOpening"=>"播放开场","Volume"=>"播放音量","BaseMovies"=>"原版影片","ExpansionMovies"=>"资料片影片",
                    "OpeningFields"=>"开场字段","OtherFields"=>"其他影片字段","TextGroups"=>"文本分组",_=>Word(k)??k}
            };
        if(f.Section=="DriveBindings")return (ObjectWord(k,true)??k)+"动力来源";
        if(f.Section=="NexDrive" || f.Section.StartsWith("Drive.",StringComparison.OrdinalIgnoreCase))
            return FlightControls.DriveCaption(k)??Word(k)??k;
        if(f.File.Name=="CommandInterface.ini")
        {
            if(f.Section=="CampaignSides")return k=="TRN"?"训练任务阵营":"任务阵营 · "+k;
            if(f.Section=="CampaignPhotos")return "任务照片编号 · "+k;
            if(f.Section=="CampaignLayout"&&k=="Style")return "战役页面默认样式";
            if(f.Section=="CampaignSites"&&k.LastIndexOf('.') is int split && split>=0)
                return "战役地点 "+k[(split+1)..];
            if(Word(f.File.Name+"|"+k) is {} command)return command;
        }
        if(f.File.Name=="terrain-activity.ini" && f.Section=="SeaEruptions")
            return k switch
            {
                "Region"=>"分区宽度（像素）","Limit"=>"全图并发上限","Attempts"=>"选点尝试次数",
                "Clearance"=>"离岸安全距离（像素）","Separation"=>"喷发间距（像素）",
                "Mirror"=>"水平镜像概率（%）","Veil"=>"双层火幕比例（%）","LeadIn"=>"开局等待（秒）",
                "SpireMin"=>"喷柱最短间隔（秒）","SpireMax"=>"喷柱最长间隔（秒）",
                "ArcMin"=>"火拱最短间隔（秒）","ArcMax"=>"火拱最长间隔（秒）",
                "FanMin"=>"扇形爆发最短间隔（秒）","FanMax"=>"扇形爆发最长间隔（秒）",
                "ScaleMin"=>"最小尺寸倍率","ScaleMax"=>"最大尺寸倍率","Heat"=>"热折射倍率（%）",
                _=>Word(k)??k
            };
        if(f.Weather?.Parts.Length>1)return Book.WeatherName(k)+" · 火山响应";
        if(f.Weather is {} w && w.Parts.Length==1 && Catalog.Chinese(Book.Label(w.Parts[0])))return Book.Label(w.Parts[0]);
        if(f.Section=="UnitHealthBar"&&k.StartsWith("Height.",StringComparison.OrdinalIgnoreCase)&&
           Catalog.Named(k[7..]) is {} species)return species+"血条高度（像素）";
        if(f.Section=="HvaUnitsPerVoxel")return Catalog.Named(k)??Word(k)??k;
        if(f.File.Name=="Skills.ini" && k.Contains('.'))return string.Join(" · ",k.Split('.').Select(Piece));
        if(f.Section.StartsWith("Motion."))
            return ObjectWord(k,f.Section is "Motion.Skills" or "Motion.Interceptors")??Word(k)??k;
        if(f.Module=="AI" && k.Contains('.'))
        {
            string[] parts=k.Split('.',2);
            return (RelationName(parts[0]))+" · "+(parts[0] is "Weight" or "Need" or "Cap" or "Target"
                ? data.Index.Runtime(parts[1])?.Display??Word(parts[1])??parts[1] : Word(parts[1])??parts[1]);
        }
        if(f.Section.StartsWith("Weather.Weight.") || f.Section is "AlliedActors" or "NexUnitRoles")
            return ObjectWord(k,true)??Word(k)??k;
        if(f.Section=="ShipWeights")return ObjectWord(k,true)??ObjectWord(k)??Word(k)??"舰船 "+k;
        if(f.Section is "SeaGyre" or "ShipBreakup")
        {
            var parts=k.Split('.');
            var prefix=parts[0] switch{"Small"=>"小型 · ","Medium"=>"中型 · ","Large"=>"大型 · ",_=>""};
            return prefix+(parts[^1] switch{
                "SplashScale"=>"水花高度倍率","SplashDelay"=>"水花延迟倍率","Limit"=>"同时解体上限",
                "Variant"=>"外观款式","Seconds"=>"解体时长（秒）","Radius"=>f.Section=="SeaGyre"?"吸力半径（格）":"解体半径（格）",
                "AffectHover"=>"影响气垫船","AffectSubmerged"=>"影响潜航单位","AffectDisabled"=>"影响瘫痪单位",
                "MediumAt"=>"中型重量起点","LargeAt"=>"大型重量起点","Core"=>"计时内圈（格）","Capture"=>"全力捕获圈（格）",
                "Orbit"=>"绕心距离（格）","Pull"=>"内吸速度（格/秒）","Swirl"=>"切向速度（格/秒）","Inertia"=>"重量指数",
                "Response"=>"流速响应","Release"=>"受困时间消退率","Helm"=>"操舵抵消比例","Thrust"=>"核心保留动力",
                "SinkAfter"=>"受困沉没时间（秒）","TurnRate"=>"随流转速（弧度/秒）",_=>Word(k)??k});
        }
        if(f.Section=="NavalAudio" && k=="Air")return "排气";
        if(f.Section=="NexUnitTypes" || f.Section=="NexUnitSections" || f.Section=="NexUnitVariants" || f.Section=="NexSiteTypes")
            return ObjectWord(k)??Word(k)??k;
        if(k=="Speed" && data.Index.Owner(f)?.Group is "武器" or "弹体")return "弹速";
        if(Tuning.Titles.TryGetValue(k,out var tune))return tune;
        if(f.File.Name=="DeathTypes.json" || f.File.Name=="DeathTypes.ini")
        {
            return string.Join(" · ",k.Split('.').Select(part=>Catalog.Named("Type."+part)??Word(part)??part.Trim('[',']')));
        }
        if(f.File.Name.EndsWith(".json") && k.Contains('.'))
            return string.Join(" · ",k.Split('.').Select(x=>x.StartsWith('[')?x.Trim('[',']'):Word(x)??x));
        if(int.TryParse(k,out _))return "编号 "+k;
        if(f.Section=="WeaponPorts" && k.Contains('.'))
            return (ObjectWord(k.Split('.')[0],true)??k.Split('.')[0])+" · "+Piece(k.Split('.')[1]);
        var label=LabelFor(f);
        if(label.Length>0)return label;
        if(Catalog.Chinese(k))return k;
        return Piece(k);
    }
    string Piece(string k)
    {
        if(Word(k) is {} word)return word;
        if(ObjectWord(k) is {} obj)return obj;
        if(Suffix.Match(k) is {Success:true} m && Word(m.Groups[1].Value) is {} label)return label+" "+m.Groups[2].Value;
        return k;
    }

    string Show(Field f,string raw)
    {
        if(!rawView && f.Layout)
        {
            if(raw=="")return "沿用默认";
            try{var m=Nex.Core.ModelLayout.Parse(raw);return $"自定 {m.Points.Sum(l=>l.Count)} 点 · {m.Cuts.Count} 处切割"+(m.Poses.Count==0?"":$" · {m.Poses.Count} 个部件")+(m.SnowTracks==null?"":" · 车辙宽度");}
            catch(System.IO.InvalidDataException){return "操作图配置无效";}
        }
        if(!rawView && f.Simple)
        {
            if(raw=="")return "沿用默认";
            if(f.Switch)return raw.ToLowerInvariant() switch{"1" or "yes" or "true"=>"是 · 开启","0" or "no" or "false"=>"否 · 关闭",_=>raw};
            return raw;
        }
        if(!rawView && f.AutoTime!=null && raw.Length==0)return "自动 · "+f.DefaultText+" 秒";
        if(rawView)return f.Pending && raw==""?"（未设置）":raw;
        if(f.File.Name=="CommandInterface.ini"&&f.Section=="CampaignSites"&&raw.EndsWith(",Moon",StringComparison.OrdinalIgnoreCase))
            return raw[..^5]+" · 月球";
        if(f.Weather is {} wx && raw.Length>0 && wx.Parts.Length==1 && raw==f.Value && wx.Parts[0] is {} descriptor && (descriptor.Kind is "list" or "choice" || descriptor.Codec=="weight") && raw.Any(char.IsAsciiLetter))
        {
            var label=DescribeWeatherValue(descriptor,Book.Current[descriptor.Id].Value);
            if(Catalog.Chinese(label))return label;
        }
        if(Regex.IsMatch(raw,@"^\d+x\d+$"))return raw.Replace("x"," × ");
        if(f.Key=="Style" && raw.Length==1 && raw[0]>='A' && raw[0]<='Z')return "样式 "+(raw[0]-'A'+1);
        if(f.Key=="CliffSets" && raw==f.Original)return "悬崖地块组（"+raw.Split(',').Length+" 项）";
        if(f.Key=="Image" && Catalog.Named("NX"+raw) is {} animal)return animal;
        if(f.Key=="Image" && Catalog.Named(raw) is {} imageName)return imageName;
        if(f.DriveOwner!=null && f.Switch)
            return raw.Length==0?"默认关闭":FlightControls.On(raw)?"是 · 开启":"否 · 关闭";
        if(raw.Length==0 && f.OptionalFlight)return "默认 "+f.DefaultText;
        if(raw.Length==0)return f.Pending?(f.DefaultText.Length>0?"默认 "+f.DefaultText:"沿用默认"):"空";
        if(f.Key=="AIBasePlanningSide")return raw switch{"0"=>"盟军","1"=>"苏军",_=>raw};
        if(f.Key=="LandTargeting" && raw=="1")return "禁止对地";
        if(f.Key=="NavalTargeting")return raw switch{
            "0"=>"不攻击潜艇","1"=>"副武器反潜","2"=>"仅攻击潜艇","3"=>"副武器攻击生物","4"=>"海豹特战模式",
            "5"=>"主武器优先","6"=>"禁止对水","7"=>"对海优先主武器",_=>raw};
        if(f.Key=="Sequence" && raw.Contains(','))return string.Join("、",raw.Split(',').Select(x=>Word(x)??x));
        if(f.Key=="SizeLimit" && int.TryParse(raw,out _))return "最大体型 "+raw;
        if(f.Key=="Name" && raw==f.Original && !Catalog.Chinese(raw))return data.Index.Owner(f)?.Display??raw;
        if(f.Key=="UIName" && raw==f.Original)return data.Index.Owner(f)?.Display??raw;
        if(f.Key=="Sequence" && !raw.Contains(','))return data.Index.Option(f,raw) is {Length:>0} seq?seq:Word(raw)??raw;
        if(f.Boolean || f.Key is "Armor" or "Personality" || Store.Link(f.Key)!=null && f.File.Name!="rulesmd.ini" && !raw.Contains(','))
        {
            var label=data.Index.Option(f,raw);
            if(label.Length>0)return label;
        }
        if(!raw.Any(char.IsAsciiLetter))return raw;
        if(f.Key=="Owner" || f.Key is "RequiredHouses" or "ForbiddenHouses")
            return string.Join("、",raw.Split(',').Select(x=>Word(x.Trim())??x));
        if(f.Section.StartsWith("Motion.") || f.Key is "Motion.Next" or "Motion.Origin.UseVector")
            return data.Index.Get("向量轨迹",raw)?.Display??Word(raw)??raw;
        if(f.Key=="Image" && data.Index.Get("美术与动画",raw,"Art") is {} sprite)return sprite.Display;
        if(f.Key=="Atlas" && raw==f.Original)return data.Index.Owner(f)?.Display??raw;
        bool actors=f.Module=="AI" && (Catalog.IsRoster(f)||f.Key is "SupportArmor" or "BlastUnits" or "AmphibiousLeaders" ||
            f.Key.EndsWith("Units") || f.Key.EndsWith("Escorts") || f.Key.EndsWith("Leaders") || f.Key.EndsWith("Carrier"));
        string Token(string token)
        {
            var id=token.Trim();
            if(f.File.Name=="artmd.ini" && id.Length<=2 && id.All(c=>"NESW".Contains(c)))
                return id.Replace("N","北").Replace("S","南").Replace("E","东").Replace("W","西");
            if(f.File.Name.StartsWith("Death") && Catalog.Named("Type."+id) is {} fall)return fall;
            if(f.Key=="Modes" && id.Split(':') is [var type,var amount])
                return (Catalog.Named("Type."+type)??type)+" × "+amount;
            if(f.Key=="Yuri" && id=="VIRUS")return "病毒狙击手";
            if(actors || f.Section is "NexUnitTypes" or "NexSiteTypes")return ObjectWord(id,true)??Word(id)??id;
            if(f.Key is "Targets" or "DeployTargets" or "Demolish" or "MovementZone" or "Category" or "BuildCat" or "SpeedType" ||
               f.Key.StartsWith("Motion.") || f.Key.EndsWith(".Tag") || f.Module=="AI" && !f.Key.EndsWith("Priority") && !f.Key.EndsWith("Targets"))
                return Word(id)??ObjectWord(id)??id;
            if(f.Key is "Prerequisite" or "PrerequisiteOverride" || f.Key.Contains("Weapon") || f.Key is "Spawns" or "FreeUnit" or "Image" or "Dock" ||
                f.Section.EndsWith("Types") || f.Section.StartsWith("Original") || f.Key is "Skills" or "UI.Skill")
                return ObjectWord(id)??Word(id)??id;
            return Word(id)??ObjectWord(id)??id;
        }
        if(raw.Contains('|')&&!Catalog.Chinese(raw))
            return string.Join("；",raw.Split('|').Select(part=>string.Join("，",part.Split(',').Select(id=>ObjectWord(id,true)??Token(id)))));
        var tokens=raw.Split(',').Select(Token).ToArray();
        var translated=string.Join("、",tokens);
        if(!Catalog.Chinese(translated))
        {
            if(raw==f.Original && f.Key=="UI.Hotkey")return "按键 "+raw;
            if(raw==f.Original && (f.Key=="File" || f.Key.EndsWith(".File")))
                return SectionName(f)+" · "+(f.Key=="File"?"待机图集":Caption(f));
            if(raw==f.Original && (f.Key.Contains("Sound") || f.Key.Contains("Voice") || f.Key=="Report" ||
                f.Key.Contains("Anim") || f.Key is "Explosion" or "DebrisTypes" or "SidebarImage" or "PrerequisiteOverride" or "Image"
                || f.Section=="WeaponDefaultImpacts"))
                return SectionName(f)+" · "+Caption(f)+(tokens.Length>1?"（"+tokens.Length+" 项）":"");
            return raw;
        }
        return translated;
    }
    string SectionName(Field f)=>data.Index.Owner(f)?.Display??Catalog.Named(f.Section)??f.Section;
    string Hint(Field f)
    {
        if(f.File.Name==Nex.Core.VolcanoTuning.FileName && Catalog.Chinese(f.Hint))return f.Hint;
        string range=f.Minimum.HasValue?$"范围 {f.Minimum:0.#####} 至 {f.Maximum:0.#####}。":"";
        string help=f.Key switch{
            "ROT"=>"每个运动帧的转向量，每圈分成 256 份。",
            "FlightAltitude"=>"相对地面巡航高度。遇到高地时仍按地形抬升。",
            "FootprintLength" or "FootprintWidth"=>"宽和长需要同时填写。",
            "Flight.TurnRate"=>"0 使用单位转向系数。若另设转弯半径，半径优先。",
            "Flight.TurnRadius"=>"0 自动换算。正值按实际速度和指定半径决定转向。",
            _=>Catalog.Chinese(f.Hint)?f.Hint:""};
        return range+help;
    }
    static string Friendly(Exception e)=>e switch{
        UnauthorizedAccessException=>"没有权限访问目标文件，请检查目录权限。",
        DirectoryNotFoundException=>"找不到工程或目标目录。",
        FileNotFoundException=>"未找到所需文件，请检查工程目录。",
        System.Text.Json.JsonException=>"数据格式错误，请检查数字或文本格式。",
        _ when Catalog.Chinese(e.Message)=>e.Message,
        IOException=>"读写文件失败，请检查文件是否被占用或路径是否有效。",
        _=>"无法完成操作，请检查配置格式和输入值。"};

    float turnRadius,turnSpeed;
    void UpdateMotionSummary()
    {
        turnRadius=turnSpeed=0;
        MotionSummary.Visibility=Visibility.Collapsed;
        if(preview || Objects.SelectedItem is not Page p)return;
        if(p.Group=="向量轨迹")
        {
            MotionSummary.Text=p.Code.StartsWith("Motion.")?"留空沿用默认绑定，选“无”可关闭。":"三维向量依次填写前、左、高。距离用格，时间用秒，角度用度。";
            MotionSummary.Visibility=Visibility.Visible;return;
        }
        if(!p.Fields.Any(f=>f.Key=="Flight.TurnRate") && !(movement&&p.Fields.Any(f=>f.Key=="Speed")))return;
        static float Number(string? text,float fallback)=>float.TryParse(text,System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,out float v)&&float.IsFinite(v)?v:fallback;
        float Read(string key,float def=0)
        {
            var f=p.Fields.FirstOrDefault(x=>Store.Eq.Equals(x.Key,key));
            return Number(f?.Value,Number(f?.DefaultText,def));
        }
        var hz=Number(data.Index.Get("世界与系统","NexMotion")?.Fields.FirstOrDefault(f=>f.Key=="FramesPerSecond")?.Value,45);
        float speed=Math.Min(255,(int)Math.Clamp(Read("Speed"),0,100)*256/100)*hz/256f;
        float radius=Read("Flight.TurnRadius"),angle=Read("Flight.TurnRate");
        if(radius>0 && speed>0)angle=speed/radius*180f/MathF.PI;
        if(angle==0)angle=Math.Clamp(Read("ROT"),0,127)*360*hz/256;
        if(radius==0 && angle>0)radius=speed*180f/(angle*MathF.PI);
        turnRadius=radius;turnSpeed=angle;
        MotionSummary.Text=$"基础速度 {speed:0.##} 格/秒"+(angle>0?$"    转向 {angle:0.##} 度/秒":"")+
            (p.Fields.Any(f=>f.Key=="Flight.TurnRate")?$"    转弯半径 {radius:0.##} 格":"");
        MotionSummary.Visibility=Visibility.Visible;
    }
}
