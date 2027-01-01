#if NEX_BETA
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Nex.Engine;
using Nex.Engine.Formats;
using Nex.Engine.Rendering;

namespace Nex.App;
// 三剧场高清地表按世界坐标采样，潮间带与动态海面使用同一条岸线。
internal sealed partial class TemperateHd
{
    public const int Scale=4;
    private static readonly string[] Families = ["clear","ruff","sandy","green","clat","dlat","glat","droads","droadc","droadj","shore","water","slope","rmpfx","drslpe"];
    private static bool IsCliff(string family) => family is "cliff" or "clifx" or "clifxl" or "cliffx"
        or "cliffa" or "cliffc" or "wclifx" or "crevas" or "rmpx";
    public static bool Supports(string family) => Families.Contains(family) || IsCliff(family);
    readonly Material[] materials;
    readonly Lazy<byte[][]> tiles,half,quarter;
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string,Lazy<Material>> grains=new();
    readonly bool snow, desert;
    internal string Climate => snow ? "sno" : desert ? "des" : "tem";
    public TemperateHd(string directory,string climate)
    {
        snow=climate=="sno"; desert=climate=="des";
        string[] names=["meadow","lush","earth","sand","dirt","shingle","grain"];
        materials=names.Select(name=>{
            string path=Path.Combine(directory,name=="grain"?"":climate,name+".dds");
            return name=="grain" ? grains.GetOrAdd(path,p=>new Lazy<Material>(()=>new Material(p,2048))).Value
                                 : new Material(path,2048);
        }).ToArray();
        Lazy<byte[][]> Mip(int level)=>new(()=>Array.ConvertAll(materials,m=>m.Level(level)));
        tiles=Mip(0);half=Mip(1);quarter=Mip(2);
        Console.WriteLine($"Ground {climate} BC7 {materials.Length}/7");
        if(TemperatePack.Fourth)
        {
            try { detailSet=new V4Atlas(Path.Combine(AppContext.BaseDirectory,"Assets","GroundV4"),climate); }
            catch(AggregateException ex) { Console.WriteLine($"GroundV4 {climate}: {ex.GetBaseException().Message}"); }
        }
    }
    // 8192 宽底图每像素覆盖约 4×4 原生像素，预滤四种地表和一层坡面碎石。
    internal Vector3[] Preview()
    {
        var preview = new Vector3[128*64*5];
        for (int i=0; i<5; i++)
        {
            var small = materials[i==4 ? 5 : i].Level(4);
            for (int k=0; k<small.Length; k+=4)
                preview[5*(k/4)+i] = new(small[k],small[k+1],small[k+2]);
        }
        return preview;
    }
    byte[][] AtlasAt(int scale)=>(scale==4?tiles:scale==2?half:quarter).Value;
    public Chunk Create(int width,int height,int left,int top,Palette palette,int factor)
        => new(this,width,height,left,top,palette,factor);

    public sealed record Transition(TemperateHd Desert, TemperateHd Meadow, TemperateHd Snow, int West, int East);
    public sealed partial class Chunk
    {
        // Native TMP coordinates and the original depth test are retained. The border
        // lets neighbouring tiles contribute to the low-frequency material masks.
        readonly int Pad;
        readonly int w,h;
        int left,top,factor;
        readonly Palette pal;
        readonly IsoTileSurface src;
        readonly Vector4[] land,detail;
        readonly TemperateHd source;
        byte[][] atlas;
        byte[][]? blendB;
        float blendWeight;
        readonly Vector4[] temp,weights,borders,tracks;
        readonly short[] depth;
        readonly float[] slopeShade;
        private float _castOpacity=1;
        float[]? slopeLift;
        readonly Vector4[] variation;
        readonly byte[] rock;
        internal CliffKit? Cliffs {get;set;}
        internal byte[]? CliffCover {get;set;}
        internal byte[]? FaceBits {get;set;}
        internal bool GeneratedRelief {get;set;}
        CliffTag[]? cliffTags;
        byte[]? cliffZ;  // 0 outside the template, 1 + height above its own datum inside.

        // The wall is laid over a continuation of its neighbouring soil. This provides
        // real turf, sand or snow below receding edges instead of a coloured halo.
        bool TagCliff(int pos,int index,CliffTag family,int datum)
        {
            if(cliffZ!=null)
                cliffZ[pos]=family is CliffTag.Rock or CliffTag.Ice
                    ? CliffSurface.EncodeRise(src.ZBuffer[pos],top+pos/w,datum) : (byte)0;
            if(family==CliffTag.Skip)
            {
                if(cliffTags!=null)cliffTags[pos]=CliffTag.Skip;
                return false;
            }
            int c=4*index;
            var rgb=pal.RgbaTable;
            var tag=Cliffs!.Classify(family,rgb[c],rgb[c+1],rgb[c+2]);
            if(tag==CliffTag.Skip && (family&CliffTag.Bank)!=0)
            {
                // The same deep blue is used for sea pixels and the interior
                // of a glacier. Only submerged pixels should reveal the original.
                int height=src.ZBuffer[pos]+14-top-pos/w-15*datum;
                bool cascade=(family&CliffTag.Cascade)!=0;
                if((family&CliffTag.Fissure)!=0 || height>1 && (!cascade || height<57))tag=family;
                else if(cascade)return false;
                else if((family&CliffTag.Material)==CliffTag.Ice)
                    tag=CliffTag.Soil;
            }
            cliffTags![pos]=tag;
            rock[pos]=CliffKit.Face(tag)?(byte)1:(byte)0;
            if(features!=null)features[pos]=Feature.None;
            if(slopeLift!=null)slopeLift[pos]=0;
            slopeShade[pos]=0;
            land[pos]=default;
            detail[pos]=tag==CliffTag.Skip ? default : new Vector4(0,0,-1.6f,1);
            return true;
        }
        void CliffPixel(int pos,float r,float g,float b)
        {
            if (slopeLift!=null) slopeLift[pos]=0;
            bool ground=source.snow ? g>211 && b>210 :
                source.desert ? g>158 && r>185 && b>89 && r-g<52 :
                g>r-7 && g>b+33;
            rock[pos]=(byte)(ground?0:1);
            land[pos]=default;detail[pos]=ground?new Vector4(0,0,-1.6f,1):default;
            slopeShade[pos]=ground?Math.Clamp((g-(source.snow?234:174))*.0027f,-.12f,.07f):0;
            if(ground)return;
            // 保留崖壁的岩层与积雪明度，统一反射光，避免旧调色板的橙色岩壁。
            float l=.3f*r+.57f*g+.13f*b;
            Vector3 c=source.snow?new Vector3(0,9,21)+new Vector3(l*.79f):
                source.desert?new Vector3(17,6,0)+new Vector3(l*.85f,l*.74f,l*.65f):
                new Vector3(15,14,14)+new Vector3(l*.68f,l*.60f,l*.52f);
            src.Pixels[4*pos]=Byte(c.X);src.Pixels[4*pos+1]=Byte(c.Y);src.Pixels[4*pos+2]=Byte(c.Z);
        }
        // 独立于图集周期的世界坐标场。跨缓存块连续，缩放时保留地貌位置。
        static float RegionHash(int x,int y,int seed)
        {
            uint v=unchecked((uint)(x*73856093 ^ y*19349663 ^ seed));
            v=unchecked((v^(v>>16))*0x7feb352du);
            v=unchecked((v^(v>>15))*0x846ca68bu);
            return ((v^(v>>16))&65535)/32767.5f-1;
        }
        static float Region(int x,int y,int size,int seed)
        {
            int u=(int)MathF.Floor((float)x/size),v=(int)MathF.Floor((float)y/size);
            float a=(x-u*size)/(float)size,b=(y-v*size)/(float)size;
            a=a*a*(3-2*a);b=b*b*(3-2*b);
            return float.Lerp(float.Lerp(RegionHash(u,v,seed),RegionHash(u+1,v,seed),a),
                float.Lerp(RegionHash(u,v+1,seed),RegionHash(u+1,v+1,seed),a),b);
        }
        // 一段连续像素共享相同的四个格点，按原插值顺序计算，负坐标仍向下取整。
        static void RegionRow(Span<float> row,int x,int y,int size,int seed)
        {
            int v=(int)MathF.Floor((float)y/size);
            float b=(y-v*size)/(float)size;
            b=b*b*(3-2*b);
            int u=(int)MathF.Floor((float)x/size);
            int i=0;
            while(i<row.Length)
            {
                float nw=RegionHash(u,v,seed),ne=RegionHash(u+1,v,seed);
                float sw=RegionHash(u,v+1,seed),se=RegionHash(u+1,v+1,seed);
                int end=Math.Min(row.Length,(u+1)*size-x);
                for(;i<end;i++)
                {
                    float a=(x+i-u*size)/(float)size;
                    a=a*a*(3-2*a);
                    row[i]=float.Lerp(float.Lerp(nw,ne,a),float.Lerp(sw,se,a),b);
                }
                u++;
            }
        }

