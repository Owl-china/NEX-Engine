#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;

namespace Nex.App;

// Each virtual tile occupies three consecutive RGBA8 texels. Entries reference
// physical descriptors, not texture IDs. Slot 0 is valid, hence the +1 encoding.
internal sealed class GroundPageTable
{
    internal readonly int Left, Top, Right, Bottom;
    internal int Width => (Right-Left)*3;
    internal int Height => Bottom-Top;
    internal readonly byte[] Entries;

    internal GroundPageTable(ICollection<(int X,int Y)> keys)
    {
        Left=keys.Min(k=>k.X); Right=keys.Max(k=>k.X)+1;
        Top=keys.Min(k=>k.Y); Bottom=keys.Max(k=>k.Y)+1;
        if (Width>16384 || Height>16384) throw new ArgumentOutOfRangeException(nameof(keys));
        Entries=new byte[checked(Width*Height*4)];
    }

    internal int Offset((int X,int Y) key)
    {
        if(key.X<Left || key.X>=Right || key.Y<Top || key.Y>=Bottom)
            throw new ArgumentOutOfRangeException(nameof(key));
        return ((key.Y-Top)*Width+(key.X-Left)*3)*4;
    }

    private void Write(int p,int slot,byte alpha)
    {
        if(slot is < -1 or >= 0xffffff)throw new ArgumentOutOfRangeException(nameof(slot));
        int id=slot+1;
        Entries[p]=(byte)id;
        Entries[p+1]=(byte)(id>>8);
        Entries[p+2]=(byte)(id>>16);
        Entries[p+3]=alpha;
    }

    internal void Pin((int X,int Y) key,int root,int soil,bool cliff=false)
    {
        int p=Offset(key);
        // Alpha is a page layout tag, independent of coverage and streaming.
        Write(p,root,cliff?(byte)0:(byte)255);
        Write(p+4,soil,0);
    }

    internal void MapDetail((int X,int Y) key,int slot,byte amount) =>
        Write(Offset(key)+8,slot,amount);

    internal static int RootSide(GraphicsQuality quality,int count)
    {
        // Bound total pinning across climates. Never resize a resident page mid-match.
        int side=quality.Level switch { QualityLevel.VeryLow => 64,
            QualityLevel.Low or QualityLevel.Medium => 128, _ => 256 };
        long budget=RootBudget(quality);
        while(side>32 && count*4L*side*side>budget)side/=2;
        return side;
    }

    static long RootBudget(GraphicsQuality q)=>q.CacheMiB*(q.Level==QualityLevel.Ultra?4L:2L)*1024*1024;
    // Use only the available space in the existing base budget. All cliff
    // pages in this match must fit together. No camera-driven substitutions.
    internal static bool CliffPagesFit(GraphicsQuality q,int count,int side,int cliffs)
    {
        if(side>=256 || cliffs<=0 || cliffs>count)return false;
        long roots=count*4L*side*side;
        long extra=4L*256*(side+256)-4L*side*side;
        return roots+cliffs*extra<=RootBudget(q);
    }
    // In one SRV: the unmodified root in the upper left and the protected
    // native pixels below it. No separate slots, draw calls or bake passes.
    internal static byte[] PackCliff(byte[] root,int side,byte[] source,byte[] cover)
    {
        if(side==256 || !cover.AsSpan().ContainsAnyExcept((byte)0))return root;
        var page=new byte[256*(side+256)*4];
        for(int y=0;y<side;y++)Buffer.BlockCopy(root,y*side*4,page,y*256*4,side*4);
        int start=side*256*4;
        Buffer.BlockCopy(source,0,page,start,256*256*4);
        for(int i=0;i<256*256;i++)
        {
            int k=start+i*4+3;
            page[k]=(byte)((page[k]*cover[i]+127)/255);
        }
        return page;
    }

    // Alpha-weighted box filter keeps unpainted space from darkening the shoreline.
    internal static byte[] Reduce(byte[] src,int side)
    {
        if(side==256)return src;
        int n=256/side;
        var result=new byte[side*side*4];
        for(int j=0;j<side;j++)
        for(int i=0;i<side;i++)
        {
            int a=0,r=0,g=0,b=0;
            for(int y=0;y<n;y++)
            for(int x=0;x<n;x++)
            {
                int p=((j*n+y)*256+i*n+x)*4;
                int alpha=src[p+3];
                a+=alpha;r+=alpha*src[p];g+=alpha*src[p+1];b+=alpha*src[p+2];
            }
            if(a==0)continue;
            int q=(j*side+i)*4;
            result[q]=(byte)((r+a/2)/a);
            result[q+1]=(byte)((g+a/2)/a);
            result[q+2]=(byte)((b+a/2)/a);
            result[q+3]=(byte)((a+n*n/2)/(n*n));
        }
        return result;
    }

    // A discontinuous camera or a zoom change invalidates all directional hints.
    internal static (int X,int Y) Predict(float dx,float dy,float width,float height,
        float seconds,float tile,int rings,float latency)
    {
        if(rings<=0 || seconds<=0 || seconds>.20f || MathF.Abs(dx)>width*.25f ||
            MathF.Abs(dy)>height*.25f) return default;
        int Lead(float d) => Math.Sign(d)*Math.Min(rings+1,
            (int)MathF.Ceiling(MathF.Abs(d)*latency/(seconds*tile)));
        return (Lead(dx),Lead(dy));
    }
}
#endif
