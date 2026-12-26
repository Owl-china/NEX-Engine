#if NEX_BETA
using System;
using static System.MathF;
using V=System.Numerics.Vector3;

namespace Nex.App;

internal sealed partial class CivicMesh
{
    void RecessedArch(V o,V axis,V outward,float halfWidth,float spring,float depth,int voussoir)
    {
        V P(float angle,float radius,float extrude)=>o+axis*(radius*Cos(angle))+V.UnitZ*(spring+Sin(angle)*radius)+outward*extrude;
        float band=halfWidth*.269f;
        for(int k=0;k<17;k++)
        {
            float a=k*PI/17,b=(k+1)*PI/17;
            int c=Shade(voussoir,(k==8?1.06f:.92f)+.08f*R());
            float d=k==8?.42f:.2f;
            Poly(P(a,halfWidth,d),P(b,halfWidth,d),P(b,halfWidth+band,d),P(a,halfWidth+band,d),c,Stone);
            Poly(P(a,halfWidth,d),P(b,halfWidth,d),P(b,halfWidth,-depth),P(a,halfWidth,-depth),Shade(c,.68f),Stone);
        }
        for(int i=-1;i<=1;i+=2)
        {
            var p=o+axis*(i*halfWidth)+outward*.2f;
            Poly(p,p+axis*(band*i),p+axis*(band*i)+V.UnitZ*spring,p+V.UnitZ*spring,voussoir,Stone);
            Poly(p,p-outward*(depth+.2f),p-outward*(depth+.2f)+V.UnitZ*spring,p+V.UnitZ*spring,Shade(voussoir,.65f),Stone);
        }
    }

