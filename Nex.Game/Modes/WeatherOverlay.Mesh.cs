#if NEX_BETA
using System;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

/// <summary>没有坡面角点的地图，从相邻地格推导一张只供雨雪使用的连续高度网。</summary>
public static class WeatherSurfaceGrid
{
    // 少数原版运河里单个 2×2 水面模板沿用了上层陆地高度。仅修正被同一
    // 低水面从至少三侧包围的孤块。瀑布、堤岸和整片高位湖泊不参与。
    public static byte[]? WaterProjection(GameWorld world)
    {
        if (world.TileLevels is not { } levels) return null;
        byte[]? result = null;
        int w = world.Width;
        bool Water(int x,int y) => world.IsInside(x,y) && world.TerrainAt(x,y) == TerrainType.Water;
        for (int y=0; y<world.Height-1; y++)
        for (int x=0; x<w-1; x++)
        {
            int k=y*w+x, h=levels[k];
            if (h<2 || !Water(x,y) || !Water(x+1,y) || !Water(x,y+1) || !Water(x+1,y+1) ||
                levels[k+1]!=h || levels[k+w]!=h || levels[k+w+1]!=h) continue;
            int low=-1, sides=0;
            bool conflict=false;
            void Side(int a,int b,int dx,int dy)
            {
                int adjacent=0;
                for(int i=0;i<2;i++,a+=dx,b+=dy)
                {
                    if(!Water(a,b)) continue;
                    int z=levels[b*w+a];
                    if(z>h-2 || (low>=0 && low!=z)) conflict=true;
                    low=z;
                    adjacent++;
                }
                if(adjacent==2) sides++;
            }
            Side(x,y-1,1,0); Side(x,y+2,1,0);
            Side(x-1,y,0,1); Side(x+2,y,0,1);
            if(conflict || sides<3) continue;
            result ??= (byte[])levels.Clone();
            result[k]=result[k+1]=result[k+w]=result[k+w+1]=(byte)low;
        }
        return result;
    }

    // 对每个共用角点，沿投影射线检查前方更高的水面。奇数级穿过格心，
    // 偶数级穿过四格共角。只裁掉确实被水面遮住的雨雪，不削平陆地。
    public static bool WaterInFront(GameWorld world, byte[]? display, int x, int y, int z, int maximum)
    {
        bool At(int a,int b,int level) => world.IsInside(a,b) &&
            (display != null ? display[b*world.Width+a] : world.LevelAt(a,b)) == level &&
            world.TerrainAt(a,b) == TerrainType.Water;
        for (int h=z+1; h<=maximum; h+=2)
        {
            int d=(h-z)/2, i=x+d, j=y+d;
            if (i>=world.Width || j>=world.Height) break;
            if (At(i,j,h)) return true;
            if (h<maximum && (At(i,j,h+1) || At(i+1,j,h+1) || At(i,j+1,h+1) || At(i+1,j+1,h+1)))
                return true;
        }
        return false;
    }

    public static byte[,] FromLevels(GameWorld world, bool[]? cells, byte[]? display = null)
    {
        int width=world.Width, height=world.Height;
        var z=new byte[width+1,height+1];
        if (world.TileLevels == null) return z;

        bool Valid(int x,int y) => world.IsInside(x,y) && (cells == null || cells[y*width+x]);
        for (int y=0; y<=height; y++)
        for (int x=0; x<=width; x++)
        {
            // 一条边的两端始终取同一对顶点。水边锁定到水面，地图外的空格不计入平均。
            int sum=0, n=0, water=-1;
            for (int j=y-1;j<=y;j++)
            for (int i=x-1;i<=x;i++)
            {
                if (!Valid(i,j)) continue;
                int level=display == null ? world.LevelAt(i,j) : display[j*width+i];
                if (world.TerrainAt(i,j)==TerrainType.Water) water=level;
                sum+=level;
                n++;
            }
            if (n==0) continue;
            int value=water>=0 ? water : (sum+n/2)/n;
            // 沿同一条屏幕竖线，底点必须低于顶点，防止高差较大时三角形翻折、叠色。
            if (Valid(x-1,y-1)) value=Math.Min(value, z[x-1,y-1]+1);
            z[x,y]=(byte)value;
        }
        return z;
    }
}

