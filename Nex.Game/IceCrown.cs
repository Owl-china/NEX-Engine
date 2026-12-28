#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using static System.MathF;
using Nex.Core;
using Cell=(int X,int Y);

namespace Nex.App;

// Built once per view from the HIGH cells of the ice templates actually
// registered. Flood only bounded, closed contours. An open bank, a ramp,
// a mixed outcrop or the opposite shore never freezes intervening land.
internal sealed class IceCrown
{
    readonly Dictionary<int,HashSet<Cell>> edges=new();
    readonly Lazy<List<Sheet>> sheets;
    internal readonly CliffKit Art;
    internal IceCrown(CliffKit art){Art=art;sheets=new(Seal);}
    internal void Add(int x,int y,int z)
    {
        if(!edges.TryGetValue(z,out var ring))edges[z]=ring=new();
        ring.Add((x,y));
    }
    internal sealed class Sheet(int x,int y,int z,int w,int h,byte[] cells)
    {
        internal readonly int Height=z*15;
        readonly int left=(x-y-h)*30-30,right=(x+w-y)*30+30;
        readonly int top=(x+y-z)*15-30,bottom=(x+y+w+h-z)*15+30;
        internal bool Intersects(int x0,int y0,int width,int height)=>
            x0<right && y0<bottom && x0+width>left && y0+height>top;
        internal void AppendGround(System.Security.Cryptography.IncrementalHash key)
        {
            ReadOnlySpan<int> region=[x,y,z,w,h];
            key.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(region));
            key.AppendData(cells);
        }
        internal float Sample(float px,float py)
        {
            float u=px/60,v=(py+Height)/30;
            float a=u+v-x,b=v-u-y;
            int i=(int)Floor(a),j=(int)Floor(b);
            if((uint)i>=w-1 || (uint)j>=h-1)return 0;
            int k=j*w+i;
            float m=float.Lerp(cells[k],cells[k+1],a-i),n=float.Lerp(cells[k+w],cells[k+w+1],a-i);
            return float.Lerp(m,n,b-j);
        }
    }
    internal IReadOnlyList<Sheet> All=>sheets.Value;
    List<Sheet> Seal()
    {
        var result=new List<Sheet>();
        foreach(var (z,group) in edges)
        {
            var fifo=new Queue<Cell>();
            var rim=new List<Cell>();
            // Components are visited once; do not scan the whole map.
            foreach(var first in new List<Cell>(group))
            {
                if(!group.Remove(first))continue;
                int x0=first.X,x1=x0,y0=first.Y,y1=y0;
                fifo.Enqueue(first);rim.Clear();
                while(fifo.TryDequeue(out var p))
                {
                    rim.Add(p);
                    x0=Math.Min(x0,p.X);x1=Math.Max(x1,p.X);
                    y0=Math.Min(y0,p.Y);y1=Math.Max(y1,p.Y);
                    for(int i=-1;i<=1;i++)for(int j=-1;j<=1;j++)
                        if(group.Remove((p.X+i,p.Y+j)))fifo.Enqueue((p.X+i,p.Y+j));
                }
                int w=x1-x0+3,h=y1-y0+3;
                if(w<5 || h<5 || (long)w*h>256*256)continue;
                x0--;y0--;
                var mask=new byte[w*h];
                foreach(var p in rim)mask[(p.Y-y0)*w+p.X-x0]=1;
                var outside=new Queue<int>();
                void Visit(int n)
                {
                    if(mask[n]!=0)return;
                    mask[n]=2;
                    outside.Enqueue(n);
                }
                Visit(0);
                while(outside.TryDequeue(out int k))
                {
                    if(k%w!=0)Visit(k-1);if(k%w!=w-1)Visit(k+1);
                    if(k>=w)Visit(k-w);if(k<mask.Length-w)Visit(k+w);
                }
                if(Array.IndexOf(mask,(byte)0)<0)continue;
                for(int k=0;k<mask.Length;k++)mask[k]=mask[k]==2?(byte)0:(byte)1;
                result.Add(new Sheet(x0,y0,z,w,h,mask));
            }
        }
        return result;
    }
}

internal sealed partial class TemperateHd
{
    public sealed partial class Chunk
    {
        internal IceCrown? Crown {get;set;}
        void SurfaceIce(byte[] rgba,int width,int height,CliffKit kit)
        {
            foreach(var patch in Crown!.All)
            {
                if(!patch.Intersects(left+Pad,top+Pad,width/factor,height/factor))continue;
                if(kit.Projection(2)==null)return;
                for(int y=0;y<height/factor;y++)
                for(int x=0;x<width/factor;x++)
                {
                    int k=(y+Pad)*w+(x+Pad);
                    if(!SoilAt(k) || detail[k].Z>=-1.4f)continue;
                    float wx=x+left+Pad+.5f,wy=y+top+Pad+.5f;
                    float amount=patch.Sample(wx,wy);
                    if(amount<.09f)continue;
                    // The lab interpolates heights beneath the cliff templates.
                    // A hard depth comparison would expose the TMP diamonds.
                    float lift=src.HeightBuffer[k]+(slopeLift?[k]??0);
                    float altitude=Smooth(CliffSurface.FaceRise,.12f*CliffSurface.FaceRise,Abs(lift-patch.Height));
                    float weight=kit.Glacier*kit.ModelStrength*Smooth(.09f,.91f,amount)*
                        MathF.Max(altitude,Smooth(.45f,.97f,amount));
                    if(weight<=0)continue;
                    if(CliffCover!=null)CliffCover[y*width+x]=Byte(255*weight);
                    float shelf=1-.25f*(patch.Sample(wx-84,wy)+patch.Sample(wx+84,wy)
                        +patch.Sample(wx,wy-42)+patch.Sample(wx,wy+42));
                    float margin=Smooth(.015f,.54f,shelf);
                    for(int b=0;b<factor;b++)for(int a=0;a<factor;a++)
                    {
                        int p=4*((y*factor+b)*width+x*factor+a);
                        if(rgba[p+3]==0)continue;
                        var original=new Vector3(rgba[p],rgba[p+1],rgba[p+2]);
                        var ice=CliffSurface.SnowBridge(original,wx+(a+.5f)/factor-.5f,wy+(b+.5f)/factor-.5f,
                            weight,kit.Shade,kit.Quality.FieldDetail,margin);
                        rgba[p]=Byte(ice.X);rgba[p+1]=Byte(ice.Y);rgba[p+2]=Byte(ice.Z);
                    }
                }
            }
        }
    }
}
#endif
