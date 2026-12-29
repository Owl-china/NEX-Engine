#if NEX_BETA
using System;
using System.Buffers;
using System.Numerics;
using System.Runtime.InteropServices;
using static Nex.App.TemperateHd.Chunk;
using static System.MathF;

namespace Nex.App;

internal sealed partial class VolcanicTerrain
{
    internal const uint OpenLavaRgba=0x000955ff;
    static float Sat(float v)=>Math.Clamp(v,0,1);
    static byte Pack(float v)=>(byte)Math.Clamp((int)(v+.5f),0,255);

    // A closed solid under the individual fractured columns keeps even a very
    // narrow promontory continuous. Depth is the elevation of the nearest point
    // on an orthographic ray. The guard band is shared by all sampling scales.
    internal byte[] Bake(int left,int top,int size,int factor,byte[]? output=null)
    {
        int reach=Fx.Shore?Math.Max(LipReach,Fx.CrustWidth):0;
        int guard=Math.Max(7,reach+2);
        int side=size*factor, pad=guard*factor, stride=side+2*pad, length=stride*stride;
        int plane=side*side*4;
        var dst=output??new byte[plane];
        bool dual=dst.Length==plane*2;
        if(dual)Array.Clear(dst,plane,plane);
        var z=ArrayPool<float>.Shared.Rent(length);
        var stone=ArrayPool<Vector3>.Shared.Rent(length);
        float inv=1f/factor;
        int ox=left-guard,oy=top-guard,n=stride/factor;
        Vector4[]? shore=null;
        try
        {
            // Scan adjacent pixels in memory order. Until occlusion is known,
            // use the ash colour slot for the ground distance instead.
            Span<int> last=stride<=2048?stackalloc int[stride]:new int[stride];
            last.Fill(-rise*factor-1);
            for(int row=-rise*factor;row<stride;row++)
            {
                float v=oy+(row+.5f)*inv+rise;
                for(int col=0;col<stride;col++)
                {
                    float x=ox+(col+.5f)*inv;
                    float d=Distance(x,v);
                    if(d>=0)last[col]=row;
                    if(row<0)continue;
                    int k=row*stride+col;
                    if(d>=0)
                    {
                        z[k]=rise;
                        stone[k]=new Vector3(d,-1,0);
                    }
                    else
                    {
                        float h=rise-(row-last[col])*inv;
                        z[k]=Max(0,h);
                        if(h>0)stone[k]=new Vector3(45,36,41);
                    }
                }
            }
            Columns(ox,oy,stride,factor,z,stone);
            if(Fx.Shore)
            {
                if(!MemoryMarshal.Cast<float,int>(z.AsSpan(0,length)).ContainsAnyExcept(0))
                {
                    // Open lava has no visible shore. Preserve the original
                    // transparent RGBA background, even in a reused buffer.
                    MemoryMarshal.Cast<byte,uint>(dst.AsSpan(0,plane)).Fill(OpenLavaRgba);
                    return Finish();
                }
                shore=ArrayPool<Vector4>.Shared.Rent(n*n);
                MeasureShore(z,stride,factor,shore,reach);
            }
            int unit=factor, rowUnit=factor*stride;
            float power=Rules.Glow*.01f;
            for(int j=0;j<side;j++)
            for(int i=0;i<side;i++)
            {
                int k=(j+pad)*stride+pad+i,p=(j*side+i)*4;
                float h=z[k],u=left+(i+.5f)*inv,v=top+(j+.5f)*inv;
                if(h<=0)
                {
                    if(shore!=null)
                    {
                        var toe=ShoreAt(shore,n,i+pad,j+pad,inv);
                        CoolingShelf(dst,p,u,v,toe.Y,power);
                        continue;
                    }
                    // Soft aureole in the molten surface just outside the toe.
                    float contact=Sat(1+Distance(u,v)/22f);
                    dst[p]=255;dst[p+1]=85;dst[p+2]=9;
                    dst[p+3]=Pack(contact*contact*power*72);
                    continue;
                }
                var c=stone[k];
                float ground=c.Y<0?c.X:float.PositiveInfinity;
                if(c.Y<0)
                {
                    float edge=Sat(1-ground/41f);
                    c=ash.Sample(u,v+rise)*(1-.24f*edge*edge);
                }
                float near=Max(Max(z[k-unit],z[k+unit]),Max(z[k-rowUnit],z[k+rowUnit]));
                float far=Max(Max(z[k-4*unit],z[k+4*unit]),Max(z[k-4*rowUnit],z[k+4*rowUnit]));
                float occlusion=.24f*Sat((near-h-1.2f)*.28f)+.24f*Sat((far-h-5)*.08f);
                float cast=Sat((z[k-6*unit-3*rowUnit]-h-5)*.14f);
                c*=1-occlusion-.16f*cast;
                var rim=shore!=null && h>rise*.32f?ShoreAt(shore,n,i+pad,j+pad,inv):default;
                if(h==rise && shore!=null && Fx.AshWidth>0)
                {
                    c=WeatheredLip(c,u,v+rise,rim.X,ground);
                }
                else if(h!=rise)
                {
                    float grain=Noise3(1.65f*u,1.55f*v,17);
                    float chip=Noise3(.48f*u,.38f*v,231);
                    float dust=Noise3(u*.14f,v*.095f,718);
                    float broad=Noise3(.042f*u,.033f*v,931);
                    float wash=Fracture((u+.95f*dust+.38f*chip+.12f*grain+v*.14f)/9.2f,
                        (v+.56f*chip+.17f*grain)/22,451,out float split,out float tint);
                    float s=.94f+.14f*chip+.13f*dust+.1f*broad+.123f*wash
                        +grain*(quality.FieldDetail?.155f:.1f)-.24f*Sat(1-split*14);
                    c=c*Max(.22f,s)+new Vector3(11,3,0)*(tint+.44f*chip);
                    // Light from the melt reaches the foot, then falls off into
                    // cool occluded joints. It does not tint the traversable ash.
                    float heat=power*(1+.32f*broad+.16f*chip+.1f*grain);
                    if(geology.Enabled)
                        c=CalderaLandscape.WeatherMarks(c,u,v,h,geology.Scars,broad,dust,chip);
                    if(dual && h<62)
                    {
                        int q=p+plane;
                        dst[q]=Pack(h*255/64);
                        dst[q+1]=Pack(160*Sq(Sat(1-h/66)));
                        dst[q+2]=Pack(255*Sat(.59f+.35f*broad+.29f*chip+.15f*grain));
                        dst[q+3]=255;
                    }
                    if(shore!=null)
                    {
                        float flat=Ease(1-Max(Abs(z[k-unit]-z[k+unit])*.65f,
                            Abs(z[k-rowUnit]-z[k+rowUnit])*.48f));
                        c=TemperWall(c,u,v,h,rim.W,flat,heat,broad,chip,split);
                    }
                    else
                    {
                        float baseLight=Sat(1-h/(rise*.91f));
                        float contact=Sat(1-h/10f);
                        c+=heat*(new Vector3(103,31,7)*baseLight*baseLight
                                +new Vector3(107,54,4)*contact*contact);
                        c=Vector3.Lerp(c,new Vector3(255,122,15),Sat((4-h)*.14f*power));
                    }
                }
                if(shore!=null && h>rise*.32f && rim.Z<11)
                {
                    // Subtle reflected light on the far-facing broken rim.
                    float glint=.81f+.39f*Noise3(u*.074f,v*.107f,213)+.21f*Noise3(u*.66f,v*.57f,39);
                    float back=Sq(1-rim.Z/11)*Ease((h/rise-.32f)*2.2f);
                    c+=new Vector3(78,29,5)*(glint*back*power);
                }
                dst[p]=Pack(c.X);dst[p+1]=Pack(c.Y);dst[p+2]=Pack(c.Z);dst[p+3]=255;
            }
        }
        finally
        {
            if(shore!=null)ArrayPool<Vector4>.Shared.Return(shore);
            ArrayPool<float>.Shared.Return(z);
            ArrayPool<Vector3>.Shared.Return(stone);
        }
        return Finish();

        byte[] Finish()
        {
            BakeAlcoves(dst,left,top,size,factor);
            rocks.Paint(dst,left,top,size,factor);
            return dst;
        }
    }

