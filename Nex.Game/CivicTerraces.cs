#if NEX_BETA
using System;
using static System.MathF;
using V=System.Numerics.Vector3;

namespace Nex.App;

internal sealed partial class CivicMesh
{
    // A dedicated platform takes the place of the usual random roof services.
    // The plant room, ducts and access walkway occupy the other half of the roof.
    void AirAmbulance(float x,float y,float z,float w,float d,int coping)
    {
        Terrace(x,y,z,w,d,coping,true);
        z+=.42f;
        float r=Min(18,Min(w*.19f,d*.411f));
        bool right=Number==67;
        float a=x+w*(right?.747f:.253f),b=y+d*.48f;
        float ex=x+w*(right?.215f:.785f);
        float roomW=Min(w*.21f,25),roomD=Min(d*.48f,18);
        float deck=z+4.36f,edge=a+(right?-1:1)*(r-.6f);
        float toRoom=ex+(right?1:-1)*roomW*.5f;
        Box(ex-roomW*.5f,b-roomD*.5f,z,roomW,roomD,8.65f,0xa5a498,ConcretePanel);
        Box(ex-roomW*.5f-.3f,b-roomD*.5f-.3f,z+8.65f,roomW+.6f,roomD+.6f,.51f,0x878779,Membrane);
        Ladder(ex-2,b+roomD*.5f+.37f,z,10,false);
        RoofPlant(ex-roomW*.39f,b-roomD*.32f,z+9.16f,roomW*.78f,roomD*.63f,2.96f,true);
        float start=Min(edge,toRoom),length=Abs(edge-toRoom);
        Box(start,b-2.7f,deck-.81f,length,5.4f,.74f,0x788080,Metal);
        for(int s=-1;s<=1;s+=2)
        {
            float t=b+2.53f*s;
            Beam(new(start,t,deck+2.3f),new(start+length,t,deck+2.3f),.151f,Steel);
            for(float i=1;i<length;i+=6.14f)
                Tube(start+i,t,z,.18f,.17f,deck-z+2.31f,Steel,6);
        }
        Tube(a,b,z,r*.63f,r*.64f,.52f,0x545651,12);
        for(int i=0;i<8;i++)
        {
            float p=Tau*i/8;
            V u=new(Cos(p),Sin(p),0),center=new(a,b,z+.44f);
            Beam(center+u*r*.49f,center+u*r*.84f+V.UnitZ*2.72f,.57f,Steel);
            Tube(a+u.X*r*.47f,b+u.Y*r*.47f,z,.57f,.57f,3.41f,Steel,7);
            Tube(a+u.X*r*.95f,b+u.Y*r*.95f,deck,.36f,.34f,.37f,0xcd7a42,7,Light);
        }
        Tube(a,b,deck-1.38f,r*.91f,r,1.16f,0x555b55,32,Metal);
        Tube(a,b,deck-.22f,r,r,.23f,0x616e62,32,Asphalt);
        for(int i=0;i<40;i++)
        {
            V P(int k,float radius)=>new(a+r*radius*Cos(Tau*k/40),b+r*radius*Sin(Tau*k/40),deck+.081f);
            Beam(P(i,.741f),P(i+1,.741f),.411f,0xddd8bd);
            if(i%2==0)Beam(P(i,.981f),P(i+1,.981f),.25f,0xc3a86b);
        }
        for(int i=-1;i<=1;i+=2)Box(a+i*r*.238f-.72f,b-r*.34f,deck+.08f,1.44f,r*.68f,.15f,Trim);
        Box(a-r*.24f,b-.72f,deck+.09f,r*.48f,1.44f,.15f,Trim);
    }

    void ClinicSign(float x,float y,float z,float size,bool side)
    {
        void Rect(float u,float v,float w,float h,float outwards,int c)
        {
            if(side)Box(x+outwards,y+u*size,z+v*size,.36f,w*size,h*size,c,Metal);
            else Box(x+u*size,y+outwards,z+v*size,w*size,.36f,h*size,c,Metal);
        }
        Rect(-.54f,-.54f,1.08f,1.08f,0,0x5e655f);
        Rect(-.5f,-.50f,1,1,.35f,0xd9dacf);
        Rect(-.13f,-.39f,.26f,.78f,.69f,0xad3a2c);
        Rect(-.39f,-.13f,.78f,.26f,.71f,0xad3a2c);
    }

    void RoofGarden(float x,float y,float z,float w,float d,int color)
    {
        Terrace(x,y,z,w,d,color,true);
        z+=.41f;
        for(int s=0;s<2;s++)
        {
            float b=y+3.6f+s*(d-8.14f);
            for(int i=0;i<5;i++)
                Planter(x+3+i*(w-6)*.2f,b,z,(w-6)*.2f-1.34f,4.5f,1.17f);
        }
        for(int i=0;i<2;i++)
        {
            int c=i==0?0x81634e:0x6d5442;
            float a=x+w*(.1f+.53f*i),b=y+d*.29f;
            float width=w*.25f,depth=d*.39f;
            Box(a,b,z,width,depth,.41f,c,Timber);
            for(int k=0;k<4;k++)Tube(a+(k%2)*width,b+(k/2)*depth,z,.41f,.36f,8,0x605b4c,8);
            for(int k=0;k<2;k++)Beam(new(a,b+k*depth,z+8),new(a+width,b+k*depth,z+8),.38f,0x746854);
            for(int j=0;j<11;j++)Box(a+j*width*.1f,b-.9f,z+8,.87f,depth+1.8f,.65f,0x917c5e,Timber);
            TimberSeat(a+width*.5f,b+depth*.46f,z+.41f,false,i==0);
        }
        RoofPlant(x+w*.424f,y+d*.34f,z,w*.11f,d*.24f,3.5f,true);
    }

