#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

internal sealed partial class OceanMesh
{
    // 工作者仅写当前格。所有细分档取相同的 1/4 格采样点，格子右边和下边留给邻格。
    private readonly record struct ImpactSite(float X,float Y,float Size,float Power,int U,int V);
    private readonly List<ImpactSite>?[] _impactSites=new List<ImpactSite>?[MaxProjectionTiles];
    private readonly List<ImpactSite> _shoreSpray=new();

    internal void DrawShoreSpray(SpriteRenderer renderer,SeaWaves sea)
    {
        if(_shoreSpray.Count==0)return;
        int count=GraphicsQuality.Active.WeatherCount(8);
        var wind=sea.SurfaceWind;
        renderer.BeginCircleBatch();
        foreach(var site in _shoreSpray)
        {
            float power=MathF.Min(1.45f,site.Power);
            float spread=site.Size;
            float opacity=Math.Clamp((power-.035f)*1.36f,0,.92f);
            // 起跳点只与世界坐标和时间有关，切换视角不重置。水滴以抛物线落回浪面。
            uint seed=unchecked((uint)site.U*73856093u ^ (uint)site.V*19349663u);
            for(int k=0;k<count;k++)
            {
                seed=unchecked(seed*1664525u+1013904223u);
                float a=(seed&255)/255f, b=((seed>>8)&255)/255f;
                float age=sea.Time*(2.55f+.87f*b)+(seed>>16)/65536f;
                age-=MathF.Floor(age);
                float t=age*(.37f+.13f*b);
                float vx=(a-.5f)*1.52f+(wind.X-wind.Y)*t*.66f;
                float vy=(b-.5f)*.53f+(wind.X+wind.Y)*t*.33f;
                float x=site.X+spread*(vx*t+.19f*(b-.5f));
                float peak=(.075f+.265f*power)*(.46f+.62f*b);
                float y=site.Y+spread*(vy*t-4*peak*age*(1-age));
                float alpha=opacity*(1-age*age)*(.47f+.53f*a);
                float radius=MathF.Max(.58f,spread*(.022f+.016f*b));
                if(age<.58f)
                    renderer.FillGlow(x,y,radius*4.2f,radius*3.1f,.78f,.92f,.97f,alpha*(.58f-age),8);
                renderer.AddLine(x,y,x-spread*vx*.019f,y+spread*peak*(1-2*age)*.22f,
                    radius,.86f,.94f,.98f,alpha);
            }
        }
        renderer.EndCircleBatch();
    }
}
#endif
