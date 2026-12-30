#if NEX_BETA
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Numerics;
using Nex.Core;
using Nex.Engine;
using static System.MathF;
namespace Nex.App;
public sealed partial class Ra2Game
{
    private readonly Dictionary<(int Site,int X,int Y),LavaChunk> _lavaChunks=new();
    private float _pitLightUntil;
    private void BindOverlays()
    {
        _waveModes=WaveTrain.Load(File.ReadAllLines(VPath("eruption-pulses.ini")),out _waveIndex);
        BindClimate();
        _wetPerFour=3;_impactBase=.29f;_impactScale=.022f;_depthSmall=.20f;_depthLarge=.39f;
        string path=VPath("eruption.ini");
        if(File.Exists(path))foreach(string line in File.ReadAllLines(path))
        {
            var parts=line.Split('=');
            if(parts.Length!=2)continue;
            var key=parts[0].Trim().Split('.',2);
            if(key.Length==2 && Enum.TryParse<OverlayTrigger>(key[0],true,out var trigger))
            {
                var args=parts[1].Split(',',StringSplitOptions.TrimEntries);
                if(args.Length==3 && float.TryParse(args[1],System.Globalization.CultureInfo.InvariantCulture,out var radius)
                    && float.TryParse(args[2],System.Globalization.CultureInfo.InvariantCulture,out var life)
                    && radius is >=.1f and <=10 && life is >0 and <=180)
                    _world.OverlayRules[(trigger,key[1])]=new(args[0].ToUpperInvariant(),radius,life);
                continue;
            }
            if(float.TryParse(parts[1],System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,out float value)&&float.IsFinite(value))
            {
                switch(key[0])
                {
                    case "ImpactRadiusBase":_impactBase=Math.Clamp(value,.10f,.60f);continue;
                    case "ImpactRadiusScale":_impactScale=Math.Clamp(value,.005f,.045f);continue;
                    case "ImpactDepthSmall":_depthSmall=Math.Clamp(value,.10f,.48f);continue;
                    case "ImpactDepthLarge":_depthLarge=Math.Clamp(value,.10f,.48f);continue;
                }
            }
            if(!int.TryParse(parts[1],out int n))continue;
            if(key[0]=="WetImpactsPerFour"){_wetPerFour=Math.Clamp(n,0,4);continue;}
            foreach(var v in _world.Volcanoes.Values)
            {
                if(parts[0].Trim()=="FrontCount")v.FrontCount=Math.Clamp(n,1,24);
                if(parts[0].Trim()=="TilesPerFront")v.TilesPerFront=Math.Clamp(n,1,256);
            }
        }
        // Prime the shared sheets during map load, before the warning frame.
        _bombSheet??=Texture.FromGround(576,2592,File.ReadAllBytes(VPath("bombs.raw")));
        _spallSheet??=Texture.FromGround(384,192,File.ReadAllBytes(VPath("spalls.raw")));
        foreach(string cue in new[]{"siren","tremor","boil","churn","burst","current","whiz","impact","snap","steam","sizzle"})
            if(File.Exists(VPath(cue+".s16")))VolcanicClip(cue);
        LavaChunk.PreparePaint();
        PrepareAsh();
        PrepareBeatSounds();
        _world.OverlayChanged+=RegisterTile;
        _world.LavaDamage+=OnBuildingHeat;
        _world.UnitBurned+=(u,hp)=>{_burns++;_lavaDamage+=hp;};
    }
    private float LavaElevation(int site,float x,float y)
    {
        float h=GroundLevel(x,y)*15;
        if(site<0)return h;
        var v=_world.Volcanoes[site];
        float u=128+(x-v.X-y+v.Y)*30/8.125f,w=128+(x-v.X+y-v.Y)*30/8.125f;
        if(u<0||w<0||u>=255||w>=255)return h;
        int i=(int)u,j=(int)w;
        var dem=_ranges[site]!.Heights;
        float Sample(int a,int b)=>BitConverter.ToUInt16(dem,2*(a+b*256))*.8660254f/64;
        return h+float.Lerp(float.Lerp(Sample(i,j),Sample(i+1,j),u-i),
            float.Lerp(Sample(i,j+1),Sample(i+1,j+1),u-i),w-j);
    }
    // Project each actual pioneer step onto the mountain. These coordinates
    // only orient the moving crust inside the live overlay contact mask.
    private void TraceMelt(int site,System.Numerics.Vector2 from,System.Numerics.Vector2 to,
        float phase,float radius,float height,Runoff? run)
    {
        float foot=SmoothPlume((70-height)/70),aspect=.92f-.42f*foot;
        float x=(from.X-from.Y)*30,y=(from.X+from.Y)*15-LavaElevation(site,from.X,from.Y);
        float dx=(to.X-to.Y)*30-x,dy=((to.X+to.Y)*15-LavaElevation(site,to.X,to.Y)-y)/aspect;
        float len=dx*dx+dy*dy;
        if(len<.00001f)return;
        float stride=(from-to).Length(),r=radius*42.4264f,reach=r*1.56f;
        for(int j=(int)Floor((y+Min(0,dy)*aspect-reach)/128);j<=(int)Floor((y+Max(0,dy)*aspect+reach)/128);j++)
        for(int i=(int)Floor((x+Min(0,dx)-reach)/128);i<=(int)Floor((x+Max(0,dx)+reach)/128);i++)
        {
            if(!_lavaChunks.TryGetValue((site,i,j),out var chunk))continue;
            chunk.Trace(x-128*i,y-128*j,dx,dy,len,aspect,r,phase,stride,foot,run);
        }
    }
    // The projection of a tile is fixed for the lifetime of this map. A change
    // from melt to rock only invalidates the blocks already touched by that tile.
    private readonly Dictionary<OverlayTile,List<LavaChunk>> _registeredLava=new();
    private void RegisterTile(OverlayTile tile)
    {
        _map!.SetRuntimeOverlay(tile.X,tile.Y,tile.Name,tile);
        if(tile.Name is not ("LAVA" or "BASALT" or "SCORIA"))return;
        if(_registeredLava.TryGetValue(tile,out var blocks))
        {
            foreach(var c in blocks)c.Dirty=true;
            return;
        }
        // Prefer the originating entity. Unowned movement and skill overlays
        // still use the closest relief, including plain ground outside a range.
        int site=-1;float best=31*31;
        for(int q=0;q<tile.Source.Length;q++)
            if(tile.Depth[q]!=0 && _world.Volcanoes.ContainsKey(tile.Source[q])){site=tile.Source[q];break;}
        if(site<0)foreach(var v in _world.Volcanoes.Values)
        {
            float d=SquareE(tile.X-v.X)+SquareE(tile.Y-v.Y);
            if(d<best){site=v.Id;best=d;}
        }
        _registeredLava[tile]=blocks=new(4);
        float Elevation(float x,float y)=>LavaElevation(site,x,y);
        for(int q=0;q<64;q++)
        {
            float x=tile.X+((q&7)+.5f)/8,y=tile.Y+((q>>3)+.5f)/8;
            float elevation=Elevation(x,y);
            float px=(x-y)*30,py=(x+y)*15-elevation;
            float slope=SmoothPlume((elevation-GroundLevel(x,y)*15-3)/62);
            float dy=1.875f+(Elevation(x-.03125f,y-.03125f)-Elevation(x+.03125f,y+.03125f));
            float ry=Math.Clamp(Abs(dy)*1.9f+1.25f,4.6f,22f);
            for(int j=(int)Floor((py-ry-7)/128);j<=(int)Floor((py+ry+7)/128);j++)
            for(int i=(int)Floor((px-18)/128);i<=(int)Floor((px+18)/128);i++)
            {
                var key=(site,i,j);
                if(!_lavaChunks.TryGetValue(key,out var ch))_lavaChunks[key]=ch=new LavaChunk(i,j,site);
                ch.Dirty=true;
                if(ch.Tiles.Add(tile))blocks.Add(ch);
                ch.Points.Add(new(tile,q,px-i*128,py-j*128,ry,slope));
            }
        }
    }
    // Only the CPU material pass runs on workers. Finish it before submitting
    // textures in the original draw order. The world is stable during Draw.
    private readonly List<(int Site,LavaChunk Block,float Left,float Top)> _visibleLava=new(64);
    private readonly List<LavaChunk> _paintLava=new(64);
    private Task? _pendingPaint;
    private uint _visibleSites;
    private readonly LavaChunk.Raster?[] _rasterLanes=new LavaChunk.Raster?[Math.Clamp(Environment.ProcessorCount/2,1,8)];
    private int _nextBlock;
    private void PaintLane(int lane)
    {
        var raster=_rasterLanes[lane]??=new LavaChunk.Raster();
        int n;
        while((n=Interlocked.Increment(ref _nextBlock))<_paintLava.Count)
            _paintLava[n].Paint(this,raster);
    }
    // The camera has its final shake offset and simulation is complete.
    // Run only CPU material work in parallel with map drawing. Render-thread
    // uploads still happen before the very first visible patch of this frame.
    private void QueueLavaPaint()
    {
        _visibleSites=0;
        if(_lavaChunks.Count==0)return;
        _visibleLava.Clear();_paintLava.Clear();
        var (x,y)=TileToScreen(0,0);
        uint outside=0;
        foreach(var pair in _lavaChunks)
        {
            int site=pair.Key.Site;
            uint bit=1u<<(site+1);
            if((outside&bit)!=0)continue;
            var c=pair.Value;float z=Zoom,w=128*z;
            float l=x+(c.X*128+30)*z,t=y+(c.Y*128+15)*z;
            if(l+w<0||t+w<0||l>=Width||t>=Height)continue;
            if(site>=0 && (_visibleSites&bit)==0 && (!HasRanges || RangeGap(site)>0))
            {
                outside|=bit;
                continue;
            }
            _visibleSites|=bit;
            _visibleLava.Add((site,c,l,t));
            if(c.Due(_world.SurfaceClock))_paintLava.Add(c);
        }
        if(_paintLava.Count==0)return;
        if(_paintLava.Count>=4 && _rasterLanes.Length>1)_pendingPaint=Task.Run(PaintBlocks);
        else PaintBlocks();
    }
    private void PaintBlocks()
    {
        if(_paintLava.Count>_rasterLanes.Length)
            _paintLava.Sort(static (a,b)=>b.Work.CompareTo(a.Work));
        _nextBlock=-1;
        int lanes=Math.Min(_rasterLanes.Length,_paintLava.Count);
        if(lanes==1)PaintLane(0);
        else Parallel.For(0,lanes,PaintLane);
    }
    private void JoinLavaPaint()
    {
        if(_pendingPaint is not {} paint)return;
        _pendingPaint=null;
        paint.GetAwaiter().GetResult();
    }
    private void DrawGroundOverlays(int site=-1)
    {
        if((_visibleSites&(1u<<(site+1)))==0)return;
        JoinLavaPaint();
        if(_paintLava.Count!=0)
        {
            foreach(var c in _paintLava)c.Upload();
            _paintLava.Clear();
        }
        foreach(var (owner,block,left,top) in _visibleLava)
            if(owner==site)block.Draw(this,left,top,128*Zoom);
    }
    private void DrawMeltLight(float night)
    {
        var (x,y)=TileToScreen(0,0);
        foreach(var c in _lavaChunks.Values)
        {
            if(!c.Luminous || c.Dirty)continue;
            float left=x+(c.X*128+30)*Zoom,top=y+(c.Y*128+15)*Zoom,w=128*Zoom;
            if(left+w<0 || top+w<0 || left>=Width || top>=Height)continue;
            c.Glow(this,left,top,w,night);
        }
    }
    // Build an isometric relief once at impact, in the same coordinate system as
    // RegisterTile. Gameplay, heat and the contact footprint remain Overlay data.
    private readonly Dictionary<int,PitTerrain> _cuts=new();
    private sealed class PitTerrain
    {
        internal readonly record struct Hole(float X,float Y,float U,float V,float Radius,float Depth,float WetTo,int Id,bool Wet);
        internal readonly List<Hole> Holes=new();
        // Height in world-projected pixels before elevation. Every affected column
        // is projected once, across the entire union, including the near side.
        internal struct Sample
        {
            internal float Z,Floor,Plane,Depth,Lip,Weight,Grain,Shade,Face,Alpha,Until;
            internal bool Molten;
            internal void Accumulate(float r,float radius,float depth,float lip,float wet,float noise,float grain,float light,float side,float wetTo)
            {
                float a=SmoothPlume((1.39f-r+.08f*grain)/.40f);
                if(a<=.001f)return;
                float h=1-SmoothPlume((r-.46f)/.5f);
                float cut=depth*radius*h;
                // Inside either bowl, remove the dividing rim instead of stacking layers.
                Floor=Max(Floor,cut);
                Lip=Max(Lip,lip*radius*a);
                Depth=Max(Depth,h);
                Alpha=Max(Alpha,a);
                float w=a*(1+h*3.5f);
                Grain+=grain*w;Face+=side*w;Shade+=light*w;
                Weight+=w;
                if(wet>.001f && h>.12f)
                {
                    float plane=(-.30f*depth+.012f*noise)*radius-(1-wet)*radius*depth;
                    if(!Molten || plane>Plane)Plane=plane;
                    Until=Max(Until,wetTo);
                    Molten=true;
                }
                Z=-Floor+Lip*(1-Depth);
            }
        }
        private readonly Dictionary<(int,int),Sample[]> _heights=new();
        internal ref Sample Cell(int u,int v)
        {
            var key=(u>>5,v>>5);
            if(!_heights.TryGetValue(key,out var block))_heights[key]=block=new Sample[1024];
            return ref block[(u&31)*32+(v&31)];
        }
        internal Sample[]? Column(int u,int v)=>_heights.GetValueOrDefault((u>>5,v>>5));
    }
    private void Excavate(int site,float x,float y,float size,float depth,float speed,int seed,bool wet,float ttl)
    {
        float cx=(x-y)*30,cy=(x+y)*30-2*LavaElevation(site,x,y);
        float radius=1.23f*size*42.4264f;
        var hole=new PitTerrain.Hole(x,y,cx,cy,radius,depth,_world.SurfaceClock+ttl,seed,wet);
        if(!_cuts.TryGetValue(site,out var terrain))_cuts.Add(site,terrain=new PitTerrain());
        LavaChunk.Carve(this,site,terrain,hole,speed);
    }
    private sealed partial class LavaChunk
    {
        private readonly record struct Relief(byte Rock,byte Cover,byte PoolDepth,byte Ember,byte Grain,float DepthKey,float Until,float Crack);
        private Relief[]?[]? _basin;
        private bool PitAlive(int i,float t,float tail)
        {
            if(_basin?[i>>7] is not {} row)return false;
            float until=row[i&127].Until;
            return until>0 && until+tail>t;
        }
        internal static void Carve(Ra2Game g,int originSite,PitTerrain terrain,PitTerrain.Hole h,float speed)
        {
            float radius=h.Radius,lip=.058f+.18f*h.Depth+.043f*speed;
            int left=int.MaxValue,right=int.MinValue,top=int.MaxValue,bottom=int.MinValue;
            // A saddle is cut only between nearby basins. Keep the two deeper
            // floors and cut a rough, shallower throat, tapered toward the banks.
            void Cut(PitTerrain.Hole p,bool saddle,bool shared=false)
            {
                float dx=p.U-h.U,dy=p.V-h.V,len=dx*dx+dy*dy;
                float width=saddle?Min(radius,p.Radius)*g._waves.Neck:radius;
                int bound=(int)Ceiling(width*1.68f);
                float sx=1+.16f*(HashE(h.Id+49)-.5f),skew=.24f*(HashE(h.Id+71)-.5f);
                for(int u=(int)Min(h.U,p.U)-bound;u<=(int)Max(h.U,p.U)+bound;u++)
                for(int v=(int)Min(h.V,p.V)-bound;v<=(int)Max(h.V,p.V)+bound;v++)
                {
                    float rx=u-h.U,ry=v-h.V;
                    float f=saddle?(rx*dx+ry*dy)/len:0;
                    if(f<0||f>1)continue;
                    float xx=(rx-f*dx)/width,yy=(ry-f*dy)/width;
                    float r=Sqrt(SquareE(xx*sx+yy*skew)+yy*yy);
                    if(r>1.57f)continue;
                    float coarse=Noise(u,v,3),pebble=Noise(u,v,2),fine=Noise(u,v,1);
                    float grain=Grain[(u&255)+(v&255)*256];
                    r+=.19f*coarse+.11f*pebble+.036f*fine;
                    if(r>1.44f)continue;
                    float wet=h.Wet?1:0;
                    if(saddle)wet=shared?1:0;
                    float height=saddle?Min(h.Depth*h.Radius,p.Depth*p.Radius)*.61f/width:h.Depth;
                    float light=.29f*pebble+.34f*fine+.21f*grain+.09f*coarse;
                    ref var q=ref terrain.Cell(u,v);
                    q.Accumulate(r,width,height,saddle?.057f:lip,wet,coarse,grain,light,xx,
                        saddle?Min(h.WetTo,p.WetTo):h.WetTo);
                    left=Math.Min(left,u);right=Math.Max(right,u);top=Math.Min(top,v);bottom=Math.Max(bottom,v);
                }
            }
            Cut(h,false);
            foreach(var p in terrain.Holes)
            {
                float d=42.4264f*Sqrt(SquareE(p.X-h.X)+SquareE(p.Y-h.Y));
                if(d>(radius+p.Radius)*g._waves.Join || d<.18f*Max(radius,p.Radius))continue;
                if(Abs((p.V-h.V)-30*(p.X+p.Y-h.X-h.Y))>Min(radius,p.Radius)*.53f)continue;
                bool blocked=false;
                int steps=Math.Max(3,(int)Ceiling(d/3.5f));
                for(int k=1;k<steps;k++)
                {
                    float f=k/(float)steps;
                    int i=(int)float.Lerp(h.X,p.X,f),j=(int)float.Lerp(h.Y,p.Y,f);
                    if(!g._world.IsInside(i,j)||g._world.IsOccupied(i,j)||g._world.TerrainAt(i,j)==TerrainType.Water)
                    {blocked=true;break;}
                }
                if(blocked)continue;
                float life=Min(h.WetTo,p.WetTo)-g._world.SurfaceClock;
                bool shared=life>0 && h.Wet && p.Wet;
                Cut(p,true,shared);
                if(shared)
                {
                    float r=Min(radius,p.Radius)*g._waves.Neck*.66f/42.4264f;
                    for(int k=1;k<steps;k++)
                    {
                        float f=k/(float)steps;
                        g._world.GenerateOverlay(new("LAVA",r,life),float.Lerp(h.X,p.X,f),
                            float.Lerp(h.Y,p.Y,f),density:.85f,origin:originSite,impact:true);
                    }
                }
            }
            terrain.Holes.Add(h);
            // Include a projection guard for the highest possible lip and the
            // deepest possible floor. Never erase a neighboring crater at the border.
            int low=(top>>1)-48,high=(bottom>>1)+48;
            Span<Relief> line=stackalloc Relief[high-low+1];
            for(int u=left;u<=right;u++)
            {
                line.Clear();
                int last=int.MinValue;
                float previous=0;
                // A column is contiguous within each 32x32 block. Resolve its
                // address once, skipping empty spans without joining silhouettes.
                PitTerrain.Sample[]? column=null;
                for(int v=2*low-99;v<=2*high+99;v++)
                {
                    if(column==null || (v&31)==0)column=terrain.Column(u,v);
                    if(column==null){last=int.MinValue;previous=0;v|=31;continue;}
                    ref readonly var q=ref column[(u&31)*32+(v&31)];
                    if(q.Weight<=0){last=int.MinValue;previous=0;continue;}
                    float grit=q.Grain/q.Weight,fine=q.Shade/q.Weight;
                    float z=q.Z+q.Alpha*(2.47f*fine+.68f*grit+.56f*Noise(u,v,2));
                    float hot=q.Molten?Math.Clamp((q.Plane-z)*.31f,0,1):0;
                    float surface=q.Molten?Max(q.Plane,z):z;
                    float face=z-previous;previous=z;
                    int j=(int)Round(.5f*v-.8660254f*surface);
                    int first=last==int.MinValue?j:Math.Min(last+1,j);last=j;
                    if(j<low||first>high)continue;
                    float exposure=Math.Clamp(.45f-.28f*q.Face/q.Weight+.31f*face+fine,0,1);
                    float cliff=1-q.Depth;
                    float rock=18+exposure*(25+85*cliff)+22*grit+42*fine+12*Noise(u,v,3)+8*cliff;
                    var texel=new Relief((byte)Math.Clamp(rock,9,162),(byte)(255*q.Alpha),(byte)(255*hot),
                        (byte)(q.Molten?255*SmoothPlume(q.Depth*1.6f):0),
                        (byte)Math.Clamp(128+146*fine+77*grit,0,255),q.Depth,q.Until,
                        hot>0?Seam(u,j,0):0);
                    for(int k=Math.Max(first,low);k<=Math.Min(high,j);k++)line[k-low]=texel;
                }
                LavaChunk? c=null;
                for(int j=low;j<=high;j++)
                {
                    if(j==low || (j&127)==0)g._lavaChunks.TryGetValue((originSite,u>>7,j>>7),out c);
                    var s=line[j-low];
                    if(c==null){
                        if(s.Cover==0)continue;
                        g._lavaChunks[(originSite,u>>7,j>>7)]=c=new LavaChunk(u>>7,j>>7,originSite);
                    }
                    if(s.Cover==0 && c._basin?[j&127]==null)continue;
                    c._basin??=new Relief[128][];
                    var row=c._basin[j&127]??=new Relief[128];
                    if(row[u&127]==s)continue;
                    row[u&127]=s;c.Dirty=true;
                }
            }
        }
        private static uint CompositeRelief(uint floor,uint stain)
        {
            // Premultiplied source-over for one mixed fragment, then convert back
            // to straight alpha for the sprite pass. Leave underlying marks visible.
            if((stain>>24)==0)return floor;
            if((floor>>24)==0)return stain;
            float a=(stain>>24)/255f,b=(1-a)*(floor>>24)/255f;
            uint mix=MixRgba(floor,stain,a/(a+b));
            return (mix&0xffffffu)|((uint)Round(255*(a+b))<<24);
        }
        private static uint BasinColor(in Relief s,int u,int v,float t,float fade,float tail,out float power)
        {
            // Shallow edges cool first. Keep the original projection and its rock
            // colors through the last hot tick, the afterglow and the cold bed.
            float remaining=s.Until-t;
            float bank=1-s.DepthKey;
            float hot=s.Until>0?SmoothPlume((remaining-.82f*bank)/fade):0;
            float melt=hot*s.PoolDepth/255;
            float bounce=hot*s.Ember/255;
            float r=s.Rock*1.06f+103*bounce,g=s.Rock*.96f+20*bounce,b=s.Rock*.91f;
            power=.17f*bounce;
            if(melt>0)
            {
                // Slow folds drift across the horizontal part, never up the rim.
                var skin=Channel.Skin;
                int p=((u*3&255)+((v*6-(int)(t*13))&2047)*256)*4;
                int k=(((u*6+skin[p+3]/25)&255)+((v*11-(int)(t*21))&2047)*256)*4;
                float fold=(skin[p]*.60f+skin[k]*.26f+s.Grain*.14f)/255f;
                float glow=SmoothPlume((fold-.28f)*2.35f);
                float heat=hot*(.22f+.39f*glow+.18f*melt+.48f*skin[p+1]/255f+.18f*skin[k+1]/255f);
                uint color=Channel.Palette[(int)Math.Clamp(255*heat,0,244)];
                float blend=SmoothPlume(melt*2.1f)*hot;
                r=float.Lerp(r,color&255,blend);
                g=float.Lerp(g,(color>>8)&255,blend);
                b=float.Lerp(b,(color>>16)&255,blend);
                power=Max(power,blend*Min(1,heat*1.4f));
            }
            float opacity=s.Cover*float.Lerp(.51f+.23f*s.DepthKey,1,SmoothPlume(melt*2.35f));
            if(s.Until>0 && remaining>-tail)
            {
                float ember=(1-hot)*SmoothPlume(1+remaining/tail)*s.PoolDepth/255;
                float residual=ember*(.31f+.85f*s.Crack);
                r+=residual*148;g+=residual*29;b+=residual*4;
                power=Max(power,.32f*residual);
            }
            return (uint)((int)Min(255,r)|((int)g<<8)|((int)b<<16)|((int)opacity<<24));
        }
    }

