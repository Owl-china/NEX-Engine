#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.App;

internal sealed partial class TemperateHd
{
    public sealed partial class Chunk
    {
        internal SkirmishLandscape? Geography;
        // Project the protected mixed-map districts in the same frame as the
        // ash deposit. Leave a soft margin outside their entire footprint.
        internal static float MeadowExtent(float x,float y)
        {
            var city=FrontierMap.City;
            float cityEdge=MathF.Abs(x-(city.X-city.Y)*30)+MathF.Abs(y-(city.X+city.Y)*30)
                -(FrontierCity.Radius+2)*60;
            var vent=FrontierMap.Volcano;
            float u=x-(vent.X-vent.Y)*30, v=y-(vent.X+vent.Y)*30;
            const float outer=FrontierMap.AshEdge+180;
            return Smooth(0,150,cityEdge)*Smooth(outer*outer,(outer+160)*(outer+160),u*u+v*v);
        }

        // The soil mask is a guide to coverage, not a solid diamond of pigment.
        // Use the same regional field and grain on either side of a tile edge.
        Vector4 BrokenCover(Vector4 a,Vector4 z,Vector3 n,float amount)
        {
            float patch=.42f*z.X-.36f*z.Y+.53f*z.Z+.27f*n.X-.21f*n.Y;
            float meadow=Clamp(1-arid-ice);
            patch=float.Lerp(patch,.65f*z.X-.59f*z.Y+.30f*z.Z+.16f*n.X-.11f*n.Y-.12f,meadow);
            float exposed=Smooth(-.38f,.52f,patch);
            float open=1-Clamp(a.X+a.Y+a.Z);
            var target=new Vector4(a.X*(.17f+.71f*exposed),
                a.Y*(.20f+.60f*(1-exposed)),
                a.Z*(.13f+.72f*exposed)+open*.32f*Smooth(.31f,.86f,patch),a.W);
            return Vector4.Lerp(a,target,amount);
        }

        // Warm straw and shaded olive crowns share one exposure field. On
        // bare sand and snow the existing wind field orders grit and powder.
        Vector3 SurfaceTones(Vector3 c,Vector4 a,Vector4 z,Vector3 n,Vector4 site)
        {
            float grain=.46f*n.X-.28f*n.Y+.26f*n.Z;
            float light=.49f*z.X-.37f*z.Y+.32f*z.Z+.22f*grain;
            float ridge=site.W+.18f*z.Z+.085f*grain;
            var shift=Vector3.Zero;
            float meadow=Clamp(1-arid-ice);
            if(meadow>0)
            {
                float straw=Smooth(-.17f,.55f,light+.34f*a.Z-.24f*site.Y);
                float roots=Smooth(-.08f,.68f,-light+.19f*site.X);
                float turf=Clamp(1-.83f*a.X-.71f*a.Z);
                shift+=meadow*(new Vector3(5,5,4)+turf*(
                    new Vector3(16,12,7)*straw-new Vector3(18,13,10)*roots+
                    new Vector3(10,10,7)*(grain+.32f*z.Z-.42f*z.Y)));
            }
            if(arid>0)
            {
                float crust=Smooth(-.19f,.57f,light-.63f*ridge+.28f*a.Y);
                shift+=arid*(new Vector3(12,14,14)-new Vector3(23,23,18)*crust
                    +new Vector3(22,20,15)*ridge+new Vector3(10,9,7)*grain*crust);
            }
            if(ice>0)
            {
                float hollow=Smooth(-.13f,.52f,-ridge-.39f*light+.14f*site.X);
                shift+=ice*(new Vector3(9,11,14)-new Vector3(34,22,8)*hollow
                    +new Vector3(14,12,9)*ridge+new Vector3(5,5,4)*grain);
            }
            return c+shift;
        }

        // World-space grain cuts small islands from the same broad material field at every zoom.
        Vector3 WeatheredSoil(Vector3 grass,Vector4 a,Vector4 z,Vector3 n,float wobble,int t)
        {
            float bend=.146f*z.Z+.067f*z.X+.284f*n.X+.136f*n.Y;
            static float Vary(float m,float delta) => Clamp(m+3.65f*m*(1-m)*delta);
            var c=grass;
            if(a.Y>.001f)c=Mix(c,Tex(1,t),Smooth(.02f,.97f,Vary(a.Y,-bend)));
            c*=1f+.023f*n.X+.012f*n.Y;
            if(a.X+a.Z<.001f)return c;
            bool temperate=ice==0 && arid==0;
            float edge=Vary(Clamp(a.X+a.Z),bend);
            float bank=Vary(Clamp(a.X),bend*.82f+wobble*.28f);
            var soil=Tex(2,t);
            if(temperate)
            {
                // A broken band of straw and fine roots leads into small pockets of exposed earth.
                float dry=Smooth(.012f,.53f,edge);
                var litter=c*new Vector3(1.26f,1.09f,.95f)+new Vector3(10,6,2);
                c=Mix(c,litter,dry*(.65f+.24f*z.Z));
                float cover=Smooth(.02f,.97f,edge+.115f*n.Y*dry*(1-edge));
                c=Mix(c,soil,cover);
                if(bank>.002f)c=Mix(c,Tex(3,t),Smooth(.19f,1,bank));
                float fringe=4*edge*(1-edge);
                float tuft=Smooth(.18f,.81f,n.X*.66f-n.Z*.43f+.32f*z.Z);
                if(fringe*tuft>.005f)c=Mix(c,grass*new Vector3(1.11f,1.03f,.92f),fringe*tuft*.86f);
            }
            else
            {
                c=Mix(c,soil,Smooth(.04f,.95f,Vary(a.Z,bend)));
                if(bank>.002f)
                {
                    if(arid>0)c=Mix(c,soil,.48f*Smooth(.06f,.82f,bank));
                    c=Mix(c,Tex(3,t),Smooth(.11f,.97f,bank));
                }
            }
            return c;
        }

