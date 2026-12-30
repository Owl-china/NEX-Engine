#if NEX_BETA
using System;
using System.Diagnostics;
using Nex.Engine;
using static Nex.App.OpsCanvas;

namespace Nex.App;

// Milestones measure completed stages, not time remaining. The longest stage
// advances by registered root pages across every climate in the current map.
internal enum MapLoadStep
{
    Archives=0, Audio=3, Map=6, Materials=10, Projection=14, Coast=20,
    Pages=23, Water=86, Buildings=90, Models=94, Deployment=97, Camera=99, Ready=100
}

internal sealed class MapLoading(GameWindow window,SpriteRenderer renderer,string title)
{
    private readonly Stopwatch elapsed=Stopwatch.StartNew();
    private long lastPageDraw=-1;

    internal static int StagePercent(MapLoadStep step,bool hasPages)
    {
        // Maps without a virtual surface distribute the remaining bar over
        // water, unit art and deployment instead of jumping from 20 to 86.
        if(hasPages || step<MapLoadStep.Water)return (int)step;
        const int start=(int)MapLoadStep.Coast, beforeWater=(int)MapLoadStep.Pages;
        const int omitted=(int)MapLoadStep.Water-beforeWater;
        return start+((int)step-omitted-start)*(100-start)/(100-omitted-start);
    }

    internal static float PagePercent(int done,int total)
    {
        const int start=(int)MapLoadStep.Pages, end=(int)MapLoadStep.Water;
        if(total<=0)return end;
        return start+(end-start)*(Math.Clamp(done,0,total)/(float)total);
    }

    internal void Pages(int done,int total)
    {
        long now=elapsed.ElapsedMilliseconds;
        if(done>0 && done<total && lastPageDraw>=0 && now-lastPageDraw<75)return;
        lastPageDraw=now;
        Draw(PagePercent(done,total),"正在加载地表纹理",done,total);
    }

    internal void Show(MapLoadStep step)
    {
        string label=step switch
        {
            MapLoadStep.Archives=>"正在读取游戏资源",
            MapLoadStep.Audio=>"正在加载音效",
            MapLoadStep.Map=>"正在解析地图",
            MapLoadStep.Materials=>"正在加载地形材质",
            MapLoadStep.Projection=>"正在绘制地形底图",
            MapLoadStep.Coast=>"正在处理岸线与地表植被",
            MapLoadStep.Water=>"正在准备水面与环境",
            MapLoadStep.Buildings=>"正在加载步兵与建筑",
            MapLoadStep.Models=>"正在加载载具与特效",
            MapLoadStep.Deployment=>"正在部署单位与场景",
            MapLoadStep.Camera=>"正在准备初始视角",
            MapLoadStep.Ready=>"地图已就绪",
            _=>throw new ArgumentOutOfRangeException(nameof(step))
        };
        Draw(StagePercent(step,lastPageDraw>=0),label,0,0);
    }

    private void Draw(float percent,string label,int done,int total)
    {
        // The normal game loop is suspended inside LoadTestAssets. Pump window
        // messages without advancing simulation or dispatching tactical input.
        if(!window.PumpMessages())throw new OperationCanceledException();
        window.Clear(.025f,.055f,.08f);
        var g=new OpsCanvas(window.Input,window.Width,window.Height,renderer);
        OrbitSky.Draw(g,new(g.W*.6f,g.H*.36f),percent*.01f);
        g.Box(0,0,g.W,g.H,Night,.35f);
        float x=MathF.Max(86,(g.W-1280)*.5f),y=g.H-154;
        float w=g.W-2*x;
        for(int i=0;i<64;i++)
        {
            float t=i/63f;
            g.Box(0,y-296+i*5,g.W,5.5f,Night,.93f*t*t*(3-2*t));
        }
        g.Box(0,y+24,g.W,g.H-y-24,Night,.94f);
        g.Frame("地图载入","NEX ENGINE    /    BETA",Ice);
        g.Text(title,x-4,y-93,46,Snow,max:w-220);
        g.Text($"{(int)percent}%",x+w,y-93,46,Ice,anchor:1);
        g.Box(x,y,w,12,Mist,.25f);
        float filled=w*percent*.01f;
        if(filled>0)
        {
            g.Box(x,y,filled,12,Ice);
            g.Box(x+filled-2,y-3,2,18,Snow);
        }
        for(int i=1;i<20;i++)g.Box(x+w*i/20,y,1.3f,12,Night,.75f);
        g.Text(label,x,y+33,21,Snow);
        if(total>0)g.Text($"{done:N0} / {total:N0} 页",x+230,y+35,18,Ice);
        var time=elapsed.Elapsed;
        g.Text($"已用时  {(int)time.TotalMinutes:00}:{time.Seconds:00}",x+w,y+35,18,Mist,anchor:1);
        window.Present();
    }
}
#endif
