#if NEX_BETA
using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using Nex.Core;
using Nex.Engine;
using static Nex.App.OpsCanvas;
using static Nex.App.FrontierOptions;

namespace Nex.App;

internal sealed class FrontierSetup(FrontierOptions options) : IDisposable
{
    internal enum Result { Editing, Back, Start }
    private enum Kind { Number, Flag, Side, Tech, Weather }
    private sealed record Field(string Key,string Label,string Hint,int Max=1,int Step=1,int Min=0,
        string Suffix="",Kind Type=Kind.Number,string[]? Choices=null);

    private sealed record Tab(string Title,Field[] Fields);
    private readonly Tab[] tabs=TabsFor(options.Action);
    private float TabStep=>(Width+4)/tabs.Length;
    private static readonly int[] CreditsList=[0,5000,10000,15000,20000,30000,40000,50000,100000];
    private static readonly Field[][] Standard=
    [
        [
            new(Side,"玩家阵营","决定初始基地、装甲部队、舰队和可用科技树。",Type:Kind.Side),
            new("Credits","初始资金","点击数字直接输入 0～999,999，或用加减键每次调整 5,000。",999999,5000),
            new("TechLevel","科技等级上限","限制新建与生产。选择不限仍需满足前置条件，预置部队和建筑保留。",10,Type:Kind.Tech),
            new("Tanks","初始坦克","开局部署 0～10 辆本阵营主战坦克，独立于初始基地。",10,Suffix:" 辆"),
            new("Base","初始基地","部署基地、电厂、兵营、战车工厂和附近的矿区。",Type:Kind.Flag),
            new("Fleet","测试舰队","在浅海、中海、深海各部署一艘船。关闭后仍可切换海域视角。",Type:Kind.Flag),
            new("Reveal","全图视野","关闭后按己方单位和建筑的视野显示战争迷雾。",Type:Kind.Flag)
        ],
        [
            new("Opponent","电脑难度","关闭时保留自由测试。选择难度后，电脑会建立基地并独立发展。",4,Choices:["关闭","简单","中等","困难","噩梦"]),
            new("OpponentSide","电脑阵营","对立阵营随玩家阵营改变，也可指定同阵营对战。",2,Choices:["对立阵营","盟军","苏军"]),
            new("OpponentCredits","电脑资金","跟随玩家的开局资金，或选择常用金额、直接输入独立资金。",999999,5000,-1),
            new("OpponentDistance","电脑基地距离","选址目标距离为 12～28 格，遇到障碍会在附近寻找空地。",28,1,12," 格"),
            new("ShortGame","短局胜负","双方都有基地时，失去全部基地建筑和基地车的一方战败。关闭可继续测试。",Type:Kind.Flag),
            new("GameSpeed","游戏速度","调整战斗模拟时钟，不改变鼠标和镜头速度。100% 为正常速度。",200,25,25,"%"),
            new("BuildSpeed","生产速度","同时调整双方的建筑施工、部队训练和生产速度。100% 为正常速度。",500,25,25,"%")
        ],
        [
            new("AllowSuperWeapons","超级武器","关闭后双方都不能建造、充能和发射超级武器。",Type:Kind.Flag),
            new("AllowMcvRedeploy","基地重新部署","允许双方收起建造厂，移动基地车后重新展开。",Type:Kind.Flag),
            new("AllowStolenTech","窃取科技","允许间谍潜入对方作战实验室，获取特殊科技。",Type:Kind.Flag),
            new("AllowNavalCombat","海军生产","控制双方建造船厂和生产舰船。预置舰队和试航由各自开关控制。",Type:Kind.Flag),
            new("MultiEngineer","多工程师占领","开启后需要多名工程师一起占领敌方建筑。人数由项目配置决定。",Type:Kind.Flag),
            new("ExploreMap","开局探索地形","关闭全图视野后生效。显示全图地形，敌军仍受实际视野限制。",Type:Kind.Flag),
            new("Blackout","玩家断电演练","测试停电对生产和防御的影响。电脑的供电不受此项影响。",Type:Kind.Flag)
        ],
        [
            new("Seed","地表种子","改变地表斑块与植被分布。固定种子可重复比较同一场景。",1000000),
            new("Trees","树木密度","调整自然林地的相对密度，不影响城区固定的行道树。",200,10,Suffix:"%"),
            new("AnimalLimit","动物上限","限制全图动物总数。设为 0 关闭，实际数量还受可用栖息地限制。",12000,25),
            new("MountainScale","雪山大小","同步调整雪山外观与山脚禁行区。",70,1,35,"%"),
            new("VolcanoScale","火山大小","同步调整火山外观与山脚禁行区。",70,1,35,"%"),
            new("LavaRate","熔岩速度","调整熔岩动画速度。设为 0 暂停熔岩动画。",30,Suffix:" 帧/秒"),
            new("AshDensity","火山烟气","调整烟气相对密度。实际粒子数量还受画质档位影响。",150,10,Suffix:"%")
        ],
        [
            new(Sky,"天气模式","点击天气名称选择。区域自动按气候变化，指定天气沿用引擎预览规则。",Weather.Length,Type:Kind.Weather),
            new("OceanSites","海床景观上限","在可用海域布置最多 12 处海床景观。设为 0 保留基础水面。",12),
            new("Gyre","深海漩涡","启用北部海域的漩涡，供舰船试航使用。",Type:Kind.Flag),
            new("NavalTrials","舰船试验按钮","开启测试舰队和深海漩涡后，可在深海视角使用试航及沉舰按钮。",Type:Kind.Flag),
            new("TrialSurface","潜艇先上浮","只影响沉舰演示，开启后潜艇先完成上浮动作。",Type:Kind.Flag),
            new("TrialSpacing","试航间距","调整演示舰船的横向间距，范围为 2～5 格。",5,1,2," 格"),
            new("TrialDelayMs","战损延时","沉舰演示中从布置舰船到发生战损的时间，范围 100～10,000 毫秒。",10000,100,100," 毫秒")
        ]
    ];

