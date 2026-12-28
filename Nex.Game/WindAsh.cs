#if NEX_BETA
using System;
using Nex.Core;
using static System.MathF;
using V=System.Numerics.Vector2;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private static float AshSize(WindRemnant a) => a.Shape is {} plant ?
        Math.Clamp((plant.Width+plant.Length)*.015f,.52f,1.84f) : Math.Clamp(a.Hit.Power,.37f,1.62f)*.74f;

    private void DrawAshBed(WindRemnant a,float age,float fade)
    {
        var p=a.Hit.Point;
        if(_world.TerrainAt((int)p.X,(int)p.Y)==TerrainType.Water)return;
        int seed=a.Hit.Object;
        float z=Zoom*AshSize(a),x=a.Screen.X,y=a.Screen.Y;
        float alpha=VortexField.Ease(2.1f*age/a.Rule.AshSeconds)*fade;
        Renderer.FillGlow(x,y,z*21,z*9,.057f,.045f,.034f,.86f*alpha,14);
        int n=7+GraphicsQuality.Active.ParticleCount(13);
        for(int i=0;i<n;i++)
        {
            float angle=i*2.4f+seed;
            float r=z*(1+10*Hash01(seed,i+16));
            var (s,c)=SinCos(angle);
            float gray=.22f+.33f*Hash01(seed,i+33);
            float u=x+r*c,v=y+r*.4f*s;
            Renderer.AddCircle(u,v,z*(1+Hash01(i,seed)*2),z*.76f,gray,gray*.964f,gray*.87f,alpha*.76f,5);
        }
    }

    // 直接从消失时的世界高度扩散。空中化灰不会向脚下投放尸体、烟堆或焦痕。
    private void DrawWindAsh(WindRemnant a,V center,float t,float alpha)
    {
        if(t>=1)return;
        int seed=a.Hit.Object;
        float z=Zoom,x=center.X,y=center.Y;
        float size=AshSize(a);
        // 死亡后余烬沿切向散开再上升，不能让一团火停在单位最后所在的屏幕位置。
        if(a.Hit.Height>0)
        {
            float orbit=t*2.6f*a.Spin;
            x+=z*(a.Flow.X*t*28+Sin(orbit)*20);
            y+=z*(a.Flow.Y*t*7-43*t);
        }
        float heat=1-VortexField.Ease((t-.086f)/.36f);
        if(heat>.001f)DrawWindFire(x,y,z*size,heat*alpha,seed);
        int count=14+GraphicsQuality.Active.ParticleCount(38);
        for(int i=0;i<count;i++)
        {
            float random=Hash01(i,seed+613),phase=Hash01(seed,57+i);
            float k=(t-.43f*phase)/(.39f+.18f*random);
            if(k<=0 || k>=1)continue;
            float ash=VortexField.Ease(k*2.84f);
            float spread=(random-.5f)*(13+k*42)*size;
            float dx=spread+a.Flow.X*(24*k+11*k*k)+5*Sin(k*5+i);
            float dy=k*(29+36*Hash01(i+53,seed))*size;
            float cx=x+z*dx,cy=y-z*dy+z*k*a.Flow.Y*10;
            float fade=alpha*(1-VortexField.Ease((k-.6f)*2.5f))*VortexField.Ease(k*9);
            float gray=.08f+.64f*random;
            float r=(.49f+1.18f*phase)*z*size;
            if(i%4==0)
                Renderer.FillGlow(cx,cy,r*(4+k*9),r*(5+k*10),.104f,.096f,.083f,.52f*fade,9);
            else
                Renderer.DrawLine(cx,cy,cx+r*Sin(k*12+i),cy+r*Cos(k*13+i)*1.6f,Max(.62f,r),
                    float.Lerp(1,gray,ash),float.Lerp(.47f,gray,ash),float.Lerp(.05f,gray*.92f,ash),fade);
        }
    }
}
#endif
