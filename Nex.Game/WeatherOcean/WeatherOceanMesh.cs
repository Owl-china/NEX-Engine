#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Numerics;
using Nex.Engine;
using Nex.Engine.Formats;
using Nex.Core;
namespace Nex.App;

internal sealed partial class OceanMesh
{
    // Only attached to the five-coast laboratory. The projection workers read immutable tile IDs.
    internal sealed partial class LabFloor : IDisposable
    {
        private const int Size=WeatherLabMap.WorldSize;
        internal readonly byte[] Tiles=new byte[Size*Size];
        internal readonly byte[] Id=new byte[MaxProjectionTiles];
        internal readonly Vector4[] Layer=new Vector4[MaxPoints];
        internal readonly SeafloorVertex[] Vertices = new SeafloorVertex[MaxPoints];
        internal readonly List<WeatherOceanSite> Active=new();
        private readonly Dictionary<int,(Texture Art,int Frame)> _maps=new();
        private readonly ShelfHabitats _gardens=ShelfHabitats.Capture(OceanOptics.Config);
        internal readonly float ReefWeight, RidgeWeight;
        private sealed class PendingMap(int stage, bool far, bool caustics, ShelfHabitats gardens)
        {
            internal readonly int Width = far ? 1536 : 4096;
            internal readonly Task<byte[]> Pixels = Task.Run(() => ReadMap(stage, far, caustics, gardens));
            internal Texture.GroundUpload? Upload;
            internal int LastSeen;
        }
        private readonly Dictionary<int,PendingMap> _pending = new();
        private readonly HashSet<int> _failed = new();
        private long _resident;
        private const int MiB = 1024 * 1024;

        internal const int Gyre=38;
        private Texture? _gyreNoise,_karst;
        private System.Threading.Tasks.Task<byte[]>? _karstBake=System.Threading.Tasks.Task.Run(()=>DeepOpeningArt.Build(true));
        internal Texture Karst()
        {
            if(_karst!=null)return _karst;
            _karst=Texture.FromTiledPixels(DeepOpeningArt.Width,DeepOpeningArt.Height,_karstBake!.GetAwaiter().GetResult());
            _karstBake=null;
            return _karst;
        }
        internal bool GyreVisible;
        internal bool Optics;
        internal Vector4 Lighting;
        internal readonly List<(Vector4 Hull,Vector4 Size)> Ships=new();
        private int _frame;
        private readonly Texture?[] _frameImages = new Texture?[40];
        private uint _imageMask;
        internal uint Visible;
        internal bool Far;

        private static string PathFor(int stage,bool far)=>Path.Combine(AppContext.BaseDirectory,"Assets","WeatherOcean",
            $"basin{stage}"+(far?".far.dds":".dds"));
        internal LabFloor(WaterDepthMap sea)
        {
            BuildOceanDepth();
            InitCoast(sea);
            ReefWeight=_gardens.Living(3)?Math.Min(1,_gardens.Reefs):0;
            RidgeWeight=_gardens.Rocky(3)?Math.Min(1,_gardens.Ridges):0;
            foreach(var region in OceanRegion.Installed)
            {
                var site=WeatherOceanSite.Sites[region.Anchor-8] with {Name=region.Name};
                if(!site.Clear(sea) || !File.Exists(PathFor(site.Stage,false)) || !File.Exists(PathFor(site.Stage,true)))
                {
                    Console.WriteLine($"综合试验场海床 {site.Name} 未加载，请检查水深、遮挡及美术资源");
                    continue;
                }
                Active.Add(site);
                CarveSlope(site,region);
                var footprint=File.ReadAllBytes(Path.ChangeExtension(PathFor(site.Stage,false),".mask"));
                if(footprint.Length!=67*67)throw new InvalidDataException("Invalid shelf footprint");
                for(int j=-33;j<=33;j++)
                for(int i=-33+((site.U+site.V+j+33)&1);i<=33;i+=2)
                {
                    if(footprint[i+33+(j+33)*67]==0)continue;
                    var p=site.At(i,j);
                    Tiles[(int)p.X+(int)p.Y*Size]=(byte)site.Stage;
                }
            }
            InitOuterShelf(sea);
            var whirl=WeatherOceanSite.Sites[29-8];
            sea.SetGyre(whirl.At(-4,-2)-new Vector2(.5f),NavalRules.Active);
            for(int j=-23;j<=23;j++)for(int i=-23;i<=23;i++){
                var at=whirl.At(i,j);
                int id=(int)at.X+(int)at.Y*Size;
                if(Tiles[id]==0)Tiles[id]=_worldTiles[id]=Gyre;
            }
        }

