#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // Local, frame-independent jitter. Rewinding or panning doesn't re-roll trajectories.
    private static float PowerHash(int k)
    {
        uint v=unchecked((uint)k*0x9e3779b1u+0xa3c6a5e7u);
        v^=v>>16;v=unchecked(v*0x7feb352du);v^=v>>15;
        return (v&0xffff)/65535f;
    }

    private static readonly Vector3 ElectricBlue=new(.16f,.57f,1);
    private static readonly Vector3 PolarWhite=new(.75f,.91f,1);
    private static readonly Vector3 PhasePurple=new(.61f,.28f,1);
    private static readonly Vector3 CurtainRed=new(1,.067f,.032f);
    private static readonly Vector3 IonGold=new(1,.49f,.091f);
    private static readonly Vector3 HotWhite=new(1,.93f,.68f);

    private void Aura(Vector2 p,float w,float h,Vector3 c,float a)
    {
        if(a<.002f || !InPowerView(p,w,h))return;
        Renderer.FillGlow(p.X,p.Y,w,h,c.X,c.Y,c.Z,Math.Clamp(a,0,1),16);
    }
    private void Ribbon(Vector2 p,Vector2 q,float w,Vector3 c,float a)
    {
        if(a<.003f)return;
        Renderer.ArcLight(p.X,p.Y,q.X,q.Y,MathF.Max(.56f,w),c.X,c.Y,c.Z,Math.Clamp(a,0,1));
    }
    private void Filament(Vector2 p,Vector2 q,float w,Vector3 c,float a)
    {
        if(a<.003f)return;
        if(PowerQuality.PowerDetail>0)Ribbon(p,q,w*(3.3f+.35f*PowerQuality.PowerDetail),c,a*.29f);
        Ribbon(p,q,w*1.6f,c,a*.93f);
        if(PowerQuality.PowerDetail>1)Ribbon(p,q,w*.79f,Vector3.One,a);
    }

    private void Orbit(Vector2 center,float rx,float ry,float width,Vector3 color,float alpha,
        float tilt=0,float start=0,float span=MathF.Tau,int count=52)
    {
        if(alpha<.003f || !InPowerView(center,rx+ry,rx+ry))return;
        var (a,b)=MathF.SinCos(tilt);
        Vector2 major=new(rx*b,rx*a),minor=new(-ry*a,ry*b);
        Vector2 last=default;
        for(int j=0;j<=count;j++)
        {
            var (s,c)=MathF.SinCos(start+span*j/count);
            Vector2 p=center+major*c+minor*s;
            if(j>0)Ribbon(last,p,width,color,alpha);
            last=p;
        }
    }

    private void ElectricArc(Vector2 start,Vector2 end,float width,Vector3 color,float opacity,
        float roughness,int seed,int branches,int segments=26)
    {
        var vec=end-start;
        if(vec.LengthSquared()<1 || opacity<=.003f)return;
        var n=new Vector2(-vec.Y,vec.X);
        Vector2 prior=start;
        // Shared offsets at long, medium and short wavelengths allow thin forks to
        // leave the trunk at exact vertices, even as the source camera zoom changes.
        float Offset(float t,int divisions,int id)
        {
            float k=t*divisions;
            int j=(int)k;
            return float.Lerp(PowerHash(id+j),PowerHash(id+j+1),k-j)-.5f;
        }
        int fork=0;
        for(int j=1;j<=segments;j++)
        {
            float k=(float)j/segments;
            float env=1-MathF.Pow(MathF.Abs(k*2-1),4);
            float r=Offset(k,5,seed)*1.52f+Offset(k,13,seed+97)*.68f+(PowerHash(seed+831+j)-.5f)*.32f;
            Vector2 p=Vector2.Lerp(start,end,k)+n*(roughness*r*env);
            float w=width*(.79f+.45f*PowerHash(seed+431+j));
            Filament(prior,p,w,color,opacity);
            if(fork<branches && j>=segments*(fork+1f)/(branches+1.73f))
            {
                int id=seed+1031+fork*39;
                float fraction=(1-k)*(.24f+.55f*PowerHash(id+1));
                var to=p+vec*fraction+n*((.05f+.17f*PowerHash(id+2))*(PowerHash(id)<.5f?1:-1));
                ElectricArc(p,to,w*.46f,color,opacity*.63f,.238f,id,0,9);
                fork++;
            }
            prior=p;
        }
    }

    // Ballistic fragments are evaluated analytically in world-projected space.
    private void PowerSparks(Vector2 p,float t,int seed,int count,float speed,float life,Vector3 color,float opacity)
    {
        if(t<0||t>=life || !InPowerView(p,speed*life*Zoom,speed*life*Zoom))return;
        int n=PowerQuality.ParticleCount(count);
        for(int j=0;j<n;j++)
        {
            int id=seed+23*j;
            float lifetime=life*(.35f+.65f*PowerHash(id));
            if(t>=lifetime)continue;
            var (s,c)=MathF.SinCos(MathF.Tau*PowerHash(id+1));
            float v=speed*Zoom*(.21f+.74f*PowerHash(id+2));
            float vz=Zoom*speed*(.11f+.69f*PowerHash(id+3));
            Vector2 At(float u) => p+new Vector2(v*c*u,v*s*.46f*u-vz*u+vz*u*u/lifetime);
            var q=At(t);
            float a=opacity*(1-Gate(t,lifetime*.21f,lifetime));
            Ribbon(At(Math.Max(0,t-.041f)),q,(.68f+1.43f*PowerHash(id+4))*Zoom,
                Vector3.Lerp(color,Vector3.One,PowerHash(id+5)*.71f),a);
            if(PowerQuality.PowerDetail>2 && j%5==0)Aura(q,4*Zoom,4*Zoom,color,a*.85f);
        }
    }

    private void DrawPowerSignals()
    {
        var powers=_power!;
        powers.Advance();
        _powerCopied=false;
        _portals.Clear();
        ChargePowers();
        foreach(var cue in powers.Events)
        {
            float age=powers.Now-cue.Time;
            if(age<0)continue;
            if(cue.Beat==PowerBeat.Transfer) {CollectPortal(cue);continue;}
            if(!VisiblePower(cue.X,cue.Y,cue.Owner))continue;
            switch(cue.Beat)
            {
                case PowerBeat.Discharge when cue.Subject is Structure site:
                    if(VisiblePower(site))PowerRelease(site,age);
                    break;
                case PowerBeat.Curtain:
                    CurtainWave(cue,age);
                    break;
                case PowerBeat.Detonation:
                    DrawPayload(cue,age);
                    break;
            }
        }
        if(_trial is {Number:1,Fired:false} lab && lab.PilotTime>=lab.Lock)
            PortalLock(PowerPoint(lab.Origin.X,lab.Origin.Y),lab.PilotTime-lab.Lock,87);
        else if(_chronoOrigin is {} at)
            PortalLock(PowerPoint(at.X,at.Y),_elapsed,87);
        foreach(var group in _portals)DrawPortal(group);
        foreach(var (actor,coat) in powers.Protected)
            if(VisiblePower(actor))DrawCoat(actor,coat);
        foreach(var storm in _world.WeatherStorms)
            if(VisiblePower(storm.X,storm.Y,storm.Owner))PowerCloud(storm);
    }

    private void PowerRelease(Structure site,float t)
    {
        int k=site.Type switch {BuildingCatalog.WeatherControl=>0,BuildingCatalog.Chronosphere=>1,
            BuildingCatalog.SovietMissileSilo=>2,_=>3};
        float v=t/PowerOptions.Ignition;
        float shape=ClassicPower?k switch {
            0=>PowerCurves.StormStart(v),1=>PowerCurves.ShiftStart(v),
            2=>PowerCurves.SiloStart(v),_=>PowerCurves.CurtainStart(v)}:MathF.Exp(-2.9f*v);
        float a=(1-Gate(v,.47f,1))*(.33f+.85f*shape)*PowerStrength;
        float z=Zoom;
        Vector2 p=PowerPoint(site.CenterX,site.CenterY,k switch {0=>93,1=>69,2=>32,_=>75});
        if(!InPowerView(p,172*z,192*z))return;
        Vector3 c=k switch {0=>ElectricBlue,1=>ClassicPower?ElectricBlue:PhasePurple,2=>IonGold,_=>ClassicPower?CurtainRed:IonGold};
        Renderer.BeginAdditive();
        Aura(p,92*z,68*z,c,.44f*a);
        Aura(p,23*z,23*z,Vector3.One,.81f*a);
        if(k!=2)
        {
            for(int i=0;i<3;i++)
            {
                float r=(.27f+.73f*v)*(56+i*25)*z;
                Orbit(p,r,r*(ClassicPower?.46f:.32f),z*2,c,a*.92f,i==0?0:.3f*(i%2==1?-1:1),t*2.8f+2.1f*i,5.26f);
            }
            for(int j=0;j<4+PowerQuality.PowerDetail;j++)
            {
                var (s,h)=MathF.SinCos(j*2.39996f+t);
                ElectricArc(p,p+new Vector2(h*48,54+s*22)*z,1.18f*z,c,a,.26f,j*67+(int)(t*19)*119,0,12);
            }
            if(k==0)Ribbon(p,p-new Vector2(0,268*z),5*z,c,a*.72f);
        }
        else
        {
            PowerSparks(p,t,799,PowerOptions.Fragments,127,1.55f,c,a);
        }
        Renderer.EndAdditive();
    }
}
#endif
