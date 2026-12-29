#if NEX_BETA
using System;
using System.Numerics;
using Nex.Engine;
using static System.MathF;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private void DrawGyreLife()
    {
        if(_waterDepth.Gyre is not {} gyre)return;
        var center=gyre.SurfaceCenter;
        _oceanSite=WeatherOceanSite.Sites[29-8] with {U=0,V=0};
        _part=new(4,center.X-center.Y,center.X+center.Y-2*WeatherLabMap.Center,1);
        var eye=DivePixel(0,0);
        if(eye.X < -41*30*Zoom||eye.X>Width+41*30*Zoom||eye.Y < -30*15*Zoom||eye.Y>Height+30*15*Zoom)return;
        _bead??=CloudSprite(2);_sprayCloud??=CloudSprite(0);
        float t=_sea.Time;
            var shoal=DivePixel(11,8);
            Renderer.FillGlow(shoal.X,shoal.Y,304*Zoom,164*Zoom,.098f,.36f,.42f,.23f);
            for(int i=0;i<3;i++)Swim(t,i);
            Bubbles(t,9.2f,8.4f,44,4.9f);
            Bubbles(t,12.1f,5.6f,27,3.7f);
            Bubbles(t,-7.7f,6.4f,23,2.8f);
            // 风移雾带分前后两层，周期端点完全淡出。
            for(int i=0;i<46;i++)
            {
                float k=Loop(Sample(i)+t*(.007f+Sample(i+633)*.005f));
                float x=-40+80*k;
                float y=(i%4==0?18.7f:-15.2f)+7*(Sample(i+922)-.5f)+3.16f*Sin(x*.17f+i*.33f+t*.061f);
                var pt=DivePixel(x,y);
                float w=(260+330*Sample(i+33))*Zoom,h=w*(.23f+.25f*Sample(i+73));
                float a=.23f*Ease(k*6)*Ease((1-k)*6)*(.65f+.34f*Sin(t*.29f+i));
                Renderer.Draw(_sprayCloud,pt.X-w/2,pt.Y-h/2,w,h,a);
            }
    }
    private void Swim(float t,int group)
    {
        int count=group==0?46:24;
        for(int i=0;i<count;i++)
        {
            int id=group*219+i;
            float length=.60f+.68f*Sample(id+32);
            float phase=Sample(id+72)*Tau;
            float a=t*(group==1?-.30f:.235f)+group*2.2f-.87f*Sample(id)+.035f*Sin(phase+t*1.5f);
            float radius=2.7f+Sample(id+101)*4.7f;
            float x=10.65f+radius*Sin(a)+.46f*Cos(phase+t);
            float y=8.2f+.76f*radius*Cos(a)+.81f*Sin(a*3+group)+.56f*Sin(phase+t*.6f);
            var pt=DivePixel(x,y);
            var dir=Vector2.Normalize(new Vector2(Cos(a),-.76f*Sin(a)+.34f*Cos(a*3+group)));
            if(group==1)dir=-dir;
            var side=new Vector2(-dir.Y,dir.X);
            float scale=length*Zoom*26;
            float beat=phase+t*(8.4f+2.7f*length);
            float alpha=.48f+.44f*Sample(id+312);
            Vector2 Point(float along,float across)
            {
                var d=scale*(dir*along+side*across);
                return pt+new Vector2(d.X,d.Y*.5f);
            }
            // 身体转向先于尾鳍。两侧的银光随侧身角度短暂显现。
            float flash=.19f+.59f*Pow(Max(0,Sin(t*2.6f+phase*.28f+a*2)),5);
            var left=Point(.49f,0);
            var right=left;
            var middle=left;
            for(int section=1;section<=6;section++)
            {
                float u=section/6f;
                float width=section switch{1=>.082f,2=>.112f,3=>.095f,4=>.071f,5=>.04f,_=>.022f};
                float offset=.108f*u*u*Sin(beat-3.55f*u);
                float x0=.49f-.86f*u;
                var l=Point(x0,offset-width);
                var r=Point(x0,offset+width);
                var m=Point(x0,offset);
                Renderer.FillTriangle(left.X,left.Y,right.X,right.Y,l.X,l.Y,.032f,.101f,.144f,alpha);
                Renderer.FillTriangle(l.X,l.Y,right.X,right.Y,r.X,r.Y,.023f,.093f,.129f,alpha);
                Renderer.FillTriangle(left.X,left.Y,l.X,l.Y,m.X,m.Y,.34f,.56f,.62f,alpha*flash*.57f);
                Renderer.DrawLine(left.X,left.Y,l.X,l.Y,.86f*Zoom,.41f,.71f,.72f,flash*alpha*(1-u*.78f));
                if(section==3)
                {
                    var fin=Point(-.078f,.158f);
                    Renderer.FillTriangle(middle.X,middle.Y,r.X,r.Y,fin.X,fin.Y,.07f,.18f,.21f,.72f*alpha);
                }
                left=l;right=r;middle=m;
            }
            float wag=.178f*Sin(beat-4.22f);
            var tipA=Point(-.56f,wag+.123f);
            var tipB=Point(-.56f,wag-.123f);
            var fork=Point(-.47f,wag);
            Renderer.FillTriangle(middle.X,middle.Y,tipA.X,tipA.Y,fork.X,fork.Y,.041f,.131f,.16f,alpha);
            Renderer.FillTriangle(middle.X,middle.Y,tipB.X,tipB.Y,fork.X,fork.Y,.047f,.143f,.17f,alpha);
        }
    }

    private void DrawSmokers(float t)
    {
        // 从对应烟囱口排出，烟羽随流速偏向同一方向并逐渐扩散。
        int id=0;
        foreach(var vent in Hydrothermal.Chimneys)
        {
            float mouth=Hydrothermal.Mouths[id];
            for(int i=31;i>=0;i--)
            {
                float age=Loop(i/32f+t*(.16f+.012f*id));
                float sway=.62f*Sin(5*age-1.41f*t+id)+.32f*Sin(age*13+t*.84f+id);
                float drift=age*(2.51f*age+sway+.18f*Sin(i*12.1f));
                var pt=DivePixel(vent.X+drift,mouth-age*vent.Z*4.5f);
                float w=(.39f+age*(1.34f+vent.Z*.95f))*30*LifeZoom*(1+.15f*Sin(i*2.9f));
                float h=w*1.24f;
                float opacity=Ease((1-age)*1.22f)*Ease(age*18)*.48f;
                if(i%3==0)
                    Renderer.FillGlow(pt.X-w*.17f,pt.Y,w*.74f,h*.53f,.28f,.43f,.48f,.14f*opacity);
                Renderer.Draw(_ventCloud!,pt.X-w*.5f,pt.Y-h*.5f,w,h,opacity);
            }
            Bubbles(t+id*4,vent.X,mouth,7+id,vent.Z*2.9f);
            id++;
        }
        var core=DivePixel(-5.55f,2.4f);
        Renderer.FillGlow(core.X,core.Y,154*LifeZoom,91*LifeZoom,.77f,.23f,.05f,.16f+.024f*Sin(t*2.2f));
        for(int i=0;i<104;i++)
        {
            float a=Loop(Sample(i)+t*(.12f+.24f*Sample(i+50)));
            float dx=(Sample(i+100)-.5f)*4.5f+a*(Sin(i+a*4)*.57f+.46f);
            var q=DivePixel(-5.6f+dx,1.52f-4.2f*a+1.86f*Sin(i*1.37f));
            float r=Zoom*(.64f+1.8f*Sample(i+116));
            Renderer.FillGlow(q.X,q.Y,r,r,.98f,.53f,.17f,.46f*(1-a),7);
        }
    }
    private void DrawPlankton(float t)
    {
        // 多股漂移的微生物沿流线亮起，亮度波在相邻群体间传播。
        for(int i=0;i<1450;i++)
        {
            float k=Loop(Sample(i)+t*(.012f+.005f*Sample(i+451)));
            float a=Sample(i+1021)*Tau;
            float spread=Sample(i+755);
            float x=-20+40*k+1.57f*Sin(a+t*.43f)*spread;
            float y=12.2f+3.14f*Sin(k*9.5f+t*.24f)+1.73f*Cos(k*17.3f-t*.32f)+
                spread*spread*5*Sin(a+t*.29f)+1.33f*Sin(3*a+t*.38f);
            float power=Pow(.5f+.5f*Cos(23*k-t*1.21f+.74f*Sin(a)),2.5f);
            float intensity=Ease(k*8)*Ease((1-k)*8)*(.12f+.88f*power)*(.64f+.35f*Sin(i+t*2.23f));
            var pt=DivePixel(x,y);
            float r=(.64f+Sample(i+33)*1.62f)*LifeZoom;
            Renderer.FillGlow(pt.X,pt.Y,r*5.7f,r*3.8f,.025f,.53f,.72f,intensity*.19f,9);
            Renderer.FillGlow(pt.X,pt.Y,r,r*.82f,.28f,.95f,.89f,intensity*.94f,7);
        }
    }
}
#endif





