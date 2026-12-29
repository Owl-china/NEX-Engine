#if NEX_BETA
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Numerics;
using static System.MathF;

namespace Nex.Core;

public enum GyrePhase : byte { NoWater, Waiting, Blocked, Forming, Active, Fading }

/// <summary>One physical eye per sea. Owned by the match, outside the combat and graphics random streams.</summary>
public sealed partial class GyreCycle
{
    private NavalRules _rules;
    private readonly Random _random;
    private readonly int[] _sites;
    private readonly record struct Row(int Y,int Left,int Right);
    private readonly Row[] _rows;
    private readonly float _bodyRadius, _avoidSquared, _shiftSquared;
    private double _remaining;
    private float _lifetime, _ramp;
    private int _lastCell=-1;
    public int Seed { get; }
    public int CandidateCount=>_sites.Length;
    public int Number { get; private set; }
    public int Checks { get; private set; }
    public float Remaining=>(float)System.Math.Max(0,_remaining);
    public GyrePhase Phase { get; private set; }
    public Vector2? PreviousCenter { get; private set; }
    public float Lifetime=>_lifetime;
    // A manual request is consumed by the next simulation tick, never by a draw call.
    public bool RefreshPending {get;private set;}
    public void RequestRefresh()
    {
        if(_sites.Length>0)RefreshPending=true;
    }
    internal GyreCycle(GameWorld world,WaterDepthMap sea,NavalRules naval,bool[]? playable,
                       Func<int,int,bool>? inland,Func<int,int,bool>? reserved)
    {
        _rules=naval;
        var cfg=naval.Spawn;
        Seed=cfg.Seed==0?Random.Shared.Next(1,int.MaxValue):cfg.Seed;
        _random=new Random(Seed);
        _bodyRadius=naval.Radius+cfg.ShoreGap;
        _avoidSquared=(naval.Radius+cfg.ShipGap)*(naval.Radius+cfg.ShipGap);
        _shiftSquared=cfg.MinShift*cfg.MinShift;
        _rows=Footprint(_bodyRadius);
        _sites=Sites(world,sea,playable,inland,reserved,_rows,cfg.MinDepth);
        if(_sites.Length==0)return;
        ConfigureDrift(world);
        Phase=GyrePhase.Waiting;
        _remaining=cfg.FirstDelay;
        if(_remaining==0)TrySpawn(world,sea);
    }

    // Include both the physics disk and the half-cell shifted surface projection.
    // The same spans protect the bank, the six test berths, ice and newly occupied cells.
    private static Row[] Footprint(float radius)
    {
        const float s=SeaGyre.SurfaceOffset;
        int m=(int)Floor(radius+.5f+s);
        var lines=new List<Row>(m*2+1);
        for(int y=-m;y<=m;y++)
        {
            int left=m+1,right=-m-1;
            for(int x=-m;x<=m;x++)
            {
                if(!SeaGyre.Touches(x,y,radius) && !SeaGyre.Touches(x-s,y-s,radius))continue;
                left=Math.Min(left,x);
                right=x;
            }
            if(left<=right)lines.Add(new(y,left,right));
        }
        return lines.ToArray();
    }

    // Classify salt water once. The playable diamond, rather than the square backing
    // array, defines the open coast. Narrow channels and isolated lakes cannot seed the flood.
    private static int[] Sites(GameWorld w,WaterDepthMap sea,bool[]? playable,
        Func<int,int,bool>? inland,Func<int,int,bool>? reserved,Row[] rows,float minimum)
    {
        int width=w.Width,height=w.Height,count=checked(width*height);
        if(playable!=null && playable.Length<count)throw new ArgumentException("Incomplete map mask",nameof(playable));
        int firstOffset=rows[0].Y,lastOffset=rows[^1].Y;
        if(width<=lastOffset-firstOffset || height<=lastOffset-firstOffset)return [];
        byte[] state=ArrayPool<byte>.Shared.Rent(count);
        int[] queue=ArrayPool<int>.Shared.Rent(count);
        try
        {
            int first=0,last=0;
            for(int y=0,i=0;y<height;y++)
            for(int x=0;x<width;x++,i++)
            {
                state[i]=0;
                if(playable!=null && !playable[i] || w.TerrainAt(x,y)!=TerrainType.Water ||
                   sea[x,y] is { Kind: WaterKind.None or WaterKind.Beach } or {Pond:true} or {OnBank:true} or {ChannelEdges: not 0} ||
                   inland?.Invoke(x,y)==true)continue;
                bool edge=x==0 || y==0 || x==width-1 || y==height-1 || playable!=null &&
                    (!playable[i-1] || !playable[i+1] || !playable[i-width] || !playable[i+width]);
                state[i]=edge?(byte)2:(byte)1;
                if(edge)queue[last++]=i;
            }
            if(last==0)return [];
            while(first<last)
            {
                int i=queue[first++],x=i%width;
                if(x!=0)Visit(i-1);
                if(x+1<width)Visit(i+1);
                if(i>=width)Visit(i-width);
                if(i+width<count)Visit(i+width);
            }
            void Visit(int k)
            {
                if(state[k]!=1)return;
                state[k]=2;
                queue[last++]=k;
            }

            // The flood queue doubles as the free run ending at each cell. Check the
            // exact disk in row spans at load time. No per-tick terrain scans or list construction.
            for(int y=0,i=0;y<height;y++)
            {
                int run=0;
                for(int x=0;x<width;x++,i++)
                    queue[i]=state[i]==2 && reserved?.Invoke(x,y)!=true && sea.Speed(x,y,MarineAccess.LargeShip)>0
                        ? ++run : (run=0);
            }
            var sites=new List<int>();
            for(int y=-firstOffset;y<height-lastOffset;y++)
            for(int x=-firstOffset;x<width-lastOffset;x++)
            {
                int i=y*width+x;
                if(queue[i]==0 || sea[x,y].Kind==WaterKind.Shallow || sea[x,y].Depth(.5f,.5f)<minimum)continue;
                bool clear=true;
                foreach(var row in rows)
                    if(queue[i+row.Y*width+row.Right]<row.Right-row.Left+1)
                    { clear=false; break; }
                if(clear)sites.Add(i);
            }
            return sites.ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(state);
            ArrayPool<int>.Shared.Return(queue);
        }
    }

