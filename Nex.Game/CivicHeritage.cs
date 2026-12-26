#if NEX_BETA
using System;
using static System.MathF;
using V=System.Numerics.Vector3;

namespace Nex.App;

internal sealed partial class CivicMesh
{
    void Colonnade(float x,float y,float z,float w,float d,float height,int count,int stone,bool pediment)
    {
        float rad=Min(1.39f,w/count*.17f);
        float plinth=Max(2,d*.41f);
        for(int s=0;s<5;s++)Box(x+s*.21f,y,z+s*.37f,w-.42f*s,d+plinth-s*plinth*.2f,.39f,
            Shade(Concrete,1.02f+.017f*s),Stone);
        for(int k=0;k<count;k++)
        {
            float a=x+2.19f+(w-4.38f)*k/(count-1);
            for(int j=0;j<(d>8?2:1);j++)
            {
                float b=y+d-1.14f-j*(d-3.7f);
                Box(a-rad*1.22f,b-rad*1.22f,z+1.81f,rad*2.44f,rad*2.44f,.69f,stone,Stone);
                Tube(a,b,z+2.47f,rad*1.27f,rad*1.13f,.81f,stone);
                Tube(a,b,z+3.21f,rad,rad*.84f,height-4.83f,stone,18,Stone);
                Tube(a,b,z+height-1.66f,rad*.93f,rad*1.36f,1.17f,stone);
                Box(a-rad*1.36f,b-rad*1.36f,z+height-.56f,rad*2.72f,rad*2.72f,.64f,stone,Stone);
            }
        }
        Box(x-.61f,y,z+height,w+1.22f,d,2.23f,stone,Stone);
        Box(x-1.07f,y,z+height+2.2f,w+2.14f,d+.54f,.69f,Shade(stone,1.08f),Stone);
        if(!pediment)return;
        V a0=new(x-.81f,y+d,z+height+2.8f),a1=a0+V.UnitX*(w+1.62f);
        V peak=(a0+a1)*.5f+V.UnitZ*(w*.149f);
        faces.Add(new(a0,a1,peak,Shade(stone,.87f),Stone));
        V back=-V.UnitY*d;
        Poly(a0,a0+back,peak+back,peak,0x83827a,Ribbed);
        Poly(a1,a1+back,peak+back,peak,0x83827a,Ribbed);
        Beam(a0,peak,.54f,stone);Beam(a1,peak,.54f,stone);
        for(int i=0;i<11;i++)
        {
            float r=1-Abs((i-5)/6f),q=w*.078f*r;
            Box(x+w*(.187f+i*.061f),y+d,z+height+3.2f,1.12f,.41f,q,Shade(stone,.91f),Stone);
        }
    }
    void Portico(int f)
    {
        float x=4.31f,y=3.81f,w=W-9.47f,h=H-20.46f;
        float pitch=13.17f,z=f*pitch+.63f;
        bool monument=plan.Id is "CAWASH14" or "CAWASH15";
        bool rotunda=plan.Id is "CAWASH14" or "CAWASH17" or "NXCV041" or "NXCV048";
        bool full=monument || Number is 44 or 48 || Number==0 && variant%3==0;
        int color=Number switch{41=>0xc5b394,43=>0xa87661,44=>0xceccc0,47=>0xb9aa8d,48=>0xbcbdb4,_=>Shade(Trim,.88f+.1f*R())};
        if(plan.Id=="CAWASH14")
        {
            float r=Min(w,h)*.48f,a=W*.5f,b=H*.47f;
            Tube(a,b,0,r+3,r+3,2.62f,color,44,Stone);
            Tube(a,b,2.53f,r*.71f,r*.71f,21.8f,color,40,Stone);
            for(int i=0;i<24;i++)
                Tube(a+r*.93f*Cos(Tau*i/24),b+r*.93f*Sin(Tau*i/24),2.52f,1.37f,1.21f,20.77f,Trim,16);
            Tube(a,b,23.2f,r+2,r,3,color,48,Stone);
            Tube(a,b,26.2f,r,r*.73f,2.31f,0x8d978c,48,Copper);
            Dome(a,b,28.47f,r*.73f,0x8d958d);
            Colonnade(a-r*.53f,b+r*.71f,0,r*1.06f,12,23.2f,6,Trim,true);
            return;
        }
        Block(x,y,0,w,h,f,pitch,color,Number==43?"Loft":"Classical");
        if(Number==43)color=0xbfb096;
        if(rotunda)
        {
            Terrace(x,y,z,w,h,color,true);
            float a=x+w*.48f,b=y+h*.43f,r=Min(w,h)*(Number==41?.184f:.25f);
            Tube(a,b,z,r,r,5.13f,Trim,32,Stone);
            for(int k=0;k<20;k++)
                Tube(a+r*.96f*Cos(Tau*k/20),b+r*.96f*Sin(Tau*k/20),z+5,1.01f,.94f,6.14f,Trim,10);
            Tube(a,b,z+11.1f,r+1,r+.32f,1.44f,Concrete,32);
            Dome(a,b,z+12.5f,r*.96f,Number==41?0x6e706b:0x728b82);
            if(Number==48)
            {
                float t=z+12.5f+r*.94f;
                Tube(a,b,t-1,r*.23f,r*.23f,6.69f,Trim,16,Stone);
                Tube(a,b,t+5.68f,r*.26f,.41f,6,0x58756d,16,Copper);
                Tube(a,b,t+11.56f,.41f,.21f,6.33f,0xb49b6a,8);
            }
            for(int i=0;i<2;i++)Skylights(x+3+i*w*.79f,y+h*.26f,z+.47f,w*.14f,h*.48f,2);
        }
        else if(Number is 43 or 47)
        {
            // Accession stacks below two long pitched roof lights. The museum gets a
            // raised gallery over the centre with a glazed ridge above its clerestory.
            Terrace(x,y,z,w,h,color,true);
            if(Number==47)
            {
                float a=x+w*.187f,b=y+h*.198f;
                Block(a,b,z+.41f,w*.626f,h*.56f,1,11.45f,0xb0a38d,"Classical",false);
                Hip(a,b,z+12.53f,w*.626f,h*.56f,9.47f,0x748078,false,Copper);
                Skylights(a+w*.166f,b+h*.203f,z+20.38f,w*.298f,h*.142f,3);
                for(int k=0;k<2;k++)Skylights(x+w*(.028f+.814f*k),y+h*.22f,z+.46f,w*.13f,h*.56f,2);
            }
            else
            {
                for(int k=0;k<2;k++)
                {
                    float a=x+w*(.075f+.49f*k),b=y+h*.18f;
                    Box(a,b,z+.34f,w*.36f,h*.59f,2.64f,0x8e887b,Stone);
                    Skylights(a,b,z+2.93f,w*.36f,h*.59f,3);
                }
                for(int k=0;k<4;k++)
                    Chimney(x+w*(.06f+(k%2)*.85f),y+h*(.05f+(k/2)*.81f),z+.42f,10.26f,2);
            }
        }
        else if(plan.Id=="CAPRS03" || plan.Id=="CALOND04")
            Mansard(x,y,z,w,h,11.46f);
        else if(monument)Terrace(x,y,z,w,h,color,true);
        else
        {
            Hip(x,y,z,w,h,Min(11.83f,h*.23f),variant%2==0?0x747d77:0x606563,false,Ribbed);
            for(int i=0;i<3;i++)Chimney(x+w*(.16f+i*.29f),y+h*.38f,z,Min(13.5f,h*.26f),1);
        }
        float bw=w*(full?.931f:Number==43?.316f:Number==47?.57f:.46f);
        int n=full?Math.Clamp((int)(bw/8),6,16):6;
        float height=Max(13,z-(full?3.18f:5.67f));
        Colonnade(x+(w-bw)/2,y+h,0,bw,10.72f,height,n,Shade(color,1.07f),!monument);
        if(!full)
        {
            for(int i=0;i<2;i++)
            {
                float a=x+1.7f+i*(w*.81f);
                Planter(a,y+h+2.4f,0,w*.15f,2.86f,1.16f);
                Tree(a+w*.056f,y+h+9.76f,0,4.49f);
            }
        }
    }