    // 每个测试图的界面、存储白名单和键盘导航共同使用这份字段表。
    private static readonly Dictionary<string,Field> Fields=Standard.SelectMany(p=>p).ToDictionary(f=>f.Key);
    private static Field F(string key)=>Fields[key];
    private static readonly Tab[] FrontierTabs=[
        new("开局部署",Standard[0]),new("对手与节奏",Standard[1]),new("作战规则",Standard[2]),
        new("地形与生态",Standard[3]),new("天气与海洋",Standard[4])];
    private static readonly Tab[] LabTabs=[
        new("开局部署",[
            F(Side),F("Credits"),F("TechLevel"),F("Tanks"),
            F("Base") with {Hint="部署观测站基地。盟军同时在沙漠、常温和雪地部署三辆基地车。"},
            F("Fleet") with {Hint="在中央海湾部署本阵营的五艘测试舰船。"},F("BuildSpeed")]),
        new("作战规则",[
            F("GameSpeed"),F("AllowSuperWeapons"),F("AllowMcvRedeploy"),F("AllowStolenTech"),
            F("AllowNavalCombat") with {Hint="控制船厂和舰船生产，预置舰队单独设置。"},F("MultiEngineer"),F("Blackout")]),
        new("天气与生态",[
            F(Sky) with {Hint="按名称选择初始天气。进入地图后仍可使用手动天气面板。"},
            new("LabHour","初始时间","设置 0～23 时。未锁定时，昼夜循环将从此时开始。",23,Suffix:" 时"),
            new("LockHour","锁定时间","保持选定时间，仍可在局内面板解锁或调整。",Type:Kind.Flag),
            new("HideWeatherPanel","开局收起面板","收起天气面板，方便观察大地图。局内仍可展开。",Type:Kind.Flag),
            F("AnimalLimit") with {Key="LabAnimalLimit"}])];
    private static readonly Tab[] VolcanoTabs=[
        new("开局部署",[F(Side) with {Hint="决定哨站和装甲部队的阵营。"},F("Credits"),F("TechLevel"),
            F("Tanks"),F("Base"),F("Reveal"),F("BuildSpeed")]),
        new("作战规则",[F("GameSpeed"),F("AllowSuperWeapons"),F("AllowMcvRedeploy"),
            F("AllowStolenTech"),F("MultiEngineer"),F("ExploreMap"),F("Blackout")]),
        new("火山与天气",[F(Sky),F("VolcanoScale"),F("LavaRate"),F("AshDensity")])];
    private static readonly Tab[] PerformanceTabs=[
        new("性能测试设置",[
            F(Side) with {Hint="双方使用各自阵营的主战坦克，以一对一的交错队形开战。"},
            new("StressPerSide","每方坦克","每方 0～20,000 辆。点击数字输入，或用左侧预设。0 为空场。",20000,250,Suffix:" 辆"),
            F("GameSpeed"),F("Reveal"),F("ExploreMap"),
            new("PerformanceHud","性能统计","进图时显示帧率、CPU 和 GPU 用时。返回菜单后恢复之前的显示状态。",Type:Kind.Flag),
            F(Sky)])];
    private static Tab[] TabsFor(MenuAction action)=>action switch
    {
        MenuAction.OpenProvingGround=>LabTabs,
        MenuAction.OpenPerfTest=>PerformanceTabs,
        MenuAction.OpenFrontierVolcano=>VolcanoTabs,
        MenuAction.OpenFrontier=>FrontierTabs,
        _=>throw new ArgumentOutOfRangeException(nameof(action))
    };
    internal static IEnumerable<string> Keys(MenuAction action)
    {
        if(action!=MenuAction.OpenPerfTest)yield return View;
        foreach(var tab in TabsFor(action))
            foreach(var field in tab.Fields)yield return field.Key;
    }

