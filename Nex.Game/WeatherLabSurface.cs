#if NEX_BETA
using System;
using System.Numerics;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine.Formats;
using System.Threading.Tasks;
using Nex.Engine.Rendering;
using static System.Math;

namespace Nex.App;

/// <summary>综合试验场的连续地表。底图和各级高清块都按同一个投影原点采样，
/// 与瓦片、坡面模板和缓存块的边缘无关。分量依次为沙、植被、裸土、海水。</summary>
public sealed class WeatherLabSurface
{
    private const int Margin = 20;
    private readonly int Stride,Offset,center;
    private readonly SurfaceLayer field;
    private readonly SurfaceLayer? climate;
    // Use a shared 32-sample span for each uniform run. This preserves the exact values
    // at coasts and ramps without allocating a full vector per ocean or flatland sample.
    private sealed class SurfaceLayer
    {
        private const int Shift=5, Length=1<<Shift;
        private readonly int[] starts;
        private readonly Vector4[] values;
        public SurfaceLayer(Vector4[] src)
        {
            starts=new int[(src.Length+Length-1)>>Shift];
            int used=0;
            var uniform=new Dictionary<Vector4,int>();
            for(int page=0; page<starts.Length; ++page)
            {
                int offset=page<<Shift, count=Min(Length,src.Length-offset);
                var span=src.AsSpan(offset,count);
                if(count==Length && !span.ContainsAnyExcept(span[0]))
                {
                    if(uniform.TryGetValue(span[0],out int previous))
                    {
                        starts[page]=previous;
                        continue;
                    }
                    uniform.Add(span[0],used);
                }
                starts[page]=used;
                span.CopyTo(src.AsSpan(used,count));
                used+=count;
            }
            values=src[..used];
        }
        public Vector4 this[int index] => values[starts[index>>Shift]+(index&(Length-1))];
    }
    internal float CastOpacity { get; init; } = 1f;
    internal bool IsEarth => climate!=null;

    private static float Smooth(double a, double b, double value)
    {
        double t = Clamp((value-a)/(b-a), 0, 1);
        return (float)(t*t*(3-2*t));
    }

    internal byte[,]? Corners { get; }
    public CliffPlateau[] Plateaus { get; init; } = [];
    // 依次为投影升高量、露岩坡度、坡肩曲率和漫反射明暗。
    private readonly SurfaceLayer relief;

    public WeatherLabSurface(byte[,]? corners = null,EarthMap? earth=null, MapFile? map=null, TileSetCatalog? desert=null)
    {
        center=earth==null ? WeatherLabMap.Center : EarthMap.Center;
        Stride=2*center+1+2*Margin;
        Offset=center+Margin;
        var ground=new Vector4[Stride*Stride];
        Corners = corners;
        if (earth!=null)
        {
            var zones=new Vector4[ground.Length];
            if(corners!=null)BuildEarth(earth,ground,zones);
            climate=new SurfaceLayer(zones);
            field=new SurfaceLayer(ground);
            // BuildEarth has finished. Reuse the dense input for projected elevation.
            if (corners==null) relief=field; // Both layers contain only zeros in this case.
            else
            {
                Array.Clear(ground);
                BuildRelief(corners,ground);
                relief=new SurfaceLayer(ground);
            }
            return;
        }
        if (corners != null) (rockThreshold,duneThreshold) = DesertThresholds(corners,map,desert);
        var projected=new Vector4[ground.Length];
        if (corners!=null) BuildRelief(corners,projected);
        relief=new SurfaceLayer(projected);
        // 海滩按真实岸距渐变；内陆用生成地图时的连续值，保留草、土和浅沙之间的中间色。
        Parallel.For(0, Stride, j =>
        {
            int v = j-Offset;
            for (int i=0; i<Stride; i++)
            {
                int u = i-Offset;
                double d = WeatherLabMap.Ground(u,v);
                double x = WeatherLabMap.Center + (u+v)*.5;
                double y = WeatherLabMap.Center + (v-u)*.5;
                double patch = WeatherLabMap.Patch(x,y);
                double ripple = .14*Sin(.36*u + .29*v) + .10*Cos(.49*v - .18*u);
                double dry = patch + ripple;
                float beach = 1-Smooth(.4, PlantingMap.BeachEnd, PlantingMap.ShoreDistance(d,patch));
                float sand = Max(beach, .80f*Smooth(.72, 1.95, dry));
                float earth = Smooth(.05, 1.28, dry);
                float green = 1-Smooth(-1.65, -.12, dry);
                // 绿洲外围留一圈较深的湿地。
                if (u < WeatherLabMap.West && d < 9)
                    green = Max(green, (1-beach)*(1-Smooth(4,9,d)));
                ground[j*Stride+i] = new(sand, green, earth, 1-Smooth(-1,0,d));
            }
        });
        field=new SurfaceLayer(ground);
    }