        void BuildVariation()
        {
            Span<float> row=stackalloc float[5*w];
            for(int j=0;j<h;j++)
            {
                int y=2*(j+top);
                RegionRow(row[..w],left,y,133,1291);
                RegionRow(row.Slice(w,w),left,y,53,1877);
                RegionRow(row.Slice(2*w,w),left,y,16,1971);
                RegionRow(row.Slice(3*w,w),left,y,293,119);
                RegionRow(row.Slice(4*w,w),left,y,72,4231);
                for(int i=0;i<w;i++)
                {
                    float a=row[i],b=row[w+i],c=row[2*w+i];
                    float v=row[3*w+i]+.51f*row[4*w+i];
                    int k=j*w+i;
                    float shadow=0;
                    if(Cliffs==null && i>=10&&j>=5)
                        shadow=(rock[k-1]*.5f+rock[k-w-2]*.49f+rock[k-w-3]*.41f+rock[k-2*w-4]*.36f+
                            rock[k-2*w-6]*.3f+rock[k-3*w-7]*.25f+rock[k-3*w-9]*.19f)*.112f;
                    variation[k]=new Vector4(a+.52f*b+.23f*c,v,c,shadow);
                }
            }
        }
        public Chunk(TemperateHd source,int width,int height,int left,int top,Palette pal,int factor,int pad=12)
        {
            Pad=pad;
            if(width<=0||height<=0||width>2048||height>2048)throw new ArgumentOutOfRangeException();
            this.source=source;this.pal=pal;
            this.factor=factor;atlas=Atlas(factor);this.left=left-Pad;this.top=top-Pad;
            w=width+Pad*2;h=height+Pad*2;
            src=new IsoTileSurface(w,h);land=new Vector4[w*h];detail=new Vector4[w*h];depth=new short[w*h];
            slopeShade=new float[w*h];variation=new Vector4[w*h];rock=new byte[w*h];
            temp=new Vector4[w*h];weights=new Vector4[w*h];borders=new Vector4[w*h];tracks=new Vector4[w*h];
        }
        byte[][] Atlas(int scale)=>source.AtlasAt(scale);
        public void Reset(int x,int y,int scale)
        {
            left=x-Pad;top=y-Pad;factor=scale;atlas=Atlas(scale);
            Array.Clear(src.Pixels);
            hasDressing=false;
            hasWays=hasDirt=ramps=false;
            if(incline!=null) Array.Clear(incline);
            Array.Fill(src.ZBuffer,short.MinValue);
            Array.Clear(src.HeightBuffer);
            if(src.TileLabels!=null)Array.Clear(src.TileLabels);
            Array.Clear(land);Array.Clear(detail);
            Array.Clear(slopeShade);Array.Clear(rock);
            hasCliffs=false;
            if(cliffTags!=null)Array.Clear(cliffTags);
            if(cliffZ!=null)Array.Clear(cliffZ);
            if(features!=null)Array.Clear(features);
            if (slopeLift!=null) Array.Clear(slopeLift);
        }
        static float Clamp(float a)=>Math.Clamp(a,0f,1f);
        // 以原版两条轮迹的明暗确定路宽与压实程度。三种调色板的底色不同。
        void Road(ref Vector4 d,float r,float g,float b)
        {
            d.X=RoadSurvey.Pressure(r,g,source.snow,source.desert);
            d.Y=source.snow?Clamp((g-60)/145):source.desert?Clamp((g-103)/103):Clamp((.29f*r+.57f*g+.14f*b-75)/135);
        }
        // 实验室按四角重建坡面，不依赖旧坡图的透明像素、调色板和扩展区。
        // 和平地一样只标记陆地覆盖，材质、坡向受光和分区混合统一在 Render 内采样。
        public void DrawSlope(WeatherLabSlope slope, int x, int y)
        {
            x-=left;
            y-=top;
            slopeLift ??= new float[w*h];
            for (int i=Math.Max(0,-x); i<Math.Min(60,w-x); i++)
            {
                var (start,end)=slope.Column(i);
                int limit=Math.Min(h,y+end);
                for (int j=Math.Max(0,y+start); j<limit; j++)
                {
                    int k=j*w+x+i;
                    if(features!=null)features[k]=Feature.None;
                    rock[k]=0;
                    slopeLift[k]=15*slope.ProjectedHeight(i+.5f,j-y+1f);
                    depth[k]=src.ZBuffer[k];
                    detail[k]=new Vector4(0,0,-1.6f,1);
                }
            }
        }

