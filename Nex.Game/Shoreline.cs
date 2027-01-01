#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine.Formats;
using Nex.Engine.Rendering;

namespace Nex.App;

/// <summary>原版平岸的潮间带。距离向海为正，权重在与崖壁、普通水格交界处回落。</summary>
internal sealed class Shoreline
{
    internal const int N = SeaWaves.Steps;
    internal readonly record struct Point(float Distance, float Weight, float Exposure = 0,
        byte WallMask = 0, byte WaterMask = 0, byte BaseWater = 0, byte Direction = 0)
    {
        public float Wall => WallMask / 255f;
        public float Water => WaterMask / 255f;
        public float WetBase => BaseWater / 255f;
        // Two signed slopes in the last padding byte. Zero denotes a flat bed.
        public System.Numerics.Vector2 Offshore => Direction==0 ? default :
            new(((Direction&15)-8)/7f,((Direction>>4)-8)/7f);
    }
    private readonly int _size;
    private readonly float[] _cover;
    private readonly bool[] _shore;
    private readonly byte[] _levels;
    private readonly int[] _waterColors;
    private readonly Dictionary<(int, int), float> _fractions = new();
    private readonly Point[]?[] _patches;
    // 原版窄河可能只由两岸模板组成，没有单独的水格。保留模板内部的水道。
    private readonly Dictionary<TmpImage,byte[]> _masks = new();
    private readonly Dictionary<int,byte[]> _channels = new();
    private readonly Dictionary<TmpImage,bool> _embeddedWater = new();
    private readonly HashSet<int> _walls = new();
    private readonly HashSet<int> _plainBanks = new();
    private readonly HashSet<int> _crossings = new();
    internal IEnumerable<(int X,int Y)> Insets
    {
        get
        {
            foreach (int k in _plainBanks)
                if (_patches[k] != null) yield return (k % _size, k / _size);
            foreach(int k in _channels.Keys)
                if(!_shore[k] && _patches[k]!=null) yield return (k%_size,k/_size);
        }
    }
    public Point[]? Patch(int x, int y) => _patches[y * _size + x];
    public bool IsBeach(int x, int y) => _shore[y * _size + x] && !_plainBanks.Contains(y * _size + x);

    public Shoreline(int size, byte[] levels, int[] waterColors)
    {
        _size = size;
        _levels = levels;
        _cover = new float[size * size];
        _shore = new bool[size * size];
        _patches = new Point[size * size][];
        _waterColors = waterColors;
    }

    public void Register(MapTileEntry tile, TmpImage image)
    {
        if (image.IsEmpty || image.Height!=0 || image.RampType!=0) return;
        var key = (tile.TileIndex, (int)tile.SubTileIndex);
        if (!_fractions.TryGetValue(key, out var fraction))
        {
            var wet = 0;
            foreach (var c in image.TileData)
                if (c != 0 && _waterColors[c] >= 2) wet++;
            fraction = wet / (float)image.TileData.Length;
            _fractions[key] = fraction;
        }
        var p = tile.Y * _size + tile.X;
        _shore[p] = true;
        _cover[p] = fraction;
        if (image.TileData.Length==900)
            RegisterWaterMask(tile,image);
    }

    public void RegisterInset(MapTileEntry tile, TmpImage image, string family, GameWorld world)
    {
        // Deep blue in inland glacial ice is solid. Coastal wclifx still uses the sea mask.
        if (family is "clifx" or "clifxl" or "mclfx") return;
        if (family is "wbrdge" or "w-a-" or "w-b-" or "w-c-" or "w-d-")
            RegisterWaterMask(tile, image);
        else if (family.StartsWith("wclif", StringComparison.Ordinal) ||
            family is "dcliff" or "wcave" or "ovrps" or "ovrpsb" or "pshore" or "cliffc" ||
            HasEmbeddedWater(image))
            RegisterWaterMask(tile, image, wall:true);
        else if (image.IsFlatGround && family is ("clear" or "clerx" or "green" or "glat" or "dlat" or "sandy" or "droads"))
        {
            // 地图可以直接把平地拼在水格旁。补一圈仅供绘制的过渡，保持可通行地形不变。
            int x = tile.X, y = tile.Y;
            int cell = y * _size + x;
            for (int j = Math.Max(y-1, 0); j <= y+1 && j < _size; j++)
            for (int i = Math.Max(x-1, 0); i <= x+1 && i < _size; i++)
            {
                if (_levels[j*_size+i] != _levels[cell] || world.TerrainAt(i,j) != TerrainType.Water) continue;
                _plainBanks.Add(cell);
                RegisterBank(x, y);
                return;
            }
        }
    }

