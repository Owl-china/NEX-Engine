#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.Core;

public sealed partial class WakeField
{
    // 在水平面取圆，投影后的短轴由相机决定。排水厚度与泡沫沿圆周连续起伏，艇身原地转向不带动水面。
    public void Cushion(Vector2 center,float radius,float power,float phase,float froth=1)
    {
        if(_water==null || radius<=0 || power<=0)return;
        float width=MathF.Min(.38f,radius*.44f);
        float outer=radius+width+.08f, inner=radius-width-.08f;
        if(_view is {} view && !view.Contains(center,outer*1.42f))return;
        int n=_steps;
        for(int y=(int)MathF.Floor(center.Y-outer);y<=center.Y+outer;y++)
        for(int x=(int)MathF.Floor(center.X-outer);x<=center.X+outer;x++)
        {
            if(_water.KindAt(x,y)==WaterKind.None || _water.Ice?.Blocked(x,y)==true)continue;
            Patch? patch=null;
            for(int j=0;j<=n;j++)
            for(int i=0;i<=n;i++)
            {
                float px=x+i/(float)n,py=y+j/(float)n;
                float dx=px-center.X,dy=py-center.Y;
                float r2=dx*dx+dy*dy;
                if(r2>outer*outer || r2<inner*inner)continue;
                float billow=MathF.Sin(5.4f*dx+3.1f*dy+phase*2.7f);
                float fleck=MathF.Sin(8.3f*dy-6.7f*dx-phase*4.1f+billow);
                float u=(MathF.Sqrt(r2)-radius-.052f*billow-.024f*fleck)/width;
                float profile=1-u*u;
                if(profile<=0)continue;
                float wet=power*_water.WaveFactor(px,py);
                if(wet<=.01f)continue;
                float flow=wet*profile*profile;
                float lace=Math.Clamp(.62f+.27f*billow+.32f*fleck,0,1);
                patch??=GetPatch(x,y);
                ref var v=ref patch.Cells[j*Stride+i];
                v.Ripple+=.42f*flow*(1-7*u*u)*(.62f+.38f*lace);
                v.Foam=MathF.Max(v.Foam,froth*flow*profile*profile*(.12f+.88f*lace));
                v.Bubbles=MathF.Max(v.Bubbles,froth*flow*(.32f+.29f*lace));
            }
        }
    }

    // 离开裙边的浪弧沿释放时的径向扩散，保留在世界坐标中。
    public float ReleaseCushion(Vector2 edge,Vector2 normal,float radius,float power,float time,float froth=1)
    {
        if(_water==null || power<=0 || _water.Ice?.Blocked((int)edge.X,(int)edge.Y)==true)return 0;
        float wet=power*_water.WaveFactor(edge.X,edge.Y);
        if(wet<=.01f)return 0;
        _shortWaves.Add(new(edge,normal,.46f*radius,.34f*wet,time,.62f,.39f*wet*froth));
        return wet;
    }
}
#endif
