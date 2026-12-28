#if NEX_BETA
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Nex.Engine.Formats;
using Nex.Engine.Rendering;

namespace Nex.Tests;

internal static class NativeTileTests
{
    internal static void Run(TestRunner test)
    {
        if(Ra2AssetLibrary.FindGameDirectory() is not {} path)return;
        using var lib=Ra2AssetLibrary.Open(path);
        int total=0,subtiles=0;
        foreach(string extension in NexTiles.Extensions)
        {
            var land=lib.Ground(extension);
            var catalog=TileSetCatalog.Load(lib,"unused.ini",extension)!;
            var a=catalog.GetTileVariant(catalog.ClearTile,0,0);
            test.Check(a?.Images[0].TileRgba is { Length:3600 } && land.Contains("clear01"+extension),
                $"{extension} 新地形基础色块");
            test.Check(lib.ReadFile("clear01"+extension)==null &&
                lib.Media.Find("clear01"+extension)==null,$"{extension} 无旧文件或索引回退");
            test.Check(a!.GroundRevision.Length==32 && a.GroundOffset>0 &&
                lib.LoadTmp("clear01"+extension)!.GroundRevision.Span.SequenceEqual(a.GroundRevision.Span),
                $"{extension} 地表缓存与当前地形包绑定");
            int active=0,parts=0;
            bool valid=true;
            foreach(var name in land.Names)
            {
                var file=lib.LoadTmp(name)!;
                active++;
                valid &= file.GroundRevision.Span.SequenceEqual(a!.GroundRevision.Span) &&
                    file.Width*file.Height==file.Images.Count && file is {BlockWidth:60,BlockHeight:30};
                foreach(var item in file.Images)
                {
                    if(item.IsEmpty)continue;
                    parts++;
                    valid &= item.TileRgba?.Length==3600 && item.TileData.Length==900 &&
                        (!item.HasZData || item.ZData?.Length==900) &&
                        (!item.HasExtraData || (item.ExtraData?.Length==Math.Abs(item.ExtraWidth*item.ExtraHeight) &&
                        item.ExtraRgba?.Length==4*item.ExtraData?.Length));
                }
            }
            test.Check(active>0 && parts>=active-4 && valid,$"{extension} 可解码的颜色、掩码、深度和扩展轮廓");
            total+=active;subtiles+=parts;
            var table=lib.LoadPalette("iso"+extension.Substring(1)+".pal")!;
            var neutral=Palette.Load(new byte[768]);
            var sample=a!;
            var color=new IsoTileSurface(81,48);
            color.DrawTile(sample,0,8,7,20,0,neutral);
            var mask=new IsoTileSurface(81,48);
            mask.DrawMaterialMask(sample,0,8,7,20,0,neutral);
            bool separate=false,same=true;
            for(int k=0;k<color.Pixels.Length;k+=4)
            {
                same &= color.Pixels[k+3]==mask.Pixels[k+3];
                separate |= color.Pixels[k]!=mask.Pixels[k];
            }
            test.Check(same && separate && color.ZBuffer.SequenceEqual(mask.ZBuffer),
                $"{extension} 分类不受 BC7 颜色影响，深度与轮廓一致");
            var draws=new List<IsoTileSurface.TileDraw>();
            for(int j=-4;j<19;j++)
            for(int i=-4;i<19;i++)
            {
                var picked=catalog.GetTileRandom(catalog.ClearTile,0,i,j)!;
                draws.Add(new(picked,0,(i-j)*30+120,(i+j)*15+15,64+i+j,0,table));
            }
            foreach(float scale in new[]{1f,.691f})
            {
                var big=new IsoTileSurface(512,384);
                var clip=new IsoTileSurface(235,211){OffsetX=63,OffsetY=72};
                foreach(var d in draws) big.DrawTile(d.Template,d.Image,d.X,d.Y,d.Depth,d.Level,d.Colors,scale);
                clip.DrawTiles(draws,scale);
                bool exact=true;
                for(int y=0;y<clip.Height;y++)
                    exact &= big.Pixels.AsSpan(4*((y+clip.OffsetY)*big.Width+clip.OffsetX),4*clip.Width)
                        .SequenceEqual(clip.Pixels.AsSpan(4*y*clip.Width,4*clip.Width));
                test.Check(exact,$"{extension} {scale}× 分带裁剪不改变颜色相位");
            }
        }
        test.Check(total>=5536 && subtiles>=21525,"六个剧场的已迁移模板与有效子块数");
        bool closed=false;
        try{_=new NexTiles(Path.Combine(path,Guid.NewGuid().ToString("N")),".tem");}
        catch(FileNotFoundException){closed=true;}
        test.Check(closed,"缺少自有基础包明确报错");
        var temperate=TileSetCatalog.Load(lib)!;
        test.Check(temperate.TryResolveTile(22,out int s,out int ordinal) &&
            temperate.GetTileVariant(s,ordinal,0)?.Images[0] is {IsEmpty:false,Height:0,RampType:0},
            "旧版高度标记仍由地图提供高度，地表使用同剧场基础块");
        foreach(var sample in new[]{("Assets/GroundV3/UrbanV2/CityA",1254,1254),
            ("Assets/GroundV4/CliffFaces/Relief/Alpine_Color",2048,1024),("Modes/Terrain/city",512,512)})
        {
            var file=Path.Combine(AppContext.BaseDirectory,sample.Item1+".dds");
            var image=new Bc7Dds(File.ReadAllBytes(file)).DecodeColor(sample.Item2,sample.Item3);
            test.Check(image.Width==sample.Item2 && image.Height==sample.Item3 &&
                image.Rgba.Length==sample.Item2*sample.Item3*4,$"{sample.Item1} 去除对齐填充");
        }
    }
}
#endif