    // 自定义模板不一定沿用内置名称。水色占到四分之一时，再由 Build 检查同高水域，
    // 防止把孤立的蓝色地物当作海水。每种子图只扫描一次。
    private bool HasEmbeddedWater(TmpImage image)
    {
        if (image.IsEmpty || image.TileData.Length != 900) return false;
        if (_embeddedWater.TryGetValue(image, out bool result)) return result;
        int wet = 0;
        foreach (byte index in image.TileData)
            if (index != 0 && _waterColors[index] >= 2) wet++;
        return _embeddedWater[image] = wet >= image.TileData.Length / 4;
    }

    private void RegisterWaterMask(MapTileEntry tile, TmpImage image, bool wall=false)
    {
        if (image.TileData.Length!=900) return;
        if (!_masks.TryGetValue(image,out var mask))
        {
            mask=new byte[N*N];
            // 菱形像素反投影至规则的地表采样网，跨模板过滤时沿用相邻格的样本。
            for(int j=0;j<N;j++)
            for(int i=0;i<N;i++)
            {
                int y=Math.Clamp((int)((i+j+1)*15f/N),0,28);
                int half=30-2*Math.Abs(y-14);
                int x=Math.Clamp((int)MathF.Floor((i-j)*30f/N)+half,0,2*half-1);
                int offset=y<=14 ? 2*y*(y+1) : 900-2*(29-y)*(30-y);
                int color=image.TileData[offset+x];
                if(color!=0 && _waterColors[color]>=2) mask[j*N+i]=1;
            }
            _masks[image]=mask;
        }
        int cell=tile.Y*_size+tile.X;
        if(wall)
        {
            // 上层桥面和崖顶也可能用到少量水色，不能把它们判作水面。
            int wet=0;
            foreach(byte pixel in mask)wet+=pixel;
            if(wet<12)return;
            _walls.Add(cell);
        }
        else if (!_shore[cell]) _crossings.Add(cell);
        _channels[cell]=mask;
    }

    // On steep urban quays the diamond includes a slice of the *next* wall.
    // Use the same 3:2 projection as the facade for that submerged apron only.
    // Keep the ordinary occlusion test below for overhanging objects and bridges.
    internal void AlignQuay(int x,int y,TmpImage image,int slant)
    {
        int k=y*_size+x;
        if(slant==0 || image.Height!=0 || !_walls.Contains(k))return;
        var wet=(byte[])_channels[k].Clone();
        for(int j=0;j<N;j++)
        for(int i=0;i<N;i++)
        {
            float u=image.X+30+30f*(i-j)/N;
            float v=image.Y+15f*(i+j+1)/N;
            float depth=v-(slant>0?15+1.5f*u:105-1.5f*u);
            if(depth>=0)wet[j*N+i]=1;
        }
        _channels[k]=wet;
    }

    // 桥面与悬崖可能从高处伸到别的格内。按实际烘焙的高度裁掉遮挡区，
    // 拷贝后再裁，避免改到复用同一原图的其他岸格。
    internal void ClipInsets(IsoTileSurface surface, int originX, int originY, float scale)
    {
        foreach (int k in _walls)
        {
            int x = k % _size, y = k / _size, z = _levels[k];
            var mask = _channels[k];
            byte[]? clipped = null;
            for (int j = 0; j < N; j++)
            for (int i = 0; i < N; i++)
            {
                if (mask[j*N+i] == 0) continue;
                int px = (int)((originX + 30 * (x-y+1 + (i-j)/(float)N)) * scale) - surface.OffsetX;
                int py = (int)((originY + 15 * (x+y-z + (i+j+1)/(float)N)) * scale) - surface.OffsetY;
                if ((uint)px >= surface.Width || (uint)py >= surface.Height ||
                    surface.HeightBuffer[py*surface.Width+px] <= z*15) continue;
                clipped ??= (byte[])mask.Clone();
                clipped[j*N+i] = 0;
            }
            if (clipped != null) _channels[k] = clipped;
        }
    }

