#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

/// <summary>在原图已有的连续水域中选取海床，不写回水深、地形、海沟和舰船通行层。</summary>
public static class SkirmishOceanLayout
{
    public readonly record struct Site(int X, int Y, int Radius, int Basin);
    public static bool UseOptics(GraphicsQuality quality) => quality.Allows(QualityLevel.Medium);

    public static List<Site> Place(WaterDepthMap floor, bool[]? cells, int size, int limit,
                                  int minimumRadius, string basins, int seed=0, Func<int,int,bool>? freshwater=null)
    {
        var sites = new List<Site>();
        if (limit <= 0) return sites;
        var stages = new List<int>();
        // 组合图中也可能含沟洞或火山。按本局公共分类检查主图和所有子素材。
        bool Allowed(OceanRegion region)=>floor.Bands.AllowsBasin(region.Anchor) &&
            Array.TrueForAll(region.Parts,p=>floor.Bands.AllowsBasin(p.Art));
        foreach (string token in basins.Split(','))
            if (int.TryParse(token, out int id) && !stages.Contains(id) &&
                Array.Exists(OceanRegion.Installed, r => r.Anchor == id && Allowed(r))) stages.Add(id);
        if (stages.Count == 0) return sites;
        int offset=(int)((uint)seed%(uint)stages.Count);

        // 两次扫描得到到最近禁用格的曼哈顿距离。旋转到等距投影后它正是方形贴图的半径。
        // 整片地貌（含混合素材和边缘）只落在中水，避开桥面、水道、海沟和洞口。
        var room = new int[checked(size*size)];
        for (int y=1; y<size-1; y++)
        for (int x=1; x<size-1; x++)
        {
            int k=y*size+x;
            if (cells != null && !cells[k] || freshwater?.Invoke(x,y)==true) continue;
            WaterTile t=floor[x,y];
            if (t.Kind!=WaterKind.Coastal || t.Pond ||
                t.Bed!=Seabed.Sand || t.ChannelEdges != 0 ||
                floor.OpeningAt(x,y) != null) continue;
            room[k]=1+Math.Min(room[k-1],room[k-size]);
        }
        for (int y=size-2; y>0; y--)
        for (int x=size-2; x>0; x--)
        {
            int k=y*size+x;
            room[k]=Math.Min(room[k],1+Math.Min(room[k+1],room[k+size]));
        }

        // 1536 像素覆盖至多 24 个投影半格。按最大净空排布，重复载入与移动镜头不改变结果。
        const int maxRadius=12;
        while (sites.Count<limit)
        {
            int best=0;
            for (int k=1; k<room.Length; k++)
                if (room[k]>room[best]) best=k;
            int radius=Math.Min(maxRadius,room[best]-1);
            if (radius<minimumRadius || radius<1) break;
            int cx=best%size, cy=best/size;
            sites.Add(new Site(cx,cy,radius,stages[(offset+sites.Count)%stages.Count]));
            int pad=radius+maxRadius+1;
            for (int y=Math.Max(cy-pad,0); y<=Math.Min(cy+pad,size-1); y++)
            for (int x=Math.Max(cx-pad,0); x<=Math.Min(cx+pad,size-1); x++)
            {
                int clearance=Math.Abs(x-cx)+Math.Abs(y-cy)-radius;
                int k=y*size+x;
                room[k]=Math.Min(room[k],Math.Max(0,clearance));
            }
        }
        return sites;
    }
}

public sealed partial class Ra2Game
{
    private void StartSkirmishOcean()
    {
        var sites=SkirmishOceanLayout.Place(_waterDepth,_mapCells,_mapSize,MatchArt.OceanSites,
                                            MatchArt.OceanMinRadius,MatchArt.OceanBasins,MatchArt.Seed,
                                            _oceanMesh.Fresh==null ? null : (x,y)=>_oceanMesh.Fresh.Get(x,y).Active);
        _oceanMesh.PrepareSkirmishOcean(Renderer,sites,MatchArt.Climate,_temperateView?.Zones?.East);
    }
}