    private sealed partial class LavaChunk(int x,int y,int site):IDisposable
    {
        internal readonly int X=x,Y=y;
        internal readonly record struct Sample(OverlayTile Tile,int Index,float X,float Y,float R,float Slope);
        internal readonly List<Sample> Points=new();
        internal readonly HashSet<OverlayTile> Tiles=new();
        internal bool Dirty=true;
        private Texture? _texture,_light,_poolLight;
        private byte[]? _emission,_poolEmission;
        private readonly float[] _spill=new float[64];
        private bool _glowing,_hotPool,_pendingUpload;
        internal bool Luminous=>_light!=null||_poolLight!=null;
        internal void Glow(Ra2Game g,float x,float y,float w,float night)
        {
            // Preserve highlights inside the basin even under the blast shadow.
            // A separate mask prevents the daylight compensation reaching a nearby stream.
            if(_poolLight!=null)g.Renderer.Draw(_poolLight,x,y,w,w,.42f+.58f*night);
            if(night<.02f)return;
            if(_light!=null)g.Renderer.Draw(_light,x,y,w,w,night);
            float step=w/8;
            for(int i=0;i<_spill.Length;i++)
            {
                float power=_spill[i]/256;
                if(power<.012f)continue;
                g.Renderer.FillGlow(x+((i&7)+.5f)*step,y+((i>>3)+.5f)*step,
                    step*2.06f,step*1.67f,1,.215f,.012f,.064f*power*night,12);
            }
        }
        private struct StreamPoint { public float Strength,Side,Phase,Foot,Light,Closest; public Runoff? Route; public bool Guided; }
        private StreamPoint[]? _stream;
        private bool _basinMaskChanged;
        internal void ReleaseStream()
        {
            if(_stream==null)return;
            _stream=null;Dirty=true;
        }
        internal void Trace(float x,float y,float dx,float dy,float len,float aspect,float radius,
            float phase,float stride,float foot,Runoff? run)
        {
            float reach=radius*1.56f;
            float speed=(run?.Field.Rules??VolcanoTuning.Default.Flow).PioneerSpeed;
            int left=Math.Max(0,(int)(x+Min(0,dx)-reach)),right=Math.Min(127,(int)(x+Max(0,dx)+reach));
            int top=Math.Max(0,(int)(y+(Min(0,dy)-reach)*aspect)),bottom=Math.Min(127,(int)(y+(Max(0,dy)+reach)*aspect));
            if(left>right || top>bottom)return;
            _stream??=new StreamPoint[128*128];
            for(int j=top;j<=bottom;j++)
            for(int i=left;i<=right;i++)
            {
                float a=i-x,b=(j-y)/aspect;
                float s=Math.Clamp((a*dx+b*dy)/len,0,1);
                float ox=a-s*dx,oy=b-s*dy;
                float d2=(ox*ox+oy*oy)/(radius*radius);
                if(d2>2.4f)continue;
                ref var sample=ref _stream[j*128+i];
                // A later stream can mask an old cold crater before the tile
                // heats up. Recompose that overlap at the normal draw cadence.
                if(sample.Strength==0 && _basin?[j] is {} row && row[i].Cover>0)
                    _basinMaskChanged=true;
                // Blend the projected tangent and distance across neighboring steps,
                // so changes of slope and paired pioneers cannot cut the crust into bands.
                float wt=stride*Exp(-d2*8.5f);
                if(2.41f-d2>sample.Closest || run!=null && sample.Route!=null && run.FeedTime>sample.Route.FeedTime && 2.41f-d2>=sample.Closest-.001f)
                {
                    sample.Route=run;
                    sample.Guided=run?.Field.Guided==true;
                    sample.Closest=2.41f-d2;
                }
                sample.Strength+=wt;
                float blend=wt/sample.Strength;
                float side=(ox*dy-oy*dx)/(radius*Sqrt(len));
                sample.Side=float.Lerp(sample.Side,side,blend);
                sample.Phase=float.Lerp(sample.Phase,phase-stride*(1-s)/speed,blend);
                sample.Foot=float.Lerp(sample.Foot,foot,blend);
                sample.Light=float.Lerp(sample.Light,Math.Clamp(-oy*.035f,-.12f,.12f),blend);
            }
        }
        // Periodic value noise keeps bank relief continuous across chunk borders.
        private static readonly float[] Grain=BuildGrain();
        private static float[] BuildGrain()
        {
            var random=new Random(19515);
            var data=new float[256*256];
            for(int i=0;i<data.Length;i++)data[i]=random.NextSingle()-.5f;
            return data;
        }
        // The five noise grids have power-of-two periods (2..32). Their
        // interpolation weights are a subset of the same 32 exact float values.
        private static readonly float[] Weights=BuildWeights();
        private static float[] BuildWeights()
        {
            var data=new float[32];
            for(int i=0;i<data.Length;i++)data[i]=SmoothPlume(i/32f);
            return data;
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static float Noise(int x,int y,int shift)
        {
            int m=(1<<shift)-1;
            float u=Weights[(x&m)<<(5-shift)],v=Weights[(y&m)<<(5-shift)];
            int a=(x>>shift)&255,b=(a+1)&255,c=((y>>shift)&255)*256,d=(c+256)&65535;
            return float.Lerp(float.Lerp(Grain[c+a],Grain[c+b],u),float.Lerp(Grain[d+a],Grain[d+b],u),v);
        }
        private float _last=-100;
        private readonly byte[] _rgba=new byte[128*128*4];
        internal sealed class Raster
        {
            internal readonly float[] Level=new float[16384],Until=new float[16384],Slope=new float[16384],
                Ash=new float[16384],Rim=new float[16384],Mass=new float[16384],Run=new float[16384],Cross=new float[16384];
            internal readonly bool[] Pool=new bool[16384];
            internal readonly List<Lip> Tips=new(8);
        }
        // Keep the afterglow entirely visual. No extra Overlay, damage or path cost.
        private struct VeinHeat { public float Until; public float Width; }
        private VeinHeat[]? _cooling;
        private float _nextCold;
        private static float Seam(int x,int y,float slope)
        {
            // Stable world coordinates, so a cold crack doesn't travel with the magma.
            float a=Noise(x,y,4),b=Noise(x+89,y-72,3),c=Noise(x,y,2),d=Noise(x,y,1);
            float u=x*.061f+.61f*b+.19f*c+.065f*d;
            float v=y*.093f+.55f*a+.17f*c+.09f*d;
            int ix=(int)Floor(u),iy=(int)Floor(v);
            float first=9,second=9;
            for(int j=iy-1;j<=iy+1;j++)for(int i=ix-1;i<=ix+1;i++)
            {
                int n=(i&255)+(j&255)*256;
                float r=SquareE(u-i-.5f-Grain[n]*.88f)+SquareE(v-j-.5f-Grain[(n+3169)&65535]*.88f);
                if(r<first){second=first;first=r;}else second=Min(second,r);
            }
            float delta=Sqrt(second)-Sqrt(first);
            float spine=SmoothPlume(1-delta*9.8f),halo=SmoothPlume(1-delta*2.76f);
            float thin=SmoothPlume(1-Abs(.43f*a+.72f*b+c+d*.36f)*15f);
            float fracture=SmoothPlume(.47f+a*1.34f+b*.86f+.6f*d+.26f*c);
            return (.65f*spine+.24f*halo+.29f*thin)*(.084f+.916f*fracture);
        }
        internal readonly record struct Lip(float X,float Y,float Z,float VX,float VY,float Reach,float Divisor,float Travel);
        private static void SelectTips(Ra2Game g,List<Lip> tips,int left,int top)
        {
            // Preserve the order of the actual bodies when hot fronts overlap.
            // Cull with the same projected bounds as the per-pixel test.
            foreach(var body in g._active!.Fronts)
            {
                var p=body.Position;
                float radius=body.Radius;
                if(!body.Started || radius<9 || p.Z>45)continue;
                float reach=radius*1.6f,py=.5f*p.Y,pz=.8660254f*p.Z;
                if(left-p.X>reach || left+127-p.X< -reach ||
                    (top-py+pz)*2>reach || (top+127-py+pz)*2< -reach)continue;
                float vx=body.Velocity.X,vy=body.Velocity.Y;
                float speed=Sqrt(SquareE(vx)+SquareE(vy));
                if(speed>=.01f)tips.Add(new(p.X,py,pz,vx,vy,reach,radius*speed,body.Travel));
            }
        }
        private static uint FlowLip(ReadOnlySpan<Lip> tips,uint color,int u,int v,float grain,float rough)
        {
            foreach(ref readonly var body in tips)
            {
                float dx=u-body.X,dy=(v-body.Y+body.Z)*2;
                if(Abs(dx)>body.Reach||Abs(dy)>body.Reach)continue;
                float ahead=(body.VX*dx+body.VY*dy)/body.Divisor;
                if(ahead<=-.16f)continue;
                float side=(body.VX*dy-body.VY*dx)/body.Divisor;
                float r=Sqrt(ahead*ahead+side*side);
                float roll=body.Travel*3.15f+side*4.3f+rough;
                float edge=r-.76f+.118f*Sin(roll)+.09f*rough+.08f*grain;
                float arc=SmoothPlume((ahead+.16f)*1.9f);
                float baseMask=SmoothPlume(1-Abs(edge-.035f)*3.95f)*arc;
                float seam=SmoothPlume(1-Abs(edge+.15f)*11)*arc;
                float flecks=SmoothPlume(.64f+rough*.9f+grain*.51f+.3f*Cos(roll*2));
                float overturn=SmoothPlume(1-Abs(edge+.36f-.088f*Sin(roll))*5.2f);
                float cover=Max(baseMask,.86f*overturn*arc*flecks);
                uint plate=Channel.Palette[(int)(255*(.045f+.235f*flecks))]|(color&0xff000000u);
                if(cover>0)color=MixRgba(color,plate,cover);
                if(seam>0)color=MixRgba(color,0xff46caffu,seam*(.52f+.34f*flecks));
            }
            return color;
        }
        private readonly record struct CellState(byte Depth,bool Pool,bool Impact,float Until,float Cross,float Time);
        // Noise and the substrate only change when coverage is rebuilt. Keep
        // them beside the short-lived samples, never on settled ground.
        private readonly record struct Substrate(float Noise4,float Grit,float Broad,float Chips,float Opacity,uint Ash);
        private static Substrate BedAt(int u,int v,int zone,float rim)
        {
            float noise=Noise(u,v,4),grit=Noise(u,v,2),grain=Grain[(u&255)+256*(v&255)];
            float broad=Noise(u,v,5),chips=Noise(u,v,3);
            float mix=SmoothPlume(rim+.49f*noise+.26f*chips+.22f*grit+.09f*grain-.13f);
            float ash=(zone==2?96:zone==0?84:63)+39*grit+32*grain+19*noise;
            int ar=(int)Math.Clamp(ash+(zone==0?32:zone==2?3:10),0,255);
            int ag=(int)Math.Clamp(ash+(zone==0?9:0),0,255);
            int ab=(int)Math.Clamp(ash+(zone==2?1:zone==0?-10:-6),0,255);
            return new(noise,grit,broad,chips,mix*(.16f+.06f*broad+.06f*grit),(uint)(ar|ag<<8|ab<<16));
        }
        private readonly record struct Live(int Pixel,bool Pool,float Until,float Level,float Slope,float Ash,
            float Rim,float Mass,float Run,float Cross,Substrate Ground);
        private readonly List<Live> _live=new();
        private CellState[] _samples=[];
        internal int Work=>_live.Count+Points.Count;
        internal bool Due(float clock)=>Dirty||clock-_last>=(_basin==null?.036f:.031f) && (_live.Count>0||Tiles.Any(a=>a.Name=="LAVA"));
        private bool Changed()
        {
            // Even if a tile is already molten, a new front or a moving tread
            // can change its coverage without a tile registration event.
            bool changed=Dirty||_basinMaskChanged;
            _basinMaskChanged=false;
            if(Points.Count>_samples.Length)
            {
                _samples=new CellState[Math.Max(Points.Count,_samples.Length*2)];
                changed=true;
            }
            int cursor=0;
            foreach(var p in Points)
            {
                int i=p.Index;var tile=p.Tile;
                var value=new CellState(tile.Depth[i],tile.Pool[i],tile.Impact[i],tile.Until[i],tile.Cross[i],tile.Time[i]);
                if(value!=_samples[cursor]){_samples[cursor]=value;changed=true;}
                cursor++;
            }
            return changed;
        }
        // The first visible contact should not also compile the large raster kernel.
        internal static void PreparePaint()
        {
            if(System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeCompiled &&
                typeof(LavaChunk).GetMethod(nameof(Paint),System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance) is {} method)
                System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(method.MethodHandle);
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        internal void Paint(Ra2Game g,Raster grid)
        {
            float t=g._world.SurfaceClock;
            var Pool=grid.Pool;var Levels=grid.Level;var Heat=grid.Until;
            var Slope=grid.Slope;var Ash=grid.Ash;var Rim=grid.Rim;var Mass=grid.Mass;var Cross=grid.Cross;var Run=grid.Run;
            bool rebuild=Changed();
            Dirty=false;_last=t;
            _pendingUpload=rebuild || _live.Count!=0;
            if(!_pendingUpload)return;
            if(rebuild)
            {
                _live.Clear();
                Array.Clear(Pool);Array.Clear(Slope);Array.Clear(Ash);Array.Clear(Rim);Array.Clear(Levels);Array.Clear(Heat);Array.Clear(Mass);Array.Clear(Cross);Array.Clear(Run);
                Span<float> dx2=stackalloc float[128];
                foreach(var s in Points)
                {
                    float depth=s.Tile.Depth[s.Index]/255f;
                    // The impact overlay handles contact. The projected relief owns the entire visual lifetime.
                    if(depth==0 || s.Tile.Impact[s.Index])continue;
                    float heat=s.Tile.Until[s.Index];
                    // Only the visual edge feathers onto adjoining terrain. Thermal
                    // contacts, foundation masks and the tile budget stay unchanged.
                    float rx=10+7*depth,ry=s.R+3+3.5f*depth;
                    bool scoria=s.Tile.Name=="SCORIA";
                    int a=Math.Max(0,(int)(s.X-rx)),b=Math.Min(127,(int)Floor(s.X+rx));
                    for(int i=a;i<=b;i++)dx2[i]=SquareE((i-s.X)/rx);
                    for(int j=Math.Max(0,(int)(s.Y-ry));j<=Math.Min(127,s.Y+ry);j++)
                    {
                        float h=1-SquareE((j-s.Y)/ry);
                        if(h<=0)continue;
                        int i=a;
                        if(Vector.IsHardwareAccelerated && !scoria)
                        {
                            var row=new Vector<float>(h);
                            for(;i<=b+1-Vector<float>.Count;i+=Vector<float>.Count)
                            {
                                int at=j*128+i;
                                var feather=row-new Vector<float>(dx2.Slice(i,Vector<float>.Count));
                                Vector.Max(new Vector<float>(Rim,at),feather).CopyTo(Rim,at);
                            }
                        }
                        for(;i<=b;i++)
                        {
                            int idx=j*128+i;
                            float feather=h-dx2[i];
                            if(feather>Rim[idx])Rim[idx]=feather;
                            if(scoria && feather>Ash[idx])Ash[idx]=feather;
                        }
                    }
                    a=Math.Max(0,(int)s.X-6);b=Math.Min(127,(int)Floor(s.X+6));
                    for(int i=a;i<=b;i++)dx2[i]=SquareE((i-s.X)/6.1f);
                    float cross=s.Tile.Cross[s.Index],time=s.Tile.Time[s.Index];
                    for(int j=Math.Max(0,(int)(s.Y-s.R));j<=Math.Min(127,s.Y+s.R);j++)
                    {
                        float side=1-SquareE((j-s.Y)/s.R);
                        for(int i=a;i<=b;i++)
                        {
                            float level=(side-dx2[i])*depth;
                            int idx=j*128+i;
                            if(level<=0)continue;
                            float wt=level*level;
                            Levels[idx]+=depth*wt;Mass[idx]+=wt;Slope[idx]+=s.Slope*wt;
                            Cross[idx]+=cross*wt;
                            Run[idx]+=time*wt;
                            if(heat>Heat[idx]){Heat[idx]=heat;Pool[idx]=s.Tile.Pool[s.Index];}
                        }
                    }
                }
            }

            var dst=MemoryMarshal.Cast<byte,uint>(_rgba.AsSpan());
            var radiance=MemoryMarshal.Cast<byte,uint>((_emission??=new byte[128*128*4]).AsSpan());
            radiance.Clear();Array.Clear(_spill);
            bool glowing=false,hotPool=false;
            Span<uint> pitLight=default;
            int ox=0,oy=0;
            bool flowing=site>=0 && g._eventSite==site;
            Dictionary<(int,int),uint[]>? slopes=null;
            if(site>=12)
            {
                var source=g._world.Volcanoes[site];
                g._coldSlopes.TryGetValue(site,out slopes);
                ox=(source.X-source.Y)*30;
                oy=(source.X+source.Y)*15-(int)(15*g.GroundLevel(source.X,source.Y));
            }

            grid.Tips.Clear();
            if(flowing)SelectTips(g,grid.Tips,X*128-ox,Y*128-oy);
            var tips=CollectionsMarshal.AsSpan(grid.Tips);
            int zone=site<0?1:RangeZone(site);
            float elapsed=flowing?g._age-g.FlowStart:t;
            float slow=Math.Clamp((elapsed-8.1f)/6.3f,0,1);
            float drift=Min(8.1f,elapsed)+6.3f*(slow-slow*slow*.5f);
            // Cold pixels stay in _rgba. Replay only the still-hot samples
            // and draw each expiring sample once at its final temperature.
            float glow=g._waves.Glow;
            float slowCooling=SmoothPlume((elapsed-8.1f)/6.3f);
            int count=rebuild?dst.Length:_live.Count,kept=0;
            for(int cursor=0;cursor<count;cursor++)
            {
                Live sample;
                if(rebuild)
                {
                    int id=cursor;
                    if(Rim[id]<=0 && Mass[id]<=0 && (_basin==null || _basin[id>>7] is not {} pits || pits[id&127].Cover<=0))
                    {
                        dst[id]=0;
                        continue;
                    }
                    if(Heat[id]>t && glow>0 && site>=12 && !Pool[id] && Mass[id]>.013f && Levels[id]>.36f*Mass[id])
                    {
                        _cooling??=new VeinHeat[128*128];
                        ref var c=ref _cooling[id];
                        if(c.Until<=0)
                            c.Width=Seam((id&127)+X*128,(id>>7)+Y*128,Slope[id]/Mass[id]);
                        c.Until=Heat[id];
                        _nextCold=Max(_nextCold,c.Until+glow);
                    }
                    var ground=Mass[id]>0 || Rim[id]>0?BedAt((id&127)+X*128,(id>>7)+Y*128,zone,Rim[id]):default;
                    sample=new(id,Pool[id],Heat[id],Levels[id],Slope[id],Ash[id],Rim[id],Mass[id],Run[id],Cross[id],ground);
                }
                else sample=_live[cursor];
                int i=sample.Pixel;
                if(sample.Until>t || PitAlive(i,t,g._waves.PitTail) ||
                    _cooling!=null && _cooling[i].Until+glow>t && _cooling[i].Width>0)
                {
                    if(rebuild)_live.Add(sample);
                    else
                    {
                        if(kept!=cursor)_live[kept]=sample;
                        kept++;
                    }
                }
                float remaining=Max(0,sample.Until-t);
                bool pool=remaining>0 && sample.Pool;
                float m=sample.Mass;
                int u=(i&127)+X*128,v=(i>>7)+Y*128;
                uint basin=0;
                if(_basin!=null && _basin[i>>7] is {} row && row[i&127].Cover>0)
                {
                    basin=BasinColor(row[i&127],u,v,t,g._waves.PitFade,g._waves.PitTail,out float flux);
                    if(flux>.005f)
                    {
                        if(!hotPool)
                        {
                            pitLight=MemoryMarshal.Cast<byte,uint>((_poolEmission??=new byte[128*128*4]).AsSpan());
                            pitLight.Clear();hotPool=true;
                        }
                        _spill[(i&127)/16+(i>>11)*8]+=flux;
                        uint rgb=basin&0xffffffu;
                        pitLight[i]=(rgb-((rgb&0xfcfcfcu)>>2))|((uint)(flux*250)<<24);
                    }
                }
                if(m<=0&&sample.Rim<=0){dst[i]=basin;continue;}

                var (noise,grit,broad,chips,opacity,stain)=sample.Ground;
                float grain=Grain[(u&255)+256*(v&255)];
                int ar=(int)(stain&255),ag=(int)(stain>>8&255),ab=(int)(stain>>16);
                // Let grass, sand, snow and the mountain's own moving light show
                // through the soot. A shallow deposit stains rather than paving.
                if(m<=0){dst[i]=CompositeRelief(basin,stain|(uint)(opacity*255)<<24);continue;}
                float d=sample.Level/m,heat=remaining;
                float freeze=1-SmoothPlume((heat-.13f)/(pool?1.15f:2.35f));
                uint lava=0;
                if(freeze<1)
                {
                    // Select the authored slope or the actual moving tributary
                    // before constructing a fallback ground sample.
                    bool tracked=flowing && !pool,onSlope=false;
                    float eta=sample.Run/m,transport=drift;
                    float chill=pool?1-SmoothPlume(heat/2.55f):SmoothPlume((5.75f-heat)/6.3f);
                    Channel.Pixel q=default;
                    if(tracked)
                    {
                        foreach(var channel in g._channels)
                        {
                            if(!channel.SamplePixel(u-ox,v-oy,out var point))continue;
                            if(onSlope && q.Edge<=point.Edge)continue;
                            q=point;eta=q.Arrival;onSlope=true;
                            transport=channel.Transport;
                            q.Opacity*=SmoothPlume(m*39);
                        }
                    }
                    if(!onSlope && !pool && _stream!=null && _stream[i].Strength>0)
                    {
                        ref readonly var p=ref _stream[i];
                        float a32=broad,c8=chips,g2=Noise(u,v,1);
                        float side=p.Side+.26f*a32+.16f*noise;
                        float rim=Max(Abs(side),.82f*Sqrt(Max(0,1-d)))+.29f*noise+.2f*c8+.17f*grit+.11f*g2+.11f*grain;
                        eta=p.Phase;
                        q.Arrival=eta;
                        q.U=64+side*(19+6*p.Foot)+4.1f*a32+2.2f*c8+.95f*g2;
                        q.V=eta*102+5*noise+2*c8+.54f*g2+.25f*grain;
                        q.Edge=rim;
                        q.Relief=Math.Clamp(.40f+.33f*a32+.32f*noise+.35f*c8+.32f*grit+.38f*g2+.44f*grain+p.Light,0,1);
                        q.Base=.09f+.57f*SmoothPlume((rim-.24f)/.84f)+.185f*p.Foot-.08f*a32+.1f*grit+.11f*g2+.06f*grain;
                        q.Opacity=SmoothPlume((1.24f-rim)*7)*SmoothPlume(m*39);
                        if(tracked && p.Route!=null)transport=p.Route.Phase;
                        if(p.Guided && p.Route is {} route && route.SampleGround(u-ox,v-oy,out var original)
                            && original.Edge<1.1f && Abs(original.Arrival-p.Phase)<2.7f)
                        {
                            q=original;
                            // Keep V2 folds and cracks in the actual section's local
                            // travel coordinates, even when a branch is shortened.
                            if(tracked)q.V+=102*(p.Phase-original.Arrival);
                            q.Opacity*=SmoothPlume(m*39);
                        }
                        chill=slowCooling;
                    }
                    else if(!onSlope)
                    {
                        float edge=Math.Clamp(Sqrt(Max(0,1-d))*1.03f+.3f*grit+.2f*grain+.18f*noise,0,1.42f);
                        if(pool && d<.41f && heat<=1.6f)
                        {
                            chill=1-SmoothPlume(heat/1.6f);
                            edge*=.55f;
                        }
                        float floor=SmoothPlume((eta-1.92f)*.84f);
                        q=new Channel.Pixel{Arrival=eta,Edge=edge,
                            U=64+sample.Cross/m*(1.45f-.64f*floor)+grit*4.1f+grain*2.2f,
                            V=eta*102+5*grit+grain*2, Relief=Math.Clamp(.41f+grit*.79f+grain*.54f,0,1),
                            Base=.09f+.57f*SmoothPlume((edge-.24f)/.84f)+.18f*floor-.08f*noise+.12f*grain,
                            Opacity=SmoothPlume((1.24f-edge)*7)*SmoothPlume(m*29)};
                    }
                    if(tracked)chill=1-SmoothPlume(heat/3.7f);
                    if(sample.Ash>0)
                    {
                        float roughEdge=.24f*Sin(u*.155f+v*.19f)+.18f*Cos(u*.076f-v*.16f);
                        chill=Max(chill,SmoothPlume((sample.Ash-.36f+noise*.48f+grit*.35f+roughEdge)*3));
                        q.Edge*=1-.43f*sample.Ash;
                    }
                    bool lip=tracked && !onSlope && freeze<.025f && !tips.IsEmpty;
                    // A fully invisible sample contributes neither light nor colour.
                    // During a blend the subsurface RGB is still needed by the bed.
                    if(q.Opacity>0 || lip || freeze>0)
                        lava=Channel.Shade(q,Max(.05f,elapsed-eta),chill,transport,zone,tracked?d:-1);
                    if(lip)
                        lava=FlowLip(tips,lava,u-ox,v-oy,grain,noise+.7f*chips);
                }
                if(freeze>0)
                {
                    // V2 relief on the banks and the exact authored basalt on the
                    // upper slopes. No moving coordinates are needed after cooling.
                    float slope=sample.Slope/m;
                    float fine=Noise(u,v,1);
                    float erosion=.34f*noise+.20f*chips+.17f*grit+.11f*fine+.07f*grain;
                    float rim=Sqrt(Max(0,(1-d)/.79f))+erosion;
                    var rock=new Channel.Pixel{
                        V=.61f*v+.29f*u+5*noise+2*chips+.54f*fine+.25f*grain,
                        Edge=rim,
                        Relief=Math.Clamp(.4f+.33f*broad+.32f*noise+.35f*chips+.32f*grit+.38f*fine+.36f*grain,0,1),
                        Opacity=SmoothPlume((1.24f-rim)*7)};
                    int bx=u-ox,by=v-oy;
                    uint bed=slopes!=null && slopes.TryGetValue((bx>>6,by>>6),out var block)
                        ?block[(bx&63)+(by&63)*64]:0;
                    if(bed>>24==0)bed=Channel.Solid(rock,zone);
                    // Coarse lobes break the silhouette, then fine particles fade
                    // into the original terrain instead of making a uniform border.
                    float thickness=SmoothPlume((d-.18f-.41f*erosion+.17f*broad)*1.46f);
                    float body=(.21f+.57f*thickness+.09f*noise+.08f*chips)*(1-.34f*slope);
                    float coverage=SmoothPlume(m*6)*SmoothPlume((1.31f-rim)*1.8f);
                    float alpha=Math.Clamp(body*coverage*(1-.21f*sample.Ash),0,1);
                    bed=(bed&0xffffffu)|((uint)Round((bed>>24)*alpha)<<24);
                    lava=freeze>=1?bed:MixRgba(lava,bed,freeze);
                }
                if(freeze>0 && _cooling!=null && glow>0 && _cooling[i].Width>.008f)
                {
                    var seam=_cooling[i];
                    float f=SmoothPlume(.84f-(t-seam.Until)/glow+grit*.18f+.16f*chips);
                    float mask=SmoothPlume((d-.34f)*2.18f);
                    float strength=freeze*seam.Width*f*mask;
                    lava=MixRgba(lava,0xed151626u,freeze*mask*f*(.27f+.12f*noise+.22f*grain));
                    if(strength>.012f)
                    {
                        uint color=Channel.Palette[(int)(255*(.27f+.38f*strength))]|0xff000000u;
                        lava=MixRgba(lava,color,Min(1,strength*1.08f));
                        radiance[i]=0x00032499u|((uint)(178*strength)<<24);
                        glowing=true;
                    }
                }
                if(freeze<1)
                {
                    float r= lava&255,greenHot=(lava>>8)&255,b=(lava>>16)&255;
                    float power=SmoothPlume((r-b-38)/152)*(1-freeze)*(lava>>24)/255f;
                    if(power>.005f)
                    {
                        glowing=true;
                        _spill[(i&127)/16+(i>>11)*8]+=power;
                        radiance[i]=(uint)((int)(r*.555f)|((int)Min(145,greenHot*.46f+6)<<8)|
                            ((int)(b*.34f+2)<<16)|((int)(255*power)<<24));
                    }
                }
                // Cooling stream deposits tint the bowl without flattening it.
                if(basin!=0 && freeze>0)
                {
                    float mask=_basin![i>>7]![i&127].DepthKey;
                    lava=(lava&0xffffffu)|((uint)Round((lava>>24)*(1-.76f*freeze*mask))<<24);
                }
                if(lava>>24==255){dst[i]=lava;continue;}
                float a=(lava>>24)/255f,under=(1-a)*opacity,total=a+under;
                if(total<.004f){dst[i]=basin;continue;}
                int red=(int)(((lava&255)*a+ar*under)/total);
                int green=(int)((((lava>>8)&255)*a+ag*under)/total);
                int blue=(int)((((lava>>16)&255)*a+ab*under)/total);
                dst[i]=CompositeRelief(basin,(uint)(red|green<<8|blue<<16|(int)(total*255)<<24));
            }
            if(!rebuild && kept<_live.Count)_live.RemoveRange(kept,_live.Count-kept);
            _glowing=glowing;_hotPool=hotPool;
            // An offscreen block can be cold for the remainder of the match.
            // Keep its final texture, release temporary heat and radiance storage.
            if(_live.Count==0 && !Tiles.Any(a=>a.Name=="LAVA"))
            {
                _samples=[];_live.TrimExcess();if(t>=_nextCold)_cooling=null;
                _emission=null;_poolEmission=null;
            }
        }
        internal void Upload()
        {
            if(!_pendingUpload)return;
            if(_hotPool)
            {
                if(_poolLight==null)_poolLight=Texture.FromGround(128,128,_poolEmission!);
                else _poolLight.RefreshSurface(_poolEmission!);
            }
            else if(_poolLight!=null){_poolLight.Dispose();_poolLight=null;}
            if(_glowing)
            {
                if(_light==null)_light=Texture.FromGround(128,128,_emission!);
                else _light.RefreshSurface(_emission!);
            }
            else if(_light!=null){_light.Dispose();_light=null;}
            if(_texture==null)_texture=Texture.FromGround(128,128,_rgba);
            else _texture.RefreshSurface(_rgba);
        }
        internal void Draw(Ra2Game g,float x,float y,float w)
        {
            if(_texture!=null)g.Renderer.Draw(_texture,x,y,w,w,1);
        }
        private static uint MixRgba(uint a,uint b,float f)
        {
            if(f==0)return a;
            if(f==1)return b;
            uint result=0;
            for(int shift=0;shift<32;shift+=8)
                result|=(uint)Round(float.Lerp((a>>shift)&255,(b>>shift)&255,f))<<shift;
            return result;
        }
        public void Dispose(){_texture?.Dispose();_light?.Dispose();_poolLight?.Dispose();}
    }
}
#endif
