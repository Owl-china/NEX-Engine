#if NEX_BETA
using System;
using static System.MathF;
using V=System.Numerics.Vector3;

namespace Nex.App;

internal sealed partial class CivicMesh
{
    void Obelisk(float height)
    {
        float x=W*.5f,y=H*.5f;
        int stone=0xd1c8b2;
        for(int i=0;i<5;i++){
            float a=17-i*1.3f;
            Box(x-a,y-a,i*.53f,2*a,2*a,.56f,Concrete,Stone);
        }
        V P(int j,float z)
        {
            float r=8.81f-3.17f*z/height;
            return new(x+(j is 0 or 3?-r:r),y+(j<2?-r:r),2.65f+z);
        }
        for(int j=0;j<4;j++)
        {
            int b=(j+1)%4;
            for(int i=0;i<48;i++)
            {
                float a=i*height/48,q=(i+1)*height/48;
                Poly(P(j,a),P(b,a),P(b,q),P(j,q),Shade(stone,.943f+.065f*R()),Stone);
            }
            faces.Add(new(P(j,height),P(b,height),new(x,y,height+15),stone,Stone));
        }
        for(int j=0;j<10;j++){
            float a=j*Tau/10;
            Tube(x+25.17f*Cos(a),y+25.17f*Sin(a),0,.55f,.39f,2.77f,0x727467,8);
        }
    }

    void ArizonaMemorial()
    {
        int stone=0xd1d0c5;
        Box(1,2,0,W-2,H-4,2.33f,0x8a8b86,Stone);
        Box(2,3,2.31f,W-4,H-6,.81f,stone,Stone);
        float Rise(float u)=>12.56f+21.41f*(u-.5f)*(u-.5f);
        for(int j=0;j<21;j++)
        {
            float u=(float)j/21,v=(j+1f)/21;
            float x=2+u*(W-4),b=2+v*(W-4);
            float za=Rise(u),zb=Rise(v);
            foreach(float y in new[]{3.37f,H-4.64f})
            {
                Box(x,y,3.12f,b-x,2,2.26f,stone,Stone);
                if(j%2==0 || j<4 || j>16)Box(x,y,5.36f,b-x,2,Max(za,zb)-5.21f,stone,Stone);
                Box(x,y,Min(za,zb)-2,b-x,2,2.1f,stone,Stone);
            }
            Poly(new(x,3,za),new(b,3,zb),new(b,H-3,zb),new(x,H-3,za),stone,Stone);
        }
        Box(W-4.1f,3,3,2,H-6,14,stone,Stone);
        Tube(W*.43f,H*.38f,11,.37f,.18f,26,Steel);
    }

    // Carved head and shoulders on an aged granite pedestal.
    void PortraitBust()
    {
        float x=W*.5f,y=H*.5f;
        int c=0x747468;
        for(int j=0;j<4;j++)
        {
            float r=20-j*2.14f;
            Box(x-r,y-r,1.22f*j,2*r,2*r,1.23f,0x999485,Stone);
        }
        Box(x-10,y-10,4.78f,20,20,17,0x6b6d65,Stone);
        Box(x-7,y+10,9,14,.53f,8.6f,0x8c7d56,Metal);
        Box(x-11.5f,y-11.5f,21.73f,23,23,1.92f,Concrete,Stone);
        V P(float u,float v,float z)=>new(x+.82f*u+.57f*v,y-.57f*u+.82f*v,z);
        void Band(float z,float t,float major,float minor,float endA,float endB,float shift=0)
        {
            for(int k=0;k<24;k++)
            {
                V Q(int i,float a,float b,float h)=>P(Cos(i*Tau/24)*a,Sin(i*Tau/24)*b+shift,h);
                Poly(Q(k,major,minor,z),Q(k+1,major,minor,z),Q(k+1,endA,endB,z+t),Q(k,endA,endB,z+t),c,Stone);
            }
        }
        Band(23.58f,6,11,8,20,10);Band(29.58f,8.5f,20,10,14,8);
        Band(38.08f,5.5f,14,8,6,6);Band(43.58f,5.1f,6,6,6.34f,6.46f);
        Band(48.68f,5.37f,6,7,8.7f,8.52f);Band(54.05f,10.32f,8.7f,8.52f,9.01f,9.2f);
        Band(64.37f,5.22f,9.01f,9.2f,6.51f,6.35f);Band(69.59f,2.55f,6.51f,6.35f,.2f,.2f);
        for(int j=-1;j<=1;j+=2)
        {
            Beam(P(j*6.91f,4.7f,60),P(j*1.16f,8.66f,58.52f),.86f,0x655f51);
            Beam(P(j*5.64f,6.33f,57),P(j*1.59f,8.13f,56.78f),.47f,0x4c4b41);
            Beam(P(j*8.6f,0,55.3f),P(j*8.59f,0,58.92f),1.26f,c);
            Beam(P(j*10,5,41),P(j*1.07f,8,30),.76f,0x626055);
        }
        Beam(P(0,8.54f,58.7f),P(0,10.22f,54.23f),1.11f,c);
        Beam(P(-2.32f,7.44f,52),P(2.32f,7.44f,52),.51f,0x49483c);
    }

