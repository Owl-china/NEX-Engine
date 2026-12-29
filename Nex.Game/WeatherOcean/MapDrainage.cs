#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using Nex.Core;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private bool CityWater => _theater==TheaterProfile.Urban || _theater==TheaterProfile.NewUrban;
    private bool OrdinaryWaterMap => !_weatherLab && _map!=null && _pendingMap?.Campaign!=true &&
        _theater!=TheaterProfile.Lunar && _launchMode is not ("citygallery" or "coral" or "seagrass" or "trench");
    private bool CanMapInland()
    {
        var rules=InlandWater.Config;
        return OrdinaryWaterMap && rules.Enabled &&
            (CityWater ? rules.Urban : rules.NaturalMaps && (MatchArt.Ocean || _coastPreview));
    }
    private bool MapPonds => OrdinaryWaterMap && InlandWater.Config.PondWading;

    private void StartMappedInland(bool render)
    {
        var field=InlandField.FromMap(InlandWater.Config,_mapSize,_mapCells,_waterCells,
            _waterDepth,_shoreline,_world.TileLevels,CityWater,_theater==TheaterProfile.Desert,_theater==TheaterProfile.Snow,render);
        if(!render || field.Count==0) return;
        _oceanMesh.Fresh=field;
        var q=GraphicsQuality.Active;
        var banks=field.Urban && field.Rules.UrbanReflection>0 && q.Allows(QualityLevel.Medium)
            ? CaptureWaterfront(field) : null;
        var gravel=InlandField.BeginGravel(field.Rules,q,banks,field.Urban);
        if(Renderer.PrepareInland()) field.PrepareGravel(gravel);
        Console.WriteLine($"InlandWater {_theater.Extension}: {field.Count}/{_waterCells.Length} cells, compact material={field.GravelMap!=null}");
    }
}

internal sealed partial class InlandField
{
    internal readonly record struct SampleCell(int X,int Y,float Depth,int Level,bool Edge,bool Quay=false);
    internal static InlandField FromMap(InlandWater rules,int size,bool[]? valid,
        ReadOnlySpan<(int X,int Y,int Zone)> cells,WaterDepthMap floor,Shoreline? shore,byte[]? levels,
        bool urban,bool desert,bool snow,bool render=true)
    {
        var wet=new List<SampleCell>(cells.Length);
        foreach(var (x,y,_) in cells)
        {
            var tile=floor[x,y];
            // A bridge or a narrow canal can contain water pixels without being
            // a navigable water tile. ClipInsets has already rejected high ground.
            if(tile.Kind==WaterKind.None || tile.OnBank)
            {
                if(shore==null || !shore.HasChannel(x,y) || shore.Patch(x,y) is not {} patch ||
                    !ContainsWater(patch)) continue;
            }
            int k=y*size+x;
            bool edge=x==0 || y==0 || x==size-1 || y==size-1 || valid!=null &&
                (!valid[k-1] || !valid[k+1] || !valid[k-size] || !valid[k+size]);
            bool quay=(urban || rules.PondWading) && shore?.Patch(x,y) is {} coast &&
                Array.Exists(coast,static p=>p.WallMask>64);
            wet.Add(new(x,y,tile.Depth(.5f,.5f),levels?[k] ?? 0,edge,quay));
        }
        return FromCells(rules,size,wet,cells,urban,desert,snow,floor,render);
    }

    // Some narrow TMP streams cross a corner, leaving the tile centre dry.
    // Sample inside each quadrant. Do not include a wall without any visible
    // water, a mere shared vertex, or a shore's partially transparent fringe.
    internal static bool ContainsWater(Shoreline.Point[] patch)
    {
        const int n=Shoreline.N;
        static bool Wet(Shoreline.Point p) => p.WallMask>127 ? p.WaterMask>128 :
            p.Weight>.45f && p.Distance>.02f;
        if(Wet(patch[patch.Length/2]))return true;
        for(int j=n/8;j<n;j+=n/4)
        for(int i=n/8;i<n;i+=n/4)
            if(Wet(patch[j*(n+1)+i]))return true;
        return false;
    }

