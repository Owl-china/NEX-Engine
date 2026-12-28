#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using Nex.App;

namespace Nex.Tests;

internal static class ShelfHabitatTests
{
    internal static void Run(TestRunner t)
    {
        var before=OceanOptics.Default;
        var normal=ShelfHabitats.Capture(before);
        t.Check(normal==new ShelfHabitats(1,1),"浅海和中海默认独立启用");
        var row=new Dictionary<string,string> {["ReefCover"]="-.33",["MidShelfCover"]="2.1"};
        var ini=new Dictionary<string,Dictionary<string,string>> {["OceanOptics"]=row};
        t.Check(ShelfHabitats.Capture(before.Read(ini))==new ShelfHabitats(0,1.5f),"礁床强度配置上下限");
        row["ReefCover"]="NaN";row["MidShelfCover"]=".75";
        t.Check(ShelfHabitats.Capture(before.Read(ini))==new ShelfHabitats(1,.75f),"海床非法值保留上层配置，允许小数");
        for(int i=1;i<=5;i++){
            var q=GraphicsQuality.Resolve((QualityLevel)i,0,1920,1080);
            var active=before.Select(q,null,true);
            t.Check(ShelfHabitats.Capture(active)==normal && (active.Caustics>0)==(i>=3),
                "礁体全档保留，水下焦散从中档开启 "+i);
        }
        // 编译后的程序集偶尔与纹理等长。用固定的截断样本验证长度检查。
        string invalid=Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(invalid,[0x7f]);
            t.Check(ShelfHabitats.Load(invalid)==null,"尺寸异常时可回退到原海床");
        }
        finally { File.Delete(invalid); }
        t.Check(ShelfHabitats.Load(invalid)==null,"文件缺失时可回退到原海床");
        if(!ShelfHabitats.Available){
            t.Check(!normal.Living(3)&&!normal.Rocky(3),"缺图时保持既有海岸选材");
            return;
        }

        const int size=512;
        const byte sand=168;
        static byte[] Base(int w){
            var bytes=new byte[w*w*2+1024];
            Array.Fill(bytes,sand);return bytes;
        }
        var plain=Base(size);
        var relief=new byte[1024*512];Array.Fill(relief,(byte)151);
        var off=new ShelfHabitats(0,0);
        var warm=new ShelfHabitats(1,0);
        var rock=new ShelfHabitats(0,1);
        byte[] Scene(int id,ShelfHabitats selection,string? climate=null,byte[]? z=null,int w=size)
        {
            byte[] bytes=Base(w);
            selection.Basin(bytes,w,id,z,climate);
            return bytes;
        }
        t.Check(plain.AsSpan().SequenceEqual(Scene(22,off)),"海床关闭两项后色图保持原样");
        t.Check(plain.AsSpan().SequenceEqual(Scene(22,warm,"des")) &&
                plain.AsSpan().SequenceEqual(Scene(22,warm,"sno")) &&
                plain.AsSpan().SequenceEqual(Scene(22,warm,"urb")) &&
                !plain.AsSpan().SequenceEqual(Scene(22,warm,"tem")),"复用观测站时以实战气候限制活礁");
        var low=new byte[1024*512];Array.Fill(low,(byte)119);
        t.Check(plain.AsSpan().SequenceEqual(Scene(22,normal,null,low)),"海洞和深凹地不覆盖");
        foreach(var region in OceanRegion.Installed){
            var site=WeatherOceanSite.Sites[region.Anchor-8];
            var shallow=Scene(region.Anchor,warm,null,relief);
            var middle=Scene(region.Anchor,rock,null,relief);
            var combined=Scene(region.Anchor,normal,null,relief);
            bool band=true,alpha=true,independent=true;
            int n=0,m=0;
            for(int y=0;y<size/2;y++){
                float v=(y+.5f)*128/size-32;
                float lip=region.Boundary(v),slope=region.Break(v);
                for(int x=0;x<size;x++){
                    int p=4*(y*size+x);
                    alpha &=combined[p+3]==sand;
                    float u=(x+.5f)*64/size-32;
                    bool a=Changed(shallow,p),b=Changed(middle,p);
                    if(a){
                        n++;
                        band &=site.U+u>WeatherLabMap.West && site.U+u<WeatherLabMap.East && u<slope;
                    }
                    if(b){m++;band &=u>slope;}
                    if(a || b)band &=u<lip-2.99f;
                    independent &=!(a&&b) && Equal(combined,a?shallow:middle,p);
                }
            }
            t.Check(alpha&&combined.AsSpan(size*size*2).SequenceEqual(plain.AsSpan(size*size*2)),
                "透明边界与附加高度行不变 "+site.Stage);
            t.Check(independent&&band,"浅海与中海互不改写，隔离外海和非温带 "+site.Stage);
            t.Check(site.Thermal?(n==0&&m==0):m>100,"保留火山主体，其余中海有新增岩组 "+site.Stage);
            if(!site.Thermal&&site.U>WeatherLabMap.West+32&&site.U<WeatherLabMap.East-32)
                t.Check(n>100,"常温浅海保留成簇礁床 "+site.Stage);
        }
        var first=Scene(22,normal,null,relief);
        var near=Scene(22,normal,null,relief,size*2);
        _=Scene(24,normal);
        var back=Scene(22,normal,null,relief);
        int same=0,total=0;
        for(int y=0;y<size/2;y++)for(int x=0;x<size;x++){
            if(!Changed(first,4*(y*size+x)))continue;
            int p=4*(y*2*size*2+2*x);
            total++;if(Changed(near,p)||Changed(near,p+4)||Changed(near,p+8*size)||Changed(near,p+8*size+4))same++;
        }
        t.Check(first.AsSpan().SequenceEqual(back) && total>3000 && 100*same>=94*total,
            "换区折返像素一致，缩放后礁体仍在原坐标");
        t.Check(Array.TrueForAll(relief,c=>c==151),"海床美术不写地形高程");
        foreach(var profile in new[]{1,4,7,8,12,13,18,20}){
            byte[] coast=new byte[256*512*4];
            normal.Coast(coast,profile);
            t.Check(Array.TrueForAll(coast,c=>c==0),"湖泊与细砾参考行原样保留 "+profile);
        }
        var pair=new byte[256*512*4];normal.Coast(pair,3);
        t.Check(pair.AsSpan(0,256*256*4).IndexOfAnyExcept((byte)0)>=0&&
            pair.AsSpan(256*256*4).IndexOfAnyExcept((byte)0)>=0,"连续海岸两条水带均有新内容");
        static bool Changed(byte[] a,int p)=>a[p]!=sand||a[p+1]!=sand||a[p+2]!=sand;
        static bool Equal(byte[] a,byte[] b,int p)=>a[p]==b[p]&&a[p+1]==b[p+1]&&a[p+2]==b[p+2];
    }
}
#endif
