#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.App;

internal sealed partial class TemperateHd
{
    public sealed partial class Chunk
    {
        bool hasDressing;

        // All of this is evaluated by the terrain cache, never by a per-frame pass.
        // Use the same shoreline curve as the adjacent cells. Raw palette indices
        // are retained only as a low-frequency guide to the patch of exposed rocks.
        void Crossing(int k, Shoreline.Point[] edge, int i, int j)
        {
            float u=(i-29.5f)/60f, v=(j+.5f)/30f;
            var pt=Shoreline.Sample(edge,v+u,v-u);
            float inland=Smooth(-.28f,-.92f,pt.Distance)*Smooth(.52f,0,pt.Weight);
            float wet=Clamp((pt.Distance+.56f)/1.32f);
            land[k]=new(1-wet,0,0,wet);
            detail[k]=new(0,0,float.Lerp(pt.Distance,-1.6f,inland),1);
        }

        // Reuse chunk scratch only after ordinary filtering has finished. Never
        // alias the dune field. X: crossing gravel, Y: paving coverage,
        // Z: exposed concrete, W: crossing coverage. The full radius fits Pad=12.
        void PrepareDressing()
        {
            Span<Vector4> line=stackalloc Vector4[Math.Max(w,h)];
            for(int y=0;y<h;y++)
            {
                int row=y*w;
                for(int x=0;x<w;x++)
                {
                    int k=row+x;
                    line[x]=default;
                    var f=features![k];
                    if(f is not (Feature.Ford or Feature.Slabs) || depth[k]!=src.ZBuffer[k] || src.Pixels[k*4+3]==0)continue;
                    float r=src.Pixels[k*4], g=src.Pixels[k*4+1], b=src.Pixels[k*4+2];
                    float l=.29f*r+.58f*g+.13f*b;
                    if(f==Feature.Ford)
                    {
                        float rock=Smooth(source.snow?189:124,source.snow?112:68,l);
                        rock*=1-Smooth(5,18,g-r)*Smooth(6,36,g-b);
                        line[x]=new(rock,0,0,1);
                    }
                    else
                    {
                        float dirt=source.snow?Smooth(175,218,l):
                            Math.Max(Smooth(19,47,r-b),Smooth(6,23,g-r));
                        line[x]=new(0,1,1-dirt,0);
                    }
                }
                for(int x=6;x<w-6;x++)
                {
                    Vector4 sum=default;
                    for(int i=-6;i<=6;i++)sum+=line[x+i]*(7-Math.Abs(i));
                    temp[row+x]=sum*(1f/49);
                }
            }
            for(int x=6;x<w-6;x++)
            {
                for(int y=0;y<h;y++)line[y]=temp[y*w+x];
                for(int y=4;y<h-4;y++)
                {
                    Vector4 sum=default;
                    for(int j=-4;j<=4;j++)sum+=line[y+j]*(5-Math.Abs(j));
                    temp[y*w+x]=sum*(1f/25);
                }
            }
        }

        static uint DressingSeed(int a,int b,int layer)
        {
            uint s=unchecked((uint)(a*73856093^b*19349663^layer*83492791));
            s=unchecked((s^(s>>16))*0x7feb352du); s=unchecked((s^(s>>15))*0x846ca68bu);
            return s^(s>>16);
        }

        Vector3 ShingleStones(Vector3 c,float x,float y,float amount,float grit,float depth)
        {
            if(amount<.012f)return c;
            // Small chips among larger, partially submerged stones. Each layer has
            // its own orientation so the exposures cannot trace the tile grid.
            for(int j=0;j<3;j++)
            {
                float size=j==0?5.3f:j==1?11.4f:19.7f;
                float cs=j==0?.91f:j==1?.36f:.77f, sn=j==0?-.415f:j==1?.933f:-.638f;
                float u=(cs*x+sn*y)/size,v=(cs*y-sn*x)/size;
                int a=(int)MathF.Floor(u),b=(int)MathF.Floor(v);
                uint seed=DressingSeed(a,b,j+77);
                if((seed&255)>(j==0?250:j==1?211:158))continue;
                float radius=.155f+.141f*((seed>>24)&255)/255;
                u=(u-a-.34f-.32f*((seed>>8)&255)/255)/radius;
                v=(v-b-.34f-.32f*((seed>>16)&255)/255)/radius;
                float sx=u*cs-v*sn,sy=u*sn+v*cs;
                float q=sx*sx+sy*sy*1.47f+.29f*sx*sy+.38f*grit+.16f*MathF.Abs(sx+.28f*sy);
                if(q>3.3f)continue;
                float shadow=(sx-.32f)*(sx-.32f)+1.6f*(sy-.27f)*(sy-.27f);
                float ao=Smooth(1.91f,.19f,shadow);
                c*=1-.52f*amount*ao;
                if(q>1.22f)continue;
                float value=(.64f+.51f*((seed>>6)&255)/255)*(.93f-.22f*sx-.27f*sy+.16f*grit);
                var rock=Mix(new(118,112,103),new(79,93,102),((seed>>14)&255)/255f)*value;
                float crest=Smooth(-.42f,-.87f,.66f*sx+sy+.28f*grit);
                rock+=new Vector3(29,28,22)*crest;
                rock=Mix(rock,new Vector3(78,114,108)+new Vector3(13*grit),.23f*depth);
                if(ice>.01f)rock=Mix(rock,new(180,195,207),ice*crest*(1-depth));
                c=Mix(c,rock,amount*Smooth(1.16f,.68f,q));
            }
            return c;
        }

