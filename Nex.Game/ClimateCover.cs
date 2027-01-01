#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.App;

internal sealed partial class TemperateHd
{
    public sealed partial class Chunk
    {
        internal int GroundCover;
        enum Sprig { Meadow, Straw, Rush, Scrub, Litter, Needles, Awn, Herb, Frost, Flint, Scree }
        readonly record struct Ink(int X,int Y,Vector3 Colour,float Alpha);

        // Small, static material motifs. Build the fine coverage once, then area-
        // average it for the two smaller ground cache levels. Premultiplied colour.
        static class Tufts
        {
            const int Width=56,Height=48;
            internal const int Styles=32;
            const int Types=(int)Sprig.Scree+1;
            static readonly Ink[][] ink=Prepare();

            public static Ink[] Read(Sprig species,int style,int scale) =>
                ink[((int)species*Styles+style)*3+(scale==4?0:scale==2?1:2)];

            // Construct small groups of stones at 4x. All three cache levels
            // use the very same silhouettes, contacts, chips and snow pockets.
            static void Stones(Vector4[] plane,Sprig type,int id)
            {
                uint seq=0;
                float Next()=>(DressingSeed(id,(int)seq++,2861)&65535)/65535f;
                bool cold=type==Sprig.Frost, warm=type==Sprig.Flint;
                float size=Next();
                // A stratum per variant avoids losing the largest exposed stones
                // when there are few candidates on the open snowpack.
                float rank=((id*19)%Styles+size)/Styles;
                float radius=cold ? 3.6f+12.6f*rank*MathF.Sqrt(rank)
                                  : 2.94f+(warm?10.9f:10.1f)*size*size;
                float colour=Next();
                float burial=Next();
                var shadow=cold ? new Vector3(50,64,83) : warm ? new(62,44,31) : new(30,32,19);
                void Paint(int k,Vector3 rgb,float alpha)
                {
                    if(alpha>.003f)plane[k]=plane[k]*(1-alpha)+new Vector4(rgb,1)*alpha;
                }
                void Stone(float u,float v,float r,float hue)
                {
                    float scale=.42f+.32f*Next(), tilt=(Next()-.5f)*.54f;
                    float h=r*(.38f+.40f*Next())*(cold ? 1-.51f*burial:1);
                    float dx=.26f*(Next()-.5f), dy=.22f*(Next()-.5f);
                    float face=.10f+.17f*Next();
                    float edge=.61f+.17f*Next();
                    float cut=Next()-.5f;
                    float rock=.73f+.46f*Next();
                    float cover=-.13f+.52f*Next()+.14f*burial;
                    var stone=cold?Mix(new(71,80,95),new(112,110,104),hue):
                        warm?Mix(new(96,81,73),new(203,172,129),hue):
                        Mix(new(82,79,73),new(136,119,96),hue);
                    stone*=rock;
                    float inv=1/r;
                    int x0=Math.Max(0,(int)(u-1.52f*r-1)),x1=Math.Min(Width-1,(int)(u+1.7f*r+2));
                    int y0=Math.Max(0,(int)(v-1.42f*r-h-1)),y1=Math.Min(Height-1,(int)(v+1.29f*r+1));
                    for(int y=y0;y<=y1;y++)
                    for(int x=x0;x<=x1;x++)
                    {
                        int k=y*Width+x;
                        float px=(x-u)*inv, py=(y-v)*inv;
                        float ry=(py-tilt*px)/scale;
                        float groove=px*px+ry*ry;
                        float off=px-.39f, down=(py-.125f)/scale;
                        float cast=off*off+.90f*down*down;
                        float grit=(DressingSeed(x,y,751+id)&255)/255f-.5f;
                        if(cold && groove<2.1f)
                        {
                            // The low side is a lip of powder, the top edge is a recess.
                            float edgeSnow=Smooth(2.08f,.91f,groove+.16f*grit);
                            float lee=Smooth(-.63f,.83f,ry-.42f*px+.2f*grit);
                            var powderBank=Mix(new(108,126,151),new(207,220,232),lee);
                            Paint(k,powderBank,edgeSnow*(.42f+.36f*lee));
                        }
                        float ao=Smooth(1.85f,.24f,groove);
                        float shade=Smooth(1.5f,.34f,cast+.14f*grit);
                        Paint(k,shadow,(.33f*ao+.30f*shade)*(cold?.87f:1));
                        float ax=px+dx,ay=ry+.53f*h*inv/scale+dy;
                        // Six independent faces and a chipped outline, so the stones
                        // are not circular dots. The contact cuts into the lower edge.
                        float side=MathF.Max(MathF.Abs(ax+(.19f+.24f*cut)*ay),MathF.Abs(ay-(.16f+.32f*dx)*ax)*.89f);
                        float corners=MathF.Max(MathF.Abs(.74f*ax+.72f*ay),MathF.Abs(.65f*ax-.81f*ay));
                        float q=MathF.Max(side,corners)+(cut*.19f+.12f*grit)*ay+.065f*grit;
                        float inside=Smooth(1.0f+inv*.52f,.87f-inv*.42f,q);
                        if(inside<=.002f)continue;
                        float z=.72f-.28f*ay-.19f*ax;
                        float lit=Smooth(face,-.11f,.61f*ax+.77f*ay+cut*.42f+.14f*grit);
                        float sideLit=Smooth(-.04f,-.58f,ax+.31f*ay+.21f*cut);
                        float reflection=Smooth(.68f,.94f,q)*lit;
                        float cleft=Smooth(-.31f,-.09f,ax*.61f-ay*.48f+cut+.18f*grit);
                        var faceRgb=stone*(.25f+.67f*z+.21f*lit+.095f*sideLit+.18f*grit+.086f*cleft);
                        faceRgb+=new Vector3(20,19,17)*reflection;
                        if(cold)
                        {
                            float snow=Smooth(cover+.065f,cover-.10f,.47f*q+.42f*ay+.16f*ax+.25f*grit+.12f*cleft);
                            float powder=Smooth(.74f-.57f*burial,1.0f-.50f*burial,ry+.23f*grit-.13f*ax);
                            var crust=new Vector3(161,176,193)+new Vector3(23*lit+10*grit+5*sideLit);
                            faceRgb=Mix(faceRgb,crust,snow*.95f);
                            faceRgb=Mix(faceRgb,crust+new Vector3(4*lit),powder);
                        }
                        else if(warm)
                        {
                            float buried=Smooth(edge-.31f,edge+.13f,ry+.13f*grit);
                            faceRgb=Mix(faceRgb,new Vector3(163,128,88)+new Vector3(16*grit),buried*.57f);
                        }
                        Paint(k,faceRgb,inside);
                    }
                }
                // Small fragments settle close to a parent, with occasional
                // detached grains. Put the parent in front of the rear chips.
                float cy=(cold ? 29:31)+Next()*2;
                int n=(int)(Next()*(warm?10:6))+1;
                for(int i=0;i<=n;i++)
                {
                    if(i==n/2) { Stone(27,cy,radius,colour); continue; }
                    float a=Next()*6.283185f;
                    float r=1.21f+Next()*(1.13f+.25f*radius);
                    float dist=radius+2.5f+Next()*MathF.Max(2,20-radius);
                    if(cold && i==0 && radius>10)
                    {
                        r=radius*.46f;
                        dist=.91f*radius;
                        a=3.6f+.94f*Next();
                    }
                    float px=27+MathF.Cos(a)*dist,py=cy+MathF.Sin(a)*dist*.47f;
                    float allowance=1.72f*r;
                    Stone(Math.Clamp(px,allowance,Width-1-allowance),Math.Min(py,Height-1-allowance),
                        r,.55f*colour+.45f*Next());
                }
            }

