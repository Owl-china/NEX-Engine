#if NEX_BETA
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using static System.MathF;

namespace Nex.App;

// Native terrain coordinates. Each bit represents painted stone, not the full TMP rectangle.
internal sealed class CliffPixels
{
    internal static void Mark(byte[] bits,int width,int x,int y)
    {
        int k=y*width+x;
        bits[k>>3]|=(byte)(1<<(k&7));
    }

    private readonly record struct Run(byte First,byte Last);
    private readonly Run[] runs;
    private readonly int[] rows;
    private readonly int width;

    internal CliffPixels(byte[] bits,int w,int h)
    {
        width=w;
        rows=new int[h+1];
        var spans=new List<Run>();
        bool Solid(int i)=>(bits[i>>3]&(1<<(i&7)))!=0;
        for(int y=0;y<h;++y)
        {
            for(int x=0;x<w;)
            {
                if(!Solid(y*w+x)){++x;continue;}
                int first=x++;
                while(x<w && Solid(y*w+x))++x;
                spans.Add(new((byte)first,(byte)(x-1)));
            }
            rows[y+1]=spans.Count;
        }
        runs=spans.ToArray();
    }

    internal void Clip(List<Vector4> spans,float ox,float oy,float zoom,int left,int top,int right,int bottom)
    {
        // Use the same half-open pixel centres as the stencil and picking passes.
        static int Edge(float p)=>(int)Ceiling(p-.5f);
        if(right<=ox || left>=ox+width*zoom)return;
        int y0=Math.Max(0,(int)Floor((top-oy)/zoom));
        int y1=Math.Min(rows.Length-1,(int)Ceiling((bottom-oy)/zoom));
        if(y1<=y0 || rows[y1]==rows[y0])return;
        for(int y=y0;y<y1;y++)
        {
            int a=Math.Max(top,Edge(oy+y*zoom)), b=Math.Min(bottom,Edge(oy+(y+1)*zoom));
            if(a>=b)continue;
            for(int i=rows[y];i<rows[y+1];i++)
            {
                var r=runs[i];
                int x=Math.Max(left,Edge(ox+r.First*zoom)), end=Math.Min(right,Edge(ox+(r.Last+1)*zoom));
                if(x>=end)continue;
                if(spans.Count>0 && spans[^1] is var prev && prev.X==x && prev.Z==end-x && prev.Y+prev.W==a)
                    spans[^1]=new(x,prev.Y,end-x,b-prev.Y);
                else spans.Add(new(x,a,end-x,b-a));
            }
        }
    }
}

internal sealed partial class TemperateView
{
    private readonly ConcurrentDictionary<(int,int),CliffPixels> _rockFaces=new();

    private void StoreFaces((int,int) key,byte[] bits)
    {
        if(bits.AsSpan().IndexOfAnyExcept((byte)0)>=0)_rockFaces[key]=new(bits,W,H);
    }

    // Pin one immutable set of visible pages per frame, including during asynchronous city streaming.
    internal void VisibleFaces(List<(CliffPixels Page,float X,float Y)> result,
        float x,float y,float zoom,int width,int height)
    {
        if(_rockFaces.IsEmpty || failed)return;
        float dx=W*zoom,dy=H*zoom;
        int lastX=(int)Ceiling((width-x)/dx),lastY=(int)Ceiling((height-y)/dy);
        for(int j=(int)Floor(-y/dy);j<lastY;j++)
        for(int i=(int)Floor(-x/dx);i<lastX;i++)
            if(_rockFaces.TryGetValue((i,j),out var page))result.Add((page,x+i*dx,y+j*dy));
    }
}
#endif
