#if NEX_BETA
using System;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class SnowShoreTests
{
    internal static void Run(TestRunner t)
    {
        var style=OceanOptics.Default;
        OceanOptics Read(string value)=>style.Read(UnitRules.ParseSections("[OceanOptics]\nShoreIce="+value));
        t.Check(style.ShoreIce==1 && Read("NaN")==style && Read("-1").ShoreIce==0 &&
            Read("3").ShoreIce==1.5f && Read(".6")==style with { ShoreIce=.6f },
            "雪岸冰板默认开启，错误值不覆盖，范围 0..1.5，独立于海床");
        foreach(var i in new[]{1,2,3,4,5,1})
        {
            var q=GraphicsQuality.Resolve((QualityLevel)i,0,1920,1080);
            t.Check(Read(".6").Select(q,null,true).ShoreIce==.6f,"雪岸冰板各档同源，折返 "+i);
        }
        var art=new PolarArt();
        PolarArt.Raster[] floes=[art.Build(3,false),art.Build(28,false),art.Build(37,false)];
        byte[] first=(byte[])floes[0].Pixels.Clone();
        byte[] old=art.Shelf(floes,0),ice=art.Shelf(floes,1);
        t.Check(old.AsSpan().SequenceEqual(art.Shelf([],1)),"没有浮冰切片时退回原有薄冰");
        t.Check(ice.Length==1024*512*4 && ice.AsSpan().SequenceEqual(art.Shelf(floes,1)) &&
            first.AsSpan().SequenceEqual(floes[0].Pixels),"岸冰复用同尺寸贴图，重进一致，不改变漂浮冰盘");
        int plates=0,leads=0;
        for(int p=3;p<ice.Length;p+=4)
        {
            if(ice[p]>224 && ice[p]>old[p])plates++;
            if(ice[p]<114)leads++;
        }
        t.Check(plates>ice.Length/40 && leads>ice.Length/400,"贴岸大冰板和透水裂隙同时存在");
    }
}
#endif