        public void Draw(string family,TmpFile tmp,int sub,int x,int y,int gridDepth,int level,Shoreline.Point[]? edge,byte[]? guide,Palette? guidePalette)
        {
            family=family.ToLowerInvariant();
            x-=left;y-=top;
            var cliffKind=Cliffs?.Family(family)??CliffTag.Skip;
            ushort label=FaceBits!=null && cliffKind!=CliffTag.Skip && Cliffs!.Settings.SolidContours && sub<tmp.Images.Count
                ? CliffSurface.Label(cliffKind,level,tmp,sub) : (ushort)0;
            src.DrawLabeledTile(tmp,sub,x,y,gridDepth,level,pal,label);
            var feature=source.detailSet==null ? Feature.None : Category(family);
            hasDirt |= RoadSurvey.Dirt(family);
            hasWays |= feature==Feature.Asphalt || hasDirt;
            if(cliffKind is CliffTag.Rock or CliffTag.Ice)cliffZ??=new byte[w*h];
            if(cliffKind!=CliffTag.Skip)cliffTags??=new CliffTag[w*h];
            // 雪崖和坡道沿用同一套积雪顶面判定，避免旧图亮雪在平地上形成方块。
            bool snowFace=source.snow && feature==Feature.BankRock;
            if (snowFace) feature=Feature.None;
            bool special=feature!=Feature.None;
            if((!special&&!snowFace&&cliffKind==CliffTag.Skip&&!Supports(family))||sub>=tmp.Images.Count)return;
            if(special) features??=new Feature[w*h];
            bool cliff=snowFace || IsCliff(family) || cliffKind!=CliffTag.Skip;
            bool cliffSide=CliffV2 && source.detailSet!=null && family is ("wcliff" or "dcliff");
            hasCliffs |= cliff || cliffSide;
            var image=tmp.Images[sub];
            bool slope=family is "slope" or "rmpfx" or "drslpe";
            if(slope && source.detailSet!=null){ramps=true;incline??=new byte[w*h];}
            bool snow=source.snow, desert=source.desert;
            float reference=snow?234f:desert?177f:172f;
            if(image.IsEmpty||((image.Height!=0||image.RampType!=0)&&!slope&&!cliff&&!special)||tmp.BlockWidth!=60||tmp.BlockHeight!=30)return;
            var colors=pal.RgbaTable;
            y-=15*level;
            int at=0;
            for(int j=0;j<29;j++){
                int half=30-Math.Abs(14-j)*2;
                for(int i=30-half;i<30+half;i++,at++){
                    if(x+i<0||x+i>=w||y+j<0||y+j>=h)continue;
                    int pos=(y+j)*w+x+i,code=image.TileData[at];
                    if(code==0)continue;
                    if(image.HasZData && src.ZBuffer[pos]!=gridDepth*15-image.ZData![at])continue;
                    depth[pos]=src.ZBuffer[pos];
                    if(features!=null)features[pos]=feature;
                    if(TagCliff(pos,code,cliffKind,level-image.Height))continue;
                    if(special)
                    {
                        detail[pos]=land[pos]=default;
                        rock[pos]=cliffSide && CliffSidePixel(code) ? (byte)1 : (byte)0;
                        if(feature==Feature.Slabs || (feature==Feature.Ford && edge!=null))
                        {
                            hasDressing=true;
                            if(feature==Feature.Ford) Crossing(pos,edge!,i,j);
                            else detail[pos]=new(0,0,-1.6f,1);
                            slopeShade[pos]=0;
                            continue;
                        }
                        if(feature is Feature.Falls or Feature.Ford)
                        {
                            int c=code*4;
                            float red=colors[c],green=colors[c+1],blue=colors[c+2];
                            // 水帘、卵石和桥体保留原图，外围的草、沙与邻岸共用地表材质。
                            bool end=feature==Feature.Ford && image.TerrainType==14 &&
                                ((tmp.Height>2 && (sub<tmp.Width || sub>=tmp.Width*(tmp.Height-1))) ||
                                 (tmp.Width>2 && (sub%tmp.Width==0 || sub%tmp.Width==tmp.Width-1)));
                            if (end ||
                                (green>red-15 && green>blue+13 && green>91) ||
                                (red>123 && green>105 && red-blue>19 && red-green<62))
                            {
                                land[pos]=new Vector4(1,0,0,0);
                                detail[pos]=new Vector4(0,0,-1.6f,1);
                            }
                        }
                        continue;
                    }
                    float r=colors[code*4],g=colors[code*4+1],b=colors[code*4+2];
                    if(cliff){CliffPixel(pos,r,g,b);continue;}
                    rock[pos]=0;
                    Vector4 a=default,d=new(0,0,-1.6f,1);
                    if(incline!=null)incline[pos]=slope?(byte)1:(byte)0;
                    slopeShade[pos]=slope ? Math.Clamp((g-reference)*.0028f,-.16f,.145f) : 0f;
                    switch(family){
                        case "green":a.X=1;break;
                        case "ruff":a.Y=1;break;
                        case "sandy":a.Z=1;break;
                        case "water":a.W=1;d.Z=1.6f;break;
                        case "glat":a.X=snow?Clamp((b-r-19)/15):desert?(r>228?1:0):Clamp((r-g+2)/38)*Clamp((r-161)/52);break;
                        case "clat":a.Y=(snow?b<211:desert?r<185:g<149||b<53)?1:0;break;
                        case "dlat":a.Z=(snow?b<224:desert?g<153:g<152||r>g+7)?1:0;break;
                        case "shore":
                            a.W=snow?Clamp((206-g)/144):desert?Clamp((159-g)/104):Clamp((200-r*.66f-g*.34f)/124);
                            a.X=1-a.W;d.Z=2*a.W-1;break;
                        case "droadc":case "droadj":case "droads":case "drslpe":
                            Road(ref d,r,g,b);
                            if(guide!=null && guide[at]!=0 && guidePalette!=null){
                                int index=4*guide[at];
                                var table=guidePalette.RgbaTable;
                                float rr=table[index],gg=table[index+1],bb=table[index+2];
                                d.X=RoadSurvey.Pressure(rr,gg,false,false);
                                d.Y=Clamp((.29f*rr+.57f*gg+.14f*bb-75)/135);
                            }
                            break;
                    }
                    if(edge!=null)
                    {
                        float du=(i-29.5f)/60f,dv=(j+.5f)/30f;
                        var bank=Shoreline.Sample(edge,dv+du,dv-du);
                        // 靠陆一侧的岸格会在固定陆地前结束。沿岸线权重收拢材质，
                        // 避免最后一排像素与普通地表的默认岸距 (-1.6) 突然断开。
                        float inland=Smooth(-.28f,-.92f,bank.Distance) * Smooth(.52f,0,bank.Weight);
                        d.Z=float.Lerp(bank.Distance,-1.6f,inland);
                    }
                    land[pos]=a;detail[pos]=d;
                }
            }
            // 坡面会伸出原来的菱形，扩展部分和主体使用同一组世界坐标与深度测试。
            if((slope || source.snow || cliff || special) && image.ExtraData is {} extra && image.ExtraWidth!=0)
            {
                var stride=Math.Abs(image.ExtraWidth);
                for(var i=0;i<extra.Length;i++)
                {
                    if(extra[i]==0)continue;
                    var px=x+image.ExtraX-image.X+i%stride;
                    var py=y+image.ExtraY-image.Y+i/stride;
                    if(px<0||py<0||px>=w||py>=h)continue;
                    var pos=py*w+px;
                    if(image.ExtraZData is {Length:>0} z && src.ZBuffer[pos]!=gridDepth*15-z[i])continue;
                    depth[pos]=src.ZBuffer[pos];
                    if(features!=null)features[pos]=feature;
                    if(TagCliff(pos,extra[i],cliffKind,level-image.Height))continue;
                    if(special){
                        detail[pos]=land[pos]=default;
                        rock[pos]=cliffSide && CliffSidePixel(extra[i]) ? (byte)1 : (byte)0;
                        continue;
                    }
                    if(cliff){
                        int c=extra[i]*4;
                        CliffPixel(pos,colors[c],colors[c+1],colors[c+2]);continue;
                    }
                    rock[pos]=0;
                    if(incline!=null)incline[pos]=slope?(byte)1:(byte)0;
                    slopeShade[pos]=slope?Math.Clamp((colors[extra[i]*4+1]-reference)*.0028f,-.16f,.145f):0;
                    land[pos]=default;
                    detail[pos]=new Vector4(0,0,-1.6f,1);
                    if(family=="shore"){
                        float wetness=Clamp((206-colors[extra[i]*4+1])/144f);
                        land[pos]=new Vector4(1-wetness,0,0,wetness);
                        detail[pos].Z=wetness*2-1;
                    }
                    if(family is "drslpe" or "droads"){
                        int c=extra[i]*4;
                        Road(ref detail[pos],colors[c],colors[c+1],colors[c+2]);
                    }
                }
            }
        }
        void Blur(Vector4[] a,Vector4[] c,int rx,int ry) => FilterRows(a,temp,c,rx,ry,h);

