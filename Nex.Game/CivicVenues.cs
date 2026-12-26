#if NEX_BETA
using System;
using static System.MathF;
using V=System.Numerics.Vector3;

namespace Nex.App;

internal sealed partial class CivicMesh
{
    void Amphitheatre()
    {
        bool arena=plan.Id.StartsWith("CASTL",StringComparison.Ordinal);
        int section=arena?plan.Id[^1]-'A':plan.Id[^1]-'1';
        bool flip=arena?section>=4:section==1;
        float depth=H-3.2f;
        int tiers=arena?22:18;
        float pitch=depth/tiers,rise=arena?1.57f:1.37f;
        int color=arena?(section%2==0?0x844737:0x6b4941):0x556661;
        int pales=arena?3:2;
        float block=(W-2)/pales;
        float step=Min(5.3f,block*.22f);
        // Every stair is generated inside the block it serves. Paired sections use
        // the same local coordinates, including the two numeric Hollywood Bowl IDs.
        float Y(float v)=>flip?1.6f+v:H-1.6f-v;
        for(int j=0;j<tiers;j++)
        {
            float a=Min(Y(j*pitch),Y((j+1)*pitch)),z=2.19f+j*rise,front=Y((j+.67f)*pitch);
            Box(1,a,0,W-2,pitch+.018f,z,0x8b8980,ConcretePanel,0x979487);
            for(int k=0;k<pales;k++)
            {
                float b=1+block*k,stair=b+(section%2==0?block*.12f:block*.79f);
                stair=Min(stair,b+block-step-.6f);
                Box(stair,a,z,step,pitch,.15f,0xb5ac92,Stone);
                Box(stair,Min(Y(j*pitch),Y((j+.5f)*pitch)),z-.32f,step,pitch*.5f,.47f,0xc3b598,Stone);
                if(j>0 && j%3==0)
                    for(int l=0;l<2;l++)
                    {
                        float side=stair+l*step;
                        Beam(new(side,Y((j-3)*pitch),z+3.9f-rise*3),new(side,Y(j*pitch),z+3.9f),.16f,Steel);
                        Beam(new(side,Y(j*pitch),z-rise),new(side,Y(j*pitch),z+3.9f),.17f,Steel);
                    }
                int n=(int)(block/3.09f);
                for(int i=0;i<n;i++)
                {
                    float x=b+(i+.5f)*block/n;
                    if(x>stair-1.77f && x<stair+step+1.77f)continue;
                    int paint=Shade(color,.87f+.24f*R());
                    Box(x-1.21f,front-1.12f,z+.58f,2.42f,2.24f,.44f,paint,Metal);
                    Box(x-1.11f,front+(flip?.93f:-1.19f),z+.92f,2.22f,.34f,1.86f,paint,Metal);
                    Box(x-.18f,front-.26f,z,.36f,.52f,.68f,Dark,Metal);
                }
            }
        }
        float top=2.19f+(tiers-1)*rise;
        Box(.39f,Y(depth)-(flip?.2f:1.13f),0,W-.78f,1.4f,top+4.65f,0x99948a,ConcretePanel);
        if(!arena)return;
        float rear=Y(depth)-.41f,edge=Y(depth*.67f),high=top+18;
        for(int j=0;j<=4;j++)
        {
            float a=1.37f+j*(W-2.74f)/4;
            Beam(new(a,rear,top),new(a,rear,high),.51f,Steel);
            Beam(new(a,rear,high-6),new(a,edge,high+2.42f),.31f,Slate);
            Beam(new(a,rear,high),new(a,edge,high+2.42f),.42f,Steel);
        }
        Poly(new(1,rear,high),new(W-1,rear,high),new(W-1,edge,high+2.5f),new(1,edge,high+2.5f),0x90928c,Ribbed);
        for(float p=1;p<W;p+=5.66f)Beam(new(p,rear,high+.18f),new(p,edge,high+2.73f),.16f,0x727770);
    }

