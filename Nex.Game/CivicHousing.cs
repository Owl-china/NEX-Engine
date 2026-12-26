#if NEX_BETA
using System;
using static System.MathF;
using V=System.Numerics.Vector3;

namespace Nex.App;

internal sealed partial class CivicMesh
{
    void Bush(float x,float y,float z,float r)
    {
        int baseGreen=Pick([0x617142,0x57633c,0x4a603c,0x656939,0x747342,0x475b3c]);
        for(int k=0;k<14;k++)
        {
            float t=Tau*R(),length=Sqrt(R())*.85f;
            float radius=r*(.24f+.36f*R());
            float a=x+Cos(t)*length*r,b=y+Sin(t)*length*r;
            float c=z+r*(.42f+.76f*R()-.27f*length);
            int green=Shade(baseGreen,.77f+R()*.42f);
            Tube(a,b,c-radius*.78f,radius*.56f,radius,radius*.83f,green,5,Leaves);
            Tube(a,b,c,radius,.04f,radius*.91f,Shade(green,1.07f),5,Leaves);
        }
    }
    void Tree(float x,float y,float z,float r)
    {
        float h=r*(1.4f+R());
        Tube(x,y,z,.43f,.21f,h*1.22f,0x63503b,6,Timber);
        for(int j=0;j<4;j++)
        {
            float a=Tau*j/4+R()*.33f;
            V p=new(x+Cos(a)*r*.55f,y+Sin(a)*r*.55f,z+h+r*(.35f+R()*.55f));
            Beam(new(x,y,z+h*.55f),p,.16f,0x705743);
            Bush(p.X,p.Y,p.Z-r*.61f,r*(.41f+R()*.25f));
        }
        Bush(x,y,z+h+r*.46f,r*.69f);
    }

    void Planter(float x,float y,float z,float w,float h,float rise)
    {
        Box(x,y,z,w,h,rise,0xa7a498,Stone,0x514b35);
        int count=Math.Clamp((int)(Max(w,h)/2.8f),1,7);
        for(int i=0;i<count;i++)
        {
            float u=(i+.5f)/count;
            Bush(x+w*(w>h?u:.5f),y+h*(w>h?.5f:u),z+rise,Min(w,h)*(.45f+R()*.27f));
        }
    }

    void Porch(float x,float y,float z,float w,float d,float rise,int trim,int cover)
    {
        Box(x,y,z,w,d,.86f,0x9e9484,Timber);
        Box(x+.6f,y+d,z,w*.45f,1.14f,.43f,0x999487,Stone);
        int count=Math.Max(2,(int)Round(w/9));
        for(int k=0;k<=count;k++)
        {
            float a=x+.39f+(w-.78f)*k/count;
            Box(a-.65f,y+d-1.28f,z,1.31f,1.32f,1.96f,0x988368,Stone);
            Box(a-.34f,y+d-1.05f,z+1.93f,.69f,.71f,rise-1.9f,trim,Timber);
            Box(a-.63f,y+d-1.21f,z+rise-1.19f,1.26f,1.09f,.93f,trim);
        }
        Box(x,y+d-.71f,z+rise-.93f,w,.82f,.94f,trim,Timber);
        V a0=new(x-.7f,y-.16f,z+rise+2.21f),a1=a0+new V(0,d+.91f,-2.37f),e=new(w+1.4f,0,0);
        Poly(a0,a1,a1+e,a0+e,cover,Roof);
        Beam(a1,a1+e,.26f,Shade(cover,.84f));
        if(count<3)return;
        float bottom=z+1.11f,xx=x+w*.48f;
        for(float i=0;i<w*.5f;i+=1.25f)
            Box(xx+i,y+d-.96f,bottom,.19f,.21f,2.31f,Shade(trim,.83f),Timber);
        Box(xx,y+d-1.01f,bottom+2.3f,w*.52f,.41f,.28f,trim,Timber);
    }

