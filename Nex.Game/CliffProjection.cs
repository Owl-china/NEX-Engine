#if NEX_BETA
using System;
using System.Buffers.Binary;
using System.IO;
using System.Numerics;
using Nex.Engine;
using static System.MathF;

namespace Nex.App;

// Immutable pair of camera-space charts from tools/CliffSurvey. Colour and
// depth share one projection. Missing either chart selects the previous mesh.
internal sealed class CliffProjection
{
    internal const int Width=2048,Height=1024;
    readonly byte[] pigments,profile;
    readonly int w,h,scale;
    internal int Bytes=>pigments.Length+profile.Length;

    // The baker emits 8-bit RGB + RGBA. Validate the size and channels
    // before decoding. A missing alpha channel would destroy curvature.
    static DecodedImage Decode(string path,byte channels)
    {
        using var stream=File.OpenRead(path);
        if(stream.Length is <57 or >Width*Height*5)throw new InvalidDataException("chart length");
        byte[] png=new byte[(int)stream.Length];
        stream.ReadExactly(png);
        if(!png.AsSpan(12,4).SequenceEqual("IHDR"u8) ||
            BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16))!=Width ||
            BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20))!=Height ||
            png[24]!=8 || png[25]!=channels || !png.AsSpan(png.Length-8,4).SequenceEqual("IEND"u8))
            throw new InvalidDataException("chart format");
        return PngDecoder.Decode(png);
    }

    internal static CliffProjection? Load(string folder,string name,GraphicsQuality quality)
    {
        string albedo=Path.Combine(folder,name+"_Color.dds"),relief=Path.Combine(folder,name+"_Profile.png");
        if(!File.Exists(albedo) || !File.Exists(relief))return null;
        try
        {
            var a=Nex.Engine.Formats.Bc7Dds.Panel(albedo,Width,Height);
            var b=Decode(relief,6);
            if(a.Width!=Width || a.Height!=Height || b.Width!=Width || b.Height!=Height ||
                a.Rgba.Length!=Width*Height*4 || b.Rgba.Length!=a.Rgba.Length)return null;
            return new(a.Rgba,b.Rgba,quality.TerrainFactor==1);
        }
        catch(Exception e) when(e is IOException or InvalidDataException or ArgumentException
            or NotSupportedException or IndexOutOfRangeException or UnauthorizedAccessException or OverflowException)
        {
            Console.WriteLine($"CliffProjection {name} {e.Message}");
            return null;
        }
    }

    CliffProjection(byte[] color,byte[] form,bool half)
    {
        scale=half?2:4;
        w=half?Width/2:Width;h=half?Height/2:Height;
        static byte[] Reduce(byte[] data)
        {
            var result=new byte[Width*Height];
            for(int y=0,k=0;y<Height;y+=2)
            for(int x=0;x<Width;x+=2)
            {
                int p=4*(y*Width+x),q=p+4*Width;
                for(int i=0;i<4;i++)result[k++]=(byte)((data[p+i]+data[p+4+i]+data[q+i]+data[q+4+i]+2)/4);
            }
            return result;
        }
        pigments=half?Reduce(color):color;
        profile=half?Reduce(form):form;
    }

    readonly struct Footprint
    {
        readonly int a,b,c,d;
        readonly float s,t;
        internal Footprint(Vector2 uv,int scale,int w,int h)
        {
            float offset=scale==2?.25f:0;
            float x=uv.X*scale-offset,y=uv.Y*scale-offset;
            int i=(int)Floor(x),j=(int)Floor(y);
            s=x-i;t=y-j;
            int l=4*(i&(w-1)),r=4*((i+1)&(w-1));
            int u=4*w*(j&(h-1)),v=4*w*((j+1)&(h-1));
            a=u+l;b=u+r;c=v+l;d=v+r;
        }
        static Vector4 Texel(byte[] bytes,int i)=>new(bytes[i],bytes[i+1],bytes[i+2],bytes[i+3]);
        internal Vector4 Read(byte[] data)=>
            Vector4.Lerp(Vector4.Lerp(Texel(data,a),Texel(data,b),s),
                Vector4.Lerp(Texel(data,c),Texel(data,d),s),t);
        internal float Depth(byte[] data)=>float.Lerp(float.Lerp(data[a],data[b],s),
            float.Lerp(data[c],data[d],s),t)*(20f/255);
    }
    internal float Depth(Vector2 uv)=>new Footprint(uv,scale,w,h).Depth(profile);
    internal Vector4 Sample(Vector2 uv,out Vector3 albedo)
    {
        var at=new Footprint(uv,scale,w,h);
        var color=at.Read(pigments);albedo=new(color.X,color.Y,color.Z);
        var p=at.Read(profile);
        return new(p.X*(20f/255),p.Y/255,p.Z/255,(p.W-128)/127);
    }
}

