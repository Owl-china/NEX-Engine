#if NEX_BETA
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Nex.App;
using Nex.Core;
using System.Numerics;
using Nex.Engine.Formats;
using Nex.Engine.Rendering;

namespace Nex.Tests;

internal static class GraphicsQualityTests
{
    private static void CheckScenePalette(TestRunner t)
    {
        var art=new ScenePalette();
        var kinds=System.Enum.GetValues<Nex.Engine.SceneMaterial>();
        var off=art.Apply(UnitRules.ParseSections("[ScenePalette]\nEnabled=0\n"));
        t.Check(kinds.All(k=>off.Weight(k)==0) && art.Weight(Nex.Engine.SceneMaterial.None)==0,
            "停用统一调色、独立影子和未标记纹理不改原色");
        var custom=off.Apply(UnitRules.ParseSections("[ScenePalette]\nEnabled=1\nGround=0\nMountains=19\nAllied=240\nObjects=40\nWildlife=-1\n"));
        t.Check(custom.Weight(Nex.Engine.SceneMaterial.Ground)==0 && custom.Weight(Nex.Engine.SceneMaterial.Mountain)==.19f &&
            custom.Weight(Nex.Engine.SceneMaterial.Metal)==1 && custom.Weight(Nex.Engine.SceneMaterial.Wildlife)==0,
            "明暗风格按类别独立覆盖并约束强度");
        var next=custom.Apply(UnitRules.ParseSections("[ScenePalette]\nObjects=no-value\nWildlife=67\n"));
        t.Check(next.Weight(Nex.Engine.SceneMaterial.Foliage)==.4f && next.Weight(Nex.Engine.SceneMaterial.Stone)==.4f &&
            next.Weight(Nex.Engine.SceneMaterial.Ore)==.4f && next.Weight(Nex.Engine.SceneMaterial.Wildlife)==.67f &&
            next.Mountains==19 && custom.Wildlife==0,"各地物沿用同一设置，错误值和后续规则不污染原快照");
    }

    private static void CheckUrbanStoneBank(TestRunner t)
    {
        for(int i=1;i<=5;i++)
        {
            var q=GraphicsQuality.Resolve((QualityLevel)i,0,1920,1080);
            t.Check(InlandWater.Detail(q,2,true)==i && InlandWater.Detail(q,2,false)==1 &&
                q.Allows(QualityLevel.Medium)==(i>=3) && q.Allows(QualityLevel.Low)==(i>=2),
                "清水石岸缺材质保留基础水色，低档起有河石，中档起有岸景 "+i);
        }
        const int n=Alluvium.Side;
        var originUv=new Waterfront(64,64).Transform;
        // A 2 by 2 facade over a lower river. Transparent art and opaque black
        // art use the same bounds, enabling an exact coverage and channel check.
        byte[] Render(int alpha,float shift,int water=1)
        {
            var site=new Waterfront(64,64);
            var dst=new byte[4*n*n];
            for(int i=0;i<dst.Length;i+=4)dst[i]=dst[i+2]=dst[i+3]=73;
            const int w=120,h=150;
            var source=new byte[w*h*4];
            for(int j=3;j<source.Length;j+=4)source[j]=(byte)alpha;
            var footprint=new SceneItem(32+shift,32-shift,2,2,null,null,-1);
            site.AddReflection(footprint,2*shift-2,56,w,h,1,source,water,false,false);
            site.BakeReflection(dst);
            return dst;
        }
        var dark=Render(255,0);
        var none=Render(0,0);
        var moved=Render(255,8);
        var lower=Render(255,0,0);
        int Lookup(byte[] dst,float x,float y) =>
            dst[4*((int)((originUv.X*x+originUv.Z)*n)+(int)((originUv.Y*y+originUv.W)*n)*n)+1];
        bool intact=true,empty=true;
        for(int k=0;k<dark.Length;k+=4)
        {
            intact &= dark[k]==73 && dark[k+2]==73 && dark[k+3]==73;
            empty &= none[k+1]==0;
        }
        t.Check(intact && empty && Lookup(dark,0,68)>160 && Lookup(dark,0,64)==0 &&
            Lookup(dark,0,79)==0 && Lookup(lower,0,79)>0,
            "轮廓镜像取水位和建筑等距前缘，只写绿色通道，透明外观无投影");
        t.Check(Lookup(moved,16,68)==Lookup(dark,0,68) && Lookup(moved,0,68)==0 &&
            dark.SequenceEqual(Render(255,0)),
            "移动与折返复现原岸景，水下轮廓不随屏幕重定位");
    }

    private static void CheckVolcanicDetails(TestRunner t)
    {
        const int pixels=768*768*4;
        for(int tier=1;tier<=5;tier++)
        {
            var q=GraphicsQuality.Resolve((QualityLevel)tier,0,1920,1080);
            t.Check(q.UseVolcanicSheet(pixels)==(tier>=2) && !q.UseVolcanicSheet(0) &&
                    !q.UseVolcanicSheet(pixels-1),"火山灰图集按档位载入，缺图或截断时回退 "+tier);
            t.Check(q.VolcanicScatter==(tier>=3) && q.VolcanicRefraction==(tier>=4),
                    "火山灰云反光和热浪分级 "+tier);
            t.Check(q.VentSparks(3)>=55 && q.WeatherCount(820)>=205,
                    "多喷口和极低画质仍能识别喷发 "+tier);
            int before=q.VentSparks(2);
            int steam=q.VentSteamPercent;
            t.Check(steam is >=25 and <=100 && (tier!=1 || steam==25) && (tier!=5 || steam==100) &&
                    q.AshArcBranches==(tier==1?0:tier==2?2:3),"接触蒸汽最低保留四分之一，云内局部闪光分档 "+tier);
            foreach(int site in new[]{12,17,23,16,21,17})
                _=q.VentSparks(site%4 is 0 or 2?1:site%4==1?2:3);
            t.Check(q.VentSparks(2)==before && q.VentSteamPercent==steam && q.UseVolcanicSheet(pixels)==(tier>=2),
                    "跨气候折返不丢失火山装饰预算 "+tier);
        }
    }
    private static void Urban(TestRunner t)
    {
        var q=GraphicsQuality.Resolve(QualityLevel.Ultra,0,1920,1080);
        var low=GraphicsQuality.Resolve(QualityLevel.VeryLow,0,1920,1080);
        var plans=CivicPlan.All;
        t.Check(plans.Keys.Count(id=>id.StartsWith("NXCV"))==100 &&
            Enumerable.Range(1,100).All(n=>plans.ContainsKey($"NXCV{n:000}")),"新增民用建筑连续独立编号");
        t.Check(plans.Values.All(p=>p.W>0 && p.H>0 && p.Storeys>0) && plans["CANEWY01"].W==4,
            "建筑占地使用原格网");
        var deck=new UrbanCrossings.Deck(9,11,4,true,3,true,true);
        var bridge=CivicMesh.Deck(deck,low);
        var fineDeck=CivicMesh.Deck(deck,q);
        t.Check(bridge.Pixels.Length*16==fineDeck.Pixels.Length && bridge.W>160 && bridge.H>70 &&
            (bridge.X,bridge.Y,bridge.W,bridge.H)==(fineDeck.X,fineDeck.Y,fineDeck.W,fineDeck.H) &&
            bridge.Pixels.Any(c=>c>0) && bridge.Pixels.SequenceEqual(CivicMesh.Deck(deck,low).Pixels),
            "桥面在所有画质都与桥台对齐，折返共用同一投影");
        var lamp=CivicMesh.Streetscape["CIVILAMP"];
        var lampBase=CivicMesh.Build(lamp,low);
        var lampFine=CivicMesh.Build(lamp,q);
        t.Check(lampBase.Pixels.Any(c=>c!=0) && lampBase.H<60 && lampBase.X==-(lampBase.W/2) &&
            lampFine.Pixels.Length==lampBase.Pixels.Length*16 &&
            (lampBase.X,lampBase.Y,lampBase.W,lampBase.H)==(lampFine.X,lampFine.Y,lampFine.W,lampFine.H),
            "城市路灯缺图回退展区灯体，极低到超高档落脚点和尺寸一致");
        var plan=plans["NXCV003"];
        var a=CivicMesh.Build(plan,q);
        var b=CivicMesh.Build(plan,low);
        t.Check((a.X,a.Y,a.W,a.H)==(b.X,b.Y,b.W,b.H) && a.Pixels.Length==16*b.Pixels.Length &&
            b.Shadow.Length==0 && a.Shadow.Any(x=>x>0),"画质独立于建筑锚点和占地");
        t.Check(a.Pixels.SequenceEqual(CivicMesh.Build(plan,q).Pixels),"建筑切档重入稳定");
        t.Check(UrbanSurface.Identify("clear",1,false,190,182,166)==UrbanSurface.Kind.Paving &&
            UrbanSurface.Identify("clear",1,true,160,170,80)==UrbanSurface.Kind.Lawn,
            "两个城市剧场分别识别相同名称");
        t.Check(UrbanSurface.Identify("water",1,true,0,0,0)==UrbanSurface.Kind.Open &&
            UrbanSurface.Identify("unknown",1,false,99,99,99)==UrbanSurface.Kind.Detail,
            "保留海面，未知素材使用原图细节");
        var palette=Palette.Load(new byte[768]);
        var urban=new UrbanSurface(palette,false);
        byte[] Render(int x,int width,int factor)
        {
            int pad=UrbanSurface.Pad;
            var surface=new IsoTileSurface(width+2*pad,16+2*pad);
            for(int j=0;j<surface.Height;j++)
            for(int i=0;i<surface.Width;i++)
                surface.Pixels[4*(j*surface.Width+i)]=(byte)(x+i-pad<2?UrbanSurface.Kind.Paving:UrbanSurface.Kind.Brick);
            return urban.Render(surface,x,-12,factor,factor==1?low:q);
        }
        foreach(int f in new[]{1,2,4})
        {
            var first=Render(-16,16,f);
            var right=Render(0,16,f);
            var full=Render(-16,32,f);
            bool match=first.SequenceEqual(Render(-16,16,f));
            for(int j=0;j<16*f;j++){
                int stride=16*f*4;
                match &= first.Skip(j*stride).Take(stride).SequenceEqual(full.Skip(j*stride*2).Take(stride)) &&
                    right.Skip(j*stride).Take(stride).SequenceEqual(full.Skip(j*stride*2+stride).Take(stride));
            }
            t.Check(match,"城市地表平移拼缝与折返 "+f);
        }
    }

