#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;
namespace Nex.App;
public sealed partial class Ra2Game
{
    private void Benthic(float t)
    {
        for(int i=0;i<26;i++)
        {
            float u=Sample(251+i)*20-12;
            float v=(i%2==0?1:-1)*(2.74f+2.12f*Sample(89+i));
            float drift=.21f*Sin(t*.56f+4*i);
            float x=u*.94f+v*.34f+drift,y=-.34f*u+.94f*v;
            var center=DivePixel(x,_subterrain.ProjectHeight(x,y,10));
            float r=LifeZoom*(1.13f+1.24f*Sample(i+47));
            Renderer.FillGlow(center.X,center.Y+r,4*r,1.93f*r,.006f,.03f,.06f,.67f);
            for(int s=-1;s<=1;s+=2)
            for(int j=0;j<4;j++)
            {
                float pace=.26f*Cos(5*t+i+PI*j);
                var knee=center+new Vector2(s*r*(1.42f+.4f*Sin(j)),r*(j*.67f-1.52f));
                var foot=knee+new Vector2(s*r*(.57f+pace),r*(1.05f+.31f*j+pace));
                Renderer.DrawLine(center.X,center.Y,knee.X,knee.Y,.66f*LifeZoom,.61f,.49f,.34f,.64f);
                Renderer.DrawLine(knee.X,knee.Y,foot.X,foot.Y,.49f*LifeZoom,.58f,.61f,.51f,.58f);
            }
            Renderer.FillGlow(center.X,center.Y,r*1.72f,r*1.42f,.73f,.54f,.38f,.84f);
        }
    }
    private void Fringe(int stage,float t)
    {
        if(stage==17)
        {
            int j=0;
            foreach(var w in Bathymetry.Wells)
            {
                float y=_subterrain.ProjectHeight(w.X,w.Y,stage);
                Plume(w.X,y,t,j++,w.Z*1.96f,.14f,true);
                Bubbles(t+3*j,w.X,y,10,w.Z*2.12f);
            }
        }
        if(stage==18)
            for(int i=0;i<7;i++)
            {
                float x=5*(i-3);
                Thermal(x,_subterrain.ProjectHeight(x,Bathymetry.Stream(x),18),t,i,.54f);
            }
        if(stage==23)
            for(int i=0;i<764;i++)
            {
                float x=36*Sample(i+213)-18,y=31*Sample(i+418)-15;
                float bed=_subterrain.ProjectHeight(x,y,23);
                if(Abs(bed-y-3.81f)>.08f)continue;
                var p=DivePixel(x+.06f*Sin(t+i),bed-.81f*Sample(i+61));
                float r=LifeZoom*(.61f+1.12f*Sample(i+16));
                float glow=.54f+.35f*Sin(1.57f*t+i);
                Renderer.FillGlow(p.X,p.Y,r*4,r*3,.07f,.83f,.72f,glow*.43f);
                Renderer.FillGlow(p.X,p.Y,r,r,.51f,1,.9f,glow);
            }
        if(stage is 20 or 22 or 21)
        {
            bool fan=stage==20;
            for(int i=0;i<(fan?35:95);i++)
            {
                float x=36*Sample(37*i+78)-18;
                float y=(i%2==0?1:-1)*(5.64f+8*Sample(i+241))+(fan?-.37f*x-1.63f*Sin(.44f*x):.41f*x);
                float z=_subterrain.ProjectHeight(x,y,stage);
                var root=DivePixel(x,z);
                float h=(18+45*Sample(29*i+23))*LifeZoom;
                Renderer.FillGlow(root.X,root.Y,h*.39f,h*.13f,.012f,.03f,.063f,.42f);
                if(fan)
                {
                    float bias=Sin(i*6.11f);
                    float width=.42f+.49f*Sample(i*7+221);
                    float flow=.052f*Sin(t*1.35f+x);
                    void Twig(Vector2 p,float angle,float length,int level,int key)
                    {
                        float lean=Sin(angle)*width+.18f*bias+flow*(6-level);
                        var q=p+new Vector2(length*lean,-length*Cos(angle));
                        float c=.29f+.36f*Sample(key)+.036f*(5-level);
                        float weight=Max(.55f,h*.004f*level*level);
                        Renderer.DrawLine(p.X,p.Y,q.X,q.Y,weight,.48f*c,.24f+.23f*c,.28f+.19f*c,.59f);
                        if(level==1)
                        {
                            Renderer.FillGlow(q.X,q.Y,1.38f*LifeZoom,1.14f*LifeZoom,.91f,.56f,.27f,.43f);
                            return;
                        }
                        Twig(q,angle*.85f-.26f-.44f*Sample(key*7),length*.83f,level-1,key+17);
                        Twig(q,angle*.86f+.23f+.46f*Sample(key*3),length*.81f,level-1,key*2+7);
                        if(level==4)Twig(q,angle+.11f,length*.91f,3,key+9);
                    }
                    for(int j=-1;j<=1;j++)Twig(root,j*.71f,.33f*h,5,122*i+j+3);
                    continue;
                }
                if(stage==21)
                {
                    for(int j=0;j<8;j++)
                    {
                        float a=j*3.81f+.3f*t;
                        var q=root+new Vector2(.19f*h*Cos(a),.064f*h*Sin(a));
                        Renderer.FillGlow(q.X,q.Y,LifeZoom*2,LifeZoom*1.5f,.76f,.56f,.96f,.52f);
                    }
                    continue;
                }
                for(int m=0;m<9;m++)
                {
                    float len=h*(.46f+.74f*Sample(i*11+m));
                    var p=root;
                    for(int j=1;j<=13;j++)
                    {
                        float u=j/13f;
                        float bend=u*(.058f*(m-4)+.23f*Sin(x+.86f*t-u*2)+.09f*Sin(m*.77f+u*6+t)+.21f*u);
                        var q=root+new Vector2(bend*len,-u*len);
                        Renderer.DrawLine(p.X,p.Y,q.X,q.Y,LifeZoom*(1.91f-1.32f*u),.31f+.43f*u,.11f+.19f*u,.123f+.14f*u,.76f);
                        if(j%3==0)Renderer.DrawLine(p.X,p.Y,p.X+LifeZoom*4*Cos(j+m),p.Y-LifeZoom*3,LifeZoom*.87f,.68f,.37f,.25f,.54f);
                        p=q;
                    }
                }
            }
        }
    }
    private void Medusa(int id,float t)
    {
        float k=Sample(id+138),phase=Tau*Sample(id+294);
        float beat=phase+t*(1.39f+.71f*k);
        float pulse=Pow(.5f+.5f*Sin(beat),2.15f);
        bool close=id>=14;
        float x=34*Sample(124+id)-17+.78f*Sin(.32f*t+phase);
        float y=Bathymetry.Thalweg(x)+6.13f*(Sample(72+id)-.53f)+1.12f*Sin(.4f*t+phase)-pulse*.43f;
        if(id==14){x=-2.92f+.89f*Sin(.32f*t);y=.28f-.84f*pulse-.86f*Cos(.41f*t);k=.97f;}
        if(id==15){x=4.91f+1.04f*Sin(.37f*t);y=-4.63f-.66f*pulse-.52f*Cos(.43f*t);k=.76f;}
        var center=DivePixel(x,y);
        float size=(7+17*k*k)*LifeZoom*(close?1.86f:.86f);
        float angle=.23f*Sin(t*.44f+phase)-.13f;
        var (s,c)=SinCos(angle);
        float alpha=.32f+.48f*k;
        float red=id%3==0?.53f:.31f;
        float green=id%3==0?.72f:.78f;
        float light=.78f+.15f*Sin(beat+.83f);
        Vector2 Project(float px,float py)=>new(center.X+size*(c*px+s*py),center.Y+size*(c*py-s*px));
        Vector2 Bell(float r,float a)
        {
            float rad=Sin(r*(1.64f+.19f*pulse))*(1-.21f*pulse*r+.021f*Cos(16*a)*r*r);
            float level=-(.71f+.32f*pulse)*Cos(r*1.54f)+.041f*Sin(a*16+beat)*r*r*r;
            return Project(rad*Cos(a),level+.32f*rad*Sin(a));
        }
        Renderer.FillGlow(center.X,center.Y,size*2.54f,size*2.07f,.11f,.4f,.65f,.116f*light);
        // 口腕褶边和边缘细丝随伞部收缩向后传递位移。
        int strands=close?34:14;
        for(int m=0;m<strands;m++)
        {
            float a=Tau*m/strands;
            bool arm=m<4;
            var prev=arm?Project(.17f*Cos(m*1.57f),-.22f):Bell(1,a);
            float len=arm?1.51f+.78f*Sample(id*24+m):1.02f+2.23f*Sample(61*id+m);
            int steps=close?36:16;
            for(int j=1;j<=steps;j++)
            {
                float u=j/(float)steps,lag=beat-3.66f*u;
                float dx=(.37f+.32f*Sin(lag))*u*u+.15f*u*Sin(m*2+u*8-t*1.1f);
                float px=arm?.24f*Sin(5*u+1.59f*m+lag*.4f)+.074f*Sin(u*41+t+m)+dx:
                    Cos(a)*(.97f-.46f*u-.22f*pulse)+dx;
                float py=(arm?-.14f:.32f*Sin(a))+len*u*(.95f+.055f*Sin(lag));
                var q=Project(px,py);
                float width=arm?.11f+.064f*Sin(m+u*31):.014f;
                Renderer.DrawLine(prev.X,prev.Y,q.X,q.Y,Max(.56f,size*width*(1-.82f*u)),
                    red+.17f,green,.95f,alpha*(arm?.34f:.48f)*(1-.83f*u));
                if(arm)Renderer.DrawLine(prev.X,prev.Y,q.X,q.Y,.61f*LifeZoom,.76f,.9f,.95f,.32f*alpha*(1-u));
                prev=q;
            }
        }
        int seg=close?64:32,bands=close?10:5;
        for(int m=0;m<seg;m++)
        {
            float a=Tau*m/seg,b=Tau*(m+1)/seg;
            for(int j=0;j<bands;j++)
            {
                float u=j/(float)bands;
                var p=Bell(u,a);var q=Bell(u,b);
                var v=Bell(u+1f/bands,a);var w=Bell(u+1f/bands,b);
                float tint=(.26f+.11f*Cos(a+1.5f)+.043f*Cos(8*a)+.071f*Cos(a*3+u*6+beat)+.21f*u*u)*light;
                Renderer.FillTriangle(p.X,p.Y,v.X,v.Y,w.X,w.Y,red,green,.98f,alpha*tint);
                Renderer.FillTriangle(p.X,p.Y,w.X,w.Y,q.X,q.Y,red,green,.98f,alpha*tint);
                if(m%(seg/16)==0)Renderer.DrawLine(p.X,p.Y,v.X,v.Y,size*.012f+.33f,.71f,.9f,.98f,.34f*alpha*light);
                if(j==bands-1)Renderer.DrawLine(v.X,v.Y,w.X,w.Y,.74f+size*.016f,.68f,.88f,.96f,alpha*.51f);
            }
        }
        for(int m=0;m<4;m++)
        {
            float a=m*PI*.5f+phase;
            var p=Project(.24f*Cos(a),-.35f+.13f*Sin(a));
            Renderer.FillGlow(p.X,p.Y,.31f*size,.19f*size,.86f,.78f,.63f,.6f*alpha*light);
            for(int j=0;j<12;j++)
            {
                float b=j*.46f+a;
                var q=Project(.24f*Cos(a)+.134f*Cos(b),-.35f+.13f*Sin(a)+.086f*Sin(b));
                Renderer.FillGlow(q.X,q.Y,size*.052f,size*.044f,.92f,.84f,.72f,.39f*alpha);
            }
        }
    }
}
#endif