internal sealed partial class WeatherOverlay
{
    // 一帧只生成一次可见地表。三层雪和融雪水共用几何、纹理坐标和岸边遮罩。
    public byte[]? WaterLevels { get; set; }
    internal Shoreline? Banks
    {
        get;
        set
        {
            if (!ReferenceEquals(field, value))
            {
                _labMaterial = null;
                _surfaceView = null;
                _landBlocks = null;
            }
            field = value;
        }
    }
    public float ShoreSnow => _cover;
    public float ShoreRain => _rainPower;
    public bool[]? PavedSurface {get;set;}
    public WeatherLabSurface? LabSurface
    {
        get;
        set
        {
            if (!ReferenceEquals(field, value))
            {
                _labMaterial = null;
                _surfaceView = null;
            }
            field = value;
        }
    }
    private int[] _cornerIndex = [], _surfaceFaces = [];
    private float[] _surfaceXY = [], _snowUV = [], _waterUV = [], _snowWeight = [], _wetWeight = [];
    private uint[] _surfaceColor = [];
    private int _surfaceVertices, _surfaceIndices;
    // 综合试验场同一张静态坡面上只缓存角点材质。位置、降水强度、积雪阶段仍逐帧计算。
    private readonly record struct CornerMaterial(uint Color, float Snow, float Wet);
    private CornerMaterial[]? _labMaterial;
    // 综合试验场的水陆分界随地图固定。每行按 32 格懒建掩码，最高位记录是否已计算。
    private ulong[]? _landBlocks;
    private float _meshAmount = -1;
    private bool _meshWet;
    private uint LandMask(GameWorld world, bool[]? cells, int start, int y, int stride)
    {
        ref ulong entry = ref _landBlocks![y*stride + (start>>5)];
        if (entry == 0)
        {
            ulong bits = 1UL << 63;
            for (int x = start; x < Math.Min(start+32,world.Width); x++)
                if ((cells == null || cells[y*world.Width+x]) && world.TerrainAt(x,y) != TerrainType.Water)
                    bits |= 1UL << (x-start);
            entry = bits;
        }
        return unchecked((uint)entry);
    }