    // A loose band of interlocking polygonal basalt prisms. Each piece has
    // independent bevels, a broken crown and a wider foot. Generate from the
    // world lattice so the same prism is rasterised on both sides of a seam.
    void Columns(int ox,int oy,int stride,int f,float[] depth,Vector3[] stone)
    {
        Vector3 sun=Vector3.Normalize(new Vector3(-.77f,-.22f,.86f));
        int span=stride/f;
        Span<Vector3> lower=stackalloc Vector3[9],middle=stackalloc Vector3[9],
            upper=stackalloc Vector3[9],rim=stackalloc Vector3[9];
        bool scatter=Fx.Shore && quality.VolcanicAshDetail && Fx.Scree>0;
        int tiers=scatter?5:Rules.Crags==0?3:4;
        int guard=Rules.Crags==0?80:166;
        for(int tier=0;tier<tiers;tier++)
        {
            if(tier==3 && Rules.Crags==0)continue;
            bool scree=tier==4;
            int pitch=tier switch { 0=>20,1=>14,2=>8,3=>28,_=>7 };
            float margin=scree?14:65;
            int minX=(int)Floor((ox-margin)/pitch),maxX=(int)Ceiling((ox+span+margin)/pitch);
            int minY=(int)Floor((oy-(scree?16f:40f))*2/pitch);
            int maxY=(int)Ceiling((oy+span+rise+(scree?16f:guard))*2/pitch);
            for(int b=minY;b<=maxY;b++)
            for(int a=minX;a<=maxX;a++)
            {
                uint hash=unchecked((uint)(a*73856093 ^ b*19349663 ^ (3571+tier*7919) ^ Rules.Seed*1664525));
                float R(float lo,float hi)
                {
                    hash=unchecked(hash*747796405u+2891336453u);
                    uint w=unchecked(((hash>>(int)((hash>>28)+4))^hash)*277803737u);
                    return float.Lerp(lo,hi,((w>>22)^w)/4294967296f);
                }
                float x=(a+R(.08f,.92f))*pitch,y=(b+R(.08f,.92f))*pitch*.5f;
                float d=Distance(x,y);
                if(tier switch
                {
                    0=>d is < -10 or > 13,
                    1=>d is < -25 or > -7,
                    2=>d is < -37 or > 40,
                    3=>d is < 13 or > 51,
                    _=>d>0 ? d<7 || d>Fx.AshWidth : d> -15 || d< -46 || Fx.CrustWidth==0
                })continue;
                bool debris=tier==2 || scree;
                if(tier==2 && (Abs(d)<15 || R(0,1)>.07f+.0023f*quality.CoverPercent))continue;
                if(scree)
                {
                    float bed=d>0 ? Ease((Fx.AshWidth-d)/30) : Ease((46+d)/17)*PoolClearance(x,y)*(.17f+1.53f*Clinker(x,y));
                    float patch=Sat(.61f+.63f*Noise3(x*.049f,y*.091f,945));
                    if(R(0,1)>=bed*patch*Fx.Scree*quality.CoverPercent*.01f)continue;
                }
                float baseZ=debris && d>0 ? rise : 0;
                float size=pitch*R(.51f,1.04f);
                if(scree)size=R(.94f,d>0?3.73f:6.12f);
                float h=scree ? size*R(.28f,.86f) : debris ? size*R(.43f,1.56f) :
                    tier==1 ? rise*R(.17f,.98f) : rise*R(.89f,1.21f);
                if(!debris && R(0,1)<.135f)h+=R(5,30);
                float angle=R(0,Tau),slope=R(-.38f,.38f),lean=R(-.51f,.5f)*size;
                float top=R(.36f,.87f),shoulder=R(.44f,.72f),skew=R(-.21f,.21f);
                Vector3 albedo=Vector3.Lerp(new(65,58,66),new(124,103,94),R(0,1))*R(.78f,1.1f);
                if(scree)albedo*=d>0?.89f:.62f;
                if(Rules.Crags>0 && !debris)
                {
                    // The northern rim rises in clusters. Keep the near side
                    // low enough to see the flow and the mouths on the far wall.
                    float strength=.01f*Rules.Crags;
                    float front=Sat(.36f+(Distance(x,y-13)-Distance(x,y+13))*.027f);
                    float group=Sat(.46f+.72f*Noise3(.009f*x,.016f*y,Rules.Seed+83));
                    float pillar=front*group*strength;
                    if(tier==0)h+=rise*pillar*R(.28f,.97f);
                    if(tier==1)h+=rise*pillar*R(.05f,.38f);
                    if(tier==3)
                    {
                        baseZ=rise;
                        h=rise*strength*(.13f+.86f*front)*(.33f+.67f*group)*R(.43f,1.19f);
                        size=Min(33,size*1.18f);
                        top=R(.58f,.95f);
                        lean*=.58f;
                    }
                    albedo=Vector3.Lerp(albedo,albedo*new Vector3(.56f,.61f,.69f),strength*.8f);
                }
                int n=(int)R(5,8.99f);
                for(int m=0;m<n;m++)
                {
                    float ang=angle+Tau*(m+R(-.18f,.18f))/n;
                    var (sn,cs)=SinCos(ang);
                    Vector3 q=new Vector3(cs,.5f*sn,0)*size*R(.85f,1.24f);
                    float bevel=R(.11f,.24f);
                    lower[m]=new Vector3(x,y,baseZ)+q*R(1,1.32f);
                    middle[m]=new Vector3(x+lean*shoulder,y,baseZ+h*(shoulder+R(-.15f,.1f)))+q*R(.73f,1.08f);
                    float peak=h+size*(slope*cs+skew*sn+R(-.22f,.19f));
                    upper[m]=new Vector3(x+lean,y,baseZ+Max(.6f,peak-h*bevel))+q*R(.66f,.93f);
                    rim[m]=new Vector3(x+lean,y,baseZ+Max(.8f,peak))+q*top;
                }
                Vector3 cap=new(x+lean,y,baseZ+h+size*R(-.16f,.48f));
                for(int m=0;m<n;m++)
                {
                    int t=(m+1)%n;
                    var c=albedo*R(.88f,1.1f);
                    Face(lower[m],lower[t],middle[m],c*.85f);
                    Face(middle[m],lower[t],middle[t],c*.85f);
                    Face(middle[m],middle[t],upper[m],c);
                    Face(upper[m],middle[t],upper[t],c);
                    Face(upper[m],upper[t],rim[m],c);
                    Face(rim[m],upper[t],rim[t],c);
                    Face(rim[m],rim[t],cap,c);
                }
            }
        }

        void Face(Vector3 a,Vector3 b,Vector3 c,Vector3 color)
        {
            // Compute coverage relative to the nearest whole world coordinate.
            // Avoid round-off changes when two different tile origins see one face.
            int ax=(int)Floor(a.X),ay=(int)Floor(a.Y-a.Z);
            Vector2 Project(Vector3 p)=>new((p.X-ax)*f,(p.Y-p.Z-ay)*f);
            var p=Project(a);var q=Project(b);var r=Project(c);
            var ab=q-p;var ac=r-p;
            float det=ab.X*ac.Y-ab.Y*ac.X;
            if(det<.00001f)return;
            var lo=Vector2.Min(p,Vector2.Min(q,r));var hi=Vector2.Max(p,Vector2.Max(q,r));
            int sx=(ax-ox)*f,sy=(ay-oy)*f;
            int x0=Math.Max(0,sx+(int)Floor(lo.X)),x1=Math.Min(stride,sx+(int)Ceiling(hi.X));
            int y0=Math.Max(0,sy+(int)Floor(lo.Y)),y1=Math.Min(stride,sy+(int)Ceiling(hi.Y));
            if(x0>=x1||y0>=y1)return;
            var normal=Vector3.Normalize(Vector3.Cross((b-a)*new Vector3(1,2,1),(c-a)*new Vector3(1,2,1)));
            float lighting=.51f+.64f*Max(0,Vector3.Dot(sun,normal))+.24f*normal.Z-.17f*normal.X;
            var tint=color*Max(.26f,lighting);
            for(int j=y0;j<y1;j++)
            for(int i=x0;i<x1;i++)
            {
                float dx=i-sx+.5f-p.X,dy=j-sy+.5f-p.Y;
                float s=(dx*ac.Y-dy*ac.X)/det,t=(dy*ab.X-dx*ab.Y)/det;
                if(s<-.00001f||t<-.00001f||s+t>1.00001f)continue;
                float z=a.Z+(b.Z-a.Z)*s+(c.Z-a.Z)*t;
                int k=j*stride+i;
                if(z<=depth[k])continue;
                depth[k]=z;stone[k]=tint;
            }
        }
    }
}
#endif
