#if NEX_BETA
using System;
using System.Buffers;
using System.Numerics;
using static System.MathF;

namespace Nex.App;

internal sealed partial class CliffSurface
{
    // Native-pixel relief. X tells which terrace meets the rock, Y is the
    // convex/concave bend, Z the local horizon and W the broad exposure.
    Vector4[]? terraces;

    static bool LandRock(CliffTag t) =>
        (t & (CliffTag.Material|CliffTag.Bank|CliffTag.Fissure|CliffTag.Cascade))==CliffTag.Rock;

    // The visible TMP depth minus projected world Y is constant on either
    // plateau. The high ground can be below the lip on the screen. Compare
    // the levels across the local rock boundary before lighting either side.
    void Terraces()
    {
        var result=terraces=ArrayPool<Vector4>.Shared.Rent(count);
        Array.Clear(result,0,count);
        int stride=w+1;
        int span=stride*(h+1);
        var buffer=ArrayPool<int>.Shared.Rent(span*2);
        try
        {
            Array.Clear(buffer,0,stride);
            Array.Clear(buffer,span,stride);
            for(int j=0;j<h;j++)
            {
                int row=(j+1)*stride,total=0,weight=0;
                buffer[row]=buffer[span+row]=0;
                for(int i=0;i<w;i++)
                {
                    int k=j*w+i;
                    int z=src.ZBuffer[k]+14-top-j;
                    // Unpainted corners beyond the map have no altitude.
                    if(src.Pixels[4*k+3]!=0)
                    {
                        total+=Math.Clamp(z,-180,450);
                        weight++;
                    }
                    buffer[row+i+1]=buffer[row+i+1-stride]+total;
                    buffer[span+row+i+1]=buffer[span+row+i+1-stride]+weight;
                }
            }
            float Mean(int c,int rx,int ry)
            {
                int x=2*rx+1,y=2*ry+1;
                int a=c-rx-ry*stride,b=a+y*stride;
                int heightSum=buffer[b+x]-buffer[b]+buffer[a]-buffer[a+x];
                a+=span;b+=span;
                int n=buffer[b+x]-buffer[b]+buffer[a]-buffer[a+x];
                return heightSum/(float)Math.Max(1,n);
            }
            // Keep every sample inside the same 56px input gutter even on
            // a one-pixel output tile. No colour reads from adjacent chunks.
            for(int j=pad-1;j<h-pad+1;j++)
            for(int i=pad-1;i<w-pad+1;i++)
            {
                int k=j*w+i;
                if(field[k].X< -26 || nearest[k]<0 || !LandRock(tags[nearest[k]]))continue;
                int c=j*stride+i;
                float z=Mean(c,4,3);
                float broad=Mean(c,32,26);
                float nx=field[k-5].X-field[k+5].X;
                float ny=field[k-5*w].X-field[k+5*w].X;
                float scale=1/Sqrt(nx*nx+ny*ny+2);
                float reach=Math.Clamp(field[k].X+6,0,11)*scale;
                int across=(int)Round(nx*reach)+(int)Round(ny*reach)*stride;
                float outZ=Mean(c+across,4,3),inZ=Mean(c-across,4,3);
                float bias=.73f*(outZ-z)+.20f*(z-inZ);
                float delta=z-broad;
                float wide=z-Mean(c,43,39);
                float high=S(-4.6f,4.6f,.54f*delta+.67f*wide+bias-.1f*ny);
                float bow=Math.Clamp(delta*.135f,-1,1);
                // Estimate the blocked sky towards the same upper-left sun as
                // Illuminate. Projected heights keep a low patch from casting
                // onto an upper terrace or across a second, higher ledge.
                float near=Mean(c-10-6*stride,4,3);
                float mid=Mean(c-22-13*stride,7,5);
                float far=Mean(c-35-20*stride,10,7);
                float cover=.28f*S(.2f,7,near-z)+.45f*S(1,14,mid-z)+.27f*S(2,22,far-z);
                float air=Math.Clamp(wide*.092f,-1,1);
                result[k]=new(high,bow,cover,air);
            }
        }
        finally {ArrayPool<int>.Shared.Return(buffer);}
    }

