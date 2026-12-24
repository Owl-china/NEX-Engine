#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;
namespace Nex.App;

internal sealed partial class Bathymetry
{
    private static readonly Vector3[] Mesas=[new(-11,-3,4.9f),new(1,3,6.9f),new(12,-5,3.46f),new(-7,13,2.94f),new(12,12,1.9f)];
    internal static readonly Vector3[] Wells=[new(-9,6,3.7f),new(-2,-3,6.08f),new(9,5,5.21f),new(12,-7,2.01f),new(-13,-3,1.6f),new(-2,12,1.29f)];
    internal static float Stream(float x)=>-.49f*x+2.65f*Sin(.41f*x)+1.3f*Sin(.16f*x);
    private Rock Frontier(float x,float y,int stage,float a,float b,float f,float n)
    {
        float X=x+.71f*a+.24f*b+.072f*f,Y=y+.55f*a-.32f*b+.091f*f;
        float r=Norm(X,Y),theta=Atan2(Y,X);
        float u=X+.36f*Y,v=Y-.41f*X;
        float micro=.132f*f+.049f*n,grain=.53f*f+.51f*n+.1f*b;
        float l=.42f+.13f*a,h=-1.54f+.72f*a+.31f*b+micro,t=0;
        float chip=Cells(x*1.64f+.43f*b,y*1.68f+.21f*a,out float id,false);
        float gravel=chip*.21f+.23f*id;
        switch(stage)
        {
            case 12: // 翘起的薄层海脊
            {
                float seam=(v+1.47f*Sin(u*.21f)+.71f*Sin(u*.5f)+a)*.293f;
                float fan=seam-Floor(seam);
                float edge=S((1-fan)*9);
                float thrust=S((20-Abs(u+.42f*v+5.7f*Sin(v*.62f)))*.094f)*S((18-Abs(v))*.146f);
                float stone=(1.17f+4.87f*fan*fan*edge+.58f*b)*thrust;
                h+=stone*(.84f+.27f*Sin(v*1.83f+u*.19f))+.13f*gravel;
                t=Sat((fan-.71f)*3.41f)*edge*thrust;
                l+=.23f*thrust-.16f*S((.16f-fan)*7);
                break;
            }
            case 13: // 海蚀台地
            {
                h=-2.79f+.34f*a+.12f*b+.06f*f;l-=.07f;
                foreach(var p in Mesas)
                {
                    float d=Norm((X-p.X)*.91f,Y-p.Y)-p.Z+.4f*a+.22f*f;
                    float bank=S((5.53f-d)*.16f);
                    float face=1.61f*S((3-d)*1.63f)+2.11f*S((1.26f-d)*1.95f)+1.39f*S((.1f-d)*2.66f);
                    h=Max(h,-2.79f+.34f*a+.12f*b+.06f*f+bank*(.82f+.054f*f)+face*(.86f+.047f*p.Z)+S(-d)*(.13f*b-.32f*a));
                    l+=.37f*bank;
                    t=Max(t,S((.29f-Abs(d-.1f)) * 8)+.65f*S((.25f-Abs(d-1.36f))*4)+.42f*S((.18f-Abs(d-3))*6));
                }
                break;
            }
            case 14: // 岩溶石林
            {
                float cluster=Cells(x*.28f+.088f*b,y*.27f+.069f*b,out float rand,false);
                float islands=S((21-r)*.11f)*S((Abs(v+3*Sin(.3f*u))-1)*.29f);
                float top=S((cluster-.23f+.042f*f)*3.9f)*islands;
                float rise=(5.34f+2.24f*rand+1.31f*a)*top;
                h+=rise+.65f*gravel+islands*1.49f*cluster;
                l+=.32f*top-.076f*(1-islands);t=S((rise-3)*.31f)*S((.38f-a)*1.62f);
                break;
            }
            case 15: // 同心螺旋化石，外壳的隔壁与断口
            {
                float xx=(x+.28f*a+.11f*b)*.82f,yy=y+.27f*x+.19f*a+.08f*b;
                float rad=Norm(xx,yy),phi=Atan2(yy,xx);
                float phase=Log(Max(.16f,rad))/.222f-phi-1.1f;
                float arc=.5f+.5f*Cos(phase),width=1.46f*arc;
                float cut=S((13.61f-rad+.81f*a+1.8f*Sin(phi+.71f))*1.21f)*S((rad-.23f)*2);
                float buried=S(.61f+.38f*a+.23f*b+.063f*f-.38f*Cos(phi*2))*S((rad-5)*.24f);
                float crack=S((.35f-Abs(xx+.63f*yy-3.1f+.18f*b+.07f*f))*3);
                cut*=1-.82f*buried;
                cut*=1-.83f*crack;
                float fluting=Abs(Sin(18*phi+1.69f*Sin(phase)+.16f*b));
                float strut=S((.42f-fluting)*3.2f);
                h=float.Lerp(h,-1.21f+.19f*a+.059f*f+.028f*n+(1.18f+.21f*rad)*Pow(arc,.76f)+strut*.26f*arc,cut);
                t=cut*Sat(.23f+width*.35f+strut*.38f+.15f*b);
                l+=cut*(.18f*arc-.17f);
                break;
            }
            case 16: // 放射晶簇
            case 19: // 冰针下沉带
            {
                bool ice=stage==19;
                float band=ice?Min(Abs(v+1.91f*Sin(.41f*u)),Abs(v+9-.41f*u+1.79f*Sin(.3f*u))*1.46f):Abs(r-8.32f);
                if(ice)
                {
                    float ridge=S((5.66f-band)*.184f)*S((23-r)*.17f);
                    float p=Cells(1.26f*x+.54f*Sin(.6f*y),.69f*y+.08f*b,out float z,false);
                    float needle=Pow(Sat(1.13f*p),1.61f)*S((3.59f-band)*.55f)*S(.59f+.87f*a);
                    h=-1.76f+.23f*b+.19f*a+.049f*f+.014f*n+ridge*(1.86f+.39f*gravel)+needle*(6.45f+3.64f*z);
                    l=.53f+.086f*a+.084f*b;
                    t=Sat(.38f*ridge+1.34f*needle+.084f*f+.26f*S((.46f-band)*2.67f));
                    break;
                }
                float patch=S((6.82f-band)*.23f)*S((22-r)*.16f);
                float c=Cells(x*(ice?.89f:.58f)+.032f*b,y*(ice?.9f:.57f)+.032f*f,out float k,true);
                float facet=S((c-.18f+.048f*b)*2.24f);
                float spike=patch*facet*(ice?6.86f:7.24f)*(.58f+.45f*k+.22f*a);
                h=h*(1-.41f*facet*patch)+spike+patch*1.13f+gravel*.47f;
                if(!ice)h-=4.71f*S((6.14f-r)*.33f);
                t=patch*Sat(.13f+.8f*facet+.21f*k+.12f*f);
                l+=ice?.08f:-.08f;
                break;
            }
            case 17: // 硫黄沉积和热水孔
            case 25: // 陷落井群
            {
                bool pit=stage==25;
                float d=45;
                foreach(var p in Wells)
                    d=Min(d,Norm((X-p.X)*.89f,Y-p.Y)-p.Z*(pit?.92f:.64f));
                if(pit)
                {
                    h+=1.6f*S((3.74f-Abs(d-.54f))*.29f)-8.12f*S((.42f-d)*.78f)+gravel*.41f;
                    l+=.15f*S((3-d)*.39f)-.48f*S(-d);
                    t=S((.43f-Abs(d-.69f))*2.5f)*Sat(.51f+b);
                }
                else
                {
                    float rim=S((5.73f-Abs(d))* .19f);
                    float shell=Abs(Sin(d*3.87f+.56f*a+.32f*f));
                    h+=rim*(1.84f+.46f*shell+.21f*gravel)-2.96f*S((.08f-d)*2.49f);
                    t=Sat(rim*(.32f+.46f*shell+.21f*f)+.46f*S((1.18f-Abs(d))*.91f))*S((d+.12f)*5);
                    l+=.15f*rim-.34f*S(-d);
                }
                break;
            }
            case 18: // 分流熔岩与冷凝浮壳
            {
                float delta=Y-Stream(X),branch=Y-2.7f*Sin(.45f*X)-.88f*X-1;
                float d=BlendMin(Abs(delta)-1.99f,Abs(branch)-1.03f,1.43f);
                float bank=S((d+.22f)*1.69f);
                float crust=Cells(x*1.01f+.29f*b,y*.94f+.31f*a,out float q,false);
                h=float.Lerp(-1.56f+.04f*f+.035f*crust,-.98f+.23f*b+.36f*chip+.15f*id+micro+S((d-.36f)*.21f)*(1.66f*Abs(a)+.67f*b+.41f*chip),bank);
                l-=.142f;
                t=(1-bank)*Sat(.16f+.81f*S((.195f-crust+.078f*f)*7)+.26f*b+.19f*f+.36f*S((-d-1.07f)*2));
                break;
            }
            case 20: // 海扇沿两侧岩架生长
            case 22: // 鞭林与流沟
            {
                float line=stage==20?Y+.37f*X+1.63f*Sin(.44f*X):v-.9f*Sin(.83f*u);
                float ridge=stage==20?Abs(line)-3.4f:Abs(line)-1.7f;
                float shelf=S(ridge*.33f);
                h+=(stage==20?2.47f:1.04f)*shelf+gravel*.61f+.64f*Sin(u*.41f)*shelf;
                l+=.08f*shelf-.17f*(1-shelf);
                t=shelf*Sat(.3f+.65f*b+.24f*f);
                break;
            }
            case 21: // 叠伞菌礁
            {
                float substrate=-1.81f+.45f*a+.21f*b+micro;
                h=substrate;l=.26f+.05f*a;
                int gx=(int)Floor(x/6),gy=(int)Floor(y/5);
                for(int jj=gy-1;jj<=gy+1;jj++)
                for(int ii=gx-1;ii<=gx+1;ii++)
                {
                    int k=(ii&255)+(jj&255)*256;
                    float q=noise[k],cx=(ii+.5f)*6+2.29f*noise[(k+831)&65535],cy=(jj+.5f)*5+1.86f*noise[(k+521)&65535];
                    float extent=S((21-Norm(cx,cy))*.21f);
                    if(extent<.21f||q<-.71f)continue;
                    for(int tier=0;tier<3;tier++)
                    {
                        float direction=4.3f*q+2.47f*tier;
                        float dx=x-cx,dy=y-cy;
                        if(tier>0){dx-=2.28f*Cos(direction);dy-=2.31f*Sin(direction);}
                        if(Abs(dx)>4.1f||Abs(dy)>3.75f)continue;
                        float thetaM=Atan2(dy,dx);
                        float radius=(tier==0?2.42f+.71f*q:1.33f+.36f*Sin(direction))*extent;
                        float dist=Norm(dx,.99f*dy+.21f*dx)+.071f*b+.031f*f+.14f*Sin(4*thetaM+q)+.095f*Sin(7*thetaM);
                        float d=dist/radius;
                        if(d>1.19f)continue;
                        float lip=S((1.13f-d)*6.9f);
                        float fold=.49f+.39f*Sin(22*d+.37f*b)+.1f*Cos(38*thetaM);
                        float crown=1.17f+.84f*q-1.18f*tier+.78f*(1-d*d)+.082f*fold+.022f*n+.028f*f;
                        float z=float.Lerp(substrate,crown,lip);
                        if(z<=h)continue;
                        h=z;
                        l=.33f+.09f*b;
                        t=lip*(.44f+.37f*fold+.076f*f+.29f*S((d-.68f)*3.8f));
                    }
                }
                break;
            }
            case 23: // 暗海星沼
            {
                float shelf=F(.117f*X,.121f*Y)+.33f*b;
                float bank=S((shelf+.06f)*3.18f);
                h=float.Lerp(-2.44f+.018f*n,h+.49f*chip+.39f*f,bank);
                t=(1-bank)*S((shelf+1.06f)*.9f)*S((22-r)*.14f);
                l-=.17f;
                break;
            }
            case 24: // 交叉撕裂的海床
            {
                float fault=Abs(Y+.43f*X+1.41f*Sin(X*.33f)+a)-2.42f;
                float fork=Abs(X-.45f*Y+1.36f*Sin(Y*.45f)+b)-1.07f;
                float slit=Abs(v-10.2f+.71f*a)-.52f;
                float d=Min(Min(fault,fork),slit);
                h+=1.29f*S((5.2f-d)*.17f)+.41f*chip-.22f*Abs(f)-9.6f*S((.66f-d)*.87f);
                h+=.47f*Sin(.83f*u+.37f*Y)*S((d+.64f)*.8f);
                t=S((.68f-Abs(d-.81f))*1.73f)*S(.39f+.91f*b);
                l+=.08f-.3f*S(-d);
                break;
            }
            case 26: // 月牙沙丘和潮纹
            {
                float z=y+.39f*x+1.47f*Sin(.41f*x+.18f*y)+.47f*a+.109f*b;
                float dune=.5f+.5f*Sin(1.07f*z+.84f*Sin(.71f*z));
                float ripple=Sin(11*z+.34f*Sin(2.7f*x)+.26f*f);
                float erode=S((r-11+.96f*b)*.14f)*S(.59f+a);
                h=-1.53f+1.06f*Pow(dune,1.51f)+.016f*ripple+.015f*n+erode*(1.42f+.36f*gravel+.29f*b+.21f*f);
                l=.53f+.11f*a+.042f*ripple;t=(1-erode)*(.59f+.26f*dune+.16f*b);
                break;
            }
            default: // 环状撞击坑和中央回弹峰
            {
                float rho=r+.83f*Sin(3*theta)+.21f*Sin(7*theta)+.34f*b;
                float eject=Abs(Sin(21*theta+1.13f*a+.1f*rho));
                float ring=S((6.96f-Abs(rho-11.92f))*.15f);
                float peak=S((5.27f-r)*.21f);
                h+=ring*(3.81f+.62f*b+.13f*f+.66f*eject)+peak*(9.18f+1.99f*chip+1.61f*id)-3.8f*S((10.32f-rho)*.34f);
                t=peak*Sat(1-2.21f*chip+.52f*f)+.37f*ring*eject;
                l+=.09f*ring-.21f*S((9-rho)*.33f);
                break;
            }
        }
        h=float.Lerp(-2,h,S((30-Abs(y))*.108f));
        return new Rock{Height=h,Light=l,Heat=Sat(t),Metal=16,Grain=grain};
    }
}
#endif
