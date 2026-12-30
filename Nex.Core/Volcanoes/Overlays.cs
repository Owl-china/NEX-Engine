#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using static System.MathF;
namespace Nex.Core;

public enum OverlayTrigger { Movement, Explosion, Skill }
public readonly record struct OverlayRule(string Name,float Radius,float Lifetime)
{
    // Puddles stay local even when their lifetime exceeds that of a short-lived effect.
    public bool LocalPool {get;init;}
}
/// <summary>The source's allocation outlives its moving front but never resets on reroute.</summary>
public sealed class LavaSupply(int sourceId,int tileLimit)
{
    public readonly int SourceId=sourceId,TileLimit=tileLimit;
    public readonly HashSet<int> Laid=new();
    public Vector3 GoalDirection;
    public float Time;
    // Seconds of cooling at the thinnest edge. The center retains its full heat.
    public float RimCooling;
    public bool Empty=>Laid.Count>=TileLimit;
}
public sealed class OverlayTile
{
    public readonly int X,Y;
    public string Name;
    public readonly byte[] Depth=new byte[64];
    public readonly float[] Until=new float[64];
    public readonly float[] Time=new float[64],Cross=new float[64];
    public readonly bool[] Pool=new bool[64],Impact=new bool[64];
    public readonly int[] Source=new int[64];
    public OverlayTile(int x,int y,string name){X=x;Y=y;Name=name;}
}
public sealed partial class GameWorld
{
    public int ObstacleRevision {get;private set;}
    public readonly Dictionary<int,OverlayTile> SurfaceOverlays=new();
    public readonly Dictionary<(OverlayTrigger,string),OverlayRule> OverlayRules=new();
    public event Action<OverlayTile>? OverlayChanged;
    public event Action<Structure>? LavaDamage;
    public event Action<Unit,float>? UnitBurned;
    private readonly HashSet<OverlayTile> _hot=new();
    private readonly List<OverlayTile> _cold=new();
    private readonly Dictionary<int,(Vector2 At,float Carry,int Owner)> _treads=new();
    private float _surfaceClock;
    public float SurfaceClock=>_surfaceClock;
    public int DragDeposits {get;private set;}
    public void TriggerOverlay(OverlayTrigger trigger,string key,float x,float y)
    {
        if(OverlayRules.TryGetValue((trigger,key),out var rule))
            GenerateOverlay(rule,x,y);
    }
    public void RestoreBed(OverlayTile tile)
    {
        int key=tile.Y*Width+tile.X;
        SurfaceOverlays[key]=tile;
        if(tile.Name=="BASALT")BasaltCells.Add(key);
        OverlayChanged?.Invoke(tile);
    }
    // Radius in tiles. One budget entry per distinct touched tile for this emitter.
    public void GenerateOverlay(OverlayRule rule,float x,float y,LavaSupply? emitter=null,float density=1,int origin=-1,bool impact=false)
    {
        float r=rule.Radius;
        if(!(r>0 && r<=32) || !IsInside(x,y))return;
        for(int j=(int)Floor(y-r);j<=y+r;j++)
        for(int i=(int)Floor(x-r);i<=x+r;i++)
        {
            if(!IsInside(i,j) || IsOccupied(i,j) || TerrainAt(i,j)==TerrainType.Water)continue;
            int key=j*Width+i;
            if(emitter!=null && emitter.Laid.Count>=emitter.TileLimit && !emitter.Laid.Contains(key))continue;
            SurfaceOverlays.TryGetValue(key,out var tile);
            bool changed=false,touched=false;
            int xmin=Math.Max(0,(int)Floor((x-r-i)*8)),xmax=Math.Min(7,(int)((x+r-i)*8));
            for(int v=Math.Max(0,(int)Floor((y-r-j)*8));v<8 && v<=(y+r-j)*8;v++)
            for(int u=xmin;u<=xmax;u++)
            {
                float dx=i+(u+.5f)/8-x,dy=j+(v+.5f)/8-y;
                float w=1-(dx*dx+dy*dy)/(r*r);
                if(w<=0)continue;
                if(tile==null)
                {
                    tile=new(i,j,rule.Name);SurfaceOverlays.Add(key,tile);changed=true;
                }
                if(tile.Name!=rule.Name){tile.Name=rule.Name;changed=true;}
                if(!touched)
                {
                    touched=true;
                    emitter?.Laid.Add(key);
                    if(rule.Name=="LAVA")_hot.Add(tile);
                }
                int q=v*8+u;
                byte depth=(byte)Math.Clamp((int)(density*(54+201*w)),1,255);
                if(depth>=tile.Depth[q] || tile.Until[q]<=_surfaceClock)
                {
                    tile.Time[q]=emitter?.Time??4;
                    var dir=emitter==null?Vector3.UnitY:emitter.GoalDirection;
                    tile.Cross[q]=((dx-dy)*dir.Y-(dx+dy)*dir.X)*30;
                }
                tile.Depth[q]=Math.Max(depth,tile.Depth[q]);
                if(rule.Name=="LAVA")
                {
                    float until=_surfaceClock+rule.Lifetime;
                    if(emitter is { RimCooling:>0 })
                    {
                        float edge=1-w;
                        until-=emitter.RimCooling*edge*edge;
                    }
                    if(tile.Until[q]<=until)
                    {
                        tile.Until[q]=until;
                        tile.Source[q]=emitter?.SourceId??origin;
                        tile.Impact[q]=impact;
                        tile.Pool[q]=emitter==null && (rule.LocalPool || rule.Lifetime<7.5f);
                    }
                }
            }
            if(changed)OverlayChanged?.Invoke(tile!);
        }
    }
    public bool MoltenAt(float x,float y,float pad=0)
    {
        if(_hot.Count==0||!IsInside(x,y))return false;
        int l=(int)Floor((x-pad)*8),t=(int)Floor((y-pad)*8);
        int r=(int)Floor((x+pad)*8),b=(int)Floor((y+pad)*8);
        // Resolve a tile once per intersected block. A vehicle footprint
        // normally tests sixteen samples but only one or two distinct tiles.
        for(int by=t>>3;by<=b>>3;by++)
        for(int bx=l>>3;bx<=r>>3;bx++)
        {
            if(!SurfaceOverlays.TryGetValue(by*Width+bx,out var tile))continue;
            int x0=Math.Max(l,bx*8),x1=Math.Min(r,bx*8+7);
            int y0=Math.Max(t,by*8),y1=Math.Min(b,by*8+7);
            for(int j=y0;j<=y1;j++)
            for(int i=x0;i<=x1;i++)
                if(tile.Until[(j&7)*8+(i&7)]>_surfaceClock)return true;
        }
        return false;
    }
    public void CoolSource(int site)
    {
        foreach(var tile in _hot)
            for(int q=0;q<64;q++)if(tile.Source[q]==site)tile.Until[q]=0;
        _treads.Clear();Settle();
    }
    private void Settle()
    {
        _cold.Clear();
        foreach(var tile in _hot)
        {
            bool live=false;
            foreach(float until in tile.Until)if(until>_surfaceClock){live=true;break;}
            if(!live)_cold.Add(tile);
        }
        foreach(var tile in _cold)
        {
            _hot.Remove(tile);tile.Name="BASALT";
            BasaltCells.Add(tile.Y*Width+tile.X);OverlayChanged?.Invoke(tile);
        }
    }
    private bool AtBase(Structure s)
    {
        // Only the outer perimeter can be wet. No damage multiplier for large buildings.
        for(int x=s.X;x<s.X+s.Width;x++)
        for(int a=0;a<8;a++)
            if(MoltenAt(x+(a+.5f)/8,s.Y-.06f)||MoltenAt(x+(a+.5f)/8,s.Y+s.Height+.06f))return true;
        for(int y=s.Y;y<s.Y+s.Height;y++)
        for(int a=0;a<8;a++)
            if(MoltenAt(s.X-.06f,y+(a+.5f)/8)||MoltenAt(s.X+s.Width+.06f,y+(a+.5f)/8))return true;
        return false;
    }
    public int CharredFoundations {get;private set;}
    // Cosmetic rubble only. Leave all temperatures, flow budgets and movement untouched.
    private void ScorchFoundation(Structure s)
    {
        if(_hot.Count==0 || !AtBase(s))return;
        CharredFoundations++;
        float seed=s.X*3.07f+s.Y*4.11f;
        for(int j=s.Y;j<s.Y+s.Height;j++)
        for(int i=s.X;i<s.X+s.Width;i++)
        {
            int key=j*Width+i;
            if(SurfaceOverlays.TryGetValue(key,out var prior) && prior.Name!="SCORIA")continue;
            var patch=prior??new OverlayTile(i,j,"SCORIA");
            for(int q=0;q<64;q++)
            {
                float x=i+((q&7)+.5f)/8,y=j+((q>>3)+.5f)/8;
                float u=(x-s.CenterX)*2/s.Width,v=(y-s.CenterY)*2/s.Height;
                float grain=Abs(Sin(x*24.7f+y*36.1f)*671.87f%1);
                float a=u+.14f*Sin(v*4+seed)+.07f*Cos(y*10);
                float b=v+.12f*Cos(u*5-seed)+.09f*Sin(x*9);
                float edge=Sqrt(a*a+b*b)+.12f*Sin(7*u+3*v+seed)+.22f*(grain-.5f);
                float weight=Math.Clamp((1.19f-edge)*2.8f,0,1);
                patch.Depth[q]=(byte)(weight*(81+104*grain));
            }
            RestoreBed(patch);
        }
    }
    private void TrackUnit(Unit u)
    {
        var tracks=VolcanoRules.Tracks;
        var pos=new Vector2(u.X,u.Y);
        if(!_treads.TryGetValue(u.Id,out var prev)){_treads[u.Id]=(pos,0,-1);return;}
        float distance=Vector2.Distance(prev.At,pos);
        if(distance<.06f)return;
        if(distance>1.6f){_treads[u.Id]=(pos,0,-1);return;}
        int steps=(int)Ceiling(distance/.11f);
        float carry=prev.Carry;int owner=prev.Owner;
        Vector2 lateral=Vector2.Normalize(new Vector2(pos.Y-prev.At.Y,prev.At.X-pos.X))*.15f;
        for(int j=1;j<=steps;j++)
        {
            var p=Vector2.Lerp(prev.At,pos,j/(float)steps);
            TriggerOverlay(OverlayTrigger.Movement,u.Type,p.X,p.Y);
            if(!u.IsVehicle || u.IsHovering || _hot.Count==0 || tracks.CarryLimit==0)continue;
            for(int side=-1;side<=1;side+=2)
            {
                var at=p+lateral*side;
                if(!IsInside(at.X,at.Y))continue;
                int key=(int)at.Y*Width+(int)at.X,q=((int)(at.Y*8)&7)*8+((int)(at.X*8)&7);
                if(SurfaceOverlays.TryGetValue(key,out var t) && t.Until[q]>_surfaceClock && t.Depth[q]>tracks.PickupThreshold)
                {
                    // A low threshold can expose a layer thinner than one configured pickup.
                    int lift=Math.Min((int)t.Depth[q],Math.Min(tracks.PickupAmount,tracks.CarryLimit-(int)carry));
                    if(lift<=0)continue;
                    t.Depth[q]-=(byte)lift;carry+=lift;owner=t.Source[q];
                    if(t.Depth[q]==0)t.Until[q]=0;
                }
                else if(carry>=tracks.ReleaseThreshold && tracks.ReleaseAmount>0 && tracks.DropSeconds>0)
                {
                    float load=Min(carry,tracks.ReleaseAmount);
                    GenerateOverlay(new("LAVA",tracks.DropRadius,tracks.DropSeconds){LocalPool=true},
                        at.X,at.Y,null,load/178,owner);
                    carry-=load;DragDeposits++;
                }
            }
        }
        _treads[u.Id]=(pos,carry,owner);
    }
    private void StepOverlays(float dt)
    {
        _surfaceClock+=dt;
        if(_hot.Count==0 && OverlayRules.Count==0){if(_treads.Count>0)_treads.Clear();return;}
        Settle();
        var damage=VolcanoRules.Damage;
        foreach(var u in _units)
        {
            if(u.IsDead||u.IsLoaded||u.IsAircraft||u.IsNaval||u.IsSubmarine){_treads.Remove(u.Id);continue;}
            if(u.IsVehicle||OverlayRules.Count!=0)TrackUnit(u);
            if(damage.UnitDps<=0 || !MoltenAt(u.X,u.Y,u.IsVehicle?.19f:.09f))continue;
            float hp=u.Hp;u.TakeDamage(damage.UnitDps*dt);
            if(u.Hp<hp)UnitBurned?.Invoke(u,hp-Max(0,u.Hp));
        }
        if(_hot.Count==0 || damage.BuildingDps<=0)return;
        foreach(var s in _structures)
        {
            if(s.IsDead || s.IsInvulnerable || !AtBase(s))continue;
            s.TakeDamage(damage.BuildingDps*dt);LavaDamage?.Invoke(s);
            if(s.IsDead)_effects.Add(new Effect(EffectKind.Explosion,s.CenterX,s.CenterY,2.6f,2.5f));
        }
    }
}
#endif
