#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;
using static System.Math;

namespace Nex.App;

internal sealed partial class TemperateHd
{
    public sealed partial class Chunk
    {
        static bool RearTemplate(CliffRamp ramp,CliffKit? art) =>
            ramp.Open && ramp.ScreenY==0 && art?.Climate=="tem" &&
            (art.Relief>0 || art.Shade>0 || art.Margins>0 || art.Debris>0);

        // Rear-facing TMPs store their return wall across the edge of several
        // subtiles. Reconstruct the two shoulders from visible rock BEFORE shading.
        // This leaves the passage and the map's Z and collision buffers untouched.
        internal void JoinRampEnds(CliffRamp r)
        {
            if(!hasCliffs || cliffTags is not {} tags || !RearTemplate(r,Cliffs))return;
            const int length=TerrainHeight.SlopesPerCliff, span=30*length;
            var (originX,originY)=RampSurface.Origin(r);
            int ox=originX-left,oy=originY-top;
            // A local frame for each end, increasing from the ramp towards the cliff.
            for(int side=-1;side<=1;side+=2)
            {
                int dx=side*r.ScreenX;
                int bx=ox+(side<0?r.ScreenX*span:r.ScreenAcross*30*r.Lanes);
                int by=oy+(side<0?0:15*r.Lanes);
                const int L=-18,R=span+46,B=15*TerrainHeight.CliffRise+30;
                // Include the full half-passage and the support kernel. Stopping
                // short of the next row left a two-pixel rock stripe on the apron.
                int inner=-10-(15*r.Lanes+1)/2;
                int l=Max(L,dx<0?bx-w+1:-bx),rr=Min(R,dx<0?bx: w-1-bx);
                int t=Max(inner,side<0?by-h+1:-by),b=Min(B,side<0?by:h-1-by);
                if(l+26>=rr || t+20>=b)continue;
                int pitch=rr-l+2;
                var counts=System.Buffers.ArrayPool<int>.Shared.Rent(pitch*(b-t+2));
                try
                {
                    // Low bits count stone, high bits count only slope-template stone.
                    // A query spans at most 667 samples. No generated rock feeds
                    // the neighbourhood test in the next row or the next chunk.
                    Array.Clear(counts,0,pitch);
                    for(int v=t;v<=b;v++)
                    {
                        int row=(v-t+1)*pitch,acc=0;
                        counts[row]=0;
                        for(int u=l;u<=rr;u++)
                        {
                            int k=(by+side*v)*w+bx+dx*u;
                            var tag=tags[k];
                            if((tag&CliffTag.Material)==CliffTag.Rock && (Face(k) || SoilAt(k)))
                                acc+=(tag&CliffTag.Ramp)!=0 ? 65537:1;
                            counts[row+u-l+1]=counts[row-pitch+u-l+1]+acc;
                        }
                    }
                    int Count(int x,int y,int rx,int ry)
                    {
                        int a=(y-ry-t)*pitch+x-rx-l,c=a+(2*ry+1)*pitch;
                        return counts[c+2*rx+1]-counts[c]-counts[a+2*rx+1]+counts[a];
                    }
                    for(int v=t+10;v<=b-10;v++)
                    for(int u=l+13;u<=rr-13;u++)
                    {
                        int support=Count(u,v,13,10);
                        // Follow the ledge away from the passage. A bounded neighbourhood
                        // keeps the result independent of a chunk's 56 px source border.
                        int axis=Max(0,v-9);
                        int column=v<30 && v>=-5 && t<=axis-14 && b>=axis+14
                            ? Count(u,axis,11,14)>>16 : 0;
                        if((support>>16)==0 && column<8)continue;
                        int i=bx+dx*u,j=by+side*v,k=j*w+i;
                        bool wall=Face(k);
                        var tag=tags[k];
                        if(wall ? (tag&CliffTag.Ramp)==0 : !SoilAt(k) || src.Pixels[4*k+3]==0)continue;
                        int local=Count(u,v,6,4);
                        bool native=(tag&(CliffTag.Ramp|CliffTag.Material))==(CliffTag.Rock|CliffTag.Ramp);
                        if(!native && column<8 && (local&65535)<6)continue;
                        float x=left+i+.5f,y=top+j+.5f;
                        float n=Noise3(.058f*x,.071f*y,423)+.49f*Noise3(.175f*x,.149f*y,931);
                        float taper=Smooth(2,span*.37f,u)*Smooth(span+28,span-2,u);
                        float fold=Noise3(x*.032f,y*.041f,512);
                        float lip=v+1.85f+2.45f*n+1.5f*fold;
                        // Give sparsely stippled rear caps enough width for the common
                        // rock filter, then taper them back into their original tile.
                        float height=(8f+11f*Smooth(0,span,u)+3.9f*fold+3.5f*n)*taper;
                        bool rim=column>=8 && v<height && taper>.01f;
                        bool onRim=lip>=0 && (native || rim || ((local&65535)>=12+4*n &&
                            (support&65535)>=32+12*n));
                        if(onRim)
                        {
                            rock[k]=1;
                            tags[k]=CliffTag.Rock|CliffTag.Ramp;
                            if(src.TileLabels!=null)src.TileLabels[k]=0; // the joined rim replaces the old sample
                        }
                        else if(native && lip<0)
                        {
                            rock[k]=0;tags[k]=CliffTag.Soil;
                            if(src.TileLabels!=null)src.TileLabels[k]=CliffSurface.Lane;
                        }
                    }
                }
                finally { System.Buffers.ArrayPool<int>.Shared.Return(counts); }
            }
        }

