#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;

namespace Nex.App;

internal sealed partial class OceanMesh
{
    private const int CliffWidth=1024,CliffHeight=128;
    private readonly Vector4[] _wallLayer=new Vector4[MaxPoints];
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(int X,int Y),Vector2[]> _wallCache=new();
    private WaterDepthMap? _cachedSea;

    // 按四分之一格缓存断层距离与朝向，格子共边采样相同，缩放不改变裂缝走向。
    private static Vector2[] WallPatch(WaterDepthMap sea,int x,int y)
    {
        var samples=new Vector2[25];
        // 海沟靠浅海收尾时，按最近的有效沟格渐隐。相邻批次在共边取到相同的距离。
        Span<Vector2> cells=stackalloc Vector2[9];
        int count=0,limit=cells.Length;
        for(int j=y-1;j<=y+1;j++)
        for(int i=x-1;i<=x+1;i++)
            if(sea.KindAt(i,j)!=WaterKind.Coastal || sea[i,j].Pond)
                cells[--limit]=new(i+.5f,j+.5f);
            else if(sea[i,j].Bed==Seabed.Trench)
                cells[count++]=new(i+.5f,j+.5f);
        for(int j=0;j<=4;j++)
        for(int i=0;i<=4;i++)
        {
            float a=x+i*.25f,b=y+j*.25f;
            float gap=1.5f;
            for(int n=0;n<count;n++)
                gap=MathF.Min(gap,MathF.Max(MathF.Abs(a-cells[n].X),MathF.Abs(b-cells[n].Y)));
            float blend=Smooth((gap-.64f)/.86f);
            // 遇到浅水或陆架外缘时，沟壁在本格内收尾，包括凹角的单个共享顶点。
            for(int n=limit;n<cells.Length;n++)
                blend=MathF.Max(blend,Smooth((1-MathF.Max(MathF.Abs(a-cells[n].X),MathF.Abs(b-cells[n].Y)))*2));
            float d=float.Lerp(MathF.Min(1.65f,sea.TrenchDistanceAt(a,b)),1.65f,blend);
            float facing=d>=1.6f?0:Math.Clamp((sea.TrenchDistanceAt(a-.25f,b-.25f)
                -sea.TrenchDistanceAt(a+.25f,b+.25f))*4.8f,-1,1);
            samples[5*j+i]=new(d,facing);
        }
        return samples;
    }