    // 对同高邻格共用滤波窗口。只补回宽度不足整格、会被岸线样条抹掉的河道。
    private float Channel(int x,int y,int level)
    {
        float sum=0;
        for(int j=-3;j<3;j++)
        for(int i=-3;i<3;i++)
        {
            int u=x+i,v=y+j;
            if((uint)u>=(uint)(_size*N) || (uint)v>=(uint)(_size*N)) continue;
            int k=(v/N)*_size+u/N;
            if(_levels[k]!=level) continue;
            float wet=_channels.TryGetValue(k,out var mask) ? mask[v%N*N+u%N] : _cover[k];
            sum+=wet*Math.Min(3-i,4+i)*Math.Min(3-j,4+j);
        }
        return sum/144f;
    }

    internal bool HasChannel(int x,int y) => (uint)x<_size && (uint)y<_size && _channels.ContainsKey(y*_size+x);

    // A steep quay's toe shares its lower edge with this channel, while its
    // own map position represents the pavement four levels above the water.
    internal static (int X,int Y) QuayChannel(int x,int y,int slant) =>
        (x+(slant<0?1:0),y+(slant>0?1:0));

    // A low water diamond can have exactly the same projection as a higher quay
    // several cells away. Test the existing tile canvas, including bridge extra pixels.
    // Only the visible water mesh uses these two masks. Depth, tides and movement stay intact.
    internal void ClipWater(IsoTileSurface surface, int originX, int originY, float scale, int x, int y,
        int? sourceHeight=null)
    {
        int k=y*_size+x, z=_levels[k];
        // A lowered water template must not clip its own pixels as a foreground quay.
        if(sourceHeight.HasValue && sourceHeight.Value!=z)return;
        var patch=_patches[k];
        int sx=originX+30*(x-y+1), sy=originY+15*(x+y-z);
        for(int j=0;j<=N;j++)
        for(int i=0;i<=N;i++)
        {
            int px=(int)((sx+30f*(i-j)/N)*scale)-surface.OffsetX;
            int py=(int)((sy+15f*(i+j)/N)*scale)-surface.OffsetY;
            if((uint)px>=surface.Width || (uint)py>=surface.Height ||
                surface.HeightBuffer[py*surface.Width+px]<=15*z) continue;
            patch??=new Point[(N+1)*(N+1)];
            int v=j*(N+1)+i;
            patch[v]=patch[v] with {WallMask=255,WaterMask=0};
        }
        _patches[k]=patch;
    }

    internal float WetCorner(int x,int y)
    {
        float wet=0;
        for(int j=Math.Max(y-1,0);j<=y && j<_size;j++)
        for(int i=Math.Max(x-1,0);i<=x && i<_size;i++)
        {
            if(Patch(i,j) is not {} p) continue;
            var edge=p[((y-j)*(N+1)+x-i)*N];
            wet=Math.Max(wet,edge.Weight*Clamp(.75f+edge.Distance*2));
        }
        return wet;
    }

    // 沙盘没有原版海岸模板。让临水陆格留出一小段潮滩，仍由同一曲面决定实际水边。
    public void RegisterBank(int x, int y)
    {
        var p = y * _size + x;
        _shore[p] = true;
        _cover[p] = .16f;
    }

    private static float Hash(int x, int y)
    {
        var v = unchecked((uint)x * 0x8da6b343u ^ (uint)y * 0xd8163841u);
        v = unchecked((v ^ (v >> 16)) * 0x7feb352du);
        return ((v ^ (v >> 15)) & 65535) / 32767.5f - 1f;
    }

    private static float Noise(int x, int y, int step)
    {
        var a = x / step;
        var b = y / step;
        var u = x % step / (float)step;
        var v = y % step / (float)step;
        u *= u * (3 - 2 * u);
        v *= v * (3 - 2 * v);
        return float.Lerp(float.Lerp(Hash(a, b), Hash(a+1, b), u),
            float.Lerp(Hash(a, b+1), Hash(a+1, b+1), u), v);
    }

