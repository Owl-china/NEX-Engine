#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.App;

// All instances of a peak share one downsampled image. Alpha weighting keeps the
// sky outside its silhouette from producing dark fringes around the ridge.
internal sealed class SkirmishMountainPeak
{
    internal readonly MountainAsset Asset;
    internal readonly int Width, Height;
    internal readonly byte[] Rgba;
    internal readonly (int U,int V)[][] Footprints;
    internal static readonly (int X,int Y)[] Offsets=[(0,4),(0,0),(-8,4),(8,4)];

    internal SkirmishMountainPeak(MountainAsset asset, byte[] source, int width)
    {
        Asset = asset;
        int w = asset.PreviewWidth, h = asset.PreviewHeight;
        Width=Math.Clamp(width,56,160);
        Height=Math.Max(1,(h*Width+w/2)/w);
        Rgba=new byte[Width*Height*4];
        for (int y=0;y<Height;y++)
        for (int x=0;x<Width;x++)
        {
            int r=0,g=0,b=0,a=0,n=0;
            for (int j=y*h/Height;j<(y+1)*h/Height;j++)
            for (int i=x*w/Width;i<(x+1)*w/Width;i++)
            {
                int k=(j*w+i)*4, alpha=source[k+3];
                r+=source[k]*alpha; g+=source[k+1]*alpha; b+=source[k+2]*alpha;
                a+=alpha; n++;
            }
            if (a==0 || a/n==0) continue;
            int p=(y*Width+x)*4;
            Rgba[p]=(byte)(r/a); Rgba[p+1]=(byte)(g/a);
            Rgba[p+2]=(byte)(b/a); Rgba[p+3]=(byte)(a/n);
        }
        Footprints=Array.ConvertAll(Offsets,shift=>Footprint(shift.X,shift.Y));
    }

    private (int,int)[] Footprint(int dx,int dy)
    {
        var cells=new HashSet<(int,int)>();
        for (int y=0;y<Height;y++)
        for (int x=0;x<Width;x++)
        {
            if (Rgba[(y*Width+x)*4+3]==0) continue;

            // Inverse projection of all four corners, rounding outwards. The
            // resulting small set covers every nontransparent pixel at any zoom.
            int px=x-Width/2+dx,py=y-Height/2+dy;
            for (int j=py;j<=py+1;j++)
            for (int i=px;i<=px+1;i++)
                cells.Add(((int)Math.Floor((2*j+i)/30d),(int)Math.Floor((2*j-i)/30d)));
        }
        return [..cells];
    }
}

