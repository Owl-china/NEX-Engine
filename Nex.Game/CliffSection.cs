#if NEX_BETA
using System;
using System.Buffers;
using System.Numerics;
using static System.MathF;
using Nex.Core;
namespace Nex.App;

internal sealed partial class CliffSurface
{
    // In native screen pixels. TMP Z increases down a horizontal plane and
    // is constant on an upright face. Extra pixels use the same base level.
    internal const int FaceRise=15*TerrainHeight.CliffRise;
    internal static byte EncodeRise(int depth,int worldY,int datum)=>
        (byte)(1+Math.Clamp(depth+14-worldY-15*datum,0,FaceRise));

    static bool LandSection(CliffTag tag)=>tag is CliffTag.Rock or CliffTag.Ice;
    bool HasSection=>!lunar && !urban &&
        (sandstone!=null || alpine!=null || temperate!=null || serac!=null);
    float SectionAmount(CliffTag tag)=>tag==CliffTag.Ice?(serac!=null?art.Glacier:0):
        art.Sand?(sandstone!=null?art.Sandstone:0):
        art.Snow?(alpine!=null?art.SnowLedges:0):temperate!=null?art.Temperate:0;
    Vector4[]? sectionField;

    // Construct two independent boundaries from visible TMP samples. X is
    // signed distance inside the descending face, Y the height there (0..1).
    // Z measures distance to a step up behind the plateau; W is its vertical
    // displacement. Only the lip of this second edge faces the camera.
    void CrossSection(byte[] levels)
    {
        var map=sectionField=ArrayPool<Vector4>.Shared.Rent(count);
        BuildSection(levels,map,w,h,src.ZBuffer);
    }
    internal static void BuildSection(byte[] levels,Vector4[] site,int w,int h,short[]? depth=null)
    {
        const float far=32;
        Array.Fill(site,new Vector4(-far,.5f,far,0),0,w*h);
        for(int j=3;j<h-3;j++)
        for(int i=3;i<w-3;i++)
        {
            int k=j*w+i;
            int z=levels[k]-1;
            if(z<0)continue;
            if(z>0 && z<FaceRise)
            {
                // Reject isolated colours, any upward jump and horizontal
                // shelves. Small holes are closed by the subpixel lip.
                int above=levels[k-w]-1,below=levels[k+w]-1;
                if(above>=0 && below>=0 && above>below && above-below<=5)
                    site[k]=new(far,z/(float)FaceRise,far,0);
            }
            if(z<FaceRise-4)continue;
            // The high side of a rear-facing cliff jumps directly to the
            // upper plane. Unwritten dirt outside the TMP is not a low cell.
            int prior=levels[k-w],ll=levels[k-1],rr=levels[k+1];
            bool edge=Low(prior) || Low(ll) || Low(rr);
            if(!edge && prior==0)edge=Low(levels[k-2*w])||Low(levels[k-3*w]);
            if(!edge && depth!=null && depth[k]!=short.MinValue)
            {
                bool Drop(int n)=>depth[n]!=short.MinValue && depth[k]-depth[n]>FaceRise*.56f;
                edge=Drop(k-w) || Drop(k-1) || Drop(k+1) || (prior==0 && Drop(k-3*w));
            }
            if(edge)site[k].Z=0;
        }
        static bool Low(int sample)=>sample is >0 and <FaceRise/2;

        void Visit(int k,int m,float d,int y)
        {
            ref var p=ref site[k];var q=site[m];
            bool inside=p.X>0;
            float travel=inside==(q.X>0)?Abs(q.X)+d:.5f*d;
            if(travel<Abs(p.X))
            {
                p.X=inside?travel:-travel;
                if(!inside)p.Y=q.Y;
            }
            if(q.Z+d<p.Z){p.Z=q.Z+d;p.W=q.W+y;}
        }
        const float diag=1.41421356f;
        for(int y=1;y<h-1;y++)
        for(int x=1;x<w-1;x++)
        {
            int k=y*w+x;
            Visit(k,k-1,1,0);Visit(k,k-w,1,1);
            Visit(k,k-w-1,diag,1);Visit(k,k-w+1,diag,1);
        }
        for(int y=h-2;y>0;y--)
        for(int x=w-2;x>0;x--)
        {
            int k=y*w+x;
            Visit(k,k+1,1,0);Visit(k,k+w,1,-1);
            Visit(k,k+w+1,diag,-1);Visit(k,k+w-1,diag,-1);
        }
    }

