#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using Nex.Core;
using Nex.Engine;
using static Nex.App.OpsCanvas;
using Ink=(byte R,byte G,byte B);

namespace Nex.App;

public sealed partial class Ra2Game
{
    private static readonly string[] LogTopics={"全部","遇袭","损失","基地","指令"};
    private static readonly string[] TaskTopics={"全部","施工","生产"};
    private static readonly int[] SkyChoices={0,3,13,10};
    private static readonly string[] SkyNames={"晴朗","降雨","雾霾","雷雨"};
    private static int Topic(string name)=>name.Contains("遭到")?1:name.Contains("损失")?2:
        name.Contains("上线")||name.Contains("工")||name.Contains("出售")||name.Contains("升级")?3:4;
    private readonly List<int> _avView=new();

    private void AvPanel(OpsCanvas g)
    {
        if(_deckPage==CashPage)
        {
            var old=new OpsCanvas(Input,Width,Height,Renderer,DeckScale);
            Area(old,DeckPanelX,DeckPanelY,DetailWidth,DeckPanelHeight);
            Area(old,DeckPanelX+290,DeckPanelY,58,36,"close");
            DrawDeckPage(old,AvPick()?.Id=="close"?14:-1);
            return;
        }
        bool right=_deckPage is SkyPage or MarkPage or WeaponPage or OrderPage;
        bool center=_deckPage is MenuPage or SalePage or RadarPage;
        int rows=Math.Clamp((int)((g.H-306)/45),3,8);
        float w=_deckPage switch{RadarPage=>Tactical?ScopeWidth:Math.Min(720,AvRight-56),OrderPage=>464,MarkPage=>279,_=>400};
        float h=_deckPage switch
        {
            LogPage or OrderPage=>132+rows*45,RadioPage=>140+rows*36,RadarPage=>Tactical?ScopeHeight(g.H,w):Math.Min(g.H-128,517),
            MarkPage=>109,WeaponPage=>249,MenuPage=>312,SalePage=>HasDrawer?224:165,_=>224
        };
        float x=center?(AvRight+16-w)/2:right?AvRight-w:16;
        float y=center?(g.H-h)/2:_deckPage is RadioPage or OrderPage or WeaponPage?AvBottom-h:
            AvRules.RailShortcuts && (_deckPage is SkyPage or MarkPage)?64:right?110:72;
        if(_deckPage==RadarPage&&Tactical&&!ScopeWide)
        {
            x=AvRight-w;y=Math.Max(8,Math.Min(106,g.H-h-10));
        }
        if(_deckPage==SalePage)g.Box(0,0,g.W,g.H,Night,.37f);
        Glass(g,x,y,w,h,true);
        string title=_deckPage switch
        {
            LogPage=>"战场事件中心",OrderPage=>"生产调度   /   "+_avWork.Count,SkyPage=>"气象观测",RadarPage=>"战术雷达",
            RadioPage=>"战场通讯   /   本地",MarkPage=>"战术标记",WeaponPage=>"超级武器",MenuPage=>_avPaused?"指挥台设置   ·   已暂停":"指挥台设置   ·   战斗继续",_=>"确认回收"
        };
        g.Text(title,x+15,y+11,16,Snow);
        AvButton(g,x+w-65,y+6,55,31,"关闭","close",flat:true);
        g.Line(x+14,y+42,x+w-14,y+42,AvRim,.5f);
        if(_deckPage is LogPage or OrderPage or RadioPage)
        {
            bool log=_deckPage==LogPage,radio=_deckPage==RadioPage;
            var topics=log?LogTopics:TaskTopics;
            _avView.Clear();
            if(!radio)
            {
                float step=(w-27)/topics.Length;
                for(int i=0;i<topics.Length;i++)
                    AvButton(g,x+14+step*i,y+50,step-3,27,topics[i],log?"filter":"workFilter",i,lit:i==(log?_avFilter:_avTaskFilter));
            }
            int count=radio?_avChat.Count:log?_deckLog.Count:_avWork.Count;
            for(int i=0;i<count;i++)
            {
                if(log&&_avFilter!=0&&Topic(_deckLog[i].Label)!=_avFilter)continue;
                if(!log&&!radio&&_avTaskFilter!=0&&(_avWork[i].Site!=null||_avWork[i].Order.ForPlacement?1:2)!=_avTaskFilter)continue;
                _avView.Add(i);
            }
            _avMax=Math.Max(0,_avView.Count-rows);_avScroll=Math.Clamp(_avScroll,0,_avMax);
            if(_avView.Count==0)g.Text(radio?"输入留言或选择快捷消息":log?"暂无此类记录":"暂无此类任务",x+w/2,y+h/2-18,14,Mist,1,.5f);
            for(int k=0;k<rows&&k+_avScroll<_avView.Count;k++)
            {
                int index=_avView[k+_avScroll];
                float v=y+(radio?46+36*k:83+45*k);
                if(g.Hit(x+10,v,w-20,radio?34:43))g.Box(x+10,v,w-20,radio?34:43,AvRim,.2f);
                if(radio)
                {
                    var e=_avChat[index];
                    g.Text(DeckTime(e.Time)+"   "+e.From,x+16,v+8,12,e.From=="系统"?Mist:AvBlue);
                    g.Text(e.Body,x+116,v+8,13,Snow,max:w-132);
                    continue;
                }
                if(log)
                {
                    var e=_deckLog[index];int topic=Topic(e.Label);
                    g.Text(DeckTime(e.Time),x+17,v+13,13,Mist);
                    g.Text(e.Label,x+80,v+12,14,topic<=2?Amber:Snow,max:w-151);
                    g.Text("定位",x+w-22,v+14,12,AvBlue,1,1);
                    Area(g,x+12,v,w-24,43,"focus",10+index,(e.X,e.Y));
                }
                else
                {
                    var (s,j)=_avWork[index];
                    string caption=s!=null?"工地  /  "+DeckTitle(s.Type):OrderSource(j)+"  /  "+DeckTitle(j.Type);
                    g.Text(caption,x+17,v+4,13,Snow,max:208);
                    g.Text(s!=null?SiteStatus(s):OrderStatus(j)+$"   已付 ${j.Bill.Paid}",x+17,v+23,11,AvPale,max:220);
                    ProductionGauge(g,x+221,v+12,86,s?.BuildProgress??j.Bill.Progress,AvBlue,3);
                    if(s!=null)
                    {
                        Area(g,x+10,v,300,43,"site",data:s);
                        if(s.CommissionCost>=0)
                        {
                            AvButton(g,x+313,v+5,66,32,s.SiteHeld?"继续":"暂停","siteHold",data:s,lit:s.SiteHeld);
                            if(AvRules.AllowWithdraw)AvButton(g,x+382,v+5,66,32,"撤销","sale",data:s);
                        }
                    }
                    else if(j.ForPlacement)
                    {
                        Area(g,x+10,v,300,43,"locate",data:j);
                        AvButton(g,x+313,v+5,66,32,j.Bill.Ready?"放置":j.Bill.Held?"继续":"暂停",
                            j.Bill.Ready?"locate":"buildingHold",data:j,lit:j.Bill.Ready||j.Bill.Held);
                        if(AvRules.AllowWithdraw)AvButton(g,x+382,v+5,66,32,"撤单","remove",data:j);
                    }
                    else
                    {
                        if(_dragBill==j.Bill)g.Corners(x+10,v,300,40,Amber,9);
                        Area(g,x+10,v,300,43,"bill",data:j);
                        AvButton(g,x+313,v+5,66,32,"定位","locate",data:j);
                        if(AvRules.AllowWithdraw)AvButton(g,x+382,v+5,66,32,"撤单","remove",data:j);
                    }
                }
                g.Line(x+15,v+43,x+w-15,v+43,AvRim,.23f);
            }
            if(radio)
            {
                for(int i=0;i<4;i++)AvButton(g,x+13+94*i,y+h-90,92,30,QuickRadio[i],"quick",i);
                g.Box(x+14,y+h-50,w-98,36,Night);
                g.Text((_avDraft.Length==0?"输入消息  ·  Enter 发送":_avDraft)+"▏",x+21,y+h-42,13,_avDraft.Length==0?Mist:Snow,max:w-115);
                AvButton(g,x+w-79,y+h-50,65,36,"发送","send",ink:AvBlue);
            }
            else
            {
                g.Text(log?"点击定位    双击定位并收起":"点击订单暂停或继续    拖动调整同厂顺序",x+16,y+h-33,12,Mist);
                g.Text($"{_avView.Count} 项",x+w-115,y+h-33,12,AvPale,1,1);
                for(int i=0;i<2;i++)AvButton(g,x+w-104+i*46,y+h-39,43,29,i==0?"上页":"下页","scroll",i==0?-rows:rows);
            }
            return;
        }
        if(_deckPage==MarkPage)
        {
            for(int i=0;i<3;i++)AvButton(g,x+13+85*i,y+55,82,38,PinNames[i],"marker",i,ink:i==0?Amber:AvPale);
        }
        if(_deckPage==SkyPage)
        {
            var weather=LocalWeather;
            g.Text($"{SkyLabel(weather)}      {WindNames[_world.WindDirection]}风      强度 {weather.Intensity:0%}  →  {weather.TargetIntensity:0%}",x+16,y+55,15,Snow);
            Meter(g,x+16,y+84,w-32,weather.Intensity,AvBlue);
            string forecast=_avManual||_weatherLab||_weatherOption!=null?"手动气象":
                _weatherSchedule.Forecast is {} fc?$"预计 {fc.SecondsRemaining} 秒后转为{SkyLabel(fc)}":"自动观测    暂无后续预报";
            g.Text(forecast+$"    视野影响  −{WeatherRules.SightPenalty(weather.Type)} 格",x+16,y+99,13,AvPale);
            if(AvRules.AllowWeatherControl)
            {
                for(int i=0;i<4;i++)
                    AvButton(g,x+14+i*94,y+131,90,33,SkyNames[i],"sky",SkyChoices[i],lit:weather.Type==WeatherLabButtons[SkyChoices[i]].Type);
                if(_weatherLab)AvButton(g,x+14,y+173,180,34,"打开试验场控制","lab");
                else if(_weatherOption==null)AvButton(g,x+14,y+173,180,34,"恢复自动排程","sky",-1,lit:!_avManual);
            }
            AvButton(g,x+w-193,y+173,179,34,"收起气象   "+AvKeyName(AvRules.KeyWeather),"fold");
        }
        if(_deckPage==WeaponPage)
        {
            for(int i=0;i<2;i++)
            {
                string type=i==0?BuildingCatalog.WeatherControl:BuildingCatalog.Chronosphere;
                var s=WeaponFor(type);float v=y+54+i*79;
                g.Text((i==0?"闪电风暴    ":"超时空传送    ")+AvKeyName(i==0?AvRules.KeyStorm:AvRules.KeyChrono),x+16,v+3,15,Snow);
                g.Text(s==null?"未部署":!_hadPower?"供电中断":s.IsSuperWeaponReady?"已就绪":DeckTime(MathF.Ceiling(ChargeTime(s))),x+270,v+4,13,AvBlue,1,1);
                Meter(g,x+16,v+32,254,s?.SuperWeaponCharge??0,AvBlue);
                g.Text(i==0?"指定风暴中心":"先选部队，再指定传送落点",x+16,v+44,12,Mist);
                if(s!=null)AvButton(g,x+287,v+4,96,50,s.IsSuperWeaponReady?"解除保险":"定位设施",
                    s.IsSuperWeaponReady?"weapon":"site",i,s,lit:_superWeaponTargeting==s);
            }
            g.Text("右键或 Esc 取消瞄准",x+16,y+214,13,AvPale);
        }
        if(_deckPage==SalePage&&_avSale is {} sell)
        {
            bool work=sell.IsUnderConstruction;
            g.Text((work?"撤销施工   ":"出售   ")+DeckTitle(sell.Type),x+16,y+54,16,Snow);
            g.Text($"返还   ${_world.SellRefund(sell):N0}",x+16,y+84,15,Amber);
            if(HasDrawer)DrawSaleRisk(g,x,y,sell);
            AvButton(g,x+14,y+h-49,180,35,"取消","close");
            AvButton(g,x+199,y+h-49,186,35,work?"确认撤销":"确认出售","confirm",ink:Amber);
        }
        if(_deckPage==MenuPage)
        {
            g.Text("右栏比例",x+16,y+58,13,AvPale);
            for(int i=0;i<4;i++)AvButton(g,x+98+72*i,y+51,70,32,i==0?"自动":(75+25*i)+"%","size",i,lit:_avSize==i);
            AvButton(g,x+14,y+94,182,36,_avMotion?"动效  开":"动效  关","motion",lit:_avMotion);
            AvButton(g,x+203,y+94,182,36,"隐藏界面    "+AvKeyName(AvRules.KeyHide),"hide");
            AvButton(g,x+14,y+138,182,36,(_avPaused?"继续对局    ":"暂停对局    ")+AvKeyName(AvRules.KeyPause),"pause",lit:_avPaused);
            AvButton(g,x+203,y+138,182,36,"键位与退出","options");
            if(AvRules.AllowDrill)AvButton(g,x+14,y+182,182,36,_world.BlackoutDrill?"恢复电网":"停电演练","drill",lit:_world.BlackoutDrill);
            if(AvRules.AllowJam)AvButton(g,x+203,y+182,182,36,(_avJammed?"雷达校准    ":"干扰演练    ")+AvKeyName(AvRules.KeyJam),"radar",lit:_avJammed);
            g.Text(AvRules.TacticalKeys?$"按住 {AvKeyName(AvRules.KeyHold)} 查看态势    {AvKeyName(AvRules.KeyOverlay)} 常显    中键拖动平移":"中键拖动平移",x+16,y+238,13,AvPale);
            g.Text(_avPaused?"当前对局已暂停，关闭面板后仍需继续对局。":"打开此页不会暂停。进入键位与退出时暂停。",
                x+16,y+267,12,_avPaused?Mist:Amber,max:w-32);
        }
        if(_deckPage==RadarPage)
        {
            if(AvRules.AllowJam)AvButton(g,x+w-191,y+7,118,29,(_avJammed?"校准   ":"干扰   ")+AvKeyName(AvRules.KeyJam),"radar",lit:_avJammed);
            if(Tactical){DrawScope(g,x,y,w,h);return;}
            if(!_scopeReady){DrawSignalMessage(g,x+w/2,y+h/2);return;}
            float scale=Math.Min((w-30)/_radar.Width,(h-66)/_radar.Height);
            float rw=_radar.Width*scale,rh=_radar.Height*scale,l=x+(w-rw)/2,t=y+48+(h-52-rh)/2;
            if(_avJammed){StaticNoise(g,l,t,rw,rh);Area(g,l,t,rw,rh,"map");return;}
            Renderer.Draw(_minimapTerrain,l*g.S,t*g.S,rw*g.S,rh*g.S);
            g.Box(l,t,rw,rh,Lens,.32f);
            if(!_weatherLab)
            {
                float cw=rw/(_radar.Projected?_radar.Width:_mapSize),ch=rh/(_radar.Projected?_radar.Height:_mapSize);
                foreach(var r in _radarFogRuns)g.Box(l+r.X*cw,t+r.Y*ch,r.Width*cw,ch,(0,0,0),r.Alpha);
            }
            for(int i=1;i<8;i++)
            {
                g.Line(l+rw*i/8,t,l+rw*i/8,t+rh,AvPale,.16f);
                g.Line(l,t+rh*i/8,l+rw,t+rh*i/8,AvPale,.16f);
            }
            void Blip(float u,float v,float size,Ink color)
            {
                var p=_radar.Point(u,v);g.Box(l+p.X*scale-size/2,t+p.Y*scale-size/2,size,size,color);
            }
            foreach(var s in _world.Structures)if(!s.IsDead&&!IsHiddenFromPlayer(s))Blip(s.CenterX,s.CenterY,6,s.Owner==PlayerOwner?AvBlue:Red);
            foreach(var u in _world.Units)if(_world.OnRadar(u,PlayerOwner)&&!IsHiddenFromPlayer(u))Blip(u.X,u.Y,3,u.Owner==PlayerOwner?Snow:Amber);
            foreach(var pin in _avPins)Blip(pin.X,pin.Y,8,Online);
            var mid=ScreenToTile(SidebarLeft/2,Height/2);var p=_radar.Point(mid.X,mid.Y);
            g.Corners(l+p.X*scale-21,t+p.Y*scale-14,42,28,Snow,7);
            g.Corners(l,t,rw,rh,Frost,10);Area(g,l,t,rw,rh,"map");
            if(HasDrawer&&Dx.RadarLayers)DrawDrawerMap(g,l,t,rw,rh,false);
        }
    }
}
#endif
