using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Nex.Tools;

internal partial class Editor
{
    readonly Dictionary<Field,Border> guideRows=new();
    readonly Dictionary<Field,Nex.Tools.Weather.WeatherField> weatherHelp=new();
    Field? activeHelp;
    bool pinned,largeHelp;
    static readonly Brush HoverBackground=ColorOf("RowHover");
    Border? highlighted;
    Field? hovered;
    bool helpQueued;
    void Highlight(Field? field)
    {
        var next=field==null?null:guideRows.GetValueOrDefault(field);
        if(highlighted==next)return;
        if(highlighted!=null)highlighted.Background=Brushes.Transparent;
        highlighted=next;
        if(next!=null)next.Background=HoverBackground;
    }
    void RegisterGuide(Field field,Border row)
    {
        guideRows[field]=row;
        row.Background=Brushes.Transparent;
        row.MouseEnter+=(_,_)=>{
            if(!guideRows.TryGetValue(field,out var current) || current!=row)return;
            hovered=field;
            Highlight(field);
            // Paint the row in this input event. Only format the latest help
            // after pending input and rendering, without any timer.
            if(helpQueued || pinned || activeHelp==field)return;
            helpQueued=true;
            Dispatcher.InvokeAsync(FlushHoverHelp,System.Windows.Threading.DispatcherPriority.Background);
        };
        row.MouseLeave+=(_,_)=>{
            if(hovered!=field)return;
            hovered=null;
            Highlight(pinned?activeHelp:null);
        };
    }
    void FlushHoverHelp()
    {
        helpQueued=false;
        if(hovered!=null && !loading && invalid.Count==0 && weatherInvalid.Count==0)
            ExplainField(hovered);
    }
    internal void TestHover()
    {
        var fields=guideRows.Keys.Take(7).ToArray();
        if(fields.Length<3)throw new Exception("高亮测试缺少属性");
        void Move(Field field,bool enter)
        {
            var row=guideRows[field];
            row.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0)
            {
                RoutedEvent=enter?MouseEnterEvent:MouseLeaveEvent
            });
            if(enter && (row.Background!=HoverBackground ||
                guideRows.Values.Count(b=>b.Background==HoverBackground)!=1))
                throw new Exception("鼠标进入时高亮未立即跟随");
        }
        void Drain()=>Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.ContextIdle);
        var first=fields[0];
        var last=fields[^1];
        PinGuide(false);ExplainField(first,true);
        foreach(var field in fields)
        {
            Move(field,true);
            if(field!=last)Move(field,false);
        }
        Drain();
        if(activeHelp!=last)throw new Exception("连续移动后用法未跟随最后一行");
        PinGuide(true);Move(last,false);Move(first,true);Drain();
        if(activeHelp!=last || highlighted!=guideRows[first])throw new Exception("锁定说明意外锁住高亮");
        PinGuide(false);Move(first,false);Move(fields[1],true);Move(fields[1],false);Drain();
        if(highlighted!=null || activeHelp!=last)throw new Exception("鼠标离开后旧任务重写高亮");
        ExplainField(first,true);
    }
    void ToggleGuide(Field field)
    {
        if(invalid.Count!=0)return;
        bool lockThis=!pinned || field!=activeHelp;
        ExplainField(field,true);
        PinGuide(lockThis);
    }
    void SetUpGuide()
    {
        PinHelp.Click+=(_,_)=>PinGuide(!pinned);
        FontHelp.Click+=(_,_)=>{
            largeHelp=!largeHelp;
            FontHelp.ToolTip=largeHelp?"恢复标准字号":"放大说明";
            FontHelp.Foreground=largeHelp?Gold:Ink;FoldGuide(false);
            HelpBody.FontSize=largeHelp?20:16;HelpBody.LineHeight=largeHelp?31:25;
            HelpExample.FontSize=largeHelp?19:15;HelpExample.LineHeight=largeHelp?30:24;
            HelpTitle.FontSize=largeHelp?19:16;SizeGuide();
        };
        SizeGuide();
    }
    void SizeGuide()
    {
        // Reserve a steady area so hovering a different field never moves the rows under the pointer.
        double height=workspaceHeight;
        bool split=editorSpace>=792;
        ExampleColumn.Width=split?new GridLength(1,GridUnitType.Star):new GridLength(0);
        Grid.SetRow(HelpExample,split?0:1);
        Grid.SetColumn(HelpExample,split?1:0);
        Grid.SetColumnSpan(HelpExample,split?1:2);
        HelpExample.Margin=split?new Thickness(18,0,0,0):new Thickness(0,3,0,0);
        HelpScroll.Height=largeHelp?(height<660?92:126):height<580?50:height<720||split||module is "Weather" or "AI"?74:98;
        AlignHelp();
        HelpScroll.MaxHeight=HelpScroll.Height;
    }
    void AlignHelp()
    {
        bool split=editorSpace>=792&&HelpExample.Visibility==Visibility.Visible;
        Grid.SetColumnSpan(HelpBody,split?1:2);
    }
    void PinGuide(bool value)
    {
        pinned=value;
        PinHelp.ToolTip=value?"解除锁定":"锁定当前说明";
        if(value&&guideFolded)FoldGuide(false);
        PinHelp.Foreground=value?Gold:Ink;
    }
    void RefreshGuide()
    {
        SizeGuide();
        Guide.Visibility=guideRows.Count>0?Visibility.Visible:Visibility.Collapsed;
        if(activeHelp==null || !guideRows.ContainsKey(activeHelp)) {PinGuide(false);activeHelp=null;}
        if(guideRows.Count==0)return;
        ExplainField(activeHelp??guideRows.Keys.First(),true);
    }
    void GuideError(Field f,string message)
    {
        FoldGuide(false);PinGuide(false);ExplainField(f,true);
        HelpBody.Text=message;HelpBody.Foreground=ColorOf("GuideWarning");
        if(HelpScroll.VerticalOffset!=0)HelpScroll.ScrollToTop();
    }
    void ExplainField(Field f,bool force=false)
    {
        if(!guideRows.ContainsKey(f) || !force&&pinned)return;
        Highlight(hovered??f);
        if(!force && activeHelp==f)return;
        activeHelp=f;
        var (body,sample)=Usage(f);
        HelpTitle.Text=Caption(f)+"  ·  用法";
        HelpTitle.ToolTip=HelpTitle.Text;
        HelpBody.Foreground=ColorOf("HelpInk");
        HelpBody.Text=body;
        HelpExample.Visibility=sample.Length>0?Visibility.Visible:Visibility.Collapsed;
        AlignHelp();
        bool tip=sample.StartsWith("未") || sample.StartsWith("从下拉") || sample.StartsWith("留空");
        HelpExample.Text=(tip?"提示    ":"例如    ")+sample;
        HelpScroll.ScrollToTop();
    }

    (string,string) Usage(Field f)
    {
        if(f.File.Name=="CommandInterface.ini"&&f.Section=="CampaignSites")
            return ("设置战役在指挥界面中的名称和显示位置。依次填地点名、经度、纬度，使用英文逗号分隔。","白令海峡,-168,65。月球任务可填写 月球轨道,Moon。");
        if(f.Naval is {} naval)return (naval.Help,NavalTuning.Range(f));
        if(f.DriveOwner!=null)
        {
            if(f.Key=="Enabled")return ("开启后使用本机的加速、平移和转向渐入参数。动力总开关也需开启。关闭后沿用常规飞行逻辑。","直升机掉头三项在两种模式下都可以调节。");
            if(f.Key=="HoldPosition")return ("启用飞行动力后，选择到点定点悬空或常规的固定翼前飞、盘旋。","定点悬空时使用制动与短距平移参数。切换前建议先结束攻击航次。");
            var spec=Array.Find(Nex.Core.FlightDriveTuning.Settings,s=>s.Key==f.Key)!;
            return (spec.Hint,$"启用飞行动力后生效。范围 {spec.Min} 到 {spec.Max}，留空采用 {spec.Default}。");
        }
        if(f.Section=="DriveBindings")return ("使用右侧代号对应的水面动力配置。只引用一层，单位专属配置优先。","填 dest 沿用驱逐舰制动，填 lcrf 沿用两栖运输艇漂移。");
        if(f.Section.StartsWith("Drive.") && f.DriveOwner==null && f.Key=="DriftSeconds")
            return ("悬浮载具的速度方向转过半圈所需的秒数。仅行进中触发，遇障碍时让位给通行检测。","0 关闭漂移，最大 5 秒。");
        var owner=data.Index.Owner(f);
        var label=Caption(f);
        if(Store.Eq.Equals(f.Section,Nex.Core.ProductionClock.Table))
            return Store.Eq.Equals(f.Key,Nex.Core.ProductionClock.ScaleKey)
                ? ("满电、单厂时，基准秒数乘以工期倍率得到默认建造时间。单项手动指定的秒数优先。","倍率范围 0 至 100。填 0.24 时，原来的 32 秒变为 7.68 秒。填 0 关闭此表，恢复自动计算。")
                : ("填写换算前的游戏秒数。修改后，默认工期按本页倍率换算一次。","范围 0.1 至 86400 秒。若要直接指定最终秒数，请在该建筑或单位的「建造时间」中填写。");
        if(f.Layout)return ("可按型号编辑部件、舱门、开火点、炮塔、炮管、车辙宽度、甲板机位、格纳库与坠毁分件。","选夜鹰的「部件」，按 Ctrl 单击旋翼，再选「旋转轴心」调整桨毂。拖金色圆环旋转部件，拖透视图改变视角。");
        if(f.Simple)return (f.SimpleHelp,f.Switch?"选择“沿用默认”可移除覆盖。正式输出并重新载入后生效。":
            (f.Whole?"整数":"数值")+"范围 "+f.Minimum+" 到 "+f.Maximum+"。清空输入可移除覆盖，重新载入后生效。");
        var weather=weatherHelp.GetValueOrDefault(f)??f.Weather?.Parts.FirstOrDefault();
        if(weather is {} d)
        {
            var example=d.Key switch{
                "HelicopterRecoveryChance"=>"填 60，表示直升机失控后有 60% 的概率复飞。需要开启对应的坠毁开关。",
                "Theaters"=>"仅勾选雪地后，这种天气只在所选剧场参与自动排程。",
                "MinSeconds"=>"最短 30 秒、最长 60 秒，持续时间会落在这两个值之间。",
                "LensStrength"=>"填 0 可关闭镜头上的附着效果。",
                _ when d.Codec=="weight"=>"在参数上右键选择“恢复默认”，即可重新使用单位自身重量。",
                _=>""};
            string detail=d.Reserved??d.Description;
            return (Catalog.Chinese(detail)?detail:"调整"+label+"。"+WeatherRange(Book.Control(d.Id)),example);
        }
        if(f.Section=="HvaUnitsPerVoxel")return ("指定模型每个体素对应的动画平移单位，范围为 1 到 256。只缩放平移量，保留原来的旋转。","从 12 调成 24，同一段动画的平移距离减半。");
        if(f.Key=="EdgePixels")return ("点击单位时，允许鼠标离模型边缘的最大像素数，范围为 0 到 4。框选不受影响。","填 2，鼠标偏出模型边缘 2 像素内仍可选中。直接点中的单位优先。");
        if(f.Key=="FootShadowIndex")return ("步兵脚下阴影使用的色板编号，范围为 1 到 255。只过滤连接脚底的阴影。","填 12，排除使用第 12 号颜色的脚影。填 0 或 -1 可关闭过滤。");
        if(f.Section.StartsWith("Motion."))
            return f.Section switch{
                "Motion.Interceptors"=>("让这个单位拦截标记为可拦截的敌方弹体。拦截距离和冷却由所选轨迹决定。","多功能步兵车选择“护盾”后，进入自动拦截状态。"),
                "Motion.Skills"=>("给单位绑定主动位移。还需要在技能列表里授权战术位移，轨迹须有施放距离和时限。","犀牛坦克选择“跳跃运动”，即可使用该轨迹的跳跃参数。"),
                "Motion.Impacts"=>("命中后让存活的目标产生位移。正距离向外推，负距离向内拉。","给灰熊主炮选择“牵引运动”，命中后会把目标拉近。"),
                _=>("把弹体绑定到运动轨迹。选“无”恢复普通弹道，不改变武器本身的伤害。","为神盾追踪导弹选择“螺旋运动”，再调整该轨迹的旋转半径。")};
        if(Catalog.IsRoster(f))return ("点击“编组”勾选成员，也可以直接编辑代号。保留的成员维持原顺序。","苏军强攻队加入天启坦克后，电脑可从该编制中选用天启。");
        if(f.Key.StartsWith("Weight."))return ("在其他条件相同时，此值越高，电脑越倾向生产该单位。仍受资金和科技限制。","从 2 调到 4 会提高选择权重，不保证每次生产两辆。");
        if(f.Key.StartsWith("SquadSize."))return ("指定对应战术的小队目标人数。出发时机还受集结条件和等待时间影响。","设为 6，电脑会按六人编制组织这个小队。");
        if(f.Key.StartsWith("Cap."))return ("限制电脑为这个兵种保留的数量。实际生产还要满足科技和资金条件。","");
        if(f.Key.StartsWith("Target."))return ("电脑选择攻击目标时使用的基础价值。数值越大，这类目标越值得优先考虑。","");
        if(f.File.Name=="artmd.ini" && f.Section.EndsWith("Sequence") && f.Value.Contains(','))
            return ("动作依次填写起始帧、每个方向的帧数和方向步长。请核对素材总帧数。","8,5,6 表示从第 8 帧开始，每个方向取 5 帧，下一个方向从第 14 帧开始。");
        if(f.Key=="Speed" && owner?.Group is "武器" or "弹体")return ("控制弹体飞向目标的速度。实际飞行时间还取决于距离和是否绑定专用轨迹。","");
        if(f.Vector)return (f.Key=="Motion.NormalVector"?"三个分量决定旋转轴的朝向，不能全部为零。":"按前、左、高的顺序输入三个分量，用英文逗号分隔。单位为格。",f.Key=="Motion.NormalVector"?"0,0,1 表示绕竖直轴旋转。":"2,-1,3 表示向前 2 格、向右 1 格、向上 3 格。");
        return f.Key switch
        {
            "Strength"=>("决定单位或建筑的生命值上限。装甲和弹头倍率会影响一次攻击实际扣除的生命值。","若每次实际扣除 50 点，生命值从 300 改为 400，可承受的命中从 6 次增至 8 次。"),
            "BuildTimeSeconds"=>($"满电、单厂的基础建造时间，当前自动值为 {f.DefaultText} 秒。输入 0.1 至 86400 秒可指定最终工期，清空恢复时间表或造价公式的默认值。停电、资金和工厂数量仍可能影响实际用时。","填 12.5，基础工期为 12.5 秒。五境前哨可实时测试，造价不变。"),
            "DeploySeconds"=>($"基地车展开为建造厂所需的时间，范围 0.1 至 86400 秒。留空默认 {f.DefaultText} 秒，下一次展开生效。","填 3，满电时展开耗时 3 秒。基地车本身的生产时间在载具页调整。"),
            "BuildTimeMultiplier"=>("自动建造时间的倍率，按引擎生产步长取整。指定建造秒数时不再叠加。","填 1.5，取整前耗时为原来的 1.5 倍。"),
            "Cost"=>("生产或建造时使用的基础价格。阵营、工厂和其他费用加成可能改变最终花费。","从 800 调到 600，基础造价减少 200。"),
            "Speed"=>("移动速度采用规则表的速度权重。实际格速还取决于运动帧率，地形和状态也会影响移动。","运动帧率为 45 时，速度填 14，基础速度约为每秒 6.15 格。"),
            "ROT"=>("每个运动帧允许转过的方向刻度，一圈为 256 刻度。飞机另设转速或半径时按覆盖值执行。","运动帧率为 45 时，填 5 相当于每秒约 316.41 度。"),
            "TurretRot"=>("独立炮塔追踪目标时的转向系数。和车体转向一样，每圈分为 256 个刻度。","提高这个值，炮塔会更快对准侧面的目标。"),
            "IdleTurretRot"=>("没有目标时炮塔自动观察的转速系数。填 0 时按战斗转速的 45% 计算。",""),
            "RollingTurnDegrees"=>("移动中允许的转向角，范围为 0 至 45 度。角度较大时更容易边转边走。",""),
            "Sight"=>("决定单位周围可看清的范围，距离以格计算。","从 5 改成 7，视野半径增加 2 格。"),
            "Armor"=>("装甲类型决定弹头采用哪一档伤害倍率。要查看克制关系，可到弹头页查看装甲伤害倍率。","从轻甲换成重甲后，穿甲弹和机枪对它的效果会分别变化。"),
            "Primary" or "Secondary" or "ElitePrimary" or "EliteSecondary"=>("选择该武器槽引用的武器。更换引用只改当前单位，修改共享武器的伤害则影响所有使用者。","想单独改采矿车的火力，可先更换它的主武器。原机枪也被战斗要塞使用。"),
            "Damage"=>("武器每次命中的基础伤害。实际值还受弹头对装甲的倍率影响。修改共享武器会影响所有使用者。","基础伤害 30，装甲倍率 50%，忽略其他修正时每次扣 15 点。"),
            "Range"=>("武器可以开火的最大距离，单位为格。最小射程限制仍然有效。","从 5.5 调到 7，最远可多打 1.5 格。"),
            "MinimumRange"=>("目标比这个距离更近时不能开火。请将它设得小于最大射程。",""),
            "ROF"=>("两次射击之间的装填间隔。相同条件下，数值越小，射击越频繁。","从 30 调到 15，基础装填间隔减半。"),
            "Projectile"=>("弹体决定弹药如何飞向目标。还可以通过“向量轨迹”给弹体绑定专用轨迹。",""),
            "Warhead"=>("弹头决定命中效果、伤害范围和装甲克制。右侧关联可以查到共用这个弹头的武器。",""),
            "Verses"=>("各列依次对应不同的装甲类型。修改时保留列数和顺序，使用英文逗号分隔。","某一列从 100% 改为 50%，对该类装甲的基础伤害减半。"),
            "Prerequisite"=>("生产前必须满足的建筑或科技条件。多个条件用英文逗号分隔，同一个前置组内可有替代设施。","战车工厂和作战实验室作为两项前置时，需要两者都就绪。"),
            "FlightAltitude"=>("相对地面的巡航高度，单位为格。地形避障、起飞和降落仍会临时改变实际高度。","夜鹰从 3.5 改为 5，平地巡航时会升高 1.5 格。"),
            "ScatterTargets"=>("防空分射时最多选取的空中目标数。需要有足够的敌机同时进入射程。","填 3，可在主目标之外再选两架敌机。"),
            "Salvo"=>("单位一次齐射的弹数，至少为 1。武器自身的连射设置仍可能影响实际发射次数。",""),
            "Regeneration"=>("每秒持续恢复的生命值。填 0 关闭这项持续恢复，其他修理方式仍可生效。","设为 3，持续受损且没有其他修正时，10 秒最多恢复 30 点。"),
            "AirRangeBonus"=>("对空射击时在原有攻击距离上增加的格数。武器仍需具备对空能力。","射程 6、加成 2 时，对空射程为 8 格。"),
            "PassengerRangeBonus"=>("允许乘员射击的载具给乘员增加的射程，单位为格。",""),
            "Size"=>("乘坐运输工具时所占的容量。能否登车还取决于体型上限和乘员类型限制。","车辆容量 6，每人占 2，最多可装 3 人。"),
            "Passengers"=>("运输舱的总容量。每个乘员按自己的运输占位扣除容量。","总容量 5，已有两位各占 2 的乘员时，还能装一位占 1 的乘员。"),
            "FireWindup"=>("从准备射击到实际开火的等待时间，单位为秒。","填 0.2，开火前准备约 200 毫秒。"),
            "FireRecovery"=>("射击后恢复动作的时间，单位为秒。武器装填间隔单独设置。",""),
            "FireShake"=>("开火时的画面抖动幅度，单位为像素。填 0 关闭抖动。",""),
            "FireShakeTime"=>("一次开火抖动的持续时间，单位为秒。",""),
            "Weight"=>("抵抗爆炸掀翻的重量。数值越高，越不容易被爆炸掀翻。",""),
            "Hover"=>("启用贴地悬浮移动。具体可通行范围仍受地形和其他移动规则限制。",""),
            "Flight.HelicopterReverseAngle"=>("按实际飞行方向与新目标方向的夹角判断掉头，范围 90 到 180 度。","填 150，直角转向沿用普通飞行逻辑。"),
            "Flight.HelicopterReverseBrakeSeconds"=>("从满速刹停所需的时间，范围 -1 到 5 秒。负值沿用原制动，0 立即消除余速。","制动填 0.2、停顿填 0.3，满速掉头时先刹车 0.2 秒，再等待 0.3 秒。"),
            "Flight.HelicopterReversePauseSeconds"=>("刹停后在原位等待的时间，范围 0 到 5 秒，默认 0.3 秒。停顿期间机头继续转动。","填 0.4，刹停后等待 0.4 秒。填 0 只取消等待，保留原来的制动。"),
            "BombRunDistance"=>("投弹后保持平飞的距离，单位为格。数值越大，越晚掉头。","从 3 改成 5，投弹后再多飞 2 格才脱离。"),
            "BombReleaseCone"=>("投弹允许的机头偏角，单位为弧度。数值越大，对正目标的要求越宽松。","0.45 弧度约等于 25.8 度。"),
            "LoiterSeconds"=>("空中待命时允许盘旋的秒数，超过时限后按返航规则处理。",""),
            "ArriveRadius"=>("固定翼判断到达航点时使用的基础距离。实际判定还会考虑转弯所需空间。",""),
            "Flight.OrbitBankBoost"=>("盘旋时额外放大转向造成的倾侧，仍受最大倾侧角限制。","填 1 保持普通转弯的倾侧幅度。"),
            "Flight.OrbitCorrection"=>("偏离盘旋半径时向目标圆周修正的力度。越大，纠偏越快。",""),
            "Flight.ArrivalFactor"=>("转弯半径乘以此值后，与到达半径取较大值，决定何时切换航点。","半径 3 格，倍率 2，到达半径 1 格时，在距离航点 6 格内开始切换。"),
            "Flight.LandingPitch"=>("固定翼进近时低头角度占最大俯仰角的比例。","上限 20 度，填 0.5，进近低头目标为 10 度。"),
            "Flight.HelicopterMovePitchFactor"=>("直升机前飞时低头角度占最大俯仰角的比例。","填 0，平地前飞时不额外压低机头。"),
            "Flight.CaptureFactor"=>("转弯半径乘以此值后，与悬停到达半径取较大值，决定何时开始末段平移。","转弯半径为 3 格，填 0.5 时，末段平移范围至少为 1.5 格。"),
            "Flight.HelicopterRotorSlowSpeed"=>("旋翼在低速状态下的转速占全速的比例，范围为 0 到 1。","全速每秒 2 圈，填 0.25，低速时每秒转半圈。"),
            "Flight.HelicopterRotorStopDelaySeconds"=>("直升机着地后，旋翼维持低速到开始停转的等待时间。",""),
            "Flight.HelicopterRotorStopDecay"=>("旋翼开始停转后，每秒降低的全速比例。数值越大，停转越快。","低速比例为 0.2，减速率为 0.1 时，开始减速后约 2 秒停转。"),
            "JetHeight"=>("使用喷气背包的步兵飞行高度。填 0 关闭这项悬空高度。","填 2，离地高度为 2 格。"),
            "Flight.TurnRate"=>("机头每秒最多转过的角度。填 0 沿用转向系数；设了转弯半径时，半径优先。","半径为 0、转速为 90 时，完成半圈转向约需 2 秒。"),
            "Flight.TurnRadius"=>("转弯时的最小半径。填 0 按速度和转速换算，正值优先于转速。半径越大，转弯越缓。","填 3 时，飞机以每秒 6 格飞行，最大转速约为每秒 115 度。"),
            "Flight.OrbitRadius"=>("到达目标后，固定翼围绕目标盘旋的基础半径。填 0 自动计算，实际半径不能小于最小转弯半径。","设为 8，若最小转弯半径为 3 格，内圈将按 8 格盘旋。"),
            "Flight.OrbitRingSpacing"=>("多架飞机在同一目标上空盘旋时，相邻两圈之间的距离。","内圈 5 格、间距 2 格时，下一圈为 7 格。"),
            "Flight.BankDegrees"=>("转弯时机身向左右侧倾的角度上限。只影响姿态，不决定机头转速。","设为 15，机身在正常飞行中最多侧倾 15 度。"),
            "Flight.PitchDegrees"=>("飞机抬头和低头时的角度上限。直升机前飞还会乘以前飞低头比例。","上限 20 度、比例 0.7 时，平地前飞的低头目标约为 14 度。"),
            "Flight.HelicopterClimbRate" or "Flight.AircraftClimbRate"=>("每秒向巡航高度接近的格数。数值越大，起飞爬升越快。","不计旋翼预转和避障，爬升 4 格、每秒 2 格，约需 2 秒。"),
            "Flight.HelicopterManualLandingRate"=>("直升机接受手动降落命令后，每秒垂直下降的距离。","每秒 0.5 格，从 3 格高处垂直落地约需 6 秒。"),
            "Flight.BankResponse" or "Flight.PitchResponse"=>("机身向目标角度靠拢的快慢。数值越大，姿态跟随越快，最大角度保持不变。",""),
            "Flight.BankGain"=>("把机头转速换算成侧倾幅度。数值越大，相同转速下机身越倾斜，仍受最大倾侧角限制。",""),
            "Flight.LandingSpeedFactor" or "Flight.ApproachFactor"=>("进入着陆或末段进近时，相对当前飞行速度的倍率。","设为 0.5，末段速度是正常飞行的一半。"),
            "Flight.HelicopterRotorFullRevolutionsPerSecond"=>("旋翼全速时每秒旋转的圈数，不改变直升机自身转向。","填 2，旋翼每秒转两圈。"),
            "Flight.HelicopterTakeoffSpinSeconds"=>("手动落地后再次起飞，旋翼在地面加速到慢转速度所需的时间。",""),
            "Flight.HelicopterArriveRadius"=>("直升机距目标小于这个半径时，停止前进并进入悬停。",""),
            "Flight.LandingCompleteRadius"=>("飞机靠近停机点到这个距离后，吸附到指定位置并完成着陆。",""),
            "Flight.ParkingTurnRate" or "Flight.LandingTurnRate"=>("分别控制停机对正或降落进近时的转向速度，单位为度每秒。","每秒转 180 度时，对正 90 度约需半秒。"),
            "CollisionScale"=>("载具碰撞体相对于占地长宽的比例。只影响碰撞，不改变模型大小。","设为 0.7，以占地长宽的七成计算，并受最小碰撞尺寸限制。"),
            "FootprintWidth" or "FootprintLength"=>("占地宽度垂直于车身，长度沿车身朝向。请同时填写两项，留空时使用原尺寸。","宽 1、长 2 表示车身沿前进方向占 2 格。"),
            "Motion.Mode"=>("决定这段轨迹的计算方式。定速模式需要正速度或正加速度，指定偏移模式需要填写移动偏移。","选贝塞尔曲线，再用两个控制点塑造弯曲路径。"),
            "Motion.Speed"=>("定速模式开始时的移动速度，单位为格每秒。配合加速度调整后续速度。","每秒 4 格，无加速度且方向不变时，2 秒走 8 格。"),
            "Motion.Acceleration"=>("每秒增加的速度，负值用于减速。","初速 2，加速度 3，一秒后速度为每秒 5 格。"),
            "Motion.Range"=>("主动位移的施放半径或自动拦截的保护半径，单位为格。填 0 关闭。","拦截半径设为 3.5，只有进入该范围的可拦截弹体才会触发拦截。"),
            "Motion.Cooldown"=>("每个单位两次触发之间的冷却时间。主动位移和自动拦截分别计时。","填 8，使用跳跃后需要等 8 秒才能再次施放。"),
            "Motion.FlightTime"=>("覆盖整条弹道的飞行时间，填 0 沿用弹体原本的时间。","总时长 2 秒，首段占比为 0.25 时，首段持续半秒。"),
            "Motion.LaunchHeight"=>("指定逻辑发射高度，单位为格。画面中的弹体依然从武器挂点出发。",""),
            "Motion.HitRadius"=>("按弹道终点到目标中心的三维距离判断是否直接命中。目标移动后可能躲开。","填 1，终点距目标中心超过 1 格时不算直击。"),
            "Motion.Interceptable"=>("允许敌方拦截器消除弹体。被成功拦截后不会产生直击、溅射或命中位移。",""),
            "Motion.TimeLimit"=>("主动技能或命中位移的总时限，单位为秒。填 0 关闭该效果。",""),
            "Motion.LandingSearch"=>("腾空位移结束时，在目标点附近搜索合法落点的半径。填写 0 至 24 的整数。",""),
            "Motion.Airborne"=>("位移时允许越过地面障碍。结束后会寻找合法落点。","开启时可模拟跳跃越障，关闭时按地面阻挡处理。"),
            "Motion.Splash"=>("让已经被溅射命中的对象也产生位移。不会额外增加溅射伤害。","开启后，爆炸周围被波及的单位也能被推开。"),
            "Motion.FriendlyFire"=>("允许已受击的友军也受到该位移效果。不会修改武器本身的伤害。",""),
            "Motion.Envelope"=>("在轨迹起点和终点收束旋转偏移，让弹体从中心出发并回到中心。","开启后，螺旋弹道在接近目标时逐渐收窄。"),
            "Motion.Phase"=>("旋转开始时的角度。调整相位可以让多枚弹体从圆周的不同位置出发。","两条相同的螺旋分别填 0 和 180，旋转位置相差半圈。"),
            "Motion.CircleRadius"=>("绕中心轨迹旋转的半径，单位为格。配合旋转角速度使用。","设为 0.5，弹体绕中心轨迹形成直径约 1 格的圆。"),
            "Motion.CircleAngle"=>("每秒绕轨迹轴旋转的角度。正负值决定旋转方向，旋转半径需要大于零。","720 表示每秒转两圈，改为 -720 后反向旋转。"),
            "Motion.RadiusGrow"=>("旋转半径每秒的变化量，负数使轨迹逐渐向内收缩。","初始半径 1、增速 0.5，未启用收束时两秒后半径为 2 格。"),
            "Motion.ArcHeight"=>("在基础轨迹上叠加弧线高度。填 0 取消这部分起伏。","设为 2，弧顶比基础轨迹高 2 格。"),
            "Motion.ArcPeakPercent"=>("弧顶在整段运动中出现的百分比。数值越小，越早到达弧顶。","填 25，四秒的轨迹在第一秒到达弧顶。"),
            "Motion.MaxTurnRate"=>("定速追踪时每秒最多可转过的角度。填 0 时直接朝向目标。",""),
            "Motion.Fraction" or "Motion.Duration"=>("为当前段指定总时间占比或固定秒数。两者只能选择一项。","总时长 5 秒，占比 0.2 时本段持续 1 秒。"),
            "Motion.Next"=>("当前轨迹结束后继续执行的下一段。不能引用自身或组成循环。","火箭先垂直起飞，下一段选择俯冲。"),
            "Motion.Distance"=>("命中位移相对目标当前位置的距离。正数击退，负数牵引。","填 -2，使目标朝来源方向移动 2 格，遇到阻挡时会提前停下。"),
            "Motion.CollisionRadius"=>("沿弹体路径进行碰撞检测时，额外加到目标体积半径上的距离。留空沿用原设置。",""),
            "Motion.SampleTime"=>("计算轨迹时每次采样的时间间隔。间隔越小，曲线路径检测越细，计算量越大。","0.02 表示每次采样间隔约 20 毫秒。"),
            "ThinkSeconds"=>("电脑两次常规决策之间的时间。间隔越小，更新越频繁，计算量也会增加。","填 0.5，每个模拟秒约有两次决策机会。"),
            "WaveSeconds"=>("控制进攻波次的间隔，实际出击还要满足兵力和集结条件。","从 90 调为 60，等待下一波的基础时间缩短 30 秒。"),
            "WaveMin"=>("准备进攻时要求的最低兵力。还需要等到允许出击的时间。","填 6，满足其他条件时，六个作战单位即可达到这一门槛。"),
            "OpeningSeconds"=>("第一波进攻最早可出发的时间，还需要满足兵力和集结条件。","填 90，开局前 90 秒不会派出常规首波进攻队。"),
            "Omniscient"=>("开启后电脑可以直接掌握敌方情报。关闭后需要依赖侦察和记忆。",""),
            "ConcurrentTeams"=>("同时允许执行进攻任务的小队上限。实际队数还取决于兵力和可用任务。","填 2，允许两支进攻队同时行动。"),
            "IncomePercent"=>("调整电脑每次交矿的收入比例。100 表示按原收益结算。","填 120，原本 500 的收入会变为 600。"),
            _=>GeneralUsage(f,label,owner)
        };
    }

    (string,string) GeneralUsage(Field f,string label,Page? owner)
    {
        string note=Hint(f);
        if(Catalog.Chinese(f.Hint))return (note,"");
        string who=owner?.Display??"当前对象";
        if(f.Boolean||f.Menu?.Contains("yes")==true)
            return ($"切换「{who}」的{label}。开启时启用这项设置，关闭时禁用。",f.Pending?"未设置时沿用原配置。":"");
        if(data.Options(f).Length>0)
            return ($"为「{who}」选择{label}。当前选项为“{Show(f,f.Value)}”。","从下拉菜单选择中文名称，输出时自动使用对应的配置代号。");
        if(f.Minimum.HasValue)return ($"调整「{who}」的{label}。{note}",f.DefaultText!=""?"未覆盖时采用 "+f.DefaultText+"。":"留空时沿用原设置。");
        if(f.Key.Contains("Sound")||f.Key.Contains("Voice")||f.Key is "Report" or "Image" or "Anim" or "File")
            return ($"指定「{who}」使用的{label}资源。点击输入框查看真实代号，替换时要使用工程中已有的资源名。","");
        if(f.File.Name=="keyboardmd.ini"||f.File.Name=="KeyCommands.ini")
            return ($"设置「{label}」对应的按键或命令配置。游戏内个人改键可能覆盖此处的默认设置。","");
        if(f.Module=="AI")return ($"设置「{who}」的{label}。阵营和难度的专项配置可以覆盖同名的通用值。","");
        return ($"修改「{who}」的{label}。当前配置来自{SourceName(f.File.Name)}。","");
    }
}