    // 地理分区沿海岸、海拔和植被变化。冰盖、湿地和雨林在基础三套材质上叠加。
    private void BuildEarth(EarthMap earth,Vector4[] field,Vector4[] climate)
    {
        Parallel.For(0,Stride,j=>{
            for (int i=0;i<Stride;i++)
            {
                int k=j*Stride+i,u=i-Offset,v=j-Offset;
                var b=earth.At(u,v);
                if (EarthMap.Water(b)) { field[k]=new(0,0,0,1); continue; }
                float patch=(float)WeatherLabMap.Patch(center+(u+v)*.5,center+(v-u)*.5);
                field[k]=b switch
                {
                    EarthMap.Biome.Forest or EarthMap.Biome.Marsh=>new(0,.92f,.22f*Smooth(0,1.8,patch),0),
                    EarthMap.Biome.Steppe=>new(.28f,0,.65f+.14f*patch,0),
                    EarthMap.Biome.Desert=>new(.58f+.15f*patch,0,.35f,0),
                    EarthMap.Biome.Ice=>new(0,0,0,0),
                    _=>new(.35f*Smooth(1,2,patch),1-Smooth(-1,.1,patch),.82f*Smooth(.1,1.6,patch),0)
                };
                climate[k]=b switch
                {
                    EarthMap.Biome.Desert=>new(1,0,0,0),
                    EarthMap.Biome.Snow=>new(0,1,0,0),
                    EarthMap.Biome.Ice=>new(0,1,1,0),
                    EarthMap.Biome.Marsh=>new(0,0,0,1),
                    EarthMap.Biome.Forest=>new(0,0,0,-1),
                    _=>default
                };
            }
        });
        // 分离滤波避免气候边界出现方格。海岸处只平均陆地，防止出现一圈温带草。
        var temp=new Vector4[field.Length];
        for(int pass=0;pass<3;pass++)
        {
            for(int k=Stride;k<field.Length-Stride;k++)
            {
                int step=pass==1?Stride:1;
                int a=k-step,b=k+step;
                float wa=1-field[a].W,wb=1-field[b].W;
                temp[k]=(climate[k]*2+climate[a]*wa+climate[b]*wb)/(2+wa+wb);
            }
            Array.Copy(temp,climate,temp.Length);
        }
    }

    internal Vector4 Climate(float px,float py)=>Sample(climate!,px,py);
    internal static Vector3 BiomeColor(Vector3 c,Vector4 biome,float vein,float grain)
    {
        if (biome.Z>0)
        {
            float frost=Smooth(.05,.6,Abs(vein));
            float seam=1-Smooth(.004,.055,Abs(vein-.26f));
            var ice=new Vector3(181,212,229)+new Vector3(52,29,18)*frost+new Vector3(8*grain)
                -new Vector3(39,24,13)*seam;
            c=Vector3.Lerp(c,ice,.70f*biome.Z);
        }
        if (biome.W<0) c*=Vector3.Lerp(Vector3.One,new(.76f,1.12f,.91f),-biome.W);
        if (biome.W>0)
        {
            var mud=c*new Vector3(.75f,.91f,.82f);
            var pool=new Vector3(51,86,83)+new Vector3(grain*13);
            c=Vector3.Lerp(c,Vector3.Lerp(mud,pool,Smooth(.035,.27,vein)),biome.W);
        }
        return c;
    }

