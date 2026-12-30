#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;
using static Nex.App.OrbitalArt;
using static Nex.App.OpsCanvas;
using Ink=(byte R,byte G,byte B);

namespace Nex.App;

// A common view, translucent facets and strokes for all three live schematics.
internal readonly struct CommandSymbol(OpsCanvas g,float x,float y,float size,float alpha,Ink ink,float yaw,float pitch)
{
    private Vector2 Project(float u,float v,float z)
    {
        float q=u*Sin(yaw)+v*Cos(yaw);
        return new(x+size*(u*Cos(yaw)-v*Sin(yaw)),y+size*(q*Cos(pitch)-z*Sin(pitch)));
    }
    private void Edge(Vector2 a,Vector2 b,float strength=1,float width=1) =>
        g.Line(a.X,a.Y,b.X,b.Y,ink,alpha*strength,width);
    private void Face(Vector2 a,Vector2 b,Vector2 c,float strength) =>
        Tri(g,a.X,a.Y,b.X,b.Y,c.X,c.Y,ink,strength*alpha);
    internal void Fighter()
    {
        var tip=Project(0,-1.06f,0);
        var back=Project(0,.70f,.08f);
        var ridge=Project(0,-.35f,.19f);
        Edge(tip,ridge,.95f,1.6f);
        Edge(ridge,back,.94f);
        for(int s=-1;s<=1;s+=2)
        {
            var cockpit=Project(.095f*s,-.51f,.08f);
            var nose=Project(.16f*s,-.24f,.06f);
            var intake=Project(.25f*s,-.22f,0);
            var outer=Project(.86f*s,.34f,0);
            var end=Project(.84f*s,.51f,0);
            var flap=Project(.28f*s,.43f,0);
            var rudder=Project(.33f*s,.68f,.53f);
            var tail=Project(.22f*s,.74f,.04f);
            var fin=Project(.58f*s,.91f,.04f);
            var notch=Project(.29f*s,.87f,.04f);
            var motor=Project(.17f*s,.84f,.06f);
            var exhaust=Project(.05f*s,.84f,.06f);
            Face(tip,ridge,cockpit,.43f);
            Face(cockpit,ridge,nose,.66f);
            Face(nose,ridge,back,s<0?.55f:.3f);
            Face(nose,tail,back,.23f);
            Face(nose,tail,intake,.46f);
            Face(intake,outer,flap,.22f);
            Face(outer,end,flap,.42f);
            Face(flap,notch,fin,.32f);
            Face(rudder,flap,tail,.46f);
            Face(back,motor,exhaust,.43f);
            Edge(tip,cockpit,1,1.6f);Edge(cockpit,nose);Edge(nose,intake);
            Edge(intake,outer,1,1.65f);Edge(outer,end);Edge(end,flap);Edge(flap,tail);
            Edge(intake,tail);Edge(nose,back,.66f);Edge(ridge,tail,.6f);
            Edge(flap,rudder,.96f,1.5f);Edge(rudder,tail);
            Edge(flap,fin,.95f,1.4f);Edge(fin,notch);Edge(notch,tail);
            Edge(tail,motor);Edge(motor,exhaust);Edge(exhaust,back);
            Edge(cockpit,Project(0,-.62f,.12f),.92f);
            Edge(nose,ridge,.9f);
            for(int i=1;i<7;i++)
                Edge(Vector2.Lerp(intake,flap,i/7f),Vector2.Lerp(outer,end,i/7f),.28f);
            for(int i=1;i<6;i++)
                Edge(Vector2.Lerp(intake,outer,i/6f),Vector2.Lerp(flap,end,i/6f),.35f);
            for(int i=0;i<12;i++)
            {
                float f=i/12f;
                Edge(Vector2.Lerp(nose,tail,f),Vector2.Lerp(ridge,back,f),.34f);
            }
            var flame=Project(.11f*s,.84f,.06f);
            g.Glow(flame.X,flame.Y,11,ink,alpha*.76f);
            g.Dot(flame.X,flame.Y,2,Snow,alpha);
            for(int j=0;j<9;j++)
                Edge(Project(.11f*s,.85f+j*.032f,.06f),Project(.11f*s,.88f+j*.032f,.06f),1-j*.1f,2);
        }
        g.Glow(tip.X,tip.Y,9,Snow,.72f*alpha);
    }

    private static float Relief(float x,float y)
    {
        float a=x+.21f,b=y+.08f,c=x-.34f,d=y-.15f;
        return .58f*Exp(-12*(a*a+b*b))+.40f*Exp(-19*(c*c+d*d))+
            .06f*Sin(x*8+y*6)*Cos(y*7-x*3)+.06f;
    }
    private Vector2 Land(float a,float b)=>Project(a,b,Relief(a,b)-.13f);
    internal void Terrain(float t)
    {
        const int n=20;
        for(int i=0;i<=n;i++)
        {
            float a=i*.07f-.7f;
            var p=Land(a,-.7f);
            var q=Land(-.7f,a);
            for(int j=1;j<=n;j++)
            {
                float b=j*.07f-.7f;
                var u=Land(a,b);
                var v=Land(b,a);
                Edge(p,u,i%5==0?.91f:.54f);Edge(q,v,i%5==0?.84f:.45f);
                p=u;q=v;
            }
        }
        for(int k=0;k<3;k++)
        for(int i=0;i<4;i++)
        {
            float a=i*.5f*PI+PI*.25f;
            Edge(Project(Cos(a),Sin(a),-.15f-.09f*k),Project(-Sin(a),Cos(a),-.15f-.09f*k),.83f-k*.23f,1.3f);
        }
        var station=Land(-.21f,-.08f);
        float u0=station.X,v0=station.Y-size*.65f;
        g.Line(station.X,station.Y,u0,v0,ink,alpha,2);
        g.Dot(station.X,station.Y,3,Snow,alpha);
        g.Glow(station.X,station.Y,14,ink,alpha*.8f);
        for(int j=0;j<12;j++)
        {
            float v=v0+Sin(j*.5f-t*2.3f)*2.4f;
            g.Line(u0+size*.034f*j,v,u0+size*.034f*j,v+size*.22f,ink,alpha*.87f,size*.037f);
        }
        g.Ring(station.X,station.Y,19,8,ink,.8f*alpha,32);
    }
    internal void Reactor(float t)
    {
        for(int shell=0;shell<2;shell++)
        {
            float r=shell==0?.87f:.45f;
            float turn=shell==0?0:-t*.6f;
            for(int i=0;i<6;i++)
            {
                float a=i*PI/3+turn,b=a+PI/3;
                var p=Project(r*Cos(a),r*Sin(a),0);
                var q=Project(r*Cos(b),r*Sin(b),0);
                Edge(p,q,.84f,1.4f);
                for(int s=-1;s<=1;s+=2)
                {
                    var cap=Project(0,0,r*s*1.35f);
                    Face(p,q,cap,.04f+.09f*(1+Cos(a+yaw)));
                    Edge(p,cap,.93f,1.25f);
                    if(shell==0)
                    {
                        for(int j=1;j<6;j++)Edge(Vector2.Lerp(p,cap,j/6f),Vector2.Lerp(q,cap,j/6f),.27f);
                        g.Dot(cap.X,cap.Y,2,ink,alpha);
                    }
                }
                g.Dot(p.X,p.Y,2,ink,alpha);
            }
        }
        g.Glow(x,y,size*.58f,ink,.75f*alpha);
        g.Glow(x,y,size*.23f,Snow,.86f*alpha);
        g.Dot(x,y,4,Snow,alpha);
    }
}
#endif
