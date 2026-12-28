#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;

namespace Nex.App;

// Orthographic projection of fractured solids in local cliff coordinates.
// XY are along and down the face. Z is the outcrop's projection towards the viewer.
// Only the visible surface is retained, shared by all maps and terrain LODs.
internal sealed class Outcrop
{
    const int W=1024,H=512,Scale=3;
    static readonly Lazy<Outcrop>[] Models=[new(()=>new(0)),new(()=>new(1)),new(()=>new(2))];
    internal static Outcrop For(int kind)=>Models[kind].Value;
    readonly Vector4[] surface=new Vector4[W*H];
    // Signed local relief, in the model's own coordinates. No halo across
    // the terrain silhouette: every neighbour belongs to the same model.
    readonly sbyte[] ridge=new sbyte[W*H];
    static int Index(int x,int y)=>(x&(W-1))+W*(y&(H-1));
    static float Sat(float t)=>Math.Clamp(t,0,1);
    internal Vector4 Sample(float x,float y)
    {
        x*=Scale;y*=Scale;
        int i=(int)Floor(x),j=(int)Floor(y);
        float u=x-i,v=y-j;
        return Vector4.Lerp(Vector4.Lerp(surface[Index(i,j)],surface[Index(i+1,j)],u),
            Vector4.Lerp(surface[Index(i,j+1)],surface[Index(i+1,j+1)],u),v);
    }

    internal float Ridge(float x,float y)
    {
        x*=Scale;y*=Scale;
        int i=(int)Floor(x),j=(int)Floor(y);
        float u=x-i,v=y-j;
        return float.Lerp(float.Lerp(ridge[Index(i,j)],ridge[Index(i+1,j)],u),
            float.Lerp(ridge[Index(i,j+1)],ridge[Index(i+1,j+1)],u),v)/127f;
    }

    // Rasterize the visible triangles with wrapping on both axes. Front, bevel
    // and receding side facets can overlap; the depth test resolves overhangs.
    void Triangle(Vector3 a,Vector3 b,Vector3 c,float tint)
    {
        Vector3 r=b-a,s=c-a,n=Vector3.Cross(r,s);
        if(n.Z<=.0001f)return;
        float inv=1/n.Z;
        n=Vector3.Normalize(n);
        float diffuse=Sat(-.61f*n.X-.67f*n.Y+.42f*n.Z);
        int x0=(int)Ceiling(Min(a.X,Min(b.X,c.X))),x1=(int)Floor(Max(a.X,Max(b.X,c.X)));
        int y0=(int)Ceiling(Min(a.Y,Min(b.Y,c.Y))),y1=(int)Floor(Max(a.Y,Max(b.Y,c.Y)));
        for(int y=y0;y<=y1;y++)
        for(int x=x0;x<=x1;x++)
        {
            float u=((x-a.X)*s.Y-(y-a.Y)*s.X)*inv;
            float v=((y-a.Y)*r.X-(x-a.X)*r.Y)*inv;
            if(u<-.0001f || v<-.0001f || u+v>1.0001f)continue;
            ref var sample=ref surface[Index(x,y)];
            float z=a.Z+r.Z*u+s.Z*v;
            if(z>sample.X)sample=new(z,diffuse,Sat(-n.Y),tint);
        }
    }