    // 同一投影列中的顶点从北到南依次排列，限坡后间距始终为 1~3 个半格。
    // 先按真实高度落到屏幕，再从相邻列求法线。各剧场之间共用这一张明暗图。
    private void BuildRelief(byte[,] corners,Vector4[] relief)
    {
        var elevation = new float[relief.Length];
        for (int u=-(center+1); u<=(center+1); u++)
        for (int x=Max(0,u), y=x-u; x<(2*center+1) && y<(2*center+1); x++,y++)
        {
            int a=corners[x,y], c=corners[x+1,y+1];
            if (a==0 && c==0) continue;
            int row=x+y-1-2*center-a+Offset;
            int span=2+a-c;
            for (int j=0; j<=span; j++)
                elevation[(row+j)*Stride+u+Offset]=float.Lerp(a,c,j/(float)span);
        }

        // 对高程而非地表纹理低通，平滑一级台阶，保留草、土、沙和雪各自的细节。
        var smooth = new float[relief.Length];
        for (int k=1; k<elevation.Length-1; k++)
            smooth[k]=(elevation[k-1]+2*elevation[k]+elevation[k+1])*.25f;
        for (int k=Stride; k<elevation.Length-Stride; k++)
            elevation[k]=(smooth[k-Stride]+2*smooth[k]+smooth[k+Stride])*.25f;
        // 同方向相邻两段都升一级时，压掉中间的岩沿。只修改露岩和坡肩，
        // 保留真实高程、坡向受光及坡脚，远景、高清地形和积雪共用这一判断。
        Array.Clear(smooth);
        MarkLongRamps(corners,smooth);
        for (int k=Stride; k<relief.Length-Stride; k++)
        {
            float right=(elevation[k+1]-elevation[k-1])*.5f;
            float down=(elevation[k+Stride]-elevation[k-Stride])*.5f;
            // 还原等距投影的纵向压缩。左上方来光，背坡保留环境光。
            float z=Max(.35f,1+down);
            float light=(z+.72f*right+.84f*down)/MathF.Sqrt(z*z+right*right+down*down);
            float grade=MathF.Sqrt(right*right+down*down)/z;
            float crest=4*elevation[k]-elevation[k-1]-elevation[k+1]-elevation[k-Stride]-elevation[k+Stride];
            float rock=1-smooth[k];
            int u=k%Stride-Offset;
            if (climate!=null) rock*=1-.88f*climate[k].X;
            else if (u<=WeatherLabMap.West && grade>0)
                rock*=RockCoverage(30*u,15*(k/Stride-Offset+2*center));
            relief[k]=new(15*elevation[k],grade*rock,crest*rock,Clamp((light-1)*.42f,-.16f,.13f));
        }
    }

    private void MarkLongRamps(byte[,] h,float[] mask)
    {
        for (int y=1;y<(2*center+1);y++)
        for (int x=1;x<(2*center+1);x++)
        {
            if (!WeatherLabMap.OnLongRamp(h,x,y)) continue;
            int z=h[x,y];
            if (Abs(x-y)>(center+1) || Abs(x+y-1-2*center)>(center+1)+1) continue;
            int origin=(x+y-1-2*center-z+Offset)*Stride+x-y+Offset;
            // 以共用角点为中心柔化接合处，纵向覆盖前坡展开后的三个半格。
            for (int dy=-4;dy<=4;dy++)
            for (int dx=-2;dx<=2;dx++)
            {
                int k=origin+dy*Stride+dx;
                mask[k]=Max(mask[k],1-Smooth(.2,1,dx*dx/6.25+dy*dy/20.25));
            }
        }
    }

