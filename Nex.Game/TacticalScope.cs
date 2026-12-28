#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using Nex.Core;
using Nex.Engine;
using static Nex.App.OpsCanvas;
using Ink=(byte R,byte G,byte B);

namespace Nex.App;

// Normalized radar coordinates, independent of map projection and interface scale.
public readonly record struct ScopeView(float X,float Y,float Zoom)
{
    public static ScopeView Full=>new(0,0,1);
    public (float X,float Y) At(float u,float v)=>(X+u/Zoom,Y+v/Zoom);
    public (float X,float Y) Screen(float x,float y)=>((x-X)*Zoom,(y-Y)*Zoom);
    public ScopeView Place(float x,float y)
    {
        float edge=1-1/Zoom;
        return new(Math.Clamp(x,0,edge),Math.Clamp(y,0,edge),Zoom);
    }
    public ScopeView Scale(float u,float v,float factor,float limit)
    {
        var a=At(u,v);
        float z=Math.Clamp(Zoom*factor,1,limit);
        return new ScopeView(0,0,z).Place(a.X-u/z,a.Y-v/z);
    }
}

public sealed partial class Ra2Game
{
    private ScopeView _scopeView=ScopeView.Full,_scopeStart;
    private Texture? _detailTerrain;
    private bool _scopeWide,_scopeMoving;
    private float _scopePressX,_scopePressY;
    private AvHit? _scopeGrab;
    private int _wheelRest,_wheelGroup=-1;
    private bool Tactical=>HasDrawer&&Dx.TacticalZoom;
    private bool ScopeWide=>_scopeWide||_dxPress==PressKind.Peek;
    private float ScopeWidth=>Math.Min(AvRight-32,ScopeWide?854:404);
    private float ScopeHeight(float height,float w)=>Math.Min(height-100,100+(w-24)*_radar.Height/_radar.Width);
    private void ResetScope()
    {
        _scopeView=ScopeView.Full;_scopeWide=false;_scopeGrab=null;
        _wheelRest=0;_wheelGroup=-1;
    }
    internal static int WheelRows(ref int rest,int delta,int step)
    {
        if(Math.Sign(delta)!=Math.Sign(rest))rest=0;
        rest+=delta;
        int rows=rest/120;
        rest%=120;
        return -rows*step;
    }
    private void SidebarWheel()
    {
        if(Input.WheelDelta==0)return;
        if(!HasDrawer)
        {
            if(Input.MouseX>=SidebarLeft&&Input.MouseY>=SidebarCameoTop)
                Scroll(-Math.Sign(Input.WheelDelta)*Math.Max(1,(int)Math.Abs(Input.WheelDelta/120f)));
            return;
        }
        int group=Tab*4+(Tab==3?_branch:0);
        if(_wheelGroup!=group){_wheelRest=0;_wheelGroup=group;}
        if(Input.MouseX<SidebarLeft||Input.MouseY<TabsY||Input.MouseY>=SidebarFooterTop||
            SkillModal||_avHidden||_deckPage==SalePage||_dxPress!=PressKind.None||MaxScroll==0)
        {_wheelRest=0;return;}
        int rows=WheelRows(ref _wheelRest,Input.WheelDelta,Dx.WheelRows);
        if(rows!=0){Scroll(rows);_lastHover=-1;}
    }
    private (float X,float Y) ScopeWorld(AvHit a)
    {
        var uv=_scopeView.At((Input.MouseX-a.X)/a.W,(Input.MouseY-a.Y)/a.H);
        return _radar.World(uv.X*_radar.Width,uv.Y*_radar.Height);
    }
    private (float X,float Y) ScopePos(float x,float y,float l,float t,float w,float h)
    {
        var p=_radar.Point(x,y);
        var uv=_scopeView.Screen(p.X/_radar.Width,p.Y/_radar.Height);
        return (l+uv.X*w,t+uv.Y*h);
    }
    private void ScopeScale(float u,float v,float steps)
    {
        if(!_scopeReady||_avJammed)return;
        _scopeGrab=null;
        _scopeView=_scopeView.Scale(u,v,MathF.Pow(1+Dx.ZoomStepPct*.01f,steps),Dx.ZoomLimit);
    }
    private bool ScopeWheel(float steps)
    {
        if(!Tactical||SkillModal||_avHidden||_matchOver||_deckPage is SalePage or RadioPage)return false;
        if(_deckPage==RadarPage&&AvPick() is {Id:"map"} a)
        {
            ScopeScale((Input.MouseX-a.X)/a.W,(Input.MouseY-a.Y)/a.H,steps);
            return true;
        }
        if(Input.MouseX<SidebarLeft||!_scopeReady||_avJammed||!DeckRadarWorld(out float x,out float y))return false;
        if(_deckPage!=RadarPage)
        {
            if(steps<=0||_deckPage!=0)return true;
            _scopeView=ScopeView.Full;_scopeWide=false;AvOpen(RadarPage);
        }
        var p=_radar.Point(x,y);
        ScopeScale(.5f,.5f,steps);
        float half=.5f/_scopeView.Zoom;
        _scopeView=_scopeView.Place(p.X/_radar.Width-half,p.Y/_radar.Height-half);
        return true;
    }
    private bool ScopeGesture(BattleButton b)
    {
        if(_scopeGrab is not {} a)return false;
        if(b==BattleButton.Cancel||b==BattleButton.RightDown||b==BattleButton.Hotkey){_scopeGrab=null;return false;}
        if(b!=BattleButton.LeftUp)return false;
        ScopeMotion();_scopeGrab=null;
        if(!_scopeMoving&&_deckPage==RadarPage&&_scopeReady&&!_avJammed&&AvPick()?.Id=="map")
        {
            var p=ScopeWorld(a);
            if(!Dx.RadarLayers||!DrawerFactoryAt(p.X,p.Y,_scopeView.Zoom))AvMapFocus(a);
        }
        return true;
    }
    private void ScopeMotion()
    {
        if(_scopeGrab is not {} a)return;
        if(!_scopeReady||_avJammed||_deckPage!=RadarPage||_avHidden){_scopeGrab=null;return;}
        float dx=Input.MouseX-_scopePressX,dy=Input.MouseY-_scopePressY;
        if(!_scopeMoving&&Math.Abs(dx)+Math.Abs(dy)<Dx.DragPx*AvScale)return;
        _scopeMoving=true;
        if(_scopeStart.Zoom<=1){if(AvPick()?.Id=="map")AvMapFocus(a);return;}
        _scopeView=_scopeStart.Place(_scopeStart.X-dx/a.W/_scopeStart.Zoom,_scopeStart.Y-dy/a.H/_scopeStart.Zoom);
    }
    private void ScopeAction(AvHit a)
    {
        if(a.N==2)_scopeWide=!_scopeWide;
        else if(a.N==0)_scopeView=ScopeView.Full;
        else ScopeScale(.5f,.5f,a.N);
    }

