#if NEX_BETA
using System;
using System.Numerics;
using Nex.Engine;
using static System.MathF;
using V=System.Numerics.Vector2;
using static Nex.Engine.SpriteRenderer;

namespace Nex.App;

internal sealed partial class VolcanicTerrain : IDisposable
{
    readonly VolcanicHeatGrid air=new();
    readonly Texture?[] vapour=new Texture?[4];
    Texture? sheet;
    bool loaded;
    public void Dispose()
    {
        ReleaseSeaEruptions();
        caldera?.Dispose();
        oceanRafts?.Dispose();oceanRafts=null;
        joints?.Dispose();joints=null;
        bubbleDetail?.Dispose();bubbleDetail=null;
        flowingLava=null;
        air.Dispose();
        sheet?.Dispose();sheet=null;
        foreach(var cloud in vapour)cloud?.Dispose();
        Array.Clear(vapour);
        loaded=false;
    }

    // Smoke uses the same optional 4x4 atlas as the large volcanic ranges.
    // Steam and the fallback are the original layered vapour density field.
    void Puff(GroundView g,V p,float radius,int key,float alpha,float tone,float glow,bool smoke)
    {
        if(alpha<.006f || radius<.29f || p.Y+radius*1.7f<0 || p.X+radius*1.6f<0 ||
            p.Y-radius*1.7f>g.Height || p.X-radius*1.6f>g.Width)return;
        if(smoke && !loaded){loaded=true;sheet=Ra2Game.OpenAshSheet(quality);}
        float rx=radius*(.76f+.37f*Rand(key+13)),ry=radius*(.89f+.35f*Rand(key+17));
        float shear=rx*(.13f*Fx.Wind/40+.23f*Sin(key%47+Activity.Time*.68f));
        float curl=ry*.19f*Cos(key%37+Activity.Time);
        float warm=Sat(glow);
        uint high=Tint(tone*1.01f,tone*.98f,tone,alpha);
        uint low=Tint(tone*.74f+.85f*warm,tone*.69f+.18f*warm,tone*.73f*(1-.67f*warm),alpha*.89f);
        if(smoke && sheet!=null)
        {
            Ra2Game.DrawBillow(g.R,sheet,(int)((uint)key%12),p.X,p.Y,rx,ry,shear,curl,high,low,(key&1)!=0);
            return;
        }
        int page=quality.VolcanicAshDetail?key&3:0;
        var patch=vapour[page]??=Ra2Game.VapourPatch(page);
        g.R.DrawGradientQuad(patch,0,0,1,1,
            p+new V(-rx+shear,-ry-curl),p+new V(rx+shear,-ry+curl),
            p+new V(rx-shear,ry+curl),p+new V(-rx-shear,ry-curl),high,low);
    }

    void Steam(GroundView g,Hotspot vent,bool crater)
    {
        if(Fx.Steam<=0)return;
        var root=g.Project(vent.Position);
        if(!g.Sees(root,235,225))return;
        float intensity=Fx.Steam*(Activity.Style?.Steam??1);
        if(intensity<=0)return;
        int key=vent.Key;
        float period=Fx.PuffPeriod*(.76f+.44f*Rand(key+4));
        float cycle=Activity.FlowTime/period+Rand(key+27);
        float size=vent.Size*(crater?.71f:1);
        int n=7+quality.ParticleCount(13);
        float pulse=Activity.Surge;
        for(int i=0;i<n;i++)
        {
            float f=(i+.5f)/n;
            float birth=cycle-.40f*f;
            int seed=unchecked(key+103*i+1387*(int)Floor(birth));
            float age=Unit(birth)*period;
            float life=(1.21f+.91f*Rand(seed+21))*size;
            float t=age/life;
            if(t>=1)continue;
            float sw=Rand(seed+3)-.5f;
            float dx=sw*5+(Fx.Wind*age+sw*23)*t+(3+9*t)*Sin(7*t+seed%87)*t;
            float dy=-(51+36*Rand(seed+11))*t*(1.44f-.44f*t);
            float alpha=intensity*Sin(PI*f)*Ease(t*12)*Ease((1-t)*1.33f);
            alpha*=(.38f+.36f*pulse)*(1-.72f*Activity.Cold)*(crater?.56f:1);
            V p=root+new V(dx,dy)*size*g.Z;
            float radius=(3+21*t+14*t*t)*size*(.79f+.60f*Rand(seed+2))*g.Z;
            Puff(g,p,radius,seed,alpha,crater?.78f:1.09f,(1-t)*(.36f+pulse*.37f)*Luminosity,false);
        }
    }

    void DrawAtmosphere(GroundView g)
    {
        foreach(var f in Fissures)Steam(g,f.Root,false);
        foreach(var a in alcoves)
        {
            if(a.HalfWidth==0)continue;
            var p=new V(a.X,a.Bank+16);
            if(!g.Sees(g.Project(p),194,240))continue;
            Steam(g,new(p,a.X+5201,a.HalfWidth/15f),true);
            float age=Unit(Activity.FlowTime*.82f+Rand(a.X))*1.22f;
            Splash(g,g.Project(p),a.X,a.HalfWidth*g.Z*.58f,age,.68f+Activity.Surge,16);
        }
        foreach(var v in vents)
        {
            Hotspot vent=new(new(v.X,v.Y),(int)(v.X*141+v.Y*113),v.Z);
            if(!g.Sees(g.Project(vent.Position),420,570))continue;
            Steam(g,vent with { Size=Sqrt(v.Z/29f) },true);
            DrawJet(g,vent);
        }
        Refract(g);
        Fallout(g);
    }

