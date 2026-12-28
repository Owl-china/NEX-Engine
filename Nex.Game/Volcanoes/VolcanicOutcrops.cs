#if NEX_BETA
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Numerics;
using static System.MathF;
using static Nex.App.TemperateHd.Chunk;

namespace Nex.App;

// Positions come from the terrain generator. The mesh is shared, but depth and
// coverage belong to the worker baking a chunk. No simulation RNG or sprites.
internal sealed class VolcanicOutcrops(GraphicsQuality quality,int seed)
{
    readonly record struct Face(Vector3 A,Vector3 B,Vector3 C,Vector3 Color,bool Liquid);
    sealed record Site(int X,int Y,int Radius,int Height,bool Vent,Lazy<Face[]> Mesh);
    readonly List<Site> sites=new();
    static float Sat(float v)=>Math.Clamp(v,0,1);
    static byte Channel(float v)=>(byte)Math.Clamp((int)(v+.5f),0,255);

    internal void Add(int x,int y,int radius,int height,bool vent,int variant)
    {
        if(radius<=0 || height<=0)return;
        int key=unchecked(seed^x*73856093^y*19349663);
        sites.Add(new(x,y,radius,height,vent,new Lazy<Face[]>(()=>
            Build(key,radius,height,vent,variant,quality.CoverPercent))));
    }

    static Face[] Build(int key,float radius,float height,bool vent,int variant,int cover)
    {
        var rng=new Random(key);
        float R(float lo,float hi)=>float.Lerp(lo,hi,rng.NextSingle());
        var faces=new List<Face>();
        var sun=Vector3.Normalize(new Vector3(-.79f,-.36f,.93f));
        void Facet(Vector3 a,Vector3 b,Vector3 c,Vector3 color,bool liquid=false)
        {
            var normal=Vector3.Cross(b-a,c-a);
            // The camera looks down towards the back of the map.
            if(normal.Y+.5f*normal.Z<=.00001f)return;
            normal=Vector3.Normalize(normal);
            float lit=.48f+.64f*Max(0,Vector3.Dot(normal,sun))+.23f*normal.Z-.10f*normal.X;
            faces.Add(new(a,b,c,color*Max(.28f,lit),liquid));
        }
        void Band(Vector3[] outer,Vector3[] inner,Vector3 color)
        {
            for(int i=0;i<outer.Length;i++)
            {
                int j=(i+1)%outer.Length;
                var tint=color*R(.88f,1.12f);
                Facet(outer[i],outer[j],inner[i],tint);
                Facet(inner[i],outer[j],inner[j],tint);
            }
        }
        Vector3 Basalt()=>Vector3.Lerp(new(57,51,58),new(105,84,77),rng.NextSingle());
        void Boulder(float x,float y,float r,float h,bool ore)
        {
            int count=r<4?5:rng.Next(6,10);
            float phase=R(0,Tau),aspect=R(.58f,1.03f),lean=R(-.42f,.42f);
            float cap=R(.22f,.75f),tilt=R(-.18f,.18f),shoulder=R(.37f,.73f);
            var lower=new Vector3[count];
            var middle=new Vector3[count];
            var upper=new Vector3[count];
            for(int i=0;i<count;i++)
            {
                float a=phase+Tau*(i+R(-.19f,.19f))/count;
                float size=r*R(.75f,1.21f);
                var d=new Vector3(Cos(a),aspect*Sin(a),0)*size;
                lower[i]=new Vector3(x,y,0)+d;
                middle[i]=new Vector3(x+r*lean*shoulder,y,h*(shoulder+R(-.14f,.09f)))+d*R(.71f,1);
                upper[i]=new Vector3(x+r*lean,y,h*(.88f+tilt*Cos(a)+R(-.13f,.08f)))+d*(cap*R(.68f,1.12f));
            }
            var stone=ore ? (variant==2 ? new Vector3(176,134,49):new Vector3(163,87,44))*R(.8f,1.14f):Basalt();
            Band(lower,middle,stone*.79f);
            Band(middle,upper,stone);
            var apex=new Vector3(x+r*lean,y,h);
            for(int i=0;i<count;i++)Facet(upper[i],upper[(i+1)%count],apex,stone);
        }

        if(vent)
        {
            // Continuous rim, inward faces and an actual recessed liquid plane.
            // Occlusion of the far lip and the near edge follows from projection.
            const int n=23;
            var foot=new Vector3[n];
            var flank=new Vector3[n];
            var lip=new Vector3[n];
            var inside=new Vector3[n];
            var lake=new Vector3[n];
            float phase=R(0,Tau);
            var center=new Vector3(radius*R(-.09f,.09f),0,height*.86f);
            for(int i=0;i<n;i++)
            {
                float a=phase+Tau*(i+R(-.21f,.21f))/n;
                var d=new Vector3(Cos(a),Sin(a),0)*(radius*(1+.08f*Sin(3*a+phase)+R(-.079f,.08f)));
                float notch=R(-.07f,.065f);
                foot[i]=d*R(.86f,1.08f);
                flank[i]=d*R(.62f,.89f)+Vector3.UnitZ*(height*R(.32f,.68f));
                lip[i]=center+d*R(.54f,.63f)+Vector3.UnitZ*(height*(.084f+notch));
                inside[i]=center+d*R(.42f,.49f)+Vector3.UnitZ*(height*(.126f+notch));
                lake[i]=center+d*R(.365f,.41f);
            }
            Band(foot,flank,new(60,51,55));
            Band(flank,lip,new(85,68,67));
            Band(lip,inside,new(105,74,63));
            Band(inside,lake,new(138,47,23));
            for(int i=0;i<n;i++)Facet(lake[i],lake[(i+1)%n],center,Vector3.One,true);
        }
        else
        {
            float sign=rng.Next(2)==0?1:-1;
            Boulder(-.17f*sign*radius,-.06f*radius,.50f*radius,height,variant!=0);
            Boulder(.38f*sign*radius,-.1f*radius,.42f*radius,height*R(.65f,.93f),false);
        }
        int rocks=vent?14:10;
        for(int i=0;i<rocks;i++)
        {
            float a=Tau*(i+R(-.32f,.32f))/rocks;
            float d=radius*(vent?R(.67f,.92f):R(.46f,.86f));
            float r=radius*(vent?R(.09f,.236f):R(.16f,.365f));
            float h=Min(height*(vent?.58f:.82f),r*R(.72f,1.95f));
            Boulder(Cos(a)*d,Sin(a)*d*(vent?1:.72f),r,h,!vent && variant!=0 && rng.Next(3)==0);
        }
        int chips=8+cover*38/100;
        for(int i=0;i<chips;i++)
        {
            float a=R(0,Tau),d=radius*R(.91f,1.33f),r=R(.49f,Max(1.6f,.083f*radius));
            Boulder(d*Cos(a),d*Sin(a)*(vent?1:.72f),r,r*R(.38f,1.32f),
                variant!=0 && rng.Next(5)==0);
        }
        return faces.ToArray();
    }

