#if NEX_BETA
using System;
using System.IO;
using System.Numerics;
using Nex.Engine;
using static System.MathF;
using static Nex.App.OrbitalArt;

namespace Nex.App;

// The surface, cloud deck, night lights and campaign markers share one geographic frame.
// Coordinates are east-positive and the central meridian of both maps is Greenwich / 0°.
internal sealed class CommandGlobe
{
    private const int Cols=192,Rows=96,Stride=Cols+1,Count=Stride*(Rows+1);
    private readonly Vector3[] points=new Vector3[Count];
    private readonly float[] xy=new float[2*Count], uv=new float[2*Count], front=new float[Count];
    private readonly uint[] light=new uint[Count], air=new uint[Count], night=new uint[Count], vapor=new uint[Count];
    private readonly int[] faces=new int[Rows*Cols*6];
    private readonly float[] wind=new float[2*Count];
    internal static readonly CommandGlobe Shared=new();
    private static readonly Vector3 Sun=Vector3.Normalize(new(-.65f,.48f,.64f));
    private readonly Lazy<Texture?> earth=new(()=>Load("earth"));
    private readonly Lazy<Texture?> moon=new(()=>Load("moon"));
    private readonly Lazy<Texture?> distantMoon=new(()=>Load("moon-distant"));
    private readonly Lazy<Texture?> clouds=new(()=>Load("clouds"));
    private readonly Lazy<Texture?> cities=new(()=>Load("lights"));

    private CommandGlobe()
    {
        for(int j=0,k=0;j<=Rows;j++)
        for(int i=0;i<=Cols;i++,k++)
        {
            float u=i/(float)Cols,v=j/(float)Rows;
            points[k]=Geo(u*360-180,90-v*180);
            uv[k*2]=u;uv[k*2+1]=v;
        }
    }

    internal static Vector3 Geo(float lon,float lat)
    {
        lon*=Rad;lat*=Rad;
        return new(Sin(lon)*Cos(lat),Sin(lat),Cos(lon)*Cos(lat));
    }
    internal static Matrix4x4 Basis(float lon,float lat) =>
        Matrix4x4.CreateRotationY(-lon*Rad)*Matrix4x4.CreateRotationX(lat*Rad);
    private static byte B(float f)=>(byte)Math.Clamp(f,0,255);
    private static uint Pack(float r,float g,float b,float a=255)=>
        (uint)B(r)|(uint)B(g)<<8|(uint)B(b)<<16|(uint)B(a)<<24;

    private static Texture? Load(string name)
    {
        try
        {
            var image=PngDecoder.Decode(Path.Combine(AppContext.BaseDirectory,"Assets","Interface","Orbit",name+".png"));
            var p=image.Rgba;
            if(name=="clouds")
            {
                // MODIS cloud brightness encodes coverage. Keep RGB white for straight-alpha sampling.
                for(int i=0;i<p.Length;i+=4)
                {
                    p[i+3]=B(p[i]*1.19f);
                    p[i]=p[i+1]=p[i+2]=255;
                }
                return Texture.FromTiledPixels(image.Width,image.Height,p);
            }
            if(name=="lights")
            {
                // Isolate the emissive part of the DMSP composite from its dark base map.
                for(int i=0;i<p.Length;i+=4)
                {
                    float c=Max(0,(p[i]-33)*1.45f);
                    p[i]=B(c);p[i+1]=B(c*.81f);p[i+2]=B(c*.52f);
                }
            }
            return Texture.FromLinearPixels(image.Width,image.Height,p);
        }
        catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            // Missing optional layers leave the corresponding surface and interactive markers intact.
            if(name is "clouds" or "lights" or "moon-distant")return null;
            return Texture.FromPixels(1,1,name=="earth"?[18,38,68,255]:[171,169,164,255]);
        }
    }

    internal void Draw(OpsCanvas g,float x,float y,float r,float lon,float lat,float time,bool lunar=false)
    {
        if(r<1)return;
        var basis=Basis(lon,lat);
        float opacity=ConsoleProfile.Active.CloudOpacity;
        float drift=time*ConsoleProfile.Active.CloudDrift/360;
        drift-=Floor(drift);
        for(int i=0;i<Count;i++)
        {
            var n=Vector3.TransformNormal(points[i],basis);
            float z=n.Z;
            front[i]=z;
            xy[i*2]=(x+n.X*r)*g.S;xy[i*2+1]=(y-n.Y*r)*g.S;
            float dot=Vector3.Dot(n,Sun);
            float day=Sqrt(Sat(dot*1.24f+.025f));
            float l=lunar?13+242*day:16+218*day;
            light[i]=Pack(l,l,l);
            if(lunar)continue;
            night[i]=Pack(255,255,255,238*Smooth((.16f-dot)*5));
            vapor[i]=Pack(l,l,l+5,opacity*255);
            wind[2*i]=uv[2*i]+drift;
            wind[2*i+1]=uv[2*i+1];
            float rim=1-Sat(z);
            float scatter=Smooth((dot+.19f)*2.6f);
            float haze=(.095f+.24f*rim*rim+.65f*Pow(rim,6))*scatter;
            air[i]=Pack(42+101*rim*rim,115+78*rim,241,255*haze);
        }
        int k=0;
        for(int j=0;j<Rows;j++)
        for(int i=0;i<Cols;i++)
        {
            int p=j*Stride+i;
            if(front[p]<0&&front[p+1]<0&&front[p+Stride]<0&&front[p+Stride+1]<0)continue;
            faces[k++]=p;faces[k++]=p+1;faces[k++]=p+Stride;
            faces[k++]=p+1;faces[k++]=p+Stride+1;faces[k++]=p+Stride;
        }
        var surface=lunar?(r*g.S<148?distantMoon.Value??moon.Value:moon.Value):earth.Value;
        g.R.DrawColoredMesh(xy,light,faces,k,surface,uv);
        if(lunar)return;
        if(cities.Value is {} lit)
        {
            g.R.BeginAdditive();
            g.R.DrawColoredMesh(xy,night,faces,k,lit,uv);
            g.R.EndAdditive();
        }
        if(opacity>0&&clouds.Value is {} deck)g.R.DrawColoredMesh(xy,vapor,faces,k,deck,wind);
        g.R.BeginAdditive();
        g.R.DrawColoredMesh(xy,air,faces,k);
        Limb(g,x,y,r);
        g.R.EndAdditive();
    }

    // A thin atmosphere only along the sunlit edge, fading exponentially into space.
    private void Limb(OpsCanvas g,float x,float y,float r)
    {
        const int sides=188,layers=9;
        int k=0;
        for(int i=0;i<=sides;i++)
        {
            float a=Tau*i/sides,dx=Cos(a),dy=Sin(a);
            float sun=Smooth((dx*Sun.X-dy*Sun.Y+.17f)*1.9f);
            for(int j=0;j<=layers;j++)
            {
                int p=i*(layers+1)+j;
                float h=j/(float)layers;
                float radius=r*(.999f+.091f*h*h);
                xy[p*2]=(x+radius*dx)*g.S;xy[p*2+1]=(y+radius*dy)*g.S;
                air[p]=Pack(94-81*h,167-106*h,255,205*sun*Exp(-h*6.6f));
                if(i==sides||j==layers)continue;
                int q=p+layers+1;
                faces[k++]=p;faces[k++]=q;faces[k++]=q+1;
                faces[k++]=p;faces[k++]=q+1;faces[k++]=p+1;
            }
        }
        g.R.DrawColoredMesh(xy,air,faces,k);
    }
}
#endif