internal sealed partial class OceanMesh
{
    internal sealed partial class LabFloor
    {
        // 采用综合试验场的基础色图和同一张 1024×512 高程图，不载入试验场专用的地形、舰船或交互。
        internal static byte[] ReadCompactBasin(int id,bool enhanced,out bool useDepth, ShelfHabitats gardens,string climate,
            bool caustics)
        {
            useDepth=false;
            if (enhanced)
            {
                try
                {
                    var pixels=ReadMap(id,true,caustics,gardens,climate);
                    useDepth=true;
                    return pixels;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    Console.Error.WriteLine($"海床 {id} 无法加载高程，尝试基础色图，{ex.Message}");
                }
            }
            // 折射着色器约定下方保留 512 行高程。低档和缺少高程图时完全跳过这个采样区。
            var data=ReadBed(id,true,out int width);
            gardens.Basin(data,width,id,null,climate);
            return data;
        }
    }

    private sealed class MatchSea(string climate,int? snowEdge) : IDisposable
    {
        // Follow the linked ground atlases even on maps without a PolarSea.
        internal readonly int? SnowEdge=snowEdge;
        internal readonly bool Optics=SkirmishOceanLayout.UseOptics(GraphicsQuality.Active);
        internal readonly OceanOptics Style=OceanOptics.Config.Select(GraphicsQuality.Active,null,true);
        internal readonly Dictionary<int,(Texture Image,bool UseDepth)> Art=new();
        internal readonly List<SkirmishOceanLayout.Site> Sites=new();
        internal SeafloorVertex[] Vertices=[];
        internal readonly int[] Slots = new int[BatchSize];
        private readonly (float R,float G,float B) _shelf=climate switch
        {
            "sno" => (1,7,15), "des" => (-3,17,5), _ => (-5,12,8)
        };
        internal uint Surface(uint color,float depth,float cap,float storm)
        {
            // 窄河与小湖同样沿用岸距渐变，保留沙滩、水道和浪尖的原有明暗。
            float shelf=Smooth(depth*.42f)*(1-Smooth((depth-2)*.16f))*(1-Saturate(cap))*(1-.55f*storm);
            if (shelf>0)
                color=Pack((color&255)+shelf*_shelf.R,((color>>8)&255)+shelf*_shelf.G,(color>>16)+shelf*_shelf.B);
            return depth>3.6f ? LabFloor.Surface(color,Saturate((depth-4)*.043f),depth,cap) : color;
        }
        public void Dispose()
        {
            foreach (var art in Art.Values) art.Image.Dispose();
        }
    }

    private MatchSea? _matchSea;
    internal void ReleaseSkirmishOcean()
    {
        _gyre?.Dispose();
        _gyre=null;
        _matchSea?.Dispose();
        _matchSea=null;
    }
    internal void PrepareSkirmishOcean(SpriteRenderer renderer,List<SkirmishOceanLayout.Site> sites,string climate,int? snowEdge=null)
    {
        ReleaseSkirmishOcean();
        var sea=_matchSea=new MatchSea(climate,snowEdge);
        if (sites.Count==0) return;
        renderer.PrepareSeafloor();
        var missing=new HashSet<int>();
        // Compact sites stay inside the middle band. Only the depth-clipped
        // mesh may draw live reefs, while rocky sites keep their ridge layer.
        var gardens=ShelfHabitats.Capture(OceanOptics.Config) with {Reefs=0};
        foreach (var site in sites)
        {
            int stage=site.Basin;
            if (missing.Contains(stage)) continue;
            if (!sea.Art.ContainsKey(stage))
            {
                try
                {
                    var pixels=LabFloor.ReadCompactBasin(stage,sea.Optics,out bool useDepth,gardens,climate,
                        sea.Style.Caustics>0 && sea.Style.LagoonLight>0);
                    sea.Art.Add(stage,(Texture.FromTiledPixels(1536,768+512,pixels),useDepth));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    Console.Error.WriteLine($"遭遇战海床 {stage} 回退到基础水面，{ex.Message}");
                    missing.Add(stage);
                    continue;
                }
            }
            sea.Sites.Add(site);
        }
        if (sea.Sites.Count!=0) sea.Vertices=new SeafloorVertex[MaxPoints];
        Console.WriteLine($"遭遇战海床 {climate} {sea.Sites.Count} 处，复用 {sea.Art.Count} 套海底素材");
    }

