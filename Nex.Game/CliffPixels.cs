#if NEX_BETA
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using static System.MathF;

namespace Nex.App;

// Native coverage and height above the base plane. At a given screen row this
// height recovers the winning TMP depth, including the image outside its diamond.
internal sealed class CliffPixels
{
    internal const byte Face=byte.MaxValue;
    internal const int BytesPerPixel=1+sizeof(ushort);
    internal static byte[] Allocate(int w,int h,bool contours)=>new byte[contours?BytesPerPixel*w*h:(w*h+7)/8];
    internal static Span<ushort> Heights(byte[] data,int count)=>MemoryMarshal.Cast<byte,ushort>(data.AsSpan(count));
    internal readonly bool Solid;

    // Legacy material mask, retained for the INI comparison path.
    internal static void Mark(byte[] bits,int width,int x,int y)
    {
        int k=y*width+x;
        bits[k>>3]|=(byte)(1<<(k&7));
    }

    private readonly record struct Run(byte First,byte Last,byte Level,ushort Lift);
    private readonly Run[] runs;
    private readonly int[] rows;
    private readonly int width;

    internal CliffPixels(byte[] bits,int w,int h)
    {
        width=w;
        rows=new int[h+1];
        var spans=new List<Run>();
        bool contours=Solid=bits.Length==w*h*BytesPerPixel;
        var heights=contours?Heights(bits,w*h):default;
        byte At(int i)=>contours ? bits[i] : (bits[i>>3]&(1<<(i&7)))!=0 ? Face : (byte)0;
        for(int y=0;y<h;++y)
        {
            for(int x=0;x<w;)
            {
                byte level=At(y*w+x);
                if(level==0){++x;continue;}
                int first=x++;
                ushort lift=contours?heights[y*w+first]:(ushort)0;
                while(x<w && At(y*w+x)==level && (!contours || heights[y*w+x]==lift))++x;
                spans.Add(new((byte)first,(byte)(x-1),level,lift));
            }
            rows[y+1]=spans.Count;
        }
        runs=spans.ToArray();
    }

    internal void Clip(List<Vector4> spans,float ox,float oy,float zoom,int left,int top,int right,int bottom,
        float ground=float.PositiveInfinity,float actorY=float.PositiveInfinity,bool unit=false)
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
                // Ground units on the near side can overlap the wall in projection.
                // Buildings retain their footprint policy. Missing depth keeps legacy coverage.
                if(r.Level==Face)
                {
                    if(unit && r.Lift!=0 && oy+(y+.5f+r.Lift-1)*zoom<=actorY)continue;
                }
                else if(r.Level<=ground || oy+(y+.5f+15*r.Level)*zoom<=actorY)continue;
                int x=Math.Max(left,Edge(ox+r.First*zoom)), end=Math.Min(right,Edge(ox+(r.Last+1)*zoom));
                if(x>=end)continue;
                if(spans.Count>0 && spans[^1] is var row && row.Y==a && row.W==b-a && row.X+row.Z==x)
                    spans[^1]=new(row.X,a,end-row.X,b-a);
                else if(spans.Count>0 && spans[^1] is var prev && prev.X==x && prev.Z==end-x && prev.Y+prev.W==a)
                    spans[^1]=new(x,prev.Y,end-x,b-prev.Y);
                else spans.Add(new(x,a,end-x,b-a));
            }
        }
    }
}

internal sealed partial class TemperateView
{
    private readonly ConcurrentDictionary<(int,int),CliffPixels> _rockFaces=new();
    private readonly HashSet<(int X,int Y)> _contourCells=new();
    internal bool Contoured(int x,int y)=>!failed && _contourCells.Contains((x,y));

    private void StoreFaces((int,int) key,byte[] bits)
    {
        if(bits.AsSpan().IndexOfAnyExcept((byte)0)>=0)_rockFaces[key]=new(bits,W,H);
        else _rockFaces.TryRemove(key,out _);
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
