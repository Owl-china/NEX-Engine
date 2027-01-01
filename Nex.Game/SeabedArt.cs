#if NEX_BETA
using System;
using System.Numerics;
using System.IO;
using Nex.Engine.Formats;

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

    // A ledge is visible through a blue water column. Retain the warm upper
    // faces, let the underlying sea show through its fissures and dark sides.
    internal static byte[]? ShelfRock(float amount)
    {
        if(amount<=0 || OceanPrint.Load("ShelfStone.dds",Width,Height) is not {} texels)return null;
        static byte Value(float f)=>(byte)Math.Clamp(f+.5f,0,255);
        for(int i=0;i<texels.Length;i+=4)
        {
            float r=texels[i],g=texels[i+1],b=texels[i+2];
            float top=Clamp((g-94)*.011f);
            texels[i]=Value(.37f*r+33*top);
            texels[i+1]=Value(8+.46f*g+35*top);
            texels[i+2]=Value(30+.45f*b+19*top);
            texels[i+3]=Value(203+52*Clamp(.009f*g));
        }
        return texels;
    }

    // Prefilter the fixed meadow print at its projected footprint. The same
    // level is used at every zoom to avoid switching materials while panning.
    private static void FilterLeaves(byte[] art)
    {
        var temp=new byte[art.Length];
        // Three successive two-axis binomial filters give the narrower
        // leaves a stable footprint without losing the edge of the colony.
        for(int pass=0;pass<6;pass++)
        {
            int dx=1-(pass&1),dy=pass&1;
            var src=dy==0 ? art : temp;
            var dst=dy==0 ? temp : art;
            for(int y=0;y<Height;y++)
            for(int x=0;x<Width;x++)
            {
                int p=4*Index(x,y),a=4*Index(x-dx,y-dy),b=4*Index(x+dx,y+dy);
                for(int c=0;c<3;c++) dst[p+c]=(byte)((src[a+c]+2*src[p+c]+src[b+c]+2)>>2);
            }
        }
    }

    // The meadow retains its moving blades above a broken rock substrate.
    internal static float BlendLedge(string path, byte[] reef, byte[] grass, float amount)
    {
        if(amount<=0)return 0;
        byte[] art;
        try { art=Bc7Dds.Panel(path,Width,Height).Rgba; }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException)
        { return 0; }
        static byte Mix(byte old,float next,float a)=>(byte)Math.Clamp(float.Lerp(old,next,a)+.5f,0,255);
        var kelp=OceanPrint.Load("KelpGarden.dds",Width,Height);
        if(kelp!=null)FilterLeaves(kelp);
        for(int p=0;p<art.Length;p+=4)
        {
            float r=art[p],g=art[p+1],b=art[p+2];
            float tip=Clamp((r+g-178)*.008f);
            // Warm limestone tops retain their colour through the green water column.
            reef[p]=Mix(reef[p],r*1.15f+3+17*tip,amount);
            reef[p+1]=Mix(reef[p+1],g*.92f+19,amount);
            reef[p+2]=Mix(reef[p+2],b*.66f+35-11*tip,amount);
            reef[p+3]=Mix(reef[p+3],MathF.Min(reef[p+3],200+55*tip),amount);
            float leaf=grass[p+3]/255f;
            if(kelp!=null)
            {
                float sun=Clamp((kelp[p]+kelp[p+1]-106)*.0068f);
                float mix=amount*(1-.20f*leaf);
                // Smaller warm stone plates show through the gaps between
                // broad leaves. Individual tips keep their own silhouette.
                float floor=(1-sun)*(.12f+.32f*tip);
                grass[p]=Mix(grass[p],float.Lerp(kelp[p]*1.13f-5+19*sun,r*1.02f,floor),mix);
                grass[p+1]=Mix(grass[p+1],float.Lerp(kelp[p+1]*1.21f-8+10*sun,g*.96f+17,floor),mix);
                grass[p+2]=Mix(grass[p+2],float.Lerp(kelp[p+2]*.92f+24+12*sun,b*.70f+35,floor),mix);
                grass[p+3]=Mix(grass[p+3],196+59*sun,amount);
                continue;
            }
            float baseMix=amount*(1-.83f*leaf);
            grass[p]=Mix(grass[p],r*1.15f+27*tip,baseMix);
            grass[p+1]=Mix(grass[p+1],g*.96f+24,baseMix);
            grass[p+2]=Mix(grass[p+2],b*.72f+33-15*tip,baseMix);
            grass[p+3]=Mix(grass[p+3],MathF.Max(grass[p+3],155+100*tip),amount);
        }
        return amount;
    }
    public static (byte[],byte[]) Build()
    {
        var art=new SeabedArt();
        art.Base(true);
        art.Reef();
        var reef=art.Finish();
        art.Base(false);
        art.Meadow();
        return (reef,art.Finish(meadow:true));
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
    private byte[] Finish(bool meadow=false)
    {
        var pixels=new byte[Width*Height*4];
        for(int i=0;i<_field.Length;i++)
        {
            var rgb=_field[i]*(1+.091f*Signed());
            rgb=Vector3.Clamp(rgb,Vector3.Zero,new Vector3(255));
            pixels[i*4]=(byte)rgb.X;
            pixels[i*4+1]=(byte)rgb.Y;
            pixels[i*4+2]=(byte)rgb.Z;
            // Leave the sediment between individual shoots visible. Green
            // blade edges and their cool contact shadows have distinct opacity.
            float blade=meadow ? Clamp((rgb.Y-rgb.Z-8)*.035f) : 1;
            float contact=meadow ? Clamp((85-rgb.Z)*.021f) : 0;
            pixels[i*4+3]=(byte)(26+229*Clamp(blade+.83f*contact));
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
    // Bake a bent ribbon with a narrow sunward edge. The same projected
    // root feeds the blade and its shadow on the sand, including at a wrap.
    private void Blade(float rootX,float rootY,float length,float lean,float current,
        float width,Vector3 tip)
    {
        float curve=lean*-.28f+current;
        float height=1.02f-.21f*MathF.Abs(lean);
        int steps=(int)length+1;
        for(int p=0;p<=steps;p++)
        {
            float t=p/(float)steps;
            float a=t*length;
            float x=rootX+a*(lean+curve*t);
            float y=rootY-a*(height-.23f*t*t);
            float radius=.49f+width*(1-t)*(.57f+2.3f*t);
            float exposure=t*(1.7f-.72f*t);
            var hue=Vector3.Lerp(new(12,50,46),tip,exposure);
            Dab(x,y,radius,hue*.77f,.94f);
            if((p&1)==0)Dab(x-.47f*radius,y-.24f*radius,.50f*radius,hue*1.25f,.81f);
        }
    }

    private void Meadow()
    {
        for(int i=0;i<145;i++)
        {
            int x=_random.Next(Width),y=_random.Next(Height);
            int radius=14+_random.Next(31);
            Mound(x,y,radius,new(21,66,57),false);
            float flow=.25f+.42f*MathF.Sin(x*MathF.Tau/Width*3+y*MathF.Tau/Height);
            int shoots=5+_random.Next(8);
            for(int j=0;j<shoots;j++)
            {
                int a=x+(int)(Signed()*radius),b=y+(int)(Signed()*radius*.56f);
                float length=12+Next()*27;
                float hue=Next();
                // Fewer distinct clumps than fine hairs. Their overlap
                // alternates with passages of visible sand at battle zoom.
                Mound(a+4,b+2,(int)(.62f*length),new(14,50,49),false);
                int leaves=4+_random.Next(4);
                for(int k=0;k<leaves;k++)
                {
                    float spread=(2f*k/(leaves-1)-1)*1.15f+.16f*Signed();
                    float h=length*(.77f+.43f*Next())*(1-.22f*MathF.Abs(spread));
                    var tip=Vector3.Lerp(new(44,124,83),new(182,169,75),hue)*(.67f+.49f*Next());
                    Blade(a+spread*3,b,h,spread,flow,2.15f+Next()*2.54f,tip);
                }
            }
        }
    }
}
#endif
