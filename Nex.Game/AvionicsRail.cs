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
    private static readonly Ink AvFace=(17,31,44),AvRim=(101,129,147),AvPale=(181,210,226),AvBlue=(125,210,248);
    private readonly HashSet<string> _avAvailable=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,float> _avUnlock=new(StringComparer.OrdinalIgnoreCase);
    private static string AvId(Slot slot)=>slot.Item.StructureType??slot.Item.ProductType??"";
    private bool _avTierLocked;
    private static string AvKeyName(int code)=>!AvRules.TacticalKeys||code==0?"":code switch
    {
        Key.Alt=>"Alt",13=>"↵",_=>KeyBindings.Format(code)
    };
    private static string CompactAvKey(int code) => code==0 ? "" :
        KeyBindings.Format(code).Replace("Shift+","⇧").Replace("Ctrl+","^").Replace("Alt+","⌥");
    private void UpdateUnlocks()
    {
        bool need=_world.NeedsUpgrade(PlayerOwner,AvRules.UpgradeUnit);
        if(_avTierLocked&&!need)
        {
            _flashUntil[3]=_elapsed+AvRules.UnlockMs*.001f;
            if(_world.Structures.FirstOrDefault(s=>Owned(s)&&s.Upgraded) is {} upgraded)
                DeckReport("工厂升级完成 · "+DeckTitle(AvRules.UpgradeUnit),upgraded.CenterX,upgraded.CenterY);
            _avUnlock[AvRules.UpgradeUnit]=_flashUntil[3];
        }
        _avTierLocked=need;
        foreach(var list in _choices)
        foreach(var slot in list)
        {
            string id=AvId(slot);
            if(slot.Locked){_avAvailable.Remove(id);continue;}
            if(_avAvailable.Add(id)&&_initialized&&!_branchChanged)_avUnlock[id]=_elapsed+AvRules.UnlockMs*.001f;
        }
    }
    private void HighlightUnlock(Slot slot,float x,float y,float w,float h)
    {
        if(slot.Locked||!_avUnlock.TryGetValue(AvId(slot),out float end)||end<_elapsed)return;
        var g=new OpsCanvas(Input,Width,Height,Renderer,1);
        g.Corners(x,y,w,h,Online,9,DeckLayers==0?1:.75f+.25f*MathF.Cos((end-_elapsed)*7));
        g.Box(x+w-8,y+2,6,6,Online);
    }

    private void Glass(OpsCanvas g,float x,float y,float w,float h,bool panel=false)
    {
        Area(g,x,y,w,h);
        g.Box(x-1,y,w+2,h+2,(0,3,6),.64f);
        g.Box(x,y,w,h,AvFace,panel?.975f:.88f);
        g.Box(x+1,y+1,w-2,Math.Min(h-2,34),AvRim,.07f);
        g.Line(x,y,x+w,y,AvRim,.8f);
        g.Line(x,y,x,y+h,AvRim,.55f);
        g.Line(x+w,y,x+w,y+h,AvRim,.4f);
        g.Line(x,y+h,x+w,y+h,AvRim,.48f);
        g.Line(x+8,y,x+34,y,AvBlue,.92f);
        if(DeckLayers>=3)for(int j=3;j<Math.Min(58,h);j+=3)g.Line(x+2,y+j,x+w-2,y+j,Snow,.024f);
    }

    private void AvButton(OpsCanvas g,float x,float y,float w,float h,string text,string id,int n=0,
        object? data=null,bool lit=false,Ink? ink=null,float font=12,bool flat=false)
    {
        bool hot=g.Hit(x,y,w,h),press=hot&&Input.LeftDown;
        if(id!="-")Area(g,x,y,w,h,id,n,data);
        if(!flat||hot||lit)
        {
            if(!flat)g.Box(x,y,w,h,Night,.94f);
            g.Box(x+1,y+1,w-2,h-2,press?Lens:lit?(Ink)(39,77,105):hot?(Ink)(48,72,91):(Ink)(34,51,67),.96f);
            g.Line(x+1,y+1,x+w-1,y+1,lit?AvBlue:AvRim,press?.24f:.64f);
            if(lit||hot)
            {
                g.Box(x+4,y+h-2,w-8,1.2f,lit?AvBlue:Frost);
                if(DeckLayers>0)g.Glow(x+w/2,y+h-2,Math.Min(20,w*.4f),AvBlue,.12f);
            }
        }
        g.Text(text,x+w/2,y+(h-font*1.42f)/2+(press?KeyTravel:0),font,ink??(hot||lit?Snow:AvPale),1,.5f,w-4);
    }

    private static void Meter(OpsCanvas g,float x,float y,float w,float f,Ink c,float h=3)
    {
        g.Box(x,y,w,h,Night,.9f);
        if(f>0)g.Box(x,y,w*Math.Min(1,f),h,c);
    }

    private void DrawFloatingLayoutFunds(OpsCanvas g,float x)
    {
        for(int j=0;j<2;j++)
        {
            float a=x+9+j*150;
            g.Dot(a,9,4,Night);g.Dot(a,9,3,AvRim,.88f);
            g.Line(a-2,11,a+2,7,Night,1,1.6f);
        }
        g.Box(x+31,10,106,30,(3,7,12));
        g.Box(x+33,12,102,26,Lens);
        g.Line(x+32,40,x+136,40,AvRim,.8f);
        if(DeckLayers>0)g.Glow(x+84,24,32,Ice,.11f);
        g.Text("$  "+_displayCredits.ToString("N0"),x+84,13,15,_fundsAlert>_elapsed?Amber:Snow,1,.5f,98);
        if(HasDrawer)Area(g,x+28,5,112,39,"dxTab",5);else Area(g,x+28,5,112,39,"page",CashPage);
    }

    // 侧栏顶部固定为 46 个设计单位。两边快捷键不动，只有中央的气象读数折叠。
    private void DrawRailHeader(OpsCanvas g,float x)
    {
        g=g with { FineText=true };
        _weatherSlide.Update(!_avWeatherFold,_elapsed,AvRules.PanelSlideMs,DeckMotion);
        float reveal=_weatherSlide.Reveal;
        void KeyCell(float left,string label,int key,string action,int page,bool active)
        {
            string shortcut=AvRules.TacticalKeys?CompactAvKey(key):"";
            AvButton(g,left,4,30,39,"",action,page,lit:active);
            bool hot=g.Hit(left,4,30,39);
            float mid=left+15,dy=hot&&Input.LeftDown?KeyTravel:0;
            if(shortcut.Length!=0)
                g.Text(shortcut,mid,6+dy,12,active||hot?Snow:AvBlue,1,.5f,28);
            g.Text(label,mid,(shortcut.Length==0?15:23)+dy,11,hot?Snow:AvPale,1,.5f,28);
        }
        KeyCell(x+7,"天气",AvRules.KeyWeather,"fold",0,_avWeatherFold||_deckPage==SkyPage);
        KeyCell(x+131,"标记",AvRules.KeyMark,"page",MarkPage,_avKind>=0||_deckPage==MarkPage);

        float left=x+39,mid=x+84;
        g.Box(left,4,90,39,Night);
        g.Box(left+1,5,88,37,Lens);
        g.Line(left,4,left+90,4,AvRim,.66f);
        g.Line(left,43,left+90,43,AvRim,.48f);
        float creditY=5+_weatherSlide.Offset(8,g.S);
        if(DeckLayers>0)g.Glow(mid,creditY+9,22,Ice,.1f);
        string funds="$ "+_displayCredits.ToString("N0");
        float font=14;
        while(font>9 && UiText.Measure(funds,font*g.S,true).Width>86*g.S)font--;
        g.Text(funds,mid,creditY+(14-font)*.55f,font,_fundsAlert>_elapsed?Amber:Snow,1,.5f,88);
        float cashHeight=_avWeatherFold&&reveal==0?39:20;
        if(HasDrawer)Area(g,left,4,90,cashHeight,"dxTab",5);
        else Area(g,left,4,90,cashHeight,"page",CashPage);
        if(reveal<=0)return;

        float row=24+_weatherSlide.Offset(3,g.S);
        var weather=LocalWeather;
        string wind=$"{WindNames[_world.WindDirection]}风 {WindForces.Strength(weather.Type,weather.Intensity):0%}";
        string name=SkyLabel(weather);
        bool warn=_weatherSchedule.Warning!=null&&!_avManual;
        if(warn && _weatherSchedule.Warning is {} next)
        {
            name=SkyLabel(next);
            wind=$"{next.SecondsRemaining}秒后";
        }
        string summary=name+"  "+wind;
        float size=11;
        if(UiText.Measure(summary,size*g.S,true).Width>86*g.S)summary=name+" "+wind.Replace("风 ","");
        while(size>9 && UiText.Measure(summary,size*g.S,true).Width>86*g.S)size--;
        if(UiText.Measure(summary,size*g.S,true).Width>86*g.S)
            summary=warn && _weatherSchedule.Warning is {} forecast?name+" "+forecast.SecondsRemaining+"s":name;
        if(UiText.Measure(summary,size*g.S,true).Width>86*g.S)
            summary=warn && _weatherSchedule.Warning is {} brief?SkyLabel(brief.Type,brief.Members,true)+" "+brief.SecondsRemaining+"s":
                SkyLabel(weather.Type,weather.Members,true);
        bool hover=!_avWeatherFold && g.Hit(left,24,90,19);
        g.Box(left+1,24,88,18,hover||_deckPage==SkyPage?BlueSteel:AvFace,.88f*reveal);
        g.Text(summary,mid,row+1,size,warn?Amber:hover?Snow:AvBlue,reveal,.5f,88);
        if(!_avWeatherFold)Area(g,left,24,90,19,"page",SkyPage);
    }

    private void DrawAvRail()
    {
        _avHits.Clear();
        _alliedMetal??=ConsoleMaterial(false);
        _alliedSocket??=ConsoleMaterial(true);
        float s=SidebarScale,x=SidebarLeft/s;
        var g=new OpsCanvas(Input,Width,Height,Renderer,s);
        float end=SidebarFooterTop/s,top=SidebarCameoTop/s;
        g.Box(x,0,168,g.H,(13,19,28));
        for(float y=0;y<g.H;y+=100)
            Renderer.Draw(_alliedMetal,SidebarLeft,y*s,SidebarWidth,100*s,.37f);
        g.Box(x+3,0,162,g.H,(13,23,34),.46f);
        g.Line(x,0,x,g.H,AvRim);
        g.Line(x+2,0,x+2,g.H,Night);
        g.Line(x+165,0,x+165,g.H,AvRim,.6f);
        if(AvRules.RailShortcuts)DrawRailHeader(g,x);
        else DrawFloatingLayoutFunds(g,x);
        g.Box(x+7,47,154,111,(2,6,10));
        g.Box(x+10,50,148,105,Lens);
        g.Line(x+8,158,x+160,158,AvRim,.75f);
        if(!_scopeReady&&!UseAlliedSignal)
        {
            g.Ring(x+84,99,32,32,AvRim,.24f);
            g.Ring(x+84,99,22,22,AvRim,.28f);
            g.Text(_hadPower?"雷达待机":"供电中断",x+84,92,12,_hadPower?Mist:Amber,1,.5f);
        }
        DrawAvKeys(g,x);
        g.Box(x+20,top-1,128,end-top+1,(5,11,18));
        for(int i=0;i<SidebarCameoRows*2;i++)
        {
            var (bx,by,w,h)=BuildButtonRect(i);
            if(i+First>=Choices.Count)Renderer.Draw(_alliedSocket,bx,by,w,h,.54f);
            g.Line(bx/s,by/s,(bx+w)/s,by/s,AvRim,.5f);
        }
        if(end-top-50*((Choices.Count+1)/2)>58)
        {
            DrawAlliedWings(g,x+84,end-35);
            g.Box(x+24,end-46,120,24,Night,.64f);
            g.Text("A  L  L  I  E  D",x+84,end-20,9,AvRim,.78f,.5f);
        }
        top+=6;float span=Math.Max(1,end-top-6);
        DrawAvPower(g,x,top,span);
        g.Box(x+151,top,8,span,Lens);
        for(int i=0;i<span;i+=10)g.Line(x+153,top+i,x+158,top+i,AvRim,.54f);
        if(MaxScroll>0)
        {
            float step=span/(MaxScroll+SidebarCameoRows);
            g.Box(x+152,top+step*_firstRow[Tab],6,step*SidebarCameoRows,AvRim);
            Area(g,x+148,top,16,span,"rail");
        }
        AvButton(g,x+7,end+2,27,22,"∧","arrow",-1,ink:First>0?Snow:AvRim);
        AvButton(g,x+35,end+2,98,22,"调度 "+(AvRules.TacticalKeys?CompactAvKey(AvRules.KeyQueue):"")+" "+(_deckOrders.Count+_avSites), "page",OrderPage,lit:_deckPage==OrderPage);
        AvButton(g,x+134,end+2,27,22,"∨","arrow",1,ink:_firstRow[Tab]<MaxScroll?Snow:AvRim);
    }
    private void DrawAvScope()
    {
        if(!UseAlliedSignal||_scopeReady)DrawDeckRadar();
        float s=SidebarScale,x=MinimapLeft/s,y=MinimapTop/s,w=MinimapWidth/s,h=MinimapHeight/s;
        var g=new OpsCanvas(Input,Width,Height,Renderer,s);
        if(HasDrawer)DrawDrawerRail(g);
        if(!_hadPower)g.Box(SidebarLeft/s,0,168,g.H,Night,.22f);
        if(UseAlliedSignal)DrawAlliedSignal(g,x,y,w,h);
        else if(_avJammed&&_scopeReady)StaticNoise(g,x,y,w,h);
        AvButton(g,x+w-21,y+1,20,18,AvRules.TacticalKeys && CompactAvKey(AvRules.KeyRadar) is {Length:>0} m?m:"+","page",RadarPage,lit:_deckPage==RadarPage,font:11);
        if(_avJammed&&(!UseAlliedSignal||_signal.Feed==RadarFeed.Jammed))AvButton(g,x+4,y+h-23,w-8,21,"干扰   "+AvKeyName(AvRules.KeyJam)+"  校准","radar",ink:Amber);
        if(DeckLayers>=3 && (!UseAlliedSignal||_scopeReady) && !_avJammed && g.Hit(x,y,w,h))
            for(int i=0;i<10;i++)
            {
                float a=Math.Clamp(g.X,x+22,x+w-20)-i*2;
                g.Line(a,y,a+18,y+h,Snow,.026f);
            }
    }
    private void StaticNoise(OpsCanvas g,float x,float y,float w,float h)
    {
        g.Box(x,y,w,h,Steel,.96f);
        int frame=DeckMotion?(int)(_elapsed*18):0;
        for(int i=0;i<65;i++)
        {
            float j=(i*7231+frame*1531)%7919/7919f;
            g.Box(x+w*j*.55f,y+h*i/65,w*(1-j*.7f),h/105,AvPale,.08f+.33f*j);
        }
    }
}
#endif
