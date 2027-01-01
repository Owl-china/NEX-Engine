#if NEX_BETA
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Nex.App;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static class CoastMeadowQualityTests
{
    internal static void Run(TestRunner t)
    {
        var low=GraphicsQuality.Resolve(QualityLevel.VeryLow,0,1920,1080);
        var high=GraphicsQuality.Resolve(QualityLevel.Ultra,0,1920,1080);
        var mid=GraphicsQuality.Resolve(QualityLevel.Medium,0,1920,1080);
        bool field=Environment.GetEnvironmentVariable("NEX_FIELD_ART")!="0";
        CheckStrand(t);
        int[] scales=[low.TerrainFactor,mid.TerrainFactor,high.TerrainFactor];
        t.Check(scales.SequenceEqual(new[]{1,2,4}),"极低、中、超高的草甸地面倍率");
        foreach(int scale in scales)
        {
            var pixels=Pasture(scale);
            t.Check(pixels!=null && pixels.Length==512*256*scale*scale*4 &&
                Enumerable.Range(0,3).All(c=>Seams(512*scale,256*scale,i=>pixels[4*i+c],1.45)),
                "常温草甸真实 BC7 层尺寸和 RGB 横纵接缝 "+scale);
        }
        if(field)CheckPlants(t,low,high);
        CheckFallbacks(t,field,[low.TerrainFactor,high.TerrainFactor]);
    }

    // Compare the wrap step with ordinary adjacent steps, not with zero.
    // Limits are from the two material handoff probes.
    private static bool Seams(int w,int h,Func<int,float> at,double limit)
    {
        double dx=0,dy=0,sx=0,sy=0;
        for(int y=0;y<h;y++)
        for(int x=0;x<w;x++)
        {
            int i=y*w+x;
            float p=at(i);
            if(x==0)sx+=Math.Abs(p-at(i+w-1));else dx+=Math.Abs(p-at(i-1));
            if(y==0)sy+=Math.Abs(p-at(i+w*(h-1)));else dy+=Math.Abs(p-at(i-w));
        }
        return dx>0 && dy>0 && sx*(w-1)<=limit*dx && sy*(h-1)<=limit*dy;
    }

    [UnsafeAccessor(UnsafeAccessorKind.StaticMethod,Name="StrandGrain")]
    private static extern float MeshGrain(OceanMesh? owner,int x,int y);

    private static void CheckStrand(TestRunner t)
    {
        var prior=OceanOptics.Config;
        try
        {
            foreach(var (input,expected) in new[]{("0",0f),("1",1f),("-1",0f),("2",1f),(".5",.5f),("NaN",.5f)})
            {
                var cfg=OceanOptics.Config.Read(UnitRules.ParseSections("[OceanOptics]\nWadingStrand="+input));
                OceanOptics.Config=cfg;
                t.Check(cfg.WadingStrand==expected && StrandMaterial.Strength==expected,
                    "涉水岸滩 INI 实际强度 "+input);
            }
            OceanOptics.Config=OceanOptics.Default;
            t.Check(StrandMaterial.Strength==1,"岸滩默认启用并加载高度图");
            var ridge=StrandMaterial.Ridges;
            t.Check(ridge is {Length:256*256} && ridge.All(float.IsFinite) && Seams(256,256,i=>ridge[i],1.4),
                "真实沙脊 PNG 降采样后横纵接缝及有效值");
            // Walk the mesh across both world axes, then return to the first window.
            float[] Scan(int offset)=>Enumerable.Range(-48,96).Select(i=>MeshGrain(null,i+offset,17-i*2)).ToArray();
            var first=Scan(0);
            var away=Scan(167);
            t.Check(!first.SequenceEqual(away) && first.SequenceEqual(Scan(0)) &&
                first.Select((v,k)=>(v,i:k-48)).All(p=>{
                    int x=p.i,y=17-2*x;
                    int u=(int)Math.Floor((x-y)*30d/16),v=(int)Math.Floor((x+y)*15d/16);
                    return p.v==StrandMaterial.Grain(u,v) && p.v==StrandMaterial.Grain(u+1024,v-512);
                }),"水网格与地面投影对齐，跨负坐标平移、折返和周期回绕");
            const uint sea=0x847035;
            uint Sand(float d,float amount)=>OceanMesh.TransmittedSand(sea,d,amount,0,0,0,0);
            uint near=Sand(.2f,1),far=Sand(4,1);
            t.Check(Sand(1,0)==sea && (near&255)>(near>>16) && (far&255)<(far>>16),
                "零覆盖保留水色，湿沙到外排浅水由暖转青");
        }
        finally { OceanOptics.Config=prior; }
    }

    internal static void CheckDaylight(TestRunner t,OceanMesh sea,GameWorld world)
    {
        var floor=sea.Floor!;
        (byte Marine,byte Sand) Sample(int x,int y,byte coverage=255)
        {
            Span<byte> pair=stackalloc byte[2];
            pair.Clear();
            sea.WriteMarineLight(pair,x,y,coverage);
            return (pair[0],pair[1]);
        }

        var shoal=Sample(4,22,201);
        float sand=OceanMesh.ShelfCover(floor[4,22],4,22,OceanOptics.Config.ShelfRelief);
        t.Check(shoal.Marine==201 && sand is >0 and <1 && shoal.Sand==(byte)(201*sand+.5f) &&
            Sample(4,22,0)==default && Sample(8,8)==default && Sample(6,8)==default,
            "反光 RG 随水面覆盖编码海水和沙床，内湖、陆地与零覆盖不写入");
        var row=Enumerable.Range(18,9).Select(y=>new InlandField.SampleCell(4,y,0,0,false)).ToList();
        sea.Fresh=InlandField.FromCells(new InlandWater(),world.Width,row,row.Select(p=>(p.X,p.Y,0)).ToArray(),false);
        float fresh=sea.Fresh.Get(4,22).Sample(.5f,.5f).W;
        t.Check(fresh>0 && sea.MarineShare(4,22)==1-fresh,"独立淡水场抑制原海格的反光");
        sea.Fresh=InlandField.FromCells(new InlandWater(),world.Width,[],[],true);
        t.Check(!sea.HasMarineLight && Sample(4,22)==default,"城市水域沿用原光照");
        sea.Fresh=null;
        sea.Floor=null;
        t.Check(!sea.HasMarineLight && Sample(4,22)==default,"未绑定水深时跳过自然海面反光");
        sea.Floor=floor;
        t.Check(Sample(4,22,201)==shoal,"恢复原海域后反光遮罩一致");
        CheckDaylightPass(t,sea,world);

        // Water everywhere isolates the district mask from land and shoreline tests.
        const int n=FrontierMap.Width;
        var ocean=new GameWorld(n,n);
        ocean.FillTerrain(0,0,n,n,TerrainType.Water);
        var map=MapFile.CreateTerrain("mask","TEMPERATE",FrontierMap.Size,n,
            Enumerable.Range(0,n*n).Select(i=>new MapTileEntry{X=(short)(i%n),Y=(short)(i/n)}));
        var field=new SkirmishLandscape(map,ocean,new SkirmishArtProfile())
        {
            VolcanicSoil=new AshSoil(GraphicsQuality.Resolve(QualityLevel.VeryLow,0,1920,1080),437)
        };
        sea.Floor=new WaterDepthMap(ocean);
        sea.SetWaterOptics(field,".tem");
        foreach(var center in new[]{FrontierMap.City,FrontierMap.Volcano})
        {
            bool partial=false;
            for(int x=center.X;x>center.X-32;x--)
                partial|=Sample(x,center.Y).Marine is >0 and <255;
            t.Check(Sample(center.X,center.Y)==default && partial,
                "前哨保护核心不写海光，边缘按共角渐变 "+center);
        }
        t.Check(Sample(20,20)==(255,0),"外海保持完整海水权重且无沙床衰减");
        sea.SetWaterOptics(null,string.Empty);
        t.Check(!sea.HasMarineLight && Sample(20,20)==default,"换到非自然场景清除海水来源");
    }

    [UnsafeAccessor(UnsafeAccessorKind.StaticMethod,Name="set_Active")]
    private static extern void SetQuality(GraphicsQuality? owner,GraphicsQuality quality);

    private static void CheckDaylightPass(TestRunner t,OceanMesh sea,GameWorld world)
    {
        var before=GraphicsQuality.Active;
        var sky=new WeatherOverlay { DaylightSea=sea };
        var renderer=new SpriteRenderer();
        sky.SetView(world,0,0,1,viewWidth:960,viewHeight:540);
        sky.Update(.016f,WeatherType.Heat,1,960,540);
        int probes=0;
        bool scoped=true;
        // Decline all line draws. Only inspect the filter while the probe is active.
        sky.WaterProbe=(_,_)=>{probes++;scoped&=ReferenceEquals(sky.HeatGlintFilter,sky.DaylightSea);return false;};
        bool ReachesUpload(WeatherType weather)
        {
            // --quality runs without a window. Only the renderer's explicit
            // no-device guard counts as reaching the texture upload boundary.
            try { sky.DrawGroundWeather(renderer,960,540,weather,false);return false; }
            catch(InvalidOperationException e) when(e.TargetSite?.DeclaringType==typeof(Nex.Engine.Native.DxRenderer)
                && e.TargetSite.Name=="get_Current") { return true; }
        }
        try
        {
            for(int i=1;i<=5;i++)
            {
                SetQuality(null,GraphicsQuality.Resolve((QualityLevel)i,0,1920,1080));
                probes=0;
                bool clear=ReachesUpload(WeatherType.Clear);
                bool heat=ReachesUpload(WeatherType.Heat);
                t.Check(clear==(i>=3) && heat==(i>=3),"晴天和高温天气反光从中档开始请求上传 "+i);
                t.Check(probes>0 && scoped && sky.HeatGlintFilter==null,"高温过滤限于闪点探测，结束后释放 "+i);
            }
            sky.Daylight=0;
            t.Check(!ReachesUpload(WeatherType.Clear) && !ReachesUpload(WeatherType.Heat),"无日光时无额外海面反光");
            sky.ReleaseWeatherTextures();
            t.Check(sky.DaylightSea==null,"换局释放天气层的海面引用");
        }
        finally { SetQuality(null,before); }
    }

    private static void CheckPlants(TestRunner t,GraphicsQuality low,GraphicsQuality high)
    {
        string root=Path.Combine(AppContext.BaseDirectory,"Assets","GroundV3","FieldArt","Ultra","tem");
        bool fine=Ra2Game.UseFieldDetail(high);
        for(int i=1;i<=27;i++)
        {
            string name=$"tree{i:00}";
            var layers=Ra2Game.FieldLayers("tem",name,416,256,true,fine);
            bool ok=false;
            if(layers is {} a)
            {
                var original=PngDecoder.Decode(Path.Combine(root,name+".png"));
                Ra2Game.DecorationSprite? Tree(GraphicsQuality q)=>Ra2Game.DecodeFieldSprite(a.Body,a.Shadow,false,
                    SceneMaterial.Foliage,new LandscapeRules(),true,Ra2Game.UseFieldDetail(q));
                var small=Tree(low);
                var large=Tree(high);
                ok=a.Body.Rgba.AsSpan().SequenceEqual(original.Rgba) && small!=null && large!=null &&
                    small.Width==large.Width && small.Height==large.Height && small.BaseRow==large.BaseRow &&
                    small.Shadow.AsSpan().SequenceEqual(large.Shadow) &&
                    small.Body.Length==small.Width*small.Height*16 && large.Body.Length==small.Body.Length*(fine?4:1);
            }
            t.Check(ok,"常温树主体命中、极低与超高采样尺寸、锚点和投影 "+name);
        }
        var cactus=Ra2Game.FieldLayers("tem","tree28",416,256,true,fine);
        var desert=Ra2Game.FieldLayers("des","tree28",416,256,true,fine);
        t.Check(cactus is {} c && desert is {} d && c.Body.Rgba.AsSpan().SequenceEqual(d.Body.Rgba),
            "常温第 28 棵仍共用沙漠仙人掌");
        for(int i=0;i<6;i++)
        {
            string name="tem_bush_"+i;
            var natural=Ra2Game.FieldLayers("plants",name,160,128,true,false);
            var city=Ra2Game.FieldLayers("plants",name,160,128,false,true);
            var back=Ra2Game.FieldLayers("plants",name,160,128,true,true);
            t.Check(natural is {} a && city is {} b && back is {} r &&
                a.Body.Rgba.AsSpan().SequenceEqual(PngDecoder.Decode(Path.Combine(root,name+".png")).Rgba) &&
                a.Body.Rgba.AsSpan().SequenceEqual(r.Body.Rgba) && !a.Body.Rgba.AsSpan().SequenceEqual(b.Body.Rgba) &&
                a.Shadow.Rgba.AsSpan().SequenceEqual(b.Shadow.Rgba) && a.Shadow.Rgba.Any(p=>p!=0) &&
                Ra2Game.HalfFieldBody(a.Body.Rgba,160,128).Length==160*128*4,
                "自然灌木优先常温主体，城市共用投影，切回不串图 "+name);
        }
    }

    // The production loaders cache their first result for the lifetime of the game.
    // Use fresh managed assemblies instead of resetting private readonly fields or
    // hiding files in the build. The test runner executes these probes serially.
    private static byte[]? Pasture(int scale)=>(byte[]?)typeof(TemperateHd)
        .GetNestedType("Pasture",BindingFlags.NonPublic)!.GetMethod("At")!.Invoke(null,[scale]);

    private static void CheckFallbacks(TestRunner t,bool field,int[] scales)
    {
        string live=AppContext.BaseDirectory;
        var scratch=Directory.CreateTempSubdirectory("NexQuality-");
        try
        {
            string Folder(string part)
            {
                string dir=Path.Combine(scratch.FullName,"Assets",part);
                Directory.CreateDirectory(dir);
                return dir;
            }
            string beach=Folder("GroundV4/Coast"),tem=Folder("GroundV4/tem");
            string plants=Folder("GroundV3/FieldArt/Ultra/plants"),trees=Folder("GroundV3/FieldArt/Ultra/tem");
            if(field)File.Copy(Path.Combine(live,"Assets/GroundV3/FieldArt/Ultra/plants/tem_bush_0.png"),
                Path.Combine(plants,"tem_bush_0.png"));
            var installed=Bake(scales,t);
            foreach(string mode in new[]{"missing","no-print","broken","broken-print"})
            {
                string depth=Path.Combine(beach,"WadingBeach.depth");
                bool hasDepth=mode is "no-print" or "broken-print";
                if(mode=="broken")
                    foreach(string path in new[]{depth,Path.Combine(beach,"SandRipples.png"),Path.Combine(tem,"Pasture.dds"),
                        Path.Combine(trees,"tem_bush_0.png"),Path.Combine(trees,"tree01.png")})
                        File.WriteAllBytes(path,[0,1,2,3]);
                if(hasDepth)
                    File.Copy(Path.Combine(live,"Assets/GroundV4/Coast/WadingBeach.depth"),depth,true);
                var context=new AssemblyLoadContext(null,isCollectible:true);
                try
                {
                    context.LoadFromAssemblyPath(typeof(TemperateHd).Assembly.Location);
                    var type=typeof(CoastMeadowQualityTests);
                    var isolated=context.LoadFromAssemblyPath(type.Assembly.Location).GetType(type.FullName!)!;
                    var probe=isolated.GetMethod(nameof(Probe),BindingFlags.NonPublic|BindingFlags.Static)!
                        .CreateDelegate<Func<string,bool,int[],(float Coast,bool Grass,bool Plants,byte[][] Blocks)>>();
                    var result=probe(scratch.FullName,field,mode=="missing"?scales:[]);
                    t.Check(result.Coast==(hasDepth?1f:0f),"基础岸滩按高度图可用性降级 "+mode);
                    t.Check(result.Grass,"缺失或损坏的草甸回退原地表 "+mode);
                    if(field)t.Check(result.Plants,"灌木回退共享主体、树木返回空供上层回退 "+mode);
                    for(int i=0;i<result.Blocks.Length;i++)
                        t.Check(installed[i].AsSpan().SequenceEqual(result.Blocks[i])==(i%Families.Length!=0),
                            "草甸只影响目标地面 "+Families[i%Families.Length]+" "+scales[i/Families.Length]);
                }
                finally { context.Unload(); }
            }
        }
        finally { scratch.Delete(recursive:true); }
    }

    private static (float,bool,bool,byte[][]) Probe(string root,bool field,int[] scales)
    {
        const string key="APP_CONTEXT_BASE_DIRECTORY";
        object? previous=AppContext.GetData(key);
        float coast;
        bool grass,plants=true;
        try
        {
            AppContext.SetData(key,root+Path.DirectorySeparatorChar);
            if(StrandMaterial.Ridges!=null)throw new InvalidDataException("无有效沙脊图时未回退");
            coast=StrandMaterial.Strength;
            grass=Pasture(1)==null && Pasture(4)==null;
            if(field)
            {
                var bush=Ra2Game.FieldLayers("plants","tem_bush_0",160,128,true,true);
                var shared=PngDecoder.Decode(Path.Combine(root,"Assets/GroundV3/FieldArt/Ultra/plants/tem_bush_0.png"));
                plants=bush is {} a && a.Body.Rgba.AsSpan().SequenceEqual(shared.Rgba) &&
                    Ra2Game.FieldLayers("tem","tree01",416,256,true,true)==null;
            }
        }
        finally { AppContext.SetData(key,previous); }
        // All base materials now read from the real package. Only the lazy
        // pasture result stays absent for this independent reference render.
        return (coast,grass,plants,scales.Length==0?[]:Bake(scales,null));
    }

    private static readonly string[] Families=["clear","green","sandy","water"];

    // Exercise the actual blend functions on a disposable chunk, independent of
    // which climate is visible at a given map spawn.
    [UnsafeAccessor(UnsafeAccessorKind.Method,Name="TurfCover")]
    private static extern float Cover(TemperateHd.Chunk chunk,Vector4 land,float distance,float bank);
    [UnsafeAccessor(UnsafeAccessorKind.Field,Name="arid")]
    private static extern ref float Arid(TemperateHd.Chunk chunk);
    [UnsafeAccessor(UnsafeAccessorKind.Field,Name="ice")]
    private static extern ref float Ice(TemperateHd.Chunk chunk);
    [UnsafeAccessor(UnsafeAccessorKind.Method,Name="DryCoverage")]
    private static extern float DryCover(TemperateHd.Chunk chunk,Vector4 z,Vector3 noise,Vector4 site,
        float exposure,float width);
    [UnsafeAccessor(UnsafeAccessorKind.Method,Name="DryStrand")]
    private static extern Vector3 Dry(TemperateHd.Chunk chunk,Vector3 color,Vector3 sand,Vector4 z,
        Vector3 noise,float mask,float width,float x,float y);

    private static void CheckMasks(TestRunner t,TemperateHd.Chunk chunk)
    {
        float Grass(float distance=-1.6f,float bank=0)=>Cover(chunk,default,distance,bank);
        t.Check(Grass()==1 && Grass(-1.32f)==0 && Grass(bank:.015f)==0 &&
            Grass(-1.45f) is >0 and <1 && Grass(bank:.008f) is >0 and <1,
            "草甸在岸距和水岸权重边界前渐退");
        Arid(chunk)=1;
        bool desert=Grass()==0;
        Arid(chunk)=.25f;
        Ice(chunk)=.25f;
        bool mixed=Grass()==.5f;
        Arid(chunk)=0;
        Ice(chunk)=1;
        t.Check(desert && mixed && Grass()==0,"纯沙漠及雪地不染草，混合区只使用常温权重");
        Ice(chunk)=0;
        var previous=OceanOptics.Config;
        try
        {
            Vector3 Shore(string value,float pond,float moisture=.8f,int span=1)
            {
                OceanOptics.Config=OceanOptics.Default.Read(UnitRules.ParseSections(
                    "[OceanOptics]\nWadingStrand="+value+"\nBeachWidth="+span));
                float width=OceanOptics.Config.BeachWidth*StrandMaterial.Strength;
                float mask=DryCover(chunk,default,default,new(0,moisture,pond,0),1,width);
                return Dry(chunk,new(93,84,56),new(185,161,121),default,default,mask,width,19,-17);
            }
            t.Check(Shore("0",0)!=Shore("1",0) && Shore("0",1)==Shore("1",1),
                "岸滩开关实际改变海边干沙颜色，内湖受保护");
            t.Check(Shore("1",0,.45f).X>Shore("1",0,.45f,0).X &&
                Shore("1",1,.45f)==Shore("1",1,.45f,0) && Shore("1",0,.19f)==Shore("1",0,.19f,0) &&
                Shore("0",0,.45f)==Shore("0",0,.45f,0),
                "只扩大自然海滩的干沙面，内陆、内湖和关闭涉水层时保持原色");
            Ice(chunk)=1;
            t.Check(DryCover(chunk,default,default,new(0,.7f,0,0),1,1)==0,
                "冰盖挡住新增沙面");
            Ice(chunk)=0;
        }
        finally { OceanOptics.Config=previous; }
    }

    private static byte[][] Bake(int[] scales,TestRunner? t)
    {
        var hd=new TemperateHd(Path.Combine(AppContext.BaseDirectory,"Assets",TemperatePack.Folder),"tem");
        var tile=new TmpFile(1,1,60,30,[new TmpImage{TileData=Enumerable.Repeat((byte)1,900).ToArray()}]);
        var pal=Palette.Load(new byte[768]);
        if(t!=null)CheckMasks(t,hd.Create(1,1,0,0,pal,1));
        var result=new System.Collections.Generic.List<byte[]>();
        foreach(int scale in scales)
        {
            var whole=hd.Create(32,16,-16,-8,pal,scale);
            var part=hd.Create(16,16,-16,-8,pal,scale);
            foreach(string family in Families)
            {
                byte[] Draw(TemperateHd.Chunk chunk,int left)
                {
                    chunk.Reset(left,-8,scale);
                    for(int row=-2;row<=2;row++)
                    for(int col=-1;col<=1;col++)
                        chunk.Draw(family,tile,0,col*60+(row&1)*30-30,row*15-14,0,0,null,null,null);
                    var pixels=chunk.Render(out int count,false,null,null);
                    if(count*4!=pixels.Length)throw new InvalidDataException("地面样本未完整覆盖 "+family);
                    return pixels;
                }
                var reference=Draw(whole,-16);
                result.Add(reference);
                if(t==null || family!="clear")continue;
                bool same=true;
                int stride=16*scale*4;
                foreach(int side in new[]{0,1,0})
                {
                    var pixels=Draw(part,-16+16*side);
                    for(int y=0;y<16*scale;y++)
                        same &= pixels.AsSpan(y*stride,stride).SequenceEqual(reference.AsSpan((2*y+side)*stride,stride));
                }
                t.Check(same,"常温实材跨负坐标分块、平移及折返与整块逐字节相同 "+scale);
            }
        }
        var city=FrontierMap.City;
        var vent=FrontierMap.Volcano;
        t?.Check(TemperateHd.Chunk.MeadowExtent((city.X-city.Y)*30,(city.X+city.Y)*30)==0 &&
            TemperateHd.Chunk.MeadowExtent((vent.X-vent.Y)*30,(vent.X+vent.Y)*30)==0 &&
            TemperateHd.Chunk.MeadowExtent(0,0)==1,"前哨城市和火山中心受保护，远处仍允许草甸");
        return result.ToArray();
    }
}
#endif