    bool DistinctLandmark(int floors)
    {
        if(style=="Opera"){ArtsHall(floors);return true;}
        return false;
    }

    void ArtsHall(int floors)
    {
        float w=W-9,h=H-11;
        float z=Min(4,floors)*9.41f+.51f;
        int shell=Number==95?1:Number==99?2:Number==46?3:plan.Id=="CASYDN03"?0:variant%3+1;
        Block(4,3,0,w,h,Math.Min(4,floors),9.41f,0x757e7d,"Terminal");
        Terrace(4,3,z,w,h,Steel,true);
        if(shell==0)
        {
            // Overlapping segmented shells, with radial ribs and glazed end walls.
            for(int row=0;row<2;row++)
            for(int j=0;j<3;j++)
            {
                float x=6+(j+.48f)*w/3,y=4+row*h*.44f;
                float depth=h*.48f,r=w*.154f,lift=16+9*j+row*6;
                V P(float t,float v)
                {
                    float angle=t*PI;
                    return new(x+Cos(angle)*r*(.31f+.67f*v),y+v*depth,z+.5f+Sin(angle)*(lift*Pow(v,1.18f)+4));
                }
                for(int k=0;k<24;k++)
                {
                    float a=k/24f,b=(k+1)/24f;
                    for(int m=0;m<6;m++)
                    {
                        float u=m/6f,v=(m+1)/6f;
                        Poly(P(a,u),P(b,u),P(b,v),P(a,v),0xe0dfd1,ConcretePanel);
                        if(k%3==0)Beam(P(a,u),P(a,v),.26f,Trim);
                    }
                    faces.Add(new(P(a,1),P(b,1),new(x,y+depth-.34f,z+.54f),0x344343,Glass));
                    Beam(P(a,1),P(b,1),.3f,0xe1dcc6);
                }
            }
            return;
        }
        if(shell==2)
        {
            float a=W*.49f,b=H*.43f,r=Min(w,h)*.35f;
            Tube(a,b,z,r*1.12f,r,11,0x9f7754,40,CladdingMetal);
            Tube(a,b,z+11,r,r*.96f,5.2f,0x605855,40,Glass);
            Tube(a,b,z+16.2f,r*1.04f,r*.53f,5.45f,0x967961,40,Copper);
            Tube(a,b,z+21.59f,r*.51f,r*.51f,.81f,0x697c7b,40,Skylight);
            for(int i=0;i<42;i++)
            {
                float t=Tau*i/42;
                Beam(new(a+Cos(t)*r*1.13f,b+Sin(t)*r*1.13f,z+.41f),
                    new(a+Cos(t)*r,b+Sin(t)*r,z+16.62f),.36f,0xb49877);
            }
        }
        else
        {
            int count=shell==1?1:3;
            float step=w/count;
            for(int j=0;j<count;j++)
            {
                V P(float u,float v)
                {
                    float rise=shell==1?Sin(u*PI):.68f+.47f*Sin((u+v)*PI);
                    return new(4+step*(j+u),3+h*v,z+.61f+rise*Min(23,step*.32f));
                }
                for(int i=0;i<30;i++)
                {
                    float a=i/30f,b=(i+1)/30f;
                    for(int k=0;k<8;k++)
                    {
                        float u=k/8f,v=(k+1)/8f;
                        byte mat=i is >=13 and <=16?Skylight:Ribbed;
                        Poly(P(a,u),P(b,u),P(b,v),P(a,v),mat==Skylight?0x819aa1:0x989891,mat);
                    }
                    var x1=P(a,1);var x2=P(b,1);
                    Poly(x1,x2,new(x2.X,x2.Y,z),new(x1.X,x1.Y,z),0x4f5b5b,Industrial);
                    if(i%2==0)Beam(x1,new(x1.X,x1.Y,z),.22f,Concrete);
                }
                if(count==3)
                    for(int k=0;k<8;k++)
                    {
                        V a=P(1,k/8f),b=P(1,(k+1)/8f);
                        Poly(a,b,new(b.X,b.Y,z),new(a.X,a.Y,z),0x898779,CladdingMetal);
                    }
            }
        }
    }
}
#endif