    private static void CheckShelfArt(TestRunner t)
    {
        var strand=OceanOptics.Default.Read(UnitRules.ParseSections(
            "[OceanOptics]\nBeachWidth=2\nEbbDetail=-.6\nPeacockBand=.46"));
        var inherited=strand.Read(UnitRules.ParseSections(
            "[OceanOptics]\nBeachWidth=NaN\nEbbDetail=invalid\nPeacockBand=Infinity"));
        t.Check(strand.BeachWidth==1 && strand.EbbDetail==0 && strand.PeacockBand==.46f &&
            inherited==strand && OceanOptics.Default is {BeachWidth:1,EbbDetail:1,PeacockBand:1},
            "自然海滩、潮间带和孔雀绿水域分开限幅与回退");
        var underwater=OceanOptics.Default.Read(UnitRules.ParseSections(
            "[OceanOptics]\nWaveScale=0\nWaveContrast=3\nRockRelief=.37\nLagoonLight=.75"));
        var invalid=underwater.Read(UnitRules.ParseSections(
            "[OceanOptics]\nWaveScale=Infinity\nWaveContrast=NaN\nRockRelief=bad"));
        t.Check(underwater.WaveScale==.5f && underwater.WaveContrast==1.5f && underwater.RockRelief==.37f &&
            underwater.LagoonLight==.75f && invalid==underwater,"共用水面尺寸、明暗、岩架独立限幅并沿用上层合法值");
        t.Check(System.Runtime.InteropServices.Marshal.SizeOf<Nex.Engine.SurfaceLight>()==52*sizeof(float),
            "海洋着色参数恰好占用已有的 52 个根常量，无需扩展根签名");
        t.Check(OceanPrint.Load("absent-optional-print.dds",512,512)==null &&
            SeabedArt.ShelfRock(0)==null,"缺失表面纹理和关闭岩架时回落到基础材质");
        bool disjoint=true;
        foreach(float d in new[]{-.1f,0,.15f,.75f,2,6,10,22,48})
        {
            uint code=OceanMesh.PackColumn(d,.68f,167);
            float restored=5f*(code&255)/(255-(code&255));
            disjoint &= System.MathF.Abs(restored-System.MathF.Max(0,d))<.017f+.028f*System.MathF.Abs(d)
                && (code>>24)==167 && ((code>>16)&255)==255 && ((code>>8)&255)==43;
        }
        for(int n=0;n<=100;n++)
        {
            float t0=n*.01f;
            uint code=OceanMesh.PackLip(t0-.5f,t0,97);
            uint current=OceanMesh.PackCurrent(new(0,t0*2-1,0,0),97);
            disjoint &= (code>>24)==97 && ((code>>16)&255)==255 &&
                ((code>>8)&255) is >=192 and <=239 && ((current>>8)&255) is >=65 and <=191 &&
                System.MathF.Abs((code&255)/255f-t0)<.0021f;
        }
        t.Check(disjoint,"水深、浪缘、入海口流速和泡沫透明度互不串值");
        bool retained=true;
        for(int n=0;n<=100;n++)
        {
            float value=.01f*n;
            uint bare=OceanMesh.PackEbb(value,1-value,0,0,63);
            uint lip=OceanMesh.PackEbb(value,1-value,value-.5f,.5f+.5f*value,207);
            retained &= (bare>>24)==63 && ((bare>>8)&255)==240 &&
                (lip>>24)==207 && ((lip>>8)&255) is >=241 and <=247 &&
                System.MathF.Abs(((bare>>16)&255)/255f-value)<.0021f &&
                System.MathF.Abs(((lip>>16)&255)/255f-value)<.0021f &&
                System.MathF.Abs((bare&255)/255f-(1-value))<.0021f &&
                System.MathF.Abs((lip&255)/255f-value)<.0021f;
        }
        t.Check(retained,"湿沙保留沙面覆盖、退水湿度、泡沫透明度和浪缘位置，标签在普通泡沫之前");
        uint shelf=OceanMesh.PackColumn(.8f,.72f,94);
        foreach(float pressure in new[]{-1f,-.1f,0,.08f,1f})
        {
            var val=OceanMesh.PackPressure(shelf,pressure);
            float decoded=(((val>>16)&255)-127f)/127f;
            t.Check((val&0xff00ffffu)==(shelf&0xff00ffffu) &&
                System.MathF.Abs(decoded-pressure)<.004f && ((val>>16)&255)<255,
                "压水波仅改变盐水标签内的光学分量 "+pressure);
        }
        const int side=OceanPrint.Side,pitch=OceanPrint.Height;
        byte[] first=new byte[side*side*4],second=new byte[first.Length];
        new System.Random(584).NextBytes(first);
        new System.Random(854).NextBytes(second);
        var third=OceanPrint.MakeStrand(null);
        var combined=OceanPrint.Compose(first,second,null,third);
        bool intact=true;
        for(int panel=0;panel<3;panel++)
        for(int y=0;y<pitch;y++)
        for(int x=0;x<pitch;x++)
        {
            int src=4*(((x-1)&(side-1))+side*((y-1)&(side-1)));
            int dst=4*(panel*pitch+x+OceanPrint.Width*y);
            var material=panel==0 ? first : panel==1 ? second : third;
            for(int c=0;c<4;c++) intact &= material[src+c]==combined[dst+c];
        }
        t.Check(intact && OceanPrint.Width==3*pitch &&
            combined.SequenceEqual(OceanPrint.Compose(first,second,null,OceanPrint.MakeStrand(null))),
            "水流浪花、海面和退潮沙纹四边及四角独立回卷，缺少沙纹时重建一致");
        var bottom=new float[WaterLens.Side*WaterLens.Side];
        for(int p=0;p<bottom.Length;p++) bottom[p]=(p%29-14)/14f;
        var sandAtlas=OceanPrint.Compose(first,second,bottom,third);
        bool stableSand=true;
        for(int y=0;y<pitch;y++)
        for(int x=0;x<pitch;x++)
        {
            int left=4*(x+y*OceanPrint.Width),right=left+4*pitch;
            int u=(x-1)&(side-1),v=(y-1)&(side-1);
            byte ridge=(byte)(128+60*WaterLens.Trace(bottom,u*.5f,v*.5f));
            stableSand &= sandAtlas[right+3]==ridge;
            for(int c=0;c<4;c++) stableSand &= sandAtlas[left+c]==combined[left+c];
            for(int c=0;c<4;c++) stableSand &= sandAtlas[right+4*pitch+c]==combined[right+4*pitch+c];
            for(int c=0;c<3;c++) stableSand &= sandAtlas[right+c]==combined[right+c];
        }
        t.Check(stableSand,"透沙层在四边独立平铺，只使用海面材质的第四通道");
        static string Material(string name) =>
            System.IO.Path.Combine(System.AppContext.BaseDirectory,"Assets","WeatherOcean",name);
        if(System.IO.File.Exists(Material("EbbSand.dds")))
            t.Check(OceanPrint.Ebb.Length==first.Length && !third.SequenceEqual(OceanPrint.Ebb) &&
                OceanPrint.Load("EbbSand.dds",384,384)==null,"潮滩素材必须为原尺寸并能恢复独立的砂脊与颗粒");
        if(System.IO.File.Exists(Material("SeaBrush.dds")))
            t.Check(OceanPrint.Relief?.Length==first.Length && OceanPrint.Relief.Any(v=>v>200) &&
                OceanPrint.Load("SeaBrush.dds",384,384)==null,"海面笔触按原尺寸读取，错误尺寸回退");
        var opt=OceanOptics.Default.Read(UnitRules.ParseSections(
            "[OceanOptics]\nLagoonLight=2\nReefMosaic=-.2"));
        var stable=opt.Read(UnitRules.ParseSections(
            "[OceanOptics]\nLagoonLight=NaN\nReefMosaic=Infinity"));
        t.Check(opt.LagoonLight==1 && opt.ReefMosaic==0 && stable==opt,
            "海湾透光和礁床独立限幅，非法值沿用上一层");
        string path=Material("ReefLedge.dds");
        int bytes=SeabedArt.Width*SeabedArt.Height*4;
        if(System.IO.File.Exists(Material("ShelfStone.dds")))
            t.Check(SeabedArt.ShelfRock(1) is {} rock && rock.Length==bytes && rock[3]>=203 &&
                rock.SequenceEqual(SeabedArt.ShelfRock(1)!),"重建岩架仍使用同一套纹理和透明度");
        if(System.IO.File.Exists(Material("KelpGarden.dds")))
            t.Check(OceanPrint.Load("KelpGarden.dds",SeabedArt.Width,SeabedArt.Height)?.Length==bytes,
                "海草与礁床使用相同的投影尺寸");
        byte[] reef=new byte[bytes],meadow=new byte[bytes];
        t.Check(SeabedArt.BlendLedge(path,reef,meadow,0)==0 &&
            SeabedArt.BlendLedge(path+".absent.dds",reef,meadow,1)==0 &&
            !reef.Any(v=>v!=0) && !meadow.Any(v=>v!=0),"关闭和缺图均保留原海床像素");
        if(System.IO.File.Exists(path))
        {
            t.Check(SeabedArt.BlendLedge(path,reef,meadow,1)==1 &&
                reef.Where((_,i)=>i%4==3).All(a=>a==0) && meadow[3]>0 &&
                !reef.SequenceEqual(meadow),"海草和活礁保持独立，活礁不改原透明度");
        }
        byte[] field=Enumerable.Repeat((byte)218,256*256*4).ToArray();
        byte[] repeat=(byte[])field.Clone(), atlas=new byte[512*512*4];
        OceanMesh.ShapeWavelets(field,atlas,1);
        OceanMesh.ShapeWavelets(repeat,null,1);
        bool wrapped=field.SequenceEqual(repeat) && field.Any(v=>v!=218);
        for(int y=0;y<512;y++)
        for(int x=0;x<512;x++){
            int k=4*(x+512*y);
            wrapped &= atlas[k+2]==field[4*SeaWaves.Index(x,y)] &&
                (atlas[k]|atlas[k+1]|atlas[k+3])==0;
        }
        t.Check(wrapped,"独立海面和混合水域取样一致，折返重建不改泡沫与法线");
    }