    void SuspensionSpan()
    {
        const int oxide=0x9d4432,truss=0x813427,rail=0xa7513a;
        bool tower=plan.Id=="CASANF04";
        float cx=W*.5f,cy=H*.5f;
        Box(4,0,9.74f,W-8,H,2.33f,0x60534b,Metal,0x505151);
        Box(cx-1.28f,0,12.07f,2.56f,H,.74f,0xb7a589,Stone);
        for(int i=-1;i<=1;i+=2)
        {
            float x=cx+i*(cx-5.67f);
            Box(x-2.73f,0,11.94f,5.46f,H,.83f,Concrete,Stone);
            Box(x-1.45f,0,2.14f,2.9f,H,1.14f,truss,Metal);
            Box(x-2.41f,0,10.38f,4.82f,H,1.66f,oxide,Metal);
            Box(x-.36f,0,16.49f,.72f,H,.63f,rail,Metal);
            Box(x-.26f,0,14.32f,.52f,H,.35f,oxide,Metal);
            for(int j=0;j<20;j++)
            {
                float a=H*j/20,b=H*(j+1)/20;
                Beam(new(x,a,2.34f),new(x,b,10.81f),.52f,oxide);
                Beam(new(x,b,2.34f),new(x,a,10.81f),.46f,truss);
                Beam(new(x,a,2.16f),new(x,a,16.8f),.49f,rail);
                if(j%2==0)Box(cx+i*18.59f-.38f,a,12.11f,.76f,b-a,.075f,0xdedbd0,Metal);
            }
            Box(cx+i*2.26f-.32f,0,12.1f,.64f,H,.071f,0xd19d45,Metal);
            Box(cx+i*34.11f-.34f,0,12.1f,.68f,H,.071f,0xd6d0be,Metal);
            if(tower)
            {
                Box(x-6.4f,cy-9,0,12.8f,18,4,0x7e7970,Stone);
                for(int j=0;j<6;j++)
                {
                    float a=6.15f-j*.46f,b=7.17f-j*.55f,z=4+34*j;
                    Box(x-a,cy-b,z,2*a,2*b,34.13f,oxide,Metal);
                    for(int k=-1;k<=1;k+=2)
                    {
                        Box(x+k*(a-.41f)-.61f,cy-b-.55f,z,1.22f,2*b+1.1f,34.16f,rail,Metal);
                        Box(x-a-.33f,cy+k*(b-.66f)-.41f,z,2*a+.66f,.82f,34.16f,truss,Metal);
                    }
                }
                Tube(x,cy,208,.7f,.47f,2.07f,0xc26741,8,Light);
            }
            else
            {
                int j0=int.Parse(plan.Id[^2..])-9;
                float Cable(float a)=>24+151*Pow((j0+a)/3-1,2);
                for(int j=0;j<18;j++)
                {
                    float a=j/18f,b=(j+1)/18f;
                    Beam(new(x,a*H,Cable(a)),new(x,b*H,Cable(b)),1.37f,rail);
                    Beam(new(x,a*H,15.91f),new(x,a*H,Cable(a)),.29f,0x813d2d);
                    if(j%6==0)
                    {
                        Beam(new(x,a*H,12.5f),new(x,a*H,29.41f),.29f,Steel);
                        Beam(new(x,a*H,29.41f),new(x-3*i,a*H,30.1f),.26f,Steel);
                        Box(x-3*i-.97f,a*H-.55f,29.82f,1.94f,1.1f,.47f,Trim,Light);
                    }
                }
            }
        }
        if(!tower)return;
        for(int j=0;j<5;j++)
        {
            float z=41.67f+j*38.43f;
            Box(6,cy-3.86f,z,W-12,7.72f,6.49f,oxide,Metal);
            Box(6,cy-4.42f,z+6.4f,W-12,8.84f,.73f,rail,Metal);
            for(int k=0;k<13;k++)Box(8+k*5.86f,cy+3.86f,z,.62f,.5f,6.41f,rail,Metal);
        }
    }

    void FortressWall()
    {
        bool inward=plan.Id[^1] is 'C' or 'F';
        const int red=0x984e3e;
        void Run(bool across)
        {
            void Mass(float x,float y,float z,float w,float d,float h,int color,byte finish)
            {
                if(across)Box(x,y,z,w,d,h,color,finish);
                else Box(y,x,z,d,w,h,color,finish);
            }
            Mass(-.52f,9.81f,0,31.04f,10.38f,2.01f,0x817467,Stone);
            Mass(-.52f,10.78f,2,31.04f,8.44f,15.78f,red,Brick);
            Mass(-.52f,10.09f,16.91f,31.04f,9.82f,1.64f,0xb46c55,Brick);
            float tooth=inward?10.51f:15.33f;
            Mass(-.52f,tooth-.24f,18.42f,31.04f,4.45f,.67f,0xbb7861,Brick);
            for(int j=0;j<6;j++)
            {
                float a=j*5+.4f;
                Mass(a,tooth,18.51f,3.94f,3.98f,3.66f,red,Brick);
                Mass(a,tooth-.1f,22.12f,1.48f,4.18f,.98f,0xb9654d,Brick);
                Mass(a+2.46f,tooth-.1f,22.12f,1.48f,4.18f,.98f,0xb9654d,Brick);
                Mass(a+1.62f,tooth+4.01f,19.21f,.62f,.12f,1.89f,Dark,Metal);
                if(j%2==0)Mass(a,19.25f,2.16f,1.47f,.85f,14.86f,red,Brick);
            }
        }
        // C/E lie on lines of constant X. D/F lie on lines of constant Y.
        // The towers occupy separate A, B and G cells.
        Run(plan.Id[^1] is 'D' or 'F');
        if(plan.Id=="CAKRMW")Run(true);
    }