    private void BuildSurface(GameWorld world, bool[]? cells, byte[,] corners,
        int x0, int y0, int x1, int y1, int width, int height, float dx, float dy)
    {
        int stride = x1 - x0 + 1, slots = stride * (y1 - y0 + 1);
        _meshAmount = -1;
        int blocks = (world.Width+31)/32;
        bool fixedMap = LabSurface is { IsEarth:false } && ReferenceEquals(cells,_cells);
        if (fixedMap && (_landBlocks == null || !ReferenceEquals(_viewCorners,corners)))
            _landBlocks = new ulong[world.Height * blocks];
        if (!ReferenceEquals(_viewCorners, corners) || PavedSurface != null)
            _labMaterial = null;
        if (LabSurface is { IsEarth: false } && PavedSurface == null)
            _labMaterial ??= new CornerMaterial[corners.Length];
        int materialStride = corners.GetLength(0);
        if (_cornerIndex.Length < slots)
        {
            int size = Math.Max(slots, _cornerIndex.Length * 2);
            _cornerIndex = new int[size];
            _surfaceFaces = new int[size * 6];
        }
        Array.Fill(_cornerIndex, -1, 0, slots);
        _surfaceVertices = _surfaceIndices = 0;
        int capacity = slots;
        if (_surfaceColor.Length < capacity)
        {
            int size = Math.Max(capacity, _surfaceColor.Length * 2);
            _surfaceXY = new float[size * 2];
            _snowUV = new float[size * 2];
            _waterUV = new float[size * 2];
            _surfaceColor = new uint[size];
            _snowWeight = new float[size];
            _wetWeight = new float[size];
        }

        // 每个格点只有一个屏幕位置。雪纹按投影位置采样，坡面缩短时不会把雪斑挤成三角形。
        int Corner(int x, int y)
        {
            int slot = (y-y0)*stride + x-x0;
            int vertex = _cornerIndex[slot];
            if (vertex >= 0) return vertex;
            int z = corners[x,y];
            float sy = _originY + (x+y-z)*dy;
            _cornerIndex[slot] = vertex = _surfaceVertices++;
            int p = vertex*2;
            _surfaceXY[p] = _originX + (x-y+1)*dx;
            _surfaceXY[p+1] = sy;
            _snowUV[p] = (x-.5f*z)/SnowTiles;
            _snowUV[p+1] = (y-.5f*z)/SnowTiles;
            _waterUV[p] = x/(float)Tiles;
            _waterUV[p+1] = y/(float)Tiles;

            int key = y * materialStride + x;
            if (_labMaterial != null && _labMaterial[key].Color != 0)
            {
                var baked = _labMaterial[key];
                _surfaceColor[vertex] = baked.Color;
                _snowWeight[vertex] = baked.Snow;
                _wetWeight[vertex] = baked.Wet;
                return vertex;
            }

            // 临水角点淡出，雪和湿痕不沿菱形边界切入水中。
            float weight = 1;
            int paved=0;
            for (int j = y-1; j <= y; j++)
            for (int i = x-1; i <= x; i++)
            {
                if (!world.IsInside(i,j) || (cells != null && !cells[j*world.Width+i])) continue;
                if (PavedSurface is {} paving && j*world.Width+i<paving.Length && paving[j*world.Width+i]) paved++;
                var terrain = world.TerrainAt(i,j);
                if (terrain == TerrainType.Water) weight = 0;
                else if (terrain == TerrainType.Rock) weight = Math.Min(weight, .55f);
            }
            if (weight>0 && LabSurface == null && WeatherSurfaceGrid.WaterInFront(world,WaterLevels,x,y,z,_maxLevel))
                weight=0;
            if (weight>0 && Banks != null)
                weight*=1-Banks.WetCorner(x,y);
            // 保留坡向受光。三层积雪和融水共用色值，逐帧只覆盖透明度。
            float shade = 0, retention = 1;
            if (LabSurface != null)
            {
                var profile = LabSurface.Profile((x-y)*30,(x+y-z-1)*15);
                shade = profile.W;
                // 陡壁存雪较少，坡顶与坡脚留白。沿共用顶点插值，避免在雪下显出格线。
                float steep = Math.Clamp((profile.Y-.115f)*4.2f - MathF.Abs(profile.Z)*.08f,0,1);
                float rockLoss=.74f*steep*steep*(3-2*steep);
                if (LabSurface.IsEarth || (x-y)*30<WeatherLabSurface.DesertEdge)
                {
                    // 沙丘不沿原岩壁的级差漏雪。
                    var dune=LabSurface.Dune((x-y)*30,(x+y-z-1)*15,profile.X);
                    shade=float.Lerp(shade,dune.Z,dune.X);
                    rockLoss*=1-dune.X;
                }
                retention -= rockLoss;
            }
            uint light = (uint)Math.Clamp(255.5f+shade*165,0,255);
            _surfaceColor[vertex] = light*0x010101u;
            // 外圈按附近水格比例收薄，水格的共享边始终为零。
            float bank=1f;
            if (weight>0)
            {
                int near=0;
                for (int j=y-2;j<=y+1;j++)
                for (int i=x-2;i<=x+1;i++)
                {
                    if ((i==x-1 || i==x) && (j==y-1 || j==y)) continue;
                    if (world.IsInside(i,j) && (cells == null || cells[j*world.Width+i]) &&
                        world.TerrainAt(i,j)==TerrainType.Water) near++;
                }
                bank=1f-MathF.Min(.62f, near*.115f);
            }
            _snowWeight[vertex] = weight * bank * retention * (.88f + .12f*Field(x/256f,y/256f,32));
            _wetWeight[vertex] = weight * (.71f + .41f*Field(x/256f,y/256f,64));
            if (TemperatePack.Fourth)
            {
                // 铺装路面更快露底，松散河岸渗水变暗。仍按共用顶点插值，避免雪层露格。
                _snowWeight[vertex] *= 1-.055f*paved;
                _wetWeight[vertex] *= 1+.42f*(1-bank)+.047f*paved;
            }
            if (_labMaterial != null)
                _labMaterial[key] = new(_surfaceColor[vertex], _snowWeight[vertex], _wetWeight[vertex]);
            return vertex;
        }

        int minDiagonal = (int)MathF.Floor(-_originX/dx)-3;
        int maxDiagonal = (int)MathF.Ceiling((width-_originX)/dx)+2;
        for (int y = y0; y < y1; y++)
        {
            int leftEdge = Math.Max(x0,y+minDiagonal), rightEdge = Math.Min(x1,y+maxDiagonal);
            for (int x = leftEdge; x < rightEdge; x++)
            {
                if (fixedMap)
                {
                    uint bits = LandMask(world,cells,x & ~31,y,blocks) >> (x & 31);
                    if (bits == 0) { x |= 31; continue; }
                    x += System.Numerics.BitOperations.TrailingZeroCount(bits);
                    if (x >= rightEdge) break;
                }
                float sx = _originX + (x-y)*dx;
                if (sx > width || sx+2*dx < 0 || !ObservedTile(x,y)) continue;
                if (!fixedMap && ((cells != null && !cells[y*world.Width+x]) ||
                    world.TerrainAt(x,y) == TerrainType.Water)) continue;
                // 只剔除四个顶点都在视口上方或下方的地块，不能按单格基准高度裁斜坡。
                int depth=x+y;
                int top=depth-corners[x,y], bottom=depth+2-corners[x+1,y+1];
                int right=depth+1-corners[x+1,y], left=depth+1-corners[x,y+1];
                if (_originY+Math.Min(top,Math.Min(left,right))*dy>height ||
                    _originY+Math.Max(bottom,Math.Max(left,right))*dy<0) continue;
                int a = Corner(x,y), b = Corner(x+1,y);
                int c = Corner(x+1,y+1), d = Corner(x,y+1);
                // 以顶部到底部为对角线。限坡后两点的投影高度至少相差半格，两片三角形均不翻面。
                _surfaceFaces[_surfaceIndices++] = a;
                _surfaceFaces[_surfaceIndices++] = b;
                _surfaceFaces[_surfaceIndices++] = c;
                _surfaceFaces[_surfaceIndices++] = a;
                _surfaceFaces[_surfaceIndices++] = c;
                _surfaceFaces[_surfaceIndices++] = d;
            }
        }
    }

    private void DrawLayer(SpriteRenderer renderer, Texture texture, float amount, bool wet)
    {
        if (_surfaceIndices == 0) return;
        var weights = wet ? _wetWeight : _snowWeight;
        if (_meshAmount != amount || _meshWet != wet)
        {
            for (int i=0; i<_surfaceVertices; i++)
            {
                uint opacity = (uint)Math.Clamp(amount * weights[i] * 255f + .5f, 0, 255);
                _surfaceColor[i] = (_surfaceColor[i] & 0xffffffu) | (opacity << 24);
            }
            _meshAmount = amount;
            _meshWet = wet;
        }
        renderer.DrawColoredMesh(_surfaceXY, _surfaceColor, _surfaceFaces, _surfaceIndices,
            texture, wet ? _waterUV : _snowUV);
    }
}
#endif