    // 在共用角点上滤掉阶梯，保持海湾、岛角与窄水道。不同海拔的水面不互相影响。
    private Point Corner(int x, int y, byte level)
    {
        float sum = 0;
        var beach = false;
        var fixedLand = false;
        bool wetBase = false;
        bool wall = false;
        for (var j = -2; j <= 1; j++)
        for (var i = -2; i <= 1; i++)
        {
            var tx = x + i;
            var ty = y + j;
            if (tx < 0 || ty < 0 || tx >= _size || ty >= _size) continue;
            var k = ty * _size + tx;
            if (_levels[k] != level) continue;
            var nearX = i == -1 || i == 0;
            var nearY = j == -1 || j == 0;
            if (nearX && nearY)
            {
                beach |= _shore[k];
                wetBase |= _cover[k] == 1f;
                wall |= _walls.Contains(k);
                fixedLand |= !_shore[k] && _cover[k] == 0;
            }
            sum += (nearX ? 0.395f : 0.105f) * (nearY ? 0.395f : 0.105f) * _cover[k];
        }
        var distance = (sum - 0.49f) * 2.7f;
        return new Point(distance, beach && !fixedLand ? 1f : 0f, WallMask:wall ? (byte)255 : (byte)0,
            BaseWater:wetBase ? (byte)255 : (byte)0);
    }

    private static float Bilinear(float a, float b, float c, float d, float u, float v)
        => float.Lerp(float.Lerp(a, b, u), float.Lerp(c, d, u), v);

    internal static Point Sample(Point[] patch, float u, float v)
    {
        float x = Clamp(u) * N, y = Clamp(v) * N;
        int i = Math.Min((int)x, N-1), j = Math.Min((int)y, N-1);
        int p = j * (N+1) + i;
        var a = patch[p]; var b = patch[p+1];
        var c = patch[p+N+1]; var d = patch[p+N+2];
        return new(Bilinear(a.Distance,b.Distance,c.Distance,d.Distance,x-i,y-j),
            Bilinear(a.Weight,b.Weight,c.Weight,d.Weight,x-i,y-j),
            Bilinear(a.Exposure,b.Exposure,c.Exposure,d.Exposure,x-i,y-j),
            BaseWater:(byte)(Bilinear(a.BaseWater,b.BaseWater,c.BaseWater,d.BaseWater,x-i,y-j)+.5f));
    }

    // 均匀三次 B 样条在格界共用切向和曲率。端点沿用相同求和顺序，避免跨格舍入差。
    private static float Spline(float a, float b, float c, float d, float t)
    {
        var s = 1f - t;
        return (a * (s*s*s) + b * (4f - 6f*t*t + 3f*t*t*t)
            + c * (4f - 6f*s*s + 3f*s*s*s) + d * (t*t*t)) / 6f;
    }

    // 同高的开阔水域越多，潮差越大。窄河、水坑和高岸只保留小幅拍岸浪。
    private int OpenWater(int x, int y, byte level)
    {
        int water = 0;
        for (int j = Math.Max(0, y-3); j < Math.Min(_size, y+3); j++)
        for (int i = Math.Max(0, x-3); i < Math.Min(_size, x+3); i++)
        {
            int p = j * _size + i;
            if (_levels[p] == level && _cover[p] == 1f && !_shore[p]) water++;
        }
        return water;
    }

    // 桥洞和瀑布附近即使相邻一侧是大水面，也必须保留两端的窄水道。
    private float ChannelSupport(int x,int y,byte level,int water)
    {
        float support=Clamp(1-water*.25f);
        if(_crossings.Count==0)return support;
        for(int j=Math.Max(y-3,0);j<Math.Min(y+3,_size);j++)
        for(int i=Math.Max(x-3,0);i<Math.Min(x+3,_size);i++)
        {
            int k=j*_size+i;
            if(_levels[k]!=level || !_crossings.Contains(k))continue;
            float distance=MathF.Max(MathF.Abs(i+.5f-x),MathF.Abs(j+.5f-y));
            support=Math.Max(support,Clamp(2.5f-distance));
        }
        return support;
    }