            static void Foliage(Vector4[] plane,Sprig species,int id)
            {
                uint sequence=0;
                float Next()=>(DressingSeed(id,(int)sequence++,715)&65535)/65535f;
                var (shadow,tip)=species switch
                {
                    Sprig.Meadow=>(new Vector3(22,32,14),new Vector3(137,145,65)),
                    Sprig.Herb=>(new Vector3(28,36,15),new Vector3(116,137,59)),
                    Sprig.Awn=>(new Vector3(43,46,18),new Vector3(180,166,84)),
                    Sprig.Straw=>(new Vector3(53,43,21),new Vector3(183,148,79)),
                    Sprig.Rush=>(new Vector3(30,40,18),new Vector3(136,136,70)),
                    Sprig.Scrub=>(new Vector3(71,51,28),new Vector3(166,133,71)),
                    Sprig.Litter=>(new Vector3(56,45,23),new Vector3(139,102,48)),
                    _=>(new Vector3(67,73,66),new Vector3(126,116,90))
                };
                bool flat=species is Sprig.Litter or Sprig.Needles;
                bool reed=species==Sprig.Rush, head=species==Sprig.Awn, herb=species==Sprig.Herb;
                float size=.60f+.42f*Next();
                void Mark(float u,float v,Vector3 rgb,float alpha,float rx,float ry)
                {
                    for(int y=Math.Max(1,(int)(v-ry));y<=Math.Min(Height-2,(int)(v+ry));y++)
                    for(int x=Math.Max(1,(int)(u-rx));x<=Math.Min(Width-2,(int)(u+rx));x++)
                    {
                        float a=(x-u)/rx,b=(y-v)/ry;
                        float t=Clamp((1-a*a-b*b)*1.9f)*alpha;
                        if(t<=.003f)continue;
                        int k=y*Width+x;
                        plane[k]=plane[k]*(1-t)+new Vector4(rgb,1)*t;
                    }
                }
                var umber=new Vector3(26,24,19);
                if(!flat)
                {
                    Mark(31,36,umber,.32f,19*size,6*size);
                    Mark(28,36,umber,.54f,13*size,4*size);
                }
                int count=flat?3+(int)(Next()*6):reed?27:herb?12+(int)(Next()*7):species==Sprig.Scrub?16:23;
                float breeze=6*(Next()-.24f);
                for(int stalk=0;stalk<count;stalk++)
                {
                    float dx=(Next()-.5f)*(flat?43:18);
                    float x=27+dx*size,y=35+(Next()-.5f)*(flat?20:8)-(flat?3:0);
                    bool spike=head && Next()<.19f;
                    float height=(reed?31:flat?6:spike?32:herb?26:22)*size*(.40f+.60f*Next());
                    float reach=flat?(Next()-.5f)*13:.59f*dx+(Next()-.5f)*14+breeze;
                    float light=.69f+.49f*Next();
                    if(flat)
                    {
                        float mix=Next();
                        float ty=(Next()-.5f)*8;
                        float width=species==Sprig.Needles?.75f:1.58f;
                        for(int i=0;i<6;i++)
                        {
                            float t=i*.2f;
                            Mark(x+t*reach+.3f,y+ty*t+.72f,umber,.16f,width+.27f,1.07f);
                            Mark(x+t*reach,y+ty*t,Mix(shadow,tip,.45f*t+.56f*mix)*light,.75f,width,.95f);
                        }
                        continue;
                    }
                    int steps=(int)(height+Math.Abs(reach))+1;
                    float droop=spike?.05f:herb?.12f:.12f+.37f*Next();
                    if(herb) reach*=.88f;
                    if(spike)reach*=.49f;
                    for(int i=0;i<=steps;i++)
                    {
                        float t=(float)i/steps;
                        float a=x+t*(reach*(.4f+.6f*t)+breeze);
                        float b=y-t*height*(1-droop*t*t);
                        float rad=(1.8f-.92f*t)*(.83f+.31f*Next());
                        var rgb=Mix(shadow,tip,t*(1.04f-.18f*dx/10))*light;
                        if(herb && t>.38f && i%6==1)
                        {
                            float side=(i%12==1 ? -1 : 1)*(.71f+.67f*Next());
                            float lift=.85f+.7f*Next();
                            for(int r=0;r<6;r++)
                            {
                                float spread=.77f+1.03f*(1-MathF.Abs(r-2.3f)*.4f);
                                Mark(a+r*side,b-r*lift*.55f,rgb*(.79f+.082f*r),.88f,spread*1.33f,spread);
                            }
                        }
                        if(spike && t>.76f)
                        {
                            rgb=Mix(rgb,new Vector3(193,168,99),.67f);
                            rad+=.74f;
                        }
                        Mark(a,b,rgb,.86f,rad,rad*1.21f);
                        if(species==Sprig.Scrub && t>.56f && Next()>.76f)
                            Mark(a+1,b-1,rgb*1.07f,.76f,2.4f,1.34f);
                    }
                }
            }