    private readonly FrontierOverview? overview=options.Action==MenuAction.OpenFrontier?new():null;
    private readonly LabOverview? other=options.Action==MenuAction.OpenFrontier?null:new(options);
    internal FrontierOptions Options=>options;
    private int page,row=1;
    private string? digits;
    private float lastX=-1,lastY=-1;
    private bool reset,weatherOpen,creditsOpen;
    private const float Panel=624, Width=656, FieldTop=180, RowH=64, Control=Width-292;
    private static float Left(OpsCanvas g)=>(g.W-1280)/2;
    private static float Top(OpsCanvas g)=>(g.H-810)/2;
    private Field[] Rows=>tabs[page].Fields;
    private Field Current=>Rows[row];
    private string ViewLabel(int i)
    {
        if(options.Volcano is {} volcano)return volcano.Looks[i].Label;
        if(options.Action==MenuAction.OpenProvingGround)
            return i==0 && options.Faction==Faction.Allied && options["Base"]!=0?"沙漠基地":WeatherLabMap.Sites[i].Label;
        return i<FrontierMap.LandViews.Length?FrontierMap.LandViews[i].Label:i switch {6=>"浅海",7=>"中海",_=>"深海"};
    }

    private static readonly int[] StressSizes=[0,500,1000,2000,4000,8000,12000,20000];
    private void LeftPanel(OpsCanvas g,float x,float y,bool draw)
    {
        bool perf=options.Action==MenuAction.OpenPerfTest;
        int count=perf?StressSizes.Length:options.ViewCount;
        int cols=perf?4:count==10?5:3;
        float step=560f/cols,bw=step-8;
        int hover=other?.Hit(g,x,y+173,552,296)??FrontierOverview.Hit(g,x,y+173,552,296);
        if(!draw && !perf && hover>=0){options[View]=hover;reset=false;}
        for(int i=0;i<count;i++)
        {
            float sx=x+i%cols*step,sy=y+528+i/cols*49;
            bool hit=g.Hit(sx,sy,bw,43);
            if(!draw)
            {
                if(hit){options[perf?"StressPerSide":View]=perf?StressSizes[i]:i;reset=false;}
                continue;
            }
            if(hit)hover=i;
            bool on=perf?options["StressPerSide"]==StressSizes[i]:options.StartView==i;
            var c=on?Amber:Ice;
            g.Box(sx,sy,bw,43,on||hover==i?c:Steel,on?.15f:hover==i?.11f:.8f);
            if(!perf)g.Text(i.ToString(),sx+(cols==5?8:17),sy+11,15,on||hover==i?c:Mist);
            string label=perf?(i==0?"空场":StressSizes[i].ToString("N0",CultureInfo.InvariantCulture)):ViewLabel(i);
            g.Text(label,sx+bw/2+(cols==5?7:0),sy+9,cols==5?16:18,on?Amber:Snow,1,.5f);
            if(on)g.Box(sx,sy,3,43,Amber);
        }
        if(!draw)return;
        overview?.Draw(g,x,y+173,552,296,options.StartView,hover);
        other?.Draw(g,x,y+173,552,296,options.StartView,hover);
        g.Text(perf?"每方规模":"初始视角",x,y+485,19,Snow);
        g.Text(perf?"上图为阵列示意，数量可在右侧输入":"点击地图标记或下方区域",x+552,y+489,15,Mist,1,1);
        if(perf)
        {
            int n=options["StressPerSide"];
            var grid=Ra2Game.PerfFormation(n);
            g.Text($"双方共 {2*n:N0} 辆",x,y+641,17,Ice);
            g.Text(n==0?"空场基准":$"{grid.Rows} 行    {grid.Columns} 列    间距 {grid.Pitch} 格",
                x+552,y+641,16,Mist,1,1);
        }
        else if(options.Action==MenuAction.OpenProvingGround)
            g.Text("全图可见    /    进入地图后可切换观测点",x,y+641,16,Mist);
    }