    void Refract(GroundView g)
    {
        if(!quality.VolcanicRefraction || Fx.Refraction<=0)return;
        float refraction=Fx.Refraction*(Activity.Style?.Refraction??1);
        if(refraction<=0)return;
        air.Begin(g.Width,g.Height);
        float z=g.Z;
        float power=(.71f+.44f*Activity.Surge)*(1-.76f*Activity.Cold);
        void Thermal(V point,float w,float h,float gain)
        {
            V p=g.Project(point);
            if(g.Sees(p,w,h))air.Add(p.X,p.Y,w*z,h*z,gain*power);
        }
        foreach(var s in Boils)
            Thermal(s.Position-new V(0,28),58+s.Size,65+s.Size,.64f);
        if(Eruptions!=null && Fx.Eruptions.Heat>0)
            foreach(var b in Eruptions.Active)
            {
                float age=(float)(Eruptions.Time-b.Start)/b.Atlas.Duration;
                float lift=b.Width*Sin(PI*age);
                if(lift<=0)continue;
                V center=V.Lerp(b.Root,b.Landing,Ease(age))-new V(0,.28f*lift);
                Thermal(center,.31f*b.Width,.39f*b.Width,Fx.Eruptions.Heat*lift/b.Width);
            }
        foreach(var f in Fissures)
            Thermal(f.Root.Position-new V(0,20),38*f.Root.Size,48*f.Root.Size,.57f);
        foreach(var a in alcoves)
            if(a.HalfWidth>0)Thermal(new V(a.X,a.Bank-35),90,103,1.22f);
        foreach(var b in Banks)
            Thermal(b.Impact-new V(0,32),53,72,.85f);
        foreach(var v in vents)
            Thermal(new V(v.X,v.Y-v.Z),v.Z*2.36f,v.Z*(2.2f+1.5f*Activity.Heat),1.2f);
        air.Draw(g.R,g.Width,g.Height,g.Offset.X,g.Offset.Y,z,Activity.Time,refraction);
    }

    // Project short-lived parcels, not screen-space snow. Each parcel lives
    // in a fixed cell of the world; the viewport merely selects visible cells.
    void Fallout(GroundView g)
    {
        int ash=quality.WeatherCount(Fx.Ash),embers=quality.WeatherCount(Fx.Embers);
        if(ash+embers==0)return;
        float wind=Fx.Wind;
        int pad=1+(int)Abs(wind*5.8f/256f);
        int nx=(HalfSpan+255)/256,ny=(HalfSpan/2+255)/256;
        int left=Math.Max(-nx,(int)Floor(-g.Offset.X/(256*g.Z))-pad);
        int right=Math.Min(nx-1,(int)Floor((g.Width-g.Offset.X)/(256*g.Z))+pad);
        int top=Math.Max(-ny,(int)Floor(-g.Offset.Y/(256*g.Z))-1);
        int bottom=Math.Min(ny-1,(int)Floor((g.Height-g.Offset.Y)/(256*g.Z))+1);
        float t=Activity.Time,heat=Activity.Heat;
        for(int y=top;y<=bottom;y++)
        for(int x=left;x<=right;x++)
        for(int i=-embers;i<ash;i++)
        {
            bool hot=i<0;
            int key=unchecked(Rules.Seed+17387*x+1215257*y+3779*i);
            float life=hot?2.21f+2.62f*Rand(key+7):2.66f+3.04f*Rand(key+8);
            float turn=t/life+Rand(key);
            float q=Unit(turn);
            int k=unchecked(key+(int)Floor(turn)*6151);
            float sx=(x+Rand(k+21))*256,sy=(y+Rand(k+33))*256;
            if(Abs(sx)>HalfSpan || Abs(sy)>HalfSpan/2)continue;
            float dir=q*6+Rand(k+19)*Tau;
            float dx=wind*life*q*(.53f+.46f*Rand(k+11))+13*Sin(dir)+4*Sin(dir*2.71f);
            float dy=(hot?-1:1)*(64+118*Rand(k+25))*q+4*Cos(dir*1.61f);
            V p=g.Project(new V(sx+dx,sy+dy));
            if(!g.Sees(p,9,8))continue;
            float alpha=Ease(q*6)*Ease((1-q)*3.7f);
            float r=Max(.42f,(.42f+1.24f*Sq(Rand(k+1)))*g.Z);
            if(hot)
            {
                float d=Max(Distance(sx,sy),Distance(sx,sy+rise));
                if(d>36 || d>0 && Rand(k+3)>.24f)continue;
                float fire=alpha*Luminosity*(.8f+.52f*heat)*(1-.71f*Activity.Cold)*(.62f+.35f*Sin(dir*3.05f));
                if(fire<.039f)continue;
                g.R.FillGlow(p.X,p.Y,r*4.2f,r*4.2f,1,.18f,.015f,.75f*fire,7);
                Stroke(g.R,p+new V(-dx*.013f,-dy*.021f)*g.Z,p,r*1.28f,1,.41f,.028f,fire);
                g.R.AddCircle(p.X,p.Y,r*.72f,r,1,.75f,.21f,fire,5);
            }
            else
            {
                float a=alpha*(.61f+.38f*heat)*(.47f+.52f*Rand(k+14));
                float tone=Rand(k+2)<.51f?.13f:.62f+.25f*Rand(k+41);
                V v=V.Normalize(new V(Cos(dir*2),.42f+Sin(dir*2)))*r;
                V u=new V(v.Y,-v.X)*(.36f+.53f*Abs(Cos(dir*2.36f)));
                g.R.FillTriangle(p.X-v.X,p.Y-v.Y,p.X+v.X,p.Y+v.Y,p.X+u.X,p.Y+u.Y,tone,tone*.94f,tone*.82f,a);
            }
        }
    }
}
#endif