            static Ink[][] Prepare()
            {
                var table=new Ink[Types*Styles*3][];
                var plane=new Vector4[Width*Height];
                for(int id=0;id<Types*Styles;id++)
                {
                    Array.Clear(plane);
                    var species=(Sprig)(id/Styles);
                    if(species>=Sprig.Frost)Stones(plane,species,id);
                    else Foliage(plane,species,id);
                    for(int tier=0;tier<3;tier++)
                    {
                        int shrink=1<<tier;
                        var pixels=new System.Collections.Generic.List<Ink>(350);
                        for(int y=0;y<Height;y+=shrink)
                        for(int x=0;x<Width;x+=shrink)
                        {
                            Vector4 sum=default;
                            for(int j=0;j<shrink;j++)
                            for(int i=0;i<shrink;i++)sum+=plane[(y+j)*Width+x+i];
                            sum/=shrink*shrink;
                            if(sum.W>.016f)pixels.Add(new Ink((x-28)/shrink,(y-36)/shrink,
                                new(sum.X,sum.Y,sum.Z),sum.W));
                        }
                        table[id*3+tier]=pixels.ToArray();
                    }
                }
                return table;
            }
        }

        // The candidate lattice and its sequence are fixed to the projected map.
        // Include the neighbouring sites that can overhang this cache block. Use
        // raw data at those sites; only read filtered masks at the final pixel.
        void FieldMargins(byte[] pixels,int width,int height,Transition? join)
        {
            int x0=left+Pad,y0=top+Pad;
            int startX=(int)MathF.Floor((x0-8)/7f),endX=(int)MathF.Floor((x0+width/factor+8)/7f);
            int startY=(int)MathF.Floor((y0-4)/4f),endY=(int)MathF.Floor((y0+height/factor+10)/4f);
            for(int j=startY;j<=endY;j++)
            for(int i=startX;i<=endX;i++)
            {
                uint seed=DressingSeed(i,j,881);
                if((seed&65535)*100u>=65536u*GroundCover)continue;
                int x=7*i+(int)((seed>>16)%7),y=4*j+(int)(seed>>30);
                int px=(x-x0)*factor,py=(y-y0)*factor;
                if(px<=-7*factor || px>=width+7*factor || py<=-3*factor || py>=height+9*factor)continue;
                int k=(y-top)*w+x-left;
                var d=detail[k];
                if(d.W<=0 || d.Z>-.095f || rock[k]!=0 || (features!=null && features[k]!=Feature.None))continue;
                var z=variation[k];
                float chance=(DressingSeed(i,j,421)&65535)/65535f;
                float pick=(DressingSeed(i,j,614)&65535)/65535f;
                float clump=Smooth(-.31f,.49f,.49f*z.X-.34f*z.Y+.57f*z.Z);
                float bank=Smooth(-1.13f,-.47f,d.Z)*Smooth(-.10f,-.32f,d.Z);
                int baseY=y+src.HeightBuffer[k];
                float forest=source.desert?0:Smooth(.04f,.61f,Geography!.Sample(x+.5f,baseY+.5f).X);
                float fresh=!source.snow && bank>0?Geography!.BankAt(x+.5f,baseY+.5f):0;
                float group=WindNoise(x*.020f+.53f*z.Z,y*.041f-.28f*z.X,7457);
                float band=WindNoise(x*.051f+.25f*z.Z,y*.102f+.31f*z.Y,1489);
                float stand=Smooth(-.33f,.45f,.71f*group+.43f*band+.17f*z.Y-.13f*z.Z);
                float alpha;
                Sprig species;
                if(source.snow)
                {
                    float exposed=Smooth(-.18f,.59f,.62f*band-.23f*z.X-.28f*z.Y+.35f*z.Z+.18f*group);
                    float cover=.009f+.133f*exposed*exposed+.035f*forest+.18f*bank;
                    if(chance<cover)
                    {
                        species=Sprig.Frost;
                        alpha=.54f+.30f*exposed+.09f*bank;
                    }
                    else if(chance<cover+.20f*forest*stand)
                    {
                        species=Sprig.Needles;
                        alpha=.41f;
                    }
                    else continue;
                }
                else if(source.desert)
                {
                    float shore=Smooth(-1.40f,-.52f,d.Z+.21f*z.Z+.38f*group+.14f*z.X)*
                        Smooth(-.12f,-.34f,d.Z)*fresh;
                    float wash=Smooth(.21f,.015f,MathF.Abs(.53f*z.Y-.34f*z.X+.095f*z.Z+.12f));
                    float scree=Smooth(-.31f,.57f,.56f*z.X-.27f*z.Y+.32f*z.Z+.55f*band+.31f*group);
                    float cover=.031f+.22f*scree*scree+.23f*wash*stand+.11f*bank;
                    if(chance<cover)
                    {
                        species=Sprig.Flint;
                        alpha=.59f+.22f*scree+.09f*bank;
                    }
                    else if(chance<cover+.005f+.023f*clump*clump+shore*stand*(.15f+.36f*clump))
                    {
                        species=shore>.16f && pick<.27f+.67f*clump ? Sprig.Rush :
                                pick>.31f ? Sprig.Scrub : Sprig.Straw;
                        alpha=shore>.16f?.60f+.31f*stand:.58f;
                    }
                    else continue;
                }
                else
                {
                    float stones=.006f+.041f*clump*(1-stand)+.09f*bank;
                    float dense=Smooth(-.22f,.56f,.53f*band+.26f*group+.37f*z.Z+.17f*z.X);
                    float cover=.054f+.27f*dense*dense+.42f*stand*clump+.12f*forest+bank*(.12f+.22f*fresh);
                    if(chance<stones)
                    {
                        species=Sprig.Scree;
                        alpha=.62f;
                    }
                    else if(chance<cover+stones)
                    {
                        alpha=.69f+.20f*dense+.08f*clump;
                        species=forest>.29f && pick<forest*.59f ? Sprig.Litter :
                            bank>.26f && pick<.17f+.63f*fresh ? Sprig.Rush :
                            pick<.051f+.13f*stand ? Sprig.Awn :
                            pick>.93f-.08f*dense ? Sprig.Herb :
                            pick<.24f+.22f*z.X+.17f*stand ? Sprig.Straw : Sprig.Meadow;
                        if(species==Sprig.Litter)alpha*=.59f+.26f*stand;
                    }
                    else continue;
                }
                // Retain each selected motif and its silhouette. Only soften
                // its contrast against the shared grass/snow colour.
                float soften=join!=null && d.Z<=-1.32f ?
                    .5f*(1-LocalCover(join,x+.5f))*MeadowExtent(x+.5f,2*(baseY+.5f)) : 0;
                bool stonesHere=species>=Sprig.Frost;
                uint style=DressingSeed(i,j,1277);
                // Break up the continuous row of tufts on the wet strand.
                // Keep small groups of shingle without changing the seed sequence.
                if(bank>0)
                {
                    float lake=source.snow ? Geography!.BankAt(x+.5f,baseY+.5f) : fresh;
                    float strand=Smooth(0,.23f,bank)*Smooth(.25f,0,lake);
                    if(Geography!.VolcanicSoil!=null)
                        strand*=MeadowExtent(x+.5f,2*(baseY+.5f));
                    float keep=stonesHere ? .12f+.37f*clump*clump : .02f+.06f*stand;
                    float rank=((style>>22)&1023)/1024f;
                    if(rank<strand*(1-keep))continue;
                    alpha*=1-strand*(stonesHere?.20f:.53f);
                }
                float light=.84f+.24f*((style>>13)&255)/255f+.07f*z.Y;
                if(stonesHere && source.snow)light=.95f+.071f*((style>>13)&255)/255f;
                float pixelFade=stonesHere?.25f:.19f;
                bool followTurf=!stonesHere && !source.snow && !source.desert && bank<.05f;
                foreach(var dot in Tufts.Read(species,(int)(style%Tufts.Styles),factor))
                {
                    int sx=px+dot.X,sy=py+dot.Y;
                    if((uint)sx>=(uint)width || (uint)sy>=(uint)height)continue;
                    int u=(sy/factor+Pad)*w+sx/factor+Pad;
                    if(rock[u]!=0 || detail[u].W==0 || detail[u].Z>-.045f ||
                        (features!=null && features[u]!=Feature.None))continue;
                    int p=4*(sy*width+sx);
                    float a=alpha;
                    if(borders[u].X>.028f)a*=1-Smooth(.028f,pixelFade,borders[u].X);
                    if(followTurf)a*=Smooth(-21,1,pixels[p+1]-pixels[p]);
                    if(a<=.01f)continue;
                    if(soften>0 && detail[u].Z<=-1.32f)a*=1-soften*MeadowSoil(weights[u]);
                    var old=new Vector3(pixels[p],pixels[p+1],pixels[p+2]);
                    var c=old*(1-a*dot.Alpha)+dot.Colour*(a*light);
                    pixels[p]=Byte(c.X);pixels[p+1]=Byte(c.Y);pixels[p+2]=Byte(c.Z);
                }
            }
        }
    }
}
#endif
