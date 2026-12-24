#if NEX_BETA
using System;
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
        Terrace(855,-432,152); Terrace(465,-381,168); Terrace(-1010,-120,129); Terrace(1190,-324,164);
        Terrace(-100,784,131);Terrace(-1125,-1100,200);
        void Terrace(int x,int y,int r){
            float mean=z[(oy+y)*w+ox+x];
            for(int b=-r;b<=r;b++)for(int a=-r;a<=r;a++){
                int k=(oy+y+b)*w+ox+x+a;
                z[k]=Lerp(z[k],mean+N(a*.11f,b*.11f)*.4f,Ease((r-Sqrt(a*a+b*b))/(r*.54f)));
            }
        }
    }

    public void Cut(float u,float v,int radius,bool fill,bool bridge=false)
    {
        int x=ox+(int)Round(u),y=oy+(int)Round(v);
        if(x<radius+2 || x>=w-radius-2 || y<radius+2 || y>=h-radius-2)return;
        float bank=0;
        for(int n=0;n<12;n++)bank+=z[(y+(int)(Sin(n*PI/6)*radius*.9f))*w+x+(int)(Cos(n*PI/6)*radius*.9f)]/12;
        for(int j=-radius;j<=radius;j++)
        for(int i=-radius;i<=radius;i++)
        {
            int k=(y+j)*w+x+i;
            float r=Sqrt(i*i+j*j)/radius;
            if(r>=1)continue;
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
        }
        Surface.Sample(z,w,h,ox,oy);
        Refresh(x,y,radius);
    }

    // 仅更新施工或冲击区及其阴影。其他缓存块继续使用原贴图。
    private void Refresh(int x,int y,int r)
    {
        int range=r+92;
        int left=Math.Max(0,x-range),right=Math.Min(w-1,x+range);
        for(int mode=0;mode<3;mode++)
        {
            int dir=mode==1?-1:1;
            float slope=mode switch{1=>.79f,2=>3.45f,_=>1.22f};
            float exp=mode switch{1=>.87f,2=>1.09f,_=>1};
            var horizon=new float[w];Array.Fill(horizon,-1000);
            for(int j=Math.Max(0,y-range-140);j<=Math.Min(h-1,y+range);j++)
            for(int i=dir==1?Math.Min(w-1,right+280):Math.Max(0,left-280);dir==1?i>=Math.Max(0,left-280):i<=Math.Min(w-1,right+280);i-=dir)
            {
                int prev=i-2*dir,k=j*w+i;
                float top=(uint)prev<w?horizon[prev]-slope:z[k];
                horizon[i]=Max(top,z[k]);
                if(i>=left&&i<=right&&j>=y-range)
                    Detail.Flux[mode][k]=(byte)Math.Clamp(albedo[k]*exp*(1-.89f*Sat((top-z[k])*1.8f)),0,255);
            }
        }
        Detail.Dirty(x,(y-Padding)/2,range+28);
    }
}
#endif
