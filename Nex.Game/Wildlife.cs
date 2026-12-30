#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using System.Runtime.CompilerServices;
using Nex.Core;
using Nex.Engine;
using V=System.Numerics.Vector2;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // The renderer owns this population. It never issues orders, touches battle RNG, or occupies a cell.
    private Wildlife? _wildlife;
    // Ground casts already contain this multiplier in the NXA. Apply only to separate passes.
    private float _wildlifeShadowStrength;
    private bool _wildFocusHeld;
    private bool _wildLab => _weatherLab && _earth==null && _map!=null && _labStartSite>=0;
    private void CreateWildlife(PlantingMap? ground = null)
    {
        _wildlife?.Dispose();
        _wildlife=null;
        if (_coastPreview || _earth!=null || _weatherLab&&!_wildLab || _flatPerf&&!EcoStress ||
            !_weatherLab&&!_flatPerf&&(_map==null||(_theater!=TheaterProfile.Temperate&&_theater!=TheaterProfile.Snow&&_theater!=TheaterProfile.Desert))) return;
        if (RemasterSkirmish && !MatchArt.Animals) return;
        bool custom=int.TryParse(Environment.GetEnvironmentVariable("NEX_WILDLIFE"),out int count);
        int total=custom?Math.Clamp(count,0,12000):_flatPerf?2000:
            _weatherLab || RemasterSkirmish ? int.MaxValue : Math.Clamp(_map!.Width*_map.Height/360,4,180);
        if (RemasterSkirmish) total=Math.Min(total,MatchArt.AnimalLimit);
        if (_wildLab && _frontierSession!=null)total=Math.Min(total,_frontierRules.LabAnimalLimit);
        if (total==0) return;
        try { _wildlife=new Wildlife(this,total,custom||EcoStress,ground); }
        catch(Exception e) when(e is IOException or JsonException or InvalidDataException or UnauthorizedAccessException)
        { Console.WriteLine("Wildlife disabled: "+e.Message); }
    }
    private void ObserveWildlife()
    {
        if(!_wildLab || _wildlife==null || !_wildlife.NextFocus(out var p))return;
        _labHidden=true;
        _zoom=3.2f;
        FocusPosition((int)p.X,(int)p.Y,SidebarLeft*.50f);
    }

    private sealed record Species(string Atlas,int Zone,int Group,float Walk,float Sprint,int Weight,
        string Name,float Scale,float Height,string Habitat,WildClip[] Clips,float MotionRate=1)
    {
        internal string Type { get; init; } = "";
        internal WildMotion Motion { get; init; } = null!;
        // Only slow local motion. The world clock, detection and decision budgets stay unchanged.
        internal readonly float CycleTime=1f/MotionRate;
        internal readonly float PivotStep=.045f+.27f*(1-MotionRate);
    }
    private sealed partial class Wildlife : IDisposable
    {
        private const int Cell=16;
        private const float Radius=6,Settle=1.32f;
        private readonly Ra2Game _game;
        private readonly GameWorld _world;
        private readonly Random _rand=new(143807);
        private readonly int _side,_columns;
        private readonly List<Pack>?[] _sectors;
        private readonly List<Pack> _packs=new();
        private readonly HashSet<int> _built=new();
        private readonly List<Animal> _draw=new(320);
        private readonly string _folder=Path.Combine(AppContext.BaseDirectory,"Assets","Wildlife");
        private readonly Dictionary<string,Sheet> _pool=new();
        private readonly List<Sheet> _sheets=new();
        private readonly Dictionary<int,V> _blasts=new(64);
        private int _reading;
        private float _clock,_refresh;
        private int _focus,_cursor,_sleepIndex,_generation;
        private bool _near, _loadedThisFrame;
        private float _sleepQuota;
        private const int MaxWork=384;
        private const int MaxBytes=300*1024*1024;
        internal int Population,Active,Moving,Fleeing,Decisions,Deferred,Scared,Alerts,Bytes;
        internal int Visible=>_draw.Count;
        private sealed class Sheet(string path,int frames)
        {
            internal readonly string Path=path;
            internal readonly int Frames=frames;
            internal WildlifeAtlas? Art;
            internal Task<WildlifeAtlas?>? Read;
            internal float Last;
            internal bool Failed;
        }
        private sealed class Pack(Species kind,V home,Sheet[] close,Sheet far)
        {
            internal readonly Species Kind=kind;
            internal readonly V Home=home;
            internal readonly Sheet[] Close=close;
            internal readonly Sheet Far=far;
            internal readonly List<Animal> Members=new();
            internal V Goal=home,Threat;
            internal float Change,Flight,Check,BlastCooldown;
            internal int Seen,Capacity;
            internal float RefillAt,WindAlert;
        }
        private sealed class Animal(Unit unit,V pos,V offset,float phase,Species kind)
        {
            internal readonly Species Kind=kind;
            internal readonly Unit Body=unit;
            internal V Position
            {
                get=>new(Body.X,Body.Y);
                set=>Body.SetPosition(value.X,value.Y);
            }
            internal V From=pos,To=pos,Offset=offset,Screen;
            internal V Heading;
            internal float Phase=phase,Last,Due,Rest,FollowUntil;
            private int _facing;
            internal int Facing
            {
                get=>_facing;
                set { _facing=value; Body.SetBodyAngle((value-1)*(MathF.PI/4)); }
            }
            internal int Frame;
            internal WildAct Action,LastAmbient;
            internal float Started,Duration,Stride,TrotUntil;
            internal bool LyingDown,LookBack;
            internal readonly float Tempo=(.92f+phase*.16f)*kind.CycleTime;
            internal WildlifeAtlas? Image;
            internal float Opacity=1;
            internal VortexFlight? Carried;
            internal VortexHeat Heat;
            internal VortexSlip Slip;
            internal float WindReady;
        }

        private Sheet GetSheet(string name,int slot,int frames)
        {
            string key=slot==0?name:$"{name}:{slot}";
            if(!_pool.TryGetValue(key,out var s))
            {
                _pool[key]=s=new Sheet(Path.Combine(_folder,name+".nxa"),frames);
                _sheets.Add(s);
            }
            return s;
        }
        private void Release(Sheet s)
        {
            if(s.Art==null)return;
            Bytes-=s.Art.Bytes;
            s.Art.Dispose();
            s.Art=null;
        }
        // Only the render thread creates D3D resources. Bound both background reads and uploads.
        private readonly UnitPickRules _pickRules=UnitPickRules.Active;
        private WildlifeAtlas? ReadAtlas(string path,int frames)
        {
            try { return new WildlifeAtlas(path,frames,_pickRules); }
            catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException)
            { Console.WriteLine($"Wildlife: {ex.Message}"); return null; }
        }
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private WildlifeAtlas? Touch(Sheet s)
        {
            s.Last=_clock;
            if(s.Art!=null || s.Failed)return s.Art;
            if(s.Read==null)
            {
                if(_reading<2)
                {
                    _reading++;
                    s.Read=Task.Run(()=>ReadAtlas(s.Path,s.Frames));
                }
                return null;
            }
            if(_loadedThisFrame||!s.Read.IsCompleted)return null;
            var next=s.Read.GetAwaiter().GetResult();
            if(next==null){s.Failed=true;_reading--;s.Read=null;return null;}
            while(Bytes+next.Bytes>MaxBytes)
            {
                Sheet? victim=null;
                foreach(var loaded in _sheets)
                    if(loaded.Art!=null&&loaded.Last<_clock&&(victim==null||loaded.Last<victim.Last))victim=loaded;
                if(victim==null)return null;
                Release(victim);
            }
            _reading--;
            s.Read=null;
            _loadedThisFrame=true;
            next.Upload();
            s.Art=next;
            Bytes+=next.Bytes;
            return next;
        }
        public void Dispose()
        {
            foreach(var g in _packs)
                foreach(var a in g.Members)_world.RemoveNeutralInfantry(a.Body);
            foreach(var s in _sheets)Release(s);
        }
        private V Direction(float angle)=>new(MathF.Cos(angle),MathF.Sin(angle));
        private V Scatter(float size)=>Direction(_rand.NextSingle()*MathF.Tau)*(_rand.NextSingle()*size);
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void Buildings()
        {
            _built.Clear();
            foreach(var s in _world.Structures)
                if(!s.IsDead)for(int y=s.Y;y<s.Y+s.Height;y++)for(int x=s.X;x<s.X+s.Width;x++)
                    _built.Add(y*_side+x);
        }
        private bool Land(V p,Species kind)
        {
            int x=(int)p.X,y=(int)p.Y,key=y*_side+x;
            if(!_world.IsInside(p.X,p.Y)||(_game._mapCells!=null&&!_game._mapCells[key])||_built.Contains(key))return false;
            if(Climate(x,y)!=kind.Zone || _game.InVolcanoApron(x,y))return false;
            var terrain=_world.TerrainAt(x,y);
            if(terrain==TerrainType.Water)return kind.Habitat!="Land"&&_area[key]==Area.Fresh;
            if(terrain!=TerrainType.Clear)return false;
            return kind.Habitat=="Shore"?_area[key]==Area.Bank:kind.Habitat=="Land"&&!_world.IsBeach(x,y);
        }
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private bool Step(V p,V q,Pack g)
        {
            if(V.DistanceSquared(q,g.Home)>Radius*Radius||!Land(q,g.Kind))return false;
            int x=(int)p.X,y=(int)p.Y,u=(int)q.X,v=(int)q.Y;
            // A vehicle can drive over a fox between decisions. Allow it to leave that tile.
            if(x==u&&y==v)return true;
            if(_world.HasVehicleAt(u,v))return false;
            if(x!=u&&y!=v&&(!Land(new(p.X,q.Y),g.Kind)||!Land(new(q.X,p.Y),g.Kind)))return false;
            return MathF.Abs(_game.GroundLevel(p.X,p.Y)-_game.GroundLevel(q.X,q.Y))<.65f;
        }
        internal Wildlife(Ra2Game game,int total,bool custom,PlantingMap? ground)
        {
            _game=game;_world=game._world;_side=_world.Width;
            _columns=(_side+Cell-1)/Cell;
            _sectors=new List<Pack>?[_columns*_columns];
            var kinds=JsonSerializer.Deserialize<Species[]>(File.ReadAllText(Path.Combine(_folder,"species.json")));
            if(kinds==null||kinds.Length is <1 or >128)throw new InvalidDataException("Invalid species manifest");
            kinds=BindInfantry(kinds);
            foreach(var k in kinds)
            {
                if(k==null||string.IsNullOrWhiteSpace(k.Atlas)||Path.GetFileName(k.Atlas)!=k.Atlas||
                   k.Group is <1 or >16 || k.Weight is <1 or >100 || k.Zone is <0 or >2 ||
                   !(k.Walk>0&&k.Sprint>=k.Walk&&k.Sprint<=6 && k.Scale is >=.12f and <=4 &&
                     k.Height is >0 and <70 && k.MotionRate is >=.5f and <=1f && (k.Habitat is "Water" or "Shore" or "Land") &&
                     (k.Habitat=="Land"||k.Motion.Has(WildAct.Swim)))) throw new InvalidDataException("Invalid species entry");
            }
            Buildings();
            _area=new Area[_side*_side];
            try { Populate(kinds,total,custom,ground); }
            catch { Dispose(); throw; }
            if(game._ecoTrace){
                var totals=new Dictionary<string,int>();
                foreach(var g in _packs)totals[g.Kind.Atlas]=totals.GetValueOrDefault(g.Kind.Atlas)+g.Members.Count;
                Console.WriteLine("Wildlife habitats: "+JsonSerializer.Serialize(totals));
                int clips=0;
                foreach(var k in kinds)clips+=k.Clips.Length;
                Console.WriteLine($"Wildlife infantry: types={kinds.Length} actions={clips} neutral={_world.NeutralInfantry.Count}");
            }
            Console.WriteLine($"Wildlife: population={Population} groups={_packs.Count} textures={_sheets.Count}");
        }
        internal bool Locate(object? target,out V point,out string name)
        {
            point=default;name="";
            if(target is not Animal a || a.Action==WildAct.Fall &&
                _clock-a.Started>HoldSeconds+FadeSeconds+a.Duration)return false;
            var p=a.Position;
            if(!_game._weatherLab && _world.Fog.StateAt((int)p.X,(int)p.Y)!=FogState.Visible)return false;
            var screen=_game.TileToScreen(p.X,p.Y);
            point=new(screen.X+30*_game.Zoom,screen.Y-_game.GroundLift(p.X,p.Y));
            name=string.IsNullOrEmpty(a.Kind.Name)?a.Kind.Atlas:a.Kind.Name;
            return true;
        }
        internal static float CenterHeight(object? target)=>target is Animal a ? a.Kind.Height*.46f : 5;

        internal object? NextSpecies(object? current)
        {
            if(current is not Animal from)return null;
            int start=_packs.FindIndex(g=>g.Kind==from.Kind);
            for(int i=1;i<_packs.Count;i++)
            {
                var pack=_packs[(start+i)%_packs.Count];
                if(pack.Kind==from.Kind)continue;
                foreach(var a in pack.Members)if(Locate(a,out _,out _))return a;
            }
            return null;
        }
        internal void Subjects(List<object> items)
        {
            foreach(var g in _packs)
                foreach(var a in g.Members)
                    if(Locate(a,out _,out _))items.Add(a);
        }
        internal object? Pick(int x,int y,Unit? hit)
        {
            if(hit!=null)
            {
                if(!hit.IsWildlife)return hit;
                foreach(var member in _draw)if(member.Body==hit)return member;
            }
            object? best=null;
            float limit=MathF.Max(10,13*_game.Zoom);
            foreach(var a in _draw)
            {
                float d=V.Distance(a.Screen,new V(x,y+CenterHeight(a)*_game.Zoom))/MathF.Max(.56f,a.Kind.Scale);
                if(d<limit){limit=d;best=a;}
            }
            return best;
        }

        internal bool NextFocus(out V p)
        {
            p=default;
            for(int i=0;i<_packs.Count;i++){
                var group=_packs[_focus];
                _focus=(_focus+1)%_packs.Count;
                if(group.Members.Count==0)continue;
                p=group.Members[0].Position;
                return true;
            }
            return false;
        }
        // Fallen animals no longer participate in movement, focus, separation or alerts.
        // Age them independently of the camera. A dead lead is replaced by the next member.
        private readonly List<(Animal Body, Pack Group)> _fallen=new();
        private const float HoldSeconds=2.5f,FadeSeconds=1.5f;
        private void Kill(Pack g,int index,bool ash=false)
        {
            var a=g.Members[index];
            if(!a.Body.IsDead)a.Body.TakeDamage(a.Body.Hp);
            if(!a.Body.IsDead)return;
            _world.RemoveNeutralInfantry(a.Body);
            if(ash)
            {
                _game.AddWindContact(new(VortexContact.Ash,WeatherType.FireWhirl,a.Position,
                    g.Kind.Scale,a.Carried?.Height??0,(int)(a.Phase*7919)),_world.MatchSeconds);
            }
            else if(a.Carried is {} fall)
            {
                a.Position=AnimalFooting(g,fall);
                a.Carried=null;
            }
            g.Members.RemoveAt(index);
            Population--;
            if(g.RefillAt==0)ScheduleRefill(g);
            if(ash)return;
            a.From=a.To=a.Position;
            a.LookBack=false;
            Play(a,WildAct.Fall,a.Kind.Motion.Seconds(WildAct.Fall));
            _fallen.Add((a,g));
        }
        private void DrawFallen(float z,float width,float height)
        {
            int write=0;
            for(int i=0;i<_fallen.Count;i++)
            {
                var (a,g)=_fallen[i];
                float fade=(_clock-a.Started-a.Duration-HoldSeconds)/FadeSeconds;
                if(fade>=1)continue;
                if(write!=i)_fallen[write]=_fallen[i];
                write++;
                int x=(int)a.Position.X,y=(int)a.Position.Y;
                if(!_game._weatherLab&&_world.Fog.StateAt(x,y)!=FogState.Visible)continue;
                var p=_game.TileToScreen(a.Position.X,a.Position.Y);
                float sx=p.X+30*z,sy=p.Y-_game.GroundLift(a.Position.X,a.Position.Y);
                float span=z*g.Kind.Scale;
                if(sx< -26*span||sx>width+26*span||sy< -19*span||sy>height+26*span||!Land(a.Position,g.Kind))continue;
                var art=Touch(g.Far);
                if(_near&&(art!=null||g.Far.Failed))art=Touch(g.Close[a.Facing/2])??art;
                if(art==null)continue;
                a.Opacity=1-MathF.Max(0,fade);
                a.Frame=a.Kind.Motion.Index(a.Facing,WildAct.Fall,ClipPhase(a));
                a.Image=art;a.Screen=new(sx,sy);_draw.Add(a);
            }
            if(write<_fallen.Count)_fallen.RemoveRange(write,_fallen.Count-write);
        }
        // Damage uses the exact impact point before the much wider panic events are coalesced.
        internal void Blast(Effect effect)
        {
            float x=effect.X,y=effect.Y;
            // Damage is resolved once by the world. Effects only alert nearby packs.
            if(_blasts.Count>=64)return;
            var screen=_game.TileToScreen(x,y);
            float border=420*_game.Zoom;
            if(screen.X < -border||screen.X>_game.SidebarLeft+border||screen.Y < -border||
               screen.Y>_game.Height+border+15*_game._maxTileLevel*_game.Zoom)return;
            int key=((int)y>>3)*(_columns*2)+((int)x>>3);
            _blasts[key]=new(x,y);
        }
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void Flee(Pack g,V source,bool blast=false)
        {
            bool redirect=g.Flight<=_clock||V.DistanceSquared(g.Threat,source)>1.1f;
            g.Threat=source;
            // Stretch the flight window to compensate for lower travel speed.
            g.Flight=_clock+2.18f*g.Kind.CycleTime;
            g.Change=g.Flight+Settle*g.Kind.CycleTime;
            if(redirect)foreach(var a in g.Members)
            {
                if(a.Carried!=null)continue;
                // Interrupt the current segment at its interpolated point, never at its endpoint.
                if(a.Due>a.Last)a.Position=V.Lerp(a.From,a.To,Math.Clamp((_clock-a.Last)/(a.Due-a.Last),0,1));
                a.From=a.To=a.Position;
                a.Rest=0;a.Due=_clock;a.FollowUntil=0;
                bool moving=WildMotion.Gait(a.Action);
                bool prone=a.Action is WildAct.Rest or WildAct.Sleep || a.LyingDown;
                bool repeat=a.LookBack || a.Action==WildAct.Glance || _clock-a.Started<.5f && a.Action==WildAct.Alert;
                a.LookBack=true;
                a.LyingDown=false;
                if(!moving||V.Dot(a.Heading,a.Position-source)<0)a.Heading=V.Zero;
                if(prone&&g.Kind.Motion.Has(WildAct.Rise))Play(a,WildAct.Rise,.26f);
                else if(!repeat && !moving && V.DistanceSquared(source,a.Position)>1.1f)
                {
                    TurnToward(a,FacingOf(source-a.Position));
                    Play(a,blast?WildAct.Startle:WildAct.Alert,blast?.32f:.24f);
                }
                else if(!moving)Play(a,WildAct.Idle,0);
            }
            Scared++;
        }
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void Alert(Pack g)
        {
            var lead=g.Members[0].Position;
            int x=(int)lead.X>>3,y=(int)lead.Y>>3;
            for(int v=y-1;v<=y+1;v++)
            for(int u=x-1;u<=x+1;u++)
                if(_blasts.TryGetValue(v*(_columns*2)+u,out var point)&&V.DistanceSquared(lead,point)<49)
                {
                    Flee(g,point,true);
                    g.BlastCooldown=_clock+.65f;
                    Alerts++;
                    return;
                }
        }
        private static int FacingOf(V d)=>
            ((int)MathF.Round(MathF.Atan2(d.X+d.Y,d.X-d.Y)*4/MathF.PI)+8)%8;

        // One-shot clips use the simulation clock, even if the animal temporarily leaves the screen.
        private void Play(Animal a,WildAct act,float? duration=null)
        {
            a.Action=act=a.Kind.Motion.Resolve(act);
            a.Started=_clock;
            // Explicit emergency poses and death have authored durations without individual jitter.
            // Idle/rest holds use real seconds, their looping frames use Tempo in ClipPhase.
            a.Duration=duration.HasValue
                ? duration.Value*(act is WildAct.Rise or WildAct.Startle or WildAct.Alert or WildAct.Fall ? a.Kind.CycleTime : 1f)
                : a.Kind.Motion.Seconds(act)*a.Tempo;
            a.Rest=_clock+a.Duration;
            a.LyingDown=false;
            a.Heading=V.Zero;
            a.FollowUntil=0;
        }

        private bool AtWater(Animal a)
        {
            // Only use a shoreline the muzzle can reach. Feet stay on valid land.
            for(int i=0;i<8;i++){
                V p=a.Position+Bearings[i]*.74f;
                if(!_world.IsInside(p.X,p.Y))continue;
                int x=(int)p.X,y=(int)p.Y;
                if(_world.TerrainAt(x,y)!=TerrainType.Water){
                    if(!_world.IsBeach(x,y))continue;
                    V beyond=p+Bearings[i]*.78f;
                    if(!_world.IsInside(beyond.X,beyond.Y)||
                       _world.TerrainAt((int)beyond.X,(int)beyond.Y)!=TerrainType.Water)continue;
                }
                a.Facing=i;
                return true;
            }
            return false;
        }
        private void Pause(Pack g,Animal a)
        {
            var m=g.Kind.Motion;
            int roll=_rand.Next(100);
            if(g.Kind.Habitat=="Shore" && _world.TerrainAt((int)a.Position.X,(int)a.Position.Y)==TerrainType.Water)
            {
                Play(a,WildAct.Idle,.8f);
                return;
            }
            if(roll<45 && m.Has(WildAct.Drink) && AtWater(a)){Play(a,WildAct.Drink);return;}
            if(roll<15 && m.Has(WildAct.Rest)){
                if(m.Has(WildAct.Rise)){Play(a,WildAct.Rise);a.LyingDown=true;}
                else Play(a,WildAct.Rest,3+_rand.NextSingle()*3);
                return;
            }
            if(roll>=88){Play(a,WildAct.Idle);return;}
            int n=_rand.Next(m.Ambient.Length);
            if(m.Ambient[n]==a.LastAmbient)n=(n+1)%m.Ambient.Length;
            Play(a,a.LastAmbient=m.Ambient[n]);
        }
        private float ClipPhase(Animal a)
        {
            if(WildMotion.Gait(a.Action)){
                float part=a.Due>a.Last?Math.Clamp((_clock-a.Last)/(a.Due-a.Last),0,1):1;
                return (a.Phase+part*a.Stride)%1;
            }
            float t=(_clock-a.Started)/MathF.Max(.01f,a.Duration);
            if(a.Action is WildAct.Sleep or WildAct.Rest or WildAct.Idle)
                return ((_clock-a.Started)/(a.Kind.Motion.Seconds(a.Action)*a.Tempo)+a.Phase)%1;
            return a.LyingDown?1-t:t;
        }
        private static bool TurnToward(Animal a,int target)
        {
            int delta=(target-a.Facing+8)%8;
            if(a.Kind.MotionRate<1f && delta is >=2 and <=6){
                // Choose the short arc across the 7/0 seam. Never slide along the new course mid-pivot.
                a.Facing=(a.Facing+(delta<=4?1:7))%8;
                return false;
            }
            a.Facing=target;
            return true;
        }
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void Think(Pack g,Animal a,float dt)
        {
            bool run=g.Flight>_clock;
            a.Last=_clock; a.Due=_clock+dt; a.From=a.To=a.Position;
            if(!Land(a.Position,g.Kind))
            {
                for(int i=0;i<8;i++)
                {
                    var p=g.Home+Scatter(4);
                    if(!Land(p,g.Kind))continue;
                    a.From=a.Position=a.To=p;
                    break;
                }
                return;
            }
            if(a.Rest>_clock)return;
            if(a.LyingDown){
                float time=_game.LightingPhase;
                Play(a,time is >.28f and <.72f?WildAct.Sleep:WildAct.Rest,4+_rand.NextSingle()*5);
                return;
            }
            if((a.Action is WildAct.Rest or WildAct.Sleep) && g.Kind.Motion.Has(WildAct.Rise)){Play(a,WildAct.Rise);return;}
            if(!run&&a.LookBack){
                a.LookBack=false;
                Play(a,WildAct.Glance);
                return;
            }
            V d=run?a.Position-g.Threat:g.Goal+a.Offset*.55f-a.Position;
            // Do not immediately wander back into a parked vehicle's detection range.
            if(!run && g.Flight>0 && _clock<g.Flight+6 && V.DistanceSquared(a.Position,g.Threat)<4.5f*4.5f &&
               V.Dot(d,a.Position-g.Threat)<0 && _world.HasVehicleAt((int)g.Threat.X,(int)g.Threat.Y))
            {
                Play(a,WildAct.Idle,.5f);
                return;
            }
            if(run && d.LengthSquared()<.001f)
                d=a.Heading==V.Zero?Direction(_rand.NextSingle()*MathF.Tau):a.Heading;
            if(!run && (d.LengthSquared()<.22f||_rand.NextSingle()<dt*.14f))
            {
                Pause(g,a);
                return;
            }
            // Keep members apart during both roaming and flight.
            foreach(var other in g.Members)
            {
                if(other==a)continue;
                V sep=a.Position-other.Position;
                float d2=sep.LengthSquared();
                if(d2<.49f)d+=sep*(.49f-d2)*7;
            }
            if(!run&&!WildMotion.Gait(a.Action)&&d.LengthSquared()>4 && _rand.Next(3)==0)
                a.TrotUntil=_clock+1.15f;
            float remaining=(g.Flight-_clock)*g.Kind.MotionRate;
            float trot=MathF.Min(g.Kind.Sprint,g.Kind.Walk*1.95f);
            float speed=run?float.Lerp(g.Kind.Walk,g.Kind.Sprint,Math.Clamp(remaining/.53f,0,1)):
                (a.TrotUntil>_clock?trot:g.Kind.Walk);
            var gait=run&&remaining>.29f?WildAct.Run:speed>g.Kind.Walk*1.16f?WildAct.Trot:WildAct.Walk;
            bool swimming=g.Kind.Habitat=="Shore"&&_world.TerrainAt((int)a.Position.X,(int)a.Position.Y)==TerrainType.Water;
            gait=swimming?WildAct.Swim:g.Kind.Motion.Resolve(gait);
            // Preserve readable cycles for very small species, including frogs and scorpions.
            float stride=g.Kind.Motion.Stride(gait);
            // Scale the capped travel speed once. Foot phase is still actual distance / stride.
            float distance=MathF.Min(.42f,dt*MathF.Min(speed,stride*3.75f)*g.Kind.MotionRate);
            var dir=Steer(g,a,d,distance,run);
            if(dir==V.Zero)
            {
                // No safe exit. Keep the alert animation playing instead of flipping in place.
                if(run){
                    if(a.Action!=WildAct.Alert){V last=a.Heading;Play(a,WildAct.Alert,.38f);a.Heading=last;}
                    else a.Rest=_clock+.38f*g.Kind.CycleTime;
                }
                else Pause(g,a);
                return;
            }
            a.Heading=dir;
            // Preserve the facing dead band on straight paths. Pivot first for sharp course changes.
            if((!WildMotion.Gait(a.Action)||V.Dot(dir,Bearings[a.Facing])<.88f) && !TurnToward(a,FacingOf(dir)))
            {
                a.Due=_clock+MathF.Max(dt,g.Kind.PivotStep);
                if(WildMotion.Gait(a.Action)){
                    a.Phase=(a.Phase+a.Stride)%1;
                    a.Stride=0;
                }
                return;
            }
            a.To=a.Position+dir*distance;
            a.Phase=WildMotion.Gait(a.Action)?(a.Phase+a.Stride)%1:0;
            a.Stride=distance/stride;
            a.Action=gait;
        }

        // Direction vectors on the map, in the same order as the eight sprite sectors.
        private const float Diagonal=.70710678f;
        private static readonly V[] Bearings={
            new(Diagonal,-Diagonal),new(1,0),new(Diagonal,Diagonal),new(0,1),
            new(-Diagonal,Diagonal),new(-1,0),new(-Diagonal,-Diagonal),new(0,-1)
        };
        private V Steer(Pack g,Animal a,V desired,float distance,bool run)
        {
            if(desired.LengthSquared()<.0001f)return V.Zero;
            V p=a.Position, forward=V.Normalize(desired), last=a.Heading;
            // Look past the fox's feet before reaching water, a wall or the home boundary.
            bool Clear(V dir)
            {
                V next=p+dir*distance;
                return Step(p,next,g) && Step(next,next+dir*(run?.44f:.32f),g);
            }
            // Keep the chosen bank for a few steps. Recheck terrain and vehicles even when committed.
            if(a.FollowUntil>_clock && last!=V.Zero && V.Dot(last,forward)>=-.05f &&
               Clear(last))return last;
            if(V.Dot(last,forward)>=-.05f && Clear(forward))
                return forward;

            V best=V.Zero;
            float score=float.NegativeInfinity;
            foreach(var dir in Bearings)
            {
                float progress=V.Dot(dir,forward), continuity=V.Dot(dir,last);
                if(progress<(run?-.05f:.32f)||continuity<-.05f)continue;
                float value=progress+.65f*continuity;
                if(value<=score)continue;
                if(!Clear(dir))continue;
                if(value>score){score=value;best=dir;}
            }
            if(best!=V.Zero)a.FollowUntil=_clock+(run?.48f:.3f);
            return best;
        }
        // 按车辆外接圆覆盖到的粗格登记。动物只读所在格，精确判定仍使用原车体。
        private readonly Dictionary<(int,int),int> _treadHeads = new();
        private readonly List<(Unit Vehicle, int Next)> _treadLinks = new();
        private int _vehicleGeneration=-1;
        private static int TreadCell(float p) => (int)MathF.Floor(p / 4f);
        private bool UnderTreads(V pos)
        {
            if (_vehicleGeneration != _generation)
            {
                _vehicleGeneration = _generation;
                _treadHeads.Clear();
                _treadLinks.Clear();
                var units = _world.Units;
                for (int k = 0; k < units.Count; k++)
                {
                    var u = units[k];
                    if (!u.IsVehicle || !u.MovedThisStep || u.IsDead || u.IsLoaded || u.IsAircraft ||
                        u.IsNaval || u.IsHovering || u.IsAirborne || u.ExternallyLifted || u.IsTeleporter)
                        continue;
                    float r = .5f * (MathF.Max(.3f, u.FootprintLength) + MathF.Max(.3f, u.FootprintWidth));
                    for (int y = TreadCell(u.Y-r); y <= TreadCell(u.Y+r); y++)
                    for (int x = TreadCell(u.X-r); x <= TreadCell(u.X+r); x++)
                    {
                        _treadLinks.Add((u, _treadHeads.GetValueOrDefault((x,y), -1)));
                        _treadHeads[(x,y)] = _treadLinks.Count - 1;
                    }
                }
            }
            int first = _treadHeads.GetValueOrDefault((TreadCell(pos.X), TreadCell(pos.Y)), -1);
            for (int k = first; k >= 0; k = _treadLinks[k].Next)
            {
                var u = _treadLinks[k].Vehicle;
                float dx=pos.X-u.X,dy=pos.Y-u.Y;
                float l=.5f*MathF.Max(.3f,u.FootprintLength),w=.5f*MathF.Max(.3f,u.FootprintWidth);
                if(dx*dx+dy*dy>l*l+w*w)continue;
                var (sn,cs)=MathF.SinCos(u.BodyAngle);
                if(MathF.Abs(dx*cs+dy*sn)<=l&&MathF.Abs(dy*cs-dx*sn)<=w)return true;
            }
            return false;
        }
        private readonly List<Pack> _working=new();
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        internal void Advance(float dt)
        {
            _clock+=Math.Clamp(dt,0,.1f);
            _generation++;
            _loadedThisFrame=false;
            if(_refresh<=_clock)
            {
                Buildings();
                _refresh=_clock+.24f;
                // Off-camera deaths must free their slots even while the herd is asleep.
                foreach(var g in _packs)
                    for(int j=g.Members.Count-1;j>=0;j--)
                        if(g.Members[j].Body.IsDead)Kill(g,j);
                foreach(var sheet in _sheets)
                {
                    if(_clock-sheet.Last>12)Release(sheet);
                    if(_clock-sheet.Last>.3f && sheet.Read is { IsCompleted:true })
                    {sheet.Read=null;_reading--;}
                }
            }

            Replenish();

            // Distant packs get one shared target every 8 s. Outside the active sectors no per-animal work runs.
            int n=_packs.Count;
            _sleepQuota+=n*dt/8;
            int sleeping=(int)_sleepQuota;
            _sleepQuota-=sleeping;
            for(int i=0;i<sleeping;i++)
            {
                var p=_packs[_sleepIndex];
                _sleepIndex=(_sleepIndex+1)%n;
                if(p.Seen<_generation-1&&p.Change<_clock)
                {p.Goal=Roam(p);p.Change=_clock+8;}
            }
            _working.Clear();_draw.Clear();
            Active=Moving=Fleeing=Decisions=Deferred=0;
            var game=_game;
            float z=game.Zoom, width=game.SidebarLeft,height=game.Height;
            if(z>1.32f)_near=true;else if(z<1.16f)_near=false;
            var (cx,cy)=game.ScreenToTile(width*.5f,height*.5f);
            float pad=Radius+10+game._maxTileLevel;
            float ext=width/(120*z)+height/(60*z)+pad;
            int x0=Math.Max(0,(int)(cx-ext)/Cell),x1=Math.Min(_columns-1,(int)(cx+ext)/Cell);
            int y0=Math.Max(0,(int)(cy-ext)/Cell),y1=Math.Min(_columns-1,(int)(cy+ext)/Cell);
            for(int y=y0;y<=y1;y++)for(int x=x0;x<=x1;x++)
            {
                var sector=_sectors[y*_columns+x];
                if(sector==null)continue;
                foreach(var g in sector)
                {
                    if(g.Members.Count==0)continue;
                    var origin=game.TileToScreen(g.Home.X,g.Home.Y);
                    float px=origin.X+30*z,py=origin.Y-game.GroundLift(g.Home.X,g.Home.Y);
                    if(px < -540*z||py < -310*z||px>width+540*z||py>height+310*z)continue;
                    _working.Add(g);
                }
            }
            int count=_working.Count;
            long deadline=Stopwatch.GetTimestamp()+Stopwatch.Frequency*6/10000;
            bool allowWork=true;
            for(int index=0;index<count;index++)
            {
                var g=_working[(_cursor+index)%count];
                bool wake=g.Seen!=_generation-1;g.Seen=_generation;
                if(_clock>=g.Change)
                {
                    g.Goal=Roam(g);
                    foreach(var member in g.Members){member.Heading=V.Zero;member.FollowUntil=0;}
                    g.Change=_clock+2+_rand.NextSingle()*4;
                }
                if(_blasts.Count>0 && g.BlastCooldown<_clock)Alert(g);
                if(g.Check<_clock&&g.Flight<_clock)
                {
                    g.Check=_clock+.22f+_rand.NextSingle()*.1f;
                    var lead=g.Members[0].Position;
                    float nearest=float.PositiveInfinity;
                    V danger=default;
                    for(int y=(int)lead.Y-2;y<=(int)lead.Y+2;y++)
                    for(int x=(int)lead.X-2;x<=(int)lead.X+2;x++)
                        if(_world.HasVehicleAt(x,y)&&(game._weatherLab||_world.Fog.StateAt(x,y)==FogState.Visible))
                        {
                            V point=new(x+.5f,y+.5f);
                            float d2=V.DistanceSquared(lead,point);
                            if(d2<nearest){nearest=d2;danger=point;}
                        }
                    if(float.IsFinite(nearest))Flee(g,danger);
                }
                for(int member=0;member<g.Members.Count;member++)
                {
                    var a=g.Members[member];
                    if(a.Body.IsDead){Kill(g,member--);continue;}
                    if(wake){a.From=a.To=a.Position;a.Due=_clock;a.Last=_clock;}
                    float blend=a.Due>a.Last?Math.Clamp((_clock-a.Last)/(a.Due-a.Last),0,1):1;
                    a.Position=V.Lerp(a.From,a.To,blend);
                    if(a.Body.Crushable&&a.Carried==null&&_world.HasVehicleAt((int)a.Position.X,(int)a.Position.Y)&&UnderTreads(a.Position))
                    {
                        Kill(g,member--);
                        continue;
                    }
                    var p=game.TileToScreen(a.Position.X,a.Position.Y);
                    float sx=p.X+30*z,sy=p.Y-game.GroundLift(a.Position.X,a.Position.Y)-(a.Carried?.Height??0)*z;
                    float span=z*g.Kind.Scale;
                    bool visible=sx>=-26*span&&sx<=width+26*span&&sy>=-19*span&&sy<=height+26*span;
                    bool near=_near&&MathF.Abs(sx-width*.5f)<width*.44f&&MathF.Abs(sy-height*.5f)<height*.44f;
                    if(a.Carried==null && a.Due<=_clock+.00001f)
                    {
                        if((Decisions&31)==0&&Decisions>0&&allowWork&&Stopwatch.GetTimestamp()>deadline)allowWork=false;
                        if(allowWork&&Decisions<MaxWork)
                        {
                            Think(g,a,visible?(near?.05f:.125f):.5f);
                            Decisions++;
                        } else Deferred++;
                    }
                    if(!visible)continue;
                    Active++;
                    int tx=(int)a.Position.X,ty=(int)a.Position.Y;
                    if(!game._weatherLab&&_world.Fog.StateAt(tx,ty)!=FogState.Visible)continue;
                    if(a.Carried==null && (!Land(a.Position,g.Kind)||_world.HasVehicleAt(tx,ty)))continue;
                    // Always keep a low-resolution fallback while the camera can see this pack.
                    var art=Touch(g.Far);
                    if(_near && (art!=null || g.Far.Failed))
                        art=Touch(g.Close[a.Facing/2])??art;
                    if(art==null)continue;
                    if(WildMotion.Gait(a.Action))Moving++;
                    if(g.Flight>_clock&&WildMotion.Gait(a.Action))Fleeing++;
                    // Shore animals tread water while stopped. Never draw a dry pose and its cast on water.
                    bool floating=a.Carried==null&&g.Kind.Habitat=="Shore"&&_world.TerrainAt(tx,ty)==TerrainType.Water&&a.Action!=WildAct.Swim;
                    a.Frame=floating?a.Kind.Motion.Index(a.Facing,WildAct.Swim,(_clock*.45f+a.Phase)%1):
                        a.Kind.Motion.Index(a.Facing,a.Action,ClipPhase(a));
                    a.Screen=new(sx,sy); a.Image=art;
                    _draw.Add(a);
                }
            }
            if(_fallen.Count>0)DrawFallen(z,width,height);
            _blasts.Clear();
            _cursor=count==0?0:(_cursor+Math.Max(1,count/3))%count;
        }
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        internal void Queue()
        {
            for(int i=0;i<_draw.Count;i++)
            {
                var a=_draw[i];
                _game._drawOrder.Add(SceneItem.Point(a.Position.X,a.Position.Y,-2-i,a.Action==WildAct.Fall ? -.65f : (a.Carried?.Height??0)/30));
            }
        }
        // Reuse the culled, fog-checked list including fading bodies. No wildlife in the fleet.
        internal void DrawWaterShadows()
        {
            foreach(var a in _draw)
                if(a.Carried==null && a.Kind.Atlas=="Mallard")
                    _game.DrawMallardShadow(a.Position,a.Screen,Bearings[a.Facing],a.Opacity);
        }
        internal void Draw(int code)
        {
            var a=_draw[-2-code];
            float z=_game.Zoom*a.Kind.Scale;
            if (a.Carried is {} flight)
                _game.Renderer.FillGlow(a.Screen.X,a.Screen.Y+flight.Height*_game.Zoom,12*z,4*z,.04f,.03f,.02f,.24f*_game._wildlifeShadowStrength);
            var image=a.Image!;
            var pose=image.Project(a.Frame,a.Screen.X,a.Screen.Y,z,a.Carried?.Tumble??0);
            image.Draw(_game.Renderer,pose,a.Opacity);
            if(!a.Body.IsDead)
            {
                image.Register(_game._unitPicks,a.Body,pose);
                float flash=_world.AttackFlashOf(a.Body);
                if(flash>0)
                {
                    _game.Renderer.BeginAdditive();
                    image.Draw(_game.Renderer,pose,flash);
                    _game.Renderer.EndAdditive();
                }
                if(!_game._observing && _world.IsSelected(a.Body))
                    _game._unitLabels.Add((a.Body,a.Screen.X,a.Screen.Y,true));
            }
            float fire=a.Heat.Level;
            if(a.Action==WildAct.Fall)fire*=MathF.Max(0,1-(_clock-a.Started)*.72f);
            if(fire>0)_game.DrawWindFire(a.Screen.X,a.Screen.Y-3*z,z*.52f,fire,(int)(a.Phase*119));
        }
    }
}
#endif