    // 横向沿岩壁延伸，纵向从暗部爬升至陆架。先生成起伏，再按局部坡度照亮断层。
    private static byte[] BuildCliff(byte[]? shelf,float amount)
    {
        const int w=CliffWidth,h=CliffHeight;
        var random=new Random(72641);
        var noise=new float[w*h];
        var relief=new float[w*h];
        var pixels=new byte[w*h*4];
        for(int i=0;i<noise.Length;i++)noise[i]=2*random.NextSingle()-1;
        static int At(int x,int y)=>(y&(h-1))*w+(x&(w-1));
        float Rock(float x,float y,int dx,int dy)
        {
            int a=(int)MathF.Floor(x)&-dx,b=(int)MathF.Floor(y)&-dy;
            float u=Smooth((x-a)/dx),v=Smooth((y-b)/dy);
            return float.Lerp(float.Lerp(noise[At(a,b)],noise[At(a+dx,b)],u),
                float.Lerp(noise[At(a,b+dy)],noise[At(a+dx,b+dy)],u),v);
        }
        for(int y=0;y<h;y++)
        for(int x=0;x<w;x++)
        {
            // 被水下滑坡切开的岩脊。裂隙顺着坡面下行，各层破碎程度不同。
            float u=x+.17f*y+7*Rock(x,y,32,64)+2*Rock(x,y,8,16);
            float v=y+11*Rock(x+47,y,64,64)+5*Rock(x,y,16,32)+2*Rock(x,y,4,8);
            float ridge=Rock(u,v,32,64);
            float cracks=MathF.Abs(Rock(u+71,v,16,32));
            float blocks=Rock(u,v,8,16)+.65f*Rock(u+19,v,4,8);
            float debris=Rock(x,y,2,2)+.46f*noise[At(x,y)];
            float ledges=14*Smooth((v-78)/6)+9*Smooth((v-60)/4)+5*Smooth((v-42)/5);
            relief[At(x,y)]=ledges+10*ridge+6*cracks+3.8f*blocks+1.35f*debris;
        }
        for(int y=0;y<h;y++)
        for(int x=0;x<w;x++)
        {
            int p=At(x,y);
            float dx=(relief[At(x+1,y)]-relief[At(x-1,y)])*.5f;
            float dy=(relief[At(x,y+1)]-relief[At(x,y-1)])*.5f;
            float face=(.7f*dx+.85f*dy+.5f)/MathF.Sqrt(1+dx*dx+dy*dy);
            float slope=relief[p]-relief[At(x+2,y+6)];
            float occlusion=.38f+.62f*Smooth((slope+10)*.095f);
            float sun=Saturate(.38f+.62f*face)*occlusion;
            float strata=Smooth((relief[p]+y-39)*.0135f);
            float light=(.22f+.85f*sun)*(.29f+.71f*strata);
            if(shelf!=null)
            {
                int k=4*(x+((3*y+47)&(SeabedArt.Height-1))*SeabedArt.Width);
                float facet=Smooth((shelf[k+1]-39)*.015f);
                float ledge=(.23f+.69f*facet)*(.21f+.79f*strata);
                light=float.Lerp(light,ledge,.68f*amount);
            }
            pixels[4*p]=(byte)Channel(3+46*light);
            pixels[4*p+1]=(byte)Channel(11+95*light);
            pixels[4*p+2]=(byte)Channel(26+112*light);
            pixels[4*p+3]=255;
        }
        return pixels;
    }

    private void ShadeTrench(Vector2[] cliff,int vertex,int x,int y,float u,float v,float depth,
        float grain,float wave,float ripple,float cap,float storm,ref uint color)
    {
        int i=Math.Min((int)(u*4),3),j=Math.Min((int)(v*4),3),k=5*j+i;
        float a=u*4-i,bv=v*4-j;
        var sample=Vector2.Lerp(Vector2.Lerp(cliff[k],cliff[k+1],a),
            Vector2.Lerp(cliff[k+5],cliff[k+6],a),bv);
        float facing=sample.Y,distance=sample.X;
        // 靠岸的一端随水深回升，在浅海前收口。
        float end=Saturate((12.5f-depth)/3f);
        float t=MathF.Sqrt(distance*distance+end*end)+Math.Clamp(.20f*grain,-.18f,.18f);
        // 远壁露出更多岩层，近壁遮住一部分沟腔。暗部保留掠过水面的反光与舰艇航迹。
        float wall=t+.11f*facing;
        float influence=Smooth((depth-8.8f)*.53f)*(1-Saturate(cap));
        float dark=Smooth((1.14f-wall)*1.26f)*influence;
        float r=color&255,g=(color>>8)&255,b=color>>16;
        float shine=MathF.Max(0,g-44)*.58f;
        color=Pack(float.Lerp(r, .09f*r+shine,dark),
            float.Lerp(g, .16f*g+shine,dark),float.Lerp(b, .26f*b+shine,dark));

        float weight=Smooth((wall-.29f)*2.3f)*Smooth((1.4f-t)*2.1f);
        float alpha=weight*influence*(.67f-.33f*storm);
        float light=183+54*facing+.85f*(g-41)+23*grain;
        float along=((x-y)+.14f*(x+y))/Steps;
        _wallLayer[vertex]=new((along+.055f*ripple+.033f*grain)/17f,
            Math.Clamp(.63f*wall+.017f*wave,.08f,.94f),alpha,light);
    }
}
#endif
