#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class InlandWaterTests
{
    internal static void Run(TestRunner t)
    {
        static InlandWater Overlay(InlandWater x,string keys) =>
            x.Read(UnitRules.ParseSections("[inlandwater]\n"+keys));
        var defaults=new InlandWater();
        var preview=Overlay(defaults,"TRIBUTARY=Yes\nCreekWidth=3.6\nRiverSpeed=.76\nCreekSpeed=1.34");
        var other=Overlay(preview,"Clarity=NaN\nGravel=3\nRapids=-1\nEstuary=120\nriverSpeed=0\nLakeWind=0\nEnabled=false");
        t.Check(preview.Tributary && !defaults.Tributary && !other.Enabled && other.Tributary &&
            other.Clarity==1 && other.Gravel==2 && other.Rapids==0 && other.Estuary==64 && other.RiverSpeed==0 &&
            other.CreekWidth==3.6f && other.CreekSpeed==1.34f && other.LakeWind==0,
            "河湖 INI 可以逐层覆盖，非法浮点保留上一层，关闭河湖材质不移走试验场支流");
        t.Check(Overlay(other,"CreekWidth=0").CreekWidth==2.8f && Overlay(other,"CreekWidth=55").CreekWidth==5.5f,
            "溪流宽度保留连续河床且不越过试验场地形边界");

        for (int i=1;i<=5;i++)
        {
            var q=GraphicsQuality.Resolve((QualityLevel)i,0,1920,1080);
            t.Check(InlandWater.Detail(q,2,true)==i &&
                InlandWater.Detail(q,1,true)==Math.Min(2,i) && InlandWater.Detail(q,2,false)==1,
                "河湖各档固定细节且无增强材质可退回基础水色 "+i);
        }
        t.Check(OceanMesh.BaseFresh(.1f,1,false,.1f)!=OceanMesh.BaseFresh(7,0,false,.1f) &&
            OceanMesh.BaseFresh(2,0,true,.1f)!=OceanMesh.BaseFresh(2,0,false,.1f),
            "缺少专用管线时保留浅溪、静水与绿洲的差异");
        var r=ForestDrainage.At(-105,202,false,preview);
        var c=ForestDrainage.At(-166,282,false,preview);
        var l=ForestDrainage.At(86,134,true,preview);
        var mouth=ForestDrainage.At(-95,24,false,preview);
        t.Check(r.Y<0 && r.W==1 && c.X>0 && c.Z>r.Z && c.W==1 && l==new Vector4(0,0,0,1),
            "入海的林河仍为淡水，支流朝主河流动，封闭湖泊没有单向漂移");
        t.Check(mouth.W is >0 and <1 && ForestDrainage.At(-95,24,false,other).W<mouth.W &&
            ForestDrainage.At(-105,202,false,other).Y==0 && ForestDrainage.At(356,170,false,preview)==default &&
            ForestDrainage.At(0,-128,false,preview)==default && ForestDrainage.At(1,8,true,preview)==default,
            "流速与河口长度生效，北部外洋、峡湾和中心港口不生成淡水");
        const int o=WeatherLabMap.Center;
        int x=o+49,y=o+153;
        var controls=new InlandField(preview,[(x,y,0),(x+1,y,0),(x,y+1,0),(o+110,o+24,0)],
            (a,b)=>a>b);
        var a=controls.Get(x,y);
        bool match=a.Full && controls.Get(0,0)==default;
        foreach(int n in new[]{4,8,16,8,4})
        for(int j=0;j<=n;j++)
        {
            float z=j/(float)n;
            match &= a.Sample(1,z)==controls.Get(x+1,y).Sample(0,z) &&
                a.Sample(z,1)==controls.Get(x,y+1).Sample(z,0);
        }
        var start=OceanMesh.PackCurrent(a.Sample(.5f,.5f),37);
        _=controls.Get(o+110,o+24);
        t.Check(match && start==OceanMesh.PackCurrent(controls.Get(x,y).Sample(.5f,.5f),37)
            && (start>>24)==37 && ((start>>16)&255)==0 && (OceanMesh.PackCurrent(l,0)&65535)==0x8080,
            "共边、变焦和平移折返不改变水流，打包保留浪花强度与湖泊零流速");
        var bank=new WaterTile(WaterKind.Beach,0,0,0,0,OnBank:true);
        t.Check(OceanMesh.BankDistance(bank,default,0)<0 &&
            OceanMesh.BankDistance(bank,new(.36f,1),0)==.36f,
            "岸外没有方块状水印，湿岸按同一条曲面插值");
        t.Check(Ra2Game.InlandTour.Length==Ra2Game.InlandTour.DistinctBy(s=>s.View).Count() &&
            Ra2Game.InlandTour.All(s=>s.View is 184 or 185 or (>=193 and <=198)),
            "河湖巡览与原海洋、山脉取景编号不冲突");
        CheckBasins(t,preview);
        CheckCoastSeams(t,preview);
        CheckPonds(t,preview);
        CheckCreek(t,preview);
        CheckWaterfront(t,preview);
        var stone=Alluvium.Build();
        t.Check(stone.Length==4*Alluvium.Side*Alluvium.Side && stone.SequenceEqual(Alluvium.Build()) &&
            Enumerable.Range(0,stone.Length/4).Count(i=>stone[i*4+1]>=120)>2000,
            "砂砾、卵石与反射细节固定生成，换局和镜头折返不重排");
    }

    private static void CheckCoastSeams(TestRunner t,InlandWater settings)
    {
        const int size=16;
        var sea=new bool[size*size];
        for(int y=0;y<size;y++)
        for(int x=0;x<size;x++)sea[y*size+x]=x<5 || y<3 || x==7 && y==9;
        var wet=new List<InlandField.SampleCell>();
        var draw=new List<(int,int,int)>();
        for(int y=0;y<size;y++)
        for(int x=0;x<=6;x++)
        {
            wet.Add(new(x,y,16,0,x==0));
            draw.Add((x,y,0));
        }
        wet.Add(new(8,8,1,0,false));
        for(int y=7;y<=9;y++)
        for(int x=7;x<=8;x++)draw.Add((x,y,0));
        var field=InlandField.FromCells(settings,size,wet,draw.ToArray(),false,snow:true);
        var strip=field.Get(7,8);
        t.Check(strip.Active && !strip.Full && !field.EntireMap && !field.Get(6,8).Active &&
            field.Get(8,8).Full && strip.A.W==0 && strip.B.W==1,
            "雪岸一格窄滩的两端分别接海和池塘，保留两侧的水体分类");
        int tx=WeatherLabMap.Center+110,ty=WeatherLabMap.Center+24;
        var lake=new InlandField(settings,[(tx,ty,0),(tx+1,ty,0)],(x,y)=>x>tx);
        var world=new GameWorld(size,size);
        world.FillTerrain(0,0,7,size,TerrainType.Water);
        var shore=new Shoreline(size,new byte[size*size],new int[256]);
        for(int y=8;y<13;y++)shore.RegisterBank(7,y);
        shore.Build(world);
        var water=shore.Patch(6,8)!;
        var bank=shore.Patch(7,8)!;
        t.Check(water[Shoreline.N].Weight==0 && bank[0].WetBase==1 && bank[Shoreline.N].WetBase==0,
            "潮汐遮罩结束时沿用同高共角的水膜，陆侧外缘不补水");
        foreach(int n in new[]{4,8,16})
        {
            bool surf=true,mix=true;
            for(int y=0;y<size;y++)
            for(int x=0;x<size;x++)
            {
                var c=OuterShelf.SurfCorners(sea,size,x,y);
                if(sea[y*size+x])surf&=c==Vector4.One;
                for(int i=0;i<=n;i++)
                {
                    float f=i/(float)n;
                    if(x+1<size)surf&=OceanMesh.SurfWeight(c,1,f)==
                        OceanMesh.SurfWeight(OuterShelf.SurfCorners(sea,size,x+1,y),0,f);
                    if(y+1<size)surf&=OceanMesh.SurfWeight(c,f,1)==
                        OceanMesh.SurfWeight(OuterShelf.SurfCorners(sea,size,x,y+1),f,0);
                }
            }
            for(int i=0;i<=n;i++)
            {
                float f=i/(float)n;
                mix&=strip.Sample(0,f)==default && strip.Sample(1,f)==field.Get(8,8).Sample(0,f) &&
                    strip.Sample(f,0)==field.Get(7,7).Sample(f,1) && strip.Sample(f,1)==field.Get(7,9).Sample(f,0) &&
                    lake.Get(tx,ty).Sample(1,f)==lake.Get(tx+1,ty).Sample(0,f) &&
                    Shoreline.Sample(water,1,f).WetBase==Shoreline.Sample(bank,0,f).WetBase;
            }
            t.Check(surf && OuterShelf.SurfCorners(sea,size,15,15)==Vector4.Zero,
                $"拍岸抬升权重在凹岸、岛角和地图边缘连续，内陆不生浪（{n} 细分）");
            t.Check(mix && !lake.Get(tx,ty).Full && lake.Get(tx+1,ty).Full,
                $"海湖窄滩、淡水投影与水膜共边一致（{n} 细分）");
        }
    }

    private static void CheckWaterfront(TestRunner t,InlandWater settings)
    {
        var muted=settings.Read(UnitRules.ParseSections("[InlandWater]\nUrbanRivers=no\nUrbanSilt=9\nUrbanReflection=-2"));
        t.Check(settings.UrbanRivers && !muted.UrbanRivers && muted.UrbanSilt==1 && muted.UrbanReflection==0,
            "宽河识别、悬沙和岸景可以独立配置，非法数值限制在渲染范围内");

        InlandField Delta(bool walls,bool channel,bool urban,InlandWater rules,bool open=false)
        {
            var tiles=new List<InlandField.SampleCell>();
            var visible=new List<(int,int,int)>();
            for(int x=3;x<44;x++)
            for(int y=6;y<25;y++)
            {
                bool port=x==3 || channel && x==43 || !channel && y==24 && x<10 || open && y==6 && x<39;
                tiles.Add(new(x,y,10,0,port,walls && (y==6 || y==24)));
                visible.Add((x,y,0));
            }
            return InlandField.FromCells(rules,64,tiles,visible.ToArray(),urban);
        }
        var broad=Delta(true,true,true,settings);
        t.Check(broad.EntireMap && broad.Get(20,16).A.Z is >.26f and <.36f &&
            broad.Get(20,16).B==broad.Get(21,16).A && broad.Get(12,16).A.Y<-.1f,
            "城市宽河跨图连通，两岸长堤之间保持水流及连续的天空色");
        t.Check(!Delta(true,false,true,settings).Get(20,16).Active &&
            !Delta(false,true,true,settings).Get(20,16).Active &&
            !Delta(true,true,false,settings).Get(20,16).Active &&
            !Delta(true,true,true,muted).Get(20,16).Active &&
            !Delta(true,true,true,settings,true).Get(20,16).Active,
            "拐过地图角的一片港湾、长边外海、天然海岸和关闭宽河开关时保留海洋");

        var zsurface=new Nex.Engine.Rendering.IsoTileSurface(90,80);
        var shore=new Shoreline(4,new byte[16],new int[256]);
        zsurface.HeightBuffer[45*90+30]=60;
        shore.ClipWater(zsurface,0,0,1,1,1,0);
        var middle=shore.Patch(1,1)!;
        t.Check(OceanMesh.FreshOpacity(1,middle[middle.Length/2])==0 &&
            OceanMesh.FreshOpacity(1,middle[0])==1,
            "前景高路面遮住低水面的对应像素，未遮挡的水格仍保留");
        var corrected=new Shoreline(4,new byte[16],new int[256]);
        corrected.ClipWater(zsurface,0,0,1,1,1,4);
        t.Check(corrected.Patch(1,1)==null,"投影纠正过的高水模板不把自身识别为前景石岸");
        var light=new Waterfront(82,103);
        light.Facade(-27,176,4,11);
        light.Crown(18,189);
        var img=Alluvium.Build(light);
        int At(float x,float y,int channel)
        {
            var uv=light.Transform;
            int u=(int)((uv.X*x+uv.Z)*Alluvium.Side),v=(int)((uv.Y*y+uv.W)*Alluvium.Side);
            return img[(v*Alluvium.Side+u)*4+channel];
        }
        t.Check(At(-27,178,2)>120 && At(-27,165,2)==0 && At(-27,178,3)==0 &&
            At(18,191,3)>120 && At(18,183,3)==0 && At(18,191,2)==0,
            "城区石岸与树冠按等距地面位置向下投影，互不串色，也不向岸后投影");
        var natural=Alluvium.Build();
        var bare=Alluvium.Build(null,true);
        bool same=img.Length==natural.Length,clean=true;
        for(int i=0;i<img.Length;i+=4)
        {
            same &= img[i]==natural[i] && bare[i]==img[i];
            clean &= bare[i+1]==0 && bare[i+2]==0 && bare[i+3]==0 && img[i+1]==0;
        }
        t.Check(same && clean,"清水石岸与野外共用石砾，关闭岸景时反光槽留空，石堤与树冠不串入轮廓");
        t.Check(img.SequenceEqual(Alluvium.Build(light,true)) && bare.SequenceEqual(Alluvium.Build(null,true)),
            "清水石岸反复生成得到相同河床，关闭岸景不需要备用材质");
        var shallow=OceanMesh.BaseFresh(.1f,.44f,false,0,true);
        var deep=OceanMesh.BaseFresh(5,.44f,false,0,true);
        t.Check(shallow!=deep && deep==OceanMesh.BaseFresh(5,.59f,false,0,true)
            && deep!=OceanMesh.BaseFresh(5,.44f,false,0) &&
            OceanMesh.BaseFresh(.1f,0,false,0,true)!=OceanMesh.BaseFresh(1.3f,0,false,0,true),
            "缺合成管线时城市河道仍用清水石岸深浅色，公园池塘独立保留渐变");
        var clear=settings.Read(UnitRules.ParseSections("[InlandWater]\nUrbanWaves=5\nUrbanClarity=-1"));
        t.Check(settings.UrbanOpacity==.25f && settings.UrbanSilt==.32f && settings.UrbanWaves==.82f &&
            settings.UrbanClarity==1 && clear.UrbanClarity==0 && clear.UrbanWaves==2 &&
            clear.Clarity==settings.Clarity && clear.RiverSpeed==settings.RiverSpeed,
            "城市短波和通透度设置仅影响内城水面，限幅不改变野外河床和流速");
    }

    private static void CheckPonds(TestRunner t,InlandWater config)
    {
        static InlandWater Rules(string s) => new InlandWater().Read(UnitRules.ParseSections("[InlandWater]\n"+s));
        var off=Rules("PondWading=no\nPondSpeed=5\nPondMaxCells=0\nPondMaxDepth=40");
        var on=Rules("Enabled=no\nPondWading=yes\nPondSpeed=0.8\nPondMaxCells=25\nPondMaxDepth=3");
        t.Check(!off.PondWading && off.PondMaxCells==1 && off.PondSpeed==1.4f && off.PondMaxDepth==3.75f &&
            on.PondWading && !on.Enabled && on.PondMaxCells==25 && on.PondSpeed==.8f &&
            Rules("PondSpeed=NaN\nPondMaxCells=?").PondSpeed==1 && Rules("PondMaxCells=?").PondMaxCells==96,
            "池塘开关、面积、深度和速度可以覆盖，非法配置保留默认值");
        static GameWorld Map(InlandWater rules,int x=8,int w=5,int h=5,bool paint=true,bool city=true)
        {
            var world=new GameWorld(24,24);
            world.FillTerrain(x,9,w,h,TerrainType.Water);
            var floor=world.PrepareSea();
            var cells=new List<(int,int,int)>();
            for(int j=9;j<9+h;j++)for(int i=x;i<x+w;i++)cells.Add((i,j,0));
            InlandField.FromMap(rules,24,null,cells.ToArray(),floor,null,null,city,false,false,paint);
            return world;
        }
        var demo=Rules("PondDrillMap=91\nPondDrillZoom=8\nPondDrillUnits=gi,1,1,3,3|fv,1,2,3,4");
        t.Check(demo.PondDrillMap==91 && demo.PondDrillZoom==4 && demo.PondDrillUnits.Split('|').Length==2 &&
            Rules("PondDrillMap=-1").PondDrillMap==0,"池塘演练的地图、单位和镜头受配置控制，缺省不布置");
        var wet=Map(config);
        t.Check(System.Runtime.CompilerServices.Unsafe.SizeOf<WaterTile>()==24,"池塘标记不增加每格水深图内存");
        var muted=Map(on,paint:false);
        var dry=Map(config with {PondWading=false});
        t.Check(wet.IsBeach(10,11) && wet.Sea![10,11].Pond &&
            wet.IsPassable(10,11) && !wet.IsPassable(10,11,false,false,true) &&
            !wet.CanPlace(10,11,1,1) && wet.TerrainAt(10,11)==TerrainType.Water &&
            wet.Sea.DepthAt(10.5f,11.5f)==dry.Sea!.DepthAt(10.5f,11.5f) && wet.Sea[10,11].Bed==dry.Sea[10,11].Bed &&
            wet.Sea.Speed(10,11,MarineAccess.Ship)==0 && wet.Sea.Speed(10,11,MarineAccess.LargeShip)==0 &&
            wet.Sea.Speed(10,11,MarineAccess.Hover)==1 && wet.Sea.Speed(10,11,MarineAccess.Amphibious)==.9f &&
            !dry.IsPassable(10,11), "池心允许涉水、禁止舰船和建造，海床高度保持原样，关闭后恢复原通路");
        t.Check(muted.IsBeach(10,11) && MathF.Abs(muted.Sea!.Speed(10,11,MarineAccess.Foot)-.52f)<1e-5f &&
            Map(config,city:false).IsBeach(10,11) && Map(config,w:1,h:1).IsPassable(8,9) &&
            !Map(config with {PondMaxCells=24}).Sea![10,11].Pond &&
            !Map(config with {PondMaxDepth=.25f}).Sea![10,11].Pond,
            "淡水画面开关和剧场不控制通行，池塘面积、水深上限生效，单格水坑可过");
        t.Check(!Map(config,x:0).IsPassable(2,11) && !Map(config,w:13,h:2).IsPassable(10,9) &&
            !Map(config,x:3,w:16,h:12).IsPassable(11,14),
            "通向图外的水面、窄河与大湖保留原航道");
        foreach(bool wall in new[]{false,true})
        {
            var town=new GameWorld(12,12);
            town.FillTerrain(4,4,2,2,TerrainType.Water);
            var sea=town.PrepareSea();
            List<InlandField.SampleCell> cells=[new(4,4,.5f,wall?0:2,false,wall),
                new(4,5,.5f,0,false),new(5,4,.5f,0,false),new(5,5,.5f,0,false)];
            InlandField.FromCells(config,12,cells,[],true,floor:sea);
            t.Check(!town.IsPassable(4,4) && !town.IsPassable(5,5),wall?"石壁水池不新增渡口":"有高差的水体不改通行");
        }
        t.Check(WaterDepthMap.PondImmersion(-.3f)==0 && WaterDepthMap.PondImmersion(.1f)>0 &&
            WaterDepthMap.PondImmersion(.1f)<WaterDepthMap.PondImmersion(.6f) &&
            WaterDepthMap.PondImmersion(.6f)<WaterDepthMap.PondImmersion(1) &&
            WaterDepthMap.PondImmersion(5)<1,"近岸到池心按岸距连续吃水，最深处保留上半身");
        foreach(var (type,speed) in new[]{("gi",.65f),("ggi",.50f),("fv",.45f),("gtnk",.70f),("apoc",.55f),("harv",.60f)})
        {
            var world=Map(config);
            var u=world.Spawn(type,0,6.5f,11.5f,2);
            float baseline=u.Speed;
            world.OrderMove(u,10.5f,11.5f);
            for(int i=0;i<400;i++)world.Update(.033f);
            t.Check((int)u.X==10 && (int)u.Y==11 && MathF.Abs(u.Speed-baseline*speed)<.001f,
                $"{type} 按普通移动命令到达池心并按沙质滩头速度减速，实际 {u.X:F2},{u.Y:F2} {u.Speed:F2}");
            world.OrderMove(u,15.5f,11.5f);
            for(int i=0;i<400;i++)world.Update(.033f);
            t.Check((int)u.X==15 && u.Speed==baseline,$"{type} 穿过池塘上岸后恢复地面速度");
        }
    }

    private static void CheckBasins(TestRunner t,InlandWater settings)
    {
        var city=settings.Read(UnitRules.ParseSections("[InlandWater]\nUrban=0\nNaturalMaps=0\n" +
            "OpenDepth=3\nStreamRadius=9\nUrbanOpacity=0\nWallShade=0\nHighlights=0\nBankPlants=no"));
        t.Check(settings.Urban && settings.NaturalMaps && !city.Urban && !city.NaturalMaps && settings.BankPlants && !city.BankPlants &&
            city.OpenDepth==4 && city.StreamRadius==4 && city.UrbanOpacity==0 && city.WallShade==0 &&
            city.Highlights==0, "城市水、普通地图和岸墙效果分别可控，宽度与开放水深有边界");
        var wet=new List<InlandField.SampleCell>();
        var draw=new List<(int,int,int)>();
        void Add(int x,int y,float depth,int z,bool edge)
        {
            wet.Add(new(x,y,depth,z,edge));
            draw.Add((x,y,0));
        }
        // Downhill bend, closed pond, and sparse clipped corners.
        for(int i=0;i<26;i++)Add(i,2,1,i<14?3:0,i==0);
        for(int j=3;j<34;j++)Add(25,j,1,0,j==33);
        for(int x=6;x<13;x++)for(int y=8;y<14;y++)Add(x,y,2,0,false);
        draw.Add((7,7,0));
        draw.Add((3,6,0));
        var f=InlandField.FromCells(settings,64,wet,draw.ToArray(),true);
        var flow=f.Get(8,2).Sample(.5f,.5f);
        var bend=f.Get(25,20).Sample(.5f,.5f);
        var still=new Vector4(0,0,0,1);
        t.Check(f.EntireMap && f.Urban && f.Count==draw.Count && f.Get(7,7).Full &&
            f.Get(3,6).Full && f.Get(9,11).A==still && f.Get(1,33)==default,
            "城市河道、封闭池和裁剪后的干岸共用图层，不向干地补水");
        t.Check(flow.X>0 && flow.Y>0 && bend.X<0 && bend.Y>0 && flow.Z is >.43f and <.65f &&
            f.Get(24,2).B==f.Get(25,2).A, "流向沿等距折弯流向低口，城市两段水格共边连续");
        var right=f.SurfaceReach(8,1,1);
        var left=f.SurfaceReach(24,20,-1);
        t.Check(right.Full && right.C==f.Get(8,2).A && right.D==f.Get(8,2).B &&
                left.Full && left.B==f.Get(25,20).A && left.D==f.Get(25,20).C,
            "双向斜堤底部从相邻河道共边连续取水色和流向");
        t.Check(f.Get(8,1)==default && f.Get(24,20)==default && f.Count==draw.Count && f.EntireMap &&
                f.SurfaceReach(8,2,0)==f.Get(8,2) && !f.SurfaceReach(63,13,-1).Active &&
                !f.SurfaceReach(14,63,1).Active && !f.SurfaceReach(15,9,-1).Active,
            "堤顶保持干地，边界不串行，普通水格和纯淡水优化不变");
        var stream=InlandField.FromCells(settings,64,wet,draw.ToArray(),false);
        t.Check(stream.Get(8,2).A.Z>.9f && stream.Get(8,2).A.X>flow.X,
            "天然窄溪和缓流运河读取同一拓扑，窄溪底砾、流速更突出");
        for(int y=40;y<64;y++)for(int x=34;x<64;x++)Add(x,y,10,0,x==63 || y==63);
        var coast=InlandField.FromCells(settings,64,wet,draw.ToArray(),true);
        t.Check(!coast.EntireMap && !coast.Get(45,52).Active && !coast.Get(63,63).Active &&
                coast.Get(9,10).A==still && coast.Get(24,2).Full,
            "同一幅城市图里的开放深水保持海洋，内河与公园湖仍然独立");
        t.Check(!coast.SurfaceReach(33,45,-1).Active && !coast.SurfaceReach(46,39,1).Active &&
                coast.SurfaceReach(8,1,1).Full,
            "同图斜堤分别跟随海面与内河，不把外海涂成淡水");
        t.Check(OceanMesh.FreshOpacity(3,new(1,1,0,255,0))==0 &&
            OceanMesh.FreshOpacity(-2,new(-1,1,0,255,255))==1 &&
            OceanMesh.FreshOpacity(-1,default)==0 && OceanMesh.FreshOpacity(2,default)==1,
            "石墙水掩码优先，干燥桥台不穿水，普通软岸只用岸距");

        const int side=Shoreline.N+1;
        var thin=new Shoreline.Point[side*side];
        thin[0]=new(.4f,1);
        thin[thin.Length/2]=new(.48f,1,0,255,0);
        bool solid=!InlandField.ContainsWater(thin);
        thin[side*(Shoreline.N/8)+Shoreline.N/8]=new(.48f,1);
        t.Check(solid && InlandField.ContainsWater(thin),"偏心溪流可由岸线识别，单一共边点和实墙不会误连水域");
        var row=Enumerable.Range(0,9).Select(i=>new InlandField.SampleCell(7,i,0,0,false)).ToList();
        var channel=InlandField.FromCells(settings,16,row,row.Select(p=>(p.X,p.Y,0)).ToArray(),false);
        t.Check(channel.Get(7,4).A.Z>.7f && MathF.Abs(channel.Get(7,4).B.X)>.1f,
            "短窄水道保留溪流方向，避免被小型静水池覆盖");
        float u=.5f,v=.4f;
        var slope=Enumerable.Repeat(new Shoreline.Point(.04f,1),(Shoreline.N+1)*(Shoreline.N+1)).ToArray();
        bool none=!InlandField.TryPlant(slope,.19f,ref u,ref v);
        slope[Shoreline.N+2]=new(-.35f,1,0,255,0);
        none&=!InlandField.TryPlant(slope,.19f,ref u,ref v);
        slope[Shoreline.N+2]=new(-.35f,1);
        t.Check(none && InlandField.TryPlant(slope,.19f,ref u,ref v) &&
            u==1f/Shoreline.N && v==1f/Shoreline.N,"淡水挺水植物扎根于湿土，排除墙顶和水心");

        var mask=new Nex.Engine.Rendering.IsoTileSurface(60,30);
        var patch=Enumerable.Repeat(new Shoreline.Point(-.6f,1),(Shoreline.N+1)*(Shoreline.N+1)).ToArray();
        UrbanSurface.ParkBank(mask,0,0,0,patch);
        bool aligned=true;
        for(int y=0;y<30;y++)
        {
            int span=2*Math.Min(y+1,29-y);
            for(int x=0;x<60;x++)
                aligned&=(mask.Pixels[(y*60+x)*4]==(byte)UrbanSurface.Kind.Bank)==(x>=30-span && x<30+span);
        }
        t.Check(aligned,"公园湿土覆盖 TMP 的全部 900 像素，菱形首行与尾行无漏点");
        mask.Pixels[120]=(byte)UrbanSurface.Kind.Wall;
        mask.Pixels[116]=0; mask.HeightBuffer[29]=15;
        UrbanSurface.ParkBank(mask,0,0,0,patch);
        t.Check(mask.Pixels[120]==(byte)UrbanSurface.Kind.Wall && mask.Pixels[116]==0,
            "池岸保留墙体和异高地表，不写石砌驳岸和桥面");
    }

    private static void CheckCreek(TestRunner t,InlandWater settings)
    {
        var saved=InlandWater.Config;
        try
        {
            int area=0;
            foreach(float width in new[]{2.8f,3.6f,5.5f})
            {
                InlandWater.Config=settings with {CreekWidth=width};
                var wet=new HashSet<(int u,int v)>();
                for(int u=-234;u<=-85;u++)
                for(int v=225;v<340;v++)
                    if(((u+v)&1)==0 && WeatherLabMap.Ground(u,v)<0) wet.Add((u,v));
                int total=wet.Count;
                var q=new Queue<(int u,int v)>();
                q.Enqueue((-220,310));
                bool joined=false;
                while(q.TryDequeue(out var point))
                {
                    if(!wet.Remove(point))continue;
                    var (u,v)=point;
                    joined|=Math.Abs(u-ForestDrainage.River(v))<2;
                    q.Enqueue((u+1,v-1));q.Enqueue((u+1,v+1));
                    q.Enqueue((u-1,v+1));q.Enqueue((u-1,v-1));
                }
                t.Check(joined && total>area,"泉眼到主河沿地格四邻接连通，宽度增加时过水面积增加 "+width);
                area=total;
            }
            InlandWater.Config=settings with {Tributary=false};
            t.Check(WeatherLabMap.Ground(-166,282)>0,"关闭支流时该段恢复原有陆地");
        }
        finally { InlandWater.Config=saved; }
    }
}
#endif
