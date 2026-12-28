#if NEX_BETA
using System;
using System.Numerics;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class WindFoamTests
{
    public static void Run(TestRunner t)
    {
        var sea = new SeaWaves();
        t.Equal(Vector2.Zero, sea.SurfaceWind, "静风无风致搬运");
        sea.UpdateWind(2, 2, 1);
        t.Check(Vector2.Distance(sea.SurfaceWind, Vector2.Normalize(new Vector2(1,-1))) < .0001f,
            "屏幕向右的风在地图两轴等量反向移动");
        sea.UpdateWind(.1f, 6, 1);
        t.Check(sea.SurfaceWind.X > 0 && sea.SurfaceWind.Length() < 1,
            "相反风向交接时旧浪影响逐渐减弱");
        sea.UpdateWind(12, 6, 1);
        t.Check(sea.SurfaceWind.X < 0 && sea.SurfaceWind.Y > 0,"风转过后碎沫沿新方向漂移");

        var data = new float[SeaWaves.Grid * SeaWaves.Grid];
        data[SeaWaves.Index(-1,1)] = 1;
        var advection = new OceanMesh.FoamTransport(16,.125f,new Vector2(4,-4),0);
        t.EqualFloat(.25f * MathF.Exp(-.2f),advection.Sample(data,0,0),"双线性回溯跨越网格周期");
        t.EqualFloat(advection.Sample(data,0,0),advection.Sample(data,SeaWaves.Grid,0),"跨周期碎沫连续");
        var hold = new OceanMesh.FoamTransport(16,.125f,Vector2.Zero,0);
        t.Check(hold.Sample(data,0,0)==0 && hold.Sample(data,-1,1)>0,"关闭漂移后余沫留在原处衰减");
        Array.Fill(data,float.NaN);
        for (int y=0;y<SeaWaves.Grid;y+=4)
        for (int x=0;x<SeaWaves.Grid;x+=4)
            data[SeaWaves.Index(x,y)] = 0;
        data[0]=1;
        var zoom = new OceanMesh.FoamTransport(4,0,Vector2.Zero,1);
        t.EqualFloat(.375f,zoom.Sample(data,2,1),"缩放取上一档有效顶点，忽略未更新顶点");
        t.EqualFloat(0,new OceanMesh.FoamTransport(4,10,Vector2.One,1).Sample(data,0,0),
            "离开海面较久后不恢复旧余沫");
    }
}
#endif