    // 沙漠内只让少量坡地露岩，小沙丘之间保留大片裸沙缓坡。
    private readonly float rockThreshold = float.NegativeInfinity;
    internal const int DesertEdge = WeatherLabMap.West*30;
    private readonly float duneThreshold = float.PositiveInfinity;

    private static float DuneScore(float x, float y)
    {
        float u=x/30, v=y/15-2*WeatherLabMap.Center;
        return (MathF.Sin(.093f*u+.048f*v+1.17f*MathF.Sin(v*.087f))
            + .78f*MathF.Cos(.132f*v-.057f*u) + .51f*MathF.Sin(.171f*u+.127f*v)
            + .24f*MathF.Cos(.28f*u-.19f*v)) * Smooth(0,6,WeatherLabMap.West-u);
    }

    private static (float Rock,float Sand) DesertThresholds(byte[,] corners,MapFile? map,TileSetCatalog? desert)
    {
        const float rockShare = .10f, duneShare = .30f;
        var scores = new List<float>();
        for (int row=0; row<WeatherLabMap.Size; row++)
        for (int col=0; col<=WeatherLabMap.Center+WeatherLabMap.West; col++)
        {
            int x=row+(col+1)/2, y=row+WeatherLabMap.Center-col/2;
            var slope=WeatherLabSlope.At(corners,x,y);
            // 崖下的连续网格只为投影和天气打底，不能占用沙丘配额。
            if (slope.Mask!=0 && (map==null || desert==null ||
                (desert.TryResolveTile(map.Tiles[row*WeatherLabMap.WorldSize+col].TileIndex,out int set,out _) && set==desert.RampBase)))
                scores.Add(DuneScore((x-y)*30,(x+y-(slope.Top+slope.Bottom)*.5f)*15));
        }
        int count=(int)MathF.Round(scores.Count*duneShare);
        if (count==0) return (float.NegativeInfinity,float.PositiveInfinity);
        scores.Sort();
        return (scores[(int)(scores.Count*rockShare)],scores[^count]);
    }

    public float RockCoverage(float px,float py)
        => px>=DesertEdge ? 0 : Smooth(-.26,.26,rockThreshold-DuneScore(px,py));

    // 在真实坡面中心采样，与地表绘制共用同一条沙丘边界。
    public FoundationKind FoundationAt(int x, int y, bool desert)
    {
        if (Corners == null) return FoundationKind.Flat;
        var slope = WeatherLabSlope.At(Corners, x, y);
        if (slope.Mask == 0) return FoundationKind.Flat;
        foreach(var site in Plateaus)
            if(site.OnRamp(x,y)) return FoundationKind.Slope;
        return desert && DuneCoverage((x-y)*30, (x+y-(slope.Top+slope.Bottom)*.5f)*15) >= .5f
            ? FoundationKind.Dune : FoundationKind.Slope;
    }

    public float DuneCoverage(float px,float py)
        => IsEarth ? Climate(px,py).X*Smooth(.35,1.1,MathF.Sin(.003f*px+.005f*py)+.68f*MathF.Cos(.009f*px-.003f*py)) :
           px>=DesertEdge ? 0 : Smooth(-.34,.34,DuneScore(px,py)-duneThreshold);

