#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using static System.MathF;
using V=System.Numerics.Vector2;

namespace Nex.App;

internal sealed partial class VolcanicTerrain
{
    internal readonly TerrainActivity Activity;
    TerrainActivityRules Fx=>Activity.Config;
    internal readonly record struct Hotspot(V Position,int Key,float Size);
    internal readonly record struct FaultLine(V A,V B,float Width,float Progress,float End,int Key);
    internal readonly record struct Bank(V Lip,V Impact,int Key,float Width,FaultLine[] Stream);
    internal readonly record struct Fissure(Hotspot Root,FaultLine[] Branches);
    internal readonly List<Hotspot> Boils=new();
    internal readonly List<Bank> Banks=new();
    internal readonly List<Fissure> Fissures=new();

    // Integer hashing makes a site independent of visibility, zoom, other
    // effect switches and quality. No calls into the world's random stream.
    static float Rand(int seed)
    {
        uint x=unchecked((uint)seed);
        x=unchecked((x^(x>>16))*0x7feb352du);
        x=unchecked((x^(x>>15))*0x846ca68bu);
        return ((x^(x>>16))>>8)*(1f/16777216);
    }
    static float Unit(float x)=>x-Floor(x);
    static float Ease(float x){x=Sat(x);return x*x*(3-2*x);}
    static float Sq(float x)=>x*x;
    static float RangeSq(V a,V b)=>Sq(a.X-b.X)+4*Sq(a.Y-b.Y);

