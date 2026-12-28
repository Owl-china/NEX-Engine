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
        string name=new[]{"Sandstone","Alpine","Glacier"}[id];
        string root=System.IO.Path.Combine(System.AppContext.BaseDirectory,"Assets","GroundV4","CliffFaces");
        string prefix=System.IO.Path.Combine(root,"Relief",name);
        bool present=System.IO.File.Exists(prefix+"_Color.png") && System.IO.File.Exists(prefix+"_Profile.png");
        var off=new CliffArt().Apply(UnitRules.ParseSections("[CliffArt]\nFieldModels=0"));
        var on=off.Apply(UnitRules.ParseSections("[CliffArt]\nFieldModels=1"));
        t.Check(new CliffArt().FieldModels && !off.FieldModels && on.FieldModels &&
            !off.Apply(UnitRules.ParseSections("[CliffArt]\nFieldModels=bad")).FieldModels,"实景模型开关支持覆盖和无效值回退 "+name);
        string climate=id==0?"des":"sno";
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
        VirtualGroundTests.Run(t);
        {
            var palette=new int[256];palette[1]=2;
            var shore=new Shoreline(6,new byte[36],palette);
            var waterBlue=new TmpImage{TileData=Enumerable.Repeat((byte)1,900).ToArray()};
            var world=new GameWorld(6,6);
            shore.RegisterInset(new MapTileEntry{X=2,Y=2},waterBlue,"clifx",world);
            shore.RegisterInset(new MapTileEntry{X=3,Y=2},waterBlue,"wclifx",world);
            t.Check(!shore.HasChannel(2,2) && shore.HasChannel(3,2),"同色的冰壁不漏水，冰岸保留水面");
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
        Urban(t);
        UrbanArtTests.Run(t);
        int[] old = [1,3,1,2,4,1,1];
        var upgraded = CommandSettings.Normalize(old);
        t.Check(upgraded.Take(7).SequenceEqual(old) && upgraded[7]==0,"原界面设置完整保留，画质默认为自动");
        t.Equal(0,CommandSettings.Normalize(null)[7],"初次启动使用自动档");
        t.Equal(0,CommandSettings.Normalize([0,0,0,1,3,0,0,99])[7],"损坏的画质值回到自动");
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
                q.CloudShadows==(i>=3) && q.LightShafts==(i>=4) &&
                q.SceneryShadows==(i>=2) && q.MountainShadows==(i>=3),"画质开关 "+i);
        }
        foreach (var (vram,level) in new[]{(0,1),(2048,2),(4096,3),(8192,4),(16191,5)})
            t.Equal((QualityLevel)level,GraphicsQuality.Resolve(QualityLevel.Auto,vram,1920,1080).Level,"自动推荐 "+vram);
        t.Equal(QualityLevel.High,GraphicsQuality.Resolve(QualityLevel.Auto,12288,3840,2160).Level,"4K 预留");
        var ultra=GraphicsQuality.Resolve(QualityLevel.Ultra,0,0,0);
        var low=GraphicsQuality.Resolve(QualityLevel.VeryLow,0,0,0);
        var attempts=new List<QualityLevel>();
        string? Load(QualityLevel l) { attempts.Add(l); return l==QualityLevel.High ? "Detail" : null; }
        t.Check(ultra.Variant(Load, QualityLevel.High)=="Detail" &&
            attempts.SequenceEqual(new[]{QualityLevel.Ultra, QualityLevel.High}),"超高素材缺失时按顺序回退");
        attempts.Clear();
        t.Check(low.Variant(Load, QualityLevel.High)==null && attempts.Count==0,"低档跳过高档文件读取");
        t.Check(low.ParticleCount(100)==0 && low.CoverPercent==0 && ultra.ParticleCount(100)==100,"微细节开关");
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
