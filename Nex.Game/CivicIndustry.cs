#if NEX_BETA
using System;
using static System.MathF;
using V=System.Numerics.Vector3;

namespace Nex.App;

internal sealed partial class CivicMesh
{
    void Shed(float x,float y,float z,float w,float h,float height,int bays,int mode,int color)
    {
        float pitch=h/bays;
        byte material=mode==1?Ribbed:Brick;
        Box(x,y,z,w,h,height,color,material);
        int span=Math.Max(2,(int)(w/13));
        for(int k=0;k<span;k++)
        {
            float step=w/span,a=x+step*k;
            Box(a,y+h,z,.77f,.62f,height+.26f,Shade(color,1.1f),Brick);
            float bottom=Min(5.47f,height*.32f);
            Sheet(new(a+1.31f,y+h+.06f,z+bottom),V.UnitX*(step-2.26f),V.UnitZ*(height-bottom-2.37f),
                0x353b3a,Industrial);
            Box(a+.91f,y+h,z+bottom-.47f,step-1.57f,.69f,.47f,Concrete,Stone);
            Box(a+.91f,y+h,z+height-2.47f,step-1.64f,.61f,.39f,0x74736a,Metal);
            for(int j=0;j<2;j++)Box(a+1.54f+(j+1)*(step-2.26f)*.31f,y+h+.08f,z+bottom,
                .24f,.26f,height-bottom-2.34f,0x443e32,Metal);
        }
        float top=z+height;
        Box(x-.55f,y+h,top-.26f,w+1.1f,.98f,.69f,0x646661,Metal);
        for(int i=0;i<bays;i++)
        {
            float b=y+i*pitch;
            int steel=Shade(0x878883,.84f+R()*.27f);
            if(mode==1)Hip(x,b,top+.12f,w,pitch,Min(7.6f,pitch*.29f),steel,true,Ribbed);
            else
            {
                float lift=Min(9.41f,pitch*.46f);
                V a=new(x,b,top),c=new(x+w,b,top),d=new(0,pitch,0),offset=new(0,pitch*.8f,lift);
                Poly(a,c,c+offset,a+offset,steel,Ribbed);
                Poly(a+offset,c+offset,c+d,a+d,0x576260,Industrial);
                faces.Add(new(c,c+d,c+offset,Shade(color,.93f),Brick));
                Beam(a+offset,c+offset,.36f,0xb4afa1);
                for(float j=0;j<=w;j+=5.36f)
                    Beam(a+d+V.UnitX*j,a+offset+V.UnitX*j,.21f,0x9b9d96);
                if(i%2==0)Flue(x+w*.27f,b+pitch*.41f,top+lift*.46f,1.39f,3.17f,Steel);
            }
            float dock=Min(pitch*.68f,16.63f),level=Min(12.56f,height-.93f);
            float e=b+pitch*.5f-dock*.5f;
            Box(x+w,e,z,dock*.032f,dock,level,0x454644,Metal);
            Box(x+w+.58f,e+.43f,z+.28f,.29f,dock-.86f,level-.68f,0x8e9187,Ribbed);
            for(float v=.91f;v<level-.5f;v+=.8f)
                Box(x+w+.91f,e+.45f,z+v,.16f,dock-.91f,.11f,0x545757,Metal);
            Box(x+w,e-.72f,z+level,.98f,dock+1.44f,.42f,Steel,Metal);
            Box(x+w+.48f,e-.96f,z+level+.3f,4.11f,dock+1.92f,.44f,0x878b7c,Ribbed);
            Box(x+w,e-1,z,3.18f,dock+2,.76f,Concrete,ConcretePanel);
            for(int j=0;j<2;j++)
            {
                float y0=e+j*dock;
                Tube(x+w+3.1f,y0,z,.26f,.26f,3.01f,0xcb993f,7);
                Tube(x+w+3.1f,y0,z+1.66f,.28f,.28f,.71f,0x332f27,7);
            }
        }
    }