    // 与地图沙漠起伏同向的弧形沙脊。迎风面长、背风面短，脊线两侧平滑收坡。
    // 各分量为沙区权重、细沙厚度、受光和纹理的垂直位移。
    internal Vector4 Dune(float px,float py,float lift)
    {
        if (!IsEarth && lift<=0) return default;
        float weight=DuneCoverage(px,py);
        if (weight<=0) return default;
        float u=px/30, v=py/15-2*center+2;
        float hill=.025f*u+.115f*v+1.6f*MathF.Sin((v-u)*.024f);
        float bow=MathF.Sin(.41f*u+.083f*v+.85f*MathF.Sin(.15f*v-.25f*u));
        float phase=6.4f*(hill-MathF.PI/2)+1.33f*bow+.38f*MathF.Sin(.61f*u-.15f*v);
        const float wind=4.08f, lee=MathF.Tau-wind;
        float distance=phase-MathF.Tau*MathF.Floor((phase+wind)/MathF.Tau);
        float side=Smooth(-.072,.072,distance);
        float rise=Max(0,1-Abs(distance)/(distance<0 ? wind : lee));
        float depth=(IsEarth ? .9f : Smooth(0,14,lift))*(.72f+.28f*bow);
        float height=rise*rise*(.78f+.22f*bow);
        float light=rise*float.Lerp(.164f,-.245f,side)*(.84f+.16f*bow)
            + .115f*(1-Smooth(0,.073,Abs(distance+.036f)));
        return new(weight,depth*(.68f+.32f*height),depth*light,depth*4.5f*height);
    }

    internal static Vector3 SandMaterial(Vector3 soil,Vector3 sand,Vector4 dune)
    {
        var fine=Vector3.Lerp(sand,new Vector3(211,164,110),.62f);
        var color=Vector3.Lerp(soil,fine,dune.Y);
        return color*(1+dune.Z)+new Vector3(5,-6,-9)*Abs(dune.Z);
    }

    public Vector4 At(float px, float py) => At(px,py,out _);

    public Vector4 At(float px, float py, out float shade)
    {
        var terrain=Profile(px,py);
        shade=terrain.W;
        if (IsEarth || px<DesertEdge)
        {
            var dune=Dune(px,py,terrain.X);
            shade=float.Lerp(shade,dune.Z,dune.X);
        }
        return Material(px,py+terrain.X);
    }

    internal Vector4 Profile(float px,float py) => Sample(relief,px,py);
    internal Vector4 Material(float px,float py) => Sample(field,px,py);

    private Vector4 Sample(SurfaceLayer data,float px,float py)
    {
        float x = Clamp(px/30f + Offset, 0, Stride-2);
        float y = Clamp(py/15f - 2*center + Offset, 0, Stride-2);
        int i = (int)x, j = (int)y, k = j*Stride+i;
        return Vector4.Lerp(Vector4.Lerp(data[k],data[k+1],x-i),
            Vector4.Lerp(data[k+Stride],data[k+Stride+1],x-i),y-j);
    }

