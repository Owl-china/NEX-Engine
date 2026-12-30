#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using static System.MathF;
namespace Nex.Core;

public enum VolcanoBodyType { Lava, Bomb, Shard }
public readonly record struct HotTrack(Vector3 Pos,float Radius,float Time,float Run);

/// <summary>Local coordinates use the two 30 px tile diagonals and an unprojected height.
/// Contact sensors have a radius but no impulse or vehicle path reservation.</summary>
public sealed class VolcanoBody
{
    public int Id;
    public int SourceId { get; internal set; }
    public float Born, LandedAt;
    public VolcanoBodyType Kind;
    public Vector3 Position,Velocity;
    public float Radius,Time,Spin,Wait,Travel,MaxRun,Drag,Gravity=VolcanoTuning.Default.Rocks.Gravity;
    public bool Stopped,Started;
    public int Bounces;
    public Vector2 Goal;
    public LavaSupply Supply=null!;
    public bool HasCollisionBox=>Kind!=VolcanoBodyType.Lava;

    public readonly List<HotTrack> Trace=new();
    public Vector3 Origin,Initial;
    public Vector2 Drift {get;internal set;}
    public Vector3 At(float t)
    {
        float f=VolcanoTuning.RocksRules.HorizontalTravel(Drag,t);
        var p=Origin+new Vector3(Initial.X*f,Initial.Y*f,Initial.Z*t-Gravity*t*t*.5f);
        return Drift==Vector2.Zero?p:p+new Vector3(Drift*(.5f*t*t),0);
    }
}
public enum VolcanoPhase { Dormant, Warning, Erupting, Cooling }

/// <summary>A stationary terrain entity. Its collision cells belong to the mountain,
/// never to the transient projectiles or the moving lava sensors.</summary>
public sealed class Volcano
{
    public VolcanoTuning.RocksRules Rocks {get;}
    public int Id { get; }
    public int X { get; }
    public int Y { get; }
    public IReadOnlyList<(int X,int Y,int H,int R)> Vents { get; }
    public IReadOnlyList<int> Footprint { get; }
    public int Cycles { get; private set; }
    public int Route { get; private set; }
    public float Age { get; private set; }
    public float PreviousAge { get; private set; }
    public VolcanoPhase Phase { get; private set; }
    public bool Running => Phase!=VolcanoPhase.Dormant;
    public bool Committed { get; private set; }
    public const float WarningSeconds=5, CoolingAt=10, FinishAt=15;
    public float CoolingTime { get; set; }=CoolingAt;
    public float WarningTime { get; set; }=WarningSeconds;
    public Vector2 WindAcceleration {get;set;}
    public float DriftRadius {get;set;}
    private readonly List<VolcanoBody> _volcanics=new(), _bombs=new(), _shards=new(), _fronts=new();
    public IReadOnlyList<VolcanoBody> Bombs=>_bombs;
    public IReadOnlyList<VolcanoBody> Shards=>_shards;
    public IReadOnlyList<VolcanoBody> Fronts=>_fronts;
    public event Action<VolcanoBody>? GroundContact;
    public event Action<VolcanoBody,float>? AdvanceFront;
    public int FrontCount {get;set;}=4;
    public int TilesPerFront {get;set;}=80;
    public int Finished {get;private set;}
    public int PeakTiles {get;private set;}
    private Func<float,float,float>? RockSurface;
    private int _serial;