    void IndustrialLot(int f)
    {
        bool factory=style=="Works",lab=plan.Id is "CALAB" or "NXCV065";
        if(lab)
        {
            Block(3,3,0,W*.68f,H*.84f,f,12.65f,0xb5b1a6,"Hospital");
            Terrace(3,3,f*12.65f+.65f,W*.68f,H*.84f,Concrete);
            Block(W*.68f+3,7,0,W*.27f-4,H*.57f,2,13.27f,0x8c908d,"Terminal");
            Terrace(W*.68f+3,7,27.1f,W*.27f-4,H*.57f,Steel,true);
            float r=Min(10,W*.096f);
            Tube(W*.81f,H*.3f,27.48f,r,r,7.42f,Steel,16,Ribbed);
            Dome(W*.81f,H*.3f,34.86f,r,0xbac1bb);
            Planter(8,H-7,0,W*.19f,3.7f,1.64f);
            return;
        }
        int mode=Number switch{51=>1,52=>0,53=>1,55=>1,57=>0,58=>0,59=>0,60=>1,_=>variant%2};
        float x=3.15f,y=2.6f;
        float w=W-14.84f,h=H-(factory?H*.31f:13.4f);
        float top=factory?15.31f+f*3.45f:12.31f+f*3.49f;
        int bays=Math.Clamp((int)Round(h/(mode==1?31f:21f)),1,6);
        int material=mode==1?Pick([0x939991,0x7c8587,0xa8ab9e,0x988475]):Pick(Earth);
        Shed(x,y,0,w,h,top,bays,mode,material);
        if(factory)
        {
            float width=w*(.39f+.2f*seedV),depth=H-h-7.87f;
            int stories=variant%3==1?1:2;
            Block(x,y+h,0,width,depth,stories,11.67f,wall,"Works");
            Terrace(x,y+h,stories*11.67f+.57f,width,depth,0x938575);
            float a=x+width+6.6f,b=y+h+depth*.33f;
            int n=Number==52?2:1;
            for(int i=0;i<n && a+5+i*11.4f<W;i++)
            {
                float p=a+11.4f*i,r=3.11f+i*.48f,high=top+18+R()*24;
                Tube(p,b,0,r+1.37f,r+.86f,8.2f,0x817764,16,Brick);
                Tube(p,b,7.71f,r,r*.59f,high,0x965d49,20,Brick);
                for(int j=0;j<7;j++)
                {
                    float at=(j+.81f)/7,cap=r*(1-.41f*at)+.17f;
                    Tube(p,b,7.71f+high*at,cap,cap,.47f,0x494644,20);
                }
                Tube(p,b,high+7.69f,r*.61f,r*.61f,.32f,0x393634,18);
            }
            if(w-width>26)
            {
                float r=Min(6.1f,depth*.23f);
                Tube(x+w-7.61f,y+h+depth*.51f,0,r,r,top*.85f,0x949993,24,Rusted);
                Tube(x+w-7.61f,y+h+depth*.51f,top*.85f,r,.91f,2.73f,Steel,24);
            }
        }
        else
        {
            for(int i=0;i<Math.Min(4,(int)w/20);i++)
            {
                var a=x+4+i*20.41f;
                int c=Pick([0x815244,0x667671,0x6a7478,0x8e7855,0x4c6055]);
                Box(a,y+h+1.54f,0,18.42f,6.18f,5.6f,c,Ribbed);
                Box(a+18.43f,y+h+4.48f,.29f,.19f,.23f,5.17f,Steel,Metal);
                Box(a+.18f,y+h+7.73f,.43f,2.67f,.11f,1.39f,0xb5af9a);
            }
        }
    }