internal static class SkirmishMountainSites
{
    // (X-Y)*30, (X+Y-Level)*15 project to (2X-Level,2Y-Level) on a half-cell
    // grid. A road or playable tile at ANY elevation vetoes the entire shared
    // area, including odd-level overlaps. Empty map corners are never eligible.
    internal readonly record struct Site(MapTileEntry Cell,SkirmishMountainPeak Peak,int X,int Y)
    {
        // 图块中心并非山脚。反解实际像素左上角，保留偏移、原图裁切、16 像素上缘和末行补齐。
        internal MountainPlacement Placement
        {
            get
            {
                var asset = Peak.Asset;
                float sx = Peak.Width / (4f * asset.PreviewWidth);
                float sy = Peak.Height / (4f * asset.PreviewHeight);
                float u = (X - Peak.Width/2 - asset.Left*sx) / 60f;
                float v = (Y - Peak.Height/2 - asset.Top*sy) / 30f + Cell.Level*.5f;
                return new(asset, v+u, v-u, sx, sy, Cell.Level);
            }
        }
    }
    internal static List<Site> Find(
        GameWorld world, MapFile map, IReadOnlyList<SkirmishMountainPeak> peaks, int limit)
    {
        var sites=new List<Site>();
        if (limit <= 0 || peaks.Count==0) return sites;
        limit=Math.Min(64,limit);
        var reserved=new HashSet<(int,int)>();
        foreach (var overlay in map.Overlays) reserved.Add((overlay.X,overlay.Y));
        foreach (var spawn in map.Waypoints.Values) reserved.Add((spawn.X,spawn.Y));
        foreach (var building in map.Structures) reserved.Add((building.X,building.Y));
        foreach (var unit in map.Units) reserved.Add((unit.X,unit.Y));
        foreach (var unit in map.Infantry) reserved.Add((unit.X,unit.Y));
        foreach (var building in world.Structures)
            for (int j=0;j<building.Height;j++)
            for (int i=0;i<building.Width;i++) reserved.Add((building.X+i,building.Y+j));
        foreach (var unit in world.Units) reserved.Add(((int)MathF.Round(unit.X),(int)MathF.Round(unit.Y)));

        const int pad=byte.MaxValue+1;
        int stride=2*world.Width+pad, rows=2*world.Height+pad;
        byte[] mask=new byte[checked(stride*rows)];
        var candidates=new List<MapTileEntry>();
        foreach (var cell in map.Tiles)
        {
            int x=cell.X, y=cell.Y;
            if ((uint)x>=world.Width || (uint)y>=world.Height) continue;
            bool rock=world.TerrainAt(x,y)==TerrainType.Rock && world.OreAt(x,y)==0 && !reserved.Contains((x,y));
            int u=2*x-cell.Level+pad,v=2*y-cell.Level+pad;
            int k=v*stride+u;
            byte bit=rock ? (byte)1 : (byte)2;
            mask[k]|=bit; mask[k-1]|=bit; mask[k-stride]|=bit; mask[k-stride-1]|=bit;
            if (rock) candidates.Add(cell);
        }

        // Prefer wide rock shelves, then continue along their ridges. Store
        // only one fitting shape per cell. The rendering order follows depth.
        var available=new List<Site>();
        foreach(var cell in candidates)
        {
            int u=2*cell.X-cell.Level+pad,v=2*cell.Y-cell.Level+pad;
            int center=v*stride+u;
            if(mask[center]!=1 || mask[center-1]!=1 || mask[center-stride]!=1 || mask[center-stride-1]!=1) continue;
            int start=(cell.X*31+cell.Y*17)%peaks.Count;
            int best=0;
            Site choice=default;
            for (int j=0;j<peaks.Count;j++)
            {
                var peak=peaks[(start+j)%peaks.Count];
                if (peak.Width<=best) continue;
                for(int d=0;d<peak.Footprints.Length;d++)
                {
                    var footprint=peak.Footprints[d];
                    bool fits=footprint.Length>0;
                    foreach (var (du,dv) in footprint)
                    {
                        if ((uint)(u+du)>=stride || (uint)(v+dv)>=rows || mask[(v+dv)*stride+u+du]!=1)
                        { fits=false; break; }
                    }
                    if (!fits) continue;
                    var shift=SkirmishMountainPeak.Offsets[d];
                    choice=new(cell,peak,(cell.X-cell.Y)*30+shift.X,(cell.X+cell.Y-cell.Level)*15+shift.Y);
                    best=peak.Width;
                    break;
                }
            }
            if(best>0) available.Add(choice);
        }
        var scores=new int[available.Count];
        for(int i=0;i<scores.Length;i++) scores[i]=available[i].Peak.Width;
        while(sites.Count<limit)
        {
            int pick=-1;
            for(int i=0;i<scores.Length;i++)
                if(scores[i]>0 && (pick<0 || scores[i]>scores[pick])) pick=i;
            if(pick<0) break;
            var chosen=available[pick];
            sites.Add(chosen);
            for(int i=0;i<scores.Length;i++)
            {
                if(scores[i]==0) continue;
                var next=available[i];
                float dx=(next.X-chosen.X)*2f/(next.Peak.Width+chosen.Peak.Width);
                float dy=(next.Y-chosen.Y)*2f/(next.Peak.Height+chosen.Peak.Height);
                float d=dx*dx+dy*dy;
                if(d<.36f) scores[i]=0;
                else if(d<1.7f) scores[i]=next.Peak.Width*2;
            }
        }
        sites.Sort((a,b)=>a.Y.CompareTo(b.Y));
        return sites;
    }
}
#endif
