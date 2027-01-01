#if NEX_BETA
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Nex.Engine.Formats;
using Nex.Engine.Rendering;
using Nex.App;

namespace Nex.Tests;

internal static class NativeTileTests
{
    internal static void Run(TestRunner test)
    {
        // Pinholes, connected cavities, a notch open to the sky, and an intact foreground.
        var sheet=new IsoTileSurface(32,26);
        for(int j=1;j<25;j++)
        for(int i=1;i<31;i++)
        {
            if((i==9 && j==5) || (i>=10 && i<17 && j>=9 && j<16) ||
               (i==24 && j<=10) || (i>=22 && i<=26 && j==10))continue;
            int k=j*32+i;
            sheet.Pixels[4*k]=(byte)i;sheet.Pixels[4*k+3]=255;
            sheet.HeightBuffer[k]=15;sheet.ZBuffer[k]=(short)j;
        }
        var initial=sheet.Pixels.ToArray();
        var depths=sheet.ZBuffer.ToArray();
        var heights=sheet.HeightBuffer.ToArray();
        int changes=TerrainGaps.Close(sheet);
        test.Check(changes==50 && sheet.Pixels[(10*32+22)*4+3]==0 &&
            sheet.Pixels[(5*32+9)*4+3]==255 && TerrainGaps.Close(sheet)==0 &&
            sheet.ZBuffer.SequenceEqual(depths) && sheet.HeightBuffer.SequenceEqual(heights) &&
            Enumerable.Range(0,depths.Length).All(i=>initial[4*i+3]==0 ||
                initial.AsSpan(i*4,4).SequenceEqual(sheet.Pixels.AsSpan(i*4,4))),
            "封闭孔洞只修颜色，外缘凹口、已画前景、逐像素深度和高度保持不变");
        var plane=new TmpImage{Flags=2,TileData=Enumerable.Repeat((byte)1,900).ToArray(),ZData=new byte[900]};
        var tile=new TmpFile(1,1,60,30,[plane]);
        var neutralGround=Palette.Load(new byte[768]);
        foreach(float scale in new[]{1f,.67f})
        {
            var stamp=new IsoTileSurface(88,64);
            var bank=new IsoTileSurface.TileDraw(tile,0,4,6,10,0,neutralGround,Shoreline.Owner(2,3));
            var front=bank with { X=24,Label=0 };
            stamp.DrawTiles([bank,front,bank with { Depth=9 }],scale);
            test.Check(stamp.TileLabels![(int)(20*scale)*88+(int)(18*scale)]==bank.Label &&
                stamp.TileLabels[(int)(20*scale)*88+(int)(40*scale)]==0,
                $"岸线不覆盖等深前景，后方地块不夺回标签 {scale}");
        }
        var material=new short[88*64];
        var layers=new IsoTileSurface(88,64);
        layers.TrackMaterialDepth(material);
        layers.DrawTile(tile,0,4,6,10,0,neutralGround);
        layers.ZBuffer.CopyTo(material,0);
        layers.DrawTile(tile,0,24,6,10,0,neutralGround);
        test.Check(material[20*88+18]==150 && material[20*88+40]==short.MinValue &&
            layers.ZBuffer[20*88+40]==150,"同深度覆盖后旧高清材质失效，邻格不受影响");
        var longGap=new IsoTileSurface(600,80);
        for(int y=1;y<79;y++)
        for(int x=1;x<599;x++)
            if(x<17 || x>=563 || y<14 || y>=52)longGap.Pixels[4*(y*600+x)+3]=255;
        int broad=0;
        var spanCount=TerrainGaps.Close(longGap,broad:_=>broad++);
        test.Check(spanCount==546*38 && broad==spanCount && longGap.Pixels[4*(27*600+256)+3]==255 &&
            longGap.Pixels[4*(27*600+512)+3]==255,"跨两个高清分块边界的长缺口按整图连通性判定");
        var tiled=new IsoTileSurface(88,64);
        var marker=new IsoTileSurface.TileDraw(tile,0,4,6,10,0,neutralGround,Shoreline.Owner(2,3));
        var batch=Enumerable.Repeat(marker,1024).ToList();
        batch.Add(marker with { X=24,Label=0 });
        tiled.DrawTiles(batch,.67f);
        test.Check(tiled.TileLabels![13*88+12]==marker.Label && tiled.TileLabels[13*88+26]==0,
            "缩小分带绘制保留岸线所有权，前景覆盖后清除标签");

        // Both pale wall pixels and level snow can belong to the same TMP.
        // The left shoulder is in the preceding page. The right tip is exposed.
        {
            const int border=CliffKit.Border,snowSide=2*border+8;
            var bank=new IsoTileSurface(snowSide,snowSide);
            bank.DrawLabeledTile(tile,0,border-30,border-14,4,0,neutralGround,
                CliffSurface.Label(CliffTag.Rock,0,tile,0));
            var surface=new CliffTag[snowSide*snowSide];
            var levels=new byte[snowSide*snowSide];
            for(int x=-2;x<8;x++)
            {
                int k=border*snowSide+border+x;
                surface[k]=CliffTag.Soil;
                levels[k]=(byte)(x is -2 or 4?CliffSurface.FaceRise:CliffSurface.FaceRise+1);
                bank.ZBuffer[k]=(short)(levels[k]-15);
            }
            var before=bank.ZBuffer.ToArray();
            byte[] Bake(string climate)
            {
                var snowKit=new CliffKit(new CliffArt(),GraphicsQuality.Resolve(QualityLevel.VeryLow,0,1280,720),climate);
                var mask=CliffPixels.Allocate(8,8,true);
                CliffSurface.Paint(bank,surface,new byte[4*8*8],0,0,1,border,snowKit,1,null,null,levels:levels,faces:mask);
                return mask;
            }
            var snow=Bake("sno");
            test.Check(snow[0]==4 && snow[3]==4 && snow[4]==CliffPixels.Face,
                "跨页的两段雪崖之间保留高台遮挡，浅色岩壁仍是实体");
            test.Check(snow[5]==0 && snow[7]==0 && Bake("tem")[7]==4 && bank.ZBuffer.SequenceEqual(before),
                "伸出雪崖的平雪不裁切单位，不修改地形深度或常温遮挡");
        }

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
            var labeled=new IsoTileSurface(81,48);
            labeled.DrawLabeledTile(sample,0,8,7,20,0,neutral,77);
            test.Check(labeled.Pixels.SequenceEqual(color.Pixels) && labeled.ZBuffer.SequenceEqual(color.ZBuffer) &&
                labeled.HeightBuffer.SequenceEqual(color.HeightBuffer) &&
                labeled.TileLabels!.Select((id,i)=>id==(color.Pixels[i*4+3]!=0?77:0)).All(v=>v),
                $"{extension} 记录可见子块与原图同源，不改变颜色或深度");
            if(sample.Images[0].HasZData)
            {
                labeled.DrawLabeledTile(sample,0,8,7,19,0,neutral,88);
                test.Check(!labeled.TileLabels!.Contains((ushort)88),$"{extension} 后方样本不覆盖前方标签");
            }
            labeled.DrawTile(sample,0,8,7,21,0,neutral);
            test.Check(labeled.TileLabels!.All(v=>v==0),$"{extension} 平地覆盖时不残留悬崖标记");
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
        // The training plant sits next to cliff22. Force even the vertical pixels
        // to read as soil: no part of its extra image may lose the original depth.
        var corner=temperate.GetTileVariant(temperate.CliffSet,21,0)!;
        var colors=lib.LoadPalette("isotem.pal")!;
        const int pad=CliffKit.Border,native=192,side=native+2*pad;
        var cliff=new IsoTileSurface(side,side);
        for(int slot=0;slot<corner.Images.Count;slot++)
        {
            var piece=corner.Images[slot];
            if(piece.IsEmpty)continue;
            int x=6+slot%corner.Width,y=4+slot/corner.Width,level=2+piece.Height;
            cliff.DrawLabeledTile(corner,slot,pad+(x-y)*30-30,pad+(x+y)*15-15,x+y,level,colors,
                CliffSurface.Label(CliffTag.Rock,level,corner,slot));
        }
        var contour=CliffPixels.Allocate(native,native,true);
        var tags=cliff.TileLabels!.Select(v=>v==0?CliffTag.Skip:CliffTag.Soil).ToArray();
        var kit=new CliffKit(new CliffArt(),GraphicsQuality.Resolve(QualityLevel.VeryLow,0,1280,720),"tem");
        CliffSurface.Paint(cliff,tags,new byte[4*native*native],0,0,1,pad,kit,1,null,null,faces:contour);
        int upright=0,gaps=0,overhang=0,badDepth=0;
        var offsets=CliffPixels.Heights(contour,native*native);
        for(int y=0;y<native;y++)
        for(int x=0;x<native;x++)
        {
            int k=(y+pad)*side+x+pad;
            int h=cliff.ZBuffer[k]+14-y-30;
            if(cliff.Pixels[4*k+3]==0 || h<=0 || h>=CliffSurface.FaceRise)continue;
            upright++;
            if(x>=90)overhang++;
            if(contour[y*native+x]!=CliffPixels.Face)gaps++;
            if(offsets[y*native+x]!=h+31)badDepth++;
        }
        test.Check(upright>0 && badDepth==0,"跨格岩壁每个像素都能还原原始 TMP 深度");

        // At the inner tip of a diamond the TMP ends. The next row is the
        // generated slope, which carries height without any TMP alpha or Z.
        {
            int n=2*pad+8,tip=(pad-1)*n+pad+3;
            var seam=new IsoTileSurface(n,n);
            var seamTags=new CliffTag[n*n];
            var relative=new byte[n*n];
            var slope=new float[n*n];
            seamTags[tip]=CliffTag.Soil;
            seam.Pixels[4*tip+3]=255;
            seam.ZBuffer[tip]=45; // local y=-1, absolute rise=60
            relative[tip]=CliffSurface.FaceRise+1;
            slope[tip+n]=30.75f;
            slope[tip+2*n]=31.75f;
            slope[tip+4*n]=45;
            var relief=CliffPixels.Allocate(8,8,true);
            CliffSurface.Paint(seam,seamTags,new byte[4*8*8],0,0,1,pad,kit,1,null,null,
                levels:relative,faces:relief,slopeLift:slope);
            test.Check(relief[3]==2 && relief[11]==2 && relief[19]==0 && relief[27]==0,
                "崖顶菱形跨页后按相接坡面继续遮挡履带，遇到空隙立即停止");
        }
        test.Check(upright>0 && overhang>0 && gaps==0,
            $"电厂斜前方的 cliff22 越过高格右边界，浅色岩面也不留穿孔 {upright}/{overhang}/{gaps}");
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
