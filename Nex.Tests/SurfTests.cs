#if NEX_BETA
using System;
using System.Numerics;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class SurfTests
{
    internal static void Run(TestRunner t)
    {
        var style=SurfProfile.Default;
        // Test actual output of the schedule, including the packet-table wrap.
        int opposite=0,intervals=0;
        bool ordered=true,stable=true;
        double sum=0;
        for(int site=0;site<7;site++)
        {
            float x=40+site*4,y=50;
            double last=0,delta=0;
            for(int id=0;id<=4096;id++)
            {
                double center=(id+.485-.038*x-.026*y)*style.Period;
                var clock=new SeaWaves.SurfTrain(x,y,center,style);
                var front=clock.Sample(0);
                double arrival=center-front.Age*style.Period;
                var at=new SeaWaves.SurfTrain(x,y,arrival,style);
                stable&=at.Center==id && MathF.Abs(at.Sample(0).Age)<1e-5f;
                double gap=arrival-last;
                if(id>0)
                {
                    ordered&=gap>3.77 && gap<7.43 && front.Power>0;
                    if(id>1 && (gap-style.Period)*(delta-style.Period)<0)opposite++;
                    sum+=gap;intervals++;
                }
                delta=gap;last=arrival;
            }
        }
        t.Check(ordered && stable && Math.Abs(sum/intervals-5.6)<.001,
            "分段浪头不超车，序号回绕时到达时刻连续，仍为平均 5.6 秒");
        t.Check(opposite>intervals*.38 && opposite<intervals*.62,"相邻浪头的长短间隔不再机械交替");

        var sea=new SeaWaves();
        var tide=new SeaWaves();
        var earlier=new SeaWaves();
        tide.Update(182.875f,WeatherType.Clear,1);
        earlier.Update(146.875f,WeatherType.Clear,1);
        t.Check(MathF.Abs(tide.TideBefore(36)-earlier.Tide)<.0004f &&
            MathF.Abs(tide.TideBefore(0)-tide.Tide)<.0004f,"跳过多个潮位缓存周期，湿痕仍按实际峰值时刻重建");
        var low=new SeaWaves{Surf=style with {Variation=0,Overlap=0,Reach=0,WetSeconds=0}};
        var w=new SeaWaves.Swash(.08f,0,0,1);
        bool same=true,wet=false,overlap=false,drain=false,wall=true;
        float peak=0,retreat=0;
        for(int i=0;i<1800;i++)
        {
            sea.Update(.05f,WeatherType.Clear,1);
            low.Update(.05f,WeatherType.Clear,1);
            var near=sea.BreakAt(40,50,w,1,0,1,1.25f);
            var next=sea.BreakAt(40,50,w with {Reach=1.1f},1,0,1,1.25f);
            var dry=low.BreakAt(40,50,w,1,0,1,1.25f);
            var hard=sea.BreakAt(40,50,w,1,1,.60f,1.25f);
            wall&=hard.Runup==0 && hard.WetMark==0 && hard.Drain==0 && hard.Travel==0;
            same&=dry.Runup==0 && dry.WetMark==0 && sea.Tide==low.Tide;
            wet|=near.WetMark>.15f && near.WhiteLip<.02f && near.Runup<.05f;
            overlap|=near.Drain>.35f && next.Foam>.16f;
            if(near.Drain>.6f && near.WhiteLip<.03f)
            {
                drain=true;
                retreat=MathF.Max(retreat,near.Foam);
            }
            peak=MathF.Max(peak,near.Foam);
        }
        t.Check(same && wet && wall,"关掉冲滩和湿痕不改慢潮，硬岸只在水侧起浪，滩面留痕晚于白沫");
        t.Check(overlap && drain && peak>retreat*2,"前一道浪退水时外侧仍有新浪峰，退水白沫明显弱于上冲");
        // Sampling only after a camera jump yields the same result as continuous rendering.
        var skip=new SeaWaves();
        skip.Update(90,WeatherType.Clear,1);
        var after=skip.BreakAt(40,50,w,1,0,1,1.25f);
        var continuous=sea.BreakAt(40,50,w,1,0,1,1.25f);
        t.Check(MathF.Abs(after.Foam-continuous.Foam)<1e-4f &&
            MathF.Abs(after.WetMark-continuous.WetMark)<1e-4f,"跳转镜头仍能重建前几股浪的湿痕与泡沫");
        skip.Update(0,WeatherType.Storm,1);
        t.Check(after==skip.BreakAt(40,50,w,1,0,1,1.25f),"暂停时冲滩倒影、白沫和历史水痕不走动");

        var shore=new Shoreline(12,new byte[144],new int[256]);
        var world=new GameWorld(12,12);
        world.FillTerrain(0,0,6,12,TerrainType.Water);
        for(int y=1;y<11;y++)shore.RegisterBank(6,y);
        shore.Build(world);
        var a=shore.Patch(5,5)!;
        var b=shore.Patch(6,5)!;
        bool seam=true;
        for(int j=0;j<=Shoreline.N;j++)
        {
            int i=j*(Shoreline.N+1);
            var dir=a[i+Shoreline.N].Offshore;
            seam&=dir==b[i].Offshore && dir.X<0;
        }
        t.Check(seam && System.Runtime.CompilerServices.Unsafe.SizeOf<Shoreline.Point>()==16,
            "岸线斜率随共边连续，方向指向海面，未增大岸线样本");
        var pattern=WaterLens.FilmPattern;
        t.Check(WaterLens.Trace(pattern,-.25f,2.5f)==WaterLens.Trace(pattern,255.75f,258.5f),
            "退水光纹在负坐标和周期边界连续");
        var film=new SeaWaves.Breaker(0,0,0,0,0,Drain:1,Influence:1);
        t.Check(OceanMesh.ThinFilm(.6f,.04f,film,1)<.3f &&
                OceanMesh.ThinFilm(.6f,1,film,1)==.6f && OceanMesh.ThinFilm(.6f,.04f,film,0)==.6f,
            "薄膜只改变近岸覆盖，关闭后恢复原覆盖");
        t.Check(OceanMesh.Fragment(.7f,1,-.3f,1)==.7f &&
            OceanMesh.Fragment(.7f,0,-.3f,1)<OceanMesh.Fragment(.7f,0,.3f,1) &&
            OceanMesh.Fragment(.7f,0,-.3f,0)==.7f,"岸浪和船体共用泡沫破碎，在受压时保留浪尖");
    }
}
#endif
