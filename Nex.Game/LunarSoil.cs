#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Runtime.CompilerServices;
using Nex.Engine.Rendering;
using static System.MathF;

namespace Nex.App;

// 单位为原生贴图横向像素。地面 Y 与 X 等距，投影时 Y 缩短一半。
// 只给月面预览烘焙。保存原图作对照，不改场景瓦片、通行性或原资源包。
internal sealed partial class LunarSoil(int originX,int originY)
{
    private readonly List<(int X,int Y,int R,bool Rift)> marks=new();
    private readonly float[] grid=new float[129*129];
    public void Register(string family,int x,int y,int level,int sub,int cols,int rows)
    {
        int u=(x+30-originX)/30, v=(y+15-originY)/15;
        int gx=(u+v)/2+64, gy=(v-u)/2+64;
        if ((uint)gx<129 && (uint)gy<129)
            grid[gy*129+gx]=level+(family=="slope"?.5f:0);
        if (sub==0 && family is "crtr" or "crevas")
            marks.Add((u*30+15*(cols-rows),v*30+15*(cols+rows-2),8*(cols+rows),family=="crevas"));
    }

    private int w,h,ox,oy;
    public LunarGround Surface { get; } = new();
    private float[] z=null!, albedo=null!, light=null!;
    private const int Padding=160;
    private readonly ParallelOptions workers=new() { MaxDegreeOfParallelism=Math.Clamp(Environment.ProcessorCount-1,1,8) };
    private readonly Random random=new(1737009);
    private float Rand() => random.NextSingle();
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Sat(float a) => Math.Clamp(a,0,1);
    private static float Ease(float x) { x=Sat(x);return x*x*(3-2*x); }
    private static float Sq(float a)=>a*a;
    private static float Bell(float a) => 1/Sq(1+a*a);
    private static float Lerp(float a,float b,float t)=>a+(b-a)*t;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Hash(int x,int y)
    {
        uint v=unchecked((uint)x*0x9e3779b1u+(uint)y*0x85ebca77u);
        v=unchecked((v^(v>>16))*0x7feb352du);
        v=unchecked((v^(v>>15))*0x846ca68bu);
        return ((v^(v>>16))>>8)*(2f/16777216f)-1f;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float N(float x,float y)
    {
        int i=(int)Floor(x),j=(int)Floor(y);
        float a=Ease(x-i),b=Ease(y-j);
        return Lerp(Lerp(Hash(i,j),Hash(i+1,j),a),Lerp(Hash(i,j+1),Hash(i+1,j+1),a),b);
    }
    private float Level(float u,float v)
    {
        u=Math.Clamp(u,-1828,1828); v=Math.Clamp(v,-1828,1828);
        float x=Math.Clamp((u+v)/60+64,0,127.99f), y=Math.Clamp((v-u)/60+64,0,127.99f);
        int i=(int)y*129+(int)x;
        return Lerp(Lerp(grid[i],grid[i+1],x%1),Lerp(grid[i+129],grid[i+130],x%1),y%1);
    }
    private void Plains()
    {
        Parallel.For(0,h,workers,j=>{
            float v=j-oy;
            for(int i=0;i<w;i++)
            {
                float u=i-ox;
                float large=N(u*.0018f+22,v*.0018f),mid=N((u-v)*.004f,(v+u)*.004f);
                float a=u+95*large+29*mid,b=v+74*N(v*.003f,u*.003f)+19*mid;
                float p=N(a*.012f,b*.012f);
                float q=N((b-.62f*a)*.027f,(a+.62f*b)*.027f);
                float r=N(a*.078f,b*.078f);
                float s=N((a+b)*.123f,(a-b)*.123f);
                float broad=Level(a,b);
                float shelf=Ease((broad-.45f)/2.25f);
                float lava=Ease(.4f+.8f*large-.38f*mid+.18f*p-.31f*shelf);
                // 月海、破碎高地与沿坡脚聚集的山脊。大尺度扰动打散格网的直线。
                float belt=Bell((b+.54f*a-640+62*p)/180)+.8f*Bell((b-.33f*a+1110)/190);
                float rugged=Sat(.08f+.62f*shelf+.8f*belt-.16f*lava);
                float detail=10*(.38f-Abs(p))+4*(.42f-Abs(q))+1.8f*(.43f-Abs(r))+.73f*s;
                int k=j*w+i;
                z[k]=13*large+7*mid+32*shelf+27*belt+(.10f+.84f*rugged)*detail+1.3f*p+.35f*q+.1f*r;
                albedo[k]=146-49*lava+11*shelf+11*mid+8*p+6*q+5*r+5*s;
            }
        });
    }

    // 从外抛物、抬升的坑缘到内部台阶和中心峰。小撞击坑使用平滑碗形剖面。
    private void Impact(float cx,float cy,float radius,float fresh,bool complex=false)
    {
        float seed=Rand()*499, reach=complex?2.65f:1.64f;
        int x0=Math.Max(0,(int)(ox+cx-radius*reach)),x1=Math.Min(w-1,(int)(ox+cx+radius*reach));
        int y0=Math.Max(0,(int)(oy+cy-radius*reach)),y1=Math.Min(h-1,(int)(oy+cy+radius*reach));
        if(x1<x0 || y1<y0)return;
        float age=Sat((1-fresh)*2.2f);
        float depth=(complex?.168f:.268f)*fresh;
        float baseZ=z[Math.Clamp((int)(cy+oy),0,h-1)*w+Math.Clamp((int)(cx+ox),0,w-1)];
        void Row(int j)
        {
            float b=(j-oy-cy)/radius;
            for(int i=x0;i<=x1;i++)
            {
                float a=(i-ox-cx)/radius,d2=a*a+b*b;
                if (d2>reach*reach)continue;
                float d=Sqrt(d2),inv=1/Max(.03f,d);
                float u=a*inv,v=b*inv;
                float m=N(a*4+seed,b*4),n=N(a*12,b*12+seed);
                float spoke=N(u*16+seed,v*16);
                float t=d+(.043f+.058f*age)*m+.020f*n+.011f*spoke*Sat(d*3);
                float wall=complex ? Ease((t-.53f)/.49f) : Ease((t-.16f)/.87f);
                float rim=Bell((t-.987f)/(complex?.136f+age*.065f:.173f));
                float apron=Ease((reach-t)/(reach-1)) * Ease((t-.88f)*6);
                float talus=rim+.5f*apron+wall*(1-wall);
                float lift=.063f*rim+.033f*apron/(1+6*Abs(t-1))+.018f*(n+m+spoke)*talus;
                if(!complex) lift*=Ease((1.57f-d)*4);
                float rough=0,ray=0;
                if(complex)
                {
                    float small=N(32*a+seed,32*b);
                    float stria=N(60*u+seed,60*v);
                    rough=(.008f*small+.0042f*N(a*83,b*83+seed)+.0056f*stria)*talus;
                    float step=t+.023f*n+.012f*small;
                    wall=wall*.57f+.13f*Ease((step-.54f)*18)+.16f*Ease((step-.70f)*22)+.14f*Ease((step-.835f)*25);
                    float px=a+.07f+.14f*age,py=b-.06f;
                    float peak=Max(1-3.8f*Sqrt(Sq(px)+Sq(py)),.81f-4.4f*Sqrt(Sq(px-.21f)+Sq(py+.09f)));
                    peak=Max(peak,.62f-4.7f*Sqrt(Sq(px+.04f)+Sq(py+.16f)));
                    peak=Sat(peak+.25f*m+.13f*n+.075f*small);
                    lift+=peak*(.131f+.016f*small+.013f*N(58*a,58*b+seed))*(1-.85f*age);
                    ray=apron*(.19f+.54f*Sq(Sat(.6f+spoke))+.29f*stria+.4f*n);
                }
                int k=j*w+i;
                float floor=1-wall;
                float flatten=complex?.69f*floor:.36f*floor;
                z[k]=Lerp(z[k],baseZ,flatten)+radius*((lift+rough)*fresh-depth*floor);
                albedo[k]+=fresh*(31*rim+11*apron+28*ray-11*floor+8*n*talus);
            }
        }
        if(radius>100)Parallel.For(y0,y1+1,workers,Row);
        else for(int j=y0;j<=y1;j++)Row(j);
    }

    // 断裂带由一条连续中心线控制，沿程改变宽度、断距和边缘碎裂程度。
    private void Rift(int start,int end,float center,float grade,float breadth,int seed)
    {
        Parallel.For(Math.Max(0,start+ox),Math.Min(w,end+ox),workers,i=>{
            float u=i-ox,t=(u-start)/(end-start);
            float taper=Ease(t*7)*Ease((1-t)*6);
            float line=center+(u-start)*grade+breadth*(2.2f*N(u*.0036f,seed)+.68f*N(u*.011f,seed)+.20f*N(u*.034f,seed));
            float size=Max(1,breadth*(1+.34f*N(u*.008f,seed+31))*taper);
            for(int j=Math.Max(0,(int)(line+oy-3*size));j<Math.Min(h,line+oy+3*size);j++)
            {
                float v=j-oy;
                float shard=N(u*.085f,v*.085f+seed);
                float f=Abs((v-line)/size+.25f*N(u*.047f,v*.047f)+.11f*shard);
                float drop=.51f*Ease((1.29f-f)*1.7f)+.49f*Ease((.76f-f)*3.8f), lip=Bell((f-1.33f)*3.1f);
                int k=j*w+i;
                if(drop>.24f && size>6) Surface.MarkRift(u,v);
                z[k]+=size*(.104f*lip-.61f*drop+.088f*shard*(drop+lip)+.048f*N(.18f*u,.17f*v)*(lip+drop));
                albedo[k]+=taper*(lip*19-drop*29+12*shard*lip);
            }
        });
    }

    private void Features()
    {
        // 边缘古盆地、北侧阶地与中央新鲜撞击坑。
        Impact(-1210,885,405,.67f,true);
        Impact(1040,-1050,332,.78f,true);
        Impact(1280,970,242,.95f,true);
        Impact(-350,-226,295,1,true);
        Impact(585,505,135,.96f);
        Impact(-804,-805,116,.72f);
        Impact(-96,-626,84,.93f);
        Rift(-615,1150,546,-.49f,40,45);
        Rift(-390,348,335,-.395f,13,54);
        Rift(325,830,24,-.63f,15,34);
        Rift(296,940,125,.39f,16,77);
        Rift(-1680,-715,-522,-.46f,38,103);
        Impact(-1070,846,100,.94f);
        Impact(-1184,1222,67,.88f);
        Impact(971,1001,158,.52f);
        Impact(1432,830,87,.88f);
        foreach(var (x,y,r,rift) in marks)
        {
            if(Sq(x+350)+Sq(y+226)<Sq(335) || Sq(x-585)+Sq(y-505)<Sq(158))continue;
            if(rift) Rift(x-2*r,x+2*r,y-r*.71f,.355f,r*.205f,108+x%39);
            else Impact(x,y,r*(.58f+.36f*Rand()),.58f+.42f*Rand());
        }
        for(int j=0;j<2100;j++)
        {
            float u=Rand()*w-ox,v=Rand()*h-oy;
            float radius=3+Sq(Sq(Rand()))*21;
            if(Sq(u+350)+Sq(v+226)<Sq(300))radius*=.43f;
            Impact(u,v,radius,.38f+.62f*Rand());
        }
        Saddle();
        Highlands();
        // 细陨坑和碎岩在一个坐标系下投影，与坑壁共用自阴影。
        for(int k=0;k<30500;k++)
        {
            int i=random.Next(9,w-9),j=random.Next(9,h-9);
            float radius=1.3f+Sq(Rand())*5;
            for(int b=-7;b<=7;b++)
            for(int a=-7;a<=7;a++)
            {
                float d=(a*a+b*b)/(radius*radius);
                if(d<1.55f)z[(j+b)*w+i+a]+=radius*(.053f*Bell((d-.91f)*4)-.27f*Sq(Sat(1-d)));
            }
        }
        for(int n=0;n<2470;n++)
        {
            int x=random.Next(w),y=random.Next(h);
            float size=.8f+4.1f*Sq(Sq(Rand()));
            if(n<245)
            {
                float angle=Rand()*Tau,d=300+Rand()*145;
                x=ox-350+(int)(d*Cos(angle)); y=oy-226+(int)(d*Sin(angle));
            }
            int count=random.Next(3,19);
            for(int j=0;j<count;j++)
            {
                float angle=Rand()*Tau,d=Rand()*36;
                int i=x+(int)(d*Cos(angle)), k=y+(int)(d*Sin(angle));
                if(i<12||k<12||i>=w-12||k>=h-12)continue;
                float radius=.7f+size*Sq(Rand()), rise=radius*(.52f+Rand());
                int extent=(int)(radius*1.52f)+1;
                float skew=.78f+.54f*Rand(), color=Rand()*58-16;
                for(int b=-extent;b<=extent;b++)
                for(int a=-extent;a<=extent;a++)
                {
                    float f=Sq((a+.18f*b)/radius)+Sq(b*skew/radius);
                    if(f>=1)continue;
                    int index=(k+b)*w+i+a;
                    z[index]+=rise*Sqrt(1-f)*(.92f+.16f*Hash(i+a,k+b));
                    albedo[index]+=color;
                }
            }
        }
    }

    // 两侧塌陷的坑缘形成缓坡。渲染、通行和履带落点都读取修改后的高度。
    private void Saddle()
    {
        for(int u=-866;u<=176;u++)
        {
            float x=u+350, dist=Abs(x);
            float mid=-326+16*Sin(.015f*x)+10*N(x*.022f,3.5f);
            float reach=Ease((522-dist)/145);
            for(int v=-495;v<-155;v++)
            {
                int i=(oy+v)*w+ox+u;
                float off=Abs(v-mid);
                float mix=reach*Ease((134+14*N(u*.023f,v*.021f)-off)/82);
                if(mix==0)continue;
                float t=Sat((dist-113+4*N(v*.019f,u*.021f))/227);
                float slope=-46+63*(t<.15f ? t*t/.255f : t>.85f ? 1-(1-t)*(1-t)/.255f : (t-.075f)/.85f)-9*Ease((dist-340)/138);
                float talus=1.8f*N(u*.035f,v*.035f)+.64f*N(u*.086f,v*.078f);
                z[i]=Lerp(z[i],slope+talus+.0008f*off*off,mix);
                albedo[i]=Lerp(albedo[i],137+14*t+talus*6+8*N(u*.013f,v*.014f),mix*.65f);
            }
        }
    }

    // 平行光沿 (2,1) 掠过月面。每条光线只扫一次，峰顶投下的阴影会越过坑底。
    public LunarDetail Detail { get; private set; }=null!;
    private void Shade(int sunMode)
    {
        var z=cliffZ??this.z;
        // 三档均使用同一高度场。右侧低角度光反向扫描，正午光缩短投影。
        int dir=sunMode==1 ? -1 : 1;
        float slope=sunMode switch { 1=>.79f, 2=>3.45f, _=>1.22f };
        float exposure=sunMode switch { 1=>.87f, 2=>1.09f, _=>1f };
        var horizon=new float[w];
        var flux=Detail.Flux[sunMode]=new byte[w*h];
        for(int j=0;j<h;j++)
        {
            for(int x=dir>0?w-1:0;(uint)x<w;x-=dir)
            {
                int k=j*w+x,prev=x-2*dir;
                float top=(j>0 && (uint)prev<w)?horizon[prev]-slope:z[k];
                horizon[x]=Max(top,z[k]);
                light[k]=RockAlbedo(k)*exposure*(1-.89f*Sat((top-z[k])*1.8f));
                flux[k]=(byte)Math.Clamp(light[k],0,255);
            }
        }
        Parallel.For(1,h-1,workers,j=>{
            int k=j*w+1;
            for(int i=1;i<w-1;i++,k++)
            {
                float dx=(z[k+1]-z[k-1])*.5f, dy=(z[k+w]-z[k-w])*.5f;
                float sun=Max(0,(1+(dir*2*dx+dy)/slope)/Sqrt(1+dx*dx+dy*dy));
                float occlusion=Sat(.23f*(z[k+1]+z[k-1]+z[k+w]+z[k-w]-4*z[k]));
                float color=light[k];
                float soft=Sat(color*.014f);
                float direct=Pow(sun,.715f);
                float lit=14+color*(.125f+.816f*direct)*(1-.34f*occlusion)+soft*Hash(i,j)*14;
                light[k]=lit>198?198+56*(1-Exp((198-lit)/56)):lit;
            }
        });
    }

    // 沿视线从远到近光栅化，连续填充陡壁，近侧遮住远侧。垂直方向双采样。
    private void Project(IsoTileSurface s)
    {
        var z=cliffZ??this.z;
        Parallel.For(0,(w+31)/32,workers,band=>{
            int x0=band*32,x1=Math.Min(x0+32,w);
            var lines=new float[s.Height*64];
            for(int j=1;j<h;j++)
            for(int x=x0;x<x1;x++)
            {
                int k=j*w+x;
                float prev=j-1-1.52f*z[k-w]-Padding,cur=j-1.52f*z[k]-Padding;
                if(cur<=prev)continue;
                int start=Math.Max(0,(int)Ceiling(prev)),end=Math.Min(2*s.Height,(int)Ceiling(cur));
                for(int y=start;y<end;y++)
                    lines[y*32+x-x0]=Lerp(light[k-w],light[k],(y-prev)/(cur-prev));
            }
            for(int y=0;y<s.Height;y++)
            for(int x=x0;x<x1;x++)
            {
                int i=y*64+x-x0,k=(y*w+x)*4;
                if(s.Pixels[k+3]==0) continue;
                float m=.5f*(lines[i]+lines[i+32]);
                float blue=4+6*Sat(m/90)-9*Sat((m-130)/105);
                s.Pixels[k]=(byte)Math.Clamp(m-3+1.6f*Sat(m/145),0,255);
                s.Pixels[k+1]=(byte)Math.Clamp(m,0,255);
                s.Pixels[k+2]=(byte)Math.Clamp(m+blue,0,255);
            }
        });
    }

    public void Bake(IsoTileSurface surface,Action<int> upload)
    {
        w=surface.Width;h=surface.Height*2+2*Padding;
        ox=originX-surface.OffsetX;
        oy=2*(originY-surface.OffsetY)+Padding;
        z=new float[w*h];albedo=new float[w*h];
        Plains();
        Features();
        Surface.Sample(z,w,h,ox,oy);
        light=new float[w*h];
        PrepareScarps();
        Detail=new LunarDetail(w,surface.Height,cliffZ??z,Padding,ox,(oy-Padding)/2);
        // 最后保留默认光照交由原地表上传路径处理。
        for(int preset=2;preset>=0;preset--)
        {
            Shade(preset);
            Project(surface);
            if(preset!=0)upload(preset);
        }
        light=Array.Empty<float>();
    }
}
#endif