    private void EndEdit()
    {
        if(digits!=null && int.TryParse(digits,out int n))
            options[Current.Key]=Math.Clamp(n,Current.Min,Current.Max);
        digits=null;
    }

    private void TypeNumber(int code)
    {
        if(digits==null)return;
        if(code==Key.Escape){digits=null;return;}
        if(code==13){EndEdit();return;}
        int digit=code is >=96 and <=105 ? code-96 : code-'0';
        if(code==8)
        {
            var old=digits==""?Math.Max(0,options[Current.Key]).ToString():digits;
            digits=old.Length>1 ? old[..^1]:"0";
        }
        else if((uint)digit<10)
        {
            int n=int.TryParse(digits,out int value)?value:0;
            digits=Math.Min(Current.Max,n*10+digit).ToString();
        }
    }

    private void Step(int direction)
    {
        EndEdit();
        var f=Current;
        int n=options[f.Key]+direction*f.Step;
        if(f.Key=="OpponentCredits" && options[f.Key]<0 && direction>0)n=0;
        if(f.Choices!=null || f.Type is Kind.Side or Kind.Flag or Kind.Weather)
            n=n>f.Max?f.Min:n<f.Min?f.Max:n;
        options[f.Key]=Math.Clamp(n,f.Min,f.Max);
        reset=false;
    }

    private string SkyName(int index)=>index==0?(options.Action==MenuAction.OpenProvingGround?"手动天气":"区域自动"):Ra2Game.DeckWeather(Weather[index-1]);

    private void WeatherChoices(OpsCanvas g,float x,float y,bool draw)
    {
        // 与输入共用气象选项的位置。整页显示，方便直接对比指定的天气。
        if(draw)
        {
            g.Box(x-8,y,Width+16,378,Night,.99f);
            g.Corners(x-8,y,Width+16,378,Ice);
        }
        for(int i=0;i<=Weather.Length;i++)
        {
            float a=x+6+i%4*162,b=y+14+i/4*59;
            if(draw)g.Option(SkyName(i),a,b,157,52,options[Sky]==i,Ice,17);
            else if(g.Hit(a,b,157,52)){options[Sky]=i;return;}
        }
    }

    private void CreditChoices(OpsCanvas g,float x,float y,bool draw)
    {
        if(draw)
        {
            g.Box(x-8,y,Width+16,182,Night,.99f);
            g.Corners(x-8,y,Width+16,182,Ice);
        }
        for(int i=0;i<CreditsList.Length;i++)
        {
            int value=CreditsList[i];
            float a=x+8+i%3*215,b=y+12+i/3*55;
            if(draw)g.Option(value.ToString("N0",CultureInfo.InvariantCulture),a,b,209,48,options[Current.Key]==value,Ice,17);
            else if(g.Hit(a,b,209,48)){options[Current.Key]=value;reset=false;return;}
        }
    }

