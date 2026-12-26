#if NEX_BETA
using System;
using static System.MathF;
using V=System.Numerics.Vector3;

namespace Nex.App;

internal sealed partial class CivicMesh
{
    void RingRail(float x,float y,float z,float r,float rise,int count,int paint)
    {
        V P(int j,float t)=>new(x+r*Cos(j*Tau/count),y+r*Sin(j*Tau/count),z+t);
        for(int j=0;j<count;j++)
        {
            Beam(P(j,0),P(j,rise),.144f,paint);
            Beam(P(j,rise),P(j+1,rise),.168f,paint);
            Beam(P(j,rise*.46f),P(j+1,rise*.46f),.115f,paint);
        }
    }

    void StreetKiosk()
    {
        float x=W/2,y=H/2;
        if(plan.Id=="CASTRT05")
        {
            const int green=0x314c48;
            Box(2,8,0,26,13,.38f,0x9b998d,Stone);
            Sheet(new(2,9,.42f),V.UnitX*26,V.UnitZ*15.6f,0x6d8984,Glass);
            Sheet(new(2,9,.42f),V.UnitY*9.6f,V.UnitZ*15.6f,0x527274,Glass);
            for(int j=0;j<4;j++)Box(2+j*8.46f,8.63f,.4f,.57f,.79f,15.88f,green,Metal);
            for(int j=0;j<3;j++)Box(2,9,1.13f+j*6.25f,26,.58f,.42f,green,Metal);
            TimberSeat(12.78f,13.25f,.43f,false,false);
            Box(25.85f,9,.35f,.63f,10.51f,15.71f,green,Metal);
            Box(26.45f,9.67f,2,.14f,9.11f,12.72f,0xb3af91,Metal);
            for(int k=0;k<6;k++)
                Box(26.61f,10.1f,4.26f+k*1.52f,.09f,4.16f+R()*3.4f,.27f,0x614e3c,Metal);
            Box(26.6f,10,12.4f,.15f,8.55f,1.86f,0x7c412c,Metal);
            V P(int a,int b)=>new(.68f+28.64f*a,6.3f+1.51f*b,16.16f+1.76f*Sin(PI*b/10));
            for(int j=0;j<10;j++)
            {
                Poly(P(0,j),P(1,j),P(1,j+1),P(0,j+1),0x59716e,CladdingMetal);
                Beam(P(1,j),P(1,j+1),.37f,green);Beam(P(0,j),P(0,j+1),.37f,green);
            }
            Beam(P(0,10),P(1,10),.51f,green);
            Tube(4.6f,22.43f,.1f,.29f,.21f,21.34f,Steel,8);
            Box(2.31f,22.12f,17.09f,4.57f,.63f,4.31f,0x9b5033,Metal);
            Box(2.96f,22.79f,18.34f,3.17f,.14f,1.72f,0xdfd1b2,Metal);
            return;
        }
        bool castIron=plan.Id=="CAPARS07";
        float side=castIron?7.68f:8.27f,high=castIron?18.26f:16.98f;
        int paint=castIron?0x922d26:0x526572;
        x-=side/2;y-=side/2;
        Box(x-.28f,y-.28f,0,side+.56f,side+.56f,.69f,0x544e47,Metal);
        Box(x,y,.69f,side,side,2.12f,paint,Metal);
        Box(x+.4f,y+.4f,2.81f,side-.8f,side-.8f,high-5.19f,0x34535a,ShopGlass);
        for(int j=0;j<4;j++)Box(x+(j%2)*(side-.68f),y+(j/2)*(side-.68f),2.78f,.68f,.68f,high-3,paint,Metal);
        for(int i=1;i<3;i++)
        {
            Box(x+i*side/3,y+side-.34f,2.76f,.24f,.41f,high-5.11f,paint,Metal);
            Box(x+side-.34f,y+i*side/3,2.76f,.41f,.24f,high-5.11f,paint,Metal);
        }
        for(int i=1;i<7;i++)
        {
            float z=2.81f+(high-5.1f)*i/7;
            Box(x,y+side-.34f,z,side,.47f,.21f,paint,Metal);
            Box(x+side-.34f,y,z,.47f,side,.21f,paint,Metal);
        }
        Box(x-.15f,y-.15f,high-2.37f,side+.3f,side+.3f,2.64f,paint,Metal);
        Box(x+.49f,y+side+.15f,high-1.93f,side-.98f,.18f,1.65f,0xc9bda1,Light);
        Box(x+side+.15f,y+.49f,high-1.93f,.18f,side-.98f,1.65f,0xc9bda1,Light);
        for(int i=0;i<7;i++)
        {
            float u=.97f+.79f*i;
            Box(x+u,y+side+.36f,high-1.68f,.43f,.08f,1.12f,0x50382a,Metal);
            Box(x+side+.36f,y+u,high-1.68f,.08f,.43f,1.12f,0x50382a,Metal);
        }
        Box(x-.44f,y-.44f,high,side+.88f,side+.88f,.65f,paint,Metal);
        if(castIron)
            for(int i=0;i<5;i++)Box(x+i*.57f,y+i*.57f,high+.63f+.33f*i,side-i*1.14f,side-i*1.14f,.36f,paint,Metal);
    }

