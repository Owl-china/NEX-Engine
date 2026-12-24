#if NEX_BETA
using System;
using System.Buffers.Binary;
using System.IO;
using Nex.Engine;
using Nex.Engine.Formats;
using AssetRipper.TextureDecoder.Bc;
using AssetRipper.TextureDecoder.Rgb.Formats;

namespace Nex.Tests;

internal static class DdsTests
{
    public static void Run(TestRunner t)
    {
        var data=new byte[148+32+16+16+16];
        void Put(int offset,int value) => BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(offset),value);
        Put(0,0x20534444); Put(4,124); Put(12,4); Put(16,8); Put(28,4);
        Put(76,32); Put(80,4); Put(84,0x30315844); Put(128,98); Put(132,3); Put(140,1);
        for (int p=148;p<data.Length;p+=16) data[p]=64;
        data[180]=32;
        var dds=new Bc7Dds(data);
        t.Check(dds.Width==8 && dds.Height==4 && dds.Levels==4 && dds.Blocks(1)[0]==32 &&
            dds.Blocks(3).Length==16 && dds.RowBytes(0)==32,"BC7 块行距与小于 4 像素的尾层");
        static bool Reject(byte[] bytes)
        {
            try { _=new Bc7Dds(bytes); return false; }
            catch(InvalidDataException) { return true; }
        }
        t.Check(Reject(data[..20]) && Reject(data[..^1]),"DDS 截断检查");
        foreach (int i in new[]{0,4,12,16,28,76,80,84,128,132,136,140})
        {
            var bad=(byte[])data.Clone();
            bad[i]=i is 136 or 140 ? (byte)4 : (byte)0;
            t.Check(Reject(bad),$"DDS 非法字段 {i}");
        }
        var reserved=(byte[])data.Clone();
        reserved[^16]=0;
        t.Check(Reject(reserved),"BC7 保留模式拒绝");
        t.Check(System.Runtime.CompilerServices.Unsafe.SizeOf<MapTileEntry>() == 12,"每格地形连续存储 12 字节");
        foreach(var relative in new[]{"GroundV3/tem/meadow","GroundV4/des/sand00","GroundV4/sno/rock00",
            "GroundV3/FieldArt/tem/tree01","GroundV3/WaterImpacts/splash1_1"})
        {
            string name=Path.Combine(AppContext.BaseDirectory,"Assets",relative);
            var png=PngDecoder.Decode(name+".png");
            var d=new Bc7Dds(File.ReadAllBytes(name+".dds"));
            bool single=relative.Contains("FieldArt") || relative.Contains("Impacts");
            t.Check(d.Width==png.Width && d.Height==png.Height &&
                d.Levels==(single ? 1 : 1+System.Numerics.BitOperations.Log2((uint)d.Width)),relative+" 尺寸与层数");
            Bc7.Decompress<ColorRGBA<byte>,byte>(d.Blocks(0),d.Width,d.Height,out byte[] rgba);
            long sum=0,alpha=0,total=0;
            for(int i=0;i<rgba.Length;i+=4)
            {
                int a=png.Rgba[i+3];
                alpha+=Math.Abs(a-rgba[i+3]);
                if(a<128)continue;
                for(int c=0;c<3;c++)sum+=Math.Abs(rgba[i+c]-png.Rgba[i+c]);
                total+=3;
            }
            t.Check(total>0 && sum<total*8 && alpha<rgba.Length,relative+" 颜色与透明通道");
        }
    }


}
#endif