    internal Volcano(int id,int x,int y,(int X,int Y,int H,int R)[] vents,List<int> footprint,VolcanoTuning.RocksRules rocks)
    {
        Rocks=rocks;
        Id=id;X=x;Y=y;Vents=vents;Footprint=footprint;
    }
    public void RestoreCycles(int count)
    {
        if(Running)throw new InvalidOperationException();
        Cycles=Math.Clamp(count,0,99999);Route=Cycles%3;
    }
    public bool Begin(Func<float,float,float> surface)
    {
        if(Running)return false;
        Finished=PeakTiles=0;RockSurface=surface;Route=Cycles%3;Committed=false;
        Phase=VolcanoPhase.Warning;PreviousAge=Age=-WarningTime;
        return true;
    }
    public void Commit()
    {
        if(!Running||Committed)return;
        Committed=true;Cycles++;
    }
    public void Stop()
    {
        _volcanics.Clear();_bombs.Clear();_fronts.Clear();_shards.Clear();
        RockSurface=null;GroundContact=null;AdvanceFront=null;
        WindAcceleration=default;DriftRadius=0;

        Phase=VolcanoPhase.Dormant;Age=PreviousAge=0;Route=Cycles%3;
    }
    private VolcanoBody Emit(VolcanoBody b,List<VolcanoBody> group)
    {
        if(!Running)throw new InvalidOperationException("Volcano is dormant");
        b.Id=++_serial;b.SourceId=Id;b.Born=Age+b.Wait;
        b.Initial=b.Velocity;b.Origin=b.Position;
        _volcanics.Add(b);group.Add(b);return b;
    }
    public VolcanoBody EmitFragment(Vector3 origin,Vector3 velocity,float radius,float spin,
        float drag,float delay=0,bool secondary=false)
        =>Emit(new VolcanoBody{Kind=secondary?VolcanoBodyType.Shard:VolcanoBodyType.Bomb,
            Position=origin,Velocity=velocity,Radius=radius,Spin=spin,Drag=drag,Gravity=Rocks.Gravity,Wait=delay},
            secondary?_shards:_bombs);
    public VolcanoBody EmitLavaFront(Vector3 origin,Vector2 goal,float delay)
        =>Emit(new VolcanoBody{Kind=VolcanoBodyType.Lava,Position=origin,Goal=goal,
            Wait=delay,Supply=new LavaSupply(Id,TilesPerFront)},_fronts);
    internal void Step(float dt)
    {
        if(!Running)return;
        PreviousAge=Age;Age+=dt;
        Phase=Age<0?VolcanoPhase.Warning:Age<CoolingTime?VolcanoPhase.Erupting:VolcanoPhase.Cooling;
        for(int i=_volcanics.Count-1;i>=0;i--)
        {
            var b=_volcanics[i];
            if(b.Stopped){_volcanics.RemoveAt(i);continue;}
            float step=dt;
            if(b.Wait>0){b.Wait-=dt;if(b.Wait>0)continue;step=-b.Wait;b.Wait=0;}
            // Sample on release, not when a whole volley is scheduled. A wind
            // change cannot teleport an airborne body or detach its trail.
            if(!b.Started && b.Kind==VolcanoBodyType.Bomb && b.Radius<DriftRadius)
                b.Drift=WindAcceleration*(1-b.Radius/DriftRadius);
            b.Started=true;
            if(b.Kind==VolcanoBodyType.Lava)
            {
                b.Time+=step;AdvanceFront?.Invoke(b,step);
                if(b.Stopped)
                {
                    PeakTiles=Math.Max(PeakTiles,b.Supply.Laid.Count);
                    Finished++;_fronts.Remove(b);_volcanics.RemoveAt(i);
                }
                continue;
            }
            // Substep the swept trajectory so small hilltops cannot be skipped by fast debris.
            int n=Math.Clamp((int)Ceiling(b.Velocity.Length()*step/5),1,24);
            for(int s=0;s<n&&!b.Stopped;s++)
            {
                b.Time+=step/n;
                b.Position=b.At(b.Time);
                b.Velocity=new(b.Initial.X*Exp(-b.Drag*b.Time),b.Initial.Y*Exp(-b.Drag*b.Time),b.Initial.Z-b.Gravity*b.Time);
                if(b.Drift!=Vector2.Zero)b.Velocity+=new Vector3(b.Drift*b.Time,0);
                if(b.Velocity.Z>0 || b.Time<.08f)continue;
                float floor=RockSurface?.Invoke(b.Position.X,b.Position.Y)??0;
                if(b.Position.Z-b.Radius*.57f>floor)continue;
                b.Position.Z=floor;
                if(b.Bounces==0)
                {
                    b.LandedAt=Age;
                    GroundContact?.Invoke(b);
                }
                if(b.Kind==VolcanoBodyType.Shard && b.Bounces<Rocks.MaxBounces && Rocks.VerticalRetention>0 &&
                    Abs(b.Velocity.Z)>Rocks.MinBounceSpeed)
                {
                    b.Bounces++;
                    b.Velocity*=new Vector3(Rocks.HorizontalRetention,Rocks.HorizontalRetention,-Rocks.VerticalRetention);
                    b.Origin=b.Position;b.Initial=b.Velocity;b.Time=0;continue;
                }
                b.Stopped=true;
            }
        }
    }
}
public sealed partial class GameWorld
{
    // Installed before terrain registration. Each world owns an immutable set of inputs.
    public VolcanoTuning VolcanoRules {get;set;}=VolcanoTuning.Default;
    public readonly HashSet<int> BasaltCells=new();
    private readonly Dictionary<int,Volcano> _volcanoes=new();
    private readonly Dictionary<int,Volcano> _volcanoCells=new();
    public IReadOnlyDictionary<int,Volcano> Volcanoes=>_volcanoes;
    public Volcano? VolcanoAt(int x,int y)=>x<0||x>=Width||y<0||y>=Height?null:
        _volcanoCells.GetValueOrDefault(y*Width+x);
    public void AddVolcano(int id,int x,int y,(int X,int Y,int H,int R)[] vents,byte[] mask)
    {
        var cells=new List<int>(mask.Length/2);
        var volcano=new Volcano(id,x,y,vents,cells,VolcanoRules.Rocks);
        _volcanoes.Add(id,volcano);
        for(int i=0;i<mask.Length;i+=2)
        {
            int a=x+unchecked((sbyte)mask[i]),b=y+unchecked((sbyte)mask[i+1]);
            if(a<0||b<0||a>=Width||b>=Height||TerrainAt(a,b)==TerrainType.Water)continue;
            FillTerrain(a,b,1,1,TerrainType.Rock);
            int key=b*Width+a;cells.Add(key);_volcanoCells[key]=volcano;
        }
    }
    public void ClearVolcanoes()
    {
        foreach(var v in _volcanoes.Values)v.Stop();
        _volcanoes.Clear();_volcanoCells.Clear();BasaltCells.Clear();
    }
    private void StepVolcanics(float dt)
    {
        foreach(var v in _volcanoes.Values)if(v.Running)v.Step(dt);
        StepOverlays(dt);
    }
}
#endif
