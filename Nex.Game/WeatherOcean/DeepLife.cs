#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private readonly Hydrothermal _hotFloor=new();
    private void DrawLabOceanLife(int stage,float t)
    {
        _bead??=CloudSprite(2);
        _ventCloud??=CloudSprite(1);
        _sprayCloud??=CloudSprite(0);
        if(stage is >=12 and <=27)Fringe(stage,t);
        if(stage>=28)Scavengers(t+.74f*stage);
        switch(stage)
        {
            case 3: Scavengers(t); break;
            case 5:
                DrawSmokers(t);
                if (GraphicsQuality.Active.Allows(QualityLevel.Medium)) DrawPlankton(t);
                break;
            case 6:
                int k=0;
                foreach(var p in Hydrothermal.Arc)
                {
                    if(p.Heat>.31f)
                    {
                        float top=_hotFloor.ProjectHeight(p.X,p.Y,stage);
                        Thermal(p.X,top,t,k,p.Radius*p.Heat);
                    }
                    k++;
                }
                break;
            case 7:
                for(int i=0;i<9;i++)
                {
                    float x=-15+i*3.8f,y=Hydrothermal.Axis(x);
                    float burst=.3f+.75f*Pow(Max(0,Sin(t*1.5f+.32f*x)),3);
                    Thermal(x,_hotFloor.ProjectHeight(x,y,7),t,i,burst);
                }
                break;
            case 8:
                Thermal(8.43f,_subterrain.ProjectHeight(8.43f,3.65f,8),t,2,1.73f);
                for(int i=0;i<167;i++)
                {
                    float a=PI*(1.06f+.79f*Sample(i+51));
                    float age=Loop(Sample(i+377)+t*(.073f+.096f*Sample(i+112)));
                    float dist=10.65f-3.86f*age+.73f*Sin(i*8);
                    var grit=DivePixel(-1+dist*Cos(a)+age*Sin(a*14+t*.7f),-2+dist*Sin(a)+9*age);
                    float s=LifeZoom*(.57f+.95f*Sample(i+52));
                    Renderer.FillGlow(grit.X,grit.Y,s,s*1.22f,.37f,.56f,.61f,.29f*Sin(age*PI),6);

                }
                break;
            case 9:
                int j=0;
                foreach(var p in Bathymetry.WhiteVents)
                {
                    float y=_subterrain.ProjectHeight(p.X,p.Y,9)-.27f;
                    Plume(p.X,y,t,j,p.Z*3.57f,.23f,true);
                    Bubbles(t+2*j,p.X,y,9,p.Z*3.43f);
                    j++;
                }
                for(int i=0;i<19;i++)
                {
                    float angle=Tau*Sample(i+11);
                    float x=-11.97f+Cos(angle)*3.05f,y=-3.17f+Sin(angle)*3.27f;
                    if(i>=10){x=11.76f+Cos(angle)*3.14f;y=8.31f+Sin(angle)*3.72f;}
                    TubeColony(i,x,y,t);
                }
                break;
            case 10:
                Benthic(t);
                Scavengers(t);
                break;
            case 11:
                for(int i=0;i<16;i++)Medusa(i,t);
                break;
        }
        // 在水下分层漂移的悬浮微粒；深沟里偶尔闪现蓝色生物光。
        for(int i=0;i<(stage==11?167:66);i++)
        {
            float phase=i*1.39f;
            float a=Loop(Sample(i)+t*(.003f+.005f*Sample(i+61)));
            float x=50*a-25;
            float y=44*Sample(i+84)-22+1.3f*Sin(phase+t*.32f);
            float pulse=Pow(.5f+.5f*Sin(t*1.2f+phase+x*.3f),3);
            bool blue=stage>=8 && i%3!=0;
            float alpha=(.09f+.43f*pulse)*Ease(a*9)*Ease((1-a)*9);
            var p=DivePixel(x,y);
            float r=LifeZoom*(.47f+1.12f*Sample(i+86));
            if(blue)Renderer.FillGlow(p.X,p.Y,r*4,r*3,.078f,.59f,.76f,.36f*alpha,7);
            Renderer.FillGlow(p.X,p.Y,r,r*.81f,blue?.28f:.71f,.81f,.87f,alpha,7);
        }
    }
    private void Plume(float x,float y,float t,int id,float rise,float density,bool pale)
    {
        var tex=pale?_sprayCloud!:_ventCloud!;
        for(int i=0;i<25;i++)
        {
            float a=Loop(i/25f+t*(.116f+.048f*Sample(id+2))+id*.49f);
            float sway=.51f*Sin(6*a-1.25f*t+id)+.29f*Sin(12*a+t*.84f+id);
            float drift=a*(1.84f*a+sway+.42f*Sin(i*12.1f));
            var pt=DivePixel(x+drift,y-a*rise);
            float w=(.51f+a*(2.14f+rise*.23f))*30*LifeZoom*(1+.22f*Sin(i*3.51f));
            float h=w*(pale?1.17f:.71f);
            float opacity=Ease((1-a)*1.19f)*Ease(a*7)*density;
            Renderer.Draw(tex,pt.X-w*.5f,pt.Y-h*.5f,w,h,opacity);
        }
    }
    private void Thermal(float x,float y,float t,int id,float size)
    {
        var center=DivePixel(x,y);
        float surge=Pow(Max(0,Sin(t*1.15f+id*2.12f)),6);
        float glow=.71f+.14f*Sin(2.24f*t+.46f*y+.51f*x)+.32f*surge;
        float w=(36+32*size)*LifeZoom;
        Renderer.FillGlow(center.X,center.Y,w,w*.56f,.95f,.25f,.037f,.22f*glow);
        Plume(x,y-.41f,t,id,4.9f+3.2f*size+1.6f*surge,.29f+.13f*surge,false);
        Plume(x+.42f,y-.16f,t,id+1,3.32f+2.8f*size,.06f+.047f*surge,true);
        Bubbles(t+id,x,y,(int)(4+5*size),3.43f+size);
        for(int i=0;i<25+size*16;i++)
        {
            float a=Loop(t*(.21f+.36f*Sample(i+id*17))+Sample(i+433));
            float dx=(Sample(i+18)-.5f)*(size*1.36f+.54f)+a*(.87f*Sin(i+4*a)+.76f);
            var pt=DivePixel(x+dx,y-(2.92f+size*.86f)*a+.86f*Sin(i*5.49f));
            float r=LifeZoom*(.61f+1.23f*Sample(i+39))*(1+.4f*surge);
            Renderer.FillGlow(pt.X,pt.Y,r,r*1.13f,1,.56f,.24f,.72f*(1-a)*glow,7);
        }
    }
    private void TubeColony(int id,float x,float y,float t)
    {
        var center=DivePixel(x,_subterrain.ProjectHeight(x,y,9));
        float scale=.28f+.48f*Sample(14*id+136);
        Renderer.FillGlow(center.X,center.Y,29*LifeZoom*scale,8*LifeZoom*scale,.012f,.046f,.062f,.52f);
        for(int i=0;i<31;i++)
        {
            int k=id*53+i;
            float w=LifeZoom*(.81f+Sample(k+911));
            float h=LifeZoom*(6+15*Sample(k+19))*scale;
            float dx=LifeZoom*(Sample(k+105)-.5f)*44*scale;
            float px=center.X+dx,py=center.Y+LifeZoom*6*Sin(k)*scale;
            float sway=.17f*Sin(t*1.75f+k*.64f)+.18f*Sin(t*1.12f+x);
            float bend=.18f*dx+.34f*h*Cos(k*4.76f);
            float tx=px+bend+h*sway;
            float tone=.16f+.35f*Sample(k+44);
            Renderer.DrawLine(px,py,px+bend*.73f,py-.52f*h,w*1.14f,.41f,.52f,.5f,tone);
            Renderer.DrawLine(px+bend*.73f,py-.52f*h,tx,py-h,w,.62f,.64f,.56f,tone+.08f);
            float bud=tx+h*sway*.68f,top=py-h*(1.14f+.21f*Sample(k+631));
            Renderer.FillTriangle(tx,py-h,bud-w,top,bud+w,top,.69f,.24f,.12f,tone+.15f);
            Renderer.FillGlow(bud,top,w*1.56f,w*1.97f,.72f,.2f,.095f,.42f);
        }
    }
    private void Scavengers(float t)
    {
        for(int i=0;i<45;i++)
        {
            float r=Sample(i+131);
            float a=t*(.18f+.09f*r)+.84f*i;
            float x=Sin(a)*(4.2f+8.5f*r)-1;
            float y=-.76f-x*.36f+(2.6f+r*3.8f)*Cos(a)+.65f*Sin(t+i);
            var p=DivePixel(x,y);
            var d=Vector2.Normalize(new Vector2(Cos(a),-Cos(a)*.18f-.32f*Sin(a)));
            var v=new Vector2(-d.Y,d.X);
            float l=LifeZoom*(6+10*Sample(i+5));
            float wag=.15f*Sin(i*1.7f+t*6.2f);
            var head=p+.64f*l*d;
            var flank=p+v*l*.128f;
            var side=p-v*l*.118f;
            var tail=p-.61f*l*d+wag*l*v;
            Renderer.FillTriangle(head.X,head.Y,flank.X,flank.Y,side.X,side.Y,.06f,.14f,.19f,.84f);
            Renderer.FillTriangle(tail.X,tail.Y,flank.X,flank.Y,side.X,side.Y,.026f,.068f,.105f,.85f);
            var end=tail-l*d*.29f+v*wag*l;
            Renderer.FillTriangle(tail.X,tail.Y,end.X+v.X*l*.17f,end.Y+v.Y*l*.17f,
                end.X-v.X*l*.14f,end.Y-v.Y*l*.14f,.05f,.11f,.14f,.8f);
            Renderer.DrawLine(head.X,head.Y,side.X,side.Y,LifeZoom*.78f,.57f,.74f,.71f,.4f+.27f*Sin(i+t*2.56f));
        }
    }
}
#endif