    internal Result Update(OpsCanvas g,InputState input,OpsKeys keys)
    {
        float x=Left(g),y=Top(g),u=x+Panel;
        bool click=input.LeftPressed;
        bool moved=lastX!=g.X || lastY!=g.Y;
        lastX=g.X;lastY=g.Y;
        if(creditsOpen)
        {
            if(click)CreditChoices(g,u,y+FieldTop+RowH*(row+1),false);
            if(click || keys[13] || keys[Key.Escape])creditsOpen=false;
            return Result.Editing;
        }
        if(weatherOpen)
        {
            if(click)WeatherChoices(g,u,y+249,false);
            if(click || keys[13] || keys[Key.Escape])weatherOpen=false;
            return Result.Editing;
        }
        if(digits!=null && !click)
        {
            // 按原始顺序处理同一帧内的多个数字，数字键不再触发主菜单快捷键。
            input.DispatchBattleButtons(button=>
            {
                if(button==BattleButton.Hotkey)TypeNumber(input.EventKey&255);
            });
            return Result.Editing;
        }
        if(keys[Key.Escape]||click&&g.Hit(x,y+702,163,54))return Result.Back;
        if(click)EndEdit();
        if(keys[13]||click&&g.Hit(u+Width-238,y+702,238,54))return Result.Start;
        if(click&&g.Hit(u,y+702,155,54))
        {
            options.Reset();
            reset=true;
            return Result.Editing;
        }
        if(keys[9]){page=(page+1)%tabs.Length;row=0;}
        if(keys[Key.Up])row=(row+Rows.Length-1)%Rows.Length;
        if(keys[Key.Down])row=(row+1)%Rows.Length;
        if(keys[Key.Left])Step(-1);
        if(keys[Key.Right])Step(1);
        if(click)
        {
            LeftPanel(g,x,y,false);
            for(int i=0;i<tabs.Length;i++)
                if(g.Hit(u+TabStep*i,y+110,TabStep-4,48)){page=i;row=0;}
        }
        for(int i=0;i<Rows.Length;i++)
        {
            float v=y+FieldTop+RowH*i;
            if(!g.Hit(u,v,Width,RowH))continue;
            if(click || moved || input.WheelDelta!=0)row=i;
            if(input.WheelDelta!=0)Step(Math.Sign(input.WheelDelta));
            if(!click)break;
            if(Current.Key is "Credits" or "OpponentCredits" && g.Hit(u+Control-117,v+10,102,44))
            {
                creditsOpen=true;
                break;
            }
            if(Current.Key=="OpponentCredits" && g.Hit(u+Control-206,v+10,83,44))
            {
                options[Current.Key]=-1;
                reset=false;
                break;
            }
            float dx=g.X-u-Control;
            if(dx<0 || !g.Hit(u+Control,v+9,292,46))break;
            reset=false;
            if(Current.Choices is {} choices)
            {
                options[Current.Key]=Math.Clamp((int)(dx*choices.Length/296),0,choices.Length-1);
                break;
            }
            switch(Current.Type)
            {
                case Kind.Side:
                case Kind.Flag: options[Current.Key]=dx<146?0:1;break;
                case Kind.Tech: options[Current.Key]=Math.Clamp((int)(dx/26.6f),0,10);break;
                default:
                    if(dx<48)Step(-1);
                    else if(dx>=244)Step(1);
                    else if(Current.Type==Kind.Weather)weatherOpen=true;
                    else digits="";
                    break;
            }
        }
        return Result.Editing;
    }