internal sealed partial class CliffSurface
{
    // One chart per climate for this scene, sampled at a fixed world scale.
    // Neither the view origin nor the cache level participates in the warp.
    readonly CliffProjection? sandstone,alpine,serac,temperate;
    CliffProjection? Survey(int kind)=>kind==0?sandstone:kind==1?alpine:kind==2?serac:temperate;

    // At composition time only field.X is a signed distance. W has already
    // been reused for the arch pool. A thin ledge has nearby positive depth
    // even if this pixel itself lies just outside the TMP silhouette.
    internal static float LedgeSupport(ReadOnlySpan<Vector4> field,int k,int stride)
    {
        int d=3*stride;
        float support=Max(field[k].X,Max(Max(field[k+4*stride].X,field[k-4*stride].X),
            Max(field[k-4].X,field[k+4].X)));
        support=Max(support,Max(Max(field[k-d-3].X,field[k-d+3].X),
            Max(field[k+d-3].X,field[k+d+3].X)));
        return S(-.78f,.60f,support);
    }

    static Vector2 SurveyCoord(int kind,float x,float y,float macro,float wash,float chip)
    {
        float strike=N(.0048f*x,.0068f*y,247);
        float dip=N(.0074f*x,.0057f*y,846);
        float u=.88f*x+(kind==2?.094f:.081f)*y+19f*strike+1.38f*macro+.46f*wash+.12f*chip;
        float v=.86f*y+(kind==0?.049f:kind==1?-.119f:-.066f)*x+13f*dip+1.33f*macro+.42f*wash+.13f*chip;
        return new(u,v);
    }

    // Colour is in display space, as are the existing ground and object passes.
    // The 4 channels are projected depth, incident light, shadow/AO and curvature.
    Vector3 SurveyFace(int kind,Vector3 color,Vector4 shape,float rim,float lee,float aspect,
        float wash,float chip,float grit,float shadow,float ao,float wet)
    {
        bool snow=kind==1,ice=kind==2;
        float light=shape.Y,shade=shape.Z,powder=snow?S(137,192,color.X):0;
        float height=Sat((shape.X-2)*.078f);
        float profile=shape.W*art.Definition*(art.Quality.FieldDetail?1:.74f);
        float facing=(ice?.52f:.73f)*(light-.323f)-.48f*shade+.38f*(height-.54f)+
            .11f*aspect+.20f*profile-.15f*shadow-.16f*ao;
        float grains=(.043f*chip+.074f*grit+.038f*wash)*(ice?.69f:1);
        float brightness=1+art.Shade*facing*(1-.51f*powder)+grains;
        var rock=color*Max(.29f,brightness);
        if(ice)
        {
            float fissure=1-S(50,170,color.X);
            rock+=new Vector3(1,17,27)*(shade+.65f*fissure);
            float crest=S(.38f,.84f,rim+.22f*wash+.085f*chip+.08f*profile);
            float crust=crest*(1-.87f*fissure);
            float glint=S(.21f,.75f,profile+.20f*chip)*S(.34f,.88f,light);
            rock+=new Vector3(34,32,27)*glint;
            rock=Mix(rock,rock*new Vector3(.65f,.82f,.91f)+new Vector3(0,4,9),
                S(.23f,.97f,lee-.18f*wash+.15f*chip)*(.66f+.34f*fissure));
            rock=Mix(rock,new Vector3(197,219,232)*(1+grains+.11f*(light-.5f)),crust);
        }
        else if(snow)
        {
            // A continuous snow lip at the top and isolated runnels at the foot.
            float cover=S(.43f,.78f,.90f*rim+.37f*lee+.21f*wash+.13f*chip+.049f*grit);
            var drift=new Vector3(193,209,222)*(1+.08f*wash+.032f*grit-.12f*shadow);
            rock=Mix(rock,drift,cover*(1-.36f*powder));
            rock+=new Vector3(3,7,12)*shade;
        }
        else if(kind==0)
        {
            // The overhang shades the band below it. Use the projected
            // bevel instead of a new set of stripes in screen space.
            rock*=1+art.Shade*(.096f*profile+.085f*(light-.46f)-.042f*shade);
            float dust=Sat(.25f*rim+.24f*lee+.08f*wash)*(1-wet);
            rock=Mix(rock,new Vector3(197,154,101)*(.87f+.25f*light+grains),dust);
            rock+=new Vector3(8,6,5)*shade;
        }
        rock*=1-.26f*wet;
        float peak=Max(rock.X,Max(rock.Y,rock.Z));
        if(peak>218)
        {
            float over=peak-218;
            rock*=(218+over/(1+over/38))/peak;
        }
        return rock;
    }
}
#endif
