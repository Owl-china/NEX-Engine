#if NEX_BETA
using System;
using Nex.Core;

namespace Nex.App;

// 以等距投影烘焙坑壁和洞口。第一行是塌陷坑，下排共用三种岩洞，边缘透明。
internal static class DeepOpeningArt
{
    public const int Width=1536,Height=1024;
    private static float Sat(float x)=>Math.Clamp(x,0,1);
    private static float Smooth(float x){ x=Sat(x);return x*x*(3-2*x); }
    private static byte Byte(float x)=>(byte)Math.Clamp(x,0,255);
    private readonly record struct Rock(float Height,float Light,float Opening,float Alpha);

    public static byte[] Build()=>Build(false);
    public static byte[] Build(bool project)
    {
        var pixels=new byte[Width*Height*4];
        var random=new Random(763201);
        var noise=new float[256*256];
        for(int i=0;i<noise.Length;i++)noise[i]=random.NextSingle()*2-1;
        Bake(0,0,0,Width,pixels,noise,project);
        for(int i=0;i<3;i++)Bake(i+1,i*512,768,512,pixels,noise,project);
        return pixels;
    }

    private static void Bake(int kind,int left,int top,int w,byte[] pixels,float[] noise,bool project)
    {
        int h=w/2;
        bool pit=kind==0;
        var field=new Rock[w*h];
        float Value(int x,int y)=>noise[((y&255)<<8)+(x&255)];
        float N(float x,float y,int mask=255)
        {
            int a=(int)MathF.Floor(x),b=(int)MathF.Floor(y);
            float s=Smooth(x-a),t=Smooth(y-b);
            int l=a&mask,r=(a+1)&mask;
            return float.Lerp(float.Lerp(Value(l,b),Value(r,b),s),
                float.Lerp(Value(l,b+1),Value(r,b+1),s),t);
        }
        for(int y=0;y<h;y++)
        for(int x=0;x<w;x++)
        {
            float u=(x+.5f)*2/w-1,v=(y+.5f)*2/h-1;
            float a=u*7+kind*41,b=v*7;
            float broad=N(a,b),fault=N(2.7f*a,2.7f*b);
            float cut=N(a*6+fault,b*6+broad),grit=N(15*a,15*b),sand=Value(x,y);
            float chips=cut*.56f+grit*.32f+sand*.12f;
            float radius=MathF.Sqrt(u*u+v*v);
            float edge=Smooth((.99f-radius)*12);
            if(edge==0)continue;
            if(pit)
            {
                float rim=DeepOpening.Rim(u,v)+.033f*broad+.018f*fault+.012f*chips;
                float outer=radius-rim;
                if(outer>.16f)continue;
                // 沟口偏心。远侧壁向下延伸，到近侧被岩檐遮住。
                float sy=v-(project?.018f:.163f),sx=u+.048f;
                float theta=MathF.Atan2(sy,sx);
                float core=MathF.Sqrt(sx*sx+sy*sy)-.454f-.042f*MathF.Sin(theta*4+.1f)
                    -.05f*MathF.Cos(3*theta)-.046f*broad-.023f*chips;
                float bearing=theta*(256/MathF.Tau);
                float split=N(bearing*.125f+.17f*fault+.064f*chips+.2f*broad,3.2f*radius,31);
                float fissure=Smooth((.135f-MathF.Abs(split))*8)*Smooth((radius-.36f)*4.6f);
                outer-=fissure*.024f;
                core-=fissure*.029f;
                float descent=Sat(-outer/MathF.Max(.095f,core-outer));
                float angle=bearing+.8f*fault+.65f*chips;
                float flutes=N(angle*.25f,descent*3,63)+.59f*N(angle,descent*5)+.35f*N(4*angle,descent*13);
                float rubble=.44f*chips+.41f*fault+.48f*flutes;
                float scar=descent+.045f*rubble+.07f*broad;
                float shelves=Smooth((scar-.025f)*18)+.75f*Smooth((scar-.26f)*19)
                    +.6f*Smooth((scar-.54f)*22)+.35f*Smooth((scar-.75f)*28);
                float relief=14*rubble+7*broad-20*shelves-42*descent-12*fissure;
                if(project)relief=relief*.61f+12*Smooth((.12f-outer)*7)-23*descent;
                float fade=Smooth((core+.061f)*5.1f);
                float rock=fade*(.15f+.85f*(1-descent))*(.79f-.31f*v+.13f*broad)
                    *(1-.34f*fissure)*(.98f+.2f*flutes);
                float alpha=edge*Smooth((.147f-outer)*5.3f);
                field[y*w+x]=new(relief,rock,1-fade,alpha);
            }
            else
            {
                float dx=u+(kind-2)*.22f*v+.042f*broad;
                float dy=v-.1f+.06f*fault+.13f*broad;
                float width=kind==1?.56f:kind==2?.38f:.49f;
                float arch=dx*dx/(width*width)+dy*dy*(dy<0?4.3f:14.5f);
                if(kind==2)arch+=.66f*MathF.Abs(dx)-.27f*MathF.Cos(10*dy);
                if(kind==3)arch=MathF.Min(arch,MathF.Pow((dx-.49f)/.24f,2)+dy*dy*16);
                float lip=MathF.Sqrt(MathF.Max(0,arch))+.078f*chips+.055f*fault;
                float roof=Smooth((lip-.78f)*5);
                float mass=MathF.Sqrt(u*u+v*v)+.088f*broad+.07f*chips;
                float shelf=Smooth((dy-.13f)*9);
                float ridge=Smooth((1.6f-lip)*1.5f);
                float relief=13*roof+8*ridge+5*chips+6*broad+3*fault+6*shelf;
                if(project)relief=relief*.74f-24*Smooth((1.1f-lip)*3.3f)+7*ridge*(1-shelf);
                float undercut=Smooth((lip-.76f)*2.6f);
                float scatter=undercut*(.32f+.25f*ridge-.27f*dy+.16f*broad);
                float front=Smooth((.77f-dy+.09f*chips)*3.4f);
                field[y*w+x]=new(relief,scatter,1-undercut,edge*Smooth((.98f-mass)*3.3f)*front);
            }
        }
        if(project){
            // Each column is a vertical section through a 2:1 world-space footprint.
            // Traverse toward the camera. The near lip overwrites the hidden part of the pit.
            var layer=new Rock[field.Length];
            for(int x=1;x<w-1;x++)for(int y=1;y<h-2;y++){
                var a=field[x+y*w];var b=field[x+(y+1)*w];
                if(a.Alpha+b.Alpha<.001f)continue;
                float shift=pit?1.26f:1.13f;
                float y0=y-a.Height*shift*Smooth(a.Alpha*2);
                float y1=y+1-b.Height*shift*Smooth(b.Alpha*2);
                if(y1<=y0)continue;
                int start=Math.Max(2,(int)MathF.Ceiling(y0)),end=Math.Min(h-2,(int)MathF.Ceiling(y1));
                for(int j=start;j<end;j++){
                    float f=(j-y0)/(y1-y0);
                    float z=float.Lerp(a.Height,b.Height,f);
                    float light=float.Lerp(a.Light,b.Light,f);
                    float dark=Smooth((-z-4)/(pit?91:28));
                    float flute=N(.079f*x,.024f*j)+.56f*N(.24f*x,.091f*j);
                    float strata=.5f+.5f*MathF.Sin(.46f*z+.53f*flute);
                    float wall=Smooth((y1-y0-1)*.45f);
                    light*=1+wall*(.39f*flute+.27f*strata-.04f);
                    float alpha=float.Lerp(a.Alpha,b.Alpha,f);
                    layer[x+j*w]=new(z,light*(1-.77f*dark),
                        MathF.Max(dark*.86f,float.Lerp(a.Opening,b.Opening,f)),alpha);
                }
            }
            field=layer;
        }
        // 根据岩层的局部法线、背光及邻近高点遮挡着色。越往下红光越先消失。
        for(int y=2;y<h-2;y++)
        for(int x=2;x<w-2;x++)
        {
            int p=y*w+x;
            var r=field[p];
            if(r.Alpha<=0)continue;
            float dx=(field[p+1].Height-field[p-1].Height)*.43f;
            float dy=(field[p+w].Height-field[p-w].Height)*.31f;
            float face=Sat((.63f*dx+.56f*dy+.59f)/MathF.Sqrt(1+dx*dx+dy*dy));
            float ao=0;
            for(int i=2;i<=16 && x>=i && y>=i;i*=2)
                ao=MathF.Max(ao,(field[p-i*(w+1)].Height-r.Height)/i);
            float visibility=.46f+.54f/(1+.58f*ao);
            float sun=r.Light*(.51f+.78f*face)*visibility;
            float veil=(1-r.Opening)*.94f+.06f;
            int k=((y+top)*Width+x+left)*4;
            pixels[k]=Byte(1+4*veil+(pit?32:26)*sun*sun);
            pixels[k+1]=Byte(2+11*veil+(pit?66:48)*sun);
            pixels[k+2]=Byte(6+23*veil+(pit?79:59)*sun);
            pixels[k+3]=Byte(255*r.Alpha);
        }
    }
}
#endif
