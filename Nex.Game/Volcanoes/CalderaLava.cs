#if NEX_BETA
using System;
using System.Numerics;
using System.Threading.Tasks;
using Nex.Engine;
using static System.MathF;
using V=System.Numerics.Vector2;

namespace Nex.App;

internal sealed partial class CalderaLandscape
{
    Texture? rock,magma,vapour;
    readonly DriftingBasalt rafts=new();
    FallbackSea? fallback;
    Task<Relief>? prepared;
    byte[]? pendingFallback;

    // CPU work overlaps loading the terrain. Keep all GPU work on Draw,
    // and never display a lower-detail substitute while a bake is pending.
    internal void Prepare()
    {
        if(rock==null && prepared==null)
            prepared=Task.Run(()=>Bake(Ra2Game.WaveTrain.DefaultCrustShare));
    }
    public void Dispose()
    {
        prepared=null;pendingFallback=null;_coverHeights=null;
        rock?.Dispose();rock=null;
        magma?.Dispose();magma=null;
        vapour?.Dispose();vapour=null;
        fallback?.Dispose();fallback=null;
        rafts.Dispose();
    }

    internal bool Visible(float x,float y,float zoom,int width,int height)
    {
        x+=Anchor.X*zoom;y+=Anchor.Y*zoom;
        float z=Anchor.Scale*zoom;
        return x+Left*z<width && x+(Left+Width)*z>0 &&
            y+(Top-50)*z<height && y+(Top+Height)*z>0;
    }

    internal DriftingBasalt PlaceRafts(byte[] water)
    {
        rafts.Paths.Clear();
        bool Open(V p)
        {
            int x=(int)Floor(p.X)-Left,y=(int)Floor(p.Y)-Top;
            return (uint)x<Width && (uint)y<Height && (Rock)water[y*Width+x] is Rock.Pool or Rock.Water;
        }
        for(int i=0;i<Settings.Rafts*120 && rafts.Paths.Count<Settings.Rafts;i++)
        {
            int key=seed+1253*i;
            V a=new(Rand(key)*1170-625,Rand(key+1)*423-60);
            if(!Open(a))continue;
            float length=34+69*Rand(key+14),r=6+13*Sq(Rand(key+6));
            var b=a+new V(length,length*(.26f*Rand(key+11)-.025f));
            bool safe=true;
            for(int j=0;j<=8 && safe;j++)
            {
                var p=V.Lerp(a,b,j/8f);
                safe=Open(p) && Open(p-new V(0,r*.48f+4)) && Open(p+new V(0,r*.41f))
                    && Open(p-new V(r*.75f,0)) && Open(p+new V(r*.75f,0));
            }
            // Also check every centre along the route. Very small spurs
            // can fit between the wider hull samples above.
            for(int j=0;j<=length*2 && safe;j++)safe=Open(V.Lerp(a,b,j/(length*2)));
            foreach(var placed in rafts.Paths)
                if(V.DistanceSquared((placed.A+placed.B)*.5f,(a+b)*.5f)<Sq(r+placed.Radius+19))safe=false;
            if(safe)rafts.Paths.Add(new(a,b,r,key));
        }
        return rafts;
    }

    internal void Draw(SpriteRenderer r,float x,float y,float zoom,int width,int height,float time,float ash)
    {
        if(!Visible(x,y,zoom,width,height))return;
        V origin=new(x+zoom*Anchor.X,y+zoom*Anchor.Y);
        float z=zoom*Anchor.Scale;
        if(rock==null)
        {
            var relief=prepared?.GetAwaiter().GetResult()??Bake(Ra2Game.WaveTrain.DefaultCrustShare);
            prepared=null;
            pendingFallback=relief.MagmaAtlas;
            _coverHeights=relief.Heights;
            PlaceRafts(relief.Water);
            rock=Texture.FromTiledPixels(relief.W,relief.H*2,relief.RockAtlas);
            magma=Texture.FromTiledPixels(LavaSeaAtlas.Width,LavaSeaAtlas.Height,relief.MagmaAtlas);
        }
        float level=Settings.Level(time);
        Vector4 rect=new(origin.X+Left*z,origin.Y+Top*z,Width*z,Height*z);
        V drift=new(6.9f,2.35f);
        if(!r.DrawLavaSea(magma!,rect,time,(int)quality.Level,z,drift,
            new(.10f+.08f*Sin(.88f*time),.22f,0,1.04f),new(Settings.Crust,Settings.FreezeSeconds,1,0)))
        {
            fallback??=new(pendingFallback??BakeFallback());
            fallback.Draw(r,rect,time,drift);
        }
        pendingFallback=null;
        rafts.Draw(r,origin,z,width,height,time*Settings.Drift,level*.54f,glow);
        if(!r.DrawLavaBank(rock,rect,new(Left,Top,Width,Height),fixedLight?0:time,level,glow*Settings.Bounce))
            r.DrawRegion(rock,0,0,rock.Width,rock.Height/2,rect.X,rect.Y,rect.Z,rect.W);
        if(fixedLight)r.FixedLight(rock,rect,.5f,1);
        Plumes(r,origin,z,time,ash);
    }