    void AirControl(int f)
    {
        bool high=plan.Id=="CASEAT01";
        float x=W*.5f,y=H*.5f,r=Min(W,H)*.29f,t=f*9.08f;
        int steel=high?0xbab6a6:0x999891;
        Tube(x,y,0,r*1.06f,r,2.01f,Concrete,24,Stone);
        Tube(x,y,2,r*.52f,r*.39f,t-2,steel,12,ConcretePanel);
        if(high)
        {
            for(int i=0;i<6;i++)
            {
                float a=i*Tau/6;
                V P(float s)=>new(x+r*(.39f+2.4f*(s-.5f)*(s-.5f))*Cos(a),
                    y+r*(.39f+2.4f*(s-.5f)*(s-.5f))*Sin(a),1.6f+t*s);
                for(int j=0;j<12;j++)Beam(P(j/12f),P((j+1)/12f),1.01f,Trim);
            }
        }
        else
        {
            for(int i=0;i<7;i++)
                Tube(x,y,4.63f+i*10,r*(.53f-i*.018f),r*(.53f-i*.018f),1.09f,0x6c7373,12);
            Box(6,19,0,14,24,13.42f,0xafa898,ConcretePanel);
            Terrace(6,19,13.54f,14,24,Slate,true);
            Ladder(x-1,y+r*.53f,.45f,t-.51f,false);
        }
        Tube(x,y,t-7.2f,r*.39f,r*.93f,7.43f,steel,16);
        Tube(x,y,t,r*1.15f,r*1.15f,1.61f,0x53585b,24);
        RingRail(x,y,t+1.58f,r*1.12f,3.63f,24,Steel);
        Tube(x,y,t+1.57f,r*.8f,r*.8f,2.95f,steel,16,Metal);
        Tube(x,y,t+4.5f,r*.81f,r*.97f,6.78f,0x35535b,16,Glass);
        for(int i=0;i<16;i++)
        {
            float u=Cos(i*Tau/16),v=Sin(i*Tau/16);
            Beam(new(x+u*r*.807f,y+v*r*.807f,t+4.37f),new(x+u*r*.98f,y+v*r*.98f,t+11.33f),.29f,steel);
        }
        Tube(x,y,t+11.29f,r*1.1f,r*.79f,2.15f,Trim,24);
        Tube(x,y,t+13.44f,r*.64f,r*.59f,2.96f,0x6b726b,20,Ribbed);
        Antenna(x,y,t+16.37f,high?29:18);
        if(!high){
            Tube(x+4,y+.29f,t+16.21f,.53f,.54f,4.25f,Dark,8);
            Box(x-2,y-.29f,t+20.27f,12,1.18f,2.82f,0x7c4435,Ribbed);
        }
    }