    // Both sides retain the actual ground material. Sun catches the worn
    // convex turf, then the cut exposes roots. At the toe the same plane
    // turns concave, sheltering a tapering skirt of fallen stone and loam.
    Vector3 TerraceColor(Vector4 shape,Vector3 original,Vector3 soil,Vector3 rock,
        float dist,float edge,float light,float shadow,float fault,float mineral,
        float drift,float wash,float silt,float chip,float grit,bool path)
    {
        float spread=S(-24.2f,-9.5f,dist);
        if(spread==0)return original;
        float high=Sat(shape.X);
        float shade=art.Shade,amount=Sat(art.Margins);
        float exposure=Sat(.52f+.54f*wash+.33f*silt+.34f*drift+.24f*chip+.11f*grit);
        float earthy=Sat(.58f+.55f*drift-.27f*wash+.33f*silt+.19f*chip-.13f*mineral);
        float loose=.27f*chip+.14f*grit+.13f*silt;
        float rough=1+.082f*chip+.06f*grit+.065f*wash+.08f*silt;
        float sun=Sat(.48f+.42f*light+.16f*wash-.22f*shadow);
        float highLight=Max(0,shape.W),basin=Max(0,-shape.W);
        float roll=shade*(.145f*highLight-.129f*basin-.076f*shape.Z);
        // Warmer exposed rock above, indirect skylight and damp fissures below.
        float curve=shade*(.088f*shape.Y+.097f*shape.W-.074f*shape.Z);
        rock=rock*Max(.54f,1+curve)+new Vector3(2,4,7)*(basin*shade);
        float excess=Max(0,Luma(rock)-155);
        rock*=1-.54f*excess/(136+excess);
        rock=Mix(rock,soil*.39f+rock*.66f,S(57,21,Luma(rock))*.37f);
        var grass=soil*(1+roll)+new Vector3(5,4,1)*(highLight*shade);
        float ledge=edge*.63f+.37f*dist+.45f*chip-.48f*fault;
        // Most fragments belong to just one side. Blend the two
        // descriptions only at turns and partially occluded slopes.
        Vector3 upper=default,lower=default;
        if(high>0)
        {
            float pocket=Sat(.33f+.67f*earthy-.18f*mineral+.22f*fault);
            float cover=high*(.42f+.58f*exposure)*S(-12,1,ledge);
            float rim=ledge-amount*(.33f+4.23f*pocket+2.3f*silt+.87f*chip+.47f*grit);
            float thickness=1.05f+2.65f*earthy+.68f*silt+.36f*chip;
            float crest=S(-13,-1,rim)*S(1,-.65f,rim);
            float cut=S(-.61f,.75f,rim)*S(thickness+1,thickness-.37f,rim);
            float lipShadow=S(-.15f,.84f,rim)*S(thickness+3.7f,thickness-.35f,rim);
            float topRock=S(-1.08f,.93f,ledge+.86f*mineral-.39f*chip);
            float tooth=S(.61f,1.24f,.49f*mineral+.41f*wash+.22f*chip+.31f*(1-earthy));
            float turfDensity=Sat(.94f*pocket+.52f*exposure+.077f-.64f*tooth);
            var turf=Mix(grass,grass*new Vector3(1.01f,1.08f,.89f)+new Vector3(9,7,3),
                cover*(.47f+.3f*earthy));
            turf*=1+crest*(.072f*silt+.055f*grit+.071f*chip+.132f*shade*sun);
            var loam=Mix(new(77,56,37),new(115,88,56),.51f+.23f*chip+.39f*wash+.28f*drift)*rough;
            var roots=Mix(loam,turf*.76f,.23f+.34f*silt+.32f*exposure+.24f*grit);
            float slab=S(-4.8f,1.0f,ledge)*S(8.7f,.4f,ledge);
            var shelf=Mix(rock,rock*new Vector3(1.038f,1.02f,.956f)+new Vector3(8,7,4),
                shade*slab*(.4f+.51f*sun));
            shelf=Mix(shelf,Mix(shelf*.84f,turf,.38f),S(5,-1.5f,dist)*(.53f+.41f*earthy));
            upper=Mix(turf,shelf,topRock);
            var sod=Mix(turf,shelf,S(-.44f,.98f,rim));
            sod=Mix(sod,roots,cut*(.67f+loose));
            sod*=1-shade*lipShadow*(.228f+.083f*earthy-.059f*chip);
            upper=Mix(upper,sod,turfDensity);
        }

        if(high<1)
        {
            float footing=ledge+1.4f*wash+.56f*chip+.31f*grit+.54f*mineral;
            float skirt=S(-23.7f,-1,footing+5*drift+6*wash+1.54f*silt);
            float seam=S(-6,-.35f,footing)*S(4,-.1f,footing);
            float lee=S(-20,1,footing)*S(13,0,footing);
            var damp=Mix(new(78,68,54),new(136,113,84),.58f+.39f*drift+.31f*silt+.15f*grit)*rough;
            var chips=Mix(damp,rock*(.90f+.12f*grit+.13f*chip),S(.32f,.76f,earthy+loose+.10f*mineral));
            var bed=Mix(soil,damp,skirt*(.19f+.48f*earthy+.16f*silt));
            float scatter=S(.42f,.94f,earthy+1.14f*loose+.22f*mineral-.24f*wash);
            bed=Mix(bed,chips,scatter*skirt*(.72f+.22f*chip));
            float contact=Sat(.204f*seam+.109f*lee+.134f*shadow+.128f*basin+.176f*shape.Z);
            bed=bed*Max(.445f,1-shade*contact)+new Vector3(6,11,18)*(contact*shade);
            float rubble=S(-1.45f,2.4f,footing+.96f*mineral-.72f*fault);
            var foot=rock*(1-shade*lee*(.137f+.078f*fault-.055f*chip));
            foot=Mix(foot,damp*.67f,lee*(.33f+.16f*chip+.18f*wash)*S(6,0,footing));
            lower=Mix(bed,foot,rubble);
        }
        var result=high>=1?upper:high<=0?lower:Mix(lower,upper,high);
        if(path)result=Mix(soil*(1+roll),result,.18f);
        float blend=spread*amount*.945f;
        return Mix(original,result,blend);
    }
}
#endif
