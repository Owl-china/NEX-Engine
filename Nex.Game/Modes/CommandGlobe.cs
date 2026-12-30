#if NEX_BETA
using System;
using System.IO;
using System.Numerics;
using Nex.Engine;
using Nex.Engine.Formats;
using static System.MathF;
using static Nex.App.OrbitalArt;

namespace Nex.App;

// A geographic sphere, east-positive, with 0° at the center of the equirectangular maps.
// The point projected by the camera is also the point used for campaign picking.
internal sealed class CommandGlobe
{
    private static readonly Vector3 Sun=Vector3.Normalize(new(-.65f,.48f,.64f));
    internal static readonly CommandGlobe Shared=new();
    private readonly Lazy<Texture?> earth=new(()=>Load("earth"));
    private readonly Lazy<Texture?> moon=new(()=>Load("moon"));
    private readonly Lazy<Texture?> clouds=new(()=>Load("clouds"));
    private readonly Lazy<Texture?> cities=new(()=>Load("lights"));

    // Cache each view independently. A static moon and a parked campaign globe only need
    // the already projected mesh. The small disk never needs the full close-up tessellation.
    private readonly Mesh globe=new(144),satellite=new(64),close=new(176);
    private readonly Atmosphere horizon=new();

    internal static Vector3 Geo(float lon,float lat)
    {
        lon*=Rad;lat*=Rad;
        return new(Sin(lon)*Cos(lat),Sin(lat),Cos(lon)*Cos(lat));
    }
    internal static Matrix4x4 Basis(float lon,float lat) =>
        Matrix4x4.CreateRotationY(-lon*Rad)*Matrix4x4.CreateRotationX(lat*Rad);
    internal readonly record struct SurfacePick(Vector3 Position,float Longitude,float Latitude);
    // Invert the same orthographic transform used for rendering. The positive square
    // root picks the visible hemisphere, including the limb but excluding empty space.
    internal static SurfacePick? Unproject(float dx,float dy,float radius,float lon,float lat)
    {
        if(radius<=0)return null;
        float u=dx/radius,v=-dy/radius,d=u*u+v*v;
        if(!(d<=1))return null;
        var world=Vector3.TransformNormal(new Vector3(u,v,Sqrt(1-d)),Matrix4x4.Transpose(Basis(lon,lat)));
        return new SurfacePick(world,lon,lat);
    }
    private static byte B(float f)=>(byte)Math.Clamp(f,0,255);
    private static uint Pack(float r,float g,float b,float a=255)=>
        (uint)B(r)|(uint)B(g)<<8|(uint)B(b)<<16|(uint)B(a)<<24;

    internal static Bc7Dds? Material(string path,bool surface) =>
        surface ? Bc7Dds.ForPng(path,4096,2048,13) : Bc7Dds.ForPng(path,2048,1024,12);