        const int BandRows=16;
        Vector4[]? pocket;
        Vector4[]? climateField;
        byte[]? incline;
        bool ramps, filteredRamp;

        // Slopes have their own light map and a discrete height on the last
        // scanline. Filter only that material contribution, never the source
        // height/depth buffers. The two passes fit the registration margin.
        void BlendSlope()
        {
            for(int k=0;k<land.Length;k++)
            {
                bool valid=rock[k]==0 && detail[k].W>0 &&
                    (features==null || features[k]==Feature.None);
                bool sloped=incline![k]!=0 && valid;
                land[k]=new(sloped?slopeShade[k]:0,sloped?1:0,
                    valid?src.HeightBuffer[k]:0,valid?1:0);
            }
            Blur(land,land,4,2);
            Blur(land,land,4,3);
            for(int k=0;k<land.Length;k++)
            {
                var b=land[k];
                if(b.Y<=0 || rock[k]!=0 || detail[k].W==0 ||
                   (features!=null && features[k]!=Feature.None))continue;
                if(incline![k]!=0 || slopeShade[k]==0)
                    slopeShade[k]=b.X*(source.snow?.58f:.77f);
            }
        }

        int SiteLift(int k)
        {
            int height=src.HeightBuffer[k];
            if(!filteredRamp)return height;
            var v=land[k];
            if(v.Y<=0 || v.W<=.01f)return height;
            return (int)MathF.Round(float.Lerp(height,v.Z/v.W,Smooth(0,.39f,v.Y)));
        }

        // Work only on the rows sampled by this set of output scanlines.
        // Carry the two bilinear boundary rows to the next band. In a match the
        // original height scratch for those rows has already become EcoSurface.
        void PrepareBand(int firstRow,bool routes,SkirmishLandscape? ecology)
        {
            int last=Math.Min(firstRow+BandRows+2,h-Pad+1);
            if(routes) PrepareWays(firstRow-4,last+4);
            if(climateField==null)return;
            int first=firstRow;
            if(firstRow!=Pad-1)
            {
                Array.Copy(climateField,w*BandRows,climateField,0,2*w);
                first+=2;
            }
            PrepareEcology(ecology??Geography!,first,last,firstRow*w);
        }

        // World-space values only. Never use the size, origin or age of the cache.
        static float WindNoise(float u,float v,int seed)
        {
            int i=(int)MathF.Floor(u), j=(int)MathF.Floor(v);
            u-=i; v-=j;
            u*=u*(3-2*u); v*=v*(3-2*v);
            return float.Lerp(float.Lerp(RegionHash(i,j,seed),RegionHash(i+1,j,seed),u),
                float.Lerp(RegionHash(i,j+1,seed),RegionHash(i+1,j+1,seed),u),v);
        }

        void SiteAt(int k,int offset,int x,int y,Vector4 e,Vector4 z,SkirmishLandscape field)
        {
            float wind=0;
            if(source.desert || source.snow)
            {
                // Variable spacing along one prevailing direction. Independent
                // crests split and die away instead of forming a striped sheet.
                int groundY=top+k/w;
                float u=x-.52f*groundY+11.3f*z.X+9*z.Y;
                float v=.244f*x+1.86f*groundY+8.3f*z.Y+5.6f*z.X+1.7f*z.Z;
                float roll=WindNoise(u*.0097f,v*.033f,3289);
                float sharp=WindNoise(u*.020f,(v+5.5f*roll)*.078f,5981);
                float depth=roll*.58f+sharp*.33f+.11f*z.Z;
                wind=(depth*.68f+.24f*Smooth(.12f,.54f,depth))*(.79f+.21f*z.X);
            }
            float trees=Smooth(.035f,.67f,e.X);
            float moisture=e.Y*(1-.46f*e.Z);
            climateField![k-offset]=new(trees,moisture,field.BankAt(x+.5f,y+.5f),wind);
        }