    void FountainCourt()
    {
        float x=W*.5f,y=H*.5f,r=Min(x,y);
        if(plan.Id=="CARUS07")
        {
            Tube(x,y,0,12.2f,12.2f,.84f,0xb8ac94,32,Stone);
            Tube(x,y,.82f,11.63f,11.63f,3.17f,0x9d856a,32,Stone);
            Tube(x,y,3.98f,12.11f,12.11f,.73f,0xc3ae8f,32,Stone);
            Tube(x,y,4.7f,10.81f,10.81f,.16f,0x706858,32,Stone);
            for(int i=0;i<8;i++)Box(x-3.66f,y+7+i,.06f,7.32f,1.12f,(8-i)*.59f,Concrete,Stone);
            RingRail(x,y,4.84f,10.61f,1.95f,32,0x65533f);
            return;
        }
        int rock=0xafa897;
        Tube(x,y,0,r*.918f,r*.918f,.61f,0x898479,48,Stone);
        Tube(x,y,.61f,r*.85f,r*.84f,1.67f,rock,48,Stone);
        Tube(x,y,2.26f,r*.86f,r*.86f,.51f,0xc0b6a1,48,Stone);
        Tube(x,y,2.76f,r*.794f,r*.794f,.12f,0x547674,48,Water);
        for(int i=0;i<32;i++)
        {
            V P(float a,float f)=>new(x+Cos(a)*r*f,y+Sin(a)*r*f,2.8f);
            Beam(P(Tau*i/32,.798f),P(Tau*i/32,.856f),.106f,0x786e61);
        }
        Tube(x,y,2.79f,6.32f,5.73f,1.31f,rock,24,Stone);
        for(int i=0;i<2;i++)
        {
            float z=4+i*7;
            Tube(x,y,z,4-i,2-i*.48f,5,rock,24,Stone);
            Tube(x,y,z+5,2,9.5f-i*3,1.56f,0x98937f,32,Stone);
            Tube(x,y,z+6.56f,9.5f-i*3,9.5f-i*3,.52f,rock,32,Stone);
            Tube(x,y,z+7.07f,9-i*3,9-i*3,.19f,0x63817e,32,Water);
        }
        Tube(x,y,18.14f,2.21f,.82f,4.66f,0x6e7265,16,Stone);
        for(int j=0;j<16;j++)
        {
            float a=j*Tau/16,reach=r*(.58f+.108f*R()),high=6+7*R();
            V P(float u)=>new(x+u*reach*Cos(a),y+u*reach*Sin(a),22.77f+(high-(high+19.82f)*u)*u);
            for(int i=0;i<14;i++)Beam(P(i/14f),P((i+1)/14f),.13f,0xb8c3b5);
            V spot=P(1);
            Tube(spot.X,spot.Y,2.91f,.77f,.23f,.34f,0xa6b5a7,8,Water);
        }
    }

