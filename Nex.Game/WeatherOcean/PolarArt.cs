#if NEX_BETA
using System;
using System.Numerics;
using System.Threading.Tasks;

namespace Nex.App;

// 由冰体的三维距离场沿等距视角投影，保留垂直断面、风蚀纹路和投影遮挡。
internal sealed class PolarArt
{
    private readonly float[] noise=new float[256*256];
    public PolarArt()
    {
        var rng=new Random(170241);
        for(int i=0;i<noise.Length;i++)noise[i]=rng.NextSingle()*2-1;
    }
    private static float Clamp(float x)=>Math.Clamp(x,0,1);
    private static float S(float x) {x=Clamp(x);return x*x*(3-2*x);}
    private float N(float x,float y,int wrap=256)
    {
        int i=(int)MathF.Floor(x),j=(int)MathF.Floor(y);
        int m=wrap-1;
        float a=S(x-i),b=S(y-j);
        int l=i&m,r=(i+1)&m,t=(j&m)*256,d=((j+1)&m)*256;
        return float.Lerp(float.Lerp(noise[t+l],noise[t+r],a),float.Lerp(noise[d+l],noise[d+r],a),b);
    }
    private static void Put(byte[] image,int p,Vector3 c,float opacity=1)
    {
        image[p*4]=(byte)Math.Clamp(c.X,0,255);
        image[p*4+1]=(byte)Math.Clamp(c.Y,0,255);
        image[p*4+2]=(byte)Math.Clamp(c.Z,0,255);
        image[p*4+3]=(byte)(255*Clamp(opacity));
    }
    public readonly record struct Raster(byte[] Pixels,int Width,int Height,int R,int Line);
    // X 沿屏幕向右，Y 沿海面向观察者，Z 为高度。等距投影的仰角为 30 度。
    private float Volume(float x,float y,float z)
    {
        int l=(int)MathF.Floor(z);
        x+=l*37; y+=l*17;
        return float.Lerp(N(x,y),N(x+37,y+17),S(z-l));
    }
    private static float Facets(float x,float y)
    {
        float p=MathF.Abs(x),q=MathF.Abs(y);
        return MathF.Max(MathF.Max(p,q),MathF.Max(.83f*p+.45f*q,.46f*p+.84f*q));
    }
    private float Distance(Vector3 p,int id)
    {
        float x=p.X,y=p.Y,z=p.Z,s=13+id*41;
        float drift=Volume(x*3+s,y*3,z*3);
        float mid=Volume(x*8+s,y*8,z*6+2);
        float grit=Volume(x*26,y*26+s,z*19);
        float fault=Volume(x*63+s,y*63,z*41);
        float erosion=.062f*drift+.029f*mid+.010f*grit+.0035f*fault;
        float a=x+z*(id==2?-.21f:.12f),b=y+.11f*z;
        float side=Facets(a+.18f*b,1.24f*b-.22f*a)-.96f;
        float tide=z+.017f*mid+.008f*grit;
        float ribs=MathF.Abs(Volume(x*23+z*6,y*23+s,z*4))+.48f*MathF.Abs(Volume(x*51+z*13,y*51,z*12));
        float weather=.032f*(ribs-.44f)+.009f*MathF.Abs(fault)+.072f*drift;
        side+=erosion*.65f+weather+.039f*S(1-MathF.Abs(tide-.053f)*14)+.17f*z;
        float u=a+.43f*b+erosion*.64f;
        float v=b-.29f*a+.55f*erosion;
        float h=id switch{
            0=>.474f-.254f*u-.097f*v-.125f*MathF.Abs(u+.42f),
            1=>.255f+.090f*u-.084f*v,
            _=>.39f+.284f*u-.17f*v
        };
        float field=N(3*u+s,4*v);
        float top=z-h+.26f*erosion+.047f*field+.016f*MathF.Abs(mid)+.007f*MathF.Abs(grit);
        float rear=id switch{
            0=>MathF.Max(u-.31f-.29f*v,v-.68f+.29f*u),
            1=>MathF.Max(-u-.66f,v-.31f+.57f*u),
            _=>MathF.Max(-u-.11f,v-.46f+.21f*u)
        };
        float ridge=.12f*N(u*5+s,v*3)+.058f*mid+.03f*grit;
        float cap=MathF.Max(top,rear+weather+.23f*z+ridge);
        float bench=MathF.Max(z-h*.56f+.14f*v-.14f*u+.77f*erosion+.073f*field,
            MathF.Max(v+.46f*u-.72f,u-.78f)+weather+erosion+.15f*z);
        float toe=MathF.Max(z-.18f+.16f*u+.09f*v+.08f*mid+.027f*grit,
            MathF.Abs(u+.54f)-.20f+erosion);
        float d=MathF.Max(side,MathF.Min(cap,MathF.Min(bench,toe)));
        float axis=u+.18f*v+.05f*mid+.012f*grit+.005f*fault+.037f*field;
        float split=MathF.Abs(axis+.29f+.29f*z+.16f*v)-.009f+.018f*grit;
        float notch=MathF.Max(split-.072f*(z-.54f),.46f-z-.38f*v+.104f*drift);
        float cleft=MathF.Max(MathF.Abs(v-.21f+.19f*u+.86f*erosion)-.012f,.55f-z-.32f*x);
        float cracks=MathF.Abs(N(13*u-2*v+2*z+mid*.28f+s,2*v+grit*.1f));
        float slots=MathF.Max(.39f+.20f*drift+.17f*field-z,cracks*.065f-.003f-.003f*mid);
        return MathF.Max(d,-MathF.Min(slots,MathF.Min(notch,cleft)));
    }

