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
    private readonly record struct Contact(float X,float Y,float Time,bool WasInFog,float FirstSeen);
    private readonly Dictionary<int,Contact> _traces=new();
    private readonly List<int> _expiredContacts=new();
    private bool _lens;
    private float _lensX,_lensY;
    private bool AlarmLive => (_elapsed-_alarmAt)*1000<DeckRules.AlarmMs;
    private float LensScale => _lens?DeckRules.LensZoom:1;
    private float RadarX=>MinimapLeft+_radar.Left*SidebarScale;
    private float RadarY=>MinimapTop+_radar.Top*SidebarScale;
    private (float X,float Y) ScreenRadar(float x,float y)
    {
        var p=_radar.Point(x,y);
        return (RadarX+(p.X-_lensX)*LensScale*SidebarScale,RadarY+(p.Y-_lensY)*LensScale*SidebarScale);
    }
    private bool DeckRadarWorld(out float x,out float y)
    {
        float u=(Input.MouseX-RadarX)/SidebarScale,v=(Input.MouseY-RadarY)/SidebarScale;
        x=y=0;
        if(u<0||v<0||u>=_radar.Width||v>=_radar.Height)return false;
        (x,y)=_radar.World(_lensX+u/LensScale,_lensY+v/LensScale);
        return _world.IsInside(x,y);
    }

    private void UpdateLens()
    {
        bool was=_lens;
        _lens=_scopeReady&&DeckRules.ZoomRadar&&Input.IsKeyDown(DeckRules.LensKey)&&
            Input.MouseX>=RadarX&&Input.MouseY>=RadarY&&Input.MouseX<RadarX+_radar.Width*SidebarScale&&
            Input.MouseY<RadarY+_radar.Height*SidebarScale;
        if(!_lens){_lensX=_lensY=0;return;}
        if(was)return;
        // Anchor the same world point to the cursor on entry. Subsequent motion is fine aiming.
        _lensX=(Input.MouseX-RadarX)/SidebarScale*(1-1/LensScale);
        _lensY=(Input.MouseY-RadarY)/SidebarScale*(1-1/LensScale);
    }

    private void UpdateTraces()
    {
        // A boundary cell can stay visible just as an enemy leaves it. Clear that mark
        // only when the cell has actually been scouted again, or when the timer expires.
        _expiredContacts.Clear();
        foreach(var pair in _traces)
        {
            var p=pair.Value;
            bool covered=!_world.Fog.IsVisible(p.X,p.Y);
            if(_elapsed-p.Time>=DeckRules.HistorySec || (p.WasInFog&&!covered))
                _expiredContacts.Add(pair.Key);
            else if(covered&&!p.WasInFog)_traces[pair.Key]=p with {WasInFog=true};
        }
        foreach(var key in _expiredContacts)_traces.Remove(key);
        foreach(var u in _world.Units)
        {
            if(u.Owner==PlayerOwner||IsHiddenFromPlayer(u)||!_world.OnRadar(u,PlayerOwner))continue;
            if(u.IsLoaded||u.IsDead){_traces.Remove(u.Id);continue;}
            if(_traces.Count<DeckRules.Contacts||_traces.ContainsKey(u.Id))
            {
                float since=_traces.TryGetValue(u.Id,out var prior)?prior.FirstSeen:_elapsed;
                _traces[u.Id]=new(u.X,u.Y,_elapsed,false,since);
            }
        }
    }

    private void DrawDeckRadar()
    {
        var g=new OpsCanvas(Input,Width,Height,Renderer,1);
        float s=SidebarScale,l=RadarX,t=RadarY,w=_radar.Width*s,h=_radar.Height*s;
        if(AlarmLive)
        {
            var a=_radar.Point(_alarmX,_alarmY);
            var v=ScreenToTile(SidebarLeft/2,Height/2);
            var b=_radar.Point(v.X,v.Y);
            float dx=a.X-b.X,dy=a.Y-b.Y;
            float k=Math.Max(.01f,Math.Max(Math.Abs(dx)/w,Math.Abs(dy)/h));
            float x=l+w/2+dx/(2*k),y=t+h/2+dy/(2*k);
            g.Box(x-4*s,y-3*s,8*s,6*s,Amber,.96f);
            if(DeckLayers>0)g.Glow(x,y,14*s,Amber,.64f);
        }
        if(!_scopeReady||w<1||h<1)return;
        if(_lens)
        {
            float z=LensScale,fx=_minimapTerrain.Width/(float)_radar.Width,fy=_minimapTerrain.Height/(float)_radar.Height;
            Renderer.DrawRegion(_minimapTerrain,_lensX*fx,_lensY*fy,_minimapTerrain.Width/z,_minimapTerrain.Height/z,l,t,w,h);
            if(!_weatherLab)
            {
                float cw=w*z/(_radar.Projected?_radar.Width:_mapSize),ch=h*z/(_radar.Projected?_radar.Height:_mapSize);
                foreach(var run in _radarFogRuns)
                {
                    float x=run.X*cw-_lensX*s*z,y=run.Y*ch-_lensY*s*z;
                    float x0=Math.Max(0,x),y0=Math.Max(0,y);
                    float width=Math.Min(w,x+run.Width*cw)-x0,height=Math.Min(h,y+ch)-y0;
                    if(width>0&&height>0)g.Box(l+x0,t+y0,width,height,(0,0,0),run.Alpha);
                }
            }
            g.Corners(l,t,w,h,Ice,13);
            g.Box(l,t,30*s,15*s,Lens);g.Text("×"+DeckRules.LensZoom,l+4*s,t,11*s,Ice);
        }
        bool Inside((float X,float Y) p,float border=3)=>p.X>=l+border&&p.X<l+w-border&&p.Y>=t+border&&p.Y<t+h-border;
        float sweep=(_elapsed*1000/DeckRules.SweepMs)%1;
        void Echo(float x,float y,Ink tint,float age)
        {
            if(age<0||age>=1)return;
            var p=ScreenRadar(x,y);
            float r=(4+(DeckMotion?age*9:3))*s;
            if(Inside(p,r+1))g.Ring(p.X,p.Y,r,r,tint,.84f*(1-age),16);
        }
        if(FieldArt)
        {
            if(AlarmLive)Echo(_alarmX,_alarmY,Red,(_elapsed-_alarmAt)*1000/DeckRules.AlarmMs);
            if(_world.SelectedStructure is {HasRally:true,IsDead:false} factory && factory.Owner==PlayerOwner)
                Echo(factory.RallyX+.5f,factory.RallyY+.5f,Online,DeckMotion?sweep:0);
        }
        void ContactAt(float tx,float ty,bool friendly)
        {
            var p=ScreenRadar(tx,ty);
            if(!Inside(p))return;
            var c=friendly?Frost:Red;
            if(_lens)g.Box(p.X-2*s,p.Y-2*s,4*s,4*s,c);
            if(DeckLayers<2||!CommandSettings.Scan)return;
            float delta=(sweep-(p.Y-t)/h+1)%1;
            if(delta<.15f)g.Glow(p.X,p.Y,6*s,c,.55f*(1-delta/.15f));
        }
        if(!UseAlliedSignal&&(_lens||DeckLayers>=2&&CommandSettings.Scan))
        {
            foreach(var d in _world.Structures)if(!d.IsDead&&!IsHiddenFromPlayer(d))ContactAt(d.CenterX,d.CenterY,d.Owner==PlayerOwner);
            foreach(var u in _world.Units)if(_world.OnRadar(u,PlayerOwner)&&!IsHiddenFromPlayer(u))ContactAt(u.X,u.Y,u.Owner==PlayerOwner);
        }
        foreach(var last in _traces.Values)
        {
            float age=_elapsed-last.Time;
            if(age<=0)
            {
                if(FieldArt) Echo(last.X,last.Y,Amber,(_elapsed-last.FirstSeen)*1000/DeckRules.FeedbackMs);
                continue;
            }
            var p=ScreenRadar(last.X,last.Y);if(!Inside(p,6*s))continue;
            g.Ring(p.X,p.Y,4*s,4*s,Amber,1-age/DeckRules.HistorySec,10);
            if(Math.Abs(Input.MouseX-p.X)<9*s&&Math.Abs(Input.MouseY-p.Y)<9*s)
                g.Text($"最后目击  {age:0.0} 秒前",l-13*s,t+6*s,13*s,Amber,1,1);
        }
        if(DeckRadarWorld(out var tx,out var ty))
        {
            var a=GroundPointOf(tx,ty);
            if(a.X>20&&a.X<SidebarLeft-20&&a.Y>20&&a.Y<Height-20)
                g.Corners(a.X-18,a.Y-12,36,24,Ice,9,1);
            var p=ScreenRadar(tx,ty);
            g.Line(l,p.Y,l+w,p.Y,Ice,.45f);g.Line(p.X,t,p.X,t+h,Ice,.45f);
        }
        else if(Input.MouseX<SidebarLeft&&!IsPointerOverInterface())
        {
            var tile=_superWeaponTargeting!=null?ScreenToTile(Input.MouseX,Input.MouseY):SurfacePointAt(Input.MouseX,Input.MouseY);
            var p=ScreenRadar(tile.X,tile.Y);
            if(Inside(p,6*s))
            {
                var color=_superWeaponTargeting!=null?Amber:Snow;
                g.Line(p.X-5*s,p.Y,p.X+5*s,p.Y,color,.88f);
                g.Line(p.X,p.Y-5*s,p.X,p.Y+5*s,color,.88f);
                if(_superWeaponTargeting is {} sw)
                {
                    float radius=GameWorld.SuperWeaponRadiusFor(sw.Type);
                    g.Ring(p.X,p.Y,Math.Min(6,radius*_radar.ScaleX)*s,Math.Min(6,radius*_radar.ScaleY)*s,Amber,.95f);
                }
            }
        }
        float start=(_elapsed-_restartAt)*1000/DeckRules.FeedbackMs;
        if(!UseAlliedSignal&&start<1&&DeckLayers>0)
        {
            g.Line(l,t+h*start,l+w,t+h*start,Ice,.72f,1.5f);
            g.Text("校准 "+(int)(100*start)+"%",l+5*s,t+h-16*s,11*s,Ice);
        }
    }

    private void DrawInstruments()
    {
        float s=SidebarScale,x=SidebarLeft/s,now=_elapsed;
        var g=new OpsCanvas(Input,Width,Height,Renderer,s);
        int layers=DeckLayers;
        if(!_hadPower)
        {
            float transient=layers>0?Math.Clamp(1-(now-_voltageAt)*1000/DeckRules.PulseMs,0,1):0;
            g.Box(x,0,168,g.H,Lens,.12f+.26f*transient);
            g.Box(x+6,18,156,2,Amber);
            g.Text("备用电源",x+84,112,12,Amber,1,.5f);
        }
        if(layers>0)
        {
            float breath=.65f+.13f*MathF.Sin(now*2);
            g.Line(x+14,19,x+155,19,_hadPower?Frost:Amber,.8f);
            g.Line(x+22,SidebarCameoTop/s-1,x+146,SidebarCameoTop/s-1,Ice,.36f);
            if(_scopeReady)g.Box(x+142,41,13,2,Online,breath);
            if(layers>=3 && g.Hit(x,0,168,157))
            {
                float cx=Math.Clamp(g.X,x+27,x+140);
                for(int i=0;i<layers*3;i++)
                    g.Line(cx-2*i,50,cx+16-2*i,151,Snow,.035f);
            }
            if(DeckRules.WeatherTint && _world.Weather.IsActive)
            {
                var kind=_world.Weather.Type;
                bool sand=kind==WeatherType.Sandstorm;
                if(sand||kind==WeatherType.Storm||WeatherRules.RainLevel(kind)>0)
                {
                    float a=_world.Weather.Intensity*(sand?.14f:.07f);
                    if(kind==WeatherType.Storm)a+=.17f*MathF.Pow(Math.Max(0,MathF.Sin(now*2.4f)),36);
                    g.Box(x+5,20,158,137,sand?Amber:Frost,a);
                }
            }
            if((now-_baseHit)*1000<DeckRules.PulseMs)
                for(int i=0;i<layers*2;i++)g.Box(x+10,49+(int)(now*310+i*37)%102,148,2,Frost,.21f);
        }
        float test=(now-_testAt)*1000/DeckRules.SelfTestMs;
        if(test<1)
        {
            int index=(int)(test*5);
            float a=index switch {0=>0,1=>48,2=>158,3=>SidebarCameoTop/s,_=>SidebarFooterTop/s};
            float b=index switch {0=>45,1=>109,2=>69,3=>SidebarFooterTop/s-a,_=>26};
            g.Corners(x+4,a+1,160,b-2,Online,13,1);
            g.Box(x+15,21,138,22,Lens,.94f);
            g.Text("设备自检   0"+(index+1)+" / 05",x+84,24,12,Online,1,.5f);
        }
    }

}
#endif