    private bool Clear(GameWorld w,WaterDepthMap sea,Vector2 p)
    {
        // Unit checks are deliberately independent of visibility, faction, camera and quality.
        for(int i=0;i<w.Units.Count;i++)
        {
            var ship=w.Units[i];
            if(ship.IsDead || ship.IsLoaded || ship.IsAirTarget || ship.Ship.Class==ShipClass.None)continue;
            if(Vector2.DistanceSquared(new(ship.X,ship.Y),p)<=_avoidSquared)return false;
        }
        return ClearWater(w,sea,p);
    }

    // Moving eyes must be able to intercept ships, but not cross newly built yards or ice.
    private bool ClearWater(GameWorld w,WaterDepthMap sea,Vector2 p)
    {
        float square=_bodyRadius*_bodyRadius;
        for(int i=0;i<w.Structures.Count;i++)
        {
            var b=w.Structures[i];
            if(b.IsDead)continue;
            float dx=Max(0,Abs(p.X-b.CenterX)-b.Width*.5f),dy=Max(0,Abs(p.Y-b.CenterY)-b.Height*.5f);
            if(dx*dx+dy*dy<=square)return false;
            dx=Max(0,Abs(p.X+SeaGyre.SurfaceOffset-b.CenterX)-b.Width*.5f);
            dy=Max(0,Abs(p.Y+SeaGyre.SurfaceOffset-b.CenterY)-b.Height*.5f);
            if(dx*dx+dy*dy<=square)return false;
        }
        int x=(int)p.X,y=(int)p.Y;
        foreach(var row in _rows)
        for(int i=row.Left;i<=row.Right;i++)
        {
            int j=row.Y;
            if(w.TerrainAt(x+i,y+j)!=TerrainType.Water || sea.Speed(x+i,y+j,MarineAccess.LargeShip)<=0 ||
               !w.Vortex.OnMap(w,new(p.X+i,p.Y+j)))return false;
        }
        return true;
    }

    private float Duration(float min,float max)=>min+(max-min)*_random.NextSingle();
    private void Wait()
    {
        var cfg=_rules.Spawn;
        Phase=GyrePhase.Waiting;
        _remaining=Duration(cfg.GapMin,cfg.GapMax);
    }
    private void TrySpawn(GameWorld world,WaterDepthMap sea)
    {
        var cfg=_rules.Spawn;
        Checks=0;
        if(cfg.Chance<100 && _random.NextSingle()*100>=cfg.Chance)
        {
            Wait();
            _remaining=System.Math.Max(_remaining,cfg.Retry);
            return;
        }
        int n=Math.Min(_sites.Length,cfg.Attempts);
        for(int i=0;i<n;i++)
        {
            // A partial shuffle supplies distinct candidates even on tiny islands.
            int pick=_random.Next(i,_sites.Length);
            (_sites[i],_sites[pick])=(_sites[pick],_sites[i]);
            int k=_sites[i];
            Checks++;
            var p=new Vector2(k%world.Width+.5f,k/world.Width+.5f);
            if(k==_lastCell || PreviousCenter is {} recent && Vector2.DistanceSquared(p,recent)<_shiftSquared ||
                !Clear(world,sea,p))continue;
            _lastCell=k;
            _remaining=_lifetime=Duration(cfg.LifeMin,cfg.LifeMax);
            _ramp=Min(cfg.Fade,_lifetime*.5f);
            Number++;
            sea.Gyre=new SeaGyre(p,_rules);
            Envelope(sea.Gyre);
            Hold();
            return;
        }
        Phase=GyrePhase.Blocked;
        _remaining=cfg.Retry;
    }
    private void Envelope(SeaGyre site)
    {
        float remaining=Remaining, elapsed=_lifetime-remaining;
        Phase=elapsed<_ramp ? GyrePhase.Forming : remaining<_ramp ? GyrePhase.Fading : GyrePhase.Active;
        float t=_ramp<=0 ? 1 : Math.Clamp(Min(remaining,elapsed)/_ramp,0,1);
        site.Strength=t*t*(3-2*t);
    }
    internal void Step(GameWorld world,WaterDepthMap sea,float dt)
    {
        if(_sites.Length==0 || !(dt>0))return;
        bool requested=RefreshPending;
        RefreshPending=false;
        _remaining-=dt;
        if(sea.Gyre is {} site)
        {
            if(!requested && _remaining>0)
            {
                Envelope(site);
                if(Phase==GyrePhase.Active && _driftRandom!=null)MoveEye(world,sea,site,dt);
                else if(Phase==GyrePhase.Fading)StopDrift();
                return;
            }
            StopDrift();
            PreviousCenter=site.Center;
            sea.Gyre=null;
            if(!requested)Wait();
            // Clear the old force before Unit.Update reads SurfaceSpeed, even with zero gap.
            for(int i=0;i<world.Units.Count;i++)world.Units[i].CurrentContact=null;
        }
        if(requested || _remaining<=0)TrySpawn(world,sea);
    }
}
#endif