    void FillingStation()
    {
        bool old=plan.Id=="CAGAS01";
        int paint=old?0x81663c:Number==82?0x426963:0x8c4331;
        float w=W-19.61f,d=H*(old?.247f:.31f);
        float main=old?.73f:.89f;
        Block(5.23f,4.3f,0,w*main,d,1,15.31f,0xc1b9a6,"Store");
        Terrace(5.23f,4.3f,15.67f,w*main,d,0x867765);
        float y=H*.62f;
        int n=W>104?3:2;
        float depth=old?16.17f:20.51f,z=old?18.63f:20.71f;
        for(int i=0;i<n;i++)
        {
            float a=W*.5f+(i-(n-1)*.5f)*w/n;
            Box(a-3.28f,y-depth*.39f,0,6.56f,depth*.78f,.62f,0x98958b,Stone);
            Box(a-1.21f,y-1.3f,.64f,2.42f,2.6f,z-.63f,0xc0beb1,Metal);
            Box(a-1.3f,y-1.39f,.61f,2.6f,2.78f,3.81f,paint,Metal);
            for(int j=-1;j<=1;j+=2)
            {
                float b=y+j*depth*.317f;
                Box(a-1.72f,b-1.41f,.62f,3.44f,2.82f,3.42f,paint,Metal);
                Box(a-1.93f,b-1.66f,4.03f,3.86f,3.32f,3.31f,0xcdc3b3,Metal);
                Box(a-1.44f,b+1.66f,5.1f,2.88f,.14f,1.31f,Dark,Glass);
                Box(a+1.95f,b-1.15f,5.13f,.11f,2.3f,1.26f,Dark,Glass);
                for(int k=-1;k<=1;k+=2)
                {
                    Beam(new(a+1.89f*k,b,6.31f),new(a+2.48f*k,b+.2f,1.78f),.14f,Dark);
                    Beam(new(a+2.48f*k,b+.2f,1.78f),new(a+1.76f*k,b+.77f,4.25f),.14f,Dark);
                    Tube(a+2.47f*k,y+j*depth*.43f,0,.39f,.38f,3.07f,0xb39752,8);
                }
            }
        }
        Box(8,y-depth*.5f,z,W-16,depth,1.35f,0x898980,Metal);
        Box(7.33f,y-depth*.5f-.67f,z+1.27f,W-14.66f,depth+1.34f,1.96f,paint,Metal,0xb5b4aa);
        Box(7.17f,y-depth*.5f-.83f,z+2.72f,W-14.34f,depth+1.66f,.31f,Trim,Metal);
        for(float a=10;a<W-10;a+=6.03f)Box(a,y-depth*.5f+.39f,z+3.23f,.24f,depth-.78f,.22f,0xa8a69a,Metal);
        for(int i=0;i<n;i++)
        {
            float a=W*.5f+(i-(n-1)*.5f)*w/n;
            float b=y+depth*.5f+.69f;
            Box(a-4.51f,b,z+1.34f,9.02f,.39f,1.75f,Shade(paint,.64f),Metal);
            for(int j=0;j<=i;j++)Box(a-.93f*(i+.5f)+j*1.86f,b+.37f,z+1.55f,.93f,.17f,1.34f,Trim,Light);
        }
        float sx=W-6.5f,sy=H-11.46f;
        Tube(sx,sy,.05f,.81f,.63f,24.72f,0x6d6f67,10);
        Box(sx-5,sy-1,13.32f,10,2,12.64f,paint,Metal);
        for(int i=0;i<3;i++)
        {
            Box(sx-4.37f,sy+1,14+i*2.16f,8.74f,.24f,1.74f,0x292d28,Metal);
            for(int j=0;j<4;j++)Box(sx-.53f+j*1.13f,sy+1.26f,14.28f+i*2.16f,.71f,.14f,1.14f,0xc4bb93,Light);
        }
        Box(sx-3.82f,sy+1,21.22f,7.64f,.3f,2.31f,0xd0c0a4,Light);
        Planter(4,H-7.44f,0,16,4.82f,1.06f);
    }

