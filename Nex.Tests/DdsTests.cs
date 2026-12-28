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
        // Compare against aggregate measurements of the original masters. No PNGs in the test pack.
        foreach(var (relative,width,height,levels,r,g,b,a) in new[]{
            ("GroundV3/tem/meadow",2048,1024,12,73,75,42,255),
            ("GroundV4/des/sand00",1024,512,11,167,138,106,255),
            ("GroundV4/sno/rock00",1024,512,11,140,152,169,255),
            ("GroundV3/FieldArt/tem/tree01",832,256,1,1,2,1,7),
            ("GroundV3/WaterImpacts/splash1_1",448,336,1,26,28,29,10)})
        {
            string file=Path.Combine(AppContext.BaseDirectory,"Assets",relative+".dds");
            var d=Bc7Dds.Ground(file,width,height,levels);
            t.Check(d.Levels==levels,relative+" 尺寸与层数");
            var rgba=new byte[width*height*4+8];
            rgba[^1]=0x5A;
            d.DecodeInto(rgba.AsSpan(0,rgba.Length-8));
            Bc7.Decompress<ColorRGBA<byte>,byte>(d.Blocks(0),width,height,out byte[] reference);
            t.Check(rgba[^1]==0x5A && rgba.AsSpan(0,reference.Length).SequenceEqual(reference),
                relative+" 直接解码与标准解码一致，保留下方高程区");
            long[] sum=new long[4];
            for(int i=0;i<reference.Length;i++)sum[i%4]+=reference[i];
            bool Near(int i,int expected)=>Math.Abs(sum[i]/(double)(width*height)-expected)<3;
            t.Check(Near(0,r)&&Near(1,g)&&Near(2,b)&&Near(3,a),relative+" 原图平均色与透明度");
        }
        TerrainSurfaceTests.Run(t);
    }


}
#endif
