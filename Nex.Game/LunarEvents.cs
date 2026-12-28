#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using Nex.Core;
using Nex.Engine;
using static System.MathF;
using Spot=Nex.App.LunarArt.Form;
using Pt=System.Numerics.Vector2;
namespace Nex.App;

public sealed partial class Ra2Game
{
    private sealed class Grain(Pt pos,Pt velocity,float h,float speed,float size,int kind)
    {
        public Pt P=pos,V=velocity;
        public float H=h,Dh=speed,Size=size,Age;
        public int Type=kind;
    }
    private sealed class Shot(Pt start,Pt end,float height,float goal,float arc,float seconds,int radius)
    {
        public Pt A=start,B=end;
        public float Time,Span=seconds,Start=height,End=goal,Top=arc;
        public int R=radius;
        public Pt Pos(float t)=>Pt.Lerp(A,B,t);
        public float Z(float t)=>float.Lerp(Start,End,t)+4*t*(1-t)*Top;
    }
    private readonly List<Grain> _fragments=new();
    private readonly List<Shot> _shells=new();
    private float _jumpTime;
    private void Spray(Pt p,int count,bool flash)
    {
        if(flash)_fragments.Add(new(p,Pt.Zero,8,0,110,2));
        for(int i=0;i<count;i++)
        {
            float a=_lunarRng.NextSingle()*Tau,k=_lunarRng.NextSingle();
            var vel=new Pt(Cos(a),Sin(a))*(.12f+k*(flash?2.7f:1.1f));
            _fragments.Add(new(p,vel,2,(flash?24:9)+k*(flash?68:15),flash?2+4*k:1+k,flash&&i%3==0?1:0));
        }
    }
    private float SightRange(Unit u)=>Math.Clamp(11+Alt(Driver(u))*1.8f,6,24);
    private bool Visible(Unit u,Pt p)
    {
        Pt origin=Driver(u);
        float dist=Pt.Distance(origin,p);
        if(dist>SightRange(u))return false;
        float a=Alt(origin)+1.15f+_lunarBounce/15,b=Alt(p)+.92f;
        for(float t=.24f;t<dist-.25f;t+=.22f)
            if(Alt(Pt.Lerp(origin,p,t/dist))>float.Lerp(a,b,t/dist))return false;
        return true;
    }
    private void Fire(Unit u,Pt p,bool arc)
    {
        Pt pos=Driver(u);float d=Pt.Distance(pos,p);
        _shells.Add(new(pos,p,Alt(pos)+1.15f+_lunarBounce/15,Alt(p)-.1f,arc?Max(6,d*.38f):0,
            Math.Clamp(d/(arc?10:17),.45f,3.2f),arc?_moonOps.Shell:62));
        _fragments.Add(new(pos,Pt.Zero,19+_lunarBounce,0,37,2));
    }
    private void Meteor(Pt p)=>_shells.Add(new(p+new Pt(-2,5),p,Alt(p)+29,Alt(p),0,1.22f,83));
    private void Collapse(Pt p)
    {
        Dig(p,102);Spray(p,37,true);
        for(int i=0;i<12;i++)
        {
            float a=i*Tau/12;
            var v=new Pt(Cos(a),Sin(a));
            _fragments.Add(new(p+v*1.4f,v*2,18,3,5+i%4,1));
        }
        Inform("月震  /  局部塌陷，注意滚石");
    }
    private void TickDebris(float dt)
    {
        for(int i=_shells.Count-1;i>=0;i--)
        {
            var s=_shells[i];float last=s.Time;
            s.Time=Min(1,last+dt/s.Span);
            int steps=Math.Max(1,(int)Ceiling(Pt.Distance(s.A,s.B)*(s.Time-last)*8));
            for(int j=1;j<=steps;j++)
            {
                float t=float.Lerp(last,s.Time,j/(float)steps);
                var p=s.Pos(t);float h=s.Z(t)-Alt(p);
                bool cover=false;
                if(h<2.65f)foreach(var o in _lunarSites)
                    if(o.Type==Spot.Boulder && h<o.Scale*2.4f && Pt.Distance(o.At,p)<o.Scale*.82f){cover=true;break;}
                if(h>0 && !cover && t<1)continue;
                int rocks=_lunarSites.RemoveAll(o=>o.Type==Spot.Boulder && Pt.Distance(o.At,p)<s.R/40f);
                if(rocks>0){_ore++;Inform("岩体破碎  /  回收金属 +1");}
                Dig(p,s.R);Spray(p,54,true);_shells.RemoveAt(i);break;
            }
        }
        for(int i=_fragments.Count-1;i>=0;i--)
        {
            var f=_fragments[i];f.Age+=dt;
            if(f.Type==2){if(f.Age>.29f)_fragments.RemoveAt(i);continue;}
            float z=Alt(f.P);f.P+=f.V*dt;
            f.H+=(z-Alt(f.P))*15+f.Dh*dt;f.Dh-=96*dt;
            if(f.H<0)
            {
                if(f.Type==0 || f.Age>4){_fragments.RemoveAt(i);continue;}
                f.Dh=Max(0,-f.Dh*.34f);f.H=0;
                var x=new Pt(.18f,0);var y=new Pt(0,.18f);
                f.V+=dt*6*new Pt(Alt(f.P-x)-Alt(f.P+x),Alt(f.P-y)-Alt(f.P+y));
                f.V*=Exp(-dt*1.45f);
            }
            if(f.Age>5)_fragments.RemoveAt(i);
        }
    }
    private void SpanRift()
    {
        if(_bridge){Inform("主裂谷已贯通");return;}
        _bridge=true;Dig(Cell(0,300),246,true,true);
        _machinePos=Cell(48,80);_machineTime=4;Inform("工程车  /  主裂谷栈桥已贯通");FocusLunar(14);
    }
    private void WorkAt(Pt p,int mode,Unit u)
    {
        if(mode==1 || mode==2){Fire(u,p,mode==2);return;}
        if(mode==3){
            Dig(p,106,true);_machineTime=3;_machinePos=p+new Pt(.84f,-.84f);
            Spray(p,18,false);Inform("工程车  /  地基已回填");return;
        }
        if(mode==4){Meteor(p);return;}
        if(mode==5){Collapse(p);return;}
        if(_ore<2 || _water<1){Inform("前哨站需要 2 金属和 1 水冰，Tab 可查看冰区");return;}
        for(int i=-1;i<=1;i++)for(int j=-1;j<=1;j++){
            Pt q=p+new Pt(i,j);
            if(!ClearSite(q) || Abs(Alt(q)-Alt(p))>.35f || Pt.Distance(Driver(u),p)<1.6f)
            {Inform("需要平整的 3 × 3 空地，试试 V 回填");return;}
        }
        _lastTrace=-1;_ore-=2;_water--;_lunarSites.Add(new(Spot.Beacon,p,1.3f,"前哨站"){Done=true});
        RestorePassage();Inform("前哨站建成  /  区域照明开启");
    }
    private Pt Pointed(LunarGround g)
    {
        var (x,y)=g.Pick((Input.MouseX+_cameraX-_viewOriginX)/Zoom,(Input.MouseY+_cameraY-_viewOriginY)/Zoom-_mapSize*15);
        return new(x+.5f,y+.5f);
    }
    private LunarSite? SelectLunarSite()
    {
        LunarSite? hit=null;float best=1;
        foreach(var s in _lunarSites)
        {
            if(s.Name.Length==0)continue;
            var c=LunarPoint(s.At.X,s.At.Y);float k=s.Scale*Zoom;
            const float w=54,h=39;
            float d=new Pt((Input.MouseX-c.X)/(w*k),(Input.MouseY-c.Y+.68f*h*k)/(h*1.08f*k)).LengthSquared();
            if(d<best){best=d;hit=s;}
        }
        return hit;
    }
    private bool UpdateExpedition(Unit u,LunarGround g,float dt)
    {
        if(CameraKey(0x70))_manualPage=!_manualPage;
        if(CameraKey(9)){_location=_location>=15?9:_location+1;FocusLunar(_location);}
        if(CameraKey('9'))_location=9;
        if(CameraKey('N')){_cycle=_dynamicSun=false;_dark=_night<.5f;}
        if(CameraKey('T') && _solarRules.Enabled){
            _cycle=!_cycle;_dynamicSun=true;_dark=false;_lastTrace=-1;MoonClock(0);
            Inform(_cycle?$"动态日照  /  {_solarRules.Seconds:0.#} 秒一轮":"已固定当前太阳位置");
        }
        if(CameraKey('Y')&&_solarRules.Enabled&&_solarRules.Eclipse>0){_eclipseAge=0;Inform($"日食  /  {_solarRules.Eclipse:0.#} 秒后恢复");}
        if(CameraKey('U')&&_solarRules.Enabled&&_solarRules.Transit>0){_shipAge=0;Inform("轨道飞船经过上空");}
        if(CameraKey('I'))_scanner=!_scanner;
        if(CameraKey('X')){
            _world.OrderStop(u);_goingTo=null;_manualDrive=true;_instrument=0;
        }
        if(CameraKey('B'))SpanRift();
        if(CameraKey('J')&&_jumpTime<=0)_jumpTime=1.85f;
        if(CameraKey('E')){
            LunarSite? s=null;float best=2.5f;
            foreach(var o in _lunarSites){
                float d=Pt.Distance(o.At,Driver(u))-o.Radius;
                if(o.Name.Length>0 && d<best){best=d;s=o;}
            }
            if(s!=null)UseSite(u,s);else Inform("附近没有设施，点击地标可自动驶近");
        }
        for(int i=0;i<6;i++)if(CameraKey("FGVMQC"[i]))_instrument=_instrument==i+1?0:i+1;
        if(Input.RightPressed)_instrument=0;
        if(!_pauseDrive)
        {
            _expTime+=dt;_notificationTime-=dt;_machineTime-=dt;
            MoonClock(dt);
            if(!_dynamicSun)_night=float.Lerp(_night,_dark?1:0,Min(1,dt*3));
            Pt v=Plain(Driver(u));float soft=LunarSoil.Soft(v.X,v.Y);
            float momentum=1+Math.Clamp(-g.Grade(u)*.94f,-.18f,.32f);
            g.RollingFactor=float.Lerp(g.RollingFactor,(u.HasRemainingPath?momentum:1)*(1-soft*.38f),Min(1,dt*1.9f));
            bool falling=_jumpTime>0;
            _jumpTime=Max(0,_jumpTime-dt);
            float j=_jumpTime/1.85f;
            _lunarBounce=4*j*(1-j)*_moonOps.Jump-soft*4;
            if(falling && j==0)Spray(Driver(u),26,false);
            if(u.HasRemainingPath && j==0 && (_dustDelay-=dt)<0){
                _dustDelay=.082f;Spray(Driver(u)-new Pt(Cos(u.BodyAngle),Sin(u.BodyAngle))*.42f,3,false);
            }
            if(_goingTo is {} site)
            {
                if(Pt.Distance(Driver(u),site.At)<site.Radius+2.1f)UseSite(u,site);
                else if(!u.HasRemainingPath){_goingTo=null;Inform("路径中断，请尝试从另一侧接近");}
            }
            Pt Nearby()=>Driver(u)+new Pt(_lunarRng.Next(-8,9),_lunarRng.Next(-8,9));
            if(_expTime>=_nextFall){_nextFall+=_lunarRng.Next(40,84);var p=Nearby();if(ClearSite(p))Meteor(p);}
            if(_expTime>=_nextQuake){_nextQuake+=_lunarRng.Next(105,165);var p=Nearby();if(ClearSite(p))Collapse(p);}
            if(_expDemo)TourMoon(u);
            TickDebris(dt);
        }
        if(!Input.LeftPressed)return false;
        if(_manualPage){_manualPage=false;return true;}
        if(_instrument!=0)
        {
            var p=Pointed(g);var v=Plain(p);
            if(Abs(v.X)>1780 || Abs(v.Y)>1780){Inform("请在样地中央区域操作");return true;}
            _pauseDrive=false;WorkAt(p,_instrument,u);_instrument=0;return true;
        }
        _goingTo=null;
        if(SelectLunarSite() is {} target){Approach(u,target);return true;}
        return false;
    }
    private void TourMoon(Unit u)
    {
        ReadOnlySpan<float> times=[.12f,1.4f,2.7f,4.6f,6.6f,8.5f,10.4f,11.6f,13.5f,15f,16.8f];
        if(_demoStep>=times.Length || _expTime<times[_demoStep])return;
        switch(_demoStep++){
            case 0:Approach(u,_lunarSites.Find(s=>s.Type==Spot.Lander)!);break;
            case 1:_jumpTime=1.85f;break;
            case 2:_lunarLight=1;FocusLunar(10);break;
            case 3:_lunarLight=0;FocusLunar(11);break;
            case 4:FocusLunar(12);_dark=true;break;
            case 5:FocusLunar(13);_dark=false;break;
            case 6:FocusLunar(14);break;
            case 7:SpanRift();break;
            case 8:FocusLunar(16);Fire(u,Cell(586,-208),true);break;
            case 9:Meteor(Cell(586,-208));break;
            case 10:WorkAt(Cell(586,-208),3,u);break;
        }
    }
}
#endif
