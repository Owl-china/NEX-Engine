using System;
using Nex.Engine.Formats;
using Nex.Engine.Rendering;

namespace Nex.Tests;

/// <summary>
/// 地形随机化：同号瓦片的多张可互换变体图按坐标散列挑选。
/// 散列必须确定（同一格每帧同一张，不能闪），取值必须落在变体范围内，
/// 且要真的把相邻格打散——固定晶格和「全取第 0 张」都不算随机化。
/// 另外只有纯平面地块能参与互换，斜坡、崖壁不能换。
/// </summary>
internal static class TerrainTests
{
    public static void Run(TestRunner t)
    {
#if NEX_BETA
        CliffTerrainTests.Run(t);
        DdsTests.Run(t);
        NativeTileTests.Run(t);
        CheckGroundV4(t);
        CheckSnowMaterial(t);
        WaterProjectionTests(t);
        CatalogSummary(t);
        BandedTerrain(t);
        SharedTemplates(t);
        HashIsStable(t);
        HashStaysInRange(t);
        HashScattersNeighbours(t);
        OnlyFlatGroundIsInterchangeable(t);
#endif
    }

#if NEX_BETA
    private static void CheckSnowMaterial(TestRunner t)
    {
        var dry = Nex.App.SnowMaterial.Phases(0);
        var full = Nex.App.SnowMaterial.Phases(1);
        t.Check(dry == System.Numerics.Vector3.Zero && full == System.Numerics.Vector3.One,
            "融尽后不残留雪色，满雪时三个阶段都生效");
        bool ordered = true, matches = true;
        var previous = dry;
        for (int i=0;i<=1000;i++)
        {
            var p=Nex.App.SnowMaterial.Phases(i/1000f);
            ordered &= p.X>=p.Y && p.Y>=p.Z && p.X>=previous.X && p.Y>=previous.Y && p.Z>=previous.Z;
            previous=p;
            for (int j=0;j<=10;j++)
            {
                float keep=j/10f;
                float a=p.X*.69f*keep, b=p.Y*.74f*keep, c=p.Z*.78f*keep;
                float one=1-(1-a)*(1-b)*(1-c);
                float three=float.Lerp(float.Lerp(a,1,b),1,c);
                matches &= Math.Abs(one-three)<.000001f && (j!=0 || one==0);
            }
        }
        t.Check(ordered,"雪粒、雪斑、厚雪按顺序单调覆盖");
        t.Check(matches,"单次积雪合成与三次透明混合等价，水面权重为零时不积雪");
    }

    private static void WaterProjectionTests(TestRunner t)
    {
        var world = new Nex.Core.GameWorld(16,16);
        var levels = new byte[16*16];
        world.SetTileLevels(levels);
        void Water(int x,int y,byte level)
        {
            levels[y*16+x]=level;
            world.FillTerrain(x,y,1,1,Nex.Core.TerrainType.Water);
        }
        Water(8,8,4);
        bool Hidden(int x,int y,int z) =>
            Nex.App.WeatherSurfaceGrid.WaterInFront(world,null,x,y,z,4);
        t.Check(Hidden(6,6,0) && Hidden(7,6,0) && Hidden(6,7,0) && Hidden(7,7,0),
            "四级水面遮住投影范围内的四个低地雪层角点");
        t.Check(Hidden(7,7,1) && !Hidden(6,7,1), "奇数级投影穿过水格中心");
        t.Check(!Hidden(8,8,4) && !Hidden(5,6,0) && !Hidden(16,16,0),
            "水格范围外、高地和图外角点不受前景水面裁剪");
        t.Check(Nex.App.WeatherSurfaceGrid.WaterProjection(world)==null,"独立高地水塘保持原高");
        for(int y=6;y<11;y++)
        for(int x=6;x<12;x++)
            Water(x,y,(byte)(x is 8 or 9 && y is 8 or 9 ? 4 : 0));
        var corrected=Nex.App.WeatherSurfaceGrid.WaterProjection(world);
        t.Check(corrected!=null && corrected[8*16+8]==0 && corrected[9*16+9]==0 &&
            world.LevelAt(8,8)==4 && world.LevelAt(9,9)==4,"孤立运河模板仅纠正显示高度");
        t.Check(!Nex.App.WeatherSurfaceGrid.WaterInFront(world,corrected,6,6,0,4) &&
            Nex.App.WeatherSurfaceGrid.FromLevels(world,null,corrected)[9,9]==0,
            "地表雨雪与动态河水采用同一显示高度");
        Water(10,8,4);
        t.Check(Nex.App.WeatherSurfaceGrid.WaterProjection(world)==null,"连通的高水面不压平");
        Water(10,8,1);
        t.Check(Nex.App.WeatherSurfaceGrid.WaterProjection(world)==null,"相邻水位不一致时不合并");
    }

