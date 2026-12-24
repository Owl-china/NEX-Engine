#if NEX_BETA
using System;
using Nex.Core;
using static System.MathF;

namespace Nex.App;

// 静态月面物理场。8 像素采样间距小于履带接地长度，滤掉石粒，保留沟壁。
// 地图格轴与烘焙平面旋转 45 度。垂直投影每单位 0.76 像素。
internal sealed class LunarGround
{
    private const int N=LunarLabMap.Width, Step=8, Half=252, Side=Half*2+1;
    private readonly float[] ground=new float[Side*Side];
    private readonly bool[] rifts=new bool[N*N];
    public void MarkRift(float u,float v)
    {
        int x=(int)(N*.5f+(u+v)/60),y=(int)(N*.5f+(v-u)/60);
        if((uint)x<N && (uint)y<N)rifts[y*N+x]=true;
    }

    public void Sample(float[] z,int w,int h,int ox,int oy)
    {
        for(int j=0;j<Side;j++)
        for(int i=0;i<Side;i++)
        {
            int x=Math.Clamp(ox+(i-Half)*Step,8,w-9),y=Math.Clamp(oy+(j-Half)*Step,8,h-9);
            float sum=0;
            for(int b=-7;b<=7;b+=2)
            for(int a=-7;a<=7;a+=2)
                sum+=z[(y+b)*w+x+a];
            ground[j*Side+i]=sum/64;
        }
    }

    private float Height(float u,float v)
    {
        float sx=Math.Clamp(u/Step+Half,0,Side-1.01f),sy=Math.Clamp(v/Step+Half,0,Side-1.01f);
        int i=(int)sy*Side+(int)sx;
        return float.Lerp(float.Lerp(ground[i],ground[i+1],sx%1),
                          float.Lerp(ground[i+Side],ground[i+Side+1],sx%1),sy%1);
    }
    public float Level(float x,float y) => Height(30*(x-y),30*(x+y-N))*(.76f/15);
    public float Grade(Unit unit)
    {
        var (sin,cos)=SinCos(unit.BodyAngle);
        float dx=.5f*cos,dy=.5f*sin;
        return (Level(unit.X+dx,unit.Y+dy)-Level(unit.X-dx,unit.Y-dy))*.4652f;
    }
    public bool RiftAt(int x,int y)=>(uint)x<N&&(uint)y<N&&rifts[y*N+x];
    public void Open(int x,int y){if((uint)x<N&&(uint)y<N)rifts[y*N+x]=false;}
    public float RollingFactor=1;
    public float Speed(Unit unit)
    {
        if(unit.IsAircraft || unit.IsHovering)return 1;
        float grade=Grade(unit);
        return Math.Clamp(1-1.23f*Max(0,grade)-.58f*Max(0,-grade-.16f),.43f,1)*RollingFactor;
    }
    public void Bind(GameWorld world,bool[] valid)
    {
        var levels=new byte[N*N]; var foundation=new FoundationKind[N*N];
        for(int y=0;y<N;y++)
        for(int x=0;x<N;x++)
        {
            int k=y*N+x;
            if(!valid[k])continue;
            float u=30*(x-y),v=30*(x+y+1-N);
            float z=Height(u,v);
            float dx=(Height(u+16,v)-Height(u-16,v))/32;
            float dy=(Height(u,v+16)-Height(u,v-16))/32;
            float grade=Sqrt(dx*dx+dy*dy);
            levels[k]=(byte)Math.Clamp(12+(int)Round(z*.76f/15),0,255);
            if(grade>.1f)foundation[k]=FoundationKind.Slope;
            bool blocked=rifts[k] || grade>.52f ||
                Abs(Height(u+18,v)+Height(u-18,v)-2*z)>15 ||
                Abs(Height(u,v+18)+Height(u,v-18)-2*z)>15;
            world.FillTerrain(x,y,1,1,blocked ? TerrainType.Rock : TerrainType.Clear);
        }
        world.SetTileLevels(levels,foundation);
    }

    // 从近到远找第一个相交面，避免点到近侧坑缘背后的地面。
    public (int X,int Y) Pick(float u,float screenV)
    {
        float v=2*screenV+340;
        for(int i=0;i<610;i++,v--)
            if(.5f*v-.76f*Height(u,v)<=screenV)
                return ((int)Floor(N*.5f+(u+v)/60),(int)Floor(N*.5f+(v-u)/60));
        return (-1,-1);
    }
}
#endif