    void CourtyardRoof(float x,float y,float z,float w,float h,int color,int court,bool main)
    {
        Terrace(x,y,z,w,h,Shade(color,1.12f),true);
        if(w<15 || h<13)return;
        z+=.4f;
        float sx=x+w*.34f,sy=y+h*.42f;
        int timber=0x795f45;
        if(main && court is 0 or 6)
        {
            float r=Min(court==6?14:9.21f,Min(w,h)*.26f);
            Tube(sx,sy,z,r,r,2.92f,color,24,Stone);
            Dome(sx,sy,z+2.91f,r,Number==94?0x59807a:0xa97751);
        }
        else if(main && court is 3 or 7)
        {
            float side=Min(17,Min(w,h)*.47f),height=court==7?10:19.62f;
            float a=sx-side*.5f,b=sy-side*.5f;
            Box(a,b,z,side,side,height,color,Plaster);
            Box(a-.54f,b-.54f,z+height-1.31f,side+1.08f,side+1.08f,1.32f,Trim,Stone);
            for(int j=0;j<4;j++)
            {
                float u=side*(.115f+.21f*j);
                Box(a+u,b+side,z+height*.28f,side*.127f,.22f,height*.53f,0x463c30,Ribbed);
                Box(a+side,b+u,z+height*.28f,.22f,side*.127f,height*.53f,0x564c39,Ribbed);
            }
            Hip(a,b,z+height,side,side,side*.54f,court==7?0x9b5e41:0x4e7968,false,Clay);
        }
        else if(main || court==5)
        {
            float w1=w*.36f,h1=h*.4f;
            float a=x+w*.105f,b=y+h*.18f;
            Box(a,b,z,w1,h1,7.21f,Shade(color,.95f));
            if(court==5)Hip(a,b,z+7.21f,w1,h1,4.63f,0xa66642,false,Clay);
            else
            {
                Box(a-.57f,b-.57f,z+7.21f,w1+1.14f,h1+1.14f,.73f,Shade(color,1.13f),Stone);
                for(int k=0;k<2;k++)Box(a+1.13f+k*w1*.47f,b+h1,z+.11f,w1*.29f,.31f,5.4f,timber,Timber);
                if(court==4)for(int k=0;k<2;k++)
                    Tube(a+w1*(.22f+k*.54f),b+h1*.52f,z+8,2.41f,2.37f,4.41f,0x5b625c,20,Ribbed);
            }
        }
        if(w>=34 && h>=20)
        {
            float a=x+w*.61f,b=y+h*.29f,dx=w*.27f,dy=h*.38f;
            for(int k=0;k<4;k++)
                Beam(new(a+dx*(k%2),b+dy*(k/2),z),new(a+dx*(k%2),b+dy*(k/2),z+7),.38f,timber);
            for(int j=0;j<2;j++)Beam(new(a,b+j*dy,z+7),new(a+dx,b+j*dy,z+7),.29f,timber);
            for(int i=0;i<8;i++)Box(a+.137f*i*dx,b-.7f,z+7,.77f,dy+1.4f,.53f,0x95714f,Timber);
            if((court+patina)%2!=0)
                Box(a+1,b-.34f,z+7.55f,dx*.72f,dy+.68f,.26f,court==1?0x576b62:0xc5ae89,Canvas);
        }
        else if(court!=5)for(int i=0;i<2;i++)Tube(sx+i*3.9f,sy,z,1.54f,1.49f,3.75f,0x835034,14,Clay);
        if(w>21 && h>21)for(int k=0;k<3;k++)
            Planter(x+w*(.11f+k*.27f),y+h-5.31f,z,w*.24f,2.12f,1.01f);
    }

    void Palm(float x,float y,float z,float height)
    {
        float lean=height*.106f;
        V p=new(x,y,z),top=new(x+lean,y-.1f*lean,z+height);
        for(int j=0;j<11;j++)
        {
            V a=V.Lerp(p,top,j/11f),b=V.Lerp(p,top,(j+1)/11f);
            Beam(a,b,.79f-.033f*j,j%3==0?0x8e7653:0x735d40);
        }
        for(int i=0;i<13;i++)
        {
            float t=Tau*i/13+R()*.28f;
            float r=(.27f+R()*.17f)*height,drop=.15f+R()*.62f;
            V u=new(Cos(t),Sin(t),0),v=new(-u.Y,u.X,0);
            V At(float s)=>top+u*(s*r)+V.UnitZ*r*(.41f*Sin(PI*s)-drop*s*s);
            int color=Pick([0x4d6435,0x65753b,0x475a33,0x798044]);
            for(int j=0;j<9;j++)
            {
                V a=At(j/9f),b=At((j+1)/9f);
                Beam(a,b,.17f,0x65703d);
                float l=Sin(PI*(j+.5f)/9)*r*.21f;
                for(int s=-1;s<=1;s+=2)
                {
                    V delta=(s*v+u*.41f-V.UnitZ*.58f)*l;
                    Poly(a,b,b+delta*.85f,a+delta,Shade(color,.9f+R()*.22f),Leaves);
                }
            }
        }
    }
}
#endif