    internal void Draw(OpsCanvas g)
    {
        float x=Left(g),y=Top(g),u=x+Panel;
        int size=options.Action switch
        {
            MenuAction.OpenPerfTest=>Ra2Game.PerfFormation(options["StressPerSide"]).Size,
            MenuAction.OpenProvingGround=>WeatherLabMap.Size,
            _=>FrontierMap.Size
        };
        string dimensions=$"{size} × {size}";
        g.Frame("地图设置","FIELD TEST    /    "+dimensions,Ice);
        g.Box(x-20,y+94,592,588,Night,.7f);
        g.Box(u-20,y+94,Width+40,588,Night,.85f);
        g.Line(x+597,y+102,x+597,y+673,Mist,.25f);
        g.Text(options.Title,x,y+104,36,Snow);
        g.Text(dimensions,x+552,y+120,19,Ice,1,1);
        LeftPanel(g,x,y,true);
        for(int i=0;i<tabs.Length;i++)
            g.Option(tabs[i].Title,u+TabStep*i,y+110,TabStep-4,48,page==i,Ice,17);
        for(int i=0;i<Rows.Length;i++)
            DrawField(g,Rows[i],u,y+FieldTop+RowH*i,i==row);
        if(weatherOpen)WeatherChoices(g,u,y+249,true);
        if(creditsOpen)CreditChoices(g,u,y+FieldTop+RowH*(row+1),true);
        string hint=creditsOpen?"选择金额，或按 ESC 收起。":weatherOpen?"选择天气，或按 ESC 收起。":digits!=null
            ? $"输入 {Math.Max(0,Current.Min)}～{Current.Max}，按 Enter 确认或 Esc 取消。":Current.Hint;
        g.Text(hint,u,y+644,15,Ice,1,0,Width);
        g.Option("返回    ESC",x,y+702,163,54,false,Ice,17);
        g.Text(reset?"已恢复默认，开始测试后保存":"选择开始测试后，自动记住本次设置",x+189,y+719,15,reset?Amber:Mist);
        g.Option("恢复默认",u,y+702,155,54,false,Ice,17);
        g.Primary("开始测试    ENTER",u+Width-238,y+702,238,Ice);
    }

    private void DrawField(OpsCanvas g,Field f,float x,float y,bool active)
    {
        float a=x+Control,b=y+10;
        if(active)g.Box(x-7,y+1,Width+14,RowH-2,Ice,.055f);
        g.Line(x,y+RowH,x+Width,y+RowH,Mist,.18f);
        g.Text(f.Label,x+10,y+17,20,active?Ice:Snow);
        if(options.Changed(f.Key))g.Dot(x,y+31,2.6f,Amber);
        int n=options[f.Key];
        if(f.Key is "Credits" or "OpponentCredits")
        {
            g.Option("常用金额",a-117,b,102,44,active&&creditsOpen,Ice,15);
            if(f.Key=="OpponentCredits")g.Option("跟随",a-206,b,83,44,n<0,Ice,15);
        }
        if(f.Choices is {} choices)
        {
            float step=296f/choices.Length;
            for(int i=0;i<choices.Length;i++)
                g.Option(choices[i],a+step*i,b,step-4,44,n==i,Ice,16);
        }
        else if(f.Type is Kind.Flag or Kind.Side)
        {
            bool side=f.Type==Kind.Side;
            g.Option(side?"盟军":"关闭",a,b,143,44,n==0,Ice,17);
            g.Option(side?"苏军":"开启",a+149,b,143,44,n==1,Ice,17);
        }
        else if(f.Type==Kind.Tech)
        {
            g.Text(n==0?"不限":n+" 级",a-22,y+20,16,Ice,1,1);
            for(int i=0;i<=10;i++)
                g.Option(i==0?"∞":i.ToString(),a+i*26.6f,b,25,44,n==i,Ice,i==0?19:15);
        }
        else
        {
            bool sky=f.Type==Kind.Weather,editing=active&&digits!=null;
            g.Option(sky?"‹":"−",a,b,46,44,false,Ice,22);
            g.Option(sky?"›":"+",a+246,b,46,44,false,Ice,22);
            bool hot=g.Hit(a+48,b,196,44);
            g.Box(a+48,b,196,44,hot||editing?Ice:Steel,hot||editing?.14f:.65f);
            string text=sky ? SkyName(n) :
                editing ? (digits==""?Math.Max(0,n).ToString():digits)+"|" :
                f.Key=="OpponentCredits" && n<0 ? "跟随玩家" :
                (f.Key=="Seed"?n.ToString():n.ToString("N0",CultureInfo.InvariantCulture))+f.Suffix;
            g.Text(text,a+146,y+18,19,editing?Amber:Snow,1,.5f);
            if(editing)g.Corners(a+48,b,196,44,Amber,7);
        }
    }

    public void Dispose(){overview?.Dispose();other?.Dispose();}
}
#endif