        // A shared corner field follows the offshore continental slope even between observation points.
        private const int Stride=Size+1;
        private readonly float[] _sounding=new float[Stride*Stride];
        private void BuildOceanDepth()
        {
            for(int y=0;y<=Size;y++)
            for(int x=0;x<=Size;x++)
            {
                float u=x-y,v=x+y-2*WeatherLabMap.Center;
                float a=MathF.Sin(.037f*u+.025f*v)+.68f*MathF.Cos(.074f*v-.029f*u)+.29f*MathF.Sin(.14f*u+.065f*v);
                float bank=78*MathF.Sin(.0125f*u+.7f)+34*a;
                float drop=Smooth((-v-201+bank)/133);
                _sounding[x+y*Stride]=.158f+.057f*a+.72f*drop;
            }
        }
        private void CarveSlope(WeatherOceanSite site,OceanRegion region)
        {
            var c=site.At();
            for(int j=-66;j<=66;j++)
            for(int i=-66;i<=66;i++){
                int x=(int)c.X+i,y=(int)c.Y+j;
                if((uint)x>Size||(uint)y>Size)continue;
                float u=i-j,v=i+j;
                float f=Smooth((67-MathF.Abs(u))*.027f)*Smooth((63-MathF.Abs(v))*.03f);
                if(f<=0)continue;
                float noise=MathF.Sin(.33f*u+.47f*v)+.67f*MathF.Sin(.87f*v-.61f*u);
                // Ocean colour diffuses across headlands without repeating every notch in the rock face.
                float bank=0;
                for(int t=-7;t<=7;t++) bank+=region.Boundary(v+t)*(8-Math.Abs(t))/64;
                float d=u-bank+.23f*noise+MathF.Sin(.14f*v+.091f*u+region.Phase)*1.3f;
                float inner=Smooth((u-region.Break(v)+8.5f+.8f*noise)/17);
                float slope=.014f+.009f*noise+.173f*inner+.051f*Smooth((d+11)*.083f)+.738f*Smooth((d+5.7f)*.044f);
                if(site.Thermal)slope=MathF.Max(slope,.159f+.02f*inner);
                int k=y*Stride+x;
                _sounding[k]=float.Lerp(_sounding[k],slope,f);
            }
        }
        internal float Sounding(int tx,int ty,float u,float v,float shore)
        {
            int p=ty*Stride+tx;
            float d=SampleCorner(_natural,p,u,v);
            if(Atlas)d=float.Lerp(d,SampleCorner(_sounding,p,u,v),Panorama(tx-ty+u-v,tx+ty+u+v-2*WeatherLabMap.Center));
            return Saturate(d)*Smooth((shore-3.5f)*.09f);
        }
        internal static uint Surface(uint color,float d,float shore,float crest)
        {
            float water=Smooth((shore-3.6f)*.27f);
            float deep=Smooth((d-.28f)*1.51f);
            float mid=1-deep;
            float clear=1-Smooth((d-.021f)*6.92f);
            float sky=Smooth(((float)((color>>8)&255)-67)*.016f);
            float keep=1-water*(1-.79f*sky)*(1-.8f*Saturate(crest));
            float red=color&255,green=(color>>8)&255,blue=(color>>16)&255;
            return Pack(float.Lerp(red,red*(.57f-.444f*deep)+1,keep<1?1-keep:0),
                float.Lerp(green,green*(.85f-.59f*deep)+8*mid+2+21*clear,1-keep),
                float.Lerp(blue,blue*(.91f-.58f*deep)+7+11*clear,1-keep));
        }

        private float _lastX, _lastY, _lastZoom;
        private long _motionEnd;
        internal bool Moving { get; private set; }

        internal void Begin(float zoom, float cameraX, float cameraY)
        {
            // 快速拖动期间暂时降低顶点预算。短暂折返不反复升档，停稳后恢复。
            long now = Environment.TickCount64;
            if (_lastZoom > 0 && (zoom != _lastZoom ||
                MathF.Abs(cameraX-_lastX) + MathF.Abs(cameraY-_lastY) > 10f))
                _motionEnd = now + 180;
            _lastX = cameraX;
            _lastY = cameraY;
            _lastZoom = zoom;
            Moving = now < _motionEnd;
            Visible=0; GyreVisible=false; _frame++;
            _imageMask = 0;
            Array.Clear(_frameImages);
            if(zoom<.83f)Far=true;
            if(zoom>.91f)Far=false;
            AdvanceMaps();
        }