        void FilterRows(Vector4[] a,Vector4[] b,Vector4[] c,int rx,int ry,int rows)
        {
            FilterBand(a,b,w,rows,rx,1,rx);
            FilterBand(b,c,w,rows-2*ry,0,w,ry,ry*w);
        }

        // 同时计算相邻像素，保持每个分量的加法顺序及两端留边，跨页结果逐位一致。
        internal static void FilterBand(Span<Vector4> from,Span<Vector4> to,int width,int rows,int edge,int stride,int radius,int start=0)
        {
            var src=MemoryMarshal.Cast<Vector4,float>(from);
            var dst=MemoryMarshal.Cast<Vector4,float>(to);
            int pixels=Vector<float>.Count/4;
            float weight=2*radius+1;
            for(int y=0;y<rows;y++,start+=width)
            {
                int i=start+edge, end=start+width-edge;
                int stop=Vector.IsHardwareAccelerated ? end-4*pixels : i-1;
                for(;i<=stop;i+=4*pixels)
                {
                    Vector<float> v0=default,v1=default,v2=default,v3=default;
                    for(int j=i-radius*stride;j<=i+radius*stride;j+=stride)
                    {
                        v0+=new Vector<float>(src.Slice(j*4));
                        v1+=new Vector<float>(src.Slice(j*4+Vector<float>.Count));
                        v2+=new Vector<float>(src.Slice(j*4+2*Vector<float>.Count));
                        v3+=new Vector<float>(src.Slice(j*4+3*Vector<float>.Count));
                    }
                    (v0/weight).CopyTo(dst.Slice(i*4));
                    (v1/weight).CopyTo(dst.Slice(i*4+Vector<float>.Count));
                    (v2/weight).CopyTo(dst.Slice(i*4+2*Vector<float>.Count));
                    (v3/weight).CopyTo(dst.Slice(i*4+3*Vector<float>.Count));
                }
                for(;i<end;i++)
                {
                    Vector4 sum=default;
                    for(int j=i-radius*stride;j<=i+radius*stride;j+=stride)sum+=from[j];
                    to[i]=sum/weight;
                }
            }
        }
        Vector4 Sample(Vector4[] a,int p,float u,float v)=>Vector4.Lerp(Vector4.Lerp(a[p],a[p+1],u),Vector4.Lerp(a[p+w],a[p+w+1],u),v);
        int other;
        float weight;
        Vector3 Lookup(byte[] a,int p){
            var c=new Vector3(a[p],a[p+1],a[p+2]);
            if(weight<=0)return c;
            var d=new Vector3(a[other],a[other+1],a[other+2]);
            return weight>=1?d:Vector3.Lerp(c,d,weight);
        }
        Vector3 Tex(int idx,int p){
            var a=atlas[idx];
            if(idx==6)return new Vector3(a[p],a[p+1],a[p+2]);
            var rgb=Lookup(a,p);
            if(blendB!=null)rgb=Vector3.Lerp(rgb,Lookup(blendB[idx],p),blendWeight);
            if(local!=null)rgb=Vector3.Lerp(rgb,Layer(idx),idx==5?.65f:.48f);
            return rgb;
        }
        static Vector3 Mix(Vector3 a,Vector3 b,float t)=>Vector3.Lerp(a,b,Clamp(t));
        static byte Byte(float f)=>(byte)Math.Clamp((int)(f+.5f),0,255);

        static float Smooth(float a,float b,float x)
        {
            float t=Clamp((x-a)/(b-a));
            return t*t*(3-2*t);
        }

        // 岩块间距和倾角由世界坐标决定。以最近两块岩心的距离差做倒角，块内保留倾斜切面。
        static float BlockHeight(float x,float y)
        {
            int ix=(int)MathF.Floor(x), iy=(int)MathF.Floor(y);
            float best=10, next=10, tilt=0;
            for(int j=iy-1;j<=iy+1;j++)
            for(int i=ix-1;i<=ix+1;i++)
            {
                uint h=unchecked((uint)(i*73856093 ^ j*19349663));
                h=unchecked((h^(h>>16))*0x7feb352du);
                h^=h>>15;
                float u=x-i-.075f-(h&255)*.00333f;
                float v=y-j-.075f-((h>>8)&255)*.00333f;
                float d=u*u+v*v+((h>>16)&255)*.00065f;
                if(d<best)
                {
                    next=best;
                    best=d;
                    tilt=((int)(h>>24)-128)*.007f-u*.33f+v*.16f;
                }
                else if(d<next) next=d;
            }
            float joint=next-best;
            return Smooth(0,.31f,joint)*(.84f+tilt-.41f*best)-.42f;
        }

        // 在原生地表像素上生成岩壁起伏。复用滤波临时区，缩放时沿用相同的岩缝和遮挡。
        bool BuildLedges(WeatherLabSurface lab)
        {
            for(int j=0;j<h;j++)
            for(int i=0;i<w;i++)
            {
                int k=j*w+i;
                var p=land[k];
                float z=p.W;
                temp[k]=new Vector4(z,0,0,0);
                if(p.Y<.045f || j==0 || j==h-1) continue;
                float front=Clamp(.55f+(land[k-w].W-land[k+w].W)*1.65f);
                int x=left+i,y=top+j;
                var n=variation[k];
                float fold=.55f*n.X+.35f*n.Z;
                float cover=Region(x,2*(y+(int)z),185,2149)+n.Y*.38f+n.X*.4f;
                float hard=Clamp(.58f+cover*1.18f+fold*.3f);
                float wear=Region(x,2*y,10,807);
                float fracture=Region(x,2*y,42,587);
                float grade=p.Y+fold*.10f+wear*.029f+fracture*.056f;
                float slope=Smooth(.055f,.28f,grade)*Smooth(.045f,.13f,p.Y);
                float cliff=Smooth(.16f,.43f,grade)*(.21f+.79f*hard)*(.20f+.80f*front);
                // 以平滑高程定位台阶，在同一条坡上把上沿、立面和碎石坡脚分开。
                float v=(z+1.48f*n.X+.96f*wear+.89f*n.Z+2.2f*fracture)/15f;
                v-=MathF.Floor(v);
                float rim=Smooth(.66f,.83f,v)*(1-Smooth(.83f,.97f,v));
                float wall=Smooth(.035f,.19f,v)*(1-Smooth(.74f,.88f,v));
                float ledge=Smooth(.43f,.81f,v)*(1-Smooth(.82f,1,v));
                float block=0;
                if(cliff>.02f && wall>0)
                {
                    // 粗岩层被斜裂隙分割，叠加更细的剥落面。两组节理采用不同的方向和尺度。
                    float u=x+5.2f*n.X+2.4f*wear, b=.69f*y-z+2*n.Z+1.2f*wear;
                    block=BlockHeight((u-.33f*b)/23f,(b+.13f*u)/13f)
                        +.52f*BlockHeight((u+.4f*b)/9f,(b-.21f*u)/7f);
                }
                float offset=cliff*(3.9f*ledge-.82f*wall+2.45f*block*wall+.62f*wear);
                float rubble=slope*(.22f+.25f*hard)*Clamp(.82f-.84f*p.Z+.26f*wear);
                float face=Clamp(cliff*wall*1.32f);
                float amount=Clamp(rubble+face*(1-rubble)-.44f*rim*cliff);
                temp[k]=new Vector4(z+offset,amount,face,cliff*rim);
            }

            bool hasDunes=false;
            // 左上方入射光。沿入射方向找遮光的凸起，范围限制在地块缓存的公共边缘内。
            for(int j=Pad-1;j<=h-Pad;j++)
            for(int i=Pad-1;i<=w-Pad;i++)
            {
                int k=j*w+i;
                var a=temp[k];
                var p=land[k];
                float dx=(temp[k+1].X-temp[k-1].X)*.5f;
                float dy=(temp[k+w].X-temp[k-w].X)*.5f;
                float light=(.85f*dx+1.22f*dy)/MathF.Sqrt(1+dx*dx+dy*dy);
                float blocked=MathF.Max(0,temp[k-w-2].X-a.X-.58f);
                blocked=MathF.Max(blocked,temp[k-2*w-4].X-a.X-1.24f);
                blocked=MathF.Max(blocked,temp[k-3*w-7].X-a.X-2.02f);
                blocked=MathF.Max(blocked,temp[k-5*w-10].X-a.X-3.15f);
                float shade=Clamp(blocked*.36f);
                float foot=Clamp(-p.Z*1.9f);
                float value=light*(.27f+.24f*a.Z)+.39f*a.W-.23f*shade-.15f*foot;
                // 纹理位移、岩石覆盖率、崖面强度、受光。微小起伏只影响外观，碰撞高度仍取地图角点。
                land[k]=new Vector4(p.X+(a.X-p.W)*.75f,a.Y,a.Z,Math.Clamp(value,-.51f,.51f));
                if (lab.IsEarth || left+Pad-1<WeatherLabSurface.DesertEdge)
                {
                    // 后续法线、遮挡仅读取 temp.X。其余通道缓存沙区权重、厚度和受光。
                    var dune=lab.Dune(left+i+.5f,top+j+.5f,p.W);
                    if (dune.X>0)
                    {
                        hasDunes=true;
                        slopeShade[k]*=1-dune.X;
                        land[k].X+=dune.X*dune.W;
                        var n=variation[k];
                        float ripple=MathF.Sin(top+j-.17f*(left+i)+3.8f*n.X+1.3f*n.Z);
                        dune.Z+=.025f*dune.Y*ripple;
                    }
                    temp[k]=new Vector4(a.X,dune.X,dune.Y,dune.Z);
                }
            }
            return hasDunes;
        }

