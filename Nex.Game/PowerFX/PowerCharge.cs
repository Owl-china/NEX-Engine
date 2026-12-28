#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // The player's aiming interval and the trial use the same live, charged facility.
    // None of these overlays stop or replace the building's own charge animation.
    private void ChargePowers()
    {
        if(!PowerOptions.ReadyLight)return;
        var s=_trial is {Fired:false,Rejected:false} lab ? lab.Source : _superWeaponTargeting;
        if(s==null || s.IsDead || !s.IsSuperWeaponReady || !VisiblePower(s))return;
        int k=s.Type switch {BuildingCatalog.WeatherControl=>0,BuildingCatalog.Chronosphere=>1,
            BuildingCatalog.SovietMissileSilo=>2,BuildingCatalog.SovietIronCurtain=>3,_=>-1};
        if(k<0)return;
        float z=Zoom;
        var root=PowerPoint(s.CenterX,s.CenterY);
        if(!InPowerView(root,126*z,198*z))return;
        float t=_trial?.PilotTime??_world.MatchSeconds;
        float u=(t/PowerOptions.Ignition)%1;
        float rise=_trial is {} show ? Gate(t,.04f,Math.Min(show.PanFrom,.88f)):1;
        float signal=k switch {
            0=>PowerCurves.StormStart(u),1=>PowerCurves.ShiftStart(u),
            2=>PowerCurves.SiloStart(u),_=>PowerCurves.CurtainStart(u)};
        bool b=ClassicPower;
        float a=PowerStrength*rise*(b?.48f+.5f*signal:.78f-.183f*MathF.Cos(t*5.64f));
        if(a<.01f)return;
        int seed=(int)(t*14.5f);
        Vector2 Site(float dx,float lift)=>root+new Vector2(dx,-lift)*z;
        var p=Site(k==1?17:0,k switch{0=>80,1=>39,2=>30,_=>75});
        var c=k switch {0=>b?new Vector3(.53f,.7f,1):ElectricBlue,1=>b?ElectricBlue:PhasePurple,
            2=>b?new(1,.138f,.027f):IonGold,_=>b?CurtainRed:IonGold};
        if(!b && k==3)
            PowerQuad(PowerField.Lens,p,new Vector2(36,27)*z,t,a*.396f,new(1,2,0,.68f),new(c,0),new(HotWhite,0));
        Renderer.BeginAdditive();
        switch(k)
        {
            case 0:
                for(int j=0;j<4;j++)
                {
                    float h=j*MathF.PI*.5f+.58f;
                    var foot=Site(43*MathF.Cos(h),40+MathF.Sin(h)*21);
                    if(b && j!=seed%4 && j!=(seed+1)%4)continue;
                    ElectricArc(foot,p,z*(b?1.43f:.82f),c,a*.855f,b?.157f:.09f,seed+j*97,0,11);
                    Aura(foot,12*z,10*z,c,a*.49f);
                }
                if(!b)
                    for(int j=0;j<3;j++)
                    {
                        float f=(t*.82f+j/3f)%1;
                        float r=(19+29*f)*z;
                        Orbit(p-new Vector2(0,54*f*z),r,.39f*r,z*1.36f,c,
                            .75f*a*MathF.Sin(f*MathF.PI),.17f,t*4.3f+j*2.09f,4.43f,32);
                    }
                break;
            case 1:
                if(b)
                {
                    for(int j=0;j<3;j++)
                        ElectricArc(Site(-42+j*4,74-j*13),p,z*1.21f,c,a*.84f,.17f,seed+j*319,1,17);
                    Orbit(p,36*z,19*z,z*1.51f,c,.86f*a);
                }
                else
                {
                    for(int j=0;j<3;j++)
                    {
                        float v=t*4.4f+j*MathF.Tau/3;
                        Orbit(p,53*z,22*z,z*1.51f,c,.97f*a,j*.73f-.64f,v,4.4f,32);
                        Aura(p+new Vector2(53*MathF.Cos(v),22*MathF.Sin(v))*z,6*z,6*z,c,a);
                    }
                }
                break;
            case 2:
                for(int j=0;j<6;j++)
                {
                    float d=j*MathF.Tau/6;
                    var q=Site(53*MathF.Cos(d),13+18*MathF.Sin(d));
                    float pulse=b?.55f+.45f*MathF.Sin(t*11):
                        .28f+.72f*MathF.Pow(MathF.Max(0,MathF.Cos(t*5-d)),3);
                    Aura(q,12*z,8*z,c,pulse*a*.89f);
                    Aura(q,3*z,3*z,HotWhite,pulse*a);
                }
                if(!b)
                    for(int j=0;j<2;j++)
                    {
                        float f=(t*.814f+.5f*j)%1;
                        float r=(24-12*f)*z;
                        Orbit(Site(0,27+119*f),r,r*.43f,1.22f*z,c,.87f*a*MathF.Sin(f*MathF.PI));
                    }
                else Aura(Site(0,149),14*z,9*z,c,a*(.58f+.42f*MathF.Sin(t*11)));
                break;
            case 3:
                for(int j=0;j<5;j++)
                {
                    float h=j*MathF.Tau/5+.53f;
                    var q=Site(MathF.Cos(h)*47,35+MathF.Sin(h)*22);
                    if(b)ElectricArc(q,p,1.07f*z,c,.85f*a,.1f,seed+67*j,0,15);
                    else Orbit(p,34*z,15*z,1.38f*z,c,.93f*a,.3f,h+t*3.2f,.87f,9);
                    Aura(q,6*z,7*z,c,a);
                }
                Orbit(p,19*z,11*z,2.13f*z,c,a);
                break;
        }
        Aura(p,45*z,37*z,c,.58f*a);
        Aura(p,12*z,11*z,Vector3.One,.46f*a);
        Renderer.EndAdditive();
    }
}
#endif