    private static void CheckGroundV4(TestRunner t)
    {
        var counts=Nex.App.GroundV4Layout.Counts;
        int sum=0;
        for(int i=0;i<counts.Length;i++)
        {
            sum+=counts[i];
            bool bounded=true,continuous=true;
            for(int q=-160;q<=160;q++)
            {
                var (a,b,f)=Nex.App.GroundV4Layout.Pair(i,q*.125f);
                bounded &= a>=0 && b>=0 && b<counts[i] && a<counts[i] && f>=0 && f<=1;
                var before=Nex.App.GroundV4Layout.Pair(i,q-.001f);
                var after=Nex.App.GroundV4Layout.Pair(i,q+.001f);
                continuous &= before.B==after.A && before.Blend==1 && after.Blend==0;
            }
            t.Check(bounded && continuous,$"V4 材质 {i} 正负坐标连续且索引合法");
        }
        t.Equal(70,sum,"V4 各环境各七十张材质");
        bool ok=true;
        for(int x=-20;x<=20;x++)
        for(int y=-20;y<=20;y++)
        {
            var a=Nex.App.GroundV4Layout.Bank(x*.1f,y*.1f,(x-y)*.05f);
            ok &= a.X>=0 && a.Y>=0 && a.Z>=-.00001f && a.W>=-.00001f &&
                (a.X+a.Y+a.Z+a.W)<=1.00001f;
        }
        t.Check(ok,"潮滩五类材料的混合权重保持归一");
        t.Check(Nex.App.GroundV4Layout.Bank(1,0,0).Y==1 &&
            Nex.App.GroundV4Layout.Bank(-1,1,0).W==1 &&
            Nex.App.GroundV4Layout.Bank(-1,-1,-1).Z==1,"基岩、草岸和淤泥均可独立出现");
    }

    private static void CatalogSummary(TestRunner t)
    {
        // 一个字面量块含两个完整地块和一个尾字节，后接损坏的块。
        byte[] packed = new byte[4 + 1 + 23 + 3 + 4];
        packed[0] = 27;
        packed[2] = 23;
        packed[4] = 17 + 23;
        packed[9] = packed[10] = 255;
        packed[20] = 19;
        packed[28] = 17;
        packed[31] = 5;
        var text = Convert.ToBase64String(packed);
        var input = System.Text.Encoding.Latin1.GetBytes(
            $"[MAP]\r\nSize=0,0,2,1\n[Basic]\nName=test\n[map]\nTheater=SNOW\n" +
            $"[IsoMapPack5]\n1={text[..12]}\n[Waypoints]\n0=1001\n[isomappack5]\n2={text[12..]}\n");
        var map = MapFile.TryParse(input)!;
        t.Check(MapFile.ReadSummary(input) == new MapFile.Summary(2, 1, "SNOW", 2, 0, 19),
            "目录按原顺序合并分段、处理 Clear 并跳过残缺尾部");
        t.Check(map.Tiles.Count == 2 && map.Tiles[0].TileIndex == 0 && map.Tiles[1].TileIndex == 19
            && map.Waypoints.Count == 1 && map.Name == "test", "完整解析保留目录外的出生点和名称");
        t.Check(MapFile.ReadSummary("[Map]\nSize=0,0,2,1\n[IsoMapPack5]\n1=!"u8.ToArray()) == null,
            "目录忽略无有效地块的地图");
    }