    private static void CheckWater(TestRunner t)
    {
        CheckShelfArt(t);
        OceanSurfaceTests.Run(t);
        var optics=OceanOptics.Default;
        for(int i=1;i<=5;i++)
        {
            var quality=GraphicsQuality.Resolve((QualityLevel)i,0,1920,1080);
            var stage=optics.Select(quality,null,true);
            var surf=OceanMesh.SurfMaterial.Select(optics,quality);
            t.Check(surf.Film>0 && surf.Lace>0 && (surf.Lace==1)==(i>=4) &&
                (surf.Light>0)==(i>=3) && (surf.Refraction>0)==(i>=3) &&
                OceanMesh.SurfMaterial.Select(optics with {ShoreBreak=0},quality).Light==0,
                "冲滩薄膜常驻，中档起启用光纹，高档保留完整泡沫孔隙 "+i);
            t.Check(stage.Stage==2 && stage.Swell>0 && stage.Clarity>0,
                "近海与外海基础层在每档都可读 "+i);
            t.Check((stage.Reflection>0)==(i>=2) && (stage.Caustics>0)==(i>=3) &&
                (stage.Refraction>0)==(i>=3) && (stage.Shafts>0)==(i>=4) &&
                stage.Motes==(i<4?0:quality.ParticlePercent*.01f),"水下细节按实际画质分档 "+i);
            var first=optics.Select(quality,"1",true);
            t.Check(first.Stage==1 && first.Swell>0 && first.Caustics+first.Refraction+
                first.Motes+first.Shafts==0,"第一阶段不执行新增的水下着色 "+i);
            t.Check(optics.Select(quality,"0",true)==default &&
                optics.Select(quality,"2",false)==default,"关闭或管线缺失时走兼容路径 "+i);
        }

        t.Check(optics.Next(2)==0 && optics.Next(0)==1 && optics.Next(1)==2 &&
            (optics with {Stage=1}).Next(1)==0,"同一镜头循环切换时不越过启用的阶段");
        var rules=optics.Read(UnitRules.ParseSections("[OceanOptics]\nStage=1\nSwell=.42\nClarity=0\nReflection=1.8"));
        var surfRules=optics.Read(UnitRules.ParseSections("[OceanOptics]\nShorePeriod=1\nShoreVariation=-2\nShoreOverlap=.4\n"+
            "ShoreReach=4\nShoreWetSeconds=37\nShoreLight=0\nShoreFilm=.5\nFoamLace=NaN"));
        t.Check(surfRules.Surf==new SurfProfile(3,0,.4f,1.5f,9) && surfRules.ShoreLight==0 &&
            surfRules.ShoreFilm==.5f && surfRules.FoamLace==1,
            "拍岸时序、湿痕、薄膜、光纹按海洋配置覆盖、限幅并拒绝非有限值");
        var local=rules.Read(UnitRules.ParseSections("[oceanoptics]\nStage=2\nMotes=-2\nSHAFTS=.35 ; 覆盖\nCaustics=NaN"));
        t.Check(rules.Stage==1 && local.Stage==2 && local.Swell==.42f && local.Reflection==1.5f &&
            local.Clarity==0 && local.Shafts==.35f && local.Motes==0 && local.Caustics==1,
            "海洋 INI 按顺序覆盖，保留缺省值，拒绝非数，限制强度");
        t.Check(System.Runtime.InteropServices.Marshal.SizeOf<Nex.Engine.SeafloorLight>()==13*16,
            "海床根常量不越过现有 13 组向量预算");
        Vector2 Project(Vector2 camera,float z)
        {
            var tile=new Vector2(-122.5f,-334.75f)*z-camera;
            var screen=tile+new Vector2(30+17*30,-7*15)*z;
            var origin=OceanOptics.Origin(tile,z);
            return new((screen.X-origin.X)*origin.Z,(screen.Y-origin.Y)*origin.W);
        }
        var start=Project(Vector2.Zero,1);
        foreach(var zoom in new[]{.33f,.71f,1.57f,2.35f,1f})
        {
            var other=Project(new Vector2(512,-190),zoom);
            t.Check(Vector2.Distance(other,start)<.0001f && Project(Vector2.Zero,1)==start,
                "海洋局部坐标在平移、缩放和折返后不跳变 "+zoom);
        }

        byte[] full=new byte[257*257*4], bands=new byte[1280*65*4];
        WaterLens.Copy(full,257,0,0,false);
        WaterLens.Copy(bands,1280,0,0,true);
        bool seams=true, varying=false;
        for(int y=0;y<=256;y++)
        for(int x=0;x<=256;x++)
        for(int c=0;c<4;c++)
        {
            var expected=full[((y&255)*257+(x&255))*4+c];
            int strip=System.Math.Min(y/64,3);
            seams &= full[(y*257+x)*4+c]==expected;
            seams &= bands[((y-strip*64)*1280+x+strip*257)*4+c]==expected;
            if(y>0 && y%64==0)
                seams &= bands[(64*1280+x+(y/64-1)*257)*4+c]==expected;
            varying |= expected!=full[c];
        }
        t.Check(seams && varying,"焦散场在原图边界和四条图集接缝上逐通道一致");
    }