        internal void RampShoulders(byte[] rgba,int width,int height,CliffRamp ramp,CliffKit? art,bool fromTemplate=true)
        {
            if(!ramp.Open)return;
            int x=(left+Pad)*factor,y=(top+Pad)*factor;
            var rect=RampSurface.Bounds(ramp,x,y,width,height,factor);
            if(rect.X0>=rect.X1 || rect.Y0>=rect.Y1)return;
            var surface=new RampSurface(ramp,art,factor,!source.snow && !source.desert,fromTemplate);
            for(int j=rect.Y0;j<rect.Y1;j++)
            for(int i=rect.X0;i<rect.X1;i++)
            {
                int k=(j/factor+Pad)*w+i/factor+Pad,p=4*(j*width+i);
                if(rgba[p+3]==0 || Face(k) || detail[k].X>0 || (land[k].W>.5f && detail[k].Z>0))continue;
                var soil=new Vector3(rgba[p],rgba[p+1],rgba[p+2]);
                var c=surface.Sample(x+i,y+j,soil,variation[k]);
                rgba[p]=Byte(c.X);rgba[p+1]=Byte(c.Y);rgba[p+2]=Byte(c.Z);
            }
        }

        // One surface per open passage. The origin is the upper corner, not the first
        // cell index. All noise, texels and cross-sections are sampled in world space.
        internal readonly struct RampSurface
        {
            const float length=TerrainHeight.SlopesPerCliff, apron=2.8f, verge=2.18f;
            readonly CliffRamp ramp;
            readonly int ox,oy,along,depthScale,factor;
            readonly float half,shadeStrength,wear,debris,relief;
            readonly bool warm,joined,terraced;
            readonly CliffStone.Plane texture;

            internal static (int X,int Y) Origin(CliffRamp r) =>
                ((r.TopX-r.TopY)*30,(r.TopX+r.TopY-1-r.Datum-TerrainHeight.CliffRise)*15);

            // Arguments and returned clip are output pixels. Include the flat run-outs
            // in both axes: on rear ramps the grade itself has zero projected Y length.
            internal static (int X0,int Y0,int X1,int Y1) Bounds(CliffRamp r,int x,int y,int w,int h,int f)
            {
                var (px,py)=Origin(r);
                float across=r.Lanes*.5f;
                float mx=px+30*(r.ScreenX*length*.5f+r.ScreenAcross*across);
                float my=py+15*(r.ScreenY*length*.5f+across);
                float ex=30*(length*.5f+across+apron+verge),ey=15*(length*.5f*r.ScreenY+across+apron+verge);
                return (Max(0,(int)Floor((mx-ex)*f)-x),Max(0,(int)Floor((my-ey)*f)-y),
                        Min(w,(int)Ceiling((mx+ex)*f)-x),Min(h,(int)Ceiling((my+ey)*f)-y));
            }

            internal RampSurface(CliffRamp r,CliffKit? art,int f,bool temperate,bool fromTemplate=true)
            {
                ramp=r;factor=f;half=r.Lanes*.5f;
                (ox,oy)=Origin(r);
                along=r.DX+r.DY;
                depthScale=Abs(r.ScreenX-r.ScreenAcross*r.ScreenY);
                shadeStrength=art?.Shade??1;wear=art?.Margins??1;debris=art?.Debris??1;relief=art?.Relief??1;
                warm=temperate && art?.City!=true && art?.Lunar!=true;
                joined=fromTemplate && RearTemplate(r,art);
                terraced=fromTemplate && warm && art?.Climate=="tem" && art.Margins>0;
                texture=art?.Stone(art.Snow?CliffTag.Ice:CliffTag.Rock)?.Layer(f)??default;
            }

            // The two level approaches have the same screen X basis, but no rise.
            // Undo only the excess height at the ends, keeping the break lines continuous.
            internal (float Run,float Lane) Project(float x,float y,out float extra)
            {
                var (run,lane)=ramp.FromScreen((x-ox)/30f,(y-oy)/15f);
                float outside=run-Math.Clamp(run,0,length);
                extra=outside*(.5f*TerrainHeight.SlopeRise);
                return (run+along*extra,lane+extra);
            }

            internal Vector3 Sample(int px,int py,Vector3 soil,Vector4 n)
            {
                float x=(px+.5f)/factor,y=(py+.5f)/factor;
                var (run,lane)=Project(x,y,out float extra);
                float cross=lane-half,distance=half-Abs(cross);
                if(run< -apron || run>length+apron || distance< -verge)return soil;
                float grit=((CliffSeed(px,py)&255)-128f)*.0008f;
                float chip=Noise3((x+.37f*y)*.22f,(y-.14f*x)*.31f,741);
                float cut=Noise3(x*.076f,y*.106f,364);
                float bend=Noise3(lane*1.34f,run*.72f,818);
                float grain=Noise3(5.6f*lane+.48f*bend+.14f*chip,run*.78f,730);
                float chips=Noise3(x*.49f,y*.61f,371);
                float detailNoise=Noise3(x*1.32f,y*1.71f,324);
                float side=distance+.12f*n.X+.17f*cut+.081f*chip+.065f*bend+.06f*chips;
                float t=Clamp(run/length);
                float bulge=1.12f*t*(1-t)*Smooth(-.11f,.95f,distance)/depthScale;
                // Keep both lips uneven without shifting the underlying cell corners.
                float r=run+.126f*cut+.064f*chip+.093f*bend+.06f*n.Y+.033f*chips+.051f*grain;
                float soilMask=Smooth(-.37f,.36f,side)*Smooth(-1.28f,.13f,r)*Smooth(length+1.32f,length-.17f,r);
                float grade=Smooth(-.12f,.25f,r)*Smooth(length+.18f,length-.24f,r);
                float crest=1-Smooth(.031f,.41f,Abs(r+.104f));
                float brow=1-Smooth(.015f,.19f,Abs(r+.074f));
                float hinge=1-Smooth(.03f,.42f,Abs(r-.23f));
                float toe=1-Smooth(.04f,.48f,Abs(r-length+.14f));
                float hollow=Smooth(-.78f,.05f,side)*Smooth(.95f,.02f,side)*Smooth(-.9f,.48f,r)*Smooth(length+.8f,length-.52f,r);
                float lightSide=cross*ramp.ScreenAcross/half;
                // Fine, incised fall lines stretch downhill, then bend over the crown and
                // fan out on the flats. Streaks use map coordinates, never chunk coordinates.
                float end=Abs(run-length*t);
                float a=(cross+bulge)/(.94f+.14f*t+.056f*bend+.08f*end)+.082f*bend+.034f*cut+.014f*chip;
                float lip=Abs(a)-half*.44f;
                float groove=1-Smooth(.035f,.32f,Abs(lip));
                float furrow=Smooth(.16f,.022f,Abs(lip+.12f))-.92f*Smooth(.19f,.02f,Abs(lip-.14f));
                float wearMask=Smooth(-.2f,.54f,side)*Smooth(2.50f,.10f,end+.23f*cut+.14f*chip+.14f*bend);
                float approach=wearMask*Smooth(.1f,.88f,end);
                float wash=Noise3(a*13.5f,run*1.32f,135);
                float flutes=.8f*grain+.56f*wash;
                float drift=Noise3(.026f*x,.024f*y,197);
                float uRock=(x-.18f*y+4.1f*drift+1.05f*cut+.15f*chip)/198;
                float vRock=(y+.07f*x-4.7f*drift+.85f*cut+.10f*chip)/174;
                float mineral=texture.N>0?texture.At(uRock,vRock).W:.68f*chip+.56f*cut+.39f*chips;
                float value=soil.X*.42f+soil.Y*.58f;
                var c=soil;
                if(warm)
                {
                    var dirt=new Vector3(1.08f,.96f,.76f)*(value*.56f+56)+new Vector3(7,4,1);
                    float scraped=.65f+.21f*groove+.21f*flutes+.18f*n.Z+.14f*cut+.17f*chip+.057f*mineral+grit;
                    float extraWear=joined?(.045f+.20f*groove):(.11f+.45f*groove);
                    c=Mix(c,dirt,wear*(soilMask*scraped+approach*extraWear));
                }
                // A foreshortened, back-facing slope needs a distinct crown against
                // its shaded plane. The near ramp catches more diffuse light.
                float facing=joined ? -.102f-ramp.ScreenX*.034f : along*.14f-ramp.ScreenX*.05f-.049f;
                float slopeLight=(facing+.31f-.526f*t+.085f*lightSide+.10f*flutes)*grade;
                float fold=joined ? .396f*crest+.166f*brow-.115f*hinge
                    : crest*(.31f-.10f*along)+brow*(.156f-.065f*along)-hinge*(.103f-.043f*along);
                float roll=soilMask*(slopeLight+fold-.14f*toe+.076f*cut+.075f*chip
                    +.045f*mineral+.057f*chips+.055f*detailNoise+grit*.44f);
                // The cliff pass has already shaded the ledge. Do not paint another
                // shadow across it or carry two bright lines across the upper flat.
                roll+=joined ? wearMask*(.036f*groove+.083f*furrow)+approach*.014f*groove
                    : wearMask*(.118f*groove+.137f*furrow)+approach*.15f*groove;
                float lee=Smooth(-.25f,.27f,side)*Smooth(1.7f,.16f,side+.29f*cut+.16f*chip)*grade;
                float contact=hollow*(.26f-.07f*chip-.056f*cut-.035f*mineral)+lee*(.176f-.158f*lightSide);
                if(joined)contact*=.27f;
                // Leave headroom for sunlight over pale sand and snow.
                roll-=Max(0,roll)*.63f*Smooth(128,227,value);
                float cold=Max(0,contact-roll);
                c=c*Max(.37f,1+shadeStrength*(roll-contact))+new Vector3(5,11,19)*(cold*shadeStrength);
                // Vertical silhouette of each shoulder. A point on its ridge projects
                // above the adjacent slope, with a lit bevel and a shaded wall below.
                float flank=cross<0 ? -1:1;
                float edgeLane=flank*(half+.18f);
                float ridgeRun=run-along*(cross-edgeLane);
                float rise=(edgeLane-cross+extra)*depthScale;
                float bank=Smooth(-.66f,.92f,ridgeRun+.12f*drift)*Smooth(length+.70f,length-.92f,ridgeRun+.21f*drift);
                if(!joined && bank>0 && distance<1.38f && relief>0)
                {
                    float shatter=Noise3(.047f*x,.066f*y,897);
                    float rock=Fracture(x*.079f+.21f*cut+.047f*chip,(y-.15f*x)*.073f+.23f*shatter+.066f*chip,265,out float joint,out float tint);
                    float limb=Clamp(.81f+.34f*shatter+.20f*cut+.18f*rock+.16f*chip+.036f*mineral);
                    float crown=(.24f+.82f*limb)*bank*(.67f+.44f*Smooth(length,0,ridgeRun));
                    float radius=.11f+.127f*bank+.069f*shatter;
                    float surface=rise/depthScale;
                    float ridge=surface-crown/depthScale;
                    float ragged=.093f*chip+.071f*cut+.043f*chips+.032f*detailNoise+.028f*mineral;
                    float join=Smooth(1.75f,.12f,Abs(ridgeRun-1.54f+.4f*shatter))*Smooth(.12f,-.76f,distance);
                    float root=join*(.54f+.16f*shatter+.24f*rock+.13f*cut);
                    float rootLow=flank>0?root:0,rootHigh=flank<0?root:0;
                    float rim=Smooth(-radius*1.57f-rootLow,-.04f,surface+ragged+.06f*rock)
                             *Smooth(radius+.105f+rootHigh,radius-.08f,ridge-ragged-.046f*rock);
                    float bevel=Smooth(-.28f,.061f,ridge+.55f*ragged+.043f*rock);
                    float seam=Smooth(.12f,.01f,joint);
                    float rockLight=.41f+.62f*bevel+.35f*rock+.07f*tint-.125f*seam+.14f*cut+.09f*chip+.064f*chips+.044f*detailNoise+grit;
                    var stone=warm?new Vector3(1.075f,1,.887f)*(.27f*value+86):soil;
                    stone*=Max(.25f,1+.265f*mineral);
                    float high=Smooth(142,211,value);
                    rockLight-=Max(0,rockLight-1)*.49f*high;
                    stone=stone*Max(.26f,1+(rockLight-1)*shadeStrength)+new Vector3(4,7,12)*(1-bevel);
                    float moss=Smooth(.04f,.88f,.71f*cut+.41f*chip+.31f*chips+.27f*drift-.25f*mineral+.39f*bevel);
                    if(warm)stone=Mix(stone,stone*new Vector3(.42f,.54f,.29f)+new Vector3(41,48,23),moss*wear);
                    float opacity=Smooth(-2.1f,-1.12f,distance)*Smooth(1.24f,.75f,distance);
                    c=Mix(c,stone,opacity*rim*relief*bank);
                }
                float apronScree=0;
                if(terraced && distance>0)
                {
                    // Run is measured on the map, including the ungraded landings.
                    // Widen the light on level ground before the convex break. The
                    // hollow at the foot is flatter and fans out onto the low field.
                    float stagger=.29f*drift+.124f*cut+.061f*bend+.06f*chip+.044f*grain;
                    float cap=r+stagger;
                    float foot=r-length-.81f*stagger;
                    float inside=Smooth(.06f,.72f,distance)*Smooth(apron,1.85f,end);
                    float crown=Smooth(-2.64f,-.55f,cap)*Smooth(1.03f,-.27f,cap);
                    float fall=Smooth(-.46f,.76f,cap)*Smooth(length+.85f,length-.49f,cap);
                    float fan=Smooth(-1.52f,.12f,foot)*Smooth(2.66f,.17f,foot);
                    float borderWear=Smooth(1.79f,.16f,side+.17f*chip+.26f*bend);
                    float tread=Smooth(.16f,.94f,.41f+.48f*cut+.34f*grain+.21f*chip+.14f*chips);
                    float returnSoil=inside*crown*(.048f+.65f*borderWear)*(.44f+.68f*tread);
                    c=Mix(c,soil*(1+.04f*grain+.04f*chip),wear*returnSoil);
                    var silt=new Vector3(1.12f,1,.798f)*(value*.48f+53);
                    c=Mix(c,silt,wear*inside*fan*(.233f+.25f*borderWear+.11f*chip+.12f*cut));
                    float flat=crown*(.129f+.071f*borderWear)-fan*(.095f+.067f*borderWear);
                    float plane=fall*(.122f-.212f*t+.049f*flutes);
                    float lift=flat+plane-.203f*crest+.133f*toe;
                    // Keep the exposed crown broad when the pitched plane
                    // is foreshortened, including the reverse-facing slopes.
                    lift+=joined ? (.075f*crown-.056f*hinge+.039f*cut*fall) : 0;
                    float soft=Min(1,wear)*inside*shadeStrength;
                    c=c*Max(.56f,1+lift*soft)+soft*(crown*new Vector3(4,3,1)+fan*new Vector3(3,5,8));
                    apronScree=fan*inside*(.065f+.245f*borderWear)*(.36f+.96f*tread);
                }
                float scree=(joined?.24f:.85f)*hollow+.40f*soilMask*(crest+toe)+.16f*soilMask;
                if(terraced && distance>0)scree=scree*.43f+apronScree;
                if(debris>0 && scree>0)
                {
                    float peb=BlockHeight((x+.23f*y+chip*.37f)*.42f,(y-.13f*x+grain*.5f)*.57f);
                    float amount=Smooth(.31f,.84f,peb+.19f*n.Z+.18f*chip+.09f*mineral+grit)*scree*debris;
                    var pebble=Vector3.Lerp(c,new Vector3(1.07f,.99f,.86f)*(.53f*value+58),warm?.65f:.08f);
                    if(terraced && distance>0)pebble=Mix(pebble,c,.47f);
                    c=Mix(c,pebble*(.73f+.48f*peb+.26f*chip+.19f*mineral+grit),amount);
                }
                return joined && c!=soil ? Mix(soil,c,Smooth(.01f,.48f,distance)) : c;
            }
        }
    }
}
#endif