    internal bool EntireMap { get; private set; }

    // The triangular water apron below a steep quay has no water cell of
    // its own. Continue the two samples on the shared edge without marking
    // the raised pavement as wet or changing the number of water cells.
    internal Reach SurfaceReach(int x,int y,int slant)
    {
        if(slant==0)return Get(x,y);
        var (u,v)=Shoreline.QuayChannel(x,y,slant);
        if((uint)u>=_size || (uint)v>=_size)return default;
        var edge=Get(u,v);
        return slant>0 ? new(edge.A,edge.B,edge.A,edge.B) : new(edge.A,edge.A,edge.C,edge.C);
    }

    // Use the same bank distance as water projection. Test a short, fixed
    // lattice only at existing decoration candidates, never during rendering.
    internal static bool TryPlant(Shoreline.Point[] patch,float inset,ref float u,ref float v)
    {
        float x=u,y=v,best=float.MaxValue;
        const int n=Shoreline.N;
        for(int j=1;j<n;j+=2)
        for(int i=1;i<n;i+=2)
        {
            var edge=patch[j*(n+1)+i];
            if(edge.WallMask>0 || edge.Weight<.2f || edge.Distance is >-.09f or <-.55f)continue;
            float a=i/(float)n,b=j/(float)n;
            float score=MathF.Abs(edge.Distance+.17f+inset)+.19f*((u-a)*(u-a)+(v-b)*(v-b));
            if(score>=best)continue;
            x=a; y=b; best=score;
        }
        u=x; v=y;
        return best<float.MaxValue;
    }

    internal bool NextToParkBank(Shoreline shore,int x,int y)
    {
        // Original green/glat transitions span up to three tiles beyond a
        // pond. Keep their full footprint instead of cutting through a tile set.
        const int extent=3;
        for(int b=Math.Max(0,y-extent);b<=Math.Min(y+extent,_size-1);b++)
        for(int a=Math.Max(0,x-extent);a<=Math.Min(x+extent,_size-1);a++)
            if(shore.IsBeach(a,b) && Get(a,b) is { Full:true, A.Z:<.1f }) return true;
        return false;
    }

    internal static InlandField FromCells(InlandWater rules,int size,List<SampleCell> wet,
        ReadOnlySpan<(int X,int Y,int Zone)> draw,bool urban,bool desert=false,bool snow=false,
        WaterDepthMap? floor=null,bool render=true)
    {
        var field=new InlandField(rules,size,urban,desert,snow);
        field.Trace(size,wet,draw,rules.PondWading ? floor : null,render);
        field.EntireMap=draw.Length>0 && field.Count==draw.Length && !field._mixed;
        return field;
    }