    private static void CheckClimateTerrain(TestRunner t)
    {
        int[] covers={0,35,65,100,100};
        for(int tier=1;tier<=5;tier++)
        {
            var q=GraphicsQuality.Resolve((QualityLevel)tier,0,1920,1080);
            t.Check(q.CoverPercent==covers[tier-1] && q.SceneryShadows==(tier>1),
                "林下覆盖、树冠与沉积遵守地表预算 "+tier);
            t.Check(q.FieldDetail==(tier>=4),"自然对象从高档开始上传完整采样 "+tier);
            t.Check(q.SnowRims==(tier>=2)&&q.SnowTread==(tier>=4),"雪地车辙低档起有雪边，高档起有胎纹 "+tier);
        }
        var tiles=new MapTileEntry[31*31];
        for(short y=0;y<31;y++) for(short x=0;x<31;x++)
            tiles[y*31+x]=new MapTileEntry{X=x,Y=y};
        var world=new GameWorld(31,31);
        world.FillTerrain(0,0,31,31,TerrainType.Clear);
        world.FillTerrain(7,7,4,4,TerrainType.Water);
        world.FillTerrain(0,20,6,5,TerrainType.Water);
        var sea=new OceanMesh{Floor=new WaterDepthMap(world)};
        var profile=new SkirmishArtProfile{Seed=437,GroundStrength=65};
        foreach(var tag in new[]{"TEMPERATE","SNOW","DESERT"})
        {
            var map=MapFile.CreateTerrain("terrain",tag,16,31,tiles);
            var field=new SkirmishLandscape(map,world,profile);
            sea.SetWaterOptics(field,tag switch {"SNOW"=>".sno","DESERT"=>".des",_=>".tem"});
            t.Check(sea.HasMarineLight && sea.MarineShare(2,22)==1 && sea.MarineShare(8,8)==0 &&
                sea.MarineShare(6,8)==0 && sea.MarineShare(-1,0)==0,"日光区分外海、内湖、陆地和图外 "+tag);
            bool ok=field.BasinCorners(8,8)==Vector4.One && field.BasinCorners(2,22)==Vector4.Zero;
            for(int y=0;y<30;y++) for(int x=0;x<30;x++)
            {
                var a=field.BasinCorners(x,y);
                var b=field.BasinCorners(x+1,y);
                var c=field.BasinCorners(x,y+1);
                ok &= a.Y==b.X && a.W==b.Z && a.Z==c.X && a.W==c.Y;
            }
            t.Check(ok && field.BankAt(-30,255)==1 && world.TerrainAt(6,8)==TerrainType.Clear &&
                world.TerrainAt(7,8)==TerrainType.Water,"水岸共享角点、内外海和原始通行 "+tag);
        }
        CoastMeadowQualityTests.CheckDaylight(t,sea,world);
        var raw=new byte[768];
        raw[3]=55;raw[4]=18;raw[5]=5;
        var pal=Palette.Load(raw);
        var tile=new TmpImage{TileData=Enumerable.Repeat((byte)1,900).ToArray()};
        var survey=new RoadSurvey();
        for(int i=-8;i<=8;i++)survey.Add(i*30-30,i*15-15,tile,pal,false,false,null,null);
        var whole=new Vector2[64*32];
        var sample=new Vector2[32*32];
        survey.Fit(-32,-16,64,32,whole);
        bool fit=whole.Any(x=>x.Y>.1f);
        foreach(int block in new[]{0,1,0})
        {
            survey.Fit(-32+block*32,-16,32,32,sample);
            for(int y=0;y<32;y++)for(int x=0;x<32;x++)
                fit &= whole[y*64+x+block*32]==sample[y*32+x];
        }
        t.Check(fit,"土路跨越负坐标，平移、分块和折返方向一致");
    }

