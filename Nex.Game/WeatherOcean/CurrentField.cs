#if NEX_BETA
using System;
using System.Numerics;
using System.Threading.Tasks;
using static System.MathF;

namespace Nex.App;

public static class CurrentField
{
    public const int BlackEye=4;
    public readonly record struct Surface(Vector2 Local,float Drop,Vector2 Shear);
    // 固定在海面世界坐标。中心随潮流小幅游移，核区有限深，外圈水位平滑回到原来的波面。
    public static Surface Sample(float x,float y,float t,int style,float grain,float wave)
    {
        // 黑涡眼沿用 B 的水位、潮流和位置，光线衰减在像素着色器中处理。
        if(style==BlackEye)style=2;
        if(x*x+y*y>=400)return new(new(x,y),0,Vector2.Zero);
        float wobble=style==3?.86f:style==1?.62f:.25f;
        x-=wobble*(Sin(.57f*t)+.36f*Cos(.91f*t));
        y-=wobble*(Cos(.62f*t)+.45f*Sin(.8f*t));
        if(style==1){x+=y*.26f;y*=1.17f;}
        if(style==3){x+=.42f*Sin(.57f*y+t*.37f);y-=.24f*x;}
        var p=new Vector2(x,y);
        float d=p.Length(),fade=Math.Clamp((17.5f-d)*.24f,0,1);
        fade*=fade*(3-2*fade);
        float core=style==1?3.45f:style==2?1.87f:2.61f;
        float height=style==1?.51f:style==2?1.74f:.78f;
        float factor=1/(1+d*d/(core*core));
        float drop=height*factor*(1+.075f*Sin(t*1.47f))+.055f*factor*grain;
        var vel=new Vector2(-y-.17f*x,x-.17f*y)*factor;
        if(style==3)
        {
            var delta=p-new Vector2(7.7f+1.12f*Sin(t*.59f),-2.7f+1.38f*Cos(t*.78f));
            var q=p-new Vector2(-7.6f+.76f*Cos(t*.74f),4.6f+.95f*Sin(t*.93f));
            float w=(.76f+.22f*Sin(t*1.21f))/(1+.52f*delta.LengthSquared()),v=(.49f+.41f*Cos(t*1.13f))/(1+1.22f*q.LengthSquared());
            drop+=.37f*w+.175f*v;
            vel+=new Vector2(delta.Y,-delta.X)*w+new Vector2(q.Y,-q.X)*v;
        }
        return new(p+new Vector2(grain,wave)*.056f,drop*fade,vel*(.18f*fade*Sin(1.45f*t+.7f*d)));
    }
    public static uint Pack(float seconds,int style)=>
        ((uint)(seconds*128f)&65535u) | (((uint)style&3u)<<16) | (((uint)(seconds*128f)>>16 & 63u)<<18);

    // 独立的可平铺噪声通道，着色器对短波、碎沫与混水区分别取样。
    internal static Nex.Engine.Texture Texture()
    {
        const int n=1024;
        var raw=new byte[n*n*4];
        var rng=new Random(13295);
        var grid=new float[n*n];
        for(int k=0;k<grid.Length;k++)grid[k]=rng.NextSingle()-.5f;
        float Noise(int x,int y,int cell,int offset)
        {
            int i=x/cell,j=y/cell,m=n/cell-1;
            int a=i+m*offset,b=j+offset*17;
            float dx=x/(float)cell-i,dy=y/(float)cell-j;
            dx*=dx*(3-2*dx);dy*=dy*(3-2*dy);
            int l=a&m,r=(a+1)&m,t=(b&m)*n,h=((b+1)&m)*n;
            return float.Lerp(float.Lerp(grid[t+l],grid[t+r],dx),float.Lerp(grid[h+l],grid[h+r],dx),dy);
        }
        Parallel.For(0,n,y=>{
            for(int x=0;x<n;x++)
            {
                int p=4*(x+y*n);
                for(int c=0;c<4;c++)
                {
                    float v=0,w=.75f;
                    for(int step=64>>c;step>=1;step>>=1)
                    {
                        v+=w*Noise(x,y,step,23*c+step);
                        w*=.62f;
                    }
                    raw[p+c]=(byte)Math.Clamp((.5f+v)*255,0,255);
                }
            }
        });
        return Nex.Engine.Texture.FromTiledPixels(n,n,raw);
    }
}
#endif