    void GrainStorage(int floors)
    {
        int n=Number==56?3:W>38?2:1;
        int rows=Number==56?2:1;
        float pitch=W/(n+.22f),depth=H/(rows+.17f);
        float r=Min(pitch,depth)*.461f;
        float roof=12.26f*floors;
        int metal=Number==87?0x91978e:Number==56?0x9d9a8f:0xacaaa0;
        for(int j=0;j<rows;j++)for(int i=0;i<n;i++)
        {
            float a=W*.5f+(i-(n-1)*.5f)*pitch,b=H*.5f+(j-(rows-1)*.5f)*depth;
            Tube(a,b,0,r+.58f,r+.47f,1.73f,Concrete,32,Stone);
            Tube(a,b,1.73f,r,r,roof-1.73f,Shade(metal,.9f+.14f*R()),36,Ribbed);
            for(float z=3.57f;z<roof;z+=3.12f)
                Tube(a,b,z,r+.17f,r+.17f,.32f,0x7c817c,36);
            Tube(a,b,roof,r+.43f,1.89f,r*.46f,0x777c7c,36,Metal);
            float high=roof+r*.46f;
            for(int k=0;k<12;k++)
            {
                float c=Cos(k*Tau/12),s=Sin(k*Tau/12);
                Beam(new(a+c*(r+.43f),b+s*(r+.43f),roof),new(a+1.89f*c,b+1.89f*s,high),.145f,0x858780);
            }
            Tube(a,b,high,1.89f,1.85f,1.34f,0x676964,16);
            Ladder(a-1.07f,b+r+.58f,1.16f,roof+.76f,false);
            Box(a+2.71f,b+r-.66f,1.73f,2.28f,1.06f,5.92f,Dark,Metal);
            Box(a+2.32f,b+r-.92f,7.61f,3.04f,1.87f,.39f,Steel,Metal);
            for(int k=0;k<2;k++)
                Beam(new(a-1.1f+k*2.17f,b+r+.58f,roof+1.87f),new(a-1.1f+k*2.17f,b,high+1.93f),.22f,Steel);
        }
        if(n==1)return;
        float top=roof+r*.46f+1.27f;
        float run=(n-1)*pitch,cx=W*.5f,cy=H*.5f;
        Box(cx-run*.5f-1.97f,cy-1.49f,top,run+3.94f,2.98f,1.33f,0x6e726c,Metal);
        for(int k=0;k<=n*4;k++)
        {
            float a=cx-run*.5f+run*k/(n*4);
            Box(a,cy+1.49f,top,.24f,.24f,3.4f,Steel,Metal);
        }
        Box(cx-run*.5f,cy+1.51f,top+3.39f,run,.26f,.21f,Steel,Metal);
        Box(cx-1.89f,cy-2.31f,0,3.78f,4.62f,top+6.3f,0x7e7770,Ribbed);
        if(rows>1)
            for(int i=0;i<n;i++)Box(cx+(i-1)*pitch-1.2f,cy-depth*.5f,top,2.4f,depth,1.31f,0x827a71,Metal);
    }

    void MunicipalTank(int floors)
    {
        float x=W*.5f,y=H*.5f,r=Min(W,H)*(Number==84?.294f:.347f);
        float t=floors*12.6f,h=t*.59f;
        int girder=0x575954;
        bool coastal=plan.Id=="CASANF15";
        int wallColor=coastal?0xb3b0a0:Number==84?0x718382:0x90897b;
        int n=Number==84?8:6;
        V Leg(int i,float z)
        {
            float radius=r*(.94f-.19f*z/h),a=Tau*i/n+.26f;
            return new(x+radius*Cos(a),y+radius*Sin(a),z);
        }
        Tube(x,y,0,r*.16f,r*.154f,h+3,0x6c6960,12);
        for(int k=0;k<n;k++)
        {
            var p=Leg(k,0);
            Box(p.X-1.32f,p.Y-1.32f,0,2.64f,2.64f,1.55f,Concrete,Stone);
            Beam(Leg(k,1.54f),Leg(k,h),.62f,girder);
            for(int j=0;j<3;j++)
            {
                float a=h*j/3+.97f,b=h*(j+1)/3;
                Beam(Leg(k,b),Leg(k+1,b),.42f,girder);
                Beam(Leg(k,a),Leg(k+1,b),.19f,0x696258);
                Beam(Leg(k+1,a),Leg(k,b),.19f,0x5a544c);
            }
        }
        Tube(x,y,h-4,r*.26f,r*.81f,4.44f,0x766e5d,28);
        Tube(x,y,h,r*.81f,r,2.74f,wallColor,28);
        float cap=h+2.69f,depth=Max(11.3f,t*.293f);
        Tube(x,y,cap,r,r,depth,wallColor,32,Number==84?Metal:Timber);
        for(int i=0;i<4;i++)Tube(x,y,cap+.53f+(depth-1)*i/3,r+.24f,r+.24f,.37f,girder,32);
        Tube(x,y,cap-.44f,r+1.57f,r+1.57f,.64f,0x696a60,32);
        RingRail(x,y,cap+.12f,r+1.37f,3.28f,24,girder);
        Tube(x,y,cap+depth,r+.49f,r*.22f,r*.48f,coastal?0x777669:0x6e635b,32,Ribbed);
        Flue(x,y,cap+depth+r*.48f,.91f,1.81f,Steel);
        Ladder(x-1.29f,y+r+1.07f,.54f,cap+depth+1.26f,false);
    }

