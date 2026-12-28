#if NEX_BETA
using System;
using System.Buffers;
using Nex.App;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static class LunarTerrainTests
{
    internal static void Run(TestRunner t)
    {
        CheckEdits(t,4020,4100);
        CheckEdits(t,443,381);
        CheckStreaming(t);
        CheckPatch(t);
    }

    private static void CheckStreaming(TestRunner t)
    {
        LunarStreaming Read(string text,LunarStreaming config)=>config.Apply(
            IniFile.ParseText("[LunarStreaming]\n"+text).GetSection("LunarStreaming"));
        var config=new LunarStreaming();
        foreach(var level in new[]{QualityLevel.VeryLow,QualityLevel.Low,QualityLevel.Medium,QualityLevel.High,QualityLevel.Ultra})
        {
            var quality=GraphicsQuality.Resolve(level,0,1904,1041);
            var rules=config.Resolve(quality);
            t.Check(rules.CacheMiB==Math.Max(132,quality.CacheMiB)&&rules.Rings==quality.PrefetchRings,
                $"月面预取沿用 {level} 预算");
        }
        var baseRules=Read("Rings=0\nCacheMiB=160\nWorkers=2",config);
        var beta=Read("Workers=0\nWarmViews=no\nUploadKiB=3072",baseRules);
        t.Check(beta==new LunarStreaming(0,3072,160,0,false)&&beta.Apply(null)==beta,"月面预取支持 INI 逐键覆盖与关闭");
        var capped=Read("Workers=1024\nUploadKiB=8\nCacheMiB=9999\nRings=99",config);
        t.Check(capped==new LunarStreaming(8,1400,1024,4,true),"月面预取限制异常预算");
        t.Check(LunarDetail.ScaleAt(.9f)==1&&LunarDetail.ScaleAt(.91f)==2&&
            LunarDetail.ScaleAt(1.949f)==2&&LunarDetail.ScaleAt(1.95f)==4,"镜头精度阈值保持不变");
    }

    private static void CheckPatch(TestRunner t)
    {
        const int w=340,h=202,pad=160;
        var z=new float[w*2*(h+pad)];
        for(int i=0;i<z.Length;i++)z[i]=22*MathF.Sin(.07f*(i%w))+15*MathF.Cos(.04f*(i/w));
        using var detail=new LunarDetail(w,h,z,pad,w/2,h/2);
        var random=new Random(236);
        for(int s=0;s<3;s++)random.NextBytes(detail.Flux[s]=new byte[z.Length]);
        int old=detail.Access.Revision;
        detail.Access.BeginEdit();
        detail.Access.EndEdit();
        t.Check(detail.Tile(0,0,2,0,old)==null,"地表变形后旧任务不能发布纹理");
        foreach(int scale in new[]{1,2,4})
        {
            int size=144*scale+4;
            int sun=scale==1?0:scale==2?1:2;
            int revision=detail.Access.Revision;
            var whole=detail.Tile(144,0,scale,sun,revision)!;
            var clip=new LunarDetail.Box(3,size/2,size-1,size-2);
            var patch=detail.Tile(144,0,scale,sun,revision,clip)!;
            bool same=true;
            for(int y=0;y<clip.Height;y++)
                same&=patch.AsSpan(y*clip.Width*4,clip.Width*4).SequenceEqual(
                    whole.AsSpan(((clip.Y0+y)*size+clip.X0)*4,clip.Width*4));
            ArrayPool<byte>.Shared.Return(whole);
            ArrayPool<byte>.Shared.Return(patch);
            t.Check(same,$"月面 {scale} 倍纹理局部重绘与整体重绘像素一致");
        }
    }

    private static void CheckEdits(TestRunner t,int w,int h)
    {
        const int size=LunarLabMap.Width;
        int ox=w/2,oy=h/2;
        var heights=new float[w*h];
        var valid=new bool[size*size];
        Array.Fill(valid,true);
        var world=new GameWorld(size,size);
        var reference=new GameWorld(size,size);
        var incremental=new LunarGround();
        var full=new LunarGround();
        incremental.Sample(heights,w,h,ox,oy);
        incremental.Bind(world,valid);
        var initialLevels=world.TileLevels;
        var edits=new (int X,int Y,int R,float Amplitude)[]{
            (ox+5,oy-7,74,-56),(ox+5,oy-7,74,0),
            (ox-9,oy+1,Math.Min(246,h/2-3),62),
            (w-27,26,24,55),(26,h-27,24,-44)
        };
        foreach(var (cx,cy,r,amplitude) in edits)
        {
            for(int j=-r;j<=r;j++)for(int i=-r;i<=r;i++)
                heights[(cy+j)*w+cx+i]=amplitude*MathF.Max(0,1-(i*i+j*j)/(float)(r*r));
            var region=incremental.Resample(heights,w,h,ox,oy,cx,cy,r);
            incremental.Bind(world,valid,region);
            full.Sample(heights,w,h,ox,oy);
            full.Bind(reference,valid);
            bool same=ReferenceEquals(initialLevels,world.TileLevels);
            for(int y=0;y<size&&same;y++)
            for(int x=0;x<size;x++)
                if(incremental.Level(x+.31f,y+.79f)!=full.Level(x+.31f,y+.79f)||
                    world.LevelAt(x,y)!=reference.LevelAt(x,y)||
                    world.TerrainAt(x,y)!=reference.TerrainAt(x,y)||
                    world.CheckBuildSite(x,y,1,1)!=reference.CheckBuildSite(x,y,1,1))
                {
                    same=false;
                    break;
                }
            t.Check(same,$"月面局部更新与整图重算一致（{w}×{h}，{cx},{cy}，半径 {r}）");
            incremental.ClearForDriver(world,63,63);
        }
    }
}
#endif
