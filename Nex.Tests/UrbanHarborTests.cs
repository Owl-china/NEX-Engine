#if NEX_BETA
using System;
using System.Linq;
using System.IO;
using Nex.App;
using Nex.Engine.Formats;
using Nex.Engine.Rendering;

namespace Nex.Tests;

internal static class UrbanHarborTests
{
    static void CheckShadow(TestRunner t)
    {
        var mask=new byte[5*3*4];
        t.Check(!TemperateView.IsGroundProjection(mask,5,3),"空白透明层不参与城市地面受影");
        for(int i=0;i<15;i++)
        {
            int p=i*4;
            mask[p]=17;mask[p+1]=24;mask[p+2]=34;mask[p+3]=(byte)(i*13);
        }
        t.Check(TemperateView.IsGroundProjection(mask,5,3) &&
            !TemperateView.IsGroundProjection(mask,5,4),"按完整尺寸识别城市投影层");
        mask[7]=255;
        t.Check(!TemperateView.IsGroundProjection(mask,5,3),"实色精灵保留原合成");
        mask[7]=13;mask[4]=18;
        t.Check(!TemperateView.IsGroundProjection(mask,5,3),"普通彩色精灵保留原合成");
        mask[4]=17;
        var before=mask.ToArray();
        foreach(int factor in new[]{1,2,4})
        {
            byte[] Render(int ox,int oy)
            {
                // A short strip is enough to test the first three rows of a chunk.
                byte[] ground=Enumerable.Repeat((byte)160,256*3*4*factor*factor).ToArray();
                ground[3]=0;
                TemperateView.ReceiveProjection(mask,5,3,ox,oy,ground,factor,
                    Math.Max(0,ox),Math.Max(0,oy),Math.Min(256,ox+5),Math.Min(3,oy+3));
                return ground;
            }
            var all=Render(8,0);
            var left=Render(254,0);
            var right=Render(-2,0);
            bool same=right[3]==0 && right[0]==160 && left[0]==160 &&
                right[(factor*256+factor)*4]<160 && before.SequenceEqual(mask);
            for(int y=0;y<3*factor;y++)
            for(int x=0;x<5*factor;x++)
            {
                int offset=254*factor+x;
                var sample=offset>=256*factor?right:left;
                int p=(y*256*factor+offset%(256*factor))*4;
                int q=(y*256*factor+8*factor+x)*4;
                if(sample[p+3]!=0)same&=sample.AsSpan(p,4).SequenceEqual(all.AsSpan(q,4));
            }
            t.Check(same,"城市跨区受影保持材质透明度、原图与拼接位置 "+factor+"x");
        }
    }

    internal static void Run(TestRunner t)
    {
        var bytes=new byte[768];
        for(int i=0;i<256;i++)
        {
            bytes[3*i]=(byte)(i%46+13);
            bytes[3*i+1]=(byte)(i%21+30);
            bytes[3*i+2]=(byte)(i%17+10);
        }
        var colors=Palette.Load(bytes);
        var port=new UrbanSurface(colors,true){Design=UrbanDesign.Quay};
        var alternate=new UrbanSurface(colors,true){Design=UrbanDesign.Stone};
        string atlas=Path.Combine(AppContext.BaseDirectory,"Assets","GroundV3","Harbor03");
        if(Directory.Exists(atlas) && Directory.GetFiles(atlas,"*.dds").Length>=24 &&
            Environment.GetEnvironmentVariable("NEX_URBAN_RELIEF")!="0")
            t.Check(port.ScannedGround,"老港第三版能从实际发布目录读取整套材质");
        t.Check(!alternate.ScannedGround,"其他城市风格不启用老港地表");
        CheckShadow(t);
        bool stable=true,classic=true;
        foreach(var (family,n,cols,rows) in new (string,int,int,int)[]
        {
            ("rough",4,7,4),("rough",5,7,4),("rough",7,4,7),("rough",8,4,7),
            ("rough",9,4,7),("rough",10,4,7),("baseb",1,6,6)
        })
        {
            ushort At(int k)=>UrbanSurface.RoadPhase(family,n-1,new MapTileEntry{
                X=(short)(23+k%cols),Y=(short)(41+k/cols),Level=5,SubTileIndex=(byte)k});
            ushort a=At(0);
            stable &= a!=0 && Enumerable.Range(0,cols*rows).All(k=>At(k)==a);
            classic &= alternate.Mask(family,n-1,a).GetColor(132)==alternate.Mask(family,n-1).GetColor(132);
        }
        t.Check(stable,"城市广场、球场和泳池所有非零高度子格共用同一原点");
        t.Check(classic,"不启用老港地形的风格仍然读取原公共场地分类");

        byte[] Region(int left,int top,int w,int h,GraphicsQuality q)
        {
            int pad=UrbanSurface.Pad;
            var mask=new IsoTileSurface(w+pad*2,h+pad*2);
            var route=UrbanSurface.RoadPhase("proad",9,new MapTileEntry{X=1,Y=1});
            for(int i=0;i<mask.Height;i++)
            for(int j=0;j<mask.Width;j++)
            {
                int x=left+j-pad,y=top+i-pad,k=(i*mask.Width+j)*4;
                string family=(x,y) switch
                {
                    _ when y>13 && x+2*y<20=>"water",
                    _ when y>7 && x+2*y<20=>"shore",
                    _ when x-2*y>24=>"proad",
                    _ when x+2*y>37=>"pvclr",
                    _ when x+2*y>14=>"clerx",
                    _ when x-2*y>8=>"rmpfx",
                    _ when x-2*y> -13=>"sandy",
                    _ when x<-19=>"glat",
                    _ when y<3=>"droads",
                    _=>"clear"
                };
                int index=family=="proad"?9:family=="droads"?3:0;
                var (r,g,b)=port.Mask(family,index,family=="proad"?route:(ushort)0)
                    .GetColor((byte)(1+((x*11^y*61)&127)));
                mask.Pixels[k]=r;mask.Pixels[k+1]=g;mask.Pixels[k+2]=b;mask.Pixels[k+3]=255;
            }
            return port.Render(mask,left,top,q.TerrainFactor,q);
        }
        const int dx=-37,dy=-21,w=70,h=54;
        foreach(var tier in new[]{QualityLevel.VeryLow,QualityLevel.Low,QualityLevel.Medium,
            QualityLevel.High,QualityLevel.Ultra})
        {
            var q=GraphicsQuality.Resolve(tier,8192,1920,1080);
            int f=q.TerrainFactor;
            var reference=Region(dx,dy,w,h,q);
            bool AtOpen(int x,int y)
            {
                int p=4*((y-dy)*w*f*f+(x-dx)*f);
                for(int j=0;j<f;j++)
                for(int i=0;i<f;i++)if(reference[p+4*(i+j*w*f)+3]!=0)return false;
                return true;
            }
            t.Check(AtOpen(-25,10) && AtOpen(-23,19),"城市岸线和水体继续透出原有独立底图 "+tier);
            bool seamless=reference.Any(p=>p!=0);
            foreach(int k in new[]{2,0,1,3,0})
            {
                int x=k%2*(w/2),y=k/2*(h/2);
                var sample=Region(dx+x,dy+y,w/2,h/2,q);
                int stride=w/2*f*4;
                for(int j=0;j<h/2*f;j++)
                    seamless &= reference.AsSpan(((y*f+j)*w+x)*f*4,stride)
                        .SequenceEqual(sample.AsSpan(j*stride,stride));
            }
            t.Check(seamless,"城市负坐标草坡、沙岸、砖石与道路平移折返逐像素一致 "+tier);
        }
    }
}
#endif