    // 远距底图也先混合地表。高速拖动、跳转镜头或停用高清层时，仍沿用同一条边界。
    internal void PaintBase(IsoTileSurface surface, float scale, int originX, int originY,
        TemperateHd.Transition? zones, IReadOnlyList<MapTileEntry> tiles)
    {
        // 使用高清纹理的低分辨率版本。关闭高清包时，仍按同样的权重混合各材质的平均色。
        Vector3[][] fallback = [
            [new(169,136,106),new(133,117,82),new(148,117,90),new(166,133,103),new(137,109,87)],
            [new(85,85,55),new(71,81,47),new(96,86,65),new(155,135,114),new(109,99,85)],
            [new(148,160,179),new(119,127,136),new(148,159,176),new(135,149,168),new(102,117,138)]
        ];
        var colors = zones == null ? fallback : new[] {
            zones.Desert.Preview(), zones.Meadow.Preview(), zones.Snow.Preview()
        };
        static Vector3 Mix(Vector4 m, Vector3[] c, int k, float exposure)
        {
            var soil=Vector3.Lerp(Vector3.Lerp(Vector3.Lerp(c[k],c[k+1],m.Y),c[k+2],m.Z),c[k+3],m.X);
            return Vector3.Lerp(soil,c[k+4],exposure);
        }
        var pixels = surface.Pixels;
        // 底图的 TMP 在缩放前可能有透明空洞。只补齐坡面内部，边界使用和高清层相同的投影。
        if (Corners != null)
        foreach (var tile in tiles)
        {
            var slope = WeatherLabSlope.At(Corners,tile.X,tile.Y);
            if (slope.Mask==0) continue;
            int left=originX+(tile.X-tile.Y)*30-30, top=originY+(tile.X+tile.Y)*15-15;
            int first=Max(surface.OffsetX,(int)Ceiling(left*scale-.5f));
            int last=Min(surface.OffsetX+surface.Width,(int)Ceiling((left+60)*scale-.5f));
            for (int col=first; col<last; col++)
            {
                var (a,b)=slope.Column(Clamp((int)((col+.5f)/scale-left),0,59));
                int start=Max(surface.OffsetY,(int)Ceiling((top+a)*scale-.5f));
                int end=Min(surface.OffsetY+surface.Height,(int)Ceiling((top+b)*scale-.5f));
                for (int row=start; row<end; row++)
                    pixels[((row-surface.OffsetY)*surface.Width+col-surface.OffsetX)*4+3]=255;
            }
        }
        Parallel.For(0, surface.Height, row =>
        {
            float py = (row+surface.OffsetY+.5f)/scale-originY;
            for (int col=0; col<surface.Width; col++)
            {
                int p = (row*surface.Width+col)*4;
                if (pixels[p+3]==0) continue;
                float px = (col+surface.OffsetX+.5f)/scale-originX;
                var profile = Profile(px,py);
                float shade = profile.W;
                float groundY = py+profile.X;
                var m = Material(px,groundY);
                if (m.W>=1) continue;
                float exposure = Clamp((profile.Y-.13f)*2.5f-profile.Z*.18f,0,.62f);
                int k = zones == null ? 0 : 5*((((int)px>>2)&127)+128*(((int)groundY>>2)&63));
                float u = px/30;
                Vector3 rgb;
                if (IsEarth)
                {
                    var c=Climate(px,groundY);
                    rgb=Vector3.Lerp(Mix(m,colors[1],k,exposure),Mix(m,colors[0],k,exposure),c.X);
                    rgb=Vector3.Lerp(rgb,Mix(m,colors[2],k,exposure),c.Y);
                    rgb=BiomeColor(rgb,c,profile.Z+.3f*MathF.Sin(px*.026f+py*.043f),0);
                }
                else if (u <= WeatherLabMap.West-7) rgb = Mix(m,colors[0],k,exposure);
                else if (u >= WeatherLabMap.East+7) rgb = Mix(m,colors[2],k,exposure);
                else if (u < WeatherLabMap.West+7)
                    rgb = Vector3.Lerp(Mix(m,colors[1],k,exposure),Mix(m,colors[0],k,exposure),
                        1-Smooth(-7,7,u-WeatherLabMap.West));
                else if (u > WeatherLabMap.East-7)
                    rgb = Vector3.Lerp(Mix(m,colors[1],k,exposure),Mix(m,colors[2],k,exposure),
                        Smooth(-7,7,u-WeatherLabMap.East));
                else rgb = Mix(m,colors[1],k,exposure);
                if (IsEarth || px<DesertEdge)
                {
                    var dune=Dune(px,py,profile.X);
                    if (dune.X>0)
                    {
                        var soil=Mix(m,colors[0],k,0);
                        rgb=Vector3.Lerp(rgb,SandMaterial(soil,colors[0][k+3],dune),dune.X);
                        shade*=1-dune.X;
                    }
                }
                if (zones == null)
                {
                    uint hash = unchecked((uint)p * 747796405u + 2891336453u);
                    hash = unchecked(((hash >> (int)((hash >> 28) + 4)) ^ hash) * 277803737u);
                    rgb += new Vector3(((hash ^ (hash>>22)) & 31)*.55f - 8);
                }
                rgb = Vector3.Min(rgb*(1+shade),new Vector3(255));
                rgb = Vector3.Lerp(rgb,new(pixels[p],pixels[p+1],pixels[p+2]),m.W);
                pixels[p]=(byte)rgb.X;
                pixels[p+1]=(byte)rgb.Y;
                pixels[p+2]=(byte)rgb.Z;
            }
        });
    }
}
#endif