    internal void Paint(byte[] rgba,int left,int top,int size,int factor)
    {
        foreach(var site in sites)
        {
            int r=site.Radius,h=site.Height;
            int x=site.X-left,y=site.Y-top;
            int x0=Math.Max(0,x-2*r-4),x1=Math.Min(size,x+2*r+h+4);
            int y0=Math.Max(0,y-r-2*h-4),y1=Math.Min(size,y+r+h+4);
            if(x0>=x1 || y0>=y1)continue;
            int pad=factor*3;
            int w=(x1-x0)*factor+2*pad,rows=(y1-y0)*factor+2*pad;
            int ox=(x0-x)*factor-pad,oy=(y0-y)*factor-pad;
            var surface=ArrayPool<int>.Shared.Rent(w*rows);
            var depth=ArrayPool<float>.Shared.Rent(w*rows);
            try
            {
                Array.Clear(surface,0,w*rows);
                Array.Clear(depth,0,w*rows);
                var mesh=site.Mesh.Value;
                for(int i=0;i<mesh.Length;i++)
                {
                    ref readonly var face=ref mesh[i];
                    if(quality.SceneryShadows)Raster(face.A,face.B,face.C,-1);
                    Raster(face.A,face.B,face.C,i+1);
                }
                for(int j=pad;j<rows-pad;j++)
                for(int i=pad;i<w-pad;i++)
                {
                    int k=j*w+i;
                    int p=4*((y0*factor+j-pad)*size*factor+x0*factor+i-pad);
                    if(rgba[p+3]==0)continue;
                    int id=surface[k];
                    Vector3 color;
                    float u=(ox+i+.5f)/factor,v=(oy+j+.5f)/factor;
                    if(id<=0)
                    {
                        float ground=(u*u+4*v*v)/(r*r);
                        float contact=.45f*Sat(1.36f-ground);
                        if(id==0 && contact<=0)continue;
                        float shade=1-contact;
                        if(id<0)shade*=.65f;
                        color=new Vector3(rgba[p],rgba[p+1],rgba[p+2])*shade;
                    }
                    else
                    {
                        ref readonly var face=ref mesh[id-1];
                        // The rim and the liquid compete in the same depth buffer.
                        // Expose the animated material only where the liquid won.
                        if(face.Liquid)
                        {
                            rgba.AsSpan(p,4).Clear();
                            continue;
                        }
                        float z=depth[k];
                        float grain=Noise3((site.X+u)*1.53f,(site.Y+v)*1.53f,207);
                        float chip=Noise3((site.X+u)*.39f,(site.Y+v)*.43f,674);
                        float wash=Noise3((site.X+u)*.14f,(site.Y+v)*.18f,224);
                        float stone=Fracture((u+.2f*v+.45f*chip+wash)/8,(v+.48f*wash+.15f*chip)/17,
                            631,out float joint,out _);
                        int step=factor*2;
                        float ridge=Max(Max(depth[k-step],depth[k+step]),Max(depth[k-step*w],depth[k+step*w]));
                        float occlusion=Sat((ridge-z-1.5f)*.24f);
                        float tone=.91f+.15f*grain+.11f*chip+.15f*wash+.17f*stone
                            -.28f*Sat(1-joint*16)-.28f*occlusion-.32f*Sat(1-z*.32f);
                        color=face.Color*Max(.18f,tone)+new Vector3(6,6,10);
                        if(site.Vent)
                        {
                            float dy=2*(v+z);
                            float dist=Sqrt(u*u+dy*dy)/r;
                            float heat=Sat((.69f-dist+.025f*chip)*3.7f)*Sat(z/h);
                            color+=new Vector3(190,45,4)*(heat*heat);
                        }
                    }
                    rgba[p]=Channel(color.X);
                    rgba[p+1]=Channel(color.Y);
                    rgba[p+2]=Channel(color.Z);
                }
            }
            finally
            {
                ArrayPool<int>.Shared.Return(surface);
                ArrayPool<float>.Shared.Return(depth);
            }

            // Evaluate at sample centres relative to the object, including the
            // occlusion apron. The same triangle straddling two chunks agrees.
            void Raster(Vector3 a,Vector3 b,Vector3 c,int id)
            {
                Vector2 Project(Vector3 v)=>factor*(id<0 ?
                    new Vector2(v.X+.79f*v.Z,.5f*v.Y+.38f*v.Z):new Vector2(v.X,.5f*v.Y-v.Z));
                var pa=Project(a);var pb=Project(b);var pc=Project(c);
                var ab=pb-pa;var ac=pc-pa;
                float det=ab.X*ac.Y-ab.Y*ac.X;
                if(Abs(det)<.00001f)return;
                var lo=Vector2.Min(pa,Vector2.Min(pb,pc));var hi=Vector2.Max(pa,Vector2.Max(pb,pc));
                int l=Math.Max(0,(int)Floor(lo.X)-ox),right=Math.Min(w,(int)Ceiling(hi.X)-ox);
                int t=Math.Max(0,(int)Floor(lo.Y)-oy),bottom=Math.Min(rows,(int)Ceiling(hi.Y)-oy);
                for(int j=t;j<bottom;j++)
                for(int i=l;i<right;i++)
                {
                    float dx=ox+i+.5f-pa.X,dy=oy+j+.5f-pa.Y;
                    float s=(dx*ac.Y-dy*ac.X)/det;
                    float q=(dy*ab.X-dx*ab.Y)/det;
                    if(s<-.00001f || q<-.00001f || s+q>1.00001f)continue;
                    int k=j*w+i;
                    if(id<0)
                    {
                        if(surface[k]==0)surface[k]=-1;
                        continue;
                    }
                    float z=a.Z+(b.Z-a.Z)*s+(c.Z-a.Z)*q;
                    if(z<depth[k])continue;
                    depth[k]=z;surface[k]=id;
                }
            }
        }
    }
}
#endif
