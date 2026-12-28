#if NEX_BETA
using System;
using System.Runtime.CompilerServices;
using static System.MathF;
namespace Nex.App;

internal sealed partial class LunarSoil
{
    internal static float Soft(float u,float v)=>Bell((u+1020)/310)*Bell((v+80)/320);
    internal static float Polar(float u,float v)=>Ease((282-Sqrt(Sq(u-1040)+Sq(v+1050)))/118);
    private void Highlands()
    {
        System.Threading.Tasks.Parallel.For(0,h,workers,j=>{
            float v=j-oy;
            for(int i=0;i<w;i++)
            {
                float u=i-ox;
                int k=j*w+i;
                float p=N(u*.008f,v*.008f),q=N(u*.027f,v*.027f);
                float soft=Soft(u,v), ice=Polar(u,v);
                float mare=Ease((773-Sqrt(Sq((u-630)*.85f)+Sq((v+424)*1.72f))+67*p)/195);
                float scarp=Ease((v-1100+102*Sin(u*.006f)+22*q)/36)*Ease((1650-v)/200)*Bell((u-55)/482);
                float range=Bell((u+1490+131*Sin(v*.006f)+31*p)/165)*Bell((v+1175)/559);
                z[k]+=scarp*65+range*(99+44*p+13*q)+soft*3*Sin((v+.31f*u)*.09f+2*p);
                // 月溪：收窄的弯曲沟底，沟岸随坡度起伏。
                float winding=v-1370-155*Sin(u*.0054f)-57*Sin(.016f*u)-8*q;
                float stream=Bell(winding/38)*Ease((990-Abs(u))/190);
                z[k]-=stream*27;
                albedo[k]=Max(20,albedo[k]*(1-.76f*ice-.24f*mare)+soft*17-12*stream+7*range);
                // 北部新鲜撞击的浅色溅射纹。
                float a=u+804,b=v+805,d=Sqrt(a*a+b*b);
                if(d>90 && d<570){
                    float n=N(24*a/d,24*b/d);
                    float rays=Sq(Sat((n-.32f)*1.65f))*Ease((d-95)/49)*Ease((555-d)/354);
                    albedo[k]+=rays*(42+19*q);
                }
            }
        });
        // 在起伏较小的月海和基地地块上整理地基。
        Terrace(855,-432,152); Terrace(1190,-324,164);
        Terrace(-100,784,131);
        void Terrace(int x,int y,int r){
            float mean=z[(oy+y)*w+ox+x];
            for(int b=-r;b<=r;b++)for(int a=-r;a<=r;a++){
                int k=(oy+y+b)*w+ox+x+a;
                z[k]=Lerp(z[k],mean+N(a*.11f,b*.11f)*.4f,Ease((r-Sqrt(a*a+b*b))/(r*.54f)));
            }
        }
    }

    public LunarGround.Area? Cut(float u,float v,int radius,bool fill,bool bridge=false)
    {
        int x=ox+(int)Round(u),y=oy+(int)Round(v);
        if(radius<=0 || x<radius+2 || x>=w-radius-2 || y<radius+2 || y>=h-radius-2)return null;
        Detail.Access.BeginEdit();
        try
        {
            var change=Sculpt(x,y,radius,fill,bridge);
            var region=Surface.Resample(z,w,h,ox,oy,x,y,radius);
            Refresh(x,y,radius,change);
            return region;
        }
        finally { Detail.Access.EndEdit(); }
    }