    // 水面不再把每批顶点复制到数组开头。按 first 和 slot 读取该格顶点及屏幕深度，
    // 和综合试验场一样在水面之后、舰船与战争迷雾之前绘制。没有第二套地形或物理水深。
    private void DrawSkirmishFloor(SpriteRenderer renderer, MatchSea sea, int first, int count)
    {
        var waves=_patches[first].Sea;
        int n=_grid.Steps;
        uint time=(uint)(waves.Time*64f)&65535u;
        foreach (var site in sea.Sites)
        {
            var (image,useDepth)=sea.Art[site.Basin];
            // 先按绘制顺序收集索引。每个工作区间独占连续的输出顶点，不改变透明面顺序。
            int tiles=0;
            for (int slot=first; slot<first+count; slot++)
            {
                ref readonly var patch=ref _patches[slot];
                if (patch.Tile.Kind==WaterKind.Coastal && !patch.Tile.Pond &&
                    Math.Abs(patch.X-site.X)+Math.Abs(patch.Y-site.Y)<=site.Radius)
                    sea.Slots[tiles++]=slot;
            }
            if (tiles==0) continue;
            int perTile=_grid.VerticesPerTile;
            float inverse=1f/site.Radius, clarity=1-.34f*waves.Strength;
            void Fill(int tile)
            {
                int slot=sea.Slots[tile], k=slot*perTile, points=tile*perTile;
                ref readonly var patch=ref _patches[slot];
                int dx=patch.X-site.X,dy=patch.Y-site.Y;
                for (int j=0; j<=n; j++)
                for (int i=0; i<=n; i++,k++)
                {
                    ref readonly var p=ref _vertices[k];
                    float x=i/(float)n,y=j/(float)n;
                    float u=(dx-dy+x-y)*inverse,v=(dx+dy+x+y-1)*inverse;
                    float edge=Smooth((1-u*u-v*v)*2.15f);
                    float depth=patch.Tile.Depth(x,y);
                    float transmission=edge*Smooth((depth-1)*.55f)*clarity;
                    float foam=(p.FoamColor>>24)/255f;
                    uint opacity=Channel(transmission*(1-foam)*(p.Color>>24));
                    uint light=useDepth ? Channel(255*Saturate((depth-2)*.023f)) :
                        Channel(159+.74f*((p.Color>>8)&255));
                    sea.Vertices[points++]=new(p.X,p.Y,p.Z,.5f+.5f*u,.5f+.5f*v,time|(light<<16)|(opacity<<24));
                }
            }
            // 小批直接处理。投影线程已在 Flush 中汇合，复用同一并发上限。
            if (tiles*perTile < 16384 || Workers.MaxDegreeOfParallelism==1)
                for (int i=0; i<tiles; i++) Fill(i);
            else
                System.Threading.Tasks.Parallel.For(0,tiles,Workers,Fill);
            var optics=new SeafloorLight
            {
                Mode=new(useDepth?1:0,image.Width,site.Basin,0),
                Sun=new(SunStrength,0,0,waves.WindActivity),
                Optics=useDepth && sea.Style.Stage==2
                    ? new System.Numerics.Vector4(sea.Style.Refraction,sea.Style.Caustics,sea.Style.Shafts,sea.Style.Motes)
                        *sea.Style.LagoonLight : default
            };
            renderer.DrawLabSeabed(_grid,tiles,sea.Vertices,image,optics);
        }
    }
}
#endif