    private static void SharedTemplates(TestRunner t)
    {
        if(Ra2AssetLibrary.FindGameDirectory() is not {} path) return;
        TileSetCatalog.Templates templates;
        TmpFile? original;
        using(var first=Ra2AssetLibrary.Open(path))
        {
            var catalog=TileSetCatalog.Load(first)!;
            original=catalog.GetTileVariant(catalog.ClearTile,0,0);
            templates=new TileSetCatalog.Templates(catalog);
        }
        using var next=Ra2AssetLibrary.Open(path);
        var second=templates.Bind(next);
        t.Check(original!=null && ReferenceEquals(original, second.GetTileVariant(second.ClearTile,0,0)),
            "换图复用已解码的温带模板");
        t.Check(second.GetTileVariant(second.WaterSet,0,0)!=null,
            "首局文件已关闭时，新地图能继续加载未访问的水面模板");
    }

    private static void BandedTerrain(TestRunner t)
    {
        var random = new Random(912);
        var colors = new byte[768];
        random.NextBytes(colors);
        var palette = Palette.Load(colors);
        TmpFile MakeTile(int flags)
        {
            var bytes = new byte[72 + 1800 + 2 * 20 * 50];
            void Put(int offset, int value) => BitConverter.TryWriteBytes(bytes.AsSpan(offset), value);
            Put(0, 1); Put(4, 1); Put(8, 60); Put(12, 30); Put(16, 20);
            Put(36, 2872); Put(40, 11); Put(44, -25); Put(48, 20); Put(52, 50); Put(56, flags);
            random.NextBytes(bytes.AsSpan(72));
            return TmpFile.Parse(bytes);
        }
        var variants = new[] { MakeTile(0), MakeTile(2), MakeTile(3) };
        var draws = new System.Collections.Generic.List<IsoTileSurface.TileDraw>();
        for (int i = 0; i < 1200; i++)
            draws.Add(new(variants[i % 3], 0, random.Next(-32, 360), random.Next(-30, 380),
                random.Next(20), random.Next(6), palette));
        foreach (var scale in new[] { 1f, .999f, .73f, .32f })
        {
            var serial = new IsoTileSurface(251, 213);
            var bands = new IsoTileSurface(251, 213);
            foreach (var d in draws)
                serial.DrawTile(d.Template, d.Image, d.X, d.Y, d.Depth, d.Level, d.Colors, scale);
            bands.DrawTiles(draws, scale);
            t.Check(serial.Pixels.AsSpan().SequenceEqual(bands.Pixels) &&
                serial.ZBuffer.AsSpan().SequenceEqual(bands.ZBuffer) &&
                serial.HeightBuffer.AsSpan().SequenceEqual(bands.HeightBuffer),
                $"地形分带与串行绘制颜色、深度、高度一致（含崖壁和越界，比例 {scale}）");

            var cropped = new IsoTileSurface(129,117){OffsetX=37,OffsetY=23};
            cropped.DrawTiles(draws,scale);
            var sprite=new byte[115*83*4];
            random.NextBytes(sprite);
            serial.BlendSprite(sprite,115,83,98,53,scale);
            cropped.BlendSprite(sprite,115,83,98,53,scale);
            bool same=true;
            for(int y=0; y<cropped.Height; y++)
            {
                int src=(y+cropped.OffsetY)*serial.Width+cropped.OffsetX;
                int dst=y*cropped.Width, w=cropped.Width;
                same &= serial.Pixels.AsSpan(src*4,w*4).SequenceEqual(cropped.Pixels.AsSpan(dst*4,w*4)) &&
                    serial.ZBuffer.AsSpan(src,w).SequenceEqual(cropped.ZBuffer.AsSpan(dst,w)) &&
                    serial.HeightBuffer.AsSpan(src,w).SequenceEqual(cropped.HeightBuffer.AsSpan(dst,w));
            }
            t.Check(same,$"紧凑底图保留原采样、遮挡、坡面高度和景物（比例 {scale}）");
        }
    }