    // 过水模板一侧由原图限定河床。让相邻水面在接近共边时使用相同取样。
    private float CrossingCorner(int x, int y, byte level)
    {
        if (_crossings.Count == 0) return 0;
        for (int j = Math.Max(0, y-1); j <= y && j < _size; j++)
        for (int i = Math.Max(0, x-1); i <= x && i < _size; i++)
        {
            int k = j * _size + i;
            if (_levels[k] == level && _crossings.Contains(k)) return 1;
        }
        return 0;
    }

    private Point[] Curve(int x, int y, byte level, Point a, Point b, Point c, Point d)
    {
        int e0 = OpenWater(x,y,level), e1 = OpenWater(x+1,y,level);
        int e2 = OpenWater(x,y+1,level), e3 = OpenWater(x+1,y+1,level);
        float c0=ChannelSupport(x,y,level,e0), c1=ChannelSupport(x+1,y,level,e1);
        float c2=ChannelSupport(x,y+1,level,e2), c3=ChannelSupport(x+1,y+1,level,e3);
        float f0 = CrossingCorner(x,y,level), f1 = CrossingCorner(x+1,y,level);
        float f2 = CrossingCorner(x,y+1,level), f3 = CrossingCorner(x+1,y+1,level);
        static float TideExposure(float water) => Clamp((water-6f)/10f);
        Span<float> controls = stackalloc float[16];
        Span<float> row = stackalloc float[4];
        for (var j = 0; j < 4; j++)
        for (var i = 0; i < 4; i++)
            controls[j*4+i] = Corner(x+i-1, y+j-1, level).Distance;
        // Central differences at the four shared corners, before erosion noise.
        // No per-tile normal and no clamped samples along the edge of a patch.
        static int Slope(float d) => 8+(int)MathF.Round(Math.Clamp(d*4.5f,-7,7));
        bool wallCell = _walls.Contains(y*_size+x);
        var patch = new Point[(N+1)*(N+1)];
        for (var i = 0; i <= N; i++)
        {
            var u = i / (float)N;
            for (var k = 0; k < 4; k++)
            {
                var q = k*4;
                row[k] = Spline(controls[q], controls[q+1], controls[q+2], controls[q+3], u);
            }
            for (var j = 0; j <= N; j++)
            {
                var v = j / (float)N;
                var tx = x*N+i;
                var ty = y*N+j;
                var baseLine = Spline(row[0], row[1], row[2], row[3], v);
                // 旋转采样坐标，长缓弯、沙嘴和碎石边缘不再跟随菱形格线。
                var s = 3*tx + 4*ty;
                var t = 4*tx - 3*ty + 3*N*_size;
                var bank = Noise(s+231, t, 315);
                var bend = 0.34f * bank + 0.23f * Noise(s, t+59, 159);
                var erosion = 0.115f * Noise(s, t, 74) + 0.046f * Noise(s+97, t, 34)
                    + 0.019f * Noise(s, t+23, 14) + 0.009f * Noise(s+7,t,7);
                var weight = Bilinear(a.Weight, b.Weight, c.Weight, d.Weight, u, v);
                if (TemperatePack.Fourth)
                {
                    float cut=Noise(s+101,t+83,112);
                    erosion+=.096f*cut+.058f*Noise(s+149,t+5,40)+.028f*Noise(s+391,t+72,17);
                }
                var dist = baseLine + (bend + erosion) * weight;
                float exposure = Bilinear(TideExposure(e0),TideExposure(e1),TideExposure(e2),TideExposure(e3),u,v);
                // 只有窄水道需要补回原模板。开阔海湾沿用样条，避免重画方形水舌。
                float narrow = Bilinear(c0,c1,c2,c3,u,v);
                float wall = Bilinear(a.Wall,b.Wall,c.Wall,d.Wall,u,v);
                if (_channels.Count>0 && (_shore[y*_size+x] || _cover[y*_size+x]>0) && baseLine<.65f && narrow>0)
                {
                    float wet=Channel(tx,ty,level);
                    // 不向瀑布下方的低水格延伸上层水舌，防止两层水面交叉。
                    if (wet>.12f)
                    {
                        float limit=1;
                        for(int b1=Math.Max(0,y-1);b1<=Math.Min(y+1,_size-1);b1++)
                        for(int a1=Math.Max(0,x-1);a1<=Math.Min(x+1,_size-1);a1++)
                        {
                            if (_levels[b1*_size+a1]<=level) continue;
                            float dx=Math.Max(0,MathF.Abs(x-a1+u-.5f)-.5f);
                            float dy=Math.Max(0,MathF.Abs(y-b1+v-.5f)-.5f);
                            limit=Math.Min(limit,dx*dx+dy*dy);
                        }
                        wet*=Clamp(1.25f*MathF.Sqrt(limit)+.10f*bank+.6f*erosion);
                    }
                    float floor=1.32f*wet-.56f+erosion*.22f;
                    float blend=Clamp((.65f-baseLine)*2.3f)*Clamp((wet-.12f)*3)*narrow;
                    dist=float.Lerp(dist,Math.Max(dist,floor),blend);
                    weight=Math.Max(weight,blend);
                }
                float crossing = Clamp(3 * Bilinear(f0,f1,f2,f3,u,v) - 2);
                if (crossing > 0 || wallCell)
                {
                    float wet = Channel(tx,ty,level);
                    float amount = wallCell ? 1 : crossing;
                    dist = float.Lerp(dist, 1.32f*wet-.56f+erosion*.22f, amount);
                    weight = float.Lerp(weight, Clamp((wet-.12f)*3), amount);
                }
                // Where the tidal mask fades out, both sides must fall back to
                // the same still water coverage, including a diagonal wet corner.
                byte wetBase=(byte)(Bilinear(a.BaseWater,b.BaseWater,c.BaseWater,d.BaseWater,u,v)+.5f);
                int nx=Slope(Bilinear(controls[6]-controls[4],controls[7]-controls[5],
                    controls[10]-controls[8],controls[11]-controls[9],u,v));
                int ny=Slope(Bilinear(controls[9]-controls[1],controls[10]-controls[2],
                    controls[13]-controls[5],controls[14]-controls[6],u,v));
                patch[j*(N+1)+i] = new Point(dist, weight, exposure,
                    (byte)(wall*255+.5f),wall>0 ? (byte)(Channel(tx,ty,level)*255+.5f) : (byte)0,wetBase,
                    (byte)(nx|(ny<<4)));
            }
        }
        return patch;
    }