    void RoadsideSign()
    {
        bool letters=plan.Id is "CALA03" or "CALA13";
        float x=W/2,y=H/2;
        if(letters)
        {
            string word=plan.Id=="CALA03"?"HOLLY":"WOOD";
            float pitch=W/word.Length;
            for(int i=0;i<word.Length;i++)
            {
                float a=pitch*(i+.5f),b=y+.87f*Sin(i*2.17f),z=3.5f+1.19f*Sin(i*.84f);
                float w=pitch*.73f,t=22+R()*2.46f;
                V P(float u,float v)=>new(a+w*(u-.5f),b,z+t*v);
                Beam(new(a,b-1,.04f),new(a,b-1,t+z),.63f,0x676359);
                Beam(new(a,b-10,0),new(a,b-.92f,t*.69f+z),.45f,Steel);
                Beam(new(a-w*.53f,b-1.16f,z+t*.68f),new(a+w*.53f,b-1.16f,z+t*.68f),.4f,Steel);
                void Stroke(float u,float v,float s,float r)=>Beam(P(u,v),P(s,r),1.41f,0xe3dfcf);
                switch(word[i])
                {
                    case 'H':Stroke(0,0,0,1);Stroke(1,0,1,1);Stroke(0,.5f,1,.5f);break;
                    case 'L':Stroke(0,0,0,1);Stroke(0,0,1,0);break;
                    case 'Y':Stroke(.5f,0,.5f,.49f);Stroke(0,1,.5f,.49f);Stroke(1,1,.5f,.49f);break;
                    case 'W':Stroke(0,1,.25f,0);Stroke(.25f,0,.5f,.72f);Stroke(.5f,.72f,.75f,0);Stroke(.75f,0,1,1);break;
                    case 'D':case 'O':
                        bool round=word[i]=='O';
                        Stroke(0,round?.19f:0,0,round?.81f:1);
                        if(round){Stroke(0,.81f,.21f,1);Stroke(0,.19f,.21f,0);}
                        Stroke(round?.21f:0,1,.76f,1);Stroke(round?.21f:0,0,.76f,0);
                        Stroke(.76f,1,1,.79f);Stroke(1,.79f,1,.21f);Stroke(1,.21f,.76f,0);break;
                }
            }
            return;
        }
        bool screen=style=="Screen";
        float bottom=screen?14.93f:24.56f,top=screen?70.24f:52.74f;
        int count=screen?6:3;
        for(int i=0;i<count;i++)
        {
            float a=6+(H-12)*i/(count-1);
            Box(x-2.31f,a-1.49f,0,3.12f,2.98f,1.47f,Concrete,Stone);
            Box(x-1.39f,a-.75f,1.46f,1.39f,1.5f,top-1.46f,0x706963,Metal);
            Beam(new(2,a,.29f),new(x-1.22f,a,bottom+6),.61f,Steel);
            if(i<count-1)Beam(new(x-1.36f,a,.58f),new(x-1.36f,a+(H-12)/(count-1),bottom),.51f,Steel);
        }
        Box(x,2,bottom,2.08f,H-4,top-bottom,Dark,Metal);
        Box(x+2.09f,3.42f,bottom+1.62f,.24f,H-6.84f,top-bottom-3.24f,screen?0xc5c0b4:0x32545e,ConcretePanel);
        if(!screen)
        {
            for(int i=0;i<7;i++)
            {
                float v=7+i*5.73f;
                Box(x+2.36f,v,bottom+5.1f,.12f,3.66f,4+R()*8,0x9cafa1,Metal);
                Box(x+2.37f,v,bottom+18.31f,.15f,4.64f,3.61f,0xd3cba0,Metal);
            }
            for(int i=0;i<46;i++)
            {
                V P(int j)=>new(x+2.49f,H*.738f+9.64f*Cos(j*Tau/46),bottom+13.86f+9.64f*Sin(j*Tau/46));
                faces.Add(new(new(x+2.49f,H*.738f,bottom+13.86f),P(i),P(i+1),0xb5623b,Metal));
            }
        }
        Box(x-.64f,1,bottom-.78f,5.81f,H-2,.99f,0x696963,Metal);
        for(int i=0;i<5;i++)
        {
            float a=8+(H-16)*i/4;
            Beam(new(x+1,a,top),new(x+6,a,top+.4f),.22f,Steel);
            Box(x+4.91f,a-1.49f,top-.42f,1.91f,2.98f,.94f,0x595b57,Metal);
        }
    }
}
#endif
