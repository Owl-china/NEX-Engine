#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.App;

internal sealed partial class TemperateHd
{
    public sealed partial class Chunk
    {
        bool hasWays,hasDirt;
        Vector4[]? ways,roadScratch;
        int stripeBase;
        sbyte[]? stripe;

        // The templates contain several separate brown dashes even on a single
        // bend. Form one graded road bed from them. The small-scale channel still
        // records the original pressure pattern. No history of unit movement.
        // Effective support 3+2+6 pixels plus one for interpolation fits Pad=12.
        void PrepareWays(int start,int end)
        {
            int count=(BandRows+2+2*4)*w;
            ways??=new Vector4[count];
            roadScratch??=new Vector4[count];
            stripeBase=start*w;
            for(int k=stripeBase;k<end*w;k++)
            {
                var b=borders[k];
                float dirt=Smooth(.068f,.46f,b.X/Math.Max(.24f,b.W));
                bool paved=features?[k]==Feature.Asphalt && src.ZBuffer[k]==depth[k] && src.Pixels[4*k+3]>0;
                if(!paved)
                {
                    ways[k-stripeBase]=new(dirt,0,0,b.X);
                    continue;
                }
                int p=4*k;
                float l=.29f*src.Pixels[p]+.59f*src.Pixels[p+1]+.12f*src.Pixels[p+2];
                float margin=Smooth(80,142,l);
                ways[k-stripeBase]=new(0,1,margin,0);
                if(factor>1 && k>=stripeBase+4*w && k<(end-4)*w)
                {
                    stripe??=new sbyte[count];
                    int u=k%w;
                    stripe[k-stripeBase]=u>3 && u<w-4 && k>=w && k<w*(h-1)?StripeDirection(k):(sbyte)0;
                }
            }
            FilterRows(ways,roadScratch,ways,6,4,end-start);
        }

        // Correlate the paint along both isometric axes. Sample the next
        // scanline at the same transverse offset, so thin double stripes and
        // their gaps survive the 2x or 4x cache. Forks use ordinary filtering.
        sbyte StripeDirection(int k)
        {
            int rise=0,fall=0;
            var raw=src.Pixels;
            for(int d=-2;d<=2;d++)
            {
                int p=k+d;
                if(features![p]!=Feature.Asphalt)continue;
                int g=raw[4*p+1];
                for(int j=-1;j<=1;j+=2)
                {
                    int a=p+j*(w+2),b=p+j*(w-2);
                    if(features[a]!=Feature.Asphalt || features[b]!=Feature.Asphalt)continue;
                    rise+=Math.Abs(raw[4*a+1]-g)+Math.Abs(raw[4*a]-raw[4*p]);
                    fall+=Math.Abs(raw[4*b+1]-g)+Math.Abs(raw[4*b]-raw[4*p]);
                }
            }
            float confidence=Math.Clamp(2.64f*(fall-rise)/(rise+fall+66f),-1,1);
            return (sbyte)MathF.Round(127*confidence);
        }

        Vector3 PaintAt(Vector3 orig,int k,int p,float dx,float dy)
        {
            if(factor==1 || stripe==null)return orig;
            Vector3 Read(int u)
            {
                if(features![u]!=Feature.Asphalt || depth[u]!=src.ZBuffer[u])return orig;
                int i=u*4;
                return new Vector3(src.Pixels[i],src.Pixels[i+1],src.Pixels[i+2]);
            }
            Vector3 Row(int row,float x)
            {
                int i=(int)MathF.Floor(x);
                return Vector3.Lerp(Read(row+i),Read(row+i+1),x-i);
            }
            float slope=stripe[k-stripeBase]*(2f/127);
            var a=Row(p,dx-dy*slope);
            var b=Row(p+w,dx+(1-dy)*slope);
            var colour=Vector3.Lerp(a,b,dy);
            if(MathF.Abs(slope)>1.65f && orig.X-orig.Z>16 && orig.Y>65)
            {
                float t=slope>0?2:-2;
                var prev=Row(p-w,dx-(dy+1)*t);
                var next=Row(p+2*w,dx+(2-dy)*t);
                // Do not bridge the break before the stop line at a junction.
                float stripeWeight=Smooth(13,45,Math.Min(prev.X-prev.Z,next.X-next.Z));
                colour=Vector3.Lerp(colour,(prev+next+a+b)*.25f,stripeWeight*.77f);
            }
            return colour;
        }

