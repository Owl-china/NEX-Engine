#if NEX_BETA
using System;
using System.Collections.Generic;
using static System.MathF;
using V=System.Numerics.Vector3;

namespace Nex.App;

internal sealed partial class CivicMesh
{
    // Small neutral structures from the original scenarios. Kept outside the
    // building register and anchored at the centre of their actual art footprint.
    static void AddStreetDetails(Dictionary<string,CivicPlan> d)
    {
        void Add(string id,string title,int w=1)=>d.Add(id,new(id,title,w,1,"Street",1));
        Add("CAMSC02","Sunshade, terracotta");
        Add("CAMSC03","Sunshade, sea green");
        Add("CAMSC04","Striped beach towels");
        Add("CAMSC05","Beach mat and bag");
        Add("CAMSC06","Campfire");
        Add("CAMSC11","Stacked tyres");
        Add("CAMSC12A","Target, second design");
        Add("CAMISC06","Storage rack",2);
        Add("CABARR01","Barricade");
        Add("CASIN03S","Road-closed sign, south");
        Add("CASIN03E","Road-closed sign, east");
        Add("CALIT01E","Street light, east");
        Add("CAPOL01S","Telephone pole, south");
    }

    bool StreetDetail(float x,float y)
    {
        bool alt=plan.Id is "CAMSC03" or "CAMSC05";
        void Mat(float a,float b,float angle,int fabric)
        {
            V u=new(Cos(angle),Sin(angle),0),v=new(-u.Y,u.X,0);
            V origin=new(a,b,.28f);
            V At(float p,float q,float h=0)=>origin+u*p+v*q+V.UnitZ*h;
            for(int i=0;i<11;i++)
            {
                float t=i*1.54f-8;
                int color=i is 0 or 2 or 9?0xddd0b0:fabric;
                Poly(At(t,-4.14f),At(t+1.54f,-4.14f),At(t+1.54f,4.14f),At(t,4.14f),color,Canvas);
            }
            Beam(At(-7.24f,-3.61f,.44f),At(-7.24f,3.61f,.44f),.63f,0xc9c4a7);
            for(int i=0;i<8;i++)
                Beam(At(8.9f,i-3.52f),At(9.43f,i-3.62f),.09f,0xc8bda4);
        }
        switch(plan.Id)
        {
            case "CAMSC02":case "CAMSC03":
            {
                float a=x+(alt?2.12f:-2.85f),b=y-1.48f;
                const int ribs=10;
                Tube(a,b,.02f,2.3f,1.69f,1.18f,0x928a77,12,Stone);
                Tube(a,b,1.1f,.43f,.35f,14.8f,0x625544,8,Timber);
                V hub=new(a,b,16.35f);
                V Spot(float index,float radius,float h)
                {
                    float t=Tau*index/ribs+(alt?.33f:-.13f);
                    return new(a+Cos(t)*radius,b+Sin(t)*radius,h);
                }
                for(int i=0;i<ribs;i++)
                {
                    int tint=(i%2==0)?0xd6c6a7:alt?0x507977:0xad5e41;
                    V u=Spot(i,10.71f,12.25f),v=Spot(i+1,10.71f,12.25f);
                    V m=Spot(i+.5f,10.25f,12.53f),drop=V.UnitZ*1.36f;
                    faces.Add(new(hub,u,m,tint,Canvas));
                    faces.Add(new(hub,m,v,tint,Canvas));
                    Poly(u,m,m-drop,u-drop,Shade(tint,.83f),Canvas);
                    Poly(m,v,v-drop,m-drop,Shade(tint,.83f),Canvas);
                    Beam(hub,u,.081f,0xbba780);
                }
                Tube(a,b,16.32f,.54f,.37f,.93f,0x51493e,8);
                Mat(x+(alt?-2:2),y+7.69f,alt?-.16f:.29f,alt?0x965c47:0x4d6870);
                return true;
            }
            case "CAMSC04":case "CAMSC05":
                Mat(x-2,y-4.73f,alt?.27f:-.13f,alt?0x927348:0x94705d);
                Mat(x+1.26f,y+5.26f,alt?.24f:-.27f,alt?0x557068:0x526674);
                Box(x+8.2f,y-.51f,.1f,4.15f,3.75f,3.04f,0x856243,Canvas);
                Box(x+8.11f,y-.58f,3.11f,4.31f,3.87f,.56f,0xccbb9a,Canvas);
                Beam(new(x+9,y+1,3.5f),new(x+10.24f,y+1,5.4f),.2f,0x564a3a);
                Beam(new(x+10.24f,y+1,5.4f),new(x+11.67f,y+1,3.5f),.2f,0x564a3a);
                return true;
            case "CAMSC06":
                Tube(x,y,0,7.75f,7.57f,.35f,0x544d42,15,Stone);
                for(int i=0;i<11;i++)
                {
                    float t=i*Tau/11;V off=new(Cos(t),Sin(t),0);
                    Tube(x+7*off.X,y+7*off.Y,0,2.18f,1.32f,1.43f+.76f*R(),i%2==0?0x837c70:0x68645d,6,Stone);
                    if(i%2==0)Beam(new V(x,y,1)+off*5.7f,new V(x,y,4.96f)+off,.88f,0x533e2e);
                    Tube(x+off.X*1.7f,y+off.Y*1.7f,1.05f,1.06f,.03f,2.8f+3.5f*R(),i%2==0?0xc36831:0xe89e50,6,Light);
                }
                return true;
            case "CAMSC11":
                for(int s=0;s<3;s++)for(int j=0;j<3-s;j++)
                {
                    float a=x+(s==1?5.26f:-4.64f)+.42f*j,b=y+(s==2?6.11f:-4.05f)-.35f*j;
                    V c=new(a,b,2.72f*j);
                    V Rim(int r,float radius,float z)=>c+new V(Cos(Tau*r/16)*radius,Sin(Tau*r/16)*radius,z);
                    for(int i=0;i<16;i++)
                    {
                        Poly(Rim(i,4.77f,0),Rim(i+1,4.77f,0),Rim(i+1,4.77f,2.27f),Rim(i,4.77f,2.27f),0x343638,Metal);
                        Poly(Rim(i,4.77f,2.27f),Rim(i+1,4.77f,2.27f),Rim(i+1,2.51f,2.7f),Rim(i,2.51f,2.7f),0x484745,Metal);
                        Poly(Rim(i,2.51f,2.7f),Rim(i+1,2.51f,2.7f),Rim(i+1,2.51f,0),Rim(i,2.51f,0),0x28292b,Metal);
                    }
                }
                return true;
            case "CAMSC12A":
            {
                foreach(int dir in new[]{-1,1})Beam(new(x+dir*7,y,0),new(x+dir*2,y,17),1.12f,0x846e52);
                var c=new V(x,y,14);
                for(int ring=0;ring<5;ring++)
                {
                    V At(int i)=>new(Cos(i*Tau/24)*(8-ring*1.53f),.13f*ring,Sin(i*Tau/24)*(8-ring*1.53f));
                    for(int i=0;i<24;i++)
                        faces.Add(new(c+V.UnitY*(.13f*ring),c+At(i),c+At(i+1),ring%2==0?0x924130:0xc8bd9f,Timber));
                }
                return true;
            }

            case "CAMISC06":
                foreach(float a in new[]{x-18,x+17})
                {
                    Box(a,y-10,0,1.56f,20,2.17f,0x4b5046,Metal);
                    foreach(float b in new[]{y-9,y+7})Box(a,b,1.7f,1.57f,1.7f,9.4f,0x77755c,Rusted);
                    Box(a,y-9,6.66f,1.58f,16,1.49f,0x696d59,Metal);
                }
                foreach(float b in new[]{y-4.16f,y+3.72f})
                {
                    Beam(new(x-22,b,5.36f),new(x+17,b,5.36f),2.76f,0x697057);
                    Beam(new(x+12,b,5.36f),new(x+13.68f,b,5.36f),2.81f,0xb29c64);
                    Beam(new(x+18,b,5.36f),new(x+23,b,5.36f),1.89f,0x96917b);
                }
                return true;
            case "CABARR01":case "CASIN03S":case "CASIN03E":
            {
                bool turn=plan.Id.EndsWith('E'),heavy=plan.Id=="CABARR01";
                void Block(float a,float b,float z,float w,float h,float height,int c,byte finish)
                {
                    if(turn)Box(x+b,y+a,z,h,w,height,c,finish);
                    else Box(x+a,y+b,z,w,h,height,c,finish);
                }
                foreach(float a in new[]{-9.27f,8.02f})
                {
                    Block(a-.92f,-4.84f,.04f,3.31f,9.68f,1.5f,0x6e6b61,Stone);
                    Block(a,-.73f,.89f,1.53f,1.57f,7.8f,0x575c54,Metal);
                }
                if(heavy)
                {
                    Block(-12.4f,-3.2f,.06f,24.8f,6.4f,2.74f,0x9d978c,ConcretePanel);
                    Block(-12.4f,-2.1f,2.73f,24.8f,4.2f,4.17f,0xaba497,ConcretePanel);
                }
                for(int j=0;j<2;j++)
                for(int i=0;i<10;i++)Block(-13.2f+i*2.53f+.47f*j,-.87f,6.8f+j*1.55f,2.54f,1.74f,1.56f,
                    i%2==0?(heavy?0x494847:0x974b39):(heavy?0xc8aa6e:0xd0cbbd),Metal);
                return true;
            }
            case "CALIT01E":
                Tube(x,y,0,1.58f,.9f,3.98f,0x716e5f,10,Metal);
                Tube(x,y,3.91f,.73f,.47f,24.32f,0x4a5452,10,Metal);
                Beam(new(x,y,27.32f),new(x+6.23f,y,30.44f),.55f,0x47504c);
                Box(x+5.82f,y-1.41f,29.94f,5.49f,2.82f,1.14f,0x59635e,Metal);
                Box(x+6.21f,y-1.04f,29.32f,4.83f,2.08f,.71f,0xc4b888,Metal);
                return true;
            case "CAPOL01S":
                Tube(x,y,0,1.02f,.78f,36.25f,0x665745,10,Timber);
                foreach(float h in new[]{27.6f,33.6f})
                {
                    Box(x-8.58f,y-.59f,h,17.16f,1.18f,1.33f,0x705a40,Timber);
                    foreach(float a in new[]{-7.3f,-3.2f,3.2f,7.3f})
                        Tube(x+a,y,h+1.31f,.58f,.53f,1.54f,0x9bada5,8);
                }
                Tube(x+2.3f,y,19.5f,1.98f,1.98f,5.74f,0x737b73,12);
                return true;
            default:return false;
        }
    }
}
#endif
