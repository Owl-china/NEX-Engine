#if NEX_BETA
using System;
using System.IO;
using System.Numerics;
using Nex.Engine;
using Nex.Engine.Formats;
using static Nex.App.OrbitalArt;
using static System.MathF;

namespace Nex.App;

// The HDR sky, solar passes and looping OreoFX sequence are prepared offline.
// Each resource is uploaded once. There are no per-frame texture conversions.
internal static class CelestialTextures
{
    private static readonly Lazy<Texture?> sky=new(()=>Load("milkyway",4096,2048));
    private static readonly Lazy<Texture?> photosphere=new(()=>Load("sun-hmi",2048,1024));
    private static readonly Lazy<Texture?> emission=new(()=>Load("corona",1024,1024));
    private const int Columns=8,Tile=256,Frames=Columns*Columns;
    private static readonly Lazy<Texture?> plasma=new(()=>Load("sun-oreo",Columns*Tile,Columns*Tile));
    private static readonly Lazy<Texture?> glare=new(()=>Load("solar-bloom",512,512));

    private static Texture? Load(string layer,int w,int h)
    {
        string path=Path.Combine(AppContext.BaseDirectory,"Assets","Interface","Orbit",layer+".dds");
        if(!File.Exists(path))return null;
        try
        {
            var data=new Bc7Dds(File.ReadAllBytes(path));
            if(data.Width!=w||data.Height!=h||data.Levels!=BitOperations.Log2((uint)w)+1)return null;
            if(Bc7Dds.Enabled)return Texture.FromLinearBc7(data);
            var texels=data.DecodeColor();
            return Texture.FromLinearPixels(w,h,texels.Rgba);
        }
        catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static void DrawSky(OpsCanvas g,Vector2 center,Vector2 shift=default)
    {
        if(sky.Value is not {} field)return;
        float height=Max(g.H,g.W*.5f)*1.025f;
        float width=height*2;
        float left=(g.W-width)*.5f+Math.Clamp((center.X-g.W*.5f)*.021f,-g.W*.01f,g.W*.01f);
        float top=(g.H-height)*.5f;
        left=Math.Clamp(left+shift.X,g.W-width,0);
        top=Math.Clamp(top+shift.Y,g.H-height,0);
        g.R.Draw(field,left*g.S,top*g.S,width*g.S,height*g.S,ConsoleProfile.Active.SkyExposure);
    }

    private static readonly float[] xy=new float[8];
    private static readonly uint[] tint=new uint[4];
    private static readonly int[] index=[0,1,2,0,2,3];
    private static readonly float[] natural=[0,0,.5f,0,.5f,1,0,1],neutral=[.5f,0,1,0,1,1,.5f,1];

    private static void Pass(OpsCanvas g,Texture texture,OrbitMotion.Solar star,float extent,
        float alpha,float[]? uv=null,float exposure=1)
    {
        if(alpha<=.001f)return;
        float r=star.Radius*extent*g.S,x=star.Center.X*g.S,y=star.Center.Y*g.S;
        if(uv==null){g.R.Draw(texture,x-r,y-r,2*r,2*r,alpha);return;}
        xy[0]=xy[6]=x-r;xy[2]=xy[4]=x+r;
        xy[1]=xy[3]=y-r;xy[5]=xy[7]=y+r;
        uint color=(uint)Round(255*exposure)*0x010101u | ((uint)Round(255*Sat(alpha))<<24);
        Array.Fill(tint,color);
        g.R.DrawColoredMesh(xy,tint,index,index.Length,texture,uv);
    }

    internal static (int First,int Next,float Mix) CoronaFrames(float phase,float seconds)
    {
        float cycle=phase/seconds;
        float frame=(cycle-Floor(cycle))*Frames;
        int i=(int)frame;
        return (i%Frames,(i+1)%Frames,frame-i);
    }

    private static void Corona(OpsCanvas g,Texture sheet,OrbitMotion.Solar star,float power,float phase)
    {
        float r=star.Radius*2.5f*g.S,x=star.Center.X*g.S-r,y=star.Center.Y*g.S-r;
        var (first,next,mix)=CoronaFrames(phase,ConsoleProfile.Active.CoronaSeconds);
        void Frame(int id,float light)
        {
            if(light<=.001f)return;
            g.R.DrawRegion(sheet,id%Columns*Tile,id/Columns*Tile,Tile,Tile,x,y,2*r,2*r,light);
        }
        g.R.BeginAdditive();
        Frame(first,power*(1-mix));
        Frame(next,power*mix);
        g.R.EndAdditive();
    }

    internal static void DrawSun(OpsCanvas g,OrbitMotion.Solar star,float opacity,float phase)
    {
        var profile=ConsoleProfile.Active;
        float glow=profile.SunGlow*opacity;
        var sheet=glow>0&&profile.CoronaIntensity>0?plasma.Value:null;
        if(glow>0&&emission.Value is {} corona)
        {
            g.R.BeginAdditive();
            Pass(g,corona,star,2.65f,glow*(sheet==null?1:1-.78f*profile.CoronaIntensity));
            g.R.EndAdditive();
        }
        if(photosphere.Value is {} solar)
        {
            // Co-registered luminance and colour. Exposure controls emitted light,
            // never the opacity of the opaque disk against the background stars.
            float sat=profile.SunSaturation;
            float chroma=opacity*sat;
            float grey=chroma<1?(opacity-chroma)/(1-chroma):0;
            Pass(g,solar,star,1.25f,grey,neutral,profile.SolarExposure);
            Pass(g,solar,star,1.25f,chroma,natural,profile.SolarExposure);
        }
        else g.Dot(star.Center.X,star.Center.Y,star.Radius,(255,234,203),opacity);
        // The inner edge extends just onto the photosphere. Draw before either
        // foreground body so the world silhouettes also occlude the moving gas.
        if(sheet!=null)Corona(g,sheet,star,Min(1,profile.SunGlow*2.5f)*profile.CoronaIntensity*opacity,phase);
    }

    // Scatter is an optical effect on the camera. The opaque bodies occult the
    // source before the remaining glare is added, so no flare shines through Earth.
    internal static float Transmission(OrbitMotion.Solar star,Vector2 body,float r)
    {
        return r<1?1:DiscCoverage.Uncovered(Vector2.Distance(star.Center,body),star.Radius,r);
    }

    internal static void DrawScatter(OpsCanvas g,OrbitMotion.Solar star,float opacity,
        Vector2 earth,float radius,Vector2 moon,float lunarRadius)
    {
        if(!star.Visible||opacity<.001f||g.Labels!=null||glare.Value is not {} bloom)return;
        float power=ConsoleProfile.Active.SunGlow*opacity*
            Transmission(star,earth,radius)*Transmission(star,moon,lunarRadius);
        if(power<.001f)return;
        g.R.BeginAdditive();
        Pass(g,bloom,star,7,power*.77f);
        g.R.EndAdditive();
    }
}
#endif