    void PassengerHall(int floors)
    {
        float x=3.85f,y=4.14f,w=W-8.5f,h=H*.64f;
        float high=floors*13.2f;
        bool railway=Number==89;
        Block(x,y,0,w,h,floors,13.2f,railway?0xa16e54:0x87918d,railway?"Loft":"Terminal");
        int vaults=Number==81?3:railway?0:1;
        float span=w/Math.Max(vaults,1);
        if(railway)
        {
            Hip(x,y,high+.68f,w,h,10.78f,0x606863,true,Ribbed);
            float a=x+w*.18f,b=y+h*.44f;
            Box(a,b,high+9,w*.64f,h*.12f,5.41f,0x4d5c5b,Industrial);
            Hip(a,b,high+14.35f,w*.64f,h*.12f,3.25f,0x7d8883,true,Metal);
            for(int k=0;k<2;k++)Chimney(x+w*(.06f+.855f*k),b,high+1,15.12f,3);
        }
        if(Number==81)
        {
            // The small observation room and a windsock sit above the end bay of the terminal.
            float a=x+w*.162f,b=y+h*.322f;
            Tube(a,b,high,5.82f,5.18f,30,Concrete,12,ConcretePanel);
            Tube(a,b,high+29.81f,5.71f,10.41f,3.63f,0x83847b,12,Metal);
            Tube(a,b,high+33.39f,10.38f,11.63f,7.22f,0x526870,12,Glass);
            Tube(a,b,high+40.56f,12.4f,12.31f,1.92f,0x9ca095,12);
            Antenna(a-3.22f,b,high+42.43f,12.6f);
            Tube(a+4.42f,b,high+42.41f,.23f,.21f,8.71f,Steel,8);
            for(int k=0;k<4;k++)
                Beam(new(a+4.42f+k*1.81f,b,high+50.91f-k*.42f),
                    new(a+4.42f+(k+1)*1.81f,b,high+50.91f-(k+1)*.42f),
                    .85f-k*.11f,k%2==0?0xae522d:Trim);
        }
        for(int j=0;j<vaults;j++)
        {
            float a=x+j*span;
            V RoofPoint(int k,float b)
            {
                float u=k/24f;
                return new(a+u*span,b,high+.2f+Sin(PI*u)*Min(11,span*.24f));
            }
            for(int k=0;k<24;k++)
            {
                byte finish=k is 11 or 12?Skylight:Ribbed;
                V p=RoofPoint(k,y-.61f),q=RoofPoint(k+1,y-.61f),d=new(0,h+2.11f,0);
                Poly(p,q,q+d,p+d,0x999e9b,finish);
                faces.Add(new(p+d,q+d,new(a+span*.5f,y+h+1.43f,high),0x4d6469,Glass));
                if(k%4==0)Beam(p,p+d,.22f,Steel);
            }
        }
        float awning=H-y-h-2;
        for(float a=x+3;a<x+w;a+=12.58f)
        {
            Tube(a,y+h+awning-2,0,.51f,.49f,9.46f,0x848a88,9);
            Beam(new(a,y+h+awning-2,6.23f),new(a,y+h+1,10.21f),.39f,Steel);
        }
        Box(x+.55f,y+h,9.47f,w-1.1f,awning,.81f,Steel,Ribbed,railway?0x748678:0xb1b4ac);
        Box(x+.4f,y+h+awning-.12f,8.93f,w-.8f,.63f,1.29f,railway?0x485b4a:0x575e5d,Metal);
        if(Number==85)for(int k=0;k<5;k++)
        {
            float a=x+w*(k+.5f)/5;
            Box(a-3.72f,y+h+awning+.46f,7.21f,7.44f,.46f,2.75f,0x345759,Metal);
            for(int j=0;j<k+1;j++)Box(a-2.75f+j*1.19f,y+h+awning+.92f,7.63f,.6f,.14f,1.79f,Trim,Light);
            TimberSeat(a,y+h+awning*.51f,0,false,false);
        }
        for(int i=0;i<2;i++)Box(x+3,y+h+3.21f+i*4.37f,10.32f,w-6,2.64f,.36f,0x687d81,Skylight);
    }
}
#endif