    void FieldTent()
    {
        float w=W-7.2f,d=H-8.41f,h=w>32?7.1f:4.69f,rise=w>32?11.31f:6.68f;
        float x=3.6f,y=4.2f,m=y+d*.5f;
        int canvas=plan.Id[^1] switch{'1'=>0x7a7752,'2'=>0x6b6951,'3'=>0x91836a,_=>0x655d43};
        Box(x,y,.27f,w,d,h,canvas,Canvas);
        V P(float u,float v)
        {
            float t=Abs(v-.5f)*2;
            return new(x+u*w,y-.68f+v*(d+1.36f),h+.43f+rise*(1-t)-.51f*Sin(PI*t)-.24f*Abs(Sin(PI*u*6)));
        }
        int cuts=w>32?12:6;
        for(int j=0;j<cuts;j++)
        {
            float a=(float)j/cuts,b=(j+1f)/cuts;
            for(int k=0;k<8;k++)
            {
                float u=k/8f,v=(k+1)/8f;
                Poly(P(a,u),P(b,u),P(b,v),P(a,v),Shade(canvas,.947f+R()*.08f),Canvas);
                if(j%2==0)Beam(P(a,u),P(a,v),.12f,0x64573c);
            }
        }
        foreach(float a in new[]{0f,1f})
        {
            faces.Add(new(P(a,0),P(a,.5f),P(a,1),canvas,Canvas));
            Beam(P(a,.5f),P(a,.5f) with {Z=.11f},.19f,0x615a40);
            for(int j=0;j<=cuts;j+=2){
                var q=P((float)j/cuts,a);
                Beam(q,new(q.X,q.Y+(a==0?-1:1)*3,.31f),.094f,0xa29776);
            }
        }
        float p=x+w+.07f;
        Box(p,m-2.51f,0,.17f,5.02f,h+1.13f,0x292821,Canvas);
        for(int j=-1;j<=1;j+=2)
            Poly(new(p+.27f,m,h+1.6f),new(p+.27f,m+4.32f*j,h+1.63f),new(p+.31f,m+4.01f*j,.3f),
                new(p+1.26f,m+2.39f*j,1.7f),Shade(canvas,1.12f),Canvas);
        for(int i=0;i<(w>40?5:1);i++)
        {
            float a=x+(i+.54f)*w/(w>40?5:1);
            Box(a-2.41f,y+d,1.89f,4.82f,.16f,2.36f,0x323224,Metal);
            Box(a-2.76f,y+d,4.28f,5.52f,.92f,.43f,canvas,Canvas);
        }
    }

    void Outpost(int f)
    {
        bool large=plan.Id=="CAOUTP";
        bool worn=plan.Id[^1] is '3' or '4';
        float x=W*.107f,y=H*.13f,w=W-2*x,h=H-2*y;
        float z=large?21.16f:worn?9.87f:16.47f;
        int color=worn?0x878273:0x9c998d;
        Box(x-.93f,y-.93f,0,w+1.86f,h+1.86f,1.41f,0x67645a,ConcretePanel);
        Box(x,y,1.32f,w,h,z-1.32f,color,ConcretePanel);
        Box(x+.74f,y+.74f,z,w-1.48f,h-1.48f,3.42f,0x292e28,Metal);
        for(int j=0;j<4;j++)
        {
            float dx=j%2==0?x:x+w-5,dy=j<2?y:y+h-5;
            Box(dx,dy,z,5,5,3.48f,color,Stone);
            Box(dx,dy,0,5.1f,5.1f,z,Shade(color,.91f),ConcretePanel);
        }
        Box(x-1.21f,y-1.21f,z+3.4f,w+2.42f,h+2.42f,3.84f,Shade(color,.87f),ConcretePanel);
        Coping(x-1.21f,y-1.21f,z+7.22f,w+2.42f,h+2.42f,.86f,0x706f63);
        Box(x+3,y+3,z+7.24f,w-6,h-6,.36f,Shade(color,.73f),Membrane);
        if((plan.Id[^1]&1)==0)
        {
            Box(x+9,y+h,.1f,9.77f,.49f,Min(10,z-1),0x343733,Ribbed);
            Box(x+8.43f,y+h,Min(10,z-1),10.91f,1.39f,1.12f,Steel,Metal);
        }
        else
        {
            Box(x+w,y+8,.1f,.49f,9.77f,Min(10,z-1),0x343733,Ribbed);
            Box(x+w,y+7.41f,Min(10,z-1),1.39f,10.91f,1.12f,Steel,Metal);
        }
        float t=z+7.63f;
        Tube(W*.61f,H*.67f,t,5.81f,5.72f,.86f,0x55584c,16);
        Tube(W*.61f,H*.67f,t+.87f,4.86f,4.73f,.47f,0x858377,16);
        RoofPlant(x+3.15f,y+3.64f,t,10.71f,6.51f,2.21f,true);
        Ladder(x+4,y+h+1.52f,.13f,t+1.74f,false);
        if(large)
        {
            Block(x+13,y+9,t,33,20,1,11.19f,0x666960,"Terminal");
            Terrace(x+13,y+9,t+11.69f,33,20,0x7b8077,true);
            Lattice(x+w*.73f,y+h*.36f,t,7.41f,39.31f,Steel);
            Antenna(x+23,y+20,t+12.05f,18.8f);
        }
        if(worn)for(int i=0;i<18;i++)Bush(x+R()*w,y+h+.91f,0,1.41f+R()*2.68f);
    }