    void LocateActivity(List<(int X,int Y,int R)> obstacles)
    {
        if(!Fx.Enabled)return;
        int limit=HalfSpan-70;
        int salt=Rules.Seed*31;
        if(Fx.Bubbles>0 || Fx.Refraction>0 || Fx.Eruptions.Runs(Fx.Enabled,Rules.Flow))
        {
            int n=Fx.SeaSpacing;
            for(int j=-limit/n;j<=limit/n;j++)
            for(int i=-limit/n;i<=limit/n;i++)
            {
                int key=unchecked(salt+15721*i+112651*j);
                float x=(i+.61f*Rand(key)-.31f)*n;
                float y=(j+.73f*Rand(key+2)-.35f)*n*.5f;
                float size=5.5f+12.5f*Sq(Rand(key+8));
                if(Distance(x,y)>-size-31 || Distance(x,y+rise)>-size-26 ||
                    Distance(x,y+rise*.5f)>-size-22 || Abs(x)>limit || Abs(y)>limit*.5f)continue;
                Boils.Add(new(new(x,y),key,size));
            }
        }
        if(Fx.Stones>0 || Fx.Seep>0)
        {
            // Only the south-facing wall is visible in this projection. Trace
            // a continuous piece of rock down to a genuinely open landing pool.
            for(int x=-limit+37;x<=limit;x+=29)
            for(int y=-limit/2+35;y<limit/2-rise-35;y+=4)
            {
                if(Distance(x,y)<0 || Distance(x,y+4)>=0)continue;
                int edge=y;
                while(edge<y+4 && Distance(x,edge+1)>=0)edge++;
                int key=unchecked(salt+17011*x+3571*edge);
                if(Distance(x,edge-17)<13 || Distance(x,edge+19)>-20 ||
                    Distance(x-11,edge-9)<-1 || Distance(x+11,edge-9)<-1 ||
                    Rand(key+1)<.38f)continue;
                bool ok=true;
                foreach(var a in alcoves)
                    if(Abs(a.X-x)<a.Radius+25 && Abs(a.Bank-edge)<rise+55){ok=false;break;}
                if(!ok)continue;
                var foot=new V(x,edge+24);
                foreach(var a in Banks)
                    if(RangeSq(a.Impact,foot)<Sq(Fx.BankSpacing*(.73f+.40f*Rand(key+4)))){ok=false;break;}
                for(int t=0;ok && t<=rise+14;t+=9)
                    if(Distance(x,foot.Y+t)>-30)ok=false;
                if(!ok)continue;
                var lip=new V(x,edge-rise*(.65f+.29f*Rand(key+13)));
                float width=1.1f+2.9f*Rand(key+8);
                var stream=new List<FaultLine>();
                V a0=lip;
                int count=Math.Max(6,(int)((foot.Y-lip.Y)/4));
                for(int k=1;k<=count;k++)
                {
                    float p=(float)k/count;
                    V b=V.Lerp(lip,foot,p);
                    b.X+=Sin(p*PI)*(3.6f*Sin(p*9+x)+5*Rand(key+51*k)-2.5f);
                    stream.Add(new(a0,b,width*(.54f+.72f*Rand(key+11*k)),(k-1f)/count,p,key+43*k));
                    a0=b;
                }
                Banks.Add(new(lip,foot,key,width,stream.ToArray()));
            }
        }

        if(Fx.Cracks==0 && Fx.Steam==0)return;
        // Only filter cosmetic marks. Do not insert these clearances into
        // the obstacle list that is about to determine passability.
        var clearings=new List<V>();
        if(Fx.Clearance>0)
            foreach(var (_,x,y) in Rules.DrillOrders())
                if((uint)x<grid && (uint)y<grid)
                    clearings.Add(new V((x-y)*30,(x+y-2*middle)*15));
        bool Clear(V p,float pad)
        {
            if(Distance(p.X,p.Y)<pad+(Rules.Crags>0?58:32) || InCaldera(p.X,p.Y,40))return false;
            foreach(var center in clearings)if(RangeSq(p,center)<Sq(Fx.Clearance+pad))return false;
            foreach(var (x,y,r) in obstacles)
                if(RangeSq(p,new(x,y))<Sq(r*1.14f+pad))return false;
            return true;
        }
        int spacing=Fx.CrackSpacing;
        for(int j=-limit/spacing;j<=limit/spacing;j++)
        for(int i=-limit/spacing;i<=limit/spacing;i++)
        {
            int key=unchecked(salt+5741*i+154873*j+609);
            if(Rand(key+351)<.20f)continue;
            for(int attempt=0;attempt<7;attempt++)
            {
                int s=key+873*attempt;
                V raw=new((i+Rand(s)*.94f-.47f)*spacing,(j+Rand(s+19)*.96f-.48f)*.5f*spacing);
                if(!Clear(raw,20))continue;
                V center=raw-new V(0,rise);
                bool ok=true;
                foreach(var a in Fissures)
                    if(RangeSq(a.Root.Position,center)<Sq(.64f*spacing)){ok=false;break;}
                if(!ok)continue;
                float size=.65f+.68f*Rand(s+83);
                var lines=new List<FaultLine>();
                void Arm(V from,float heading,int steps,float width,int id,bool fork)
                {
                    float angle=heading;
                    for(int k=0;k<steps;k++)
                    {
                        int h=unchecked(id+151*k);
                        float p=k/(float)steps;
                        angle=float.Lerp(angle,heading,.37f)+1.54f*(Rand(h)-.5f);
                        float length=(3.5f+8.5f*Rand(h+3))*size;
                        V b=from+new V(Cos(angle),.5f*Sin(angle))*length;
                        if(!Clear(b+new V(0,rise),6))break;
                        float w=width*(.61f+.67f*Rand(h+9))*(1-.89f*p);
                        lines.Add(new(from,b,w,p,(k+1f)/steps,h));
                        if(fork && k>0 && k<steps-2 && Rand(h+14)<.27f)
                            Arm(b,angle+(Rand(h+7)<.5f?-1:1)*1.08f,3+(int)(4*Rand(h+13)),w*.53f,h+4104,false);
                        from=b;
                    }
                }
                float dir=Rand(s+8)*PI;
                Arm(center,dir,7+(int)(9*Rand(s+36)),2.7f*size,s+140,true);
                Arm(center,dir+PI+.46f,5+(int)(7*Rand(s+98)),2*size,s+212,true);
                if(Rand(s+25)>.45f)Arm(center,dir-1.32f,6,1.4f*size,s+321,false);
                if(lines.Count<5)continue;
                Fissures.Add(new(new(center,s,size),lines.ToArray()));
                break;
            }
        }
    }
}
#endif