    public void Build(GameWorld world)
    {
        for (var y = 0; y < _size; y++)
        for (var x = 0; x < _size; x++)
            if (world.TerrainAt(x, y) == TerrainType.Water) _cover[y * _size + x] = 1;
        foreach (int k in _walls)
            if (OpenWater(k%_size,k/_size,_levels[k])==0)
                _channels.Remove(k);
        _walls.RemoveWhere(k=>!_channels.ContainsKey(k));
        // 全图覆盖率已写完。每行只写自己的曲面，保留样条和噪声的原始计算顺序。
        var options = new System.Threading.Tasks.ParallelOptions
            { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount - 1, 1, 6) };
        System.Threading.Tasks.Parallel.For(0, _size, options, y =>
        {
            for (var x = 0; x < _size; x++)
            {
                var p = y * _size + x;
                bool mask=_channels.ContainsKey(p);
                if (!_shore[p] && _cover[p] == 0 && !mask) continue;
                var level = _levels[p];
                var a = Corner(x, y, level);
                var b = Corner(x+1, y, level);
                var c = Corner(x, y+1, level);
                var d = Corner(x+1, y+1, level);
                if (!mask && a.Weight + b.Weight + c.Weight + d.Weight + a.Wall+b.Wall+c.Wall+d.Wall == 0) continue;
                _patches[p] = Curve(x,y,level,a,b,c,d);
            }
        });
    }

    private static float Clamp(float x) => Math.Clamp(x, 0f, 1f);
    private static byte Blend(byte from, float to, float amount) =>
        (byte)Math.Clamp(float.Lerp(from, to, amount), 0, 255);

    // 在场景物件绘制前烘焙湿沙、潮痕和沙粒。按缩放画布的像素中心反投影，避免重复写边。
    // Adjacent cells must be distinguishable even after projection and downsampling.
    // Only shore tiles carry a nonzero tag. A period of 255 exceeds the maximum
    // same-level diamond overlap, with zero reserved for every other template.
    internal static ushort Owner(int x,int y)=>(ushort)(1+(x%255)+255*(y%255));

    public void Bake(IsoTileSurface surface, int x, int y, int sx, int sy, float scale, bool snow)
    {
        var patch = Patch(x, y);
        if (patch == null) return;
        var owners=surface.TileLabels;
        ushort owner=Owner(x,y);
        var left = Math.Max(surface.OffsetX, (int)(sx * scale));
        var right = Math.Min(surface.OffsetX + surface.Width, (int)MathF.Ceiling((sx + 60) * scale));
        var top = Math.Max(surface.OffsetY, (int)(sy * scale));
        var bottom = Math.Min(surface.OffsetY + surface.Height, (int)MathF.Ceiling((sy + 30) * scale));
        var pixels = surface.Pixels;
        for (var py = top; py < bottom; py++)
        for (var px = left; px < right; px++)
        {
            var dx = ((px + 0.5f) / scale - sx - 30) / 60;
            // The first TMP row is four pixels wide. Its centre lies at
            // y+1 in continuous diamond coordinates, as in UrbanSurface.ParkBank.
            var dy = ((py + 0.5f) / scale - sy + (owners==null?0:.5f)) / 30;
            var u = (dy + dx) * N;
            var v = (dy - dx) * N;
            int pixel=(py-surface.OffsetY)*surface.Width+px-surface.OffsetX;
            if(owners!=null)
            {
                if(owners[pixel]!=owner)continue;
                // At reduced scale the centre may fall just outside the winning diamond.
                u=Math.Clamp(u,0,MathF.BitDecrement((float)N));
                v=Math.Clamp(v,0,MathF.BitDecrement((float)N));
            }
            else if (u < 0 || v < 0 || u >= N || v >= N) continue;
            var i = (int)v * (N+1) + (int)u;
            var dist = Bilinear(patch[i].Distance, patch[i+1].Distance,
                patch[i+N+1].Distance, patch[i+N+2].Distance, u % 1, v % 1);
            if (dist < -1.08f) continue;
            var k = pixel;
            if (surface.HeightBuffer[k] != _levels[y * _size + x] * 15) continue;
            k *= 4;
            var grain = Hash(px, py);
            var drift = Noise(px, py * 2, 15);
            var bank = Noise(px + 142, py * 2, 32);
            var wet = Clamp(1.07f + (dist + 0.09f * drift + 0.13f * bank) * 2.22f);
            var tideMark = Clamp(1 - MathF.Abs(dist + 0.39f + 0.065f * drift + 0.11f * bank) * 17);
            var sand = 13 * grain + 10 * drift + 6 * Noise(px, py, 4)
                - tideMark * (19 + 13 * grain) + 6 * bank;
            // 零散砾石与贝壳沿上一次高潮线沉积，避免整条岸边出现整齐的黑边。
            if (drift + tideMark > 0.41f)
            {
                if (grain > 0.76f) sand -= 44;
                if (grain < -0.88f) sand += 40;
            }
            var influence = Bilinear(patch[i].Weight, patch[i+1].Weight,
                patch[i+N+1].Weight, patch[i+N+2].Weight, u % 1, v % 1);
            var cover = Clamp((1.08f + dist) * 2.6f) * Clamp(influence * (2.35f + drift * 0.6f));
            // Native plates are already dry on land. Dilate wet sand by signed coast
            // distance only, never by the boundary of a legacy shore template.
            var edge=Clamp((dist+.96f+.09f*bank+.06f*drift)*1.65f);
            cover*=edge*edge*(3-2*edge);
            var under = Clamp(dist * 3f);
            var r = float.Lerp(snow ? 164 : 149, snow ? 104 : 111, wet);
            var g = float.Lerp(snow ? 177 : 126, snow ? 119 : 96, wet);
            var b = float.Lerp(snow ? 193 : 93, snow ? 134 : 76, wet);
            pixels[k] = Blend(pixels[k], float.Lerp(r, 125, under) + sand, cover);
            pixels[k+1] = Blend(pixels[k+1], float.Lerp(g, 144, under) + sand, cover);
            pixels[k+2] = Blend(pixels[k+2], float.Lerp(b, 130, under) + sand, cover);
        }
    }
}
#endif