    private struct Change(int x,int y)
    {
        internal int Left=x,Right=x,Top=y,Bottom=y;
        internal float OldMin=float.PositiveInfinity,OldMax=float.NegativeInfinity;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Include(int px,int py)
        {
            Left=Math.Min(Left,px);Right=Math.Max(Right,px);
            Top=Math.Min(Top,py);Bottom=Math.Max(Bottom,py);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private Change Sculpt(int x,int y,int radius,bool fill,bool bridge)
    {
        var change=new Change(x,y);
        float bank=0;
        for(int n=0;n<12;n++)bank+=z[(y+(int)(Sin(n*PI/6)*radius*.9f))*w+x+(int)(Cos(n*PI/6)*radius*.9f)]/12;
        for(int j=-radius;j<=radius;j++)
        for(int i=-radius;i<=radius;i++)
        {
            int k=(y+j)*w+x+i;
            float r=Sqrt(i*i+j*j)/radius;
            if(r>=1)continue;
            float old=z[k];
            if(fill)
            {
                float blend=bridge?Ease((54-Abs(i))/18f)*Ease((radius-Abs(j))/55f):Ease((1-r)*3);
                if(bridge) blend*=Ease((1-r)*4);
                float dest=bridge?Lerp(z[(y-radius)*w+x],z[(y+radius)*w+x],.5f+.5f*j/radius):bank+.58f*N(i*.07f,j*.07f);
                z[k]=Lerp(z[k],dest,blend);
                albedo[k]=Lerp(albedo[k],bridge?95:124+14*N(i*.035f,j*.035f)+5*N(i*.25f,j*.25f),blend);
            }
            else
            {
                float detail=N((x+i)*.086f,(y+j)*.086f);
                float depression=Ease((.76f-r-.045f*detail)/.62f);
                float rim=Bell((r-.69f+.024f*detail)*9);
                z[k]=Max(-82,z[k]+radius*(.095f*rim-.31f*depression+.021f*detail)*Ease(5-5*r));
                albedo[k]=Math.Clamp(albedo[k]+(22*rim-35*depression+9*detail)*Ease(5-5*r),25,230);
            }
            if(z[k]!=old)
            {
                change.Include(x+i,y+j);
                change.OldMin=Min(old,change.OldMin);
                change.OldMax=Max(old,change.OldMax);
            }
        }
        return change;
    }

    // 保留远景对已施工区的覆盖方式。近景按各个光位实际变动的像素判定失效。
    private void Refresh(int x,int y,int r,Change change)
    {
        if(cliffZ!=null)
        {
            // 坑壁法线最远读取 12 像素外的物理高程。旧坑壁和新坑壁都要覆盖。
            change.Left-=12;change.Top-=12;
            change.Right+=12;change.Bottom+=12;
            (change.OldMin,change.OldMax)=Detail.ReliefBounds(change.Left,change.Top,change.Right,change.Bottom);
            SculptScarps(change.Left,change.Top,change.Right+1,change.Bottom+1);
        }
        int range=r+92;
        var regions=new Change[3];
        System.Threading.Tasks.Parallel.For(0,3,workers,mode=>regions[mode]=RefreshLight(x,y,range,mode,change));
        Detail.MarkChanged(x,(y-Padding)/2,range+28);
        for(int mode=0;mode<3;mode++)
        {
            var a=regions[mode];
            // 覆盖三次插值、相邻法线和锐化采样。旧高程也参与投影，避免坑沿残影。
            var zRange=Detail.ReliefBounds(a.Left-8,a.Top-8,a.Right+8,a.Bottom+8,a.OldMin,a.OldMax);
            int top=(int)Floor(.5f*(a.Top-Padding)-.76f*zRange.Max)-8;
            int bottom=(int)Ceiling(.5f*(a.Bottom-Padding)-.76f*zRange.Min)+8;
            Detail.Dirty(a.Left-8,top,a.Right+8,bottom,mode);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private Change RefreshLight(int x,int y,int range,int mode,Change change)
    {
        var z=cliffZ??this.z;
        int left=Math.Max(0,x-range),right=Math.Min(w-1,x+range);
        int low=Math.Max(0,left-280),high=Math.Min(w-1,right+280);
        int bottom=Math.Min(h-1,y+range),dir=mode==1?-1:1;
        float slope=mode switch{1=>.79f,2=>3.45f,_=>1.22f};
        float exp=mode switch{1=>.87f,2=>1.09f,_=>1};
        var flux=Detail.Flux[mode];
        var horizon=new float[w];Array.Fill(horizon,-1000);
        for(int j=Math.Max(0,y-range-140);j<=bottom;j++)
        for(int i=dir==1?high:low;i>=low&&i<=high;i-=dir)
        {
            int prev=i-2*dir,k=j*w+i;
            float top=(uint)prev<w?horizon[prev]-slope:z[k];
            horizon[i]=Max(top,z[k]);
            if(i<left||i>right||j<y-range)continue;
            byte value=(byte)Math.Clamp(RockAlbedo(k)*exp*(1-.89f*Sat((top-z[k])*1.8f)),0,255);
            if(flux[k]==value)continue;
            flux[k]=value;
            change.Include(i,j);
        }
        return change;
    }
}
#endif