    private readonly List<(float X,float Y,Structure Site)> _scopeSites=new();
    private void DrawScopeNames(OpsCanvas g,float l,float t,float w,float h)
    {
        // Place labels outside the contacts. Each column is ordered from north to south.
        _scopeSites.Sort(static (a,b)=>a.Y.CompareTo(b.Y));
        float mid=l+w/2,left=t+12,right=left;
        foreach(var (x,y,site) in _scopeSites)
        {
            bool east=x>=mid;
            float tx=east?l+w-114:l+12;
            if(east?x>=tx-14:x<=tx+114)continue;
            float ty=Math.Max(east?right:left,y-21);
            if(ty>t+h-40)continue;
            if(east)right=ty+34;else left=ty+34;
            float edge=east?tx:tx+100;
            var color=site.Disconnected?Amber:AvBlue;
            float elbow=east?x+10:x-10;
            g.Line(x,y,elbow,ty+12,color,.76f);
            g.Line(elbow,ty+12,edge,ty+12,color,.76f);
            g.Box(tx,ty,100,25,Lens,.94f);
            g.Box(edge-1,ty,2,25,color);
            g.Text(DeckTitle(site.Type),tx+6,ty+3,12,Snow,max:88);
            Meter(g,tx+5,ty+21,90,site.Hp/site.MaxHp,color,1.5f);
        }
    }
    private void DrawScope(OpsCanvas g,float x,float y,float w,float h)
    {
        float bar=y+h-39;
        AvButton(g,x+w-263,y+7,65,29,ScopeWide?"缩略":"展开","scope",2,lit:ScopeWide);
        AvButton(g,x+w-166,bar,38,28,"−","scope",-1,font:16);
        AvButton(g,x+w-125,bar,71,28,$"{_scopeView.Zoom:0.##}×","scope",0,lit:_scopeView.Zoom>1);
        AvButton(g,x+w-51,bar,38,28,"+","scope",1,font:15);
        if(!_scopeReady){DrawSignalMessage(g,x+w/2,y+h/2);return;}
        float scale=Math.Min((w-24)/_radar.Width,(h-100)/_radar.Height);
        float rw=_radar.Width*scale,rh=_radar.Height*scale,l=x+(w-rw)/2,t=y+48+(h-94-rh)/2;
        if(_avJammed){StaticNoise(g,l,t,rw,rh);g.Text("干扰   /   等待校准",x+15,bar+5,12,Amber);return;}
        var tex=_detailTerrain??_minimapTerrain;
        float z=_scopeView.Zoom;
        Renderer.DrawRegion(tex,_scopeView.X*tex.Width,_scopeView.Y*tex.Height,tex.Width/z,tex.Height/z,l*g.S,t*g.S,rw*g.S,rh*g.S);
        g.Box(l,t,rw,rh,Lens,.38f);
        _scopeSites.Clear();
        if(!_weatherLab)
        {
            float cw=z*rw/(_radar.Projected?_radar.Width:_mapSize),ch=z*rh/(_radar.Projected?_radar.Height:_mapSize);
            foreach(var f in _radarFogRuns)
            {
                float u=f.X*cw-_scopeView.X*rw*z,v=f.Y*ch-_scopeView.Y*rh*z;
                float left=Math.Max(0,u),top=Math.Max(0,v),right=Math.Min(rw,u+f.Width*cw),bottom=Math.Min(rh,v+ch);
                if(right>left&&bottom>top)g.Box(l+left,t+top,right-left,bottom-top,(0,0,0),f.Alpha);
            }
        }
        int div=8;
        while(div<z*5)div*=2;
        for(int i=1;i<div;i++)
        {
            var uv=_scopeView.Screen((float)i/div,(float)i/div);
            if(uv.X>0&&uv.X<1)g.Line(l+rw*uv.X,t,l+rw*uv.X,t+rh,AvPale,.13f);
            if(uv.Y>0&&uv.Y<1)g.Line(l,t+rh*uv.Y,l+rw,t+rh*uv.Y,AvPale,.13f);
        }
        float cx=l+rw/2,cy=t+rh/2,radius=Math.Min(rw,rh)*.413f;
        if(DeckLayers>=1&&Dx.ScopeSweep)
        {
            for(int i=1;i<=3;i++)g.Ring(cx,cy,radius*i/3,radius*i/3,AvBlue,.26f,84);
            for(int i=0;i<72;i++)
            {
                float angle=i*MathF.Tau/72,dx=MathF.Cos(angle),dy=MathF.Sin(angle);
                float a=radius-(i%6==0?7:3);
                g.Line(cx+dx*a,cy+dy*a,cx+dx*radius,cy+dy*radius,Frost,i%6==0?.72f:.35f);
            }
        }
        bool sweep=DeckLayers>0&&Dx.ScopeSweep;
        float phase=SweepPhase;
        if(sweep)DrawRadarBeam(g,l,t,rw,rh,phase,false);
        bool hot=g.Hit(l,t,rw,rh);string readout="滚轮缩放    点击定位    拖动平移";
        float near=144;
        if(hot)
        {
            var at=_scopeView.At((g.X-l)/rw,(g.Y-t)/rh);
            var q=_radar.World(at.X*_radar.Width,at.Y*_radar.Height);
            readout=$"X {q.X:0}    Y {q.Y:0}";
            g.Line(l,g.Y,l+rw,g.Y,Frost,.28f);
            g.Line(g.X,t,g.X,t+rh,Frost,.28f);
        }
        void Echo(float wx,float wy,float size,Ink ink,string type,bool own=false,float hp=0)
        {
            var p=ScopePos(wx,wy,l,t,rw,rh);
            float dx=p.X-l,dy=p.Y-t,edge=Math.Min(Math.Min(dx,rw-dx),Math.Min(dy,rh-dy));
            if(edge<size*.5f)return;
            g.Box(p.X-size*.5f,p.Y-size*.5f,size,size,ink);
            if(sweep&&DeckLayers>=2&&edge>9)
            {
                float age=(1+phase-MathF.Atan2(p.Y-cy,p.X-cx)/MathF.Tau)%1;
                if(age<.14f)g.Ring(p.X,p.Y,4+age*34,4+age*34,ink,.86f-age*6,18);
            }
            if(!hot)return;
            float d=(p.X-g.X)*(p.X-g.X)+(p.Y-g.Y)*(p.Y-g.Y);
            if(d>=near)return;
            near=d;readout=(type==""?"标记":DeckTitle(type))+$"   {wx:0},{wy:0}"+(own?$"   {hp:0%}":"");
        }
        foreach(var s in _world.Structures)
            if(!s.IsDead&&!IsHiddenFromPlayer(s))
            {
                Echo(s.CenterX,s.CenterY,7,s.Owner==PlayerOwner?AvBlue:Red,s.Type,s.Owner==PlayerOwner,s.Hp/s.MaxHp);
                if(ScopeWide&&z>=Dx.LabelZoom&&s.Owner==PlayerOwner&&rw>380)
                {
                    var q=ScopePos(s.CenterX,s.CenterY,l,t,rw,rh);
                    if(q.X>l+5&&q.X<l+rw-5&&q.Y>t+5&&q.Y<t+rh-5)_scopeSites.Add((q.X,q.Y,s));
                }
            }
        foreach(var u in _world.Units)
            if(_world.OnRadar(u,PlayerOwner)&&!IsHiddenFromPlayer(u))Echo(u.X,u.Y,4,u.Owner==PlayerOwner?Snow:Amber,u.Type,u.Owner==PlayerOwner,u.Hp/u.MaxHp);
        foreach(var pin in _avPins)Echo(pin.X,pin.Y,8,Online,"");
        if(Dx.RadarLayers)DrawDrawerMap(g,l,t,rw,rh,false);
        var mid=ScreenToTile(SidebarLeft/2,Height/2);
        var c=ScopePos(mid.X,mid.Y,l,t,rw,rh);
        if(c.X>=l+16&&c.X<=l+rw-16&&c.Y>=t+11&&c.Y<=t+rh-11)g.Corners(c.X-16,c.Y-11,32,22,Snow,6);
        if(_scopeSites.Count>0)DrawScopeNames(g,l,t,rw,rh);
        g.Text(readout,x+13,bar+6,12,near<144?Snow:AvPale,max:w-183);
        g.Corners(l,t,rw,rh,Frost,10);Area(g,l,t,rw,rh,"map");
    }
}
#endif
