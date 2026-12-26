#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;
using static Nex.App.CivicMaterials.Finish;

namespace Nex.App;

// Each view captures one appearance. This setting never enters pathing or terrain classification.
internal enum UrbanDesign { Original, Stone, Quay, Shower, Garden }
internal sealed partial class UrbanSurface
{
    internal UrbanDesign Design { get; init; } = Setting(Environment.GetEnvironmentVariable("NEX_URBAN_STYLE"));
    internal static UrbanDesign Setting(string? style)=>style?.ToLowerInvariant() switch
    {
        "original"=>UrbanDesign.Original, "stone"=>UrbanDesign.Stone, "quay"=>UrbanDesign.Quay,
        "shower"=>UrbanDesign.Shower, "garden"=>UrbanDesign.Garden, _=>UrbanDesign.Quay
    };

    static Vector3 Wet(Vector3 c,float u,float v,float wear,float gutter,float grain,bool road)
    {
        float fine=Noise((u-v)*.34f,(u+v)*1.01f);
        float patch=Noise(u/31+.3f,v/24-.37f)+.47f*Noise(u/8,v/7)+.19f*fine;
        float water=Smooth(.115f,.26f,wear*.54f+gutter*.13f+patch);
        float gleam=Smooth(-.39f,.47f,Noise((u-v)*.0191f,(u+v)*.0037f)+.22f*patch);
        float glint=Smooth(.43f,.59f,fine+patch*.43f);
        float reflect=(road?.39f:.31f)*water+.05f+.09f*gleam;
        var sky=Vector3.Lerp(new(76,95,112),new(185,202,212),gleam);
        c=Vector3.Lerp(c,sky+new Vector3(fine*36+glint*44),reflect);
        return c+new Vector3(grain*.32f);
    }

    static Vector3 Leaves(float u,float v,float grain,float wear)
    {
        float tufts=Noise(u*.41f,v*.38f);
        float growth=Noise(u*.093f,v*.078f);
        float leaf=Hash((int)Floor(u*1.7f),(int)Floor(v*2.3f));
        var c=Vector3.Lerp(new(38,53,31),new(108,127,55),Sat(.43f+growth*.72f+leaf*.56f+tufts*.72f));
        float bloom=Smooth(.29f,.53f,growth+tufts*.44f)*Smooth(.25f,.43f,leaf);
        c=Vector3.Lerp(c,new(200,170,98),bloom*.72f);
        return c+new Vector3(wear*12+tufts*39+grain*1.32f);
    }

    static Vector3 GardenVerge(Vector3 path,float d,float along,float u,float v,float grain,float wear,float aa)
    {
        float block=Abs(Wrap(along,64)),end=Min(26-block,2.01f-Abs(d-41.46f));
        float bed=Smooth(-.46f,.47f,end+grain*.018f);
        var c=Vector3.Lerp(path,Leaves(u,v,grain,wear),bed);
        c+=new Vector3(15*Stripe(end+.48f,.29f,aa)-32*Stripe(end,.24f,aa));
        return c;
    }

    Vector3 Promenade(CivicMaterials m,float u,float v,float wear,float dirt,float grain,float aa,
        int mip,bool brick,float patch,float twist)
    {
        float x=u+twist*.21f,y=v+patch*.23f;
        float corner=Min(Abs(Wrap(x-15,60)),Abs(Wrap(y-15,60)));
        float band=Stripe(corner,1.12f,aa),line=Stripe(corner-1.66f,.122f,aa);
        var pale=m.Read(Limestone,x*.0131f+.1f,y*.0131f+.22f,mip+1,new(185,175,158));
        var granite=m.Read(Setts,x*.0086f,y*.0086f,mip,new(115,108,96));
        float grit=wear*22+patch*15-dirt*19+grain*.91f;
        if(Design==UrbanDesign.Stone)
        {
            Vector3 c;
            if(brick)
            {
                var border=Vector3.Lerp(granite, new Vector3(87,96,102),.45f);
                var tile=m.Read(Limestone,(x+y)*.008f,(y-x)*.008f,mip,new(172,167,159));
                c=Vector3.Lerp(Neutral(tile,.79f)*new Vector3(.9f,.946f,.98f),border,band);
                c-=new Vector3(line*37);
            }
            else c=Neutral(pale,.74f)*new Vector3(.96f,.97f,.99f);
            return c+new Vector3(grit*.71f-Stripe(corner,.125f,aa)*21);
        }
        if(Design==UrbanDesign.Quay)
        {
            var worn=m.Read(Concrete,x*.011f,y*.011f,mip,new(163,157,148));
            var ashlar=m.Read(Pavers,x*.0182f,y*.0182f,mip+1,new(141,104,81));
            var path=Vector3.Lerp(granite*new Vector3(1.04f,1.01f,.96f),worn,.21f);
            var road=Vector3.Lerp(ashlar*new Vector3(.95f,.85f,.82f),granite*.87f,.39f);
            var c=brick?road:path;
            float slab=brick?Min(Abs(Wrap(u-15,90)),Abs(Wrap(v-15,90))):corner;
            // Narrow courses of salvaged kerbstone sit flush with the paving.
            float joint=brick?.77f:.56f;
            float inset=Stripe(slab,joint,aa)*Sat(.42f+wear*.35f+patch*.21f);
            c=Vector3.Lerp(c,Neutral(pale,.67f)*.76f,inset);
            c+=new Vector3(grit*1.17f-Stripe(slab-joint-.1f,.128f,aa)*18);
            return ServiceLid(c,u,v,wear,grain,aa);
        }
        if(Design==UrbanDesign.Shower)
        {
            var wet=m.Read(WetBasalt,x*.021f,y*.021f,mip+1,new(87,93,98));
            var c=brick?Vector3.Lerp(wet,granite*.68f,.59f):Vector3.Lerp(wet,pale*.64f,.42f);
            c+=new Vector3(grit*.64f-Stripe(corner,.26f,aa)*21);
            return Wet(c*new Vector3(.84f,.87f,.91f),u,v,wear,dirt,grain,false);
        }
        var clay=m.Read(Pavers,x*.0214f,y*.0214f,mip+1,new(151,112,85));
        var promenade=Vector3.Lerp(clay*new Vector3(1.04f,.94f,.84f),pale,.29f);
        var walk=Vector3.Lerp(pale,granite,.40f);
        var body=brick?promenade:Neutral(walk,.87f);
        body=Vector3.Lerp(body,granite*.84f,Stripe(corner,.87f,aa));
        return body+new Vector3(grit*.84f);
    }
}
#endif