    private static void CheckCliffChart(TestRunner t,int id)
    {
        if(id==0)
        {
            // A three-pixel shelf reaches 3/5 occupancy in the 5x5 TMP filter.
            // The fourth component holds a cave pool unrelated to support.
            var strip=Enumerable.Repeat(new Vector4(-3,0,0,1),225).ToArray();
            int k=112;
            strip[k]=new Vector4(-1.8f,0,0,1);
            bool isolated=CliffSurface.LedgeSupport(strip,k,15)==0;
            for(int x=0;x<15;x++)strip[7*15+x]=new Vector4(1,0,0,0);
            t.Check(isolated && CliffSurface.LedgeSupport(strip,k,15)==1 &&
                CliffSurface.LedgeSupport(strip,k-3*15,15)==1,"不把孤点扩展为悬空碎片，保留狭窄岩台及其边缘");
        }
        string name=new[]{"Sandstone","Alpine","Glacier","Temperate"}[id];
        string root=System.IO.Path.Combine(System.AppContext.BaseDirectory,"Assets","GroundV4","CliffFaces");
        string prefix=System.IO.Path.Combine(root,"Relief",name);
        bool present=System.IO.File.Exists(prefix+"_Color.dds") && System.IO.File.Exists(prefix+"_Profile.png");
        var off=new CliffArt().Apply(UnitRules.ParseSections("[CliffArt]\nFieldModels=0"));
        var on=off.Apply(UnitRules.ParseSections("[CliffArt]\nFieldModels=1"));
        t.Check(new CliffArt().FieldModels && !off.FieldModels && on.FieldModels &&
            !off.Apply(UnitRules.ParseSections("[CliffArt]\nFieldModels=bad")).FieldModels,"实景模型开关支持覆盖和无效值回退 "+name);
        string climate=id==0?"des":id==3?"tem":"sno";
        foreach(int tier in new[]{1,5})
        {
            var q=GraphicsQuality.Resolve((QualityLevel)tier,0,1920,1080);
            var kit=new CliffKit(on,q,climate,root);
            var chart=kit.Projection(id);
            t.Check(new CliffKit(off,q,climate,root).Projection(id)==null &&
                new CliffKit(on with {ModelStrength=0},q,climate,root).Projection(id)==null &&
                new CliffKit(on,q,"lun",root).Projection(id)==null &&
                new CliffKit(on,q,climate,System.IO.Path.Combine(root,"absent")).Projection(id)==null,
                "关闭或缺失实景模型时不装入贴图 "+name+tier);
            t.Check(present==(chart!=null),"成对装入色彩图和深度图 "+name+tier);
            if(chart==null)continue;
            t.Check(chart==kit.Projection(id) && chart.Bytes==(tier==1?4:16)*1024*1024,
                "同一局复用投影且按档位限制驻留大小 "+name+tier);
            bool stable=true,raised=false,cut=false,light=false,occluded=false;
            for(int j=-86;j<123;j+=5)
            for(int i=-313;i<293;i+=7)
            {
                var uv=new Vector2(i-.0625f,j+.1875f);
                var a=chart.Sample(uv,out var c);
                var b=chart.Sample(uv+new Vector2(512,256),out var d);
                stable&=Vector4.Distance(a,b)<.0001f && Vector3.Distance(c,d)<.0001f &&
                    System.MathF.Abs(a.X-chart.Depth(uv))<.0001f && a.X>0 && a.X<=20;
                raised|=a.W>.06f;cut|=a.W<-.06f;light|=a.Y>.5f;occluded|=a.Z>.2f;
            }
            t.Check(stable && raised && cut && light && occluded,
                "模型负坐标与环绕采样一致，岩棱、裂口、向光与遮挡均保留 "+name+tier);
        }
    }

