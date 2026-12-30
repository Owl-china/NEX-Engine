#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using static System.MathF;
namespace Nex.Core;

/// <summary>Local reverse integration field at the configured resolution. Each valid cell
/// points downhill in travel cost. A removed footprint can change the field upstream.</summary>
public sealed class LavaFlowField
{
    public VolcanoTuning.FlowRules Rules {get;}
    private int Scale=>Rules.SamplesPerTile;
    private int Margin=>Rules.Margin;
    private readonly int _left,_top,_width,_height,_side;
    private readonly float[] _cost,_weight;
    private readonly int[] _next;
    private readonly bool[] _wall;
    private readonly Vector2 _axis;
    private readonly Vector2[]? _guide;
    private readonly PriorityQueue<int,float> _queue=new();
    private readonly List<Vector2> _ribbon=new();
    private readonly List<float> _distance=new();
    private readonly HashSet<int> _nearby=new();
    private int _revision=-1;
    public readonly Vector2 Start,Goal;
    public readonly LavaSupply Supply;
    public float Distance,Length;
    public bool Guided {get;private set;}
    public bool Departed,Finished,Redirecting;
    public int Bends=>Math.Max(0,_ribbon.Count-2);
    public LavaFlowField(Vector2 start,Vector2 goal,int side,LavaSupply supply,Vector2[]? guide=null,
        VolcanoTuning.FlowRules? rules=null)
    {
        Rules=rules??VolcanoTuning.Default.Flow;
        Start=start;Goal=goal;_side=side;Supply=supply;
        _guide=guide;
        _axis=Vector2.Normalize(goal-start);
        _left=(int)Floor(Min(start.X,goal.X))-Margin;
        _top=(int)Floor(Min(start.Y,goal.Y))-Margin;
        _width=((int)Ceiling(Max(start.X,goal.X))+Margin-_left)*Scale;
        _height=((int)Ceiling(Max(start.Y,goal.Y))+Margin-_top)*Scale;
        _cost=new float[_width*_height];_weight=new float[_cost.Length];
        _next=new int[_cost.Length];_wall=new bool[_cost.Length];
    }
    private int Key(Vector2 p)=>Math.Clamp((int)((p.Y-_top)*Scale),0,_height-1)*_width+Math.Clamp((int)((p.X-_left)*Scale),0,_width-1);
    private Vector2 Center(int id)=>new(_left+(id%_width+.5f)/Scale,_top+(id/_width+.5f)/Scale);
    public bool Refresh(GameWorld world)
    {
        if(_revision==world.ObstacleRevision)return false;
        int found=0;
        bool changed=_revision<0;
        _revision=world.ObstacleRevision;
        foreach(var s in world.Structures)
        {
            if(s.IsDead||s.X+s.Width<=_left||s.Y+s.Height<=_top||
               s.X>=_left+_width/Scale||s.Y>=_top+_height/Scale)continue;
            found++;if(_nearby.Add(s.Id))changed=true;
        }
        if(!changed&&found==_nearby.Count)return false;
        _nearby.Clear();
        for(int j=0;j<_height;j+=Scale)for(int i=0;i<_width;i+=Scale)
        {
            int x=_left+i/Scale,y=_top+j/Scale;
            bool blocked=!world.IsInside(x,y)||world.TerrainAt(x,y)==TerrainType.Water;
            for(int k=0;k<Scale;k++)Array.Fill(_wall,blocked,(j+k)*_width+i,Scale);
        }
        foreach(var s in world.Structures)
        {
            if(s.IsDead||s.X+s.Width<=_left||s.Y+s.Height<=_top||
               s.X>=_left+_width/Scale||s.Y>=_top+_height/Scale)continue;
            _nearby.Add(s.Id);
            int l=Math.Max(0,(s.X-_left)*Scale),r=Math.Min(_width,(s.X+s.Width-_left)*Scale);
            for(int y=Math.Max(0,(s.Y-_top)*Scale);y<Math.Min(_height,(s.Y+s.Height-_top)*Scale);y++)
                Array.Fill(_wall,true,y*_width+l,r-l);
        }
        int sink=Key(Goal);float closest=float.PositiveInfinity;
        Guided=false;
        _queue.Clear();_ribbon.Clear();_distance.Clear();Length=0;
        if(_wall[Key(Start)])return true;
        // The ground reach inherits the bends of the original channel. Validate every
        // segment again on a footprint change, then fall back to obstacle integration.
        if(_guide is {Length:>0} && !_wall[Key(Goal)])
        {
            var last=Start;
            bool open=true;
            foreach(var p in _guide)
            {
                if(!Clear(last,p)){open=false;break;}
                last=p;
            }
            if(open && Clear(last,Goal))
            {
                Guided=true;
                Add(Start);
                foreach(var p in _guide)Add(p);
                Add(Goal);
                return true;
            }
        }
        // Most routes use the authored guide. Allocate integration work only
        // when that guide is obstructed or the target is itself blocked.
        Array.Fill(_cost,float.PositiveInfinity);Array.Fill(_next,-1);
        for(int k=0;k<_wall.Length;k++)
        {
            if(_wall[k])continue;
            var p=Center(k);float d=Vector2.DistanceSquared(p,Goal);
            if(d<closest){closest=d;sink=k;}
            var delta=p-Start;
            float offset=(_axis.X*delta.Y-_axis.Y*delta.X)*_side;
            // Paired inlets prefer opposite banks, with either side available if the other closes.
            int x=k%_width,y=k/_width;
            bool near=x==0||x==_width-1||y==0||y==_height-1||
                _wall[k-1]||_wall[k+1]||_wall[k-_width]||_wall[k+_width];
            _weight[k]=1+Rules.LateralCost*Abs(offset)+Rules.OppositeCost*Math.Clamp(-offset,0,1)+(near?Rules.WallCost:0);
        }
        if(_wall[sink])return true;
        _queue.Enqueue(sink,0);_cost[sink]=0;
        while(_queue.TryDequeue(out int k,out float cost))
        {
            if(cost>_cost[k])continue;
            int x=k%_width,y=k/_width;
            for(int j=-1;j<=1;j++)for(int i=-1;i<=1;i++)
            {
                if((i==0&&j==0)||(uint)(x+i)>=(uint)_width||(uint)(y+j)>=(uint)_height)continue;
                int n=k+j*_width+i;
                if(_wall[n] || (i*j!=0&&(_wall[k+i]||_wall[k+j*_width])))continue;
                float step=cost+(i*j==0?1:1.414214f)*(_weight[n]+_weight[k])*.5f;
                if(step>=_cost[n])continue;
                _cost[n]=step;_next[n]=k;_queue.Enqueue(n,step);
            }
        }
        // Integrate the vector field from the foot, skipping collinear samples on clear ground.
        int cell=Key(Start);
        if(!float.IsFinite(_cost[cell]))return true;
        Add(Start);
        var end=_wall[Key(Goal)]?Center(sink):Goal;
        // Stay on the direct approach until the blocking face.
        if(!Clear(Start,end))
        {
            float run=Vector2.Distance(Start,end);
            var unit=Vector2.Normalize(end-Start);
            float straight=0;
            for(float d=.1f;d<run;d+=.1f)
            {
                var p=Start+unit*d;
                if(!Clear(Start+unit*straight,p) || !float.IsFinite(_cost[Key(p)]))break;
                straight=d;
            }
            if(straight>1.55f)
            {
                var turn=Start+unit*(straight-1.45f);
                cell=Key(turn);Add(turn);
            }
        }
        while(cell!=sink)
        {
            var here=_ribbon[^1];
            if(Clear(here,end)){Add(end);return true;}
            int best=_next[cell];
            for(int n=_next[best];n>=0;n=_next[n])
            {
                if(!Clear(here,Center(n)))break;
                best=n;
            }
            Add(Center(best));cell=best;
        }
        Add(end);return true;
    }
    private bool Clear(Vector2 a,Vector2 b)
    {
        float radius=Rules.WallClearance;
        int count=(int)Ceiling(Vector2.Distance(a,b)*10);
        for(int i=1;i<=count;i++)
        {
            var p=Vector2.Lerp(a,b,i/(float)count);
            if(_wall[Key(p)]||_wall[Key(p+new Vector2(radius,0))]||_wall[Key(p-new Vector2(radius,0))]||
               _wall[Key(p+new Vector2(0,radius))]||_wall[Key(p-new Vector2(0,radius))])return false;
        }
        return true;
    }
    private void Add(Vector2 p)
    {
        if(_ribbon.Count>0)
        {
            float d=Vector2.Distance(_ribbon[^1],p);
            if(d<.0001f)return;
            Length+=d;
        }
        _ribbon.Add(p);_distance.Add(Length);
    }
    public Vector2 At(float d)
    {
        if(_ribbon.Count<2)return Start;
        for(int i=1;i<_distance.Count;i++)
            if(d<=_distance[i])return Vector2.Lerp(_ribbon[i-1],_ribbon[i],
                (d-_distance[i-1])/(_distance[i]-_distance[i-1]));
        return _ribbon[^1];
    }
    // Only resume from the continuous hot reach of this supply, never from isolated pools.
    public void Reconnect(GameWorld world)
    {
        float reached=0;
        for(float d=Rules.ReconnectStep;d<=Length;d+=Rules.ReconnectStep)
        {
            var p=At(d);
            if(!Supply.Laid.Contains((int)p.Y*world.Width+(int)p.X)||!world.MoltenAt(p.X,p.Y,Rules.ReconnectRadius))break;
            reached=d;
        }
        Distance=Max(0,reached-Rules.ReconnectBackoff);
        Redirecting=reached>0 && reached+Rules.ReconnectGap<Length && !Supply.Empty;
    }
}
#endif
