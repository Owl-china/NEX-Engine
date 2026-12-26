#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;
using static Nex.App.TemperateHd.Chunk;

namespace Nex.App;

internal sealed partial class CliffSurface
{
    // Native-pixel relief, before normal and occlusion sampling. The smoothed
    // TMP depth is relative to the projected row, so beds turn with the wall.
    static float Bed(float x,float y,float depth,float warp) =>
        .075f*(y-.70f*(y+depth)+.038f*x+warp);

    void WeatherFace(CliffTag tag,float x,float y,float depth,float bend,float chip,float fold,
        ref float section,ref float crack,ref float u,ref float v)
    {
        if ((tag & (CliffTag.Fissure|CliffTag.Cascade))!=0) return;
        bool iceFace=(tag&CliffTag.Material)==CliffTag.Ice;
        float sand=art.Sand?1:0,snow=art.Snow?1:0;
        if(lab?.IsEarth==true)
        {
            var zone=lab.Climate(x,y);
            sand=zone.X;snow=zone.Y;
        }
        float glacier=iceFace?art.Glacier:0;
        sand=iceFace?0:sand*art.Sandstone;
        snow=iceFace?0:snow*art.SnowLedges;
        if(glacier>0)
        {
            // A few tall seracs, with separate, tapering joints. No periodic grid.
            float a=(x+.11f*y+5.4f*fold+2.44f*bend+.66f*chip)/21;
            float b=(y-.085f*x+4.5f*bend+1.2f*chip)/83;
            float body=Fracture(a,b,1636,out float gap,out float tone);
            float weathering=S(-.61f,.46f,.6f*fold+.52f*bend+.37f*chip);
            float cleft=(1-S(.006f,.124f,gap))*(.17f+.83f*weathering);
            float rib=S(.017f,.076f,gap)*S(.23f,.076f,gap);
            section=float.Lerp(section,.63f*section+(.26f+.48f*weathering)*(body-.57f)+.36f*(tone-.5f)+.17f*rib,glacier);
            crack=float.Lerp(crack,Max(.51f*crack,cleft),glacier);
            u=float.Lerp(u,(a*22+2.4f*section)/154,glacier);
            v=float.Lerp(v,(y+4*bend+4*fold+.85f*section)/196,glacier);
        }
        if(sand>0)
        {
            float layer=Bed(x,y,depth,1.72f*bend+.48f*chip+3.25f*fold);
            float p=Frac(layer);
            float shelf=S(0,.17f,p)*S(1,.53f,p);
            float split=1-S(.005f,.116f,Min(p,1-p));
            float strength=.56f+.35f*fold+.18f*chip;
            section+=sand*strength*(1.13f*shelf-.52f-.45f*split);
            crack=Max(crack,sand*split*Sat(strength+.13f));
            v=float.Lerp(v,(y-.54f*(y+depth)+3.1f*bend+2*fold+.68f*section)/103,sand);
        }
        if(snow>0)
        {
            // Tilted broken ledges catch snow. Keep the steeper faces exposed.
            float body=Fracture((x+.17f*y+2*bend)/32,(y-.25f*x+1.4f*bend+fold*4)/15,
                319,out float gap,out float tint);
            section+=snow*(.57f*(body-.54f)+.22f*(tint-.5f)-.09f*section);
            crack=Max(crack,snow*.54f*(1-S(.012f,.09f,gap)));
        }
    }

    static Vector3 SandFace(Vector3 stone,float bed,float up,float direct,float shadow,
        float fault,float mineral,float wash,float chip,float grit,float dust)
    {
        float lamina=N(bed*.82f,bed*2.1f,261)+.42f*N(bed*4,bed*6,827);
        float seam=Sat(.38f+.30f*lamina+.22f*wash);
        float patina=Sat(.45f+.24f*wash+.31f*mineral+.22f*chip);
        var oxide=Mix(new(172,105,66),new(125,72,49),seam);
        var sun=Mix(oxide,new(212,162,99),Sat(.16f+.42f*patina+.31f*up));
        float brightness=Sat((Luma(stone)-18)/155);
        var face=Mix(stone*new Vector3(1.02f,.91f,.85f),sun*(.34f+.94f*brightness),.53f);
        face*=1+.105f*lamina+.034f*grit-.26f*fault-.13f*shadow;
        face+=new Vector3(22,15,7)*(direct*up);
        return Mix(face,new Vector3(196,151,98)*(.8f+.25f*direct+.11f*chip+.07f*grit),dust);
    }

    static Vector3 SnowFace(Vector3 stone,float up,float rim,float lee,float lit,float shadow,
        float ao,float fault,float wash,float chip,float grit,float mineral,float wet)
    {
        float catchment=.69f*up+.74f*rim+.42f*lee+.15f*wash+.105f*chip+.06f*grit-.19f*fault;
        float cap=S(.27f,.82f,catchment);
        float under=S(.08f,.29f,catchment)*(1-cap);
        var rock=Mix(new(54,61,73),new(143,143,139),Sat(.45f+.23f*mineral+.22f*wash+.18f*chip));
        rock=Mix(rock*(.57f+.72f*lit-.29f*shadow),stone,.52f);
        rock*=1-.12f*under-.19f*fault-.21f*wet;
        var snow=Mix(new(131,158,189),new(214,229,241),Sat(.51f+.45f*lit-.32f*shadow-.56f*ao));
        snow*=1+.042f*grit+.048f*wash+.026f*chip;
        return Mix(stone,Mix(rock,snow,cap*(1-.69f*wet)),.78f);
    }

    static Vector3 IceFace(Vector3 stone,float up,float rim,float lit,float shadow,float ao,
        float fault,float wash,float chip,float grit,float mineral,float wet,float axis)
    {
        float fracture=S(.28f,.87f,fault+.11f*chip);
        float glint=S(.06f,.32f,fault)*S(.76f,.32f,fault);
        float depth=Sat(.27f+.31f*shadow+.23f*ao+.36f*fracture-.22f*lit-.12f*mineral+.12f*wash);
        float vein=N(axis*2.2f,axis*.74f,132);
        var deep=new Vector3(11,57,88);
        var blue=Mix(new(38,122,163),new(137,213,224),Sat(.35f+.36f*lit+.24f*mineral+.14f*vein));
        var face=Mix(stone,blue,.36f);
        face=Mix(face,deep,depth*.72f);
        face+=new Vector3(33,45,48)*(glint*(.47f+lit)+.19f*vein+.1f*grit);
        float cap=S(.32f,.94f,.68f*up+.78f*rim+.12f*wash+.12f*chip+.045f*grit-.26f*fracture);
        var frost=new Vector3(198,225,237)*(.90f+.15f*lit-.19f*shadow+.046f*grit);
        face=Mix(face,frost,cap*.82f);
        return Mix(face,new Vector3(7,44,61)+face*.46f,wet*.86f);
    }
}
#endif