        // Keep the exposed grass, individual grains and stones in WeatheredSoil.
        // Local wind and vegetation adjust the light and deposits on that surface.
        Vector3 OpenGround(Vector3 c,Vector4 a,Vector4 z,Vector3 n,Vector4 site)
        {
            float fine=.47f*n.X+.36f*n.Y+.17f*n.Z;
            float dry=.59f*z.X-.37f*z.Y+.18f*z.Z;
            float land=Clamp(1-.98f*a.X-.64f*a.Z);
            float wood=site.X*land;
            float air=site.Y;
            if(source.snow)
            {
                // Only a leeward drift covers the pebbles. Where the wind scours
                // its surface, the granular grey underlayer remains visible.
                float drift=.44f*z.Y+.29f*z.X-.14f*z.Z+.16f*n.Y+.48f*site.W;
                float thin=Smooth(.05f,.78f,-drift+.30f*a.Z+.37f*wood+.2f*air);
                float pack=Smooth(-.12f,.65f,drift+.33f*site.W+.09f*fine);
                float lee=site.W*(.47f+.44f*pack);
                c+=new Vector3(3.8f+9*lee+5.2f*pack-5.8f*thin);
                c+=new Vector3(-3.8f,-1.9f,1.6f)*(thin+.38f*air);
                if(pack>.06f)
                {
                    var powder=new Vector3(184,198,214)+new Vector3(9*fine+4*n.Z+5*z.Z);
                    c=Mix(c,powder,.23f*pack*(1-thin));
                }
                if(wood>.01f)
                {
                    float fleck=Smooth(.14f,.58f,-fine+.41f*z.Z+.21f*n.Y);
                    c+=new Vector3(-12,-12,-10)*wood;
                    var humus=new Vector3(86,94,97)+new Vector3(17*fine);
                    c=Mix(c,humus,wood*fleck*(.22f+.23f*thin));
                }
                return c;
            }
            if(source.desert)
            {
                float channel=.53f*z.Y-.34f*z.X+.095f*z.Z+.035f*n.Y;
                float wash=Smooth(.145f,.012f,MathF.Abs(channel+.12f))*Smooth(-.53f,.29f,z.X+.31f*z.Y);
                float gravel=Clamp(.79f*Smooth(.09f,.55f,dry+.25f*a.Z+.11f*z.Z)+.51f*wash);
                float veil=Smooth(-.26f,.51f,.27f*z.Y-.48f*z.X+.16f*site.W+.12f*z.Z+.19f*a.X);
                float sweep=site.W*(.47f+.86f*veil)*(1-gravel);
                c+=new Vector3(10.4f*sweep+5.2f*veil-3.7f*gravel+2.1f);
                c+=new Vector3(2.5f,.5f,-2.3f)*veil;
                if(gravel>.035f)
                {
                    var gravelBed=Layer(5)*new Vector3(.89f,.84f,.81f)+new Vector3(9,2,-2);
                    c=Mix(c,gravelBed,.22f*gravel);
                    if(wash>.1f)c=Mix(c,Layer(7)*.92f,wash*(.16f+.13f*Smooth(-.13f,.34f,z.Z+fine)));
                }
                float oasis=site.Z*Smooth(.23f,.82f,air);
                if(oasis>.01f)
                {
                    float plants=Smooth(-.05f,.52f,.54f*z.X+.31f*z.Z-.19f*z.Y+.25f*fine);
                    float roots=Smooth(.11f,.68f,.42f*n.X+.28f*n.Y+.39f*z.Z+.31f*z.X);
                    c=Mix(c,new Vector3(106,94,60)+new Vector3(23*fine+13*z.Z),oasis*(.15f+.28f*plants));
                    c=Mix(c,new Vector3(80,88,46)+new Vector3(19*fine),oasis*roots*plants*.66f);
                    c+=new Vector3(10,12,14)*Smooth(.33f,-.49f,z.X+.42f*z.Z+.16f*n.X)*oasis;
                }
                return c-new Vector3(9,8,6)*wood;
            }

            float turf=Clamp(land+.10f*a.Y-.63f*a.Z);
            float damp=Clamp(.31f+.34f*air+.42f*wood-.44f*dry+.13f*fine);
            float straw=Smooth(.09f,.62f,dry+.24f*z.Z-.3f*air+.11f*n.X);
            // Short, grazed patches between stands. Keep the original contrast
            // within a clump instead of replacing the grass with a flat pigment.
            c+=turf*(new Vector3(-4,2,-1)*damp+new Vector3(9,4,1)*straw+new Vector3(2,1,1));
            float fringe=4*turf*(1-turf);
            if(fringe>.015f)
            {
                float stems=Smooth(.11f,.53f,.51f*n.X+.35f*n.Y+.27f*z.Z+.12f*z.X);
                c+=new Vector3(18,8,-2)*fringe*stems;
                c*=1-.087f*fringe*damp;
            }
            if(wood>.02f)
            {
                float leaves=Smooth(.07f,.62f,-fine+.26f*n.X+.31f*z.Z);
                var litter=new Vector3(78,64,40)+new Vector3(26*fine+9*z.Z);
                c=Mix(c,litter,wood*(.046f+.24f*leaves));
                c*=1-.061f*wood;
            }
            return c;
        }
    }
}
#endif