        static Vector3 SlopeMaterial(Vector3 soil, Vector3 stone, Vector4 profile,Vector3 grain)
        {
            float face=profile.Z;
            float grit=grain.X*.11f+grain.Z*.09f;
            float amount=Clamp(profile.Y+grit*(4*profile.Y*(1-profile.Y)));
            var rock=stone*(1+.10f*face+grit*.72f);
            var color=Vector3.Lerp(soil,rock,amount);
            float light=profile.W;
            return color*(1+light)+new Vector3(8,6,2)*MathF.Max(0,light)
                +new Vector3(1,4,8)*MathF.Max(0,-light);
        }

        const float ClimateWidth=145f;
        // The east boundary falls midway between the last meadow and first
        // snow centres. The diamonds interleave across the middle 30 pixels.
        static float LocalCover(Transition zones,float x) =>
            Smooth(15,ClimateWidth*.5f,MathF.Abs(x-zones.East));

        // Match the grass/dirt cutoffs in TurfCover, before BrokenCover.
        static float MeadowSoil(Vector4 mix) => mix.W<=0 ? 0 :
            Smooth(.94f,.16f,(mix.X+mix.Z)/mix.W);

        // The meadow is drawn first. Two independently filtered complementary
        // alpha masks would expose up to 25% of the original theatre below.
        // Continue the same world-space shading under the snow filter footprint
        // only at an actual dry, east-facing diamond edge. Never alter tile data.
        int[] MeadowUnderlay(int center)
        {
            // Read raw soil before the relief and ecology passes reuse land.
            // Filtered weights are valid only inside the output, not the pad.
            var edge=new int[h];
            for(int j=Pad;j<h-Pad;j++)
            // Row 29 meets the previous diamond just before the centre.
            for(int i=Math.Max(0,center-1-left);i<Math.Min(w,center+30-left);i++)
            {
                int q=j*w+i;
                if(src.Pixels[4*q+3]==0 || (i+1<w && src.Pixels[4*q+7]!=0))continue;
                var d=detail[q];
                if(d.W==0 || d.Z> -1.55f || d.X>.01f || rock[q]!=0 ||
                    land[q].X+land[q].Z+land[q].W>.16f ||
                    (features!=null && features[q]!=Feature.None) || incline?[q]==1)continue;
                int row=(top+j+src.HeightBuffer[q]+15-center/2)%30;
                if(row<0)row+=30;
                if(left+i+1==center+30-2*Math.Abs(row-14))edge[j]=i+1;
            }
            return edge;
        }