        // The shader reads one surface with 512 extra rows for relief and the caustic strip.
        // Decode into that final upload buffer once, without another full-size RGBA copy.
        private static byte[] ReadBed(int stage,bool far,out int w)
        {
            w=far ? 1536 : 4096;
            var dds=Bc7Dds.Ground(PathFor(stage,far),w,w/2);
            var data=new byte[w*(w/2+512)*4];
            dds.DecodeInto(data.AsSpan(0,w*w*2));
            return data;
        }

        private static byte[] ReadMap(int stage, bool far, bool caustics, ShelfHabitats gardens, string? climate=null)
        {
            var data=ReadBed(stage,far,out int w);
            int start=w*w*2;
            var relief = File.ReadAllBytes(Path.ChangeExtension(PathFor(stage,false),".depth"));
            if (relief.Length != 1024*512) throw new InvalidDataException("Invalid relief map");
            gardens.Basin(data,w,stage,relief,climate);
            for (int row=0;row<512;row++)
                for (int col=0;col<1024;col++)
                    data[start+4*(row*w+col)] = relief[row*1024+col];
            if (caustics) WaterLens.Copy(data,w,1024,w/2,false);
            return data;
        }

        // 先发布完整纹理，再绘制任何一个批次，同一帧不会混用半张新贴图。
        private void AdvanceMaps()
        {
            foreach (var (key,job) in _pending)
            {
                if (!job.Pixels.IsCompleted) continue;
                if (!job.Pixels.IsCompletedSuccessfully)
                {
                    Console.Error.WriteLine(job.Pixels.Exception);
                    _failed.Add(key);
                }
                else if (job.LastSeen == _frame-1 && (key >= 64) == Far)
                {
                    int w = job.Width;
                    job.Upload ??= new Texture.GroundUpload(w,w/2+512,Style.Caustics>0);
                    var art = job.Upload.Advance(job.Pixels.Result, 8*MiB);
                    if (art == null) return;
                    _maps[key] = (art,_frame);
                    _resident += job.Pixels.Result.Length;
                }
                job.Upload?.Dispose();
                _pending.Remove(key);
                return;
            }
        }

        internal Texture? Image(int stage)
        {
            uint bit = 1u << (stage-8);
            if ((_imageMask & bit) == 0)
            {
                _frameImages[stage] = ResolveImage(stage);
                _imageMask |= bit;
            }
            return _frameImages[stage];
        }

        private Texture? ResolveImage(int stage)
        {
            if(stage==Plain)return GroundAtlas();
            if(stage==Lip)return EdgeTexture();
            if(stage==Gyre){GyreVisible=true;return _gyreNoise??=CurrentField.Texture();}
            int key=stage+(Far?64:0);
            Visible|=1u<<(stage-8);
            if (!_maps.TryGetValue(key,out var item))
            {
                if (!_pending.TryGetValue(key,out var job) && _pending.Count < 2 && !_failed.Contains(key))
                    _pending.Add(key,job=new PendingMap(stage,Far,Style.Caustics>0,_gardens));
                if (job != null) job.LastSeen = _frame;
                // 缩放期间沿用另一档的完整纹理，否则先显示连续海床。
                key ^= 64;
                if (!_maps.TryGetValue(key,out item)) return null;
            }
            if(item.Frame!=_frame)_maps[key]=(item.Art,_frame);
            return item.Art;
        }
        internal void Trim()
        {
            // 每张近景 40 MiB，远景 7.5 MiB。保留本帧可见集合，防止反复读取。
            while(_resident > 240L*MiB)
            {
                int oldest=_frame,key=-1;
                foreach(var entry in _maps)
                    if(entry.Value.Frame<oldest){oldest=entry.Value.Frame;key=entry.Key;}
                if(key<0)break;
                var art = _maps[key].Art;
                _resident -= (long)art.Width*art.Height*4;
                art.Dispose();
                _maps.Remove(key);
            }
        }
        public void Dispose()
        {
            foreach(var job in _pending.Values) job.Upload?.Dispose();
            _pending.Clear();
            foreach(var item in _maps.Values)item.Art.Dispose();
            _maps.Clear();
            _karst?.Dispose();_materials?.Dispose();_noiseMap?.Dispose();_gyreNoise?.Dispose();
        }
        internal void Sample(int stage,int vertex,float x,float y,float depth,float grain,float surge,float wave,float cap,float time,float sounding,float coverage)
        {
            var site=WeatherOceanSite.Sites[stage-8];
            float a=x-y-site.U,b=x+y-WeatherLabMap.Center*2-site.V;
            float light = sounding*255f;
            if (!Optics)
            {
                float sweep=MathF.Sin(.54f*a+.26f*b+time*.77f+grain*.42f);
                light=221+12*sweep+28*wave+12*grain;
                if(stage==8)light+=11*MathF.Sin(1.78f*time+.19f*a-.42f*b);
            }
            float alpha=coverage*(1-Saturate(cap))*Smooth((depth-1)*.56f);
            if(Optics)alpha*=1-Smooth((sounding-.60f)/.18f);
            Layer[vertex]=new(Saturate(.5f+(a+.107f*(surge+.35f*grain))/64),
                Saturate(.5f+(b+.107f*(wave+.33f*grain))/64),alpha,light);
        }
    }