    private static readonly Vector3 Light=Vector3.Normalize(new Vector3(-.81f,.24f,.87f));
    private static readonly Vector3 Eye=new(0,.8660254f,.5f);
    private Vector3 Normal(Vector3 p,int id,float e)
    {
        var a=new Vector3(e,-e,-e);var b=new Vector3(-e,-e,e);
        var c=new Vector3(-e,e,-e);var d=new Vector3(e,e,e);
        return Vector3.Normalize(a*Distance(p+a,id)+b*Distance(p+b,id)+c*Distance(p+c,id)+d*Distance(p+d,id)+Vector3.UnitZ*1e-9f);
    }
    private float Shadow(Vector3 p,int id,float start)
    {
        float value=1;
        for(float t=start;t<1.3f && p.Z+t*Light.Z<.93f;)
        {
            float d=Distance(p+Light*t,id);
            value=MathF.Min(value,7*d/t);
            if(value<.01f)return 0;
            t+=MathF.Max(t*.18f,d*.79f);
        }
        return S(value);
    }
    private Vector3 Surface(Vector3 p,int id,float grain)
    {
        Vector3 n=Vector3.Normalize(Normal(p,id,.0032f)+Normal(p,id,.009f)*.58f);
        float light=Clamp(Vector3.Dot(n,Light));
        float direct=light>0?Shadow(p+n*.004f,id,.012f)*light:0;
        float ao=0;
        for(float t=.022f;t<.51f;t*=2.8f)
            ao+=Clamp(1-Distance(p+(n*.72f+Vector3.UnitZ*.28f)*t,id)/t);
        float occ=1-.132f*ao;
        float u=p.X+id*17,v=p.Y,z=p.Z;
        float q=Volume(u*12,v*12,z*13),f=Volume(u*41,v*41,z*28);
        float layer=z+.17f*u+.084f*v+.012f*q+.003f*f;
        float bands=11*N(layer*42,u*3)+7*N(layer*163,v*3)+4*N(layer*270,u*5);
        float sun=PolarIce.Sun(direct,occ);
        var c=PolarIce.Surface(n.Z,sun,occ,layer,bands,q,f,grain);
        float wet=S((z+.018f*q+.009f*f)*8.4f);
        return Vector3.Lerp(new Vector3(26,56,77)+new Vector3(23*sun+7*q+3*grain),c,.31f+.69f*wet);
    }
    private Raster Berg(int id)
    {
        int r=id==0?440:300,w=4*r,h=5*r/2,line=3*r/2;
        var pixels=new byte[w*h*4];
        Parallel.For(0,h,j=>{
            for(int i=r/2;i<w-r/2;i++)
            {
                float x=(i-w*.5f)/r,y=2f*(j-line)/r;
                float grain=noise[(i&255)+256*(j&255)];
                var water=new Vector3(x,y,0);
                if(y>1.53f || y< -2.92f)continue;
                if(y> -1.55f)
                {
                    float swell=N(26*x,127*y)+.57f*N(59*x,244*y)+.33f*grain;
                    float d=Distance(water,id)+.014f*swell;
                    float e=Facets(x+.11f*y,y*1.28f-.25f*x)-.95f+.072f*N(x*6,y*6)+.019f*swell;
                    float keel=S((.32f-e-.145f*x)*2.7f)*(.87f+.125f*swell);
                    float shadow=(1-Shadow(water,id,.012f))*S((1.50f-MathF.Abs(x))*4);
                    float foam=N(x*9+id,y*12)+.45f*N(x*27,y*24);
                    float rim=S((.073f-MathF.Abs(d+.016f*swell))*17)*S(.17f+1.26f*swell+.80f*foam);
                    float flake=Plates(x*41+13+.23f*swell,y*39+12+.15f*swell,64,out float dust,out float melt,out _);
                    float brash=S((flake-.28f-.13f*melt)*7)*S((.076f+.094f*foam+.065f*dust-d)*27)*S(d*29)*S(.46f+foam+.19f*swell);
                    rim=MathF.Max(rim,brash);
                    var c=Vector3.Lerp(new(14,29,49),new(72,119,144),keel);
                    c=Vector3.Lerp(c,new(5,17,32),.74f*shadow);
                    c=Vector3.Lerp(c,new Vector3(146,165,180)+new Vector3(10*swell+13*dust),rim*.87f);
                    Put(pixels,j*w+i,c,MathF.Max(.43f*keel,MathF.Max(.6f*shadow,.93f*rim))*S((1.53f-MathF.Abs(y))*5));
                }
                if(MathF.Abs(x)>1.2f || y>1.02f)continue;
                float t=MathF.Min(2.12f,(1.16f-y)/Eye.Y);
                float end=MathF.Max(0,(-1.1f-y)/Eye.Y);
                while(t>=end)
                {
                    Vector3 p=water+t*Eye;
                    float d=Distance(p,id);
                    if(d<.00065f)
                    {
                        float z=p.Z+.006f*N(x*41,y*94)+.003f*grain;
                        if(z>0)Put(pixels,j*w+i,Surface(p,id,grain));
                        break;
                    }
                    t-=MathF.Max(.0009f,.40f*d);
                }
            }
        });
        return new(pixels,w,h,r,line);
    }
    // 同一冰排内，各块冰板有各自的积雪深度、破碎程度和透光率。
    private float Plates(float x,float y,int repeat,out float cover,out float broken,out float facing)
    {
        int a=(int)MathF.Floor(x),b=(int)MathF.Floor(y);
        float d1=20,d2=20,dx1=0,dy1=0;
        cover=broken=facing=0;
        for(int i=a-1;i<=a+1;i++)
        for(int j=b-1;j<=b+1;j++)
        {
            int p=(i&(repeat-1))+256*(j&(repeat-1));
            float dx=x-i-.5f-.45f*noise[p],dy=y-j-.5f-.45f*noise[p+135];
            float d=dx*dx+dy*dy;
            if(d<d1)
            {
                d2=d1;d1=d;dx1=dx;dy1=dy;
                cover=noise[p+591];broken=noise[p+1287];
            }
            else if(d<d2)d2=d;
        }
        facing=dx1*.78f+dy1;
        return MathF.Sqrt(d2)-MathF.Sqrt(d1);
    }
    public byte[] Shelf(ReadOnlySpan<Raster> floes,float strength)
    {
        const int w=1024,h=512;
        var rgba=new byte[w*h*4];
        bool addPans=strength>0 && !floes.IsEmpty;
        Parallel.For(0,h,y=>
        {
            for(int x=0;x<w;x++)
            {
                float u=(float)x/w,v=(float)y/h;
                float wind=N(u*4,v*4,4),drift=N(u*16+3,v*16,16);
                float salt=N(u*64,v*64,64)+.5f*N(u*128,v*128,128);
                float grain=noise[(x&255)+256*(y&255)];
                float a=u+.009f*drift+.0023f*salt+.00075f*grain,b=v+.013f*wind+.0028f*salt;
                float k=Plates(8*a,8*b,8,out float dust,out float torn,out float face);
                float q=Plates(32*a,32*b,32,out float powder,out float chip,out _);
                float bare=S(.45f+.41f*wind+.26f*drift+.12f*salt+.14f*torn);
                float fault=MathF.Abs(N(8*a,8*b,8)+.10f*drift+.026f*salt);
                float cracks=S((.021f+.017f*torn+.013f*salt-fault)*32)*S(.36f+drift);
                float edge=S((.06f+.046f*torn-k)*25)*S(.25f+salt*.47f+.42f*wind);
                float rubble=S((.106f-q)*14);
                float slush=S(.21f+.51f*drift+.26f*salt-.21f*powder);
                var c=Vector3.Lerp(new(83,105,128),new(167,180,199),1-bare);
                c+=new Vector3(10*salt+13*grain+6*dust+9*powder-16*rubble*slush+edge*(11-28*face));
                float opacity=.91f-.31f*bare-.19f*cracks-slush*(.26f+.25f*rubble+.17f*chip);
                // 冰板下留出蓝色水道，避免与浮冰阴影叠成一层灰白的厚壳。
                if(addPans)opacity*=1-.43f*Clamp(strength)*S(.64f+.46f*drift+.30f*bare);
                Put(rgba,y*w+x,Vector3.Lerp(c,new Vector3(27,49,72),Clamp(cracks)),opacity);
            }
        });
        // 直接复用本局已生成的浮冰及其蓝灰断面。只在载入时合成进同一张环绕贴图。
        if(addPans)
        {
            var random=new Random(73523);
            float R()=>random.NextSingle();
            void Stamp(Raster shape,int cx,int cy,int radius,float density)
            {
                int extent=radius*3/2;
                float scale=(float)shape.R/radius;
                for(int j=-radius;j<radius;j++)
                {
                    int row=(int)((j+radius)*scale)*shape.Width;
                    int dest=(cy+j)&(h-1);
                    for(int i=-extent;i<extent;i++)
                    {
                        int s=(row+(int)((i+2*radius)*scale))*4;
                        int a=shape.Pixels[s+3];
                        if(a==0)continue;
                        int d=(dest*w+((cx+i)&(w-1)))*4;
                        float weight=a*(1f/255)*density;
                        float keep=(1-weight)*rgba[d+3];
                        float alpha=255*weight+keep;
                        float mix=255*weight/alpha;
                        for(int k=0;k<3;k++)
                            rgba[d+k]=(byte)float.Lerp(rgba[d+k],shape.Pixels[s+k],mix);
                        rgba[d+3]=(byte)MathF.Min(255,alpha);
                    }
                }
            }
            for(int j=0;j<8;j++)
            for(int i=0;i<8;i++)
            {
                int cx=i*128+(int)(101*R()),cy=j*64+(int)(50*R());
                int r=54+(int)(94*R());
                if(R()<.24f)r/=2;
                float opacity=Clamp(strength*(.89f+.14f*R()));
                Stamp(floes[random.Next(floes.Length)],cx,cy,r,opacity);
                for(int t=0;t<3;t++)
                    Stamp(floes[random.Next(floes.Length)],cx+(int)(222*R())-111,
                        cy+(int)(116*R())-58,12+(int)(37*R()),opacity);
            }
        }
        return rgba;
    }
    // 风向决定冰排的长轴。扭曲的冰缘沿裂口分离，浮冰之间留出水道。
    public Raster Build(int variant,bool berg)
    {
        if(berg)return Berg(variant);
        const int r=116,w=4*r,h=r*2;
        var rgba=new byte[w*h*4];
        float seed=variant*5.27f+6;
        float angle=.86f*MathF.Sin(seed*4);
        float cs=MathF.Cos(angle),sn=MathF.Sin(angle);
        float aspect=.99f+.24f*(variant%6);
        float mass=.60f+.24f*MathF.Cos(seed*3);
        for(int j=0;j<h;j++)
        for(int i=r/2;i<w-r/2;i++)
        {
            float x=(i-2*r)/(float)r,y=(j-r)*2f/r;
            float grain=noise[(i&255)+256*(j&255)];
            float k=N(x*3+seed,y*3),m=N(x*8,y*8+seed);
            float n=N(x*27+seed,y*27),salt=N(x*61,y*61+seed);
            float a=x+.042f*k+.018f*m+.007f*n+.005f*salt;
            float b=y+.052f*N(x*4,y*4+seed)+.019f*m+.009f*n+.004f*grain;
            float u=a*cs+b*sn,v=(b*cs-a*sn)*aspect;
            float edge=Facets(u,v+.31f*u)+.25f*k+.107f*m+.043f*n+.018f*salt;
            if(variant%3==0)edge=MathF.Max(edge,.43f+.82f*u-.62f*v+.08f*m);
            if(variant%4==2)edge=MathF.Max(edge,.47f-.76f*u-.49f*v+.12f*k);
            if(edge>1.45f)continue;
            float shear=u+.28f*v+.45f*MathF.Cos(seed)+.016f*n;
            float axial=v-.095f*u+.11f*m+.021f*n+.31f*MathF.Sin(seed*13);
            float cut=MathF.Abs(shear)-(.014f+.048f*S(v+.34f));
            if(variant%3==1 || variant%5==3)cut=1;
            if(variant%4>=2)cut=MathF.Min(cut,MathF.Abs(axial)-(.009f+.049f*S(.26f-u)+.015f*n));
            float rim=.88f-edge;
            float thick=S(mass+.15f*m+.13f*k+.11f*MathF.Sign(shear)-.12f*MathF.Sign(axial));
            float width=MathF.Min(cut,rim);
            float ice=S(width*49);
            float front=S(.45f+v+MathF.Sign(-axial)*.26f-.29f*n);
            float wall=S((.092f*front*aspect-width)*36);
            float q=Plates(9*a+seed,13*b,64,out float chip,out float crumble,out float face);
            float delta=width+.22f*chip+.063f*m+.074f*n+.044f*salt;
            float shards=S((q-.21f-.12f*crumble)*10)*S((delta+.055f)*19);
            float slush=S((width+.17f+.19f*m+.043f*grain)*5)*S(.43f+n+.71f*salt+.24f*grain);
            float ridge=S((.062f-width)*23);
            var c=Vector3.Lerp(new(77,100,126),new(178,192,208),thick);
            c+=new Vector3(11*grain+9*n+6*salt+6*m+ridge*(13-24*front)+4*chip);
            c=Vector3.Lerp(c,new Vector3(42,70,90)+new Vector3(16*n+7*salt+13*chip),wall*.81f);
            var flakes=new Vector3(113,138,161)+new Vector3(17*face+15*n+9*grain+21*crumble);
            float mix=S((.15f-width)*7);
            float chipAlpha=shards*(.84f+.1f*n)*mix;
            float alpha=MathF.Max(.47f*slush,chipAlpha);
            var water=Vector3.Lerp(new(43,75,97),flakes,S(chipAlpha*1.29f)+.18f*slush);
            float opacity=MathF.Max(alpha,S((width+.19f)*5)*.45f);
            Put(rgba,j*w+i,Vector3.Lerp(water,c,ice),float.Lerp(opacity,.77f+.22f*thick,ice));
        }
        return new(rgba,w,h,r,r);
    }
}
#endif
