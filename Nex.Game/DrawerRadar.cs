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
    private float _dxTraceAt;
    private readonly record struct TrailPoint(int Id,float X,float Y,float T);
    private readonly List<TrailPoint> _dxHistory=new();
    private readonly Dictionary<int,TrailPoint> _dxLast=new();

    private void SampleDrawerRadar(float now)
    {
        _dxTraceAt=now+Dx.TraceStepMs*.001f;
        int old=0;
        while(old<_dxHistory.Count&&now-_dxHistory[old].T>Dx.TrailMs*.001f)old++;
        if(old>0)_dxHistory.RemoveRange(0,old);
        if(!_scopeReady||_avJammed)return;
        foreach(var u in _world.Units)
        {
            if(u.Owner==PlayerOwner||!_world.OnRadar(u,PlayerOwner)||IsHiddenFromPlayer(u))continue;
            _dxHistory.Add(new(u.Id,u.X,u.Y,now));
        }
        if(_dxHistory.Count>Dx.TraceLimit)_dxHistory.RemoveRange(0,_dxHistory.Count-Dx.TraceLimit);
    }
    private bool MiniRadarLayersVisible=>Dx.ShowMiniRadarLayers(_scopeReady,_avJammed,ReserveRadar);
    private const int ProductionOverlay=1<<3;
    private bool DrawerFactoryAt(float x,float y,float zoom=1)
    {
        if(!HasDrawer || !Dx.CanPickRadarFactory((_dxLayer&ProductionOverlay)!=0,_world.SelectedUnits.Count!=0))
            return false;
        var p=_radar.Point(x,y);
        Structure? nearest=null;float radius=Dx.RadarPickPx*Dx.RadarPickPx/(zoom*zoom);
        foreach(var s in _world.Structures)
        {
            if(!Owned(s)||s.IsUnderConstruction||!_dxCatalog.Values.Any(e=>e.Item.FactoryType==s.Type))continue;
            var q=_radar.Point(s.CenterX,s.CenterY);
            float d=(p.X-q.X)*(p.X-q.X)+(p.Y-q.Y)*(p.Y-q.Y);
            if(d>radius)continue;
            nearest=s;radius=d;
        }
        if(nearest==null)return false;
        var info=_dxCatalog.Values.First(e=>e.Item.FactoryType==nearest.Type);
        DrawerJump(info.Item.ProductType!);
        _world.SelectStructure(nearest);FocusHotkey(nearest.CenterX,nearest.CenterY);
        Notice(DeckTitle(nearest.Type)+"   已切换生产分类");return true;
    }
    private void DrawerLayers(OpsCanvas g,float x,float y)
    {
        DxSection(g,x,y,"战术图层",!_scopeReady?(UseAlliedSignal?RadarStatus:"离线"):
            _avJammed?"信号干扰":ReserveRadar?"低电量":"信号正常");
        if(!Dx.RadarLayers)return;
        string[] names={"矿区","己方","防区","生产","敌踪"};
        for(int i=0;i<names.Length;i++)
            AvButton(g,x+i*79,y+36,76,32,names[i],"dxLayer",1<<i,lit:(_dxLayer&(1<<i))!=0);
        string help=Dx.RadarKeepUnits && _world.SelectedUnits.Count!=0
            ? "已选部队，点击雷达只移动镜头。取消选择后可点生产图标。"
            : Dx.RadarFactoryLayerOnly && (_dxLayer&ProductionOverlay)==0
            ? "开启生产图层后，可点雷达上的己方工厂切换生产分类。"
            : "点击己方工厂切换生产分类。敌踪只显示曾经可见的位置。";
        g.Text(help,x,y+80,12,Mist,max:392);
        DxSection(g,x,y+110,"基地坐标","保存当前视口中心");
        for(int i=1;i<=Dx.BookmarkSlots;i++)
        {
            float t=y+141+38*(i-1);
            bool exists=_dxPlaces.TryGetValue(i,out var p);
            g.Text($"0{i}    "+(exists?$"{p.X:0.0}  /  {p.Y:0.0}":"尚未记录"),x+5,t+6,14,exists?Snow:Mist);
            AvButton(g,x+194,t,94,32,exists?"覆盖":"记录","dxSave",i);
            AvButton(g,x+293,t,99,32,"返回坐标",exists?"dxRecall":"-",i,ink:exists?AvBlue:Mist);
        }
        AvButton(g,x,y+338,392,33,"打开战术雷达    "+AvKeyName(AvRules.KeyRadar),"page",RadarPage,lit:true);
    }

    private void DrawDrawerMap(OpsCanvas g,float l,float t,float w,float h,bool mini)
    {
        (float X,float Y) Pos(float x,float y)
        {
            if(mini){var q=ScreenRadar(x,y);return(q.X/g.S,q.Y/g.S);}
            return ScopePos(x,y,l,t,w,h);
        }
        bool Inside((float X,float Y) p,float pad=2)=>p.X>=l+pad&&p.X<=l+w-pad&&p.Y>=t+pad&&p.Y<=t+h-pad;
        float size=mini?1.6f:3;
        if(mini&&Tactical&&_deckPage==RadarPage&&_scopeView.Zoom>1&&!_lens)
            g.Corners(l+w*_scopeView.X,t+h*_scopeView.Y,w/_scopeView.Zoom,h/_scopeView.Zoom,Snow,3);
        if((_dxLayer&1)!=0)
        {
            foreach(var (ox,oy,n) in _world.OreCells())
            {
                if(n==0||!_world.Fog.IsVisible(ox,oy))continue;
                var p=Pos(ox+.5f,oy+.5f);
                if(Inside(p))g.Box(p.X-1,p.Y-1,size,size,_world.IsGemCell(ox,oy)?Frost:Amber,.69f);
            }
        }
        if((_dxLayer&2)!=0)
            foreach(var u in _world.Units)if(u.Owner==PlayerOwner&&_world.OnRadar(u,PlayerOwner))
            {
                var p=Pos(u.X,u.Y);
                if(Inside(p,4))g.Ring(p.X,p.Y,size+1,size+1,Online,.9f,9);
            }
        if((_dxLayer&12)!=0)
            foreach(var b in _world.Structures)
            {
                if(!Owned(b)||b.IsUnderConstruction)continue;
                var p=Pos(b.CenterX,b.CenterY);
                if(!Inside(p,4))continue;
                if((_dxLayer&4)!=0&&GameWorld.DefenseRadius(b.Type) is float r&&r>0)
                {
                    var q=Pos(b.CenterX+r,b.CenterY);
                    float radius=Math.Max(3,MathF.Sqrt((p.X-q.X)*(p.X-q.X)+(p.Y-q.Y)*(p.Y-q.Y)));
                    if(Inside(p,radius))g.Ring(p.X,p.Y,radius,radius,AvBlue,.76f,28);
                    g.Dot(p.X,p.Y,2,b.Disconnected?Mist:AvBlue);
                }
                if((_dxLayer&ProductionOverlay)!=0&&_dxCatalog.Values.Any(i=>i.Item.FactoryType==b.Type))
                    g.Corners(p.X-4,p.Y-4,8,8,b.Disconnected?Red:_world.ProductionQueueCount(b)>0?Online:Snow,3);
            }
        if((_dxLayer&16)!=0)
        {
            _dxLast.Clear();
            foreach(var u in _dxHistory)
            {
                var p=Pos(u.X,u.Y);
                if(Inside(p)&&_dxLast.TryGetValue(u.Id,out var prev)&&u.T-prev.T<Dx.TraceStepMs*.0025f)
                {
                    var q=Pos(prev.X,prev.Y);
                    if(Inside(q))
                    {
                        float a=1-(_world.MatchSeconds-u.T)*1000/Dx.TrailMs;
                        g.Line(q.X,q.Y,p.X,p.Y,Amber,Math.Clamp(a,.08f,.98f),mini?1:2);
                        if(!mini)g.Dot(p.X,p.Y,1.7f,Amber,Math.Clamp(a,0,1));
                    }
                }
                _dxLast[u.Id]=u;
            }
        }
        float f=mini?9:13;
        g.Text("N",l+w/2,t+1,f,Snow,1,.5f);
        g.Text("S",l+w/2,t+h-f-4,f,Snow,1,.5f);
        g.Text("W",l+2,t+h/2-f/2,f,Snow);
        g.Text("E",l+w-2,t+h/2-f/2,f,Snow,1,1);
    }

    private void DrawDxSlot(Slot slot,float x,float y,float w,float h)
    {
        if(slot.Weapon!=null)return;
        var g=new OpsCanvas(Input,Width,Height,Renderer,SidebarScale);
        x/=g.S;y/=g.S;w/=g.S;h/=g.S;
        string id=AvId(slot);
        if(_dxStars.Contains(id))g.Box(x+2,y+1,12,2,AvBlue);
        if(_dxReady.Contains(id)||_dxAlerts.Contains(id))g.Dot(x+w-5,y+h-6,3,_dxReady.Contains(id)?Online:Amber);
        if(_world.Loops.Contains(id))g.Text("∞",x+22,y+1,14,Online);
        if(slot.Item.ProductType!=null&&_world.ActiveBill(PlayerOwner,id) is {} bill)
            g.Box(x+1,y+h-2,(w-2)*bill.Progress,2,bill.Held?Mist:bill.Waiting?Amber:bill.Ready?Online:AvBlue);
        if(slot.Item.StructureType!=null&&Dx.Rebuild)
        {
            for(int i=_world.Ruins.Count-1;i>=0;i--)
            {
                var loss=_world.Ruins[i];if(loss.Type!=id)continue;
                AvButton(g,x+w-28,y,28,16,"重建","dxRuin",data:loss,ink:Amber,font:10);
                break;
            }
        }
        if(DeckMotion&&g.Hit(x,y,w,h)&&DeckLayers>=2)
        {
            float a=Math.Clamp(g.X-x,5,w-5);
            for(int n=0;n<4;n++)g.Line(x+a-3+n,y+2,x+a+1+n,y+h-2,Snow,.06f);
        }
        if(_dxFlash==id&&(_elapsed-_dxPulse)*1000<Dx.FlashMs)
        {
            g.Corners(x,y,w,h,Online,9);
            if(DeckMotion)g.Glow(x+w*.5f,y+3,15,Online,.27f);
        }
    }
    private void DrawDrawerRail(OpsCanvas g)
    {
        float left=SidebarLeft/g.S,top=SidebarCameoTop/g.S,end=SidebarFooterTop/g.S;
        if(MiniRadarLayersVisible)
            DrawDrawerMap(g,RadarX/g.S,RadarY/g.S,_radar.Width,_radar.Height,true);
        if(_world.Credits<_dxWarning)
        {
            if(AvRules.RailShortcuts)g.Box(left+40,_avWeatherFold && _weatherSlide.Reveal==0?41:23,88,1,Amber);
            else g.Box(left+35,37,98,2,Amber);
        }
        int j=0;
        foreach(string id in _dxStars)
        {
            if(Choices.Any(c=>AvId(c)==id))continue;
            int index=Choices.Count-First+j++;
            if(index>=SidebarCameoRows*2)break;
            var (x,y,w,h)=BuildButtonRect(index);
            string key=_dxCatalog[id].Item.ProductType==null?id:BaseAircraftArtType(id);
            if(_cameos.TryGetValue(key,out var tex))Renderer.Draw(tex,x,y,w,h,.86f);
            else g.Text(DeckTitle(id),(x+w/2)/g.S,(y+h/2)/g.S,11,Snow,1,.5f,w/g.S-3);
            g.Corners(x/g.S,y/g.S,w/g.S,h/g.S,AvBlue,6);
            g.Box(x/g.S,y/g.S,24,14,Lens);g.Text("常用",x/g.S+1,y/g.S,10,AvBlue);
            Area(g,x/g.S,y/g.S,w/g.S,h/g.S,"dxGo",1,id);
        }
        if(!DeckMotion||DeckLayers==0)return;
        if((_elapsed-_dxDim)*1000<Dx.FlashMs)g.Box(left+21,top,126,end-top,Night,.24f);
        if(GraphicsQuality.Active.DrawerGlass)
        {
            float shutter=1-(_elapsed-_dxTabAt)*1000/Math.Max(1,Dx.SlideMs);
            if(shutter>0)
                for(float a=top;a<end;a+=12)g.Box(left+21,a,126,Math.Min(end-a,10*shutter),Lens,.55f);
            if(Dx.WeatherGlass)
            {
                var kind=LocalWeather.Type;
                if(kind==WeatherType.Sandstorm)g.Box(left+4,45,160,end-45,(182,133,73),.086f);
                if(kind==WeatherType.Storm||WeatherRules.RainLevel(kind)>0)
                    for(int i=0;i<19;i++)
                    {
                        float x=left+7+i*37%151,y=49+(i*73+_elapsed*(7+i%5*4))%(end-67);
                        g.Line(x,y,x+.6f,y+5,Frost,.14f);g.Dot(x+.6f,y+5,1,Frost,.29f);
                    }
            }
        }
        float step=(_elapsed-_dxBorn)*1000/Math.Max(1,Dx.StartMs);
        if(Dx.Startup&&step<1)
        {
            // 整合按钮占据原启动灯位置，指示灯沿左侧边框排列。
            float start=AvRules.RailShortcuts?46:0;
            float sweep=start+step*(end-start);
            for(int i=0;i<4;i++)
                g.Dot(left+(AvRules.RailShortcuts?4.5f:10),10+i*9,AvRules.RailShortcuts?1.5f:2,step*5>i?Online:Steel);
            g.Line(left+5,sweep,left+163,sweep,AvBlue,.43f);
        }
    }
}
#endif