    internal LabFloor? Laboratory;
    private void DrawLabFloor(SpriteRenderer renderer,int first,int count,float time)
    {
        var lab=Laboratory!;
        uint mask=0;
        // A continuous bed under the transparent outskirts of every site, independent of its tile ID.
        if (_computed)
        {
            for (int stage = 8; stage < _layerCount.Length; stage++)
                if (_layerCount[stage] != 0) mask |= 1u << (stage-8);
        }
        else if(lab.Optics){
            int n = _grid.VerticesPerTile;
            for (int slot=0;slot<count;slot++)
            {
                if (_gpuFrame)
                {
                    // PackSpecial checked coverage on the worker even if this particular
                    // batch ended up consisting solely of CPU-projected cells.
                    if (_groundVisible[first+slot]) mask |= 1u << (LabFloor.Plain-8);
                    continue;
                }
                int offset = (first+slot)*n;
                bool visible = false;
                for (int j=offset;j<offset+n;j++)
                    if (lab.Ground[j].Z * (_vertices[j].Color >> 24) >= 1f)
                    { visible = true; break; }
                _groundVisible[first+slot] = visible;
                if (visible) mask |= 1u << (LabFloor.Plain-8);
            }
        }
        for(int slot=first;!_computed && slot<first+count;slot++)
            if(lab.Id[slot]!=0)mask|=1u<<(lab.Id[slot]-8);
        while(mask!=0)
        {
            bool ground=(mask&(1u<<(LabFloor.Plain-8)))!=0;
            int stage=ground?LabFloor.Plain:BitOperations.TrailingZeroCount(mask)+8;
            mask&=~(1u<<(stage-8));
            var image = lab.Image(stage);
            if (image == null) continue;
            int points=0;
            for(int slot=0;!_computed && slot<count;slot++)
            {
                if (ground ? !_groundVisible[first+slot] : lab.Id[first+slot]!=stage) continue;
                int start=(first+slot)*_grid.VerticesPerTile;
                for(int j=start;j<start+_grid.VerticesPerTile;j++,points++)
                {
                    ref readonly var p=ref _vertices[j];
                    var layer=(ground?lab.Ground:lab.Layer)[j];
                    uint packed=ground?(layer.W<0?255u:Channel(layer.W*255)<<16):stage==LabFloor.Lip?(uint)layer.W:((uint)(time*64f)&65535u)|(Channel(layer.W)<<16);
                    uint color=packed|(Channel(layer.Z*(p.Color>>24))<<24);
                    lab.Vertices[points]=new SeafloorVertex(p.X,p.Y,p.Z,layer.X,layer.Y,color);
                }
            }
            var optics=new SeafloorLight();
            // 航迹透光已写入海床顶点，不能用当前舰艏方向反推曾经走过的路径。
            optics.Mode=new(lab.Optics?1:0,stage>=LabFloor.Plain?time:image.Width,stage,0);
            optics.Sun=lab.Lighting;
            optics.Optics=lab.WaterLight;
            if(ground)optics.Set(0,new(WeatherLabMap.West,WeatherLabMap.East,lab.ReefWeight,lab.RidgeWeight),default);
            if (_computed) renderer.DrawOceanLayer(_grid,_layerStart[stage],_layerCount[stage],image,optics);
            else renderer.DrawLabSeabed(_grid, points/_grid.VerticesPerTile, lab.Vertices, image, optics);
        }
    }
}
#endif