    void HarbourLight(int floors)
    {
        bool wide=Number==90,rock=plan.Id=="CASANF16";
        float x=W*(wide?.68f:.52f),y=H*.46f;
        float z=10.17f*floors,r=Min(W,H)*(rock?.151f:.202f),r2=r*.62f;
        int red=wide?0x874635:0x944037,iron=0x333d3c;
        Tube(x,y,0,r+1.59f,r+.74f,3.11f,0x8e8574,24,Stone);
        const int courses=14;
        for(int j=0;j<courses;j++)
        {
            float u=j/(float)courses,v=(j+1f)/courses;
            float a=3+u*(z-3),b=3+v*(z-3);
            int color=rock?0xc5c0ae:Number==83?(j is >=8 and <=10?0x3f5358:0xb9b3a9)
                :wide?(j>=4 && j<11?red:0xc7c0b0):(j%6>=3?red:0xc3beae);
            float radius=float.Lerp(r,r2,u);
            Tube(x,y,a,radius,float.Lerp(r,r2,v),b-a+.035f,Shade(color,.96f+R()*.055f),28,rock?Stone:Plaster);
            if(j%3!=1)continue;
            if(j%2==0)
            {
                Box(x+radius-.34f,y-1.28f,a,.56f,2.56f,4.35f,0x303837,Glass);
                Box(x+radius-.49f,y-1.59f,a-.13f,.92f,3.18f,.42f,Concrete,Stone);
            }
            else
            {
                Box(x-1.28f,y+radius-.34f,a,2.56f,.56f,4.35f,0x303837,Glass);
                Box(x-1.59f,y+radius-.49f,a-.13f,3.18f,.92f,.42f,Concrete,Stone);
            }
        }
        Tube(x,y,z-.37f,r2+.4f,r2+2.12f,2.17f,0x78746c,28,Stone);
        Tube(x,y,z+1.68f,r2+2.79f,r2+2.79f,1.15f,iron,28);
        RingRail(x,y,z+2.83f,r2+2.39f,3.41f,22,iron);
        Tube(x,y,z+2.89f,r2*.84f,r2*.84f,2.24f,iron,16);
        Tube(x,y,z+5.1f,r2*.79f,r2*.8f,6.63f,0xb2ac8f,12,Glass);
        for(int j=0;j<12;j++)
        {
            float a=Cos(j*Tau/12),b=Sin(j*Tau/12);
            Tube(x+r2*.8f*a,y+r2*.8f*b,z+5,.24f,.24f,6.77f,iron,6);
            if(j==2 || j==3)Tube(x+r2*.74f*a,y+r2*.74f*b,z+6.12f,1.05f,.98f,3.45f,0xe2c991,8,Light);
        }
        Tube(x,y,z+11.67f,r2+.73f,.64f,5.89f,wide?red:0x405051,18,Copper);
        Tube(x,y,z+17.21f,.42f,.16f,4.88f,Steel,8);
        Ladder(x-.93f,y+r+.91f,.4f,7,false);
        float a0=wide?4:6,b0=wide?12:H-23,w=wide?29:W*.67f,h=wide?32:19;
        Block(a0,b0,0,w,h,1,11.97f,0xc3bba9,"House");
        Hip(a0-.58f,b0-.36f,12.53f,w+1.16f,h+.72f,6.49f,rock?0x5a6464:0x93583d,true,rock?Roof:Clay);
        Chimney(a0+.74f*w,b0+.38f*h,14.55f,5.83f,1);
    }
}
#endif
