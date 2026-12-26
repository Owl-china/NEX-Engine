#if NEX_BETA
using System;
using static System.MathF;
using V=System.Numerics.Vector3;
using Panel=Nex.App.CivicMaterials.Finish;

namespace Nex.App;

internal sealed partial class CivicMesh
{
    static float Limit(float v)=>Math.Clamp(v,0,1);
    static float Ramp(float a,float b,float v)
    {
        float t=Limit((v-a)/(b-a));
        return t*t*(3-2*t);
    }
    static float Field(float x,float y)
    {
        int a=(int)Floor(x),b=(int)Floor(y);
        float t=x-a,u=y-b;
        t=t*t*(3-2*t);u=u*u*(3-2*u);
        return float.Lerp(float.Lerp(Rand(a,b),Rand(a+1,b),t),
            float.Lerp(Rand(a,b+1),Rand(a+1,b+1),t),u)-.5f;
    }
    static V Tone(V c,float chroma)
        =>V.Lerp(new V(.27f*c.X+.61f*c.Y+.12f*c.Z),c,chroma);

    V MaterialColor(Face face,CivicMaterials mat,V p,V n,float ao,float key,float visibility,bool fine)
    {
        bool side=Abs(n.X)>Abs(n.Y);
        float up=Max(0,n.Z);
        float lateral=side?p.Y:p.X;
        float a=up>.89f?p.X:lateral;
        float b=up>.89f?p.Y:-p.Z;
        float x=a+154*seedU,y=b+131*seedV;
        float speck=Rand((int)Floor(x*4.7f),(int)Floor(y*4.7f))-.5f;
        float rough=Field(x*.20f,y*.19f);
        float zone=Field(x*.035f,y*.041f);
        float soil=Ramp(9,.3f,p.Z+rough*3);
        var baseColor=Col(face.Color);
        float sun=Sqrt(key)*visibility;
        float amb=.56f+.091f*up+.042f*Max(0,n.Y);
        V sky=new(amb-.038f,amb-.004f,amb+.044f);
        V lighting=sky*ao+new V(.596f,.525f,.421f)*(sun*(.56f+.44f*ao));
        if(face.Surface==Light)return baseColor*.82f+new V(18,14,10);
        var finish=face.Surface;
        if(finish is Glass or Curtain or Industrial or ShopGlass or Skylight or Spandrel)
        {
            float depth=p.Z/buildingHeight;
            float s=side?-lateral:lateral;
            float u=(s+seedU*170)*.0068f+rough*.0022f;
            float v=.89f-Min(.93f,depth*.59f+p.Z*.0014f)+seedV*.105f;
            float uvX=F(a*.18f),uvY=F(p.Z*.14f);
            if(face.UV>=0)
            {
                var map=maps[face.UV];
                var d=p-map.Origin;
                uvX=Limit(V.Dot(d,map.U));uvY=Limit(V.Dot(d,map.V));
            }
            float streak=Field(x*.92f,y*.073f)*5;
            float cell=Rand((int)Floor(s/4.1f),(int)Floor(p.Z/10.85f));
            var streets=mat.Read(Panel.StreetGlass,u,v,1,new(61,71,74));
            var high=mat.Read(Panel.SkyGlass,u+.325f,v-.02f,1,new(127,147,151));
            var reflection=V.Lerp(streets,high,Limit(.08f+depth*(side?.44f:.70f)+seedV*.18f));
            reflection=Tone(reflection,.8f);
            V c;
            if(finish==Curtain)
            {
                int j=(face.UV<0?face.Color:face.UV);
                int col=(int)(Rand(j,variant)*5.99f),row=(int)(Rand(variant+11,j)*4.99f);
                float fx=(col+.053f+uvX*.895f)/6;
                float fy=(row+.09f+(1-uvY)*.83f)/5;
                var drape=mat.Read(Panel.Drape,fx,fy,fine?1:2,new(82,86,82));
                float ij=Rand(j,variant+151);
                float shade=Ramp(1,.74f,uvY);
                c=drape*(.16f+.33f*ij)+reflection*.29f+baseColor*.17f;
                c*=.69f+.31f*shade;
                if(ij>.74f)c+=new V(20,17,11)*shade;
            }
            else if(finish==Industrial)
            {
                var panes=mat.Read(Panel.Factory,seedU+s*.037f,seedV-p.Z*.033f,1,new(63,73,71));
                c=panes*.80f+reflection*.17f+baseColor*.12f;
            }
            else if(finish==ShopGlass)
            {
                float interior=Rand((int)Floor(lateral*.78f),(int)Floor(p.Z*.94f));
                c=streets*.48f+baseColor*.21f+new V(6,6,5);
                c+=new V(44,33,21)*(interior*Ramp(.68f,.45f,uvY));
                if(uvY>.84f && uvY<.91f && Rand((int)Floor(x*.64f),11)>.37f)
                    c+=new V(71,60,42);
            }
            else if(finish==Skylight)c=V.Lerp(high,baseColor,.44f)+new V(15*zone);
            else if(finish==Spandrel)c=V.Lerp(reflection*.65f,baseColor,.68f);
            else
            {
                c=V.Lerp(reflection,baseColor,.33f);
                c*=.87f+cell*.27f;
                float blind=Rand((int)Floor(a*.114f+variant),(int)Floor(p.Z/10.6f));
                if(blind>.84f && uvY>1.3f-blind)
                    c=V.Lerp(c,new V(155,151,137)+new V(Dist(p.Z*1.48f)*27),.33f);
            }
            c*=ao*(.76f+.17f*sun+.20f*up+.09f*Max(0,n.Y))*(1-.21f*soil);
            return c+new V(streak+speck*6+2,streak+speck*5+4,streak+speck*4+5);
        }

        int mip=fine?0:1;
        float rain=Max(0,Field(x*1.08f,y*.058f+11)-.09f);
        float stain=Ramp(.04f,.44f,zone*.62f+rough*.52f);
        float brightness=1+rough*.042f+zone*.08f;
        float grain=fine?12:8;
        V pigment=baseColor;
        switch(finish)
        {
            case Brick:
            {
                var masonry=mat.Read(Panel.Brick,x*.039f,y*.039f,mip+1,new(116,80,63));
                pigment*=new V(.37f)+masonry*new V(.00542f,.00788f,.00944f);
                float lime=Limit((masonry.Y-104)/70);
                pigment=V.Lerp(pigment,new V(176,159,133),lime*.49f);
                brightness-=rain*.18f+stain*.087f;
                break;
            }
            case Roof:case Clay:
            {
                // Pitch-correct the shingle gauge on the hip and gable planes.
                float t=up>.97f?p.Y:(side?p.X*n.Z-p.Z*n.X:p.Y*n.Z-p.Z*n.Y);
                var slate=mat.Read(Panel.Slate,lateral*.046f+seedU,t*.041f+seedV,mip+1,new(82,87,91));
                pigment*=new V(.31f)+slate*new V(.0085f,.008f,.0071f);
                if(finish==Clay || baseColor.X>baseColor.Z*1.22f)
                {
                    float groove=Dist(lateral*.79f);
                    brightness+=.28f*groove-.15f*Ramp(.16f,.04f,groove);
                }
                brightness-=stain*.13f;
                grain=16;
                break;
            }
            case Membrane:case Asphalt:
            {
                var plane=mat.Read(finish==Membrane?Panel.Felt:Panel.Asphalt,x*.0111f+.16f,y*.0117f,mip,new(101,101,99));
                pigment*=new V(.25f)+plane*.00735f;
                var tar=mat.Read(Panel.Asphalt,y*.014f,x*.015f,mip,new(94,94,94));
                float wet=Ramp(.22f,.48f,zone+.35f*rough)*.42f;
                pigment=V.Lerp(pigment,tar*.81f,wet);
                brightness-=.055f*Ramp(.07f,.021f,Dist(b/5.9f))+.068f*stain;
                grain=19;
                break;
            }
            case Stone:case ConcretePanel:
            {
                var blocks=mat.Read(Panel.Concrete,x*.023f,y*.024f,mip+1,new(165,159,149));
                pigment*=new V(.23f)+blocks*new V(.0046f,.00483f,.0051f);
                float step=finish==Stone?2.31f:6.1f;
                int line=(int)Floor(b/step);
                float col=a/(step*(finish==Stone?2.56f:1.26f))+(line&1)*(finish==Stone?.5f:0);
                brightness+=Rand((int)Floor(col),line)*.091f-.05f;
                brightness-=.103f*Ramp(.076f,.01f,Min(Dist(col)*2.17f,Dist(b/step)));
                brightness-=rain*.29f+stain*.055f;
                break;
            }
            case Ribbed:case Copper:case CladdingMetal:case Metal:case Rusted:
            {
                var zinc=mat.Read(Panel.Zinc,x*.034f,y*.027f,mip+1,new(144,142,138));
                float louver=Dist(lateral*.91f);
                float k=finish==Metal?.36f:.68f;
                pigment*=new V(1-k)+zinc*(k*.0071f);
                brightness+=finish==Ribbed?.39f*louver-.128f:.03f;
                float rust=finish==Rusted?.40f+.61f*stain:finish==Copper?.2f:.08f*stain;
                pigment=V.Lerp(pigment,finish==Copper?new(81,112,99):new(116,69,44),rust);
                brightness-=rain*.24f;
                pigment+=new V(18,18,16)*sun*(up>.95f?.72f:.38f);
                break;
            }
            case Timber:case Siding:
            {
                float band=finish==Timber?lateral*.56f:p.Z*.74f;
                float joint=Dist(band);
                brightness+=.1f*Field(x*1.82f,y*.031f)-.24f*Ramp(.13f,0,joint)+.09f*F(band);
                brightness-=rain*.24f+stain*.095f;
                break;
            }
            case Canvas:brightness+=.12f*Field(x*.7f,y*.25f)-soil*.22f;break;
            case Leaves:
                brightness+=.38f*rough+.54f*speck+zone*.28f;
                if(season==Climate.Arid)pigment=V.Lerp(pigment,new(121,115,64),.4f);
                grain=37;break;
            case Water:
                return baseColor*(.61f+rough*.39f+zone*.26f)+new V(Max(0,speck-.32f)*188);
            default:
            {
                var plaster=mat.Read(Panel.Stucco,x*.021f,y*.024f,mip+1,new(170,158,139));
                pigment*=new V(.37f)+plaster*new V(.00365f,.00396f,.00438f);
                brightness-=rain*.39f+stain*.092f;
                break;
            }
        }
        float baseDirt=soil*(.20f+.2f*(.5f+rough));
        pigment*=brightness-baseDirt;
        if(season==Climate.Snow)
        {
            float snow=Ramp(.39f,.94f,up+rough*.19f+zone*.28f+soil*.42f);
            float cover=Limit(.88f+zone*.16f+rough*.079f);
            // Keep some roofing visible through blowing snow. Let the same cold
            // skylight as the snowfield cool horizontal surfaces without clipping.
            pigment=V.Lerp(pigment,new V(184,198,216)+new V(rough*17+zone*21),snow*cover);
            lighting=V.Lerp(lighting,lighting*new V(.906f,.951f,1.014f),.41f+.59f*snow);
            grain*=1-snow*.38f;
        }
        else if(season==Climate.Arid)
        {
            float dust=Limit(.10f+up*.15f+soil*.37f+zone*.15f);
            pigment=V.Lerp(pigment,new V(188,154,110),dust);
        }
        V result=lighting*pigment;
        float haze=Ramp(88,246,p.Z)*.069f;
        result=V.Lerp(result,new V(170,180,188),haze);
        result+=new V(3,3,3)+new V(grain*speck*ao);
        return Tone(result,.89f);
    }
}
#endif