        public byte[] Render(out int hdPixels, bool sandbox,Transition? zones,WeatherLabSurface? lab, byte[]? output = null,
            byte[]? control=null,System.Threading.CancellationToken cancel=default)
        {
            
            for(int j=0;j<detail.Length;j++){
                if(detail[j].W>0 && src.ZBuffer[j]!=depth[j]){detail[j]=default;land[j]=default;}
            }
            bool fourth=source.detailSet!=null;
            float beachWidth=fourth && lab==null && !source.snow ?
                OceanOptics.Config.BeachWidth*StrandMaterial.Strength : 0;
            local=adjacent=null;
            if(fourth && zones!=null && (zones.Desert.detailSet==null||zones.Meadow.detailSet==null||zones.Snow.detailSet==null))fourth=false;
            BuildVariation();
            _castOpacity=lab?.CastOpacity??1;
            bool hasRelief=lab?.IsEarth==true;
            if (lab == null)
            {
                if(fourth)
                {
                    // Only widen material weights. Water, tracks and the depth mask remain native.
                    // Sum of support radii plus interpolation stays inside the 12px margin.
                    for(int k=0;k<weights.Length;k++)
                        weights[k]=new Vector4(land[k].X+land[k].W,land[k].Y,land[k].Z,detail[k].W);
                    Blur(weights,weights,7,4);
                    Blur(weights,weights,4,3);
                }
                else
                {
                    Blur(land,weights,3,2);
                    Blur(weights,weights,2,1);
                }
            }
            else
            {
                // 坡顶、坡脚和坡面的材质与法线来自相同的投影坐标。
                for (int j=0; j<h; j++)
                for (int i=0; i<w; i++)
                {
                    int k=j*w+i;
                    float px=left+i+.5f, py=top+j+.5f;
                    var profile=lab.Profile(px,py);
                    // 逆投影到原地面坐标。朝向镜头的坡会展开，背坡会压缩，平地仅做整级平移。
                    hasRelief |= profile!=Vector4.Zero;
                    float lift=src.HeightBuffer[k]+(slopeLift?[k] ?? 0);
                    land[k]=new Vector4(lift,profile.Y,profile.Z,profile.X);
                    weights[k]=lab.Material(px,py+lift);
                    slopeShade[k]=profile.W;
                }
            }
            Blur(detail,borders,3,2);Blur(borders,borders,2,1);
            Blur(detail,tracks,1,1);
            bool routes=hasWays && fourth && lab==null;
            if(routes) AlignRoad();
            // 没有岸线数据的自定义沙盘仍可依据水陆相邻关系生成湿沙带。
            Vector4[]? shore=null;
            if(sandbox)
            {
                shore=new Vector4[w*h];
                Blur(land,shore,8,4);Blur(shore,shore,3,2);
            }
            var join=fourth && lab==null && zones!=null && (source==zones.Meadow || source==zones.Snow)
                && left<zones.East+ClimateWidth*.5f && left+w>zones.East-ClimateWidth*.5f ? zones : null;
            // One horizontal tap plus the two-pixel step of the adjacent row.
            int reach=join!=null && source==join.Meadow ? Math.Min(Pad,3*(256/GraphicsQuality.Active.RootSide)) : 0;
            var edges=reach>0 ? MeadowUnderlay(join!.East-15) : null;
            bool hasDunes=hasRelief && BuildLedges(lab!);
            bool cliffs=fourth && hasCliffs && CliffV2 && Cliffs==null;
            if(cliffs) BuildCliffFaces();
            var ecology=lab==null ? Landscape : null;
            filteredRamp=ramps && fourth && lab==null;
            if(filteredRamp) BlendSlope();
            climateField=fourth && lab==null && Geography!=null
                ? pocket??=new Vector4[w*(BandRows+2)] : null;
            if(climateField==null && ecology!=null) PrepareEcology(ecology,0,h,0);
            bool dress=hasDressing && fourth && !hasRelief;
            if(dress) PrepareDressing();
            int width=(w-2*Pad)*factor,height=(h-2*Pad)*factor,tw=512*factor;
            var pasture=fourth && lab==null && (zones!=null || source.Climate=="tem") ? Pasture.At(factor) : null;
            var crowns=pasture==null ? null : Pasture.TuftsAt(factor);
            // 每条像素分支都覆盖 RGBA 四个通道，不依赖旧缓冲中的值。
            var rgba=output ?? new byte[width*height*4];
            if (rgba.Length != width*height*4) throw new ArgumentException(nameof(output));
            int total=0;
            // 综合试验场同屏时，以世界坐标计算过渡，跨分区、缩放与分块保持一致。
            byte[][]? west=null,mid=null,east=null;
            if(zones!=null){
                west=zones.Desert.AtlasAt(factor);
                mid=zones.Meadow.AtlasAt(factor);
                east=zones.Snow.AtlasAt(factor);
            }
            int bandBase=0;
            for(int j=0;j<height;j++){
                if((j&15)==0)cancel.ThrowIfCancellationRequested();
                if((routes || climateField!=null) && j%(factor*BandRows)==0)
                {
                    int first=Pad-1+j/factor;
                    bandBase=first*w;
                    PrepareBand(first,routes,ecology);
                }
                int nonempty=0;
                for(int i=0;i<width;i++){
                    int ox=(i/factor)+Pad,oy=(j/factor)+Pad,k=oy*w+ox;
                    int dest=(j*width+i)*4;
                    bool raw=detail[k].W==0;
                    bool underlay=raw && edges!=null && edges[oy]>0 && (uint)(ox-edges[oy])<reach &&
                        src.Pixels[4*k+3]==0 && MeadowExtent(left+ox+.5f,2*(top+oy+.5f))>=1;
                    if(underlay)raw=false;
                    if(raw && (!fourth || (rock[k]==0 && (features==null || features[k]==Feature.None)) ||
                        depth[k]!=src.ZBuffer[k] || src.Pixels[4*k+3]==0)){
                        src.Pixels.AsSpan(k*4,4).CopyTo(rgba.AsSpan(dest,4));continue;
                    }
                    nonempty++;
                    float fx=(i%factor+.5f)/factor-.5f,fy=(j%factor+.5f)/factor-.5f;
                    if(fx<0){ox--;fx++;}
                    if(fy<0){oy--;fy++;}
                    int p=oy*w+ox;
                    Vector4 d=Sample(borders,p,fx,fy),a=Sample(weights,p,fx,fy);
                    if (lab==null) {
                        a/=Math.Max(.015f,fourth?a.W:d.W);
                        if(fourth) a.W=0;
                    }
                    Vector4 r=Sample(tracks,p,fx,fy);
                    d/=Math.Max(.015f,d.W);
                    if(underlay)d=new Vector4(0,0,-1.6f,1);
                    int X=i+factor*(left+Pad),Y=j+factor*(top+Pad);
                    Vector4 profile=default;
                    if (hasRelief)
                    {
                        profile=Sample(land,p,fx,fy);
                        Y+=(int)(profile.X*factor+.5f);
                    }
                    // Texture origin is global, including when several chunks meet.
                    int t=4*((X&(tw-1))+tw*(Y&(tw/2-1)));
                    Vector3 n=(Tex(6,t)-new Vector3(127))/100;
                    float wobble=.085f*n.X+.135f*n.Y+.075f*n.Z;
                    Vector4 biome=default;
                    if(zones!=null && lab?.IsEarth==true){
                        biome=lab.Climate((X+.5f)/factor,(Y+.5f)/factor);
                        atlas=mid!;
                        blendWeight=MathF.Max(biome.X,biome.Y);
                        blendB=blendWeight<=.001f ? null : biome.X>biome.Y ? west : east;
                    }
                    else if(zones!=null){
                        float pos=(float)X/factor;
                        bool leftHalf=pos<(zones.West+zones.East)*.5f;
                        float distance=pos-(leftHalf?zones.West:zones.East);
                        float radius=lab==null ? 105f : 240f;
                        if(MathF.Abs(distance)<radius){
                            atlas=leftHalf?west!:mid!;
                            blendB=leftHalf?mid:east;
                            float f=lab==null ? Clamp(.5f+distance/ClimateWidth+wobble*1.38f)
                                : Clamp(.5f+distance/365f+wobble*.55f+variation[k].X*.10f);
                            blendWeight=f*f*(3-2*f);
                        }else{
                            atlas=Atlas(factor);
                            blendB=null;
                        }
                    }
                    Vector4 zone=default;
                    {
                        zone=Sample(variation,p,fx,fy);
                        weight=Clamp(.5f+1.74f*zone.X+.39f*wobble);
                        weight=weight*weight*(3-2*weight);
                        other=4*(((X+231*factor)&(tw-1))+tw*((Y+117*factor)&(tw/2-1)));
                    }
                    if(fourth)
                    {
                        SetPatch(X,Y,zone,zones,west,mid,east);
                        if(raw)
                        {
                            var orig=new Vector3(src.Pixels[4*k],src.Pixels[4*k+1],src.Pixels[4*k+2]);
                            var shaded=rock[k]!=0 && (features==null || features[k]==Feature.None) ?
                                Mix(orig,Layer(8)*(.52f+.0042f*orig.Y),.54f+.08f*zone.Z) :
                                routes && features![k]==Feature.Asphalt ?
                                MetalledRoad(PaintAt(orig,k,p,fx,fy),Sample(ways!,p-stripeBase,fx,fy),zone,n,(X+.5f)/factor,(Y+.5f)/factor) :
                                Finish(features![k],orig,n,zone,(float)X/factor,(float)Y/factor);
                            if(cliffs && rock[k]!=0)
                                shaded=LightCliff(shaded,k,p,fx,fy,n);
                            rgba[dest]=Byte(shaded.X);rgba[dest+1]=Byte(shaded.Y);
                            rgba[dest+2]=Byte(shaded.Z);rgba[dest+3]=src.Pixels[4*k+3];
                            continue;
                        }
                        // With full seabed coverage the land, road and cliff-light
                        // terms disappear. Keep the original bank function and phase.
                        if(lab!=null && shore==null && d.Z>=0 && r.Z>=1.1f &&
                            (features==null || features[k]==Feature.None))
                        {
                            var floor=Intertidal(default,r.Z/Math.Max(.01f,r.W),n,zone,
                                Tex(3,t),Tex(5,t),(float)X/factor,2f*Y/factor);
                            rgba[dest]=Byte(floor.X);rgba[dest+1]=Byte(floor.Y);
                            rgba[dest+2]=Byte(floor.Z);rgba[dest+3]=255;
                            continue;
                        }
                        wobble+=.08f*zone.Z+.045f*n.X;
                    }
                    Vector3 color=Tex(0,t);
                    var site=climateField!=null ? Sample(climateField,p-bandBase,fx,fy) : default;
                    float bank = shore==null ? 0f : Sample(shore,p,fx,fy).W;
                    float soilExposure=0, strandExposure=0, turfCover=0, regional=1;
                    if(fourth && lab==null && rock[k]==0 && d.Z<.02f && d.X<.16f &&
                        (features==null || features[k]==Feature.None))
                    {
                        strandExposure=Smooth(.16f,.01f,d.X);
                        if(zones!=null)strandExposure*=MeadowExtent((X+.5f)/factor,2*(Y+.5f)/factor);
                        soilExposure=strandExposure*Smooth(-.94f,-1.53f,d.Z);
                        if(join!=null && soilExposure>0 && d.Z<=-1.32f && bank<=.015f)
                        {
                            float edge=1-LocalCover(join,(X+.5f)/factor);
                            regional=1-edge*soilExposure*(underlay ? 1 : MeadowSoil(weights[k]));
                            // Only the snow owner gets wind drift from SiteAt.
                            site.W*=regional;
                        }
                        if(pasture!=null && soilExposure>0)turfCover=TurfCover(a,d.Z,bank);
                        if(soilExposure>0)a=BrokenCover(a,zone,n,soilExposure);
                    }
                    float dryCover=strandExposure>0 && site.Y>.24f && site.Z<1 ?
                        DryCoverage(zone,n,site,strandExposure,beachWidth) : 0;
                    // Capture the same projected weights as the resident 1x page.
                    // Raw TMP pixels, roads and cliffs have no soil contribution.
                    if(control!=null && !underlay && (i&3)==2 && (j&3)==2 && rock[k]==0 &&
                        (features==null || features[k]==Feature.None))
                    {
                        int q=((j>>2)*(width>>2)+(i>>2))*4;
                        // The same strand mask selects fine sand in mixSoil.
                        // Suppress the coarse grass mip difference over bare sand.
                        float sandDetail=beachWidth*Smooth(.05f,.76f,dryCover);
                        control[q]=Byte(float.Lerp(a.X,1,sandDetail)*255);
                        control[q+1]=Byte(a.Y*255);
                        control[q+2]=Byte(a.Z*255);
                        control[q+3]=Byte(255*(1-Clamp(lab==null ? 0 : a.W))*(1-.78f*sandDetail));
                    }
                    if (lab!=null)
                    {
                        float drift=wobble*.70f+zone.X*.12f+zone.Z*.075f;
                        static float Edge(float v, float offset)
                            => Clamp(v + 4*v*(1-v)*offset);
                        color=Mix(color,Tex(1,t),Edge(a.Y,-drift));
                        color=Mix(color,Tex(2,t),Edge(a.Z,drift));
                        var sand=Tex(3,t);
                        color=Mix(color,sand,Edge(a.X,drift));
                        var cached=hasDunes ? Sample(temp,p,fx,fy) : default;
                        var dune=new Vector4(cached.Y,cached.Z,cached.W,0);
                        var soil=color;
                        if (dune.X<1 && (profile.Y>0 || profile.W!=0))
                        {
                            var scree=Tex(5,t);
                            if(fourth && profile.Y>.025f)
                            {
                                float wall=Smooth(.04f,.57f,profile.Y+.61f*profile.Z);
                                scree=Mix(scree,Layer(8),.26f+.63f*wall);
                                color=Mix(color,Layer(2),profile.Y*.31f*(1-wall));
                            }
                            color=SlopeMaterial(color,scree,profile,n);
                        }
                        if (dune.X>0)
                        {
                            var fine=WeatherLabSurface.SandMaterial(soil,sand,dune);
                            color=Vector3.Lerp(color,fine,dune.X);
                        }
                        if(biome.Z>0 || biome.W!=0)
                        {
                            float vein=zone.X+.28f*zone.Z+.12f*n.X;
                            if (biome.Z>0)
                                vein=.6f*zone.X+.32f*zone.Y+.038f*zone.Z+
                                    .32f*MathF.Sin((.009f*X+.023f*Y)/factor+1.5f*zone.Y);
                            color=WeatherLabSurface.BiomeColor(color,biome,vein,n.Y);
                        }
                        color*=1f+.037f*n.X+.016f*n.Y;
                    }
                    else if(fourth)
                    {
                        color=WeatheredSoil(color,a,zone,n,wobble,t);
                    }
                    else
                    {
                        color=Mix(color,Tex(1,t),(a.Y-.25f+wobble)*2.25f);
                        color*=1f+.037f*n.X+.016f*n.Y;
                        color=Mix(color,Tex(2,t),(a.Z-.24f+wobble)*2.4f);
                        if(a.X+a.W>.01f){
                            float sand=a.X+a.W+wobble;
                            if(!source.snow)color=Mix(color,Tex(2,t),(sand-.18f)*(source.desert?1.1f:3.2f));
                            color=Mix(color,Tex(3,t),(sand-.32f)*2.36f);
                        }
                    }
                    if(ecology!=null)
                        color=EcoSurface(color,Sample(land,p,fx,fy),d,a,t,n.X,ecology.Strength*regional);
                    if(fourth)
                        color=Soil(color,zone,n,a,profile)*(1+.043f*n.Z+.034f*n.X);
                    if(fourth && lab==null && d.Z<.02f && rock[k]==0 && regional>0)
                    {
                        var open=OpenGround(color,a,zone,n,site);
                        color=regional==1 ? open : Mix(color,open,regional);
                    }
                    if(soilExposure>0)color=Mix(color,SurfaceTones(color,a,zone,n,site),soilExposure);
                    if(turfCover>0)
                    {
                        float cover=turfCover*soilExposure;
                        color=PastureColor(color,pasture!,t,cover);
                        if(crowns!=null)color=TuftColor(color,crowns,cover);
                    }
                    if(dryCover>0)
                        color=DryStrand(color,Tex(3,t),zone,n,dryCover,beachWidth,
                            (X+.5f)/factor,(Y+.5f)/factor);
                    if(source.desert && ecology?.VolcanicSoil is {} ash)
                    {
                        var vent=FrontierMap.Volcano;
                        float dx=(X+.5f)/factor-(vent.X-vent.Y)*30;
                        float dy=2*(Y+.5f)/factor-(vent.X+vent.Y)*30;
                        float deposit=Smooth(FrontierMap.AshEdge,FrontierMap.AshCore,MathF.Sqrt(dx*dx+dy*dy)+wobble*135+n.X*30);
                        if(deposit>0)color=Mix(color,ash.Sample(dx,dy*.5f),deposit);
                    }
                    if(routes && (features==null || features[k]==Feature.None))
                    {
                        var lane=Sample(ways!,p-stripeBase,fx,fy);
                        if(lane.X>.002f || d.X>.07f)
                            color=CountryRoad(color,d,r,lane,zone,n,site,t,(X+.5f)/factor,2f*(Y+.5f)/factor);
                    }
                    else if(d.X>.018f){
                        float rut=r.X/Math.Max(.01f,r.W);
                        float roadWidth=.82f*d.X+.18f*rut;
                        float edge=roadWidth+wobble*.51f;
                        var bed=Mix(Tex(4,t),Tex(5,t),.105f+.22f*Clamp(1-roadWidth*2));
                        float groove=Clamp(.47f+(rut-d.X)*1.93f);
                        float tone=(r.Y/Math.Max(.01f,r.W)-.54f)*(source.snow?56:source.desert?48:43);
                        bed+=new Vector3(tone+8-(source.snow?35:26)*groove+2*n.X+2*n.Z);
                        color=Mix(color,Tex(2,t)*.97f,(edge-.026f)*5);
                        if(source.snow)bed+=new Vector3(-4,0,5);
                        {
                            // 轮槽依照地形分类走向，保留沿路肩的松散沉积和轮印间的凸脊。
                            float cross=r.X/Math.Max(.01f,r.W)-d.X;
                            float narrow=Clamp(.49f+cross*3.5f);
                            float lip=Clamp(1-MathF.Abs(edge-.23f)*7f);
                            bed+=new Vector3((.5f-narrow)*(source.snow?4:source.desert?9:11)+lip*6+zone.Z*3);
                            bed=Mix(bed,Tex(4,t),source.snow?.21f:.13f);
                            float imprint=Clamp((edge-.095f)*3.65f);
                            if(fourth)
                            {
                                float rutMark=Smooth(.14f,.91f,groove)*imprint*Clamp(.77f+.39f*zone.X+.28f*n.X);
                                float shoulder=lip*Clamp(.32f+.47f*zone.Z+.61f*n.Y);
                                bed=Mix(bed,Layer(6),rutMark*(.29f-.12f*arid));
                                bed=Mix(bed,Layer(5),shoulder*.46f);
                                bed*=1-.035f*rutMark+.038f*n.X;
                                color=Mix(color,Layer(1),shoulder*.43f*(1-imprint));
                            }
                            color=Mix(color,bed,imprint);
                        }
                    }
                    {
                        float density=zone.Y*.093f+zone.Z*.024f;
                        zone.W*=_castOpacity;
                        color*=1+density-zone.W;
                        color+=new Vector3(6,13,24)*zone.W;
                        var tint=source.snow?new Vector3(4,1,-3):new Vector3(6,2,-2);
                        if(regional<1)tint=Mix(Mix(new Vector3(6,2,-2),new Vector3(4,1,-3),ice),tint,regional);
                        color+=zone.Y*tint;
                    }
                    color*=1f+slopeShade[k];
                    if(d.Z>-1.32f || bank>.015f){
                        // 这里只有陆地和水下砾床。水色与泡沫由 OceanMesh 逐帧绘制。
                        float z=shore==null ? r.Z/Math.Max(.01f,r.W) : 2.15f*bank-.98f+.48f*wobble;
                        var inland=color;
                        float coverage=1f;
                        if(shore==null)
                        {
                            // 潮痕取细岸距，靠陆一侧用相邻地块共用的平滑场逐渐淡出。
                            float fade=Smooth(-.16f,-.66f,d.Z);
                            z=float.Lerp(z,.64f*d.Z-.14f,fade);
                            z+=fade*(.15f*zone.X+.21f*zone.Z+.08f*n.Y);
                            coverage=Smooth(-1.32f,-.46f,d.Z);
                        }
                        if(fourth)
                        {
                            color=Intertidal(color,z,n,zone,Tex(3,t),Tex(5,t),(float)X/factor,2f*Y/factor);
                            if(z>-.84f && z<.28f && (features==null || features[k]==Feature.None) && rock[k]==0)
                            {
                                float grain=.47f*n.X+.34f*n.Y+.19f*n.Z;
                                float exposed=Smooth(-.85f,-.48f,z)*Smooth(.27f,-.14f,z);
                                float ridge=Smooth(.03f,.48f,.69f*zone.Y+.51f*zone.Z+.31f*grain);
                                float amount=exposed*(.088f+.61f*ridge);
                                color=ShingleStones(color,(float)X/factor,2f*Y/factor,amount,grain,Smooth(-.4f,.01f,z));
                            }
                        }
                        else
                        {
                        float wet=Clamp((z+.65f+.46f*wobble)*1.95f);
                        var shingle=Tex(5,t);
                        var beach=Mix(Tex(3,t),shingle,Clamp((z+.44f+.75f*wobble)*1.75f));
                        {
                            float wrack=Clamp(1-Math.Abs(z+.56f+zone.Z*.08f+wobble*.37f)*6f);
                            beach=Mix(beach,shingle*.81f,wrack*Clamp(.31f+zone.X*.58f));
                        }
                        beach=beach*(1-.27f*wet)+wet*new Vector3(0,4,7);
                        var submerged=shingle*.61f+new Vector3(12,29,32);
                        color=Mix(color,beach,(z+.91f+.36f*wobble)*3.5f);
                        color=Mix(color,submerged,(z+.015f)*3.65f);
                        }
                        if(fourth && lab==null && z<.46f && rock[k]==0 &&
                            (features==null || features[k]==Feature.None))
                            color=Sediment(color,n,zone,site,z,(X+.5f)/factor,2f*(Y+.5f)/factor);
                        color=Vector3.Lerp(inland,color,coverage);
                    }
                    if(dress && features![k] is Feature.Ford or Feature.Slabs)
                    {
                        var mask=Sample(temp,p,fx,fy);
                        float wx=(X+.5f)/factor,wy=(Y+.5f)/factor;
                        if(features[k]==Feature.Ford)
                            color=CrossingBed(color,mask,n,zone,wx,2*wy,d.Z);
                        else
                            color=WornConcrete(color,mask,new(src.Pixels[4*k],src.Pixels[4*k+1],src.Pixels[4*k+2]),n,zone,wx,wy);
                    }
                    rgba[dest]=Byte(color.X);rgba[dest+1]=Byte(color.Y);rgba[dest+2]=Byte(color.Z);rgba[dest+3]=255;
                }
                total+=nonempty;
            }
            if(climateField!=null && GroundCover>0)FieldMargins(rgba,width,height,join);
            if(Crown!=null)SurfaceIce(rgba,width,height,Crown.Art);
            if(Cliffs is {} kit && hasCliffs && cliffTags is {} labels)
            {
                for(int k=0;k<labels.Length;k++)
                {
                    if(!Face(k)) labels[k]=SoilAt(k) && detail[k].Z< -1.4f ? CliffTag.Soil : CliffTag.Skip;
                    if(cliffZ!=null && (labels[k]==CliffTag.Skip || depth[k]!=src.ZBuffer[k]))cliffZ[k]=0;
                }
                CliffSurface.Paint(src,labels,rgba,left+Pad,top+Pad,factor,Pad,kit,_castOpacity,Mountains,lab,levels:cliffZ,cover:CliffCover,generated:GeneratedRelief,faces:FaceBits,slopeLift:slopeLift);
            }
            else if(cliffs)
            {
                if(Pad>=56) CarveColumns(rgba,width,height);
                else DressCliffs(rgba,width,height);
            }
            hdPixels=total;return rgba;
        }
    }
}
#endif