    void Chapel(int floors)
    {
        bool vault=plan.Id is "CATRAN01" or "CATRAN02";
        bool white=Number==97 || plan.Id=="CATRAN02";
        int masonry=white?0xc9c2b2:vault?0x867a68:0x9e7960;
        int tiles=white?0x59696c:vault?0x444847:0x6b655f;
        float w=W*(vault?.65f:.48f),d=H*.68f,h=vault?20.48f:32.76f;
        float x=(W-w)*.5f,y=H*(vault?.14f:.11f),ridge=Min(18.5f,w*.35f);
        Box(x-2,y-2,0,w+4,d+4,1.31f,Concrete,Stone);
        Box(x,y,1.23f,w,d,h,masonry,white || vault?Stone:Brick);
        V peak=new(x+w/2,y+d,h+ridge+1);
        foreach(float j in new[]{y,y+d})
        {
            V a=new(x-.93f,j,h+.81f),b=new(x+w+.93f,j,h+.81f),t=new(peak.X,j,peak.Z);
            faces.Add(new(a,b,t,masonry,Stone));
            if(j==y)continue;
            V front=V.UnitY*(d+2.24f);
            a+=V.UnitY*1.12f;b+=V.UnitY*1.12f;t+=V.UnitY*1.12f;
            Poly(a,t,t-front,a-front,tiles,Roof);Poly(b,t,t-front,b-front,tiles,Roof);
            Beam(t,t-front,.58f,0x736b5e);
            Beam(a,t,.53f,Trim);Beam(b,t,.53f,Trim);
        }
        int bays=vault?3:6;
        for(int i=0;i<bays;i++)
        {
            float sy=y+d*(i+.5f)/bays,wx=x+w;
            float r=Min(2.61f,d/bays*.27f),height=h*.53f;
            var o=new V(wx+.23f,sy,5.41f);
            Sheet(o-V.UnitY*r,V.UnitY*2*r,V.UnitZ*height,0x253941,Glass);
            RecessedArch(o,V.UnitY,V.UnitX,r,height,.27f,Shade(masonry,1.19f));
            for(int k=0;k<12;k++)
            {
                V P(int n)=>o+V.UnitZ*height+V.UnitY*(r*Cos(n*PI/12))+V.UnitZ*(r*Sin(n*PI/12));
                faces.Add(new(o+V.UnitZ*height,P(k),P(k+1),0x344850,Glass));
            }
            Beam(o+V.UnitX*.31f,o+V.UnitX*.31f+V.UnitZ*(height+r),.24f,Shade(masonry,1.14f));
            for(int wing=0;wing<2;wing++)
            {
                float a=wing==0?x-2.66f:wx-.19f,b=y+i*d/bays;
                Box(a,b,1.1f,2.83f,2.01f,h*.73f,masonry,Stone);
                Box(a-.29f,b-.29f,1+h*.73f,3.41f,2.59f,.76f,Concrete,Stone);
            }
        }
        float scale=Min(1.24f,W/63);
        float tx=white?x+w*.12f:x+w*.71f,ty=y+d-6;
        float side=(vault?10.3f:16.81f)*scale,rise=vault?h+14:h+floors*4.92f;
        if(white || !vault)
        {
            Box(tx-side*.5f,ty-side*.5f,0,side,side,rise,masonry,white?Stone:Brick);
            for(int j=1;j<=3;j++)
                Box(tx-side*.5f-.61f,ty-side*.5f-.61f,j*rise/3-1,side+1.22f,side+1.22f,1.43f,Shade(Trim,.93f),Stone);
            for(int k=0;k<3;k++)
            {
                float a=(k-1)*side*.236f;
                Box(tx+a-1.22f,ty+side*.5f,rise-10.2f,2.44f,.31f,7,0x292c29,Ribbed);
                Box(tx+side*.5f,ty+a-1.22f,rise-10.2f,.31f,2.44f,7,0x292c29,Ribbed);
            }
            float spire=white?22:33;
            Hip(tx-side*.5f-1,ty-side*.5f-1,rise+.26f,side+2,side+2,spire,tiles);
            Beam(new(tx,ty,rise+spire),new(tx,ty,rise+spire+7),.34f,0x62513b);
            Beam(new(tx-1.91f,ty,rise+spire+4.86f),new(tx+1.91f,ty,rise+spire+4.86f),.32f,0x62513b);
        }
        float mid=vault?W*.48f:W*(white?.59f:.416f);
        float frontY=y+d;
        for(int j=0;j<4;j++)Box(mid-7+j*.21f,frontY,j*.38f,14-j*.42f,6.1f-j*1.2f,.39f,Concrete,Stone);
        Box(mid-3.88f,frontY,1.43f,7.76f,.83f,11.72f,0x49382c,Timber);
        RecessedArch(new(mid,frontY+.94f,1.44f),V.UnitX,V.UnitY,3.85f,9.1f,1.02f,Trim);
        for(int j=-1;j<=1;j+=2)Box(mid+j*3.52f-.44f,frontY+.74f,6.3f,.88f,.47f,1.6f,Steel,Metal);
        if(vault)
        {
            Box(mid-.46f,frontY+.16f,h-4.1f,.91f,.61f,7.32f,Trim,Stone);
            Box(mid-2.37f,frontY+.16f,h+.42f,4.74f,.61f,.91f,Trim,Stone);
        }
        for(int i=0;i<4;i++)Bush(x+w+4.91f,y+(i+.3f)*d/4,0,1.56f+R()*2);
    }

    void Keep(int floors)
    {
        int c=Number==98?0xa58973:0xab9f87;
        float x=W*.5f,y=H*.5f,r=Min(W,H)*.139f;
        float high=floors*7.1f;
        float w=W*.77f,d=H*.71f,a=(W-w)/2,b=(H-d)/2;
        Block(a,b,0,w,d,3,high/3,c,"Castle");
        Hip(a-1,b-1,high+.52f,w+2,d+2,18,0x5e5e58,false,Roof);
        for(int k=0;k<4;k++)
        {
            float tx=a+(k%2)*w,ty=b+(k/2)*d;
            float t=high+(k==3?24:12);
            Tube(tx,ty,0,r,r*.87f,t,c,20,Stone);
            for(int j=1;j<=4;j++)
            {
                Tube(tx,ty,t*j/4-1.34f,r*.98f,r*1.01f,1.37f,0x968773,20,Stone);
                for(int i=0;i<3;i++)
                {
                    V P(float q,float z)=>new(tx+r*.99f*Cos(q),ty+r*.99f*Sin(q),z);
                    float p=i*PI/4;
                    Poly(P(p-.077f,t*j/4-8),P(p+.077f,t*j/4-8),P(p+.077f,t*j/4-3),P(p-.077f,t*j/4-3),0x353738,Glass);
                }
            }
            Tube(tx,ty,t,r*1.12f,.43f,r*1.87f,0x535c5f,20,Roof);
            Tube(tx,ty,t+r*1.87f,.38f,.1f,4.75f,0x967f4f,8);
        }
        Box(x-7,b+d-1,0,14,4,19,0x544336,Timber);
        RecessedArch(new(x,b+d+3.12f,.35f),V.UnitX,V.UnitY,6.44f,13,2,Trim);
    }


