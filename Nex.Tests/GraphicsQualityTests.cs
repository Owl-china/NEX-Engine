#if NEX_BETA
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Nex.App;

namespace Nex.Tests;

internal static class GraphicsQualityTests
{
    public static void Run(TestRunner t)
    {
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
            t.Equal((QualityLevel)i,q.Level,"手动配置优先 "+i);
            t.Equal(factors[i-1],q.TerrainFactor,"地表倍率上限 "+i);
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
}
#endif