    Outcrop(int kind)
    {
        bool sand=kind==0,ice=kind==2;
        var rng=new Random(89273+kind*733);
        float R()=>rng.NextSingle();
        // Three staggered scales of bedrock, buttresses and small broken slabs.
        int rows=ice?2:sand?7:5;
        Span<Vector3> rim=stackalloc Vector3[8],cap=stackalloc Vector3[8];
        for(int layer=0;layer<3;layer++)
        for(int j=0;j<rows*(layer+1);j++)
        {
            float step=H/(float)(rows*(layer+1));
            float left=R()*90,limit=left+W;
            while(left<limit)
            {
                float width=(ice?59:sand?125:101)*(.51f+R())/(1+layer*.62f);
                float cx=left+width*.5f;
                left+=width*.85f;
                float cy=(j+.5f+.46f*(R()-.5f))*step;
                float rx=width*(.55f+R()*.23f);
                float ry=step*(.52f+.39f*R());
                float z=Scale*(layer==0?5+R()*8:layer==1?3+R()*8:2+R()*7);
                float lean=(R()-.5f)*(ice?.14f:.43f),dip=(R()-.5f)*(ice?.45f:sand?.16f:.38f);
                float slopeX=(R()-.5f)*.50f,slopeY=(R()-.5f)*(ice?.09f:.35f);
                float tone=R(),bevel=.52f+.30f*R();
                var center=new Vector3(cx,cy,z);
                for(int m=0;m<8;m++)
                {
                    float angle=(m+.5f)*PI/4;
                    float dx=Cos(angle),dy=Sin(angle);
                    float x=rx*CopySign(Pow(Abs(dx),.44f),dx)*(.81f+.36f*R());
                    float y=ry*CopySign(Pow(Abs(dy),.49f),dy)*(.83f+.34f*R());
                    var delta=new Vector3(x+lean*y,y+dip*x,0);
                    rim[m]=new Vector3(cx,cy,-2)+delta;
                    float f=bevel+.18f*(R()-.5f);
                    cap[m]=center+f*delta;
                    cap[m].Z=Max(2,z+f*(slopeX*x+slopeY*y)+Scale*(R()-.64f)*1.8f);
                }
                for(int m=0;m<8;m++)
                {
                    int next=(m+1)%8;
                    Triangle(center,cap[m],cap[next],tone);
                    Triangle(cap[m],rim[m],rim[next],tone);
                    Triangle(cap[m],rim[next],cap[next],tone);
                }
            }
        }
        // Directional horizon trace and short range occlusion in model space.
        var raw=(Vector4[])surface.Clone();
        for(int j=0;j<H;j++)
        for(int i=0;i<W;i++)
        {
            var p=raw[Index(i,j)];
            float shade=0,occlusion=0,profile=0;
            for(int d=2;d<=71;d+=1+d/4)
            {
                float dz=raw[Index(i-d,j-(int)(.72f*d+.5f))].X-p.X;
                shade=Max(shade,Sat((dz-.78f*d)/(2+.3f*d)));
                if(d>24)continue;
                float q=raw[Index(i+d,j)].X+raw[Index(i-d,j)].X+
                    raw[Index(i,j+d)].X+raw[Index(i,j-d)].X-4*p.X;
                occlusion+=.085f*Sat(q/(2+2*d));
                // Convex lips face the sky. Recessed joints receive less
                // bounced light. Broad flat facets stay flat.
                if(d is 2 or 4 or 8)
                    profile+=Math.Clamp(-q/(1.5f*d),-1f,1f)*(d==2?.36f:d==4?.39f:.25f);
            }
            // Snow builds up on shelf tops and rounds off the lip. A depth
            // discontinuity prevents powder from bridging separate stacks.
            float powder=p.Z;
            if(kind==1)
            {
                for(int dy=-5;dy<=7;dy+=2)
                {
                    var shelf=raw[Index(i,j+dy)];
                    float hold=Sat(1-Abs(p.X-shelf.X)/17);
                    powder=Max(powder,shelf.Z*hold*(.86f-.061f*Abs(dy)));
                }
                powder=.73f*powder+.135f*(raw[Index(i-1,j)].Z+raw[Index(i+1,j)].Z);
            }
            ridge[Index(i,j)]=(sbyte)Round(127*profile);
            surface[Index(i,j)]=new(p.X/Scale,p.Y*(1-shade)-.21f*shade-occlusion*.52f,
                powder*(1-.48f*shade),p.W);
        }
    }
}
#endif