    private static Texture? Load(string name)
    {
        string path=Path.Combine(AppContext.BaseDirectory,"Assets","Interface","Orbit",name+".png");
        // Mips are precomputed, including the cloud coverage and night emission masks.
        if(Material(path,name is "earth" or "moon") is {} dds)
            return name=="clouds" ? Texture.FromBc7(dds,true) : Texture.FromLinearBc7(dds);
        try
        {
            var image=PngDecoder.Decode(path);
            var p=image.Rgba;
            if(name=="clouds")
            {
                for(int i=0;i<p.Length;i+=4)
                {
                    p[i+3]=B(p[i]*1.19f);
                    p[i]=p[i+1]=p[i+2]=255;
                }
                return Texture.FromTiledPixels(image.Width,image.Height,p);
            }
            if(name=="lights")
            {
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
            if(name is "clouds" or "lights")return null;
            return Texture.FromPixels(1,1,name=="earth"?[18,38,68,255]:[171,169,164,255]);
        }
    }

    internal void Draw(OpsCanvas g,float x,float y,float r,float lon,float lat,float time,bool lunar=false)
    {
        float radius=r*g.S;
        if(radius<1||x+r<0||x-r>g.W||y+r<0||y-r>g.H)return;
        var mesh=lunar&&radius<160?satellite:radius>430?close:globe;
        mesh.Project(x*g.S,y*g.S,radius,lon,lat,lunar);
        mesh.Submit(g.R,lunar?moon.Value:earth.Value);
        if(lunar)return;
        mesh.Decorate(g.R,cities.Value,ConsoleProfile.Active.CloudOpacity>0?clouds.Value:null,time);
        horizon.Draw(g.R,x*g.S,y*g.S,radius);
    }

    private sealed class Mesh
    {
        private readonly int cols,rows,stride;
        private readonly Vector3[] points;
        private readonly float[] xy,uv,wind,front;
        private readonly uint[] light,air,night,vapor;
        private readonly int[] faces;
        private int count;
        private (float X,float Y,float R,float Lon,float Lat,bool Lunar) camera;
        private float previousWind=float.NaN;
        internal Mesh(int columns)
        {
            cols=columns;rows=columns/2;stride=cols+1;
            int n=stride*(rows+1);
            points=new Vector3[n];front=new float[n];
            xy=new float[n*2];uv=new float[n*2];wind=new float[n*2];
            light=new uint[n];air=new uint[n];night=new uint[n];vapor=new uint[n];
            faces=new int[rows*cols*6];
            for(int j=0,k=0;j<=rows;j++)
            for(int i=0;i<=cols;i++,k++)
            {
                float u=i/(float)cols,v=j/(float)rows;
                points[k]=Geo(u*360-180,90-v*180);
                uv[2*k]=u;uv[2*k+1]=wind[2*k+1]=v;
            }
        }
        internal void Project(float x,float y,float r,float lon,float lat,bool lunar)
        {
            var key=(x,y,r,lon,lat,lunar);
            if(key==camera)return;
            camera=key;
            var basis=Basis(lon,lat);
            float opacity=ConsoleProfile.Active.CloudOpacity*255;
            for(int i=0;i<points.Length;i++)
            {
                var n=Vector3.TransformNormal(points[i],basis);
                front[i]=n.Z;
                xy[i*2]=x+n.X*r;xy[i*2+1]=y-n.Y*r;
                // Back-facing vertices beyond a single cell cannot contribute to a limb triangle.
                if(n.Z < -9f/cols)continue;
                float dot=Vector3.Dot(n,Sun);
                float day=Sqrt(Sat(dot*1.24f+.025f));
                float l=lunar?13+242*day:15+239*day;
                light[i]=Pack(l,l,l);
                if(lunar)continue;
                night[i]=0x00ffffff|((uint)B(238*Smooth((.16f-dot)*5))<<24);
                vapor[i]=Pack(l,l,l+5,opacity);
                float rim=1-Sat(n.Z),r2=rim*rim;
                float haze=(.107f+.24f*r2+.65f*r2*r2*r2)*Smooth((dot+.19f)*2.6f);
                air[i]=Pack(42+101*r2,115+78*rim,241,255*haze);
            }
            int k=0;
            for(int j=0;j<rows;j++)
            for(int i=0;i<cols;i++)
            {
                int p=j*stride+i;
                if(front[p]<0&&front[p+1]<0&&front[p+stride]<0&&front[p+stride+1]<0)continue;
                faces[k++]=p;faces[k++]=p+1;faces[k++]=p+stride;
                faces[k++]=p+1;faces[k++]=p+stride+1;faces[k++]=p+stride;
            }
            count=k;
        }
        internal void Submit(SpriteRenderer renderer,Texture? surface)=>
            renderer.DrawColoredMesh(xy,light,faces,count,surface,uv);
        internal void Decorate(SpriteRenderer renderer,Texture? lit,Texture? deck,float time)
        {
            if(lit!=null)
            {
                renderer.BeginAdditive();
                renderer.DrawColoredMesh(xy,night,faces,count,lit,uv);
                renderer.EndAdditive();
            }
            if(deck!=null)
            {
                float drift=time*ConsoleProfile.Active.CloudDrift/360;
                drift-=Floor(drift);
                if(previousWind!=drift)
                {
                    previousWind=drift;
                    for(int i=0;i<uv.Length;i+=2)wind[i]=uv[i]+drift;
                }
                renderer.DrawColoredMesh(xy,vapor,faces,count,deck,wind);
            }
            renderer.BeginAdditive();
            renderer.DrawColoredMesh(xy,air,faces,count);
            renderer.EndAdditive();
        }
    }

    private sealed class Atmosphere
    {
        private const int Sides=188,Layers=9,Count=(Sides+1)*(Layers+1);
        private readonly float[] unit=new float[Count*2],xy=new float[Count*2];
        private readonly uint[] air=new uint[Count];
        private readonly int[] faces=new int[Sides*Layers*6];
        private (float,float,float) last;
        internal Atmosphere()
        {
            int k=0;
            for(int i=0;i<=Sides;i++)
            {
                float a=Tau*i/Sides,dx=Cos(a),dy=Sin(a);
                float sun=Smooth((dx*Sun.X-dy*Sun.Y+.17f)*1.9f);
                for(int j=0;j<=Layers;j++)
                {
                    int p=i*(Layers+1)+j;
                    float h=j/(float)Layers,scale=.999f+.091f*h*h;
                    unit[p*2]=scale*dx;unit[p*2+1]=scale*dy;
                    air[p]=Pack(94-81*h,167-106*h,255,205*sun*Exp(-h*6.6f));
                    if(i==Sides||j==Layers)continue;
                    int q=p+Layers+1;
                    faces[k++]=p;faces[k++]=q;faces[k++]=q+1;
                    faces[k++]=p;faces[k++]=q+1;faces[k++]=p+1;
                }
            }
        }
        internal void Draw(SpriteRenderer renderer,float x,float y,float r)
        {
            if(last!=(x,y,r))
            {
                last=(x,y,r);
                for(int i=0;i<xy.Length;i+=2){xy[i]=x+r*unit[i];xy[i+1]=y+r*unit[i+1];}
            }
            renderer.BeginAdditive();
            renderer.DrawColoredMesh(xy,air,faces,faces.Length);
            renderer.EndAdditive();
        }
    }
}
#endif