    void StoneGate(int f)
    {
        if(plan.Id=="CASTL04")
        {
            float spanHeight=177;
            V Curve(float s,int k)
            {
                float u=2*s-1,dist=H*.45f*u,t=spanHeight*(1-(Cosh(2.68f*u)-1)/(Cosh(2.68f)-1));
                float r=2.74f+Pow(Abs(u),1.73f)*6.41f;
                V tangent=V.Normalize(new V(0,H*.45f,-spanHeight*2.68f*Sinh(2.68f*u)/(Cosh(2.68f)-1)));
                V normal=V.Cross(tangent,V.UnitX);
                return new V(W*.5f,H*.5f+dist,t)+r*(Cos(k*Tau/3)*V.UnitX+Sin(k*Tau/3)*normal);
            }
            for(int j=0;j<84;j++)
            {
                float a=j/84f,b=(j+1)/84f;
                for(int k=0;k<3;k++)
                    Poly(Curve(a,k),Curve(a,k+1),Curve(b,k+1),Curve(b,k),
                        Shade(0xbfc4c3,.94f+R()*.074f),Metal);
            }
            for(int j=0;j<2;j++)
                Box(W*.5f-9,H*(j==0?.05f:.95f)-8.9f,-.29f,18,17.8f,1.01f,Concrete,Stone);
            return;
        }
        float x=W*.5f,y=H*.5f,height=f*10.47f,width=W*.83f,d=H*.42f;
        float r=width*.213f,spring=height*.456f;
        float front=y+d/2,back=front-d,span=width*.5f-r;
        int color=0xc3b497;
        for(int j=0;j<2;j++)
        {
            float a=j==0?x-width/2:x+r;
            Box(a,back,0,span,d,spring+r,color,Stone);
            for(int i=0;i<4;i++)
            {
                float z=i switch{0=>0,1=>4.71f,2=>spring-1.73f,_=>spring};
                Box(a-.54f,back-.86f,z,span+1.08f,d+1.72f,i==0?3.87f:1.02f,Shade(color,.94f),Stone);
            }
            Box(a+span*.206f,front,8,span*.59f,.88f,spring-13,0x807564,Stone);
            for(int i=0;i<4;i++){
                float u=a+1.41f+i*(span-2.82f)/3;
                Tube(u,front+.47f,5.84f,.97f,.76f,spring-7.58f,0xcfc2ab,16,Stone);
            }
        }
        V Q(float a,float yy)=>new(x+r*Cos(a),yy,spring+r*Sin(a));
        for(int k=0;k<32;k++)
        {
            float a=PI*k/32,b=PI*(k+1)/32;
            V p=Q(a,front),q=Q(b,front);
            Poly(p,q,new(q.X,front,spring+r+.2f),new(p.X,front,spring+r+.2f),color,Stone);
            Poly(p,q,Q(b,back),Q(a,back),0x897961,Stone);
        }
        Box(x-width/2,back,spring+r,width,d,height-spring-r,color,Stone);
        RecessedArch(new(x,front+.24f,0),V.UnitX,V.UnitY,r,spring,1,Trim);
        for(int i=0;i<3;i++)Box(x-width/2-1-i*.41f,back-1-i*.41f,height-4+i*1.67f,width+2+.82f*i,d+2+.82f*i,1.65f,Shade(Trim,.89f+i*.048f),Stone);
        for(float u=x-width/2+1;u<x+width/2-1;u+=2.59f)
            Box(u,front,height-7,1.23f,.68f,2.53f,0xd0c1a7,Stone);
        Coping(x-width/2,back,height+.98f,width,d,1.26f,0xb6a78d);
    }