    void Plumes(SpriteRenderer r,V origin,float z,float time,float ash)
    {
        if(Settings.Cascades)
        {
            for(int i=0;i<Impact.Length;i++)
            {
                var p=origin+Impact[i]*z;
                float pulse=fixedLight?.73f:.73f+.19f*Sin(time*3+i)+.08f*Cos(time*8.5f);
                r.BeginAdditive();
                r.FillGlow(p.X,p.Y,49*z,26*z,1,.22f,.01f,.54f*glow*pulse);
                r.FillGlow(p.X,p.Y,26*z,9*z,1,.51f,.07f,.74f*glow*pulse);
                int count=quality.ParticleCount(29);
                for(int j=0;j<count;j++)
                {
                    int s=seed+j*133+i*811;
                    float phase=time*(.97f+Rand(s)*1.23f)+Rand(s+3);
                    float age=phase-Floor(phase);
                    float dx=(Rand(s+1)-.5f)*(31+56*age);
                    float dy=age*age*17-age*(1-age)*(47+91*Rand(s+4));
                    float size=z*(.66f+Rand(s+13)*1.65f);
                    r.FillGlow(p.X+z*dx,p.Y+z*dy,1.5f*size,2*size,1,.49f,.05f,glow*Ease(1-age),7);
                }
                r.EndAdditive();
            }
        }
        if(Settings.Caldera)
        {
            V p=origin+(Cone-new V(0,86))*z;
            r.BeginAdditive();
            r.FillGlow(p.X,p.Y,131*z,49*z,1,.19f,.018f,glow*(fixedLight?.17f:.17f+.057f*Sin(2.4f*time)));
            for(int i=0;i<quality.ParticleCount(36);i++)
            {
                float age=time*(.35f+Rand(i+117)*.66f)+Rand(i+31);
                age-=Floor(age);
                float dx=(Rand(seed+i)-.5f)*169+age*17+6*Sin(9*age+i);
                float dy=-(28+69*Rand(i+631))*age;
                r.FillGlow(p.X+dx*z,p.Y+dy*z,z*1.52f,z*2.84f,1,.37f,.025f,glow*4*age*(1-age),7);
            }
            r.EndAdditive();
        }
        if(ash<=0 || !Settings.Sulphur && !Settings.Caldera)return;
        vapour??=Ra2Game.VapourPatch(1);
        for(int i=-1;i<YellowSites.Length;i++)
        {
            if(i<0?!Settings.Caldera:!Settings.Sulphur)continue;
            V p=i<0?Cone-new V(38,106):YellowSites[i]-new V(0,32);
            int wisps=quality.WeatherCount(i<0?14:7);
            for(int j=0;j<wisps;j++)
            {
                float t=time*(i<0?.24f:.37f)+(float)j/wisps+Rand(i+132);
                t-=Floor(t);
                var a=origin+(p+new V(t*24+7*Sin(t*7+i),-t*(i<0?145:67)))*z;
                float s=z*(i<0?38:14)*(.43f+t*1.59f);
                float opacity=Sat(ash*4*t*(1-t)*(i<0?1.75f:1.53f)/wisps);
                r.Draw(vapour,a.X-s,a.Y-s,2*s,2*s,opacity);
            }
        }
    }

    // No extra video-memory copy during normal play. A non-shader device
    // receives the same masked channel, not an opaque rectangle of lava.
    byte[] BakeFallback()
    {
        var small=new CalderaLandscape(Settings,GraphicsQuality.Resolve(QualityLevel.VeryLow,0,1,1),seed,Anchor,glow);
        return small.Bake(Ra2Game.WaveTrain.DefaultCrustShare).MagmaAtlas;
    }

    sealed class FallbackSea:IDisposable
    {
        const int W=Width/2,H=Height/2;
        readonly byte[] pixels=new byte[W*H*4],flow;
        readonly Texture surface;
        int tick=-1;
        internal FallbackSea(byte[] atlas)
        {
            flow=VolcanicTerrain.BaseLava(atlas);
            for(int j=0;j<H;j++)
            for(int i=0;i<W;i++)
                pixels[4*(j*W+i)+3]=atlas[((LavaSeaAtlas.Coast+(int)((j+.5f)*255/H+.5f))*256+(int)((i+.5f)*255/W+.5f))*4+1];
            surface=Texture.FromLinearGround(W,H,pixels);
        }
        internal void Draw(SpriteRenderer r,Vector4 rect,float time,V drift)
        {
            int frame=(int)(12*time);
            if(frame!=tick)
            {
                tick=frame;
                int w=VolcanicTerrain.BaseWidth,h=VolcanicTerrain.BaseHeight;
                int u=(int)(time*drift.X)%w,v=(int)(time*drift.Y)%h;
                for(int j=0;j<H;j++)
                for(int i=0;i<W;i++)
                {
                    int p=(j*W+i)*4;
                    if(pixels[p+3]==0)continue;
                    int q=((j*4+h-v)%h*w+(i*2+w-u)%w)*4;
                    pixels[p]=flow[q];pixels[p+1]=flow[q+1];pixels[p+2]=flow[q+2];
                }
                surface.RefreshSurface(pixels);
            }
            r.Draw(surface,rect.X,rect.Y,rect.Z,rect.W);
        }
        public void Dispose()=>surface.Dispose();
    }
}
#endif
