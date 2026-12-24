#if NEX_BETA
using System;
using System.Numerics;
using Nex.Engine;
using static System.MathF;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private Texture? _sprayCloud,_ventCloud,_bead;
    private float[]? _salt;
    private static float[] MakeSalt()
    {
        var r=new Random(23640);
        var a=new float[4096];
        for(int i=0;i<a.Length;i++)a[i]=r.NextSingle();
        return a;
    }
    private float Sample(int i)=>(_salt??=MakeSalt())[i&4095];
    private static float Loop(float f)=>f-Floor(f);
    private static float Limit(float f)=>Math.Clamp(f,0,1);
    private static float Ease(float f){float a=Limit(f);return a*a*(3-2*a);}
    private Vector2 DivePixel(float x,float y)
    {
        var p=_oceanSite.At(_part.X+_part.Scale*x,_part.Y+_part.Scale*y);
        var q=TileToScreen(p.X,p.Y);
        return new(q.X+30*Zoom,q.Y);
    }
    private Texture CloudSprite(int type)
    {
        int n=type==2?64:320;
        var pixels=new byte[n*n*4];
        var noise=_subterrain;
        for(int j=0;j<n;j++)
        for(int i=0;i<n;i++)
        {
            float x=2f*i/n-1,y=2f*j/n-1,d=Sqrt(x*x+y*y);
            float f=noise.Wisp(x,y);
            int p=(j*n+i)*4;
            Vector3 rgb;
            float alpha;
            if(type==2)
            {
                float glint=Ease(1-2.2f*Sqrt((x+.26f)*(x+.26f)+(y+.44f)*(y+.44f)));
                rgb=Vector3.Lerp(new(61,111,130),new(216,241,238),Limit(.39f-.34f*y+.7f*glint));
                alpha=Limit(glint+Ease((d-.47f)*3)*Ease((.97f-d)*6)*.86f+.12f*Ease((.78f-d)*4));
            }
            else
            {
                rgb=type==0?new Vector3(144,172,186)+new Vector3(15*f):new Vector3(8,20,29)+new Vector3(6*f);
                alpha=Limit((1-d)*(.85f+.46f*f)*Ease((.99f-d)*3+.17f*f));
            }
            pixels[p]=(byte)Math.Clamp(rgb.X,0,255);
            pixels[p+1]=(byte)Math.Clamp(rgb.Y,0,255);
            pixels[p+2]=(byte)Math.Clamp(rgb.Z,0,255);
            pixels[p+3]=(byte)(255*alpha);
        }
        return Texture.FromTiledPixels(n,n,pixels);
    }
    private void Bubbles(float t,float x,float y,int count,float column)
    {
        count = GraphicsQuality.Active.ParticleCount(count);
        for(int i=0;i<count;i++)
        {
            float age=Loop(Sample(i+24)+t*(.18f+.17f*Sample(i+125)));
            float phase=i*3.7f+age*8.5f;
            float dx=(.19f+age*.62f)*Sin(phase)+.26f*Sin(phase*2.4f)+.5f*age;
            var pt=DivePixel(x+dx,y-age*column+.44f*Cos(phase));
            float size=LifeZoom*(1.42f+3.4f*Sample(i+3))*(.7f+.8f*age);
            if(age<.9f)
                Renderer.Draw(_bead!,pt.X-size*.5f,pt.Y-size*.5f,size,size,Sin(age*PI)*.89f);
            else
            {
                float f=(age-.9f)*10;
                float r=size*(.5f+1.48f*f);
                Renderer.Draw(_bead!,pt.X-r,pt.Y-r*.48f,2*r,.96f*r,.36f*(1-f));
            }
        }
    }

}
#endif