    /// <summary>同一坐标重复取值必须完全一致，否则烘焙与缩略图会对不上。</summary>
    private static void HashIsStable(TestRunner t)
    {
        for (var y = 0; y < 32; y++)
        {
            for (var x = 0; x < 32; x++)
            {
                var first = TileSetCatalog.PickScatteredVariant(8, x, y);
                var second = TileSetCatalog.PickScatteredVariant(8, x, y);
                if (first != second)
                {
                    t.Fail($"同坐标散列不稳定：({x},{y}) 得到 {first} 与 {second}");
                    return;
                }
            }
        }

        t.Check(TileSetCatalog.PickScatteredVariant(8, 0, 0) != TileSetCatalog.PickScatteredVariant(8, 1, 0),
            "相邻格不应总是同一张变体图");
        t.Equal(0, TileSetCatalog.PickScatteredVariant(1, 17, 23), "只有一张变体时固定取第 0 张");
    }

    /// <summary>变体号必须落在 [0, count) 内，越界会画错子块。</summary>
    private static void HashStaysInRange(TestRunner t)
    {
        var inRange = true;
        for (var y = 0; y < 64; y++)
        {
            for (var x = 0; x < 64; x++)
            {
                var value = TileSetCatalog.PickScatteredVariant(8, x - 32, y - 32);
                if (value is < 0 or >= 8)
                {
                    inRange = false;
                    break;
                }
            }
        }

        t.Check(inRange, "散列结果始终落在变体范围内（含负坐标）");
    }

    /// <summary>
    /// 散列要打散相邻格，也要打散 4 格周期：原来的 4×4 晶格在 (x+4, y) 上一定是同一张图，
    /// 这正是肉眼能看出来的重复节奏。
    /// </summary>
    private static void HashScattersNeighbours(TestRunner t)
    {
        const int size = 32;
        const int count = 8;
        var used = new bool[count];
        var neighbourSame = 0;
        var latticeSame = 0;
        var pairs = 0;

        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var value = TileSetCatalog.PickScatteredVariant(count, x, y);
                used[value] = true;

                if (x + 1 < size)
                {
                    pairs++;
                    if (value == TileSetCatalog.PickScatteredVariant(count, x + 1, y))
                        neighbourSame++;
                }

                if (x + 4 < size && value == TileSetCatalog.PickScatteredVariant(count, x + 4, y))
                    latticeSame++;
            }
        }

        var usedAll = true;
        foreach (var flag in used)
        {
            if (!flag)
                usedAll = false;
        }

        t.Check(usedAll, "32×32 区域内八张变体图全部被用到");
        t.Check(neighbourSame < pairs / 4, $"相邻格同图的比例应远低于固定晶格（实际 {neighbourSame}/{pairs}）");
        t.Check(latticeSame < size * size / 4, $"不再出现 4 格周期的重复节奏（实际 {latticeSame} 处）");
    }

    /// <summary>只有纯平面地块能换图：斜坡、崖壁扩展、抬高和水面动画帧都保持原样。</summary>
    private static void OnlyFlatGroundIsInterchangeable(TestRunner t)
    {
        t.Check(Flat().IsFlatGround, "平地地块可以互换");
        t.Check(!Flat(ramp: 3).IsFlatGround, "斜坡地块不能互换");
        t.Check(!Flat(height: 4).IsFlatGround, "抬高地块不能互换");
        t.Check(!Flat(flags: 0x01).IsFlatGround, "带崖壁扩展的地块不能互换");
        t.Check(!new TmpImage().IsFlatGround, "空地块不能参与互换");
    }

    private static TmpImage Flat(byte ramp = 0, byte height = 0, uint flags = 0) => new()
    {
        Height = height,
        RampType = ramp,
        Flags = flags,
        TileData = new byte[900],
    };
#endif
}