    public static void Run(TestRunner t)
    {
        t.Check(OceanMesh.SandCover(WaterKind.Beach,1)>OceanMesh.SandCover(WaterKind.Beach,WaterDepthMap.BeachWidth)
            && OceanMesh.SandCover(WaterKind.Beach,WaterDepthMap.BeachWidth)>OceanMesh.SandCover(WaterKind.Shallow,0)
            && OceanMesh.SandCover(WaterKind.Shallow,0)>0,"涉水内排到浅海保持透沙层次");
        t.Check(new[]{WaterKind.None,WaterKind.Deep,WaterKind.Coastal,WaterKind.Ocean}.All(k=>OceanMesh.SandCover(k,0)==0)
            && OceanMesh.SandLight(0x335588,0,.3f,12,0)==0x335588,"无沙区保持水色");
        t.Check(OceanOptics.Default.Read(UnitRules.ParseSections("[OceanOptics]\nSandTransmission=0\n")).SandTransmission==0
            && OceanOptics.Default.Read(UnitRules.ParseSections("[OceanOptics]\nSandTransmission=2\n")).SandTransmission==1,
            "沙底透光开关与上限");
        t.Check(OceanMesh.ShelfReady,"共享沙洲和沙脊高度图加载成功");
        var shelf=new WaterTile(WaterKind.Shallow,2,2,2,2,0);
        var widths=Enumerable.Range(0,40).Select(i=>OceanMesh.ShelfCover(shelf,i,24,1)).ToArray();
        t.Check(widths.Min()>.4f && widths.Max()-widths.Min()>.25f,"浅海沙脊和槽沟保留透光下限");
        t.Check(OceanMesh.ShelfCover(shelf with { Pond=true },5,9,1)==OceanMesh.SandCover(WaterKind.Shallow,0)
            && OceanMesh.ShelfCover(shelf with { Kind=WaterKind.Deep },5,9,1)==0
            && OceanMesh.ShelfCover(shelf,5,9,0)==OceanMesh.SandCover(WaterKind.Shallow,0),"内湖深海和旧海床回退");
        var sandWorld=new GameWorld(28,28);
        sandWorld.FillTerrain(2,2,23,23,TerrainType.Water);
        var seaFloor=new WaterDepthMap(sandWorld);
        bool seam=true,hasSand=false;
        for(int sy=0;sy<27;sy++)
        for(int sx=0;sx<27;sx++)
        {
            var at=OceanMesh.SandCorners(seaFloor,sx,sy,Vector4.One,1);
            var right=OceanMesh.SandCorners(seaFloor,sx+1,sy,Vector4.One,1);
            var down=OceanMesh.SandCorners(seaFloor,sx,sy+1,Vector4.One,1);
            seam&=at.Y==right.X && at.W==right.Z && at.Z==down.X && at.W==down.Y;
            hasSand|=at.X>0;
        }
        t.Check(hasSand && seam,"涉水和浅海四角权重连续且地图边界安全");
        t.Check(OceanMesh.SandCorners(seaFloor,2,2,Vector4.Zero)==Vector4.Zero,"保护区域沙底遮罩为零");
        CoastMeadowQualityTests.Run(t);
        GraphicsProfileTests.Run(t);
        AlliedRadarTests.Run(t);
        PowerMeterTests.Run(t);
        PowerPresentationTests.Quality(t);
        WindFoamTests.Run(t);
        MarineBreakTests.Run(t);
        VirtualGroundTests.Run(t);
        CheckScenePalette(t);
        SnowTrackTests.Run(t);
        {
            var palette=new int[256];palette[1]=2;
            var shore=new Shoreline(6,new byte[36],palette);
            var waterBlue=new TmpImage{TileData=Enumerable.Repeat((byte)1,900).ToArray()};
            var world=new GameWorld(6,6);
            shore.RegisterInset(new MapTileEntry{X=2,Y=2},waterBlue,"clifx",world);
            shore.RegisterInset(new MapTileEntry{X=3,Y=2},waterBlue,"wclifx",world);
            t.Check(!shore.HasChannel(2,2) && shore.HasChannel(3,2),"同色的冰壁不漏水，冰岸保留水面");
            CheckCliffChart(t,3);
            foreach(int id in new[]{0,1,2})
            {
                CheckCliffChart(t,id);
                var model=Outcrop.For(id);
                bool raised=false,cut=false,stable=true;
                for(int j=-30;j<=30;j+=3)
                for(int i=-73;i<=73;i+=2)
                {
                    var profile=model.Ridge(i+.25f,j-.125f);
                    var wrapped=model.Ridge(i+.25f+1024f/3,j-.125f+512f/3);
                    stable&=System.MathF.Abs(profile-wrapped)<.001f && System.MathF.Abs(profile)<=1;
                    raised|=profile>.15f;
                    cut|=profile<-.15f;
                }
                t.Check(stable && raised && cut,"岩棱和裂缝有正负起伏且跨越模型边界连续 "+id);
                var a=model.Sample(-24,-12);
                t.Check(model==Outcrop.For(id) && Vector4.Distance(a,model.Sample(-24+1024f/3,-12+512f/3))<.001f,
                    "三维崖体投影周期与负坐标一致 "+id);
            }
        }
        foreach(int tier in new[]{1,2,3,4,5,1,5})
            t.Equal(tier-1,GraphicsQuality.Resolve((QualityLevel)tier,0,1920,1080).ConsoleLightLayers,
                "盟军侧栏光效分级可折返，主体图标不依赖增强贴图 "+tier);
        foreach(int tier in new[]{1,3,5,1})
            foreach(var size in new[]{(1280,720),(1920,1080)})
                t.Check(GraphicsQuality.Resolve((QualityLevel)tier,0,size.Item1,size.Item2).DrawerGlass==(tier>=3),
                    "副屏玻璃效果随画质折返，与视口和素材无关 "+tier);
        CheckWater(t);
        CheckClimateTerrain(t);
        CheckVolcanicDetails(t);
        VolcanicRenderTests.Run(t);
        VolcanicTerrainTests.Run(t);
        VolcanicTerrainTests.CheckRift(t);
        VolcanicActivityTests.Run(t);
        SeaEruptionTests.Run(t);
        VolcanicTerrainTests.CheckShore(t);
        CalderaTests.Run(t);
        CheckUrbanStoneBank(t);
        ShelfHabitatTests.Run(t);
        SnowShoreTests.Run(t);
        UrbanHarborTests.Run(t);
        LunarTerrainTests.Run(t);
        InlandWaterTests.Run(t);
        t.Check(WeatherOverlay.SurfaceReflection(WeatherType.Clear) &&
            WeatherOverlay.SurfaceReflection(WeatherType.Heat) &&
            WeatherOverlay.SurfaceReflection(WeatherType.Aurora) &&
            !WeatherOverlay.SurfaceReflection(WeatherType.Smog) &&
            !WeatherOverlay.SurfaceReflection(WeatherType.Sandstorm) &&
            !WeatherOverlay.SurfaceReflection(WeatherType.HeavySnow),
            "水面反光先于单位提交，雾霾、风沙与雪粉仍在上方");
        var lunarLow=GraphicsQuality.Resolve(QualityLevel.VeryLow,0,1920,1080);
        var lunarUltra=GraphicsQuality.Resolve(QualityLevel.Ultra,0,1920,1080);
        t.Check(!lunarLow.SceneryShadows && LunarDaylight.Refresh(lunarLow)==0 &&
            lunarUltra.MountainShadows && LunarDaylight.Refresh(lunarUltra)==.08f,"月面极低档保留基础照明，超高档启用动态投影");
        LunarDaylight ReadDay(string text,LunarDaylight d)=>d.Apply(IniFile.ParseText("[LunarDaylight]"+System.Environment.NewLine+text).GetSection("LunarDaylight"));
        var baseDay=new LunarDaylight();
        var faster=ReadDay("CycleSeconds=30",baseDay);
        t.Check(baseDay.Advance(0,15)==.1f && faster.Advance(0,15)==.5f &&
            ReadDay("CycleSeconds=NaN",faster).Seconds==30 && ReadDay("TransitSeconds=0",faster).Transit==0 &&
            ReadDay("Enabled=no",faster).Enabled==false,"月面日照时钟服从 INI 覆盖、关闭与无效值回退");
        t.Check(baseDay.Apply(null)==baseDay && ReadDay("EclipseSeconds=999",baseDay).Eclipse==90,
            "无增强素材使用基础光照，日食时长不越界");
        var sunMap=new LunarShade();
        var lander=new LunarArt();
        lander.PrepareShadow(LunarArt.Form.Lander);
        void Shadow(float x,float az){
            System.Array.Clear(sunMap.Pixels);
            lander.ProjectShadow(sunMap,new Vector2(x,0),1,new Vector2(az,.45f));
        }
        Shadow(0,1.3f);
        var firstCast=sunMap.Pixels.ToArray();
        Shadow(-500,-1.3f);
        bool different=!firstCast.SequenceEqual(sunMap.Pixels);
        Shadow(0,1.3f);
        t.Check(different && firstCast.SequenceEqual(sunMap.Pixels),"月面登月舱投影平移与折返一致");
        sunMap.Dispose();
        FootWaveTests.Run(t);
        AlliedFeedbackTests.Run(t);
        WeaponPresentationTests.Run(t);
        Urban(t);
        CliffArtTests.Run(t);
        UrbanArtTests.Run(t);
        SkirmishMountainTests.Run(t);
        int[] old = [1,3,1,2,4,1,1];
        var upgraded = CommandSettings.Normalize(old);
        t.Check(upgraded.Take(7).SequenceEqual(old) && upgraded[7]==0,"原界面设置完整保留，画质默认为自动");
        t.Equal(0,CommandSettings.Normalize(null)[7],"初次启动使用自动档");
        t.Equal(0,CommandSettings.Normalize([0,0,0,1,3,0,0,99])[7],"损坏的画质值回到自动");
        {
            var rule = new LandscapeRules();
            LandscapeRules Shadows(int percent) => rule.Overlay(UnitRules.ParseSections(
                $"[NaturalLandscape]\nEnabled=0\nShadowPercent={percent}\n"));
            byte[] cast = [1,2,3,0, 4,5,6,200, 7,8,9,255];
            rule.ScaleShadow(cast,.5f);
            t.Check(cast.SequenceEqual(new byte[]{1,2,3,0, 4,5,6,118, 7,8,9,150}) &&
                rule.ShadowAlpha(110)==130, "投影仅加深已有遮罩，保留透明背景、颜色和原版树石回退");
            var baseline = Shadows(100);
            t.Check(Enumerable.Range(0,256).All(a=>baseline.ShadowAlpha((byte)a)==a &&
                baseline.ShadowAlpha((byte)a,.5f)==System.MathF.Round(a*.5f)),
                "100% 逐级恢复树木、地被和岩石原有透明度");
            t.Check(Enumerable.Range(0,255).All(a=>rule.ShadowAlpha((byte)a)>=a &&
                rule.ShadowAlpha((byte)a)<=rule.ShadowAlpha((byte)(a+1))) &&
                rule.ShadowAlpha(200)==210 && rule.ShadowAlpha(240)==243 && rule.ShadowAlpha(255)==255,
                "岩石深影保持明暗次序，不大面积压到纯黑");
            t.Check(!baseline.Enabled && Shadows(8).ShadowAlpha(100)==50 &&
                Shadows(218).ShadowAlpha(100)==150 && Shadows(115).ShadowAlpha(100)==115 &&
                baseline.Overlay(UnitRules.ParseSections("[NaturalLandscape]\nShadowPercent=bad\n")).ShadowPercent==100,
                "地形对象投影独立于选种开关，分层覆盖、越界和无效值处理");
            t.Check(LandscapeRules.NaturalTheater(".tem","TEMPERATE") && LandscapeRules.NaturalTheater(".sno","SNOW") &&
                LandscapeRules.NaturalTheater(".des","DESERT") && !LandscapeRules.NaturalTheater(".urb","URBAN") &&
                !LandscapeRules.NaturalTheater(".ubn","NEWURBAN") && !LandscapeRules.NaturalTheater(".tem"," urban ") &&
                !LandscapeRules.NaturalTheater(".tem","NEWURBAN") && !LandscapeRules.NaturalTheater(".lun",null),
                "自然地形不改变城市、新城市和月面，含借用温带素材时");
            byte[] sample = [100,60,20,255, 0,255,0,0, 230,230,255,0, 20,40,60,255];
            byte[] small = Ra2Game.HalfFieldBody(sample,1,1);
            t.Check(small.SequenceEqual(new byte[]{60,50,40,128}) &&
                Ra2Game.HalfFieldBody(new byte[16],1,1).All(v=>v==0),"新版自然主体缩小保留枝叶颜色与透明度");
            var field=System.IO.Path.Combine(System.AppContext.BaseDirectory,"Assets","GroundV3","FieldArt");
            if (System.IO.Directory.Exists(field) && System.Environment.GetEnvironmentVariable("NEX_FIELD_ART")!="0")
            {
                foreach (var climate in new[]{"tem","sno","des"})
                {
                    int treeCount=climate=="des"?36:28;
                    for(int i=1;i<=treeCount+12;i++)
                    {
                        bool rock=i>treeCount;
                        var id=rock?i-treeCount:i;
                        string key=(rock?"rock":"tree")+id.ToString("D2");
                        var art=Ra2Game.FieldLayers(climate,key,rock?224:416,rock?240:256,true,true);
                        t.Check(art is {} sprite && sprite.Body.Width==2*sprite.Shadow.Width &&
                            sprite.Shadow.Rgba.Any(v=>v!=0),"自然对象主体和投影 "+climate+"/"+key);
                    }
                    foreach(string type in new[]{"gold","gem"})
                    for(int i=0;i<24;i++)
                    {
                        var key=type+i.ToString("D2");
                        t.Check(new[]{120,240}.All(size=>{
                            var dir=size==240?"Ultra":"";
                            var file=System.IO.Path.Combine(field,dir,"ore",climate,key+".png");
                            return Bc7Dds.ForPng(file,size,size)!=null ||
                                System.IO.File.Exists(file) && Nex.Engine.PngDecoder.Decode(file).Width==size;
                        }),"同一气候的矿床两种采样 "+climate+"/"+key);
                    }
                }
                var city=Ra2Game.FieldLayers("tem","tree04",416,256,false,true);
                var natural=Ra2Game.FieldLayers("tem","tree04",416,256,true,true);
                var again=Ra2Game.FieldLayers("tem","tree04",416,256,true,true);
                t.Check(city is {} c && natural is {} n && again is {} r &&
                    c.Shadow.Rgba.SequenceEqual(n.Shadow.Rgba) && !c.Body.Rgba.SequenceEqual(n.Body.Rgba) &&
                    n.Body.Rgba.SequenceEqual(r.Body.Rgba),"城市与自然地形只共用投影，切换后重新加载不变");
                t.Check(Ra2Game.FieldLayers("tem","rock06",224,240,false,true)==null &&
                    Ra2Game.FieldLayers("tem","tree99",416,256,true,true)==null,
                    "城市不加载扩展岩石，缺图不查历史版本");
            }

            var config=rule.Overlay(Nex.Core.UnitRules.ParseSections(
                "[NaturalLandscape]\nRockVariants=8\nGroveMix=100\nTall=9,12,0,44\nEdge=3\nEdgeCover=101\n"));
            int SelectAt(int x,int y) => config.Species(x,y,28,5,false,false,.9f,.8f,.25f);
            int first=SelectAt(36,28), adjacent=SelectAt(37,28);
            _=SelectAt(640,17);
            t.Check(first==8 && adjacent==11 && SelectAt(36,28)==first && config.EdgeCover==100 &&
                config.Species(36,28,28,5,false,false,.2f,.8f,.25f)==2 && config.RockVariants==8,
                "INI 选种与密度覆盖，邻格错开，远距离平移折返后不换树");
            var off=config.Overlay(Nex.Core.UnitRules.ParseSections("[NaturalLandscape]\nEnabled=0\nGroveMix=0\n"));
            t.Check(!off.Enabled && LandscapeRules.NaturalTheater(".tem",null) && off.RockVariants==8 &&
                off.Species(36,28,28,5,false,false,.9f,.1f,.25f)==5,"关闭规则与分层覆盖");
            t.Check(rule.BankPick(.25f,.75f,.1f)==.75f && rule.BankPick(.25f,.75f,.95f)==.25f,
                "岸边小物成组并保留个体差异");
            var grove=new VegetationNeighborhood(8,2);
            grove.Note(0,0,false);
            grove.Note(1,1,false);
            grove.Note(2,2,true);
            grove.Note(7,7,true);
            t.Check(grove.Trees(0,0)==2 && grove.Rocky(0,0) && grove.Trees(3,3)==1 &&
                !grove.Rocky(7,0) && grove.Rocky(6,6) && grove.Trees(7,7)==0,"林缘和岩石邻域不跨行");
        }


        var factors = new[]{1,1,2,2,4};
        int previous=0;
        for(int i=1;i<=5;i++)
        {
            upgraded[7]=i;
            var read = CommandSettings.Normalize(JsonSerializer.Deserialize<int[]>(JsonSerializer.Serialize(upgraded)));
            t.Equal(i,read[7],"画质存档往返 "+i);
            var q = GraphicsQuality.Resolve((QualityLevel)i,0,3840,2160);
            int sparks=Enumerable.Range(0,100).Count(k=>q.CrashParticleVisible(k,false));
            int smoke=Enumerable.Range(0,100).Count(k=>q.CrashParticleVisible(k,true));
            t.Check(sparks==q.ParticleCount(100) && smoke==q.WeatherCount(100),
                "坠毁画质保留基本烟迹，火星使用档位预算 "+i);
            t.Check(Enumerable.Range(0,100).Select(k=>q.CrashParticleVisible(k,false)).Reverse()
                .SequenceEqual(Enumerable.Range(0,100).Reverse().Select(k=>q.CrashParticleVisible(k,false))),
                "镜头折返保持同一批碎屑 "+i);
            t.Equal((QualityLevel)i,q.Level,"手动配置优先 "+i);
            t.Equal(factors[i-1],q.TerrainFactor,"地表倍率上限 "+i);
            t.Equal(i+1,q.HullWashSamples,"舰船每舷采样上限 "+i);
            t.Equal(16+q.ParticleCount(80),q.BreakupParticles,"触底爆炸保底气泡与附加微粒 "+i);
            CheckWashPan(t,q);
            t.Check(q.CacheMiB>previous && q.WeatherCount(100)>=25,"缓存分级与天气提示 "+i);
            previous=q.CacheMiB;
            t.Equal(1, TemperateView.TargetFactor(1f,q.TerrainFactor),"远景先铺 1× "+i);
            t.Equal(System.Math.Min(2,factors[i-1]), TemperateView.TargetFactor(1.5f,q.TerrainFactor),"中景倍率 "+i);
            t.Equal(factors[i-1], TemperateView.TargetFactor(3f,q.TerrainFactor),"近景遵守画质上限 "+i);
            var pool=TemperateView.CreatePixelPool(q.TerrainFactor);
            int bytes=256*256*4*q.TerrainFactor*q.TerrainFactor;
            var tiles=Enumerable.Range(0,32).Select(_=>pool.Rent(bytes)).ToArray();
            t.Check(tiles.All(b=>b.Length==bytes),"批量预取不能借到更大尺寸的缓冲 "+i);
            foreach(var b in tiles)pool.Return(b);
            t.Check(!q.Allows(QualityLevel.Auto) && q.FieldDetail==(i>=4) &&
                q.CloudShadows==(i>=3) && q.LightShafts==(i>=4) && q.CloudRelief==(i>=4) && q.CloudDetail==(i==5) &&
                q.SceneryShadows==(i>=2) && q.MountainShadows==(i>=3),"画质开关 "+i);
        }
        foreach (var (vram,level) in new[]{(0,1),(2048,2),(4096,3),(8192,4),(16191,5)})
            t.Equal((QualityLevel)level,GraphicsQuality.Resolve(QualityLevel.Auto,vram,1920,1080).Level,"自动推荐 "+vram);
        t.Equal(QualityLevel.High,GraphicsQuality.Resolve(QualityLevel.Auto,12288,3840,2160).Level,"4K 预留");
        var ultra=GraphicsQuality.Resolve(QualityLevel.Ultra,0,0,0);
        var low=GraphicsQuality.Resolve(QualityLevel.VeryLow,0,0,0);
        // 独立进图配置和天体方向。正午相位为零，凌晨、傍晚斜率反号。
        var clouds=new CloudSettings();
        var morning=CloudSun.At(Nex.Engine.DayNightCycle.PhaseOfHour(9),clouds);
        var noon=CloudSun.At(Nex.Engine.DayNightCycle.PhaseOfHour(12),clouds);
        var afternoon=CloudSun.At(Nex.Engine.DayNightCycle.PhaseOfHour(15),clouds);
        t.Check(morning.Slope>0 && afternoon.Slope<0 && System.MathF.Abs(noon.Slope)<.001f,
            "光束随太阳转向，正午垂直");
        t.Check(morning.Length>noon.Length && noon.Warmth<afternoon.Warmth && afternoon.Evening>morning.Evening,
            "正午短白光、晨昏长暖光");
        var layer=clouds.Apply(Nex.Core.UnitRules.ParseSections("[NexClouds]\nNoonLength=220\nObjectResponse=0.5\nCoverage=1.2"));
        var custom=layer.Apply(Nex.Core.UnitRules.ParseSections("[NexClouds]\nNoonLength=268\nMediumHz=999\nVariation=NaN"));
        t.EqualFloat(268,CloudSun.At(0,custom).Length,"Beta 覆盖时实测正午光束长度");
        t.Check(custom.MediumHz==30 && custom.Variation==clouds.Variation && custom.ObjectResponse==.5f &&
            custom.Coverage==1.2f && layer.NoonLength==220,"云影配置限幅、缺省继承、非数值回退及快照隔离");
        var fixedLight=custom with {SunTrack=0};
        t.Equal(CloudSun.At(.125f,fixedLight),CloudSun.At(.875f,fixedLight),"关闭太阳联动后方向固定");
        var reliefWorld=new Nex.Core.GameWorld(32,32);
        reliefWorld.SetTileLevels(Enumerable.Repeat((byte)3,1024).ToArray());
        var sky=new WeatherOverlay();
        sky.SetView(reliefWorld,0,0,1,3);
        var initial=new float[100]; var back=new float[100];
        sky.SampleCloudTerrain(-45,180,6,10,10,initial);
        sky.SampleCloudTerrain(1500,2300,6,10,10,back);
        t.Check(initial.All(x=>x==45) && back.All(x=>x==0),"缺少增强山脉时，沿基础地格高度投影，图外无高度");
        sky.SampleCloudTerrain(-45,180,6,10,10,back);
        t.Check(initial.SequenceEqual(back),"云影高程缓冲平移、折返一致");
        sky.SetView(new Nex.Core.GameWorld(32,32),0,0,1);
        sky.SampleCloudTerrain(-45,180,6,10,10,back);
        t.Check(back.All(x=>x==0) && sky.CloudTransmission(100,100)==1,"平地换局清空旧高度，无云时不改投影");

        var attempts=new List<QualityLevel>();
        string? Load(QualityLevel l) { attempts.Add(l); return l==QualityLevel.High ? "Detail" : null; }
        t.Check(ultra.Variant(Load, QualityLevel.High)=="Detail" &&
            attempts.SequenceEqual(new[]{QualityLevel.Ultra, QualityLevel.High}),"超高素材缺失时按顺序回退");
        attempts.Clear();
        t.Check(low.Variant(Load, QualityLevel.High)==null && attempts.Count==0,"低档跳过高档文件读取");
        t.Check(low.ColumnSamples==9 && ultra.ColumnSamples==30 && low.AuroraSamples==8 &&
            ultra.AuroraSamples==24,"风柱和极光跨画质保留主体，采样有上限");
        foreach (var level in new[] {QualityLevel.VeryLow,QualityLevel.Low,QualityLevel.Medium,
            QualityLevel.High,QualityLevel.Ultra})
            CheckWeatherPan(t,GraphicsQuality.Resolve(level,0,1920,1080));
        t.Check(low.ParticleCount(100)==0 && low.CoverPercent==0 && ultra.ParticleCount(100)==100,"微细节开关");
    }