        Vector3 CountryRoad(Vector3 turf,Vector4 d,Vector4 r,Vector4 m,Vector4 z,Vector3 n,
            Vector4 site,int t,float x,float y)
        {
            float grit=.48f*n.X+.32f*n.Y+.20f*n.Z;
            float bed=.71f*m.X+.18f*Smooth(.075f,.51f,d.X)+.11f*Smooth(.08f,.41f,m.W);
            if(bed<.012f)return turf;
            // Keep both shoulders continuous on tight corners. Reeds and stone
            // intrude only at the edge, not across the whole width of a curve.
            float irregular=.144f*n.Y+.087f*z.Z+.108f*grit+.043f*z.X;
            float road=Smooth(.072f,.76f,bed+irregular*(1-bed));
            var line=Alignment(x,y);
            float trust=line.Y*Smooth(.012f,.15f,bed);
            float offset=line.X+.16f*z.Z+.065f*n.Y;
            float radius=(source.snow?3.43f:source.desert?3.87f:4.37f)+.32f*z.X+.32f*z.Z;
            float fit=Smooth(radius+1.66f,radius-1.41f,offset-irregular*3.51f);
            // Use the surveyed centre as a continuous bed. Reuse the TMP pressure
            // outside the two wheel lines to keep broken, irregular verges.
            float track=r.X/Math.Max(.01f,r.W);
            float stroke=.82f*d.X+.18f*track+.46f*irregular;
            float native=Smooth(.064f,.42f,stroke);
            road=float.Lerp(road,fit,trust);
            road+=.72f*Clamp(native-road)*(1-.29f*trust);
            float shoulder=4*road*(1-road);
            float compression=Smooth(.13f,.88f,.32f*track+.36f*d.X+.32f*m.W+.23f*(track-d.X));
            float seam=Smooth(.06f,.79f,m.X)*Smooth(.8f,.26f,d.X+.12f*grit);
            float rain=Clamp(.23f*site.Y-.36f*z.Y-.24f*z.X+.17f*n.Y+.18f);
            float chip=Smooth(.01f,.45f,z.Z*.41f+.22f*z.X+.47f*n.Y+.15f*grit);
            var loam=Tex(4,t);
            var loose=Tex(5,t);
            float grain=(DressingSeed((int)MathF.Floor(2*x),(int)MathF.Floor(y),510)&255)/255f-.5f;
            float baseLight=9*grit+5*n.X+3*z.Z+2*z.X+grain*11;
            float wear=Clamp((.73f+.26f*z.X+.31f*n.X)*compression*road);
            float rut=Smooth(1.23f,.24f,MathF.Abs(offset-radius*.52f+.22f*n.Y+.19f*z.X))*road;
            float ridge=Smooth(1.16f,.16f,offset);
            wear=float.Lerp(wear,rut,trust*.72f);
            seam=float.Lerp(seam,ridge,trust);
            var center=Mix(loam,loose,.15f+.17f*chip);
            var rim=Mix(loam,loose,.21f+.39f*chip);
            if(source.snow)
            {
                // Compact blue-grey snow in the lane and interrupted powder on
                // its shoulders. Preserve a light rib where the pressure is low.
                center=Mix(center,new Vector3(146,158,172),.73f);
                center+=new Vector3(7,8,10)*(seam+.46f)-new Vector3(24,21,20)*wear;
                center+=new Vector3(baseLight*.76f);
                var bank=new Vector3(189,201,214)+new Vector3(10*site.W+baseLight*.84f);
                rim=Mix(rim,bank,.47f+.44f*chip);
            }
            else if(source.desert)
            {
                center=Mix(center,new Vector3(141,111,77),.32f);
                center+=new Vector3(baseLight+7+site.W*4-14*wear+5*seam);
                rim=Mix(rim,Tex(3,t),.32f+.49f*chip);
                center=Mix(center,rim,Clamp(.08f+.18f*seam+.23f*site.W));
            }
            else
            {
                center=Mix(center,new Vector3(121,95,69),.12f);
                float imprint=Clamp(.47f+(track-d.X)*1.93f);
                float pigment=(r.Y/Math.Max(.01f,r.W)-.54f)*31;
                float lip=Clamp(1-MathF.Abs(stroke-.23f)*7);
                float pressed=Smooth(.14f,.91f,imprint)*native*Clamp(.77f+.39f*z.X+.28f*n.X);
                float gritBank=lip*Clamp(.32f+.47f*z.Z+.61f*n.Y);
                float scoring=(.51f-imprint)*29+.87f*pigment+7*lip;
                center+=new Vector3(scoring+6*grit);
                var dampSoil=(pressed>0 || rain>.04f) ? Layer(6) : default;
                if(pressed>0)center=Mix(center,dampSoil,pressed*.24f);
                if(gritBank>0)center=Mix(center,Layer(5),gritBank*.39f);
                var earth=Tex(2,t);
                rim=Mix(rim,earth,.30f*native);
                center+=new Vector3(baseLight+6+9*seam-18*wear);
                if(rain>.04f)
                    center=Mix(center,dampSoil*.82f,rain*(.14f+.41f*wear));
                rim=Mix(rim,earth*.95f,.37f+.22f*rain);
                float hay=Smooth(.08f,.48f,.46f*z.Z+.41f*n.X+.1f*grit);
                rim=Mix(rim,turf,hay*.37f);
                // Intermittent living tufts only on the raised centre of an
                // under-used path. They never alter the driveable cells.
                float spine=seam*chip*Smooth(-.08f,.45f,-.39f*z.Y+.49f*z.X+.27f*n.Y);
                center=Mix(center,turf,spine*.42f);
            }
            var finish=Mix(center,rim,shoulder*.68f);
            var scree=Clamp(shoulder+.37f*Smooth(1.64f,.36f,MathF.Abs(offset-radius*.83f))*trust);
            if(scree*chip>.035f)finish=ShingleStones(finish,x,y,scree*chip*(source.snow?.18f:.76f),grit,0);
            if(!source.desert && !source.snow && shoulder>.05f)
            {
                float straw=Smooth(.19f,.66f,.54f*n.X-.26f*n.Y+.31f*z.Z+.29f*grain);
                finish=Mix(finish,new Vector3(137,109,62)+new Vector3(18*grit),straw*shoulder*.79f);
            }
            return Mix(turf,finish,road);
        }