    void Dwelling(int f)
    {
        int model=Number switch{1=>0,2=>1,3=>5,4=>4,5=>5,6=>3,7=>0,8=>2,9=>4,10=>3,20=>5,78=>2,_=>variant%6};
        bool victorian=style=="Victorian";
        bool barn=style=="Barn";
        bool small=W==30 || H==30;
        if(plan.Id is "CAHSE05" or "CAHSE06" or "CABHUT" or "CAFRMB")model=2;
        bool terrace=!small && model==5 && W>=54;
        bool wing=!small && !terrace && model is 0 or 1 or 3 or 4;
        float x=small?1.92f:terrace?2.07f:3.3f+W*.037f;
        float y=small?1.64f:3.37f+H*.042f;
        float w=W-x*(terrace?2:2.1f);
        float h=H-y-(small?4.2f:victorian?10.6f:12.65f);
        float main=wing?h*(model==4?.54f:.65f):h;
        int count=terrace?Math.Clamp((int)(w/29),2,4):1;
        float pitch=victorian?11.38f:small?10.96f:barn?19.0f:12.65f;
        byte finish=barn || small?Ribbed:roof==0x975d44?Clay:Roof;
        int roofColor=Number is 3 or 10?0x99583d:roof;
        float high=f*pitch+.72f;
        for(int k=0;k<count;k++)
        {
            float a=x+w*k/count,width=w/count;
            int c=k==0?wall:Shade(Pick(Pastel),.96f);
            Block(a,y,0,width,main,f,pitch,c,style);
            float rise=Min(18.86f,main*(model==2?.21f:.397f));
            if(terrace)
                Mansard(a+.28f,y,high,width-.56f,main,Min(10.7f,width*.31f));
            else
            {
                Hip(a,y,high,width,main,rise,roofColor,model is 1 or 2 or 3 || barn,finish);
                if(!small)
                {
                    Chimney(a+width*.23f,y+main*.43f,high,rise+2.61f,variant%2+1);
                    if(victorian || model==1)Chimney(a+width*.71f,y+main*.35f,high,rise+1.27f,2);
                    if(main>20 && rise>8 && model!=4)
                    {
                        int nd=Math.Clamp((int)(width/19.81f),1,4);
                        for(int i=0;i<nd;i++)
                        {
                            float u=a+width*(i+1)/(nd+1)-3.4f,v=y+main*.69f;
                            float z=high+rise*.27f;
                            Box(u,v,z,6.8f,main*.21f,rise*.48f,c,Siding);
                            float face=v+main*.21f;
                            Sheet(new(u+1,face+.05f,z+.77f),V.UnitX*4.8f,V.UnitZ*(rise*.48f-1.11f),Dark,Curtain);
                            Box(u+3.3f,face+.17f,z+.71f,.23f,.18f,rise*.48f-1,Trim);
                            Hip(u,v,z+rise*.48f,6.8f,main*.21f,2.31f,roofColor,true);
                        }
                    }
                }
            }
            if(!small && !wing && !barn)
                Porch(a+.9f,y+main,0,width*(terrace?.76f:.71f),5.19f,9.2f,Trim,roofColor);
        }
        if(wing)
        {
            float span=w*(.34f+.17f*seedV),d=h-main;
            bool left=model is 0 or 4;
            float a=left?x:x+w-span,b=y+main;
            int n=model==4?1:f;
            Block(a,b,0,span,d,n,pitch,wall,style);
            Hip(a,b,n*pitch+.67f,span,d,Min(12,d*.42f),roofColor,model%2==1,finish);
            float pw=w-span-1.61f;
            Porch(left?a+span+.37f:x+.93f,b,0,pw,Min(6.94f,d-.39f),9.5f,Trim,roofColor);
            if(victorian)
            {
                float radius=Min(span*.31f,7.64f),tx=a+span*.5f,ty=b+d-1.41f;
                for(int i=0;i<n;i++)
                {
                    float tz=i*pitch;
                    Tube(tx,ty,tz,radius,radius,pitch,Shade(wall,1.05f),8,Siding);
                    Tube(tx,ty,tz+2.58f,radius+.21f,radius+.21f,pitch*.55f,Dark,8,Glass);
                    Tube(tx,ty,tz+pitch-1.73f,radius+.62f,radius+.62f,.51f,Trim,8);
                    for(int j=0;j<8;j++)
                    {
                        float ang=Tau*j/8;
                        Tube(tx+Cos(ang)*radius,ty+Sin(ang)*radius,tz,.34f,.34f,pitch,Trim,6);
                    }
                }
                Tube(tx,ty,n*pitch,radius+.76f,.32f,radius*1.94f,roofColor,8,Roof);
            }
            if(model==4 && d>14 && pw>18)
            {
                float a0=x+w-16.32f;
                Box(a0,b+d*.53f,0,15.8f,d*.46f,8.5f,Shade(wall,.84f),Siding);
                Hip(a0,b+d*.53f,8.72f,15.8f,d*.46f,4.5f,roofColor);
                Box(a0+1.44f,b+d*.99f,0,12.9f,.27f,7.24f,0x878780,Ribbed);
            }
        }
        if(!small)
        {
            float yy=H-3.71f;
            for(int k=0;k<3;k++)Box(x+w*.53f,yy-4.89f+k*2.29f,0,4.56f,1.97f,.17f,Concrete,Stone);
            for(int k=0;k<4;k++)
                Bush(x+3.45f+k*3.74f,yy,0,1.4f+R()*1.2f);
            if(!terrace || variant%2==0)Tree(W-5.46f,H-6.53f,0,4.13f+R()*2.43f);
            if(!terrace && model!=4)
                Tree(W-4.11f,y+main*.41f,0,Min(5.4f,x*.94f));
            if(model==2 || model==1)
            {
                for(int j=0;j<6;j++)
                    Box(x+j*4.01f,yy,0,.4f,.42f,3.67f,0x93886f,Timber);
                for(int j=0;j<2;j++)Box(x,yy,.88f+j*1.66f,20.47f,.33f,.49f,0x968773,Timber);
            }
        }
    }
}
#endif
