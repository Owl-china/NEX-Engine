#if NEX_BETA
using System;
using System.Numerics;
using System.Threading.Tasks;
using static Nex.App.TemperateHd.Chunk;
using static System.MathF;
using V=System.Numerics.Vector2;

namespace Nex.App;

// The y axis is already compressed by the 2:1 map projection. A point at
// elevation z appears at (x,y-z). The basin and the blocking grid share Bed.
internal sealed partial class CalderaLandscape
{
    enum Rock:byte { None,Ash,Talus,Rim,Basalt,Column,Glass,Crystal,Water,Sheet,Pool }
    readonly record struct Bed(float Z,float Fade,Rock Kind,float Heat=0);
    readonly record struct Hit(float Z,Rock Kind,byte Tone,byte Light,byte Opacity);
    internal static readonly V Cone=new(-425,98);
    internal static readonly V Bridge=new(-132,262);
    internal static readonly V[] GlassSites=[new(-306,372),new(426,271),new(-172,111)];
    internal static readonly V[] YellowSites=[new(-504,239),new(315,303),new(543,186)];
    internal static readonly V[] Impact=[new(Chute(67),-9),new(Chute(103),63),new(Chute(144),144)];

    static float Ellipse(float x,float y,float cx,float cy,float rx,float ry)
        => (Sqrt(Sq((x-cx)/rx)+Sq(2*(y-cy)/ry))-1)*Min(rx,ry);
    static float Union(float a,float b,float k=26)
    {
        float h=Max(k-Abs(a-b),0);
        return Min(a,b)-h*h/(4*k);
    }

    // Interlocking chambers with a pinched channel underneath the arch.
    static float Lake(float x,float y)
    {
        float d=Ellipse(x,y,112,230,214,128);
        d=Union(d,Ellipse(x,y,307,203,174,100));
        // Keep the bottom spillway connected to the main current. A dry
        // terrace in front of this channel would hide the foot of the falls.
        d=Union(d,Ellipse(x,y,241,162,59,84));
        d=Union(d,Ellipse(x,y,462,145,121,109));
        d=Union(d,Ellipse(x,y,523,96,88,70));
        d=Union(d,Ellipse(x,y,-80,186,152,93));
        d=Union(d,Ellipse(x,y,-182,171,82,99));
        d=Union(d,Ellipse(x,y,-129,251,77,127));
        d=Union(d,Ellipse(x,y,-237,320,172,77));
        d=Union(d,Ellipse(x,y,-362,282,102,76));
        return d;
    }
    static float ConeRadius(float x,float y)=>Ellipse(x,y,Cone.X,Cone.Y,233,198);
    static float Chute(float y)
    {
        float f=Sat((y-36)/108);
        return 149-.11f*Max(0,36-y)+82*f+8*Sin(8*f)-5*Sin(17*f);
    }

    Bed SampleBed(float x,float y)
    {
        float rock=Noise3(x*.042f,y*.071f,seed+19);
        float shard=Noise3(x*.117f,y*.212f,seed+92);
        float mass=Noise3(x*.014f,y*.028f,seed+17);
        float warp=mass*13+7*rock+2.3f*shard;
        float d=Lake(x,y)+warp;
        float fade=Ease((129-d+14*rock+6*shard)/86);
        // A mound of dark fines and fragments seats each mineral outcrop.
        float seam=0;
        if(Settings.Obsidian)
            foreach(var v in GlassSites)seam=Max(seam,Sat(1-(Sq(x-v.X)+Sq(2*(y-v.Y)))/11664));
        if(Settings.Sulphur)
            foreach(var v in YellowSites)seam=Max(seam,Sat(1-(Sq(x-v.X)+Sq(2*(y-v.Y)))/8464));
        seam=Ease(seam+seam*(.27f*rock+.15f*shard));
        fade=Max(fade,seam);
        float z=Max(0,Min(9+.79f*d,16+7*mass+3*rock+1.7f*shard+11*Ease((29-d)*.08f)))*fade;
        if(d>4)z=Max(z,(8+6*rock+4*shard+7*mass)*seam);
        float heat=Ease(1+d/48);
        Rock kind=z<=0 && d<0?Rock.Water:d<22?Rock.Talus:Rock.Ash;
        if(Settings.Caldera && x< -106 && y<270)
        {
            float range=ConeRadius(x,y)+warp*.74f;
            float skirt=Ease((69-range)/112);
            float mantle=Ease((103-range+14*rock+9*shard)/119);
            if(mantle>fade)
            {
                fade=mantle;
                z=Max(z,(7+6*mass+4*rock+3*shard)*mantle);
                if(kind!=Rock.Water)kind=Rock.Ash;
            }
            if(skirt>0)
            {
                float theta=Atan2((y-Cone.Y)*2,x-Cone.X);
                float ribs=.54f*Sin(19*theta+.032f*range+rock*.84f)+.23f*Sin(36*theta-mass)
                    +.18f*Cos(59*theta+.16f*shard);
                float ragged=range+ribs*6;
                float crest=Ease((89-ragged)/159)*Ease((ragged+132)/56);
                float back=Sat((Cone.Y+26-y)/93);
                float rim=68+44*back+13*mass+12*rock+6*shard+16*ribs-14*Sat((y-126)/32);
                float rise=Max(0,(39+rim)*crest+8*skirt);
                const float magma=77;
                if(ragged< -74 && rise<=magma)
                {
                    float core=Ellipse(x,y,Cone.X+12,Cone.Y+8,36,31)+warp*.52f;
                    if(core<0)return new(magma+(-core)*.53f,1,Rock.Rim,.8f);
                    return new(magma,1,Rock.Pool,Sat((ragged+158)/65));
                }
                if(rise>z)
                {
                    z=rise;
                    kind=Rock.Rim;
                    fade=Max(fade,skirt);
                }
            }
        }
        // Three stepped flow lips. The vertical faces are projected with the
        // surrounding basalt, leaving room for slower pools between the drops.
        if(Settings.Cascades && y>13 && y<175 && x>30 && x<340)
        {
            float a=Ease((y-60)/7),b=Ease((y-95)/8),c=Ease((y-135)/9);
            float elevation=111-35*a-36*b-40*c;
            float width=(8+18*Sat((y-36)/108)+5*Sq(Sin(y*.088f))+2.4f*rock+2.1f*shard)
                *(.50f+.50f*Ease((y-17)/25));
            float dx=Abs(x-Chute(y)-3.2f*rock-1.4f*shard);
            float span=dx-width;
            float terrace=Ease((84-span+warp*.49f)/73)*Ease((y-13)/14)*Ease((175-y)/34);
            // Carve the stilling pool through the supporting terrace too.
            // Otherwise a low, hot sill crosses the stream at ebb tide.
            float notch=Ease((y-114)/25)*Ease((14-span)/15);
            terrace*=1-notch;
            float rim=(elevation+12+9*rock+6*shard+9*mass)*terrace;
            float spill=4.7f+1.6f*Sin(.17f*y)+1.1f*shard;
            if(y>15+rock*1.35f && y<146 && (span<0 || (Abs(span-spill)<1.72f+.85f*shard && y>52 && y<129 && rock>-.45f)))
            {
                float sheet=Max(Ease((10-Abs(y-63))/6),Max(Ease((10-Abs(y-99))/6),Ease((11-Abs(y-140))/8)));
                return new(elevation,1,Rock.Sheet,.28f+.72f*sheet);
            }
            if(rim>z && terrace>.04f)
            {
                z=rim;
                fade=Max(fade,terrace);
                kind=Rock.Talus;
            }
        }
        // The last few pixels merge into the underlying mixed-biome ground.
        float border=Min(Min(x-Left,Left+Width-x),Min(y+68,Top+Height-y));
        fade*=Ease(border/35);
        return new(z,fade,kind,heat);
    }