    static float RearFace(Vector4 profile)=>S(-4,-26,profile.X)*S(32,7,profile.Z);
    // Shallow fractures in the plateau converge on the same sheet boundary
    // that splits the wall. They thin out before they reach the interior.
    static Vector3 IceCap(Vector3 ground,float x,float y,float degree,float distance,
        float arc,float macro,float wash,float chip,float grit,float shade)
    {
        float reach=S(24,5,distance);
        if(reach*degree<=0)return ground;
        float drift=N(.053f*x,.036f*y,766)+wash*.25f;
        float q=N(.012f*x,.019f*y,952)+.36f*macro;
        float fissure=IceBreak(x,y,macro,wash,chip);
        float taper=S(22,3,distance+6*q-4*wash);
        float edge=Abs(fissure)-(.004f+.015f*taper);
        float crack=S(.016f,-.009f,edge)*taper*(.76f+.24f*wash);
        float lip=S(.061f,.008f,edge)*(1-crack)*taper;
        float sun=Sat(.77f+.17f*drift+.14f*macro+.07f*chip-.22f*arc);
        var pack=PolarIce.Surface(1,sun,1,.68f,4*drift,q,chip,grit);
        var cool=Mix(pack,new Vector3(115,154,182),.29f+.33f*q+.09f*drift);
        cool+=new Vector3(24*lip+7*chip+5*grit);
        cool=Mix(cool,new Vector3(43,72,96)*(1+.21f*drift+.09f*grit),crack*shade);
        return Mix(ground,cool,degree*reach*(.82f+.16f*q+.22f*taper));
    }
    static float IceBreak(float x,float y,float macro,float wash,float chip)
    {
        // Unequal blocks cleave obliquely. The same fracture field is used
        // for the slab, lip and face, avoiding a regular spacing at the top.
        float bend=N(.0057f*x,.013f*y,994);
        float u=x+.47f*y+21*bend+8.6f*macro+3.58f*wash+.98f*chip;
        float v=y-.19f*x+9*N(.011f*x,.016f*y,870)+3.5f*macro+1.63f*wash+.35f*chip;
        TemperateHd.Chunk.Fracture(u*.0164f,v*.0091f,184,out float gap,out float shelf);
        return (shelf>.51f ? -1:1)*gap;
    }
    Vector3 IceSection(Vector3 dye,Vector4 shape,float x,float y,float z,float cap,float shade,
        float occlusion,float macro,float wash,float chip,float grit,float aspect)
    {
        float q=.72f*macro+.46f*wash,fine=.69f*chip+.43f*grit;
        float layer=.13f+.47f*z+.13f*N(x*.006f,y*.01f,719)+.041f*wash+.008f*fine;
        float bands=9*N(5*layer+.003f*x,y*.007f,133)+6*N(18*layer,.019f*x,812)
            +4*N(39*layer,.021f*y,407);
        float crack=S(100,37,dye.X);
        float lip=S(.39f,.94f,z+.14f*macro);
        float fissure=lip>0?S(.032f,.004f,Abs(IceBreak(x,y,macro,wash,chip)))*lip:0;
        float occ=Sat(1-art.Shade*(.49f*shape.Z+.13f*occlusion+.17f*shade));
        float face=Sat(.15f+.32f*shape.Y+.16f*shape.W+.19f*wash+.049f*chip);
        float up=Sat(face+.79f*cap+.14f*macro);
        float sun=Sat(.09f+.91f*shape.Y+.09f*aspect+.08f*macro+.13f*shape.W+.28f*cap);
        sun=float.Lerp(.45f,sun*(1-.32f*shade),art.Shade);
        var color=PolarIce.Surface(up,PolarIce.Sun(sun,occ),occ,layer,bands,q,fine,grit);
        float cutLight=art.Shade*(.13f*shape.W+.23f*(shape.Y-.4f)-.10f*shape.Z)+.042f*chip;
        color*=1+cutLight;
        color+=new Vector3(-7,2,9);
        float frost=Sat(.11f+.08f*wash+.075f*chip+.065f*shape.W);
        color=Mix(color,dye,.089f+frost);
        color+=new Vector3(2.0f,5.5f,7.4f)*(1-shape.Y);
        return Mix(color,new Vector3(33,66,93)*(1+.17f*q+.09f*grit),Max(crack*.86f,fissure*.66f));
    }

    // Upper surface of a closed ice field, in the same projected coordinates
    // as its lip. Keep most of the slab continuous between crevasses.
    internal static Vector3 SnowBridge(Vector3 soil,float x,float y,float weight,float shade,bool detail,float margin)
    {
        float macro=N(x*.022f,y*.034f,2404),wash=N(x*.071f,y*.089f,479);
        float chip=N(x*.33f,y*.45f,37);
        float grain=detail?N(x*1.21f,y*1.56f,113):N(x*.77f,y*.74f,113);
        float q=N(.012f*x,.019f*y,952)+.36f*macro;
        float drift=N(.053f*x,.036f*y,766)+.25f*wash;
        float light=Sat(.595f+.127f*drift+.108f*macro+.047f*chip+.117f*q-.038f*wash);
        var ice=PolarIce.Surface(.95f,light,1,.62f,4*drift,q,.74f*chip,.71f*grain);
        float expanse=S(-.43f,.61f,N(.0052f*x,.0089f*y,435)+q*.29f+.13f*chip);
        ice+=new Vector3(-14,-3,10)*(.48f+.64f*expanse)+new Vector3(5*wash-6*expanse);
        float cut=IceBreak(x,y,macro,wash,chip);
        float open=S(-.30f,.46f,N(.009f*x,.016f*y,159)+.34f*macro+.085f*wash+.36f*margin)*(.54f+.46f*margin);
        float edge=Abs(cut)-(.012f+.014f*margin)*open;
        float crack=S(.022f,-.009f,edge)*open;
        float lip=S(.105f,.013f,edge)*(1-crack)*open;
        ice+=new Vector3(lip*(cut>0 ? 31:-29)+3*chip+2*grain+4*q-5*expanse);
        ice=Mix(ice,new Vector3(51,81,104)*(1+.19f*q+.08f*grain),shade*crack*.96f);
        return Mix(soil,ice,weight*Sat(.83f+.092f*q+.11f*open+.20f*lip));
    }
}
#endif
