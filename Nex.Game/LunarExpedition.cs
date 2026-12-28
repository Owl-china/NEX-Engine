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
    private sealed class LunarSite(Spot form,Pt pos,float scale,string title)
    {
        public readonly Spot Type=form;
        public Pt At=pos;
        public readonly float Scale=scale;
        public readonly string Name=title;
        public bool Done;
        public float Radius=>1.2f;
    }
    private sealed record MoonOperations(int StartU=840,int StartV=-420,int Jump=36,int Shell=74,bool Lifts=true)
    {
        public MoonOperations Apply(Nex.Engine.Formats.IniSection? s)=>s==null?this:new(
            Math.Clamp(s.ReadInt("StartU",StartU),-1740,1740),
            Math.Clamp(s.ReadInt("StartV",StartV),-1740,1740),
            Math.Clamp(s.ReadInt("JumpHeight",Jump),0,120),
            Math.Clamp(s.ReadInt("ArcRadius",Shell),20,120),
            s.ReadBool("SurfaceLifts",Lifts));
    }
    private MoonOperations _moonOps=new();
    private LunarSoil? _expSoil;
    private readonly List<LunarSite> _lunarSites=new();
    private readonly Dictionary<(Spot,int),LunarArt.Image> _pieces=new();
    private readonly Dictionary<(int,int),(Pt,Pt)> _imprints=new();
    private readonly Random _lunarRng=new(2106);
    private float _lunarBounce,_expTime,_night,_notificationTime,_cycleTime,_dustDelay,_nextFall,_nextQuake,_machineTime;
    private Pt _machinePos;
    private bool _expDemo,_cycle,_dark,_manualPage,_scanner,_bridge,_radio;
    private int _instrument,_water,_ore,_location,_demoStep;
    private LunarSite? _goingTo;
    private string _lunarNotice="";
    private static Pt Cell(float a,float b)=>new(63.5f+(a+b)/60,63.5f+(b-a)/60);
    private static Pt Plain(Pt p)=>new(30*(p.X-p.Y),30*(p.X+p.Y-127));
    private static Pt Driver(Unit u)=>new(u.X,u.Y);
    private float Alt(Pt v)=>_lunarGround!.Level(v.X,v.Y);
    private void Inform(string message){_lunarNotice=message;_notificationTime=4.2f;}
    private void StampTrack(Pt a,Pt b)
    {
        if(Pt.DistanceSquared(a,b)<1 && _jumpTime<=0)_imprints[((int)(b.X*6),(int)(b.Y*6))]=(a,b);
    }
    private void ReleaseExpedition()
    {
        foreach(var p in _pieces.Values)p.Dispose();
        JoinSun(false);_sunShade.Dispose();_twilightMap?.Dispose();_twilightMap=null;_casters.Clear();
        _pieces.Clear();_lunarSites.Clear();_imprints.Clear();_tracks.Clear();_fragments.Clear();_shells.Clear();
        _goingTo=null;_expSoil=null;
    }
    private void InitExpedition()
    {
        _expTime=_night=_cycleTime=_dustDelay=_machineTime=_jumpTime=_lunarBounce=0;
        _cycle=_dark=_manualPage=_scanner=_bridge=_radio=_pauseDrive=false;
        _instrument=_water=_demoStep=0;_ore=2;
        _location=_mapOrdinal is >=9 and <=15?_mapOrdinal:9;
        _expDemo=_shotPath!=null && Environment.GetEnvironmentVariable("NEX_LUNAR_DEMO")=="1";
        BeginMoonDay();
        _nextFall=45;_nextQuake=122;
        void Add(Spot f,int x,int y,float s=1,string name="")=>_lunarSites.Add(new(f,Cell(x,y),s,name));
        Add(Spot.Mouth,139,-104,1,"熔岩管北口");Add(Spot.Mouth,78,646,1,"熔岩管南口");
        Add(Spot.Hatch,-100,784,1.2f,"地下设施"); Add(Spot.Hatch,1380,-455,1,"基地升降井");
        Add(Spot.Base,1190,-324,1.2f,"废弃科研站");Add(Spot.Dish,1016,-439,1.15f,"深空雷达");
        Add(Spot.Solar,1120,-124,1.2f,"太阳能阵列"); Add(Spot.Solar,1252,-158,.96f,"备用电池");
        Add(Spot.Rover,898,-203,1,"月球车残骸");Add(Spot.Lander,784,-727,1.18f,"登月舱");
        Add(Spot.Drill,776,741,1.36f,"废弃采矿机");Add(Spot.Machine,928,785,1,"工程车");
        Add(Spot.Satellite,-705,-1297,1.28f,"坠毁卫星");
        Add(Spot.Ice,1040,-1050,1.48f,"永久阴影 · 水冰");
        Add(Spot.Ice,907,-982,.78f,"冰脉"); Add(Spot.Ice,1141,-1160,.89f,"冰脉");
        Add(Spot.Iron,624,643,1.15f,"陨铁矿床");Add(Spot.Iron,986,543,.84f,"陨铁矿床");
        Add(Spot.Iron,-623,560,.85f,"陨铁矿床");
        foreach(var (x,y) in new[]{(747,-88),(367,44),(-840,317),(-585,-613),(985,-778),(-712,-889),
          (-1360,-819),(-1047,-737),(1022,347),(-447,803),(335,723),(371,1062),(-274,1343),(259,-788),
          (476,-622),(-1283,76),(-790,1013),(480,384),(1350,-797),(-353,-911),(-260,311)})
        {
            Add(Spot.Boulder,x,y,.75f+_lunarRng.NextSingle()*.68f);
            Add(Spot.Boulder,x+55,y+34,.39f);
            Add(Spot.Boulder,x-44,y+21,.29f);
        }
        RestorePassage();
        _manualDrive=_mapOrdinal>=9;
        if(_manualDrive)Arrive(_testTank!,Cell(_moonOps.StartU,_moonOps.StartV));
        Inform("点击设施自动驶近调查    /    Tab 切换区域    F1 查看按键");
    }
    private void RestorePassage()
    {
        foreach(var s in _lunarSites)
        {
            if(s.Type==Spot.Boulder && s.Scale<.6f || s.Type is Spot.Ice or Spot.Iron)continue;
            int r=s.Type==Spot.Base?1:0;
            for(int y=-r;y<=r;y++)for(int x=-r;x<=r;x++)
                _world.FillTerrain((int)s.At.X+x,(int)s.At.Y+y,1,1,TerrainType.Rock);
        }
        if(_bridge)for(int i=64;i<=72;i++)for(int j=-1;j<=1;j++){
            int x=i+Math.Max(j,0),y=i+Math.Max(-j,0);
            _lunarGround!.Open(x,y);
            _world.FillTerrain(x,y,1,1,TerrainType.Clear);
            _world.TileLevels![y*127+x]=(byte)Math.Clamp(12+(int)Round(Alt(new Pt(i+.5f,i+.5f))),0,255);
        }
        if(_testTank is {} u)_lunarGround!.ClearForDriver(_world,(int)u.X,(int)u.Y);
    }
    private void Dig(Pt p,int r,bool fill=false,bool bridge=false)
    {
        var v=Plain(p);
        _lastTrace=-1;
        var region=_expSoil!.Cut(v.X,v.Y,r,fill,bridge);
        _lunarGround!.Bind(_world,_mapCells!,region);
        RestorePassage();
        if(_testTank is {} unit && unit.HasRemainingPath)
        {
            var end=unit.Waypoints[^1];
            _world.OrderMove(unit,end.X,end.Y);
        }
    }
    private bool ClearSite(Pt p)=>p.X>=1&&p.Y>=1&&p.X<126&&p.Y<126&&_mapCells![(int)p.Y*127+(int)p.X]&&_world.IsPassable((int)p.X,(int)p.Y);
    private void Arrive(Unit u,Pt p)
    {
        for(int r=0;r<8;r++)for(int i=-r;i<=r;i++)for(int j=-r;j<=r;j++){
            var q=new Pt(Floor(p.X)+.5f+i,Floor(p.Y)+.5f+j);
            if(!ClearSite(q))continue;
            _world.OrderStop(u);u.SetPosition(q.X,q.Y);
            _manualDrive=true;_tracks.Clear();_goingTo=null;return;
        }
        Inform("出口受阻，请先平整地面");
    }
    private void Approach(Unit u,LunarSite s)
    {
        _manualDrive=true;_pauseDrive=false;_goingTo=null;
        if(Pt.Distance(Driver(u),s.At)<s.Radius+2.45f){UseSite(u,s);return;}
        var options=new List<Pt>();
        for(int i=-7;i<=7;i++)for(int j=-7;j<=7;j++)
        {
            var q=new Pt(Floor(s.At.X)+.5f+i,Floor(s.At.Y)+.5f+j);
            float d=Pt.Distance(q,s.At);
            if(d>s.Radius && d<s.Radius+2 && ClearSite(q))options.Add(q);
        }
        float Score(Pt p)=>Pt.Distance(Driver(u),p)+Abs(Pt.Distance(p,s.At)-s.Radius-1)*.45f;
        options.Sort((a,b)=>Score(a).CompareTo(Score(b)));
        foreach(var p in options)
        {
            _world.OrderMove(u,p.X,p.Y);
            if(!u.HasRemainingPath)continue;
            _goingTo=s;Inform("驶向  /  "+s.Name+"     8 跟车");return;
        }
        Inform("道路不通，可尝试从另一侧接近");
    }
    private void UseSite(Unit u,LunarSite s)
    {
        _world.OrderStop(u);_manualDrive=true;_goingTo=null;
        if(s.Type is Spot.Mouth or Spot.Hatch)
        {
            if(s.Type==Spot.Hatch && !_moonOps.Lifts){Inform("升降井已停用");return;}
            var exit=_lunarSites.Find(e=>e!=s && e.Type==s.Type)!;
            Arrive(u,exit.At+new Pt(1.6f,1.6f));FocusLunar(8);
            Inform("地下通道  /  已抵达"+exit.Name);return;
        }
        if(s.Done){
            Inform(s.Name+"  /  已调查");return;
        }
        s.Done=true;
        switch(s.Type)
        {
            case Spot.Dish:_radio=true;_scanner=true;Inform("深空雷达上线  /  I 查看全域标记");break;
            case Spot.Ice:_water+=3;Inform("采集水冰 +3  /  可用于前哨供水");break;
            case Spot.Solar:_ore+=2;Inform("回收太阳能电池与金属 +2");break;
            case Spot.Iron:case Spot.Drill:_ore+=4;Inform("回收陨铁 +4");break;
            case Spot.Beacon:Inform("前哨站供电正常");break;
            default:_ore++;Inform(s.Name+"  /  回收金属 +1");break;
        }
    }
}
#endif