    internal bool MoltenAt(float x,float y)=>Liquid(SampleBed(x,y).Kind);

    internal bool Blocks(float x,float y)
    {
        if(x<Left || x>Left+Width || y< -68 || y>Top+Height)return false;
        if(Lake(x,y)<35 || Settings.Caldera && ConeRadius(x,y)<46)return true;
        if(Settings.Cascades && y is >30 and <154 && Abs(x-Chute(y))<69)return true;
        if(Settings.Columns && Ellipse(x,y,402,85,217,117)<0)return true;
        if(Settings.Shelf && Ellipse(x,y,9,129,129,78)<0)return true;
        if(Settings.Arch && Ellipse(x,y,Bridge.X,Bridge.Y,181,88)<0)return true;
        if(Settings.Obsidian)foreach(var v in GlassSites)if(Ellipse(x,y,v.X,v.Y,58,55)<0)return true;
        if(Settings.Sulphur)foreach(var v in YellowSites)if(Ellipse(x,y,v.X,v.Y,45,43)<0)return true;
        return false;
    }

    internal bool InApron(float x,float y)
    {
        if(!Settings.Enabled || Settings.Verge==0)return false;
        float verge=Settings.Verge;
        // Keep tall silhouettes clear even where the dry apron remains
        // traversable by a player-controlled vehicle.
        return x>Left-verge && x<Left+Width+verge && y>Top && y<Top+Height &&
            (Settings.Caldera && ConeRadius(x,y)<54+verge || Lake(x,y)<64+verge ||
             Settings.Columns && Ellipse(x,y,402,64,211,172)<verge || Blocks(x,y));
    }

    // Orthographic scan of each profile. A back-facing segment is hidden by
    // the next visible slope. Short vertical sections retain full coverage.
    void Ground(Hit[] surface,int f)
    {
        int w=Width*f,h=Height*f;
        Parallel.For(0,w,new ParallelOptions{MaxDegreeOfParallelism=6},i=>
        {
            float x=Left+(i+.5f)/f;
            Bed old=default;
            float previous=-68;
            for(float row=-68;row<Top+Height;)
            {
                // Refine only the steep lips where one step of depth spans
                // many vertical pixels on screen.
                row+=Settings.Cascades && x is >75 and <292 && row is >=14 and <151 ? .125f:1;
                var bed=SampleBed(x,row);
                float bottom=row-bed.Z;
                int end=Math.Min(h,(int)Ceiling((bottom-Top)*f-.5f));
                int start=Math.Max(0,(int)Ceiling((previous-Top)*f-.5f));
                for(int j=start;j<end;j++)
                {
                    float t=Sat((Top+(j+.5f)/f-previous)/(bottom-previous));
                    float elevation=float.Lerp(old.Z,bed.Z,t);
                    var material=t<.5f?old:bed;
                    surface[j*w+i]=new(elevation,material.Kind,Byte(material.Heat*255),0,Byte(255*float.Lerp(old.Fade,bed.Fade,t)));
                }
                old=bed;
                previous=bottom;
            }
        });
    }
}
#endif