        Vector3 CrossingBed(Vector3 c,Vector4 m,Vector3 n,Vector4 zone,float x,float y,float dist)
        {
            float grit=.62f*n.X+.24f*n.Y+.14f*n.Z;
            float density=Smooth(.033f,.42f,m.X+.073f*grit+.041f*zone.Z)*Smooth(.51f,.94f,m.W);
            if(density<.005f)return c;
            float pool=Smooth(.11f,.59f,m.X+.14f*zone.Z+.27f*grit);
            float depth=Clamp(Smooth(-.82f,-.04f,dist)*.75f+.77f*pool);
            var wet=Mix(new(111,100,84),new(70,109,108),depth);
            var bed=Mix(wet,Layer(5)*.81f+new Vector3(0,7,8),.38f)*(1+.17f*grit+.13f*zone.X);
            float glint=Smooth(.19f,.69f,n.Y+.3f*n.Z)*depth;
            bed+=new Vector3(17,22,22)*glint;
            bed=ShingleStones(bed,x,y,1-.08f*depth,grit,depth);
            return Mix(c,bed,density);
        }

        Vector3 WornConcrete(Vector3 soil,Vector4 m,Vector3 orig,Vector3 n,Vector4 z,float x,float y)
        {
            float grain=n.X*.48f+n.Y*.31f+n.Z*.21f;
            float strength=Smooth(.47f,.87f,m.Y+.13f*grain+.07f*z.Z)*
                Smooth(.09f,.62f,m.Z+.18f*grain+.09f*z.X);
            if(strength<.005f)return soil;
            // 30 world units per cell axis. Joints stay in phase across all chunk edges.
            float u=(y+x*.5f)/15, v=(y-x*.5f)/15;
            int i=(int)MathF.Floor(u),j=(int)MathF.Floor(v);
            float a=u-i,b=v-j;
            uint hash=DressingSeed(i,j,319);
            float bevel=Math.Min(a,b),toe=Math.Min(1-a,1-b);
            float edge=Math.Min(bevel,toe);
            float l=Vector3.Dot(orig,new(.29f,.59f,.12f));
            float joint=Smooth(.055f,.009f,edge+.009f*grain);
            float high=Smooth(.102f,.039f,bevel)*(1-joint);
            float porosity=Smooth(.17f,.55f,grain+.22f*z.X);
            float chips=(DressingSeed((int)MathF.Floor(2*x),(int)MathF.Floor(2*y),119)&255)/255f;
            float value=135+((hash&255)-127f)*.065f+.12f*(l-128)+16*grain+11*z.Y+7*z.Z
                -32*joint+11*high-9*porosity+18*(chips-.5f);
            var stone=new Vector3(value)+new Vector3(-2,-1,1)+arid*new Vector3(10,5,-3)+ice*new Vector3(-6,0,7);
            float fracture=Smooth(.028f,.001f,Math.Abs(z.Z+z.X*.57f+n.Y*.052f))*Smooth(-.07f,.35f,z.X+.43f*grain);
            stone*=1-.28f*fracture;
            float attrition=Smooth(.19f,.58f,n.X*.41f+n.Y*.33f+z.Z*.26f+.17f*chips);
            stone=Mix(stone,Layer(5)*.95f,attrition*(.22f+.36f*joint));
            float powder=Clamp((1-m.Z)*.64f+porosity*.12f+.14f*joint*porosity+.12f*arid);
            if(ice>.01f)
            {
                // Wind packs snow over some expansion joints. Use the same
                // weathered snow that continues on the outer side of the slab.
                float bank=.48f*z.Z+.27f*z.X+.17f*n.X-.13f*n.Y+.10f*grain
                         +.011f*(soil.Y-163)+.24f*(1-m.Y)+.36f*(1-m.Z);
                float cover=.13f+.62f*Smooth(-.15f,.39f,bank)
                          +.17f*joint*Smooth(-.21f,.33f,bank+.08f*grain);
                powder=float.Lerp(powder,Math.Max(powder,cover),ice);
            }
            stone=Mix(stone,soil,powder);
            float paint=Math.Max(Smooth(45,77,orig.X-orig.Z)*Smooth(128,180,l),
                Smooth(172,221,l)*(1-ice));
            stone=Mix(stone,orig,paint*(arid>.5f?.21f:.59f));
            return Mix(soil,stone,strength);
        }
    }
}
#endif
