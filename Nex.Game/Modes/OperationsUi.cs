using System;
using Nex.Engine;
using Ink = (byte R, byte G, byte B);

namespace Nex.App;

// Shared design coordinates. Both hit tests and rendering go through the same scale.
internal readonly struct OpsCanvas
{
    public static readonly Ink Snow=(235,244,248), Mist=(146,167,182), Amber=(255,191,101),
        Ice=(97,219,250), Red=(255,107,89), Night=(6,13,20), Steel=(21,37,49);
    public readonly float S,W,H,X,Y;
    public float Opacity {get;init;}=1;
    public bool FineText { get; init; }
    public bool Passive { get; init; }
#if NEX_BETA
    internal MenuLabels? Labels {get;init;}
#endif
    private readonly SpriteRenderer? _renderer;
    public SpriteRenderer R => _renderer!;
    public OpsCanvas(InputState input,int width,int height,SpriteRenderer? renderer=null,float scale=0)
    {
        S=scale>0 ? scale : Math.Max(.01f,Math.Min(width/1440f,height/810f));
        W=width/S; H=height/S; X=input.MouseX/S; Y=input.MouseY/S; _renderer=renderer;
    }
    public bool Hit(float x,float y,float w,float h)=>!Passive && X>=x && X<x+w && Y>=y && Y<y+h;
    public void Box(float x,float y,float w,float h,Ink c,float a=1)
        =>_renderer?.Fill(x*S,y*S,w*S,h*S,c.R/255f,c.G/255f,c.B/255f,a*Opacity);
    public void Line(float x,float y,float u,float v,Ink c,float a=1,float t=1)
        =>_renderer?.DrawLine(x*S,y*S,u*S,v*S,Math.Max(.85f,t*S),c.R/255f,c.G/255f,c.B/255f,a*Opacity);
    public void Glow(float x,float y,float radius,Ink c,float a=1)
        =>_renderer?.FillGlow(x*S,y*S,radius*S,radius*S,c.R/255f,c.G/255f,c.B/255f,a*Opacity);
    public void Dot(float x,float y,float radius,Ink c,float a=1)
        =>_renderer?.AddCircle(x*S,y*S,radius*S,radius*S,c.R/255f,c.G/255f,c.B/255f,a*Opacity,16);
    public void Text(string label,float x,float y,float size,Ink c,float a=1,float anchor=0,float max=0)
    {
        if(string.IsNullOrEmpty(label))return;
        a*=Opacity;
        float px=size*S;
#if NEX_BETA
        if(Labels!=null){Labels.Add(label,px,FineText);return;}
#endif
        if(a<=.001f)return;
        if(max>0 && UiText.Measure(label,px,FineText).Width>max*S)
        {
            int lo=0,hi=label.Length;
            while(hi-lo>1)
            {
                int mid=(lo+hi)/2;
                if(UiText.Measure(label[..mid]+"…",px,FineText).Width<=max*S)lo=mid;else hi=mid;
            }
            label=label[..lo]+"…";
        }
        float left=x*S-(anchor==0?0:UiText.Measure(label,px,FineText).Width*anchor);
#if NEX_BETA
        UiText.DrawMenu(R,label,left,y*S,px,c,a,FineText);
#else
        UiText.Draw(R,label,left,y*S,px,c,a,FineText);
#endif
    }
    public void Corners(float x,float y,float w,float h,Ink c,float len=12,float a=.75f)
    {
        for(int i=0;i<4;i++)
        {
            float u=x+(i%2)*w,v=y+(i/2)*h;
            Line(u,v,u+(i%2==0?len:-len),v,c,a,1.4f);
            Line(u,v,u,v+(i<2?len:-len),c,a,1.4f);
        }
    }
    public void Ring(float x,float y,float rx,float ry,Ink c,float a,int steps=44,bool dash=false)
    {
        float u=x+rx,v=y;
        for(int i=1;i<=steps;i++)
        {
            float f=i*MathF.Tau/steps,p=x+rx*MathF.Cos(f),q=y+ry*MathF.Sin(f);
            if(!dash || i%2==0) Line(u,v,p,q,c,a);
            u=p;v=q;
        }
    }
    public void Beacon(float x,float y,Ink c,float time,bool active=false,float lift=0)
    {
        float t=time*.55f%1, r=active?17:10;
        Glow(x,y,active?46:22,c,.32f);
        Ring(x,y,r, r*.54f,c,.9f);
        Ring(x,y,r+4,(r+4)*.54f,c,.48f);
        Ring(x,y,r+34*t,(r+34*t)*.54f,c,.62f*(1-t));
        Dot(x,y,3,Snow);Glow(x,y,10,c,.85f);
        if(lift<=0)return;
        Line(x,y,x,y-lift,c,.85f);
        Glow(x,y-lift,22,c,.48f);Dot(x,y-lift,3,Snow);
        Ring(x,y-lift,r,r*.55f,c,.94f);
        Ring(x,y-lift,r+4,(r+4)*.55f,c,.47f);
    }
    public void Arc(float x,float y,float u,float v,float rise,Ink c,float time)
    {
        float p=x,q=y,t=(time*.22f)%1;
        for(int i=1;i<=84;i++)
        {
            float f=i/84f,b=x+(u-x)*f,d=y+(v-y)*f-4*rise*f*(1-f);
            float z=Math.Clamp(1-(t-f)*7,0,1);
            if(f>t)z=0;
            Line(p,q,b,d,c,.52f+z*.48f,1.1f);
            Line(p,q,b,d,c,.05f+z*.1f,5);
            p=b;q=d;
        }
        p=x+(u-x)*t;q=y+(v-y)*t-4*rise*t*(1-t);
        Glow(p,q,10,c,.65f);Dot(p,q,1.8f,Snow);
    }
    public void Option(string name,float x,float y,float w,float h,bool chosen,Ink c,float size=16)
    {
        bool hot=Hit(x,y,w,h);
        Box(x,y,w,h,chosen||hot?c:Steel,chosen?.18f:hot?.11f:.55f);
        Line(x,y+h,x+w,y+h,chosen?c:Mist,chosen?1:.3f,chosen?2:1);
        Text(name,x+w*.5f,y+(h-size*1.4f)*.5f,size,chosen||hot?Snow:Mist,1,.5f);
    }
    public void Primary(string name,float x,float y,float w,Ink c)
    {
        bool hot=Hit(x,y,w,54);
        Box(x,y,w,54,hot?c:Snow);
        Text(name,x+17,y+13,19,Night);
        for(int i=0;i<2;i++)
        {
            float p=x+w-36+i*8;
            Line(p,y+20,p+7,y+27,Night,1,2);Line(p+7,y+27,p,y+34,Night,1,2);
        }
    }
    public void Shade(float x,float width,float alpha)
    {
        for(int i=0;i<88;i++)
        {
            float t=i/88f;
            Box(x+t*width,0,width/88f+(width>0?.2f:-.2f),H,Night,alpha*(1-t*t*(3-2*t)));
        }
    }
    public void Frame(string section,string code,Ink c)
    {
        Corners(24,23,W-48,H-46,Mist,17,.7f);
        Line(50,23,W-50,23,Mist,.3f);
        Line(50,H-23,W-50,H-23,Mist,.24f);
        for(int i=-24;i<=24;i++)
        {
            float u=W*.5f+i*9;
            Line(u,24,u,i%6==0?34:29,i==0?c:Mist,i%6==0?.72f:.32f);
        }
        // N insignia
        for(int i=0;i<2;i++)Line(55+i*23,77,64+i*23,48,c,1,6);
        Line(64,48,78,77,c,1,5);
        Text("NEX",96,42,27,Snow);
        Line(168,48,168,77,Mist,.5f);
        Text(section,186,45,21,Snow);
        Text(code,W-56,47,14,Mist,1,1);
        for(int i=0;i<4;i++)Box(W-47+i*4,64-i*3,2,3+i*3,c);
    }
}

#if NEX_BETA
internal static class OperationsArt
{
    public static void Background(OpsCanvas g,float time,bool dim=false)
    {
        OrbitSky.Draw(g,new(g.W*.64f,g.H*.4f),time);
        g.Box(0,0,g.W,g.H,OpsCanvas.Night,dim?.64f:.18f);
        g.Shade(0,g.W*.55f,.98f);
        for(int i=0;i<56;i++)
        {
            float a=.73f*(1-i/56f)*(1-i/56f);
            g.Box(0,i*3,g.W,3,OpsCanvas.Night,a);
            g.Box(0,g.H-(i+1)*4,g.W,4,OpsCanvas.Night,a);
        }
    }
}

internal sealed class OpsKeys
{
    private readonly bool[] down=new bool[256];
    private readonly bool[] edge=new bool[256];
    public bool this[int key]=>edge[key];
    public void Suppress(int key)=>down[key]=true;
    public void Update(InputState input)
    {
        for(int k=8;k<=191;k++)
        {
            bool now=input.IsKeyDown(k);
            edge[k]=now&&!down[k];down[k]=now;
        }
    }
}
#endif