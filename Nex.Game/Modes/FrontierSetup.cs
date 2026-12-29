#if NEX_BETA
using System;
using System.Globalization;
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

    private static readonly string[] Tabs=["开局部署","对手与节奏","作战规则","地形与生态","天气与海洋"];
    private static float TabStep=>(Width+4)/Tabs.Length;
    private static readonly int[] CreditsList=[0,5000,10000,15000,20000,30000,40000,50000,100000];
    private static readonly Field[][] Pages=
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

    private readonly FrontierOverview overview=new();
    internal FrontierOptions Options=>options;
    private int page,row=1;
    private string? digits;
    private float lastX=-1,lastY=-1;
    private bool reset,weatherOpen,creditsOpen;
    private const float Panel=624, Width=656, FieldTop=180, RowH=64, Control=Width-292;
    private static float Left(OpsCanvas g)=>(g.W-1280)/2;
    private static float Top(OpsCanvas g)=>(g.H-810)/2;
    private Field Current=>Pages[page][row];
    private static string ViewLabel(int i)=>i<FrontierMap.LandViews.Length
        ?FrontierMap.LandViews[i].Label:i switch {6=>"浅海",7=>"中海",_=>"深海"};
    private static int ViewHit(OpsCanvas g,float x,float y)
    {
        for(int i=0;i<9;i++)
            if(g.Hit(x+i%3*187,y+528+i/3*49,178,43))return i;
        return FrontierOverview.Hit(g,x,y+173,552,296);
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

    private static string SkyName(int index)=>index==0?"区域自动":Ra2Game.DeckWeather(Weather[index-1]);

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
        if(keys[9]){page=(page+1)%Tabs.Length;row=0;}
        if(keys[Key.Up])row=(row+6)%7;
        if(keys[Key.Down])row=(row+1)%7;
        if(keys[Key.Left])Step(-1);
        if(keys[Key.Right])Step(1);
        if(click)
        {
            int view=ViewHit(g,x,y);
            if(view>=0){options[View]=view;reset=false;}
            for(int i=0;i<Tabs.Length;i++)
                if(g.Hit(u+TabStep*i,y+110,TabStep-4,48)){page=i;row=0;}
        }
        for(int i=0;i<7;i++)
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
        g.Frame("地图设置","FIELD TEST    /    100 × 100",Ice);
        g.Box(x-20,y+94,592,588,Night,.7f);
        g.Box(u-20,y+94,Width+40,588,Night,.85f);
        g.Line(x+597,y+102,x+597,y+673,Mist,.25f);
        g.Text(FrontierMap.DisplayName,x,y+104,36,Snow);
        g.Text("100 × 100",x+552,y+120,19,Ice,1,1);
        int hover=ViewHit(g,x,y);
        overview.Draw(g,x,y+173,552,296,options.StartView,hover);
        g.Text("初始视角",x,y+485,19,Snow);
        g.Text("点击地图标记或下方区域",x+552,y+489,15,Mist,1,1);
        for(int i=0;i<9;i++)
        {
            float sx=x+i%3*187,sy=y+528+i/3*49;
            bool on=i==options.StartView,hot=hover==i;
            var c=on?Amber:Ice;
            g.Box(sx,sy,178,43,on||hot?c:Steel,on?.15f:hot?.11f:.8f);
            g.Text(i.ToString(),sx+17,sy+11,15,on||hot?c:Mist);
            g.Text(ViewLabel(i),sx+89,sy+8,18,on?Amber:Snow,1,.5f);
            if(on)g.Box(sx,sy,3,43,Amber);
        }
        for(int i=0;i<Tabs.Length;i++)
            g.Option(Tabs[i],u+TabStep*i,y+110,TabStep-4,48,page==i,Ice,17);
        for(int i=0;i<Pages[page].Length;i++)
            DrawField(g,Pages[page][i],u,y+FieldTop+RowH*i,i==row);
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

    public void Dispose()=>overview.Dispose();
}
#endif
