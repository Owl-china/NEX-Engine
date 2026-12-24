#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.App;

// 一次生成平铺的海底纹理。椭圆的短轴和镜头投影一致，所有笔触跨边界回卷。
internal sealed class SeabedArt
{
    public const int Width=1024,Height=512;
    private readonly Random _random=new(17423);
    private readonly Vector3[] _field=new Vector3[Width*Height];
    private static int Index(int x,int y)=>(y&(Height-1))*Width+(x&(Width-1));
    private static float Clamp(float t)=>Math.Clamp(t,0,1);
    private float Next()=>_random.NextSingle();
    private float Signed()=>2*Next()-1;
    private static readonly Vector3 Shade=new(7,44,51);
    private static readonly Vector3[] Limestone=[
        new(112,150,124),new(166,150,107),new(91,152,139),new(149,112,94),new(96,118,84)];
    public static (byte[],byte[]) Build()
    {
        var art=new SeabedArt();
        art.Base(true);
        art.Reef();
        var reef=art.Finish();
        art.Base(false);
        art.Meadow();
        return (reef,art.Finish());
    }
    private void Base(bool reef)
    {
        var noise=new float[Width*Height];
        for(int p=0;p<noise.Length;p++)noise[p]=Signed();
        float At(int x,int y,int step)
        {
            int a=x/step*step,b=y/step*step;
            float u=(x-a)/(float)step,v=(y-b)/(float)step;
            u*=u*(3-2*u);v*=v*(3-2*v);
            return float.Lerp(float.Lerp(noise[Index(a,b)],noise[Index(a+step,b)],u),
                float.Lerp(noise[Index(a,b+step)],noise[Index(a+step,b+step)],u),v);
        }
        for(int y=0;y<Height;y++)
        for(int x=0;x<Width;x++)
        {
            float relief=.5f+.28f*At(x,y,64)+.19f*At(x,y,32)+.16f*At(x,y,8)+.1f*At(x,y,4);
            _field[Index(x,y)]=Vector3.Lerp(new(14,69,75),reef?new(109,174,159):new(83,140,124),Clamp(relief));
        }
    }
    private byte[] Finish()
    {
        var pixels=new byte[Width*Height*4];
        for(int i=0;i<_field.Length;i++)
        {
            var rgb=_field[i]*(1+.091f*Signed());
            rgb=Vector3.Clamp(rgb,Vector3.Zero,new Vector3(255));
            pixels[i*4]=(byte)rgb.X;
            pixels[i*4+1]=(byte)rgb.Y;
            pixels[i*4+2]=(byte)rgb.Z;
            pixels[i*4+3]=255;
        }
        return pixels;
    }
    private void Dab(float x,float y,float radius,Vector3 color,float alpha)
    {
        int r=(int)radius+1;
        for(int j=(int)y-r;j<=(int)y+r;j++)
        for(int i=(int)x-r;i<=(int)x+r;i++)
        {
            float d=(i-x)*(i-x)+(j-y)*(j-y);
            float f=Clamp(radius+.55f-MathF.Sqrt(d));
            ref var pixel=ref _field[Index(i,j)];
            pixel=Vector3.Lerp(pixel,color,f*alpha);
        }
    }
    private void Mound(int x,int y,int r,Vector3 tint,bool plate)
    {
        float phase=Next()*6;
        for(int j=-r;j<=r;j++)
        for(int i=-r;i<=r;i++)
        {
            float u=i/(float)r,v=1.58f*j/r;
            float angle=MathF.Atan2(v,u);
            float rim=.83f+.11f*MathF.Sin(5*angle+phase)+.07f*MathF.Cos(9*angle-phase)+.04f*Signed();
            float d=MathF.Sqrt(u*u+v*v)/rim;
            if(d>1.09f)continue;
            float light=.66f-.18f*u-.33f*v+.25f*(1-d*d);
            if(plate)light+=.43f*Clamp(1-MathF.Abs(d-.9f)*10)+.07f*MathF.Cos(31*d);
            light+=.14f*Signed();
            ref var pixel=ref _field[Index(x+i,y+j)];
            pixel=Vector3.Lerp(pixel,Vector3.Lerp(Shade,tint,light),Clamp((1.09f-d)*8));
        }
    }
    private void Antler(float x,float y,float angle,float length,int forks,Vector3 tint)
    {
        float dx=MathF.Sin(angle),dy=-MathF.Cos(angle)*.83f;
        for(int i=0;i<length;i++)
        {
            x+=dx;y+=dy;
            float radius=.83f+.37f*forks;
            Dab(x+1,y+1,radius+.6f,Shade,.49f);
            Dab(x,y,radius,tint,.92f);
            if(forks==0 && i+1>=length)Dab(x,y,1.2f,new(207,201,154),.87f);
        }
        if(forks<=0)return;
        Antler(x,y,angle-.52f+.24f*Signed(),length*(.62f+.27f*Next()),forks-1,tint*1.07f);
        Antler(x,y,angle+.58f+.27f*Signed(),length*(.61f+.32f*Next()),forks-1,tint*1.07f);
    }
    private void Reef()
    {
        for(int i=0;i<3200;i++)
            Mound(_random.Next(Width),_random.Next(Height),2+_random.Next(5),Limestone[_random.Next(5)],false);
        for(int i=0;i<104;i++)
        {
            int x=_random.Next(Width),y=_random.Next(Height),size=17+_random.Next(39);
            var tint=Limestone[_random.Next(5)];
            Mound(x+3,y+5,size+7,new(28,75,76),false);
            Mound(x,y,size,new(61,116,101),false);
            for(int j=0;j<21;j++)
            {
                int a=x+(int)(Signed()*size*.87f),b=y+(int)(Signed()*size*.54f);
                int r=4+_random.Next(size/3);
                var hue=j%4==0?Limestone[_random.Next(5)]:tint;
                Mound(a+1,b+2,r+1,new(28,78,72),false);
                Mound(a,b,r,hue,true);
            }
            if(i%3==0)continue;
            var tips=i%2==0?new Vector3(143,100,81):new Vector3(143,152,109);
            for(int j=-2;j<=2;j++)
                Antler(x+Signed()*6,y+4,j*.68f,7+Next()*10,3,tips);
        }
    }
    private void Meadow()
    {
        for(int i=0;i<175;i++)
        {
            int x=_random.Next(Width),y=_random.Next(Height);
            int radius=18+_random.Next(45);
            Mound(x,y,radius,new(19,72,65),false);
            float flow=.38f+.32f*MathF.Sin(x*MathF.Tau/Width*3+y*MathF.Tau/Height);
            for(int j=0;j<38;j++)
            {
                float a=x+Signed()*radius,b=y+Signed()*radius*.56f;
                float length=11+Next()*28;
                float green=Next();
                for(int k=0;k<8;k++)
                {
                    float h=length*(.53f+.59f*Next()),lean=Signed()*.64f;
                    var tip=Vector3.Lerp(new(38,96,71),new(131,153,78),green)*(.66f+.44f*Next());
                    for(int p=0;p<=h;p++)
                    {
                        float t=p/h;
                        float u=a+p*(lean+flow*t),v=b-p*(.88f-.28f*t);
                        var hue=Vector3.Lerp(new(8,49,45),tip,t);
                        Dab(u,v,1.55f-1.28f*t,hue,.88f);
                    }
                }
            }
        }
    }
}
#endif