    private static void CheckWeatherPan(TestRunner t, GraphicsQuality q)
    {
        int[] shed=[0,3,7,11,14];
        t.Check(q.WindShedCount==shed[(int)q.Level-1],"车体带出的砂砾只改变可选细节 "+q.Level);
        int[] trail=[2,4,6,9,11];
        t.Check(q.WindTrailDetail==trail[(int)q.Level-1],"风柱轨迹分档且保留基础痕迹 "+q.Level);
        int[] limits=[18,38,92,156,206];
        t.Check(q.LensDropLimit==limits[(int)q.Level-1],"镜头水珠分档数量上限 "+q.Level);
        t.Check(q.Variant<string>(_=>null,QualityLevel.High)==null && q.LensDropLimit>0 && q.ColumnSamples>0
            && q.AuroraSamples>0,"无外部增强素材时保留程序化天气 "+q.Level);
        var map=new GameWorld(40,40);
        var sky=new WeatherOverlay();
        sky.SetView(map,480,-180,1,viewWidth:960,viewHeight:600);
        sky.Update(.05f,WeatherType.Tornado,1,960,600);
        var location=sky.VortexPosition;
        var motion=sky.CrownMotion(600,322);
        var curve=sky.PathOfVortex();
        float depth=sky.VortexDepth;
        var item=SceneItem.Point(5,depth-4,-3,bias:9);
        float local=WeatherOverlay.WindDepth(item,depth,30f/405);
        t.Check(System.MathF.Abs(local-30f/405)<.00001f &&
            local==WeatherOverlay.WindDepth(item with { Bias=-3 },depth,30f/405),
            "风柱内垂直升降不能越过前后遮挡面 "+q.Level);
        sky.SetView(map,-2300,-1700,2,viewWidth:960,viewHeight:600);
        t.Check(!sky.VortexVisible && location!=null && sky.VortexPosition==location,
            "平移后保留视野外世界落点 "+q.Level);
        sky.SetView(map,480,-180,1,viewWidth:960,viewHeight:600);
        t.Check(sky.VortexVisible && location==sky.VortexPosition && curve==sky.PathOfVortex() &&
            depth==sky.VortexDepth && motion==sky.CrownMotion(600,322),
            "缩放折返时复用风场和树冠相位 "+q.Level);
        t.Check(local==WeatherOverlay.WindDepth(item,sky.VortexDepth,30f/405),
            "机位折返后风柱内相对深度不变 "+q.Level);
        sky.ReleaseWeatherTextures();
    }

    private static void CheckWashPan(TestRunner t, GraphicsQuality quality)
    {
        var field = new WakeField();
        var center = new Vector2(10,10);
        var source = new HullWash(new HullProfile(2,.5f,1),3,quality.HullWashSamples);
        var pose = new ShipMotion(0,0,0,0,0,1,0);
        source.Advance(field,center,pose,0,1,0,.05f);
        source.Advance(field,center,pose with {Heave=-.04f},0,1,.05f,.05f);
        field.Begin(.3f);
        var before = field.At(12.375f,10).Ripple;
        field.Begin(.3f,view:new WakeField.View(new Vector2(100,100),5,5,false));
        t.Check(field.TileCount==0,"镜头移开不构建短波网格 "+quality.Level);
        field.Begin(.3f,view:new WakeField.View(center,5,5,true));
        t.Check(field.TileCount>0,"远景保留短波 "+quality.Level);
        field.Begin(.3f,view:new WakeField.View(center,5,5,false));
        t.Check(before>0 && before==field.At(12.375f,10).Ripple,"无增强贴图，折返后短波仍在原水面 "+quality.Level);
    }
}
#endif