    void ResearchSite()
    {
        float x=W*.5f,y=H*.5f,r=Min(x,y);
        if(style=="Pad")
        {
            Box(5,6,0,W-10,H-12,2.4f,0x8d897b,ConcretePanel);
            Tube(x,y+11,2.41f,r*.73f,r*.73f,2.45f,0x4a4e4d,32,Metal);
            Tube(x,y+11,4.85f,r*.49f,r*.49f,.59f,0x2e3233,32,Metal);
            foreach(float tx in new[]{x-8,x+8})
            {
                Box(tx-3.77f,y+11-3.77f,5.37f,7.54f,7.54f,4.7f,0x5b5951,Metal);
                Tube(tx,y+11,10,2.91f,4,7,0xa99d83,12);
            }
            float a=W*.21f,b=H*.24f;
            for(int i=0;i<4;i++)Box(a+(i%2)*15,b+(i/2)*15,2,1.34f,1.34f,92,0x89503c,Metal);
            for(int i=0;i<8;i++)
            {
                float z=2+11.5f*i;
                Box(a-1,b-1,z,18.43f,18.43f,1.41f,Steel,Metal);
                Beam(new(a,b+15,z),new(a+15,b+15,z+11.51f),.52f,0x8b4837);
                Beam(new(a+15,b,z),new(a+15,b+15,z+11.51f),.53f,0x8b4837);
                if(i%2!=0)Beam(new(a+15,b+15,z),new(x-2,y+7,z),1.16f,Steel);
            }
            Ladder(a+6,b+16.95f,1.63f,94.51f,false);
            for(int i=0;i<3;i++){
                float u=x+18+i*7.6f;
                Tube(u,18,2.41f,3,3,23,Concrete);
                Tube(u,18,25.41f,3,.32f,2,Steel);
            }
            return;
        }
        if(style=="Landing")
        {
            for(int i=0;i<4;i++)
            {
                V dir=new(Cos(i*Tau/4),Sin(i*Tau/4),0);
                V c=new(x,y,0),shoe=c+dir*22;
                Tube(shoe.X,shoe.Y,0,3.2f,2.53f,1.32f,0xb19661,12);
                Beam(shoe+V.UnitZ*1.26f,c+dir*11+V.UnitZ*14,.58f,0x9c8b61);
                for(int k=-1;k<=1;k+=2)
                    Beam(shoe+V.UnitZ*2,c+dir*10+k*V.Cross(dir,V.UnitZ)*6+V.UnitZ*7,.29f,Steel);
            }
            Tube(x,y,5.26f,6.93f,4.44f,4.1f,0x57544a,12);
            Tube(x,y,8,13.88f,13.88f,9.11f,0xb08d51,8,Ribbed);
            Tube(x,y,17,10.13f,8.81f,13.97f,0xb5b1a5,8,Metal);
            Box(x-7,y+5.3f,20.2f,14,4.67f,7.21f,0x405361,Glass);
            Tube(x,y,30.91f,9.13f,4.21f,3.98f,Steel,8);
            Ladder(x-1.11f,y+15,.22f,20,false);
            Antenna(x+5,y-3,33,12);
            return;
        }
        bool old=plan.Id=="CATIME02";
        int copper=old?0x876951:0x667e80;
        Tube(x,y,0,r*.87f,r*.84f,3.1f,0x6a706b,24,Metal);
        Tube(x,y,3.1f,r*.77f,r*.77f,6.7f,Steel,20,Ribbed);
        Tube(x,y,9.8f,r*.78f,r*.82f,1.39f,copper,24);
        RingRail(x,y,11.03f,r*.79f,3.01f,28,Dark);
        Tube(x,y,10.21f,19,17,13.47f,0x414f54,24,Industrial);
        Dome(x,y,23.56f,17.62f,copper);
        for(int k=0;k<4;k++)
        {
            V P(float s)=>new(x+(r*.68f-12*s*s)*Cos(Tau*k/4),y+(r*.68f-12*s*s)*Sin(Tau*k/4),10.58f+s*38.63f);
            var p=P(0);
            Tube(p.X,p.Y,10.43f,3.77f,3.77f,6.87f,0x625c50,12,Ribbed);
            for(int j=0;j<12;j++)Beam(P(j/12f),P((j+1)/12f),1.16f,copper);
            V q=P(1);
            Tube(q.X,q.Y,q.Z,1.32f,.82f,2.11f,old?0xcb925b:0x9fbabc,8,Light);
        }
        for(int i=0;i<3;i++)RoofPlant(4.77f,12.41f+i*18,0,10.73f,9.15f,6.11f,true);
    }
}
#endif