    void Pyramid(int f)
    {
        bool mayan=plan.Id.StartsWith("CAMEX",StringComparison.Ordinal)||plan.Id=="MAYAN";
        float x=W*.5f,y=H*.5f;
        float height=mayan?Min(H,W)*.46f:plan.Id switch
        {
            "CAEGYP06"=>14.56f,"CAEGYP02"=>64.78f,"CAEGYP04"=>96.41f,"CAEGYP05"=>85.2f,_=>101.17f
        };
        if(plan.Id=="CAMEX05")height=8.59f;
        int courses=mayan?(plan.Id=="CAMEX05"?3:f<=3?6:9):Math.Max(17,(int)(height*.77f));
        float cap=mayan?.37f:plan.Id=="CAEGYP06"?.42f:.038f;
        int c=mayan?0x998c6c:plan.Id switch{"CAEGYP05"=>0xb7976a,"CAEGYP04"=>0xc6ab81,"CAEGYP06"=>0xa88a66,_=>0xbfa37c};
        for(int i=0;i<courses;i++)
        {
            float p=(float)i/courses,q=(i+1f)/courses;
            float a=(1-p*(1-cap))*(x-1),b=(1-p*(1-cap))*(y-1);
            float z=p*height,s=(q-p)*height;
            int stone=Shade(c,.89f+R()*.15f);
            if(mayan)
            {
                Box(x-a,y-b,z,a*2,b*2,s+.035f,stone,Stone);
                Box(x-a-.32f,y-b-.32f,z+s-.67f,a*2+.64f,b*2+.64f,.69f,Shade(c,1.08f),Stone);
            }
            else
            {
                float edge=Min(.21f,a*.08f);
                V P(int k,float inset,float zz)=>new(x+(k is 0 or 3?-a+inset:a-inset),y+(k<2?-b+inset:b-inset),zz);
                for(int k=0;k<4;k++)
                {
                    int m=(k+1)%4;
                    Poly(P(k,0,z),P(m,0,z),P(m,edge,z+s),P(k,edge,z+s),stone,Stone);
                }
                Poly(P(0,edge,z+s),P(1,edge,z+s),P(2,edge,z+s),P(3,edge,z+s),stone,Stone);
            }
        }
        if(!mayan)return;
        float sx=x*cap,sy=y*cap;
        int steps=Math.Max(8,(int)(height*1.22f));
        float stair=Min(x,y)*.18f;
        for(int i=0;i<steps;i++)
        {
            float z=height*i/steps,t=(float)i/steps;
            float a=x-1-(x-1-sx)*t,b=y-1-(y-1-sy)*t;
            Box(x-stair,y+b-(y-1-sy)/steps-.22f,z-1,2*stair,(y-1-sy)/steps+1.04f,1+height/steps,Shade(c,1.05f),Stone);
            Box(x+a-(x-1-sx)/steps-.22f,y-stair,z-1,(x-1-sx)/steps+1.04f,2*stair,1+height/steps,c,Stone);
        }
        for(int i=-1;i<=1;i+=2)
        {
            Beam(new(x+i*stair,H-1,1),new(x+i*stair,y+sy,height+1),1.14f,c);
            Beam(new(W-1,y+i*stair,1),new(x+sx,y+i*stair,height+1),1.14f,c);
        }
        if(plan.Id=="CAMEX05")return;
        Box(x-sx,y-sy,height,2*sx,2*sy,9.64f,c,Stone);
        Box(x-sx-1,y-sy-1,height+9.61f,2*sx+2,2*sy+2,1.92f,Shade(c,.94f),Stone);
        Box(x-2.42f,y+sy,height,4.84f,.29f,7.97f,0x3e352c);
        Box(x+sx,y-2.42f,height,.29f,4.84f,7.97f,0x423d31);
        if(plan.Id is "MAYAN" or "CAMEX01")
        {
            Tube(x,y,height+11.54f,5.31f,3,2.06f,0x686965,8);
            Tube(x,y,height+13.6f,3,.31f,8.3f,0x81b2ae,6,Glass);
        }
    }

