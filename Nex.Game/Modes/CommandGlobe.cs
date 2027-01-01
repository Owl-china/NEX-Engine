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
    private readonly record struct MaterialSet(Texture Main,Texture Cap);
    internal static readonly CommandGlobe Shared=new();
    private readonly Lazy<MaterialSet?> earth=new(()=>Load("earth"));
    private readonly Lazy<MaterialSet?> moon=new(()=>Load("moon"));
    private readonly Lazy<MaterialSet?> clouds=new(()=>Load("clouds"));
    private readonly Lazy<MaterialSet?> cities=new(()=>Load("lights"));

    // Integer rings at 55 and 75 degrees in each mesh. Reuse projected faces
    // on a parked globe even as the cloud field keeps rotating.
    private readonly Mesh globe=new(144),satellite=new(72),close=new(216);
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
    // Also suppress the menu fill in the umbra. The silhouette remains opaque.
    internal static float LunarBrightness(float day,Vector3 normal,OrbitalShadow shadow)=>
        (16+239*day)*shadow.Transmission(normal);

    private static byte B(float f)=>(byte)Math.Clamp(f,0,255);
    private static uint Pack(float r,float g,float b,float a=255)=>
        (uint)B(r)|(uint)B(g)<<8|(uint)B(b)<<16|(uint)B(a)<<24;

    internal static Bc7Dds? Material(string path,bool surface) =>
        surface ? Bc7Dds.ForPng(path,4096,2048,13) : Bc7Dds.ForPng(path,2048,1024,12);

    internal static Bc7Dds? Atlas(string path,int width)=>
        Bc7Dds.ForPng(path,width,width/2,1+BitOperations.Log2((uint)width));

    private static MaterialSet? Load(string name)
    {
        string root=Path.Combine(AppContext.BaseDirectory,"Assets","Interface","Orbit");
        string path=Path.Combine(root,name+".png");
        var main=name=="earth"?Atlas(Path.Combine(root,"earth8k.png"),8192):null;
        main??=Material(path,name is "earth" or "moon");
        int width=name switch{"earth"=>4096,"moon"=>2048,_=>1024};
        var polar=Atlas(Path.Combine(root,name+"-polar.png"),width);
        bool cloud=name=="clouds";
        Texture? surface=main==null?null:cloud?Texture.FromBc7(main,true):Texture.FromLinearBc7(main);
        Texture? cap=polar==null?null:Texture.FromLinearBc7(polar);
        if(surface!=null&&cap!=null)return new(surface,cap);
        try
        {
            // Retain the projection, including in compatibility mode without BC7.
            var image=PngDecoder.Decode(path);
            var p=image.Rgba;
            if(cloud)for(int i=0;i<p.Length;i+=4)
            {
                p[i+3]=B(p[i]*1.19f);
                p[i]=p[i+1]=p[i+2]=255;
            }
            if(name=="lights")for(int i=0;i<p.Length;i+=4)
            {
                float c=Max(0,(p[i]-33)*1.45f);
                p[i]=B(c);p[i+1]=B(c*.81f);p[i+2]=B(c*.52f);
            }
            cap??=Texture.FromLinearPixels(1024,512,PolarMap.Reproject(p,image.Width,image.Height,512));
            surface??=cloud?Texture.FromTiledPixels(image.Width,image.Height,p)
                :Texture.FromLinearPixels(image.Width,image.Height,p);
            return new(surface,cap);
        }
        catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            if(surface==null&&name is ("clouds" or "lights"))return null;
            if(surface!=null&&cap==null&&main!=null)
            {
                // Some asset packs omit all of the PNGs, so sample the source DDS.
                var flat=main.DecodeColor();
                cap=Texture.FromLinearPixels(1024,512,PolarMap.Reproject(flat.Rgba,flat.Width,flat.Height,512));
            }
            surface??=Texture.FromPixels(1,1,name=="earth"?[18,38,68,255]:[171,169,164,255]);
            return new(surface,cap??surface);
        }
    }

    internal void Draw(OpsCanvas g,float x,float y,float r,float lon,float lat,float time,
        bool lunar=false,Vector3? sunlight=null,GlobeWindow window=default,float detail=0,Quaternion? attitude=null,
        OrbitalShadow shadow=default)
    {
        float radius=r*g.S;
        if(radius<1||x+r<0||x-r>g.W||y+r<0||y-r>g.H)return;
        var mesh=lunar&&radius<170?satellite:radius>480?close:globe;
        var sun=sunlight??OrbitMotion.MapLight;
        var config=ConsoleProfile.Active;
        var viewport=window.Scale(g.S);
        float coverage=config.CloudOpacity+(Min(config.CloudOpacity,config.CloseClouds)-config.CloudOpacity)*Sat(detail);
        var basis=attitude is {} q?Matrix4x4.CreateFromQuaternion(q):Basis(lon,lat);
        mesh.Project(x*g.S,y*g.S,radius,basis,viewport);
        mesh.Illuminate(lunar,sun,coverage,detail,shadow);
        if((lunar?moon.Value:earth.Value) is {} surface)mesh.Submit(g.R,surface);
        if(lunar)return;
        mesh.Decorate(g.R,cities.Value,coverage>0?clouds.Value:null,time*config.CloudDrift/360);
        horizon.Draw(g.R,x*g.S,y*g.S,radius,sun,viewport);
    }

    // A material has a rectangular low-latitude image and an independent
    // stereographic cap atlas. No vertex above the blend band needs a regular
    // longitude sample, including the coincident vertices at a pole.
    private sealed class Mesh
    {
        private struct Point
        {
            internal Vector3 Normal;
            internal Vector2 Pixel,Uv,Cap;
            internal float Mix;
            internal int Flag,Id;
        }
        private readonly Vector3[] world,normal;
        private readonly Point[] input;
        private readonly int cols,rows,stride;
        private readonly int[] faces,flatFaces,polarFaces;
        private readonly float[] xy,uv,cap,wind,polarWind,weight;
        private readonly uint[] light,polarLight,air,night,polarNight,vapor,polarVapor;
        private int count,flatCount,capCount,used;
        private (float X,float Y,float R,Matrix4x4 Basis,GlobeWindow Box) camera;
        private (bool Lunar,Vector3 Sun,float Cloud,float Detail,OrbitalShadow Shadow)? illumination;
        private float previousWind=float.NaN;
        internal Mesh(int columns)
        {
            cols=columns;rows=columns/2;stride=cols+1;
            int n=stride*(rows+1);
            input=new Point[n];world=new Vector3[n];
            // Clipped intersections occur along four plane boundaries only.
            int capacity=n+32*(cols+rows);
            normal=new Vector3[capacity];weight=new float[capacity];
            xy=new float[2*capacity];uv=new float[2*capacity];cap=new float[2*capacity];
            wind=new float[2*capacity];polarWind=new float[2*capacity];
            light=new uint[capacity];polarLight=new uint[capacity];air=new uint[capacity];
            vapor=new uint[capacity];polarVapor=new uint[capacity];
            night=new uint[capacity];polarNight=new uint[capacity];
            faces=new int[capacity*6];flatFaces=new int[capacity*6];polarFaces=new int[capacity*6];
            var config=ConsoleProfile.Active;
            for(int j=0,k=0;j<=rows;j++)
            for(int i=0;i<=cols;i++,k++)
            {
                float u=i/(float)cols,v=j/(float)rows,latitude=90-j*180f/rows;
                world[k]=j==0?Vector3.UnitY:j==rows?-Vector3.UnitY:Geo(i*360f/cols-180,latitude);
                input[k].Uv=new(u,v);
                input[k].Cap=PolarMap.Atlas(world[k]);
                input[k].Mix=PolarMap.Weight(latitude,config.PolarStart,config.PolarEnd);
            }
        }

        internal void Project(float x,float y,float r,Matrix4x4 basis,GlobeWindow box)
        {
            var key=(x,y,r,basis,box);
            if(camera==key)return;
            camera=key;illumination=null;previousWind=float.NaN;
            used=count=flatCount=capCount=0;
            bool clip=box!=default && (x-r<box.Left || x+r>box.Right || y-r<box.Top || y+r>box.Bottom);
            for(int i=0;i<world.Length;i++)
            {
                ref var v=ref input[i];
                var n=Vector3.TransformNormal(world[i],basis);
                v.Normal=n;
                v.Pixel=new(x+n.X*r,y-n.Y*r);
                v.Flag=clip?box.Sides(v.Pixel):0;
                v.Id=-1;
            }
            for(int j=0;j<rows;j++)
            for(int i=0;i<cols;i++)
            {
                int a=j*stride+i,b=a+1,d=a+stride,c=d+1;
                ref var p=ref input[a];ref var q=ref input[b];
                ref var u=ref input[c];ref var v=ref input[d];
                if(p.Normal.Z<0&&q.Normal.Z<0&&u.Normal.Z<0&&v.Normal.Z<0)continue;
                if((p.Flag&q.Flag&u.Flag&v.Flag)!=0)continue;
                int mask=p.Flag|q.Flag|u.Flag|v.Flag;
                if(mask!=0){ClipCell(box,mask,p,q,u,v);continue;}
                int aa=Append(ref p),bb=Append(ref q),cc=Append(ref u),dd=Append(ref v);
                Triangle(aa,bb,dd);Triangle(bb,cc,dd);
            }
        }

        private int Append(ref Point v)
        {
            if(v.Id>=0)return v.Id;
            int i=used++,k=2*i;
            xy[k]=v.Pixel.X;xy[k+1]=v.Pixel.Y;normal[i]=v.Normal;
            uv[k]=v.Uv.X;uv[k+1]=v.Uv.Y;
            cap[k]=v.Cap.X;cap[k+1]=v.Cap.Y;
            weight[i]=v.Mix;
            return v.Id=i;
        }

        private void Triangle(int a,int b,int c)
        {
            faces[count++]=a;faces[count++]=b;faces[count++]=c;
            if(weight[a]<1||weight[b]<1||weight[c]<1)
            {
                flatFaces[flatCount++]=a;flatFaces[flatCount++]=b;flatFaces[flatCount++]=c;
            }
            if(weight[a]>0||weight[b]>0||weight[c]>0)
            {
                polarFaces[capCount++]=a;polarFaces[capCount++]=b;polarFaces[capCount++]=c;
            }
        }

        private void ClipCell(GlobeWindow box,int mask,Point a,Point b,Point c,Point d)
        {
            Span<Point> points=stackalloc Point[10];
            Span<Point> next=stackalloc Point[10];
            points[0]=a;points[1]=b;points[2]=c;points[3]=d;
            int n=4;
            for(int side=1;side<=mask;side*=2)
            {
                if((mask&side)==0)continue;
                int k=0;
                Point p=points[n-1];
                float prev=box.Distance(p.Pixel,side);
                for(int j=0;j<n;j++)
                {
                    var q=points[j];
                    float current=box.Distance(q.Pixel,side);
                    if(prev<0&&current>0||prev>0&&current<0)
                    {
                        float t=prev/(prev-current);
                        next[k++]=new Point
                        {
                            Pixel=box.Intersect(p.Pixel,q.Pixel,t,side),
                            Normal=Vector3.Lerp(p.Normal,q.Normal,t),
                            Uv=Vector2.Lerp(p.Uv,q.Uv,t),
                            Cap=Vector2.Lerp(p.Cap,q.Cap,t),
                            Mix=p.Mix+(q.Mix-p.Mix)*t,Id=-1
                        };
                    }
                    if(current>=0)next[k++]=q;
                    p=q;prev=current;
                }
                if(k<3)return;
                n=k;var tmp=points;points=next;next=tmp;
            }
            int first=Append(ref points[0]),last=Append(ref points[1]);
            for(int i=2;i<n;i++)
            {
                int now=Append(ref points[i]);Triangle(first,last,now);last=now;
            }
        }

        private static uint Opacity(uint rgb,float f)=>(rgb&0x00ffffff)|((uint)B(255*f)<<24);
        internal void Illuminate(bool lunar,Vector3 sun,float opacity,float detail,OrbitalShadow shadow)
        {
            var key=(lunar,sun,opacity,detail,shadow);
            if(illumination==key)return;
            illumination=key;
            for(int i=0;i<used;i++)
            {
                var n=normal[i];
                float dot=Vector3.Dot(n,sun);
                float day=Sqrt(Sat(dot*1.24f+.025f));
                float l=lunar?LunarBrightness(day,n,shadow):23+232*day;
                float t=weight[i];
                light[i]=Pack(l,l,l);
                polarLight[i]=Opacity(light[i],t);
                if(lunar)continue;
                float emission=.93f*Smooth((.16f-dot)*5);
                night[i]=Opacity(0xffffff,emission*(1-t));
                polarNight[i]=Opacity(0xffffff,emission*t);
                uint cloud=Pack(l,l,l+5);
                // Compensate for the existing coverage when layering the two cloud masks.
                vapor[i]=Opacity(cloud,opacity*(1-t)/(1-.48f*opacity*t));
                polarVapor[i]=Opacity(cloud,opacity*t);
                float rim=1-Sat(n.Z),r2=rim*rim;
                float haze=(.10f*(1-.78f*detail)+.24f*r2+.65f*r2*r2*r2)*Smooth((dot+.19f)*2.6f);
                air[i]=Pack(42+101*r2,115+78*rim,241,255*haze);
            }
        }

        private void Pair(SpriteRenderer renderer,MaterialSet pair,uint[] equator,uint[] polar,float[] plane,float[] disc)
        {
            if(flatCount>0)renderer.DrawColoredMesh(xy,equator,flatFaces,flatCount,pair.Main,plane);
            if(capCount>0)renderer.DrawColoredMesh(xy,polar,polarFaces,capCount,pair.Cap,disc);
        }
        internal void Submit(SpriteRenderer renderer,MaterialSet surface)=>Pair(renderer,surface,light,polarLight,uv,cap);
        internal void Decorate(SpriteRenderer renderer,MaterialSet? lit,MaterialSet? deck,float drift)
        {
            if(lit is {} lights)
            {
                renderer.BeginAdditive();
                Pair(renderer,lights,night,polarNight,uv,cap);
                renderer.EndAdditive();
            }
            if(deck is {} clouds)
            {
                drift-=Floor(drift);
                if(previousWind!=drift)
                {
                    previousWind=drift;
                    var (sn,cs)=SinCos(drift*Tau);
                    for(int k=0;k<used;k++)
                    {
                        int i=2*k;
                        wind[i]=uv[i]+drift;wind[i+1]=uv[i+1];
                        if(weight[k]==0 && Abs(uv[i+1]-.5f)<.24f)continue;
                        float cx=uv[i+1]<=.5f?.25f:.75f;
                        float x=2*(cap[i]-cx),z=cap[i+1]-.5f;
                        polarWind[i]=cx+.5f*(x*cs+z*sn);
                        polarWind[i+1]=.5f+z*cs-x*sn;
                    }
                }
                Pair(renderer,clouds,vapor,polarVapor,wind,polarWind);
            }
            renderer.BeginAdditive();
            renderer.DrawColoredMesh(xy,air,faces,count);
            renderer.EndAdditive();
        }
    }

    private sealed class Atmosphere
    {
        private const int Sides=192,Layers=8,Count=(Sides+1)*(Layers+1);
        private readonly float[] unit=new float[Count*2],xy=new float[Count*2],strength=new float[Count];
        private readonly uint[] air=new uint[Count];
        private readonly int[] faces=new int[Sides*Layers*6];
        private (float,float,float,Vector3,GlobeWindow) last;
        internal Atmosphere()
        {
            int k=0;
            for(int i=0;i<=Sides;i++)
            {
                float a=Tau*i/Sides,dx=Cos(a),dy=Sin(a);
                for(int j=0;j<=Layers;j++)
                {
                    int p=i*(Layers+1)+j;
                    float h=j/(float)Layers,scale=.999f+.079f*h*h;
                    unit[p*2]=scale*dx;unit[p*2+1]=scale*dy;
                    strength[p]=204*Exp(-6.6f*h);
                    air[p]=Pack(94-81*h,167-106*h,255,0);
                    if(i==Sides||j==Layers)continue;
                    int q=p+Layers+1;
                    faces[k++]=p;faces[k++]=q;faces[k++]=q+1;
                    faces[k++]=p;faces[k++]=q+1;faces[k++]=p+1;
                }
            }
        }
        internal void Draw(SpriteRenderer renderer,float x,float y,float r,Vector3 sun,GlobeWindow box)
        {
            if(box!=default && r>Max(box.Right-box.Left,box.Bottom-box.Top))return;
            if(last!=(x,y,r,sun,box))
            {
                last=(x,y,r,sun,box);
                for(int i=0;i<Count;i++)
                {
                    float dx=unit[2*i],dy=unit[2*i+1];
                    float a=x+r*dx,b=y+r*dy;
                    xy[2*i]=a;xy[2*i+1]=b;
                    float intensity=Smooth((dx*sun.X-dy*sun.Y+.17f)*1.9f);
                    if(box!=default)intensity*=Smooth(Min(Min(a-box.Left,box.Right-a),Min(b-box.Top,box.Bottom-b))/14);
                    air[i]=(air[i]&0xffffff)|((uint)B(strength[i]*intensity)<<24);
                }
            }
            renderer.BeginAdditive();
            renderer.DrawColoredMesh(xy,air,faces,faces.Length);
            renderer.EndAdditive();
        }
    }
}
#endif
