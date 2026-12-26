#if NEX_BETA
using System;
using static System.MathF;
using V=System.Numerics.Vector3;

namespace Nex.App;

internal sealed partial class CivicMesh
{
    void Dome(float x,float y,float z,float r,int c)
    {
        for(int j=0;j<9;j++){
            float a=j*PI/18,b=(j+1)*PI/18;
            Tube(x,y,z+r*Sin(a),r*Cos(a),Max(0,r*Cos(b)),r*(Sin(b)-Sin(a)),c,24);
        }
        Tube(x,y,z+r,.64f,.25f,4,0xd4a556,8);
    }
    void Lattice(float x,float y,float z,float r,float height,int c)
    {
        V Point(int i,int j){
            float t=j/12f,a=r*((1-t)*(1-t)+.055f);
            return new V(x+(i%2==0?a:-a),y+(i<2?a:-a),z+height*t);
        }
        for(int j=0;j<12;j++)
        {
            for(int i=0;i<4;i++)
            {
                V a=Point(i,j),b=Point(i,j+1);
                int next=i^(i%3==0?1:2);
                Beam(a,b,Max(.5f,r*.07f*(1-j/13f)),c);
                Beam(a,Point(next,j),.43f,c);
                Beam(a,Point(next,j+1),.38f,c);
                Beam(b,Point(next,j),.38f,c);
            }
            if(j==3 || j==6 || j==10){
                float q=Point(0,j).X-x+1.2f;
                Box(x-q,y-q,z+height*j/12,2*q,2*q,1.9f,c);
            }
        }
        Tube(x,y,z+height,.73f,.24f,9,Steel,6);
    }
    void Figure(float x,float y,float z,float r,int copper)
    {
        Tube(x,y,z,r,r*.53f,3.2f*r,copper,10);
        Tube(x,y,z+r*3.2f,r*.53f,r*.81f,r*1.6f,copper,10);
        Tube(x,y,z+r*4.8f,r*.36f,r*.42f,r*.81f,copper,12);
        Dome(x,y,z+r*5.61f,r*.42f,copper);
        Beam(new(x,y,z+4.45f*r),new(x-r,y+r*.4f,z+3.55f*r),r*.23f,copper);
        Beam(new(x,y,z+4.52f*r),new(x+r*.97f,y,z+r*6.32f),r*.22f,copper);
        Tube(x+r*.97f,y,z+6.3f*r,.9f,.61f*r,.47f*r,copper);
        Tube(x+r*.97f,y,z+6.77f*r,.31f*r,.1f,r*.87f,0xebae4a);
        for(int i=0;i<7;i++){
            float a=Tau*i/7;
            Beam(new(x,y,z+5.57f*r),new(x+Cos(a)*r,y+Sin(a)*r,z+6*r),r*.07f,copper);
        }
    }
    bool Landmark(int f)
    {
        float x=W/2,y=H/2,r=Min(x,y),t=Max(16,f*12);
        switch(style)
        {
            case "Clock":Clockhouse(f);break;
            case "Space":AirControl(f);break;
            case "Lighthouse":HarbourLight(f);break;
            case "WaterTank":MunicipalTank(f);break;
            case "Silo":GrainStorage(f);break;
            case "Iron":Lattice(x,y,1,r*.82f,t,plan.Id=="CAOILD"?Slate:0x866b51);break;
            case "Pyramid":Pyramid(f);break;
            case "Church":Chapel(f);break;
            case "Castle":Keep(f);break;
            case "Obelisk":Obelisk(t);break;
            case "Lady":case "Monument":
                if(plan.Id=="CAMIAM08"){ArizonaMemorial();break;}
                if(plan.Id=="CAEAST02"){PortraitBust();break;}
                for(int i=0;i<4;i++){
                    float a=r*(.74f-i*.105f);Box(x-a,y-a,1+i*t*.065f,a*2,a*2,t*.065f,Concrete);
                }
                if(style=="Lady")Figure(x,y,t*.26f+1,t*.093f,0x63a18e);
                else if(plan.Id=="CAEGYP03"){
                    Box(8,12,4,W-16,H-24,13,0xd3a86e);
                    Tube(W-25,y,17,17,11,21,0xc69a66);
                }
                else if(plan.Id=="CAEAST01"){
                    Box(x-7,y-7,t*.26f,14,15,t*.54f,0x74685b);
                    Box(x-2,y+7,t*.45f,4,4,t*.24f,0x74685b);
                    Box(x-8,y-7,t*.66f,16,17,5,0x74685b);
                }
                else Figure(x,y,t*.26f+1,t*.075f,0x607675);
                break;
            case "Arch":StoneGate(f);break;
            case "Fountain":FountainCourt();break;
            case "Fuel":FillingStation();break;
            case "Fort":Outpost(f);break;
            case "Kiosk":StreetKiosk();break;
            case "Tent":FieldTent();break;
            case "Stands":Amphitheatre();break;
            case "Wall":FortressWall();break;
            case "Bridge":SuspensionSpan();break;
            case "Sign":case "Screen":RoadsideSign();break;
            case "Lab":case "Landing":case "Pad":ResearchSite();break;
            default:return false;
        }
        return true;
    }
}
#endif