    void Clockhouse(int f)
    {
        float x=W*.5f,y=H*.5f;
        bool russian=plan.Id.StartsWith("CARUS",StringComparison.Ordinal);
        bool clock=plan.Id!="CARUS02A" && plan.Id!="CARUS02B";
        float s=Min(W,H)*(russian?.69f:.77f),a=x-s/2,b=y-s/2,t=10.04f*(f-3f);
        int c=russian?0x984f3e:Number==92?0xb5a588:0x9f8967;
        Block(a,b,0,s,s,f-3,10.04f,c,"Clock");
        if(russian)
        {
            // The tower footing spans its cell and receives a wall along any of its four sides.
            Box(0,0,0,W,H,2.17f,0x89786b,Stone);
            Box(.22f,.22f,2.14f,W-.44f,H-.44f,16.26f,c,Brick);
            Box(.01f,.01f,18.36f,W-.02f,H-.02f,1.36f,0xb76950,Brick);
            for(int j=0;j<6;j++)
            {
                Box(.47f+j*5,H-4.34f,19.57f,3.97f,3.82f,3.54f,c,Brick);
                Box(W-4.34f,.47f+j*5,19.57f,3.82f,3.97f,3.54f,c,Brick);
            }
        }
        Box(a-1.5f,b-1.5f,t-.69f,s+3,s+3,2.19f,Trim,Stone);
        int paint=russian?0x52705f:0x525859;
        float radius=Min(s*.34f,10.24f),d=radius*2+4.33f;
        Box(a,b,t+1.5f,s,s,d,c,russian?Brick:Stone);
        float top=t+d+1.45f;
        for(int j=0;j<2;j++)
        {
            V o=j==0?new(x,b+s+.32f,t+1.5f+d*.5f):new(a+s+.32f,y,t+1.5f+d*.5f);
            V dir=j==0?V.UnitX:V.UnitY,forward=j==0?V.UnitY:V.UnitX;
            if(clock)
            {
                int dial=russian?0x343d45:0xe3dcc2,hands=russian?0xd9b675:0x333333;
                V C(int k,float r)=>o+r*(dir*Cos(k*Tau/48)+V.UnitZ*Sin(k*Tau/48));
                for(int k=0;k<48;k++)
                {
                    faces.Add(new(o,C(k,radius),C(k+1,radius),dial,Metal));
                    Beam(C(k,radius),C(k+1,radius),.43f,0x947c51);
                    if(k%4==0)Beam(C(k,radius*.83f),C(k,radius*.95f),.21f,hands);
                }
                Beam(o+forward*.22f,C(17,radius*.61f)+forward*.22f,.31f,hands);
                Beam(o+forward*.18f,C(5,radius*.81f)+forward*.18f,.24f,hands);
            }
            else for(int k=-2;k<=2;k++)
                Sheet(o+dir*(k*3.33f-1)-V.UnitZ*5.12f,dir*2,V.UnitZ*11.67f,Dark,Ribbed);
        }
        Box(a-.81f,b-.81f,top,s+1.62f,s+1.62f,1.54f,Trim,Stone);
        Hip(a-.72f,b-.72f,top+1.54f,s+1.44f,s+1.44f,11.32f,paint,false,Copper);
        if(russian)
        {
            Box(x-5,y-5,top+9.4f,10,10,8,0xe0d5be,Stone);
            for(int i=-1;i<=1;i++)Box(x-1+3*i,y+5,top+10.53f,2,.18f,5.93f,Dark,Glass);
            Tube(x,y,top+17,9,.36f,23,paint,8,Copper);
            Tube(x,y,top+39,.64f,.24f,5.21f,0xc4984c);
        }
        else
        {
            Tube(x,y,top+9,5,.57f,16,0x576b65,8,Copper);
            Tube(x,y,top+24,.59f,.31f,7,0x947949);
        }
    }
}
#endif
