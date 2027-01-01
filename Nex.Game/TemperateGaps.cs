#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Nex.Engine.Formats;
using Nex.Engine.Rendering;

namespace Nex.App;

// Work on the native opaque footprint, before objects or animated water. Open
// runs connected to the canvas edge are exterior, including notches in cliffs.
// Keep the original Z, height and contour buffers. Infill never owns a surface.
internal static class TerrainGaps
{
    private readonly record struct Run(int Start,int End,int Y);

    internal static int Close(IsoTileSurface surface,Action<int,int>? material=null,Action<int>? broad=null)
    {
        int w=surface.Width,h=surface.Height;
        var pixels=MemoryMarshal.Cast<byte,uint>(surface.Pixels.AsSpan());
        var runs=new List<Run>();
        var parents=new List<int>();
        int Root(int a)
        {
            while(parents[a]!=a)
            {
                parents[a]=parents[parents[a]];
                a=parents[a];
            }
            return a;
        }
        // Run-length connected components. Root 0 is the exterior.
        parents.Add(0);
        int previous=0;
        for(int y=0;y<h;y++)
        {
            var row=pixels.Slice(y*w,w);
            int end=runs.Count,above=previous;
            previous=end;
            for(int x=0;x<w;)
            {
                int blank=row[x..].IndexOf(0u);
                if(blank<0)break;
                int start=x+blank;
                int length=row[start..].IndexOfAnyExcept(0u);
                x=length<0?w:start+length;
                int id=parents.Count;
                parents.Add(start==0 || x==w || y==0 || y==h-1 ? 0:id);
                runs.Add(new(start,x,y));
                while(above<end && runs[above].End<=start)above++;
                for(int p=above;p<end && runs[p].Start<x;p++)
                {
                    int a=Root(id),b=Root(p+1);
                    if(a!=b)parents[Math.Max(a,b)]=Math.Min(a,b);
                }
            }
        }
        int[]? areas=broad==null?null:new int[parents.Count];
        if(areas!=null)
            for(int i=0;i<runs.Count;i++)areas[Root(i+1)]+=runs[i].End-runs[i].Start;
        int filled=0;
        // Select all donors before writing. A neighbouring repair must never
        // become a source, even when two holes meet at a single corner.
        List<(int Target,int Source,bool Field)>? edits=null;
        for(int i=0;i<runs.Count;i++)
        {
            if(Root(i+1)==0)continue;
            var r=runs[i];
            bool field=areas!=null && areas[Root(i+1)]>=30;
            for(int x=r.Start;x<r.End;x++)
            {
                int k=r.Y*w+x;
                int l=x-r.Start+1,b=r.End-x;
                int distance=Math.Min(l,b),step=l<=b?-1:1;
                for(int j=1;j<=distance;j++)
                {
                    if(pixels[k-j*w]!=0){distance=j;step=-w;break;}
                    if(pixels[k+j*w]!=0){distance=j;step=w;break;}
                }
                // Reflect texture across the nearest lip, avoiding a stretched
                // line or averaged material IDs. Stop at any other transparent run.
                int src=k+step*distance;
                for(int j=1;j<distance;j++)
                {
                    int next=src+step;
                    if((uint)next>=pixels.Length || pixels[next]==0 ||
                       (Math.Abs(step)==1 && next/w!=r.Y))break;
                    src=next;
                }
                (edits??=new()).Add((k,src,field));
            }
        }
        if(edits!=null)foreach(var (target,source,field) in edits)
        {
            pixels[target]=pixels[source];
            if(field)broad?.Invoke(target);
            material?.Invoke(target,source);
            filled++;
        }
        return filled;
    }

    // Tiny apertures follow the surrounding paint. For a larger void, a
    // repeated strip of edge pixels would create a visible mirrored chevron.
    // Use the theatre's own unadorned ground, projected in the same phase.
    internal static int Repair(IsoTileSurface surface,float scale,int originX,int originY,
        TileSetCatalog catalog,Palette palette,TemperateView? view)
    {
        IsoTileSurface? sheet=null;
        void Underlay(int k)
        {
            if(sheet==null)
            {
                sheet=new IsoTileSurface(120,60);
                for(int j=0;j<=4;j++)
                for(int i=0;i<=4;i++)
                {
                    if(((i+j)&1)!=0)continue;
                    var tmp=catalog.GetTileRandom(catalog.ClearTile,0,(j+i)/2,(j-i)/2);
                    if(tmp!=null)sheet.DrawTile(tmp,0,i*30-30,j*15-15,4+j,0,palette);
                }
            }
            int x=k%surface.Width+surface.OffsetX,y=k/surface.Width+surface.OffsetY;
            int u=(int)Math.Floor(x/scale)-originX,v=(int)Math.Floor(y/scale)-originY;
            int p=((v%60+60)%60)*120+(u%120+120)%120;
            if(sheet.Pixels[4*p+3]!=0)sheet.Pixels.AsSpan(4*p,4).CopyTo(surface.Pixels.AsSpan(4*k,4));
            if(view==null)return;
            // Invert the exact floor mapping used by DrawTileScaled. Only
            // unwritten native pixels are eligible when a page is baked.
            for(int j=(int)Math.Ceiling(y/(double)scale);j*scale<y+1;j++)
            for(int i=(int)Math.Ceiling(x/(double)scale);i*scale<x+1;i++)
                view.AddGroundGap(i-originX,j-originY);
        }
        return Close(surface,broad:Underlay);
    }
}

internal sealed partial class TemperateView
{
    // Include the filter margins of adjoining pages, also for negative X.
    private readonly Dictionary<(int,int),List<(int X,int Y)>> gaps=new();
    private byte[]? gapMask;
    internal void AddGroundGap(int x,int y)
    {
        // Resolve on the registration thread. Parallel page workers only read masks.
        if(_city!=null)gapMask??=_city.Mask("clear",0).RgbaTable;
        const int pad=CliffKit.Border;
        for(int j=(int)Math.Floor((y-pad)/(double)H);j<=(int)Math.Floor((y+pad)/(double)H);j++)
        for(int i=(int)Math.Floor((x-pad)/(double)W);i<=(int)Math.Floor((x+pad)/(double)W);i++)
        {
            if(!_tiles.ContainsKey((i,j)))continue;
            if(!gaps.TryGetValue((i,j),out var list))gaps.Add((i,j),list=new());
            list.Add((x,y));
        }
    }
}
#endif