        Vector3 MetalledRoad(Vector3 orig,Vector4 mask,Vector4 z,Vector3 n,float x,float y)
        {
            float l=Vector3.Dot(orig,new(.29f,.59f,.12f));
            float grit=.48f*n.X+.31f*n.Y+.21f*n.Z;
            float edge=Smooth(.98f,.61f,mask.Y)+.63f*Smooth(.04f,.34f,mask.Z);
            edge=Clamp(edge);
            float curb=Smooth(78,144,l)*Smooth(.04f,.27f,mask.Z)*Smooth(.995f,.73f,mask.Y);
            float yellow=Smooth(21,53,orig.X-orig.Z)*Smooth(68,118,l);
            float white=Smooth(117,183,l);
            float paint=Clamp(Math.Max(white,yellow)*(1-.64f*curb));
            float chip=(DressingSeed((int)MathF.Floor(2*x),(int)MathF.Floor(y*2),702)&255)/255f-.5f;
            float aggregate=chip*11+grit*9+2.2f*z.X+3.5f*z.Y;
            float heat=Smooth(.027f,.002f,MathF.Abs(z.Z+.39f*z.X+.037f*n.Y))*
                Smooth(-.17f,.36f,.46f*z.X+.34f*z.Y+.39f*grit);
            // Low-frequency asphalt, baked aggregate, directional accumulation.
            float tone=52+.53f*(l-56)+aggregate-13*heat;
            var pave=new Vector3(tone-2,tone,tone+2);
            pave=Mix(pave,orig,.21f+.50f*curb);
            float veil=Smooth(-.19f,.52f,.41f*z.Z+.42f*z.X-.27f*z.Y+.19f*grit+.21f*chip);
            float fade=Smooth(.04f,.94f,edge*(.57f+.66f*veil)+.12f*n.Y);
            var powder=source.desert ? new Vector3(173,139,101) :
                source.snow ? new Vector3(181,194,207) : new Vector3(105,94,72);
            float amount=source.snow?.73f:source.desert?.55f:.31f;
            pave=Mix(pave,powder+new Vector3(aggregate),fade*amount);
            return Mix(pave,orig,paint*(.89f+.085f*grit));
        }
    }
}
#endif