    // Build once, propagating along connected wet cells instead of using
    // straight-line distances that would cut across levees or islands.
    private void Trace(int size,List<SampleCell> wet,ReadOnlySpan<(int X,int Y,int Zone)> draw,
        WaterDepthMap? floor,bool render)
    {
        if(wet.Count==0)return;
        int stride=size+2,length=checked(stride*stride);
        int Index(int x,int y)=>x+1+(y+1)*stride;
        var key=new int[length];
        var dist=new int[length];
        var samples=render ? new Vector4[length] : Array.Empty<Vector4>();
        var scratch=render ? new Vector4[length] : Array.Empty<Vector4>();
        int[] directions=[1,-1,stride,-stride];
        Vector2[] unit=[new(1,1),new(-1,-1),new(-1,1),new(1,-1)];
        var todo=new Queue<int>();
        var body=new List<int>();
        for(int i=0;i<wet.Count;i++)key[Index(wet[i].X,wet[i].Y)]=i+1;
        // Distances use a positive sentinel so disconnected lakes can share the array.
        int Flood(int root,bool collect)
        {
            int last=root;
            dist[root]=1;
            todo.Enqueue(root);
            while(todo.TryDequeue(out int id))
            {
                last=id;
                if(collect) body.Add(id);
                foreach(int step in directions)
                {
                    int n=id+step;
                    if(key[n]==0 || dist[n]!=0)continue;
                    dist[n]=dist[id]+1;
                    todo.Enqueue(n);
                }
            }
            return last;
        }
        // In a tidal city a river can be as wide as an open coast. Look for
        // separate openings, not just a long edge wrapping around a corner.
        // Eight neighbours are required along the diagonal borders of an isometric map.
        bool SeveralMouths()
        {
            int mouths=0;
            foreach(int k in body)
            {
                if(dist[k]<=0 || !wet[key[k]-1].Edge)continue;
                todo.Enqueue(k);
                dist[k]=-dist[k];
                int span=0;
                while(todo.TryDequeue(out int at))
                {
                    span++;
                    for(int j=-stride;j<=stride;j+=stride)
                    for(int i=-1;i<=1;i++)
                    {
                        int other=at+i+j;
                        int id=key[other];
                        if(id==0 || dist[other]<=0 || !wet[id-1].Edge)continue;
                        // Do not follow a shared corner into another water body.
                        if(i!=0 && j!=0 && key[at+i]==0 && key[at+j]==0)continue;
                        dist[other]=-dist[other];
                        todo.Enqueue(other);
                    }
                }
                if(span>=3 && ++mouths>=2)return true;
            }
            return false;
        }
        bool hasSea=false;
        foreach(var seed in wet)
        {
            int root=Index(seed.X,seed.Y);
            if(dist[root]!=0)continue;
            body.Clear();
            int first=Flood(root,true);
            float deepest=0,depthSum=0;
            int outlet=0,low=int.MaxValue,high=int.MinValue,edges=0,quays=0;
            float best=float.NegativeInfinity;
            foreach(int k in body)
            {
                var c=wet[key[k]-1];
                deepest=Math.Max(deepest,c.Depth);
                depthSum+=c.Depth;
                low=Math.Min(low,c.Level); high=Math.Max(high,c.Level);
                if(c.Edge)edges++;
                if(c.Quay)quays++;
                float score=(c.Edge?20:0)+c.Depth-c.Level*40;
                if(score>best){outlet=k;best=score;}
            }
            // Avoid converting open coasts to a circulating river simply because
            // their shoreline is long. Small enclosed basins remain still.
            bool open=deepest>=Rules.OpenDepth && (edges>0 && depthSum>body.Count*Rules.OpenDepth*.36f ||
                body.Count>size*size*.22f);
            // An exposed harbour has more open border than two sides of
            // an equal-area square. Its quays alone do not make it a river.
            float breadth=MathF.Sqrt(body.Count);
            bool tidal=open && Urban && Rules.UrbanRivers && edges>=6 && edges<2*breadth &&
                quays>=breadth*1.5f && SeveralMouths();
            if(open && !tidal) {hasSea=true;continue;}
            foreach(int k in body)dist[k]=0;
            int second=Flood(first,false);
            int diameter=dist[second]-1;
            bool running=tidal || body.Count>=8 && (diameter*diameter>body.Count*4.8f || high>low ||
                body.Count>=21 && edges>0 && diameter>Math.Max(8,deepest*5));
            // A shallow, closed pond has no through channel. Keep rivers,
            // hard quays and water at the map edge on the normal coast rules.
            // The simulation does not depend on the selected rendering tier.
            if(floor!=null && !running && edges==0 && low==high && quays==0 &&
                body.Count<=Rules.PondMaxCells && deepest<=Rules.PondMaxDepth)
            {
                foreach(int k in body)
                {
                    var p=wet[key[k]-1];
                    floor.MarkPond(p.X,p.Y,Rules.PondSpeed);
                }
            }
            if(!render) continue;
            if(running)
            {
                if(edges==0 && low==high) outlet=second;
                foreach(int k in body)dist[k]=0;
                Flood(outlet,false);
            }

            foreach(int k in body)
            {
                Vector2 dir=Vector2.Zero;
                if(running)
                {
                    for(int i=0;i<4;i++)
                    {
                        int n=k+directions[i];
                        if(key[n]==0)continue;
                        dir+=unit[i]*(dist[k]-dist[n]);
                    }
                    if(dir.LengthSquared()>0) dir=Vector2.Normalize(dir);
                }
                samples[k]=new(dir,wet[key[k]-1].Depth,1);
            }
            // Filter flow only through wet neighbours. Propagate the local thalweg
            // towards each bank to avoid a stripe of 'creek' on both sides of a river.
            for(int pass=0;running && pass<4;pass++)
            {
                foreach(int k in body)
                {
                    var center=samples[k];
                    var sum=center*2;
                    float width=center.Z;
                    foreach(int step in directions)
                    {
                        var other=samples[k+step];
                        sum+=other;
                        width=Math.Max(width,other.Z);
                    }
                    scratch[k]=new(sum.X/sum.W,sum.Y/sum.W,width,1);
                }
                foreach(int k in body)samples[k]=scratch[k];
            }
            foreach(int k in body)
            {
                var s=samples[k];
                float brook=running ? 1-ForestDrainage.Ease((s.Z-Rules.StreamRadius+.45f)*.67f) : 0;
                // In cities the low end of the river range controls sky exposure.
                // Use the local cross section, so the same river can widen into a basin.
                float reach=Urban ? ForestDrainage.Ease((s.Z-3.5f)/6.5f) : 0;
                float kind=running ? .44f+brook*(Urban?.15f:.56f)-.16f*reach : 0;
                float speed=float.Lerp(Rules.RiverSpeed,Rules.CreekSpeed,brook)*(Urban?.55f:.85f);
                samples[k]=new(s.X*speed,s.Y*speed,kind,1);
            }
        }

        if(!render)return;
        bool Sea(int k)=>key[k]!=0 && samples[k].W==0;
        Vector4 Corner(int k,Vector4 fallback)
        {
            // Dry cells between a pond and the sea can touch both. Share the
            // same wet neighbours at each corner instead of inheriting a cell ID.
            if(hasSea && (Sea(k)||Sea(k-1)||Sea(k-stride)||Sea(k-stride-1)))return default;
            var sum=samples[k]+samples[k-1]+samples[k-stride]+samples[k-1-stride];
            if(sum.W>0)return sum/sum.W;
            if(!hasSea)return fallback;
            // Wholly dry corner: extend the closest ring of wet samples once,
            // in world order, so either bank can evaluate the very same endpoint.
            int x=k%stride,y=k/stride;
            for(int j=Math.Max(1,y-2);j<=Math.Min(size,y+1);j++)
            for(int i=Math.Max(1,x-2);i<=Math.Min(size,x+1);i++)
            {
                int p=j*stride+i;
                if(Sea(p))return default;
                sum+=samples[p];
            }
            return sum.W>0 ? sum/sum.W : default;
        }
        foreach(var (x,y,_) in draw)
        {
            int k=Index(x,y);
            var self=samples[k];
            if(self.W==0 && key[k]!=0)continue; // retain original sea depth and geology
            if(self.W==0 && !hasSea)
            {
                for(int j=-1;j<=1;j++) for(int i=-1;i<=1;i++)self+=samples[k+i+j*stride];
                // A few clipped corners contain water pixels but no wet centre
                // within one cell. If all basins are fresh, keep these still, too.
                if(self.W==0)
                {
                    self=new(0,0,0,1);
                }
                else self/=self.W;
            }
            var reach=new Reach(Corner(k,self),Corner(k+1,self),Corner(k+stride,self),Corner(k+stride+1,self));
            if(reach.Active)Put(x,y,reach);
        }
    }
}
#endif
