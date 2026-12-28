#if NEX_BETA
using System;
using System.Collections.Generic;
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
    private readonly byte[] levels=new byte[N*N];
    private readonly FoundationKind[] foundation=new FoundationKind[N*N];
    private readonly HashSet<int> driverCells=new();
    internal readonly record struct Area(int X0,int Y0,int X1,int Y1);
    public void MarkRift(float u,float v)
    {
        int x=(int)(N*.5f+(u+v)/60),y=(int)(N*.5f+(v-u)/60);
        if((uint)x<N && (uint)y<N)rifts[y*N+x]=true;
    }

    public void Sample(float[] z,int w,int h,int ox,int oy) =>
        Sample(z,w,h,ox,oy,0,0,Side-1,Side-1);

    // 保留与初次烘焙完全相同的 8×8 采样核，包含边界处夹紧到同一源像素的所有中心。
    internal Area Resample(float[] z,int w,int h,int ox,int oy,int x,int y,int radius)
    {
        static int First(int at,int origin) => at<=8 ? 0 :
            Math.Clamp(Half+(int)Ceiling((at-origin)/(float)Step),0,Side-1);
        static int Last(int at,int origin,int size) => at>=size-9 ? Side-1 :
            Math.Clamp(Half+(int)Floor((at-origin)/(float)Step),0,Side-1);
        int r=radius+7;
        int a=First(x-r,ox),b=Last(x+r,ox,w),c=First(y-r,oy),d=Last(y+r,oy,h);
        Sample(z,w,h,ox,oy,a,c,b,d);

        // 双线性插值再覆盖相邻一个采样间距，通行判定最远读取中心外 18 像素。
        const int margin=Step+18;
        // Height 在采样网格之外仍读取最外侧一对样点，边缘的变化要延伸到世界边界。
        static int Lower(int i)=>i<=1 ? -N*30 : (i-Half)*Step-margin;
        static int Upper(int i)=>i>=Side-2 ? N*30 : (i-Half)*Step+margin;
        int u0=Lower(a),u1=Upper(b),v0=Lower(c),v1=Upper(d);
        static int Lo(int n)=>Math.Clamp((N-1)/2+(int)Floor(n/60f),0,N-1);
        static int Hi(int n)=>Math.Clamp((N-1)/2+(int)Ceiling(n/60f),0,N-1);
        return new(Lo(u0+v0),Lo(v0-u1),Hi(u1+v1),Hi(v1-u0));
    }

    private void Sample(float[] z,int w,int h,int ox,int oy,int x0,int y0,int x1,int y1)
    {
        for(int j=y0;j<=y1;j++)
        for(int i=x0;i<=x1;i++)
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
    internal void ClearForDriver(GameWorld world,int x,int y)
    {
        if((uint)x>=N||(uint)y>=N)return;
        driverCells.Add(y*N+x);
        world.FillTerrain(x,y,1,1,TerrainType.Clear);
    }

    public void Bind(GameWorld world,bool[] valid,Area? changed=null)
    {
        var region=changed is {} area&&ReferenceEquals(world.TileLevels,levels)
            ?area:new Area(0,0,N-1,N-1);
        for(int y=region.Y0;y<=region.Y1;y++)
        for(int x=region.X0;x<=region.X1;x++) UpdateCell(x,y);
        // 上一次为车辆临时放行的格子可能在本次施工区之外。
        foreach(int k in driverCells) UpdateCell(k%N,k/N);
        driverCells.Clear();
        world.SetTileLevels(levels,foundation);

        void UpdateCell(int x,int y)
        {
            int k=y*N+x;
            if(!valid[k])return;
            float u=30*(x-y),v=30*(x+y+1-N);
            float z=Height(u,v);
            float dx=(Height(u+16,v)-Height(u-16,v))/32;
            float dy=(Height(u,v+16)-Height(u,v-16))/32;
            float grade=Sqrt(dx*dx+dy*dy);
            levels[k]=(byte)Math.Clamp(12+(int)Round(z*.76f/15),0,255);
            foundation[k]=grade>.1f?FoundationKind.Slope:default;
            bool blocked=rifts[k] || grade>.52f ||
                Abs(Height(u+18,v)+Height(u-18,v)-2*z)>15 ||
                Abs(Height(u,v+18)+Height(u,v-18)-2*z)>15;
            world.FillTerrain(x,y,1,1,blocked ? TerrainType.Rock : TerrainType.Clear);
        }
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
