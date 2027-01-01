#if NEX_BETA
using System;
using System.Buffers;
using Nex.Core;
using Nex.Engine.Formats;
using Nex.Engine.Rendering;

namespace Nex.App;

internal sealed partial class CliffSurface
{
    // Only the seven family bits are needed before material classification.
    // Bias the template datum so subtiles placed below their authored height fit too.
    internal const ushort Lane=(ushort)CliffTag.Ramp;
    internal static ushort Label(CliffTag family,int level,TmpFile tile,int sub)
    {
        if(family==CliffTag.Skip)return 0;
        var part=tile.Images[sub];
        if((family&CliffTag.Ramp)!=0 && part.TerrainType!=15)
        {
            if(!CliffRampTemplates.HasReturn(tile,part))return Lane;
            family=CliffTag.Ramp; // only the upright extension, never the horizontal road
        }
        int datum=level-part.Height;
        return (ushort)(((datum+TerrainHeight.CliffRise)<<7)|(int)family);
    }

    static bool Upright(IsoTileSurface source,int k)
    {
        int dy=source.Width*2;
        var depth=source.ZBuffer;
        return k>=dy && k<depth.Length-dy && (depth[k]==depth[k-dy] || depth[k]==depth[k+dy]);
    }

    // The winner of the native depth test owns both the diamond and its extra image.
    // Sample the same padded neighbourhood on either side of a page boundary.
    void Contours(byte[] output,byte[]? levels,float[]? slopeLift)
    {
        const byte face=CliffPixels.Face;
        var samples=ArrayPool<byte>.Shared.Rent(count);
        try
        {
            // Include the preceding tile for slope continuity. For snow, sample
            // the original ridge on both sides, even across page boundaries.
            int reach=Math.Min(30,pad-1);
            int radius=art.Snow && src.TileLabels!=null ? reach : 0;
            int side=Math.Max(1,radius);
            int rise=Math.Min(radius/2,pad-reach);
            for(int j=pad-Math.Max(1,reach+rise);j<=h-pad;j++)
            for(int i=pad-side;i<w-pad+side;i++)
            {
                int k=j*w+i;
                samples[k]=SampleCover(k,top+j,levels?[k]??0);
            }
            if(radius>0)SeparateSnow(samples,src.TileLabels!,radius,rise);
            ContinueShelf(samples,slopeLift,reach);
            var heights=CliffPixels.Heights(output,(w-2*pad)*(h-2*pad));
            int at=0;
            for(int j=pad;j<h-pad;j++)
            for(int i=pad;i<w-pad;i++)
            {
                int k=j*w+i;
                byte value=samples[k];
                if(value!=face && samples[k-1]==face && samples[k+1]==face &&
                    samples[k-w]==face && samples[k+w]==face && CanSeal(k))
                    value=face;
                // Zero is reserved for unknown depth. Encode the native rise in pixels,
                // not cell levels: rows of a vertical wall must resolve to one depth.
                int depth=src.ZBuffer[k];
                heights[at]=value==face && depth!=short.MinValue
                    ? (ushort)Math.Clamp(depth+15-(top+j),1,ushort.MaxValue) : (ushort)0;
                output[at++]=value;
            }
        }
        finally { ArrayPool<byte>.Shared.Return(samples); }
    }

    // A snowy cliff template contains both the rock and a flat snow diamond.
    // Only snow enclosed by the projected ridge can hide lower ground. A column
    // at an exposed end must taper with the rock, not follow the diamond tip.
    void SeparateSnow(byte[] samples,ushort[] labels,int radius,int rise)
    {
        int start=pad-radius;
        Span<int> ridge=stackalloc int[w];
        ridge.Fill(-1);
        for(int j=start-rise;j<h-pad;j++)
        {
            for(int i=pad-radius;i<w-pad+radius;i++)
            {
                int k=j*w+i;
                if((labels[k]&127)==(int)CliffTag.Rock && samples[k]==CliffPixels.Face)
                    ridge[i]=j;
            }
            if(j<start)continue;
            for(int i=pad;i<w-pad;i++)
            {
                int k=j*w+i;
                if(samples[k] is 0 or CliffPixels.Face || (labels[k]&127)!=(int)CliffTag.Rock)continue;
                if(!Supported(ridge,i,j,-1,radius,rise) || !Supported(ridge,i,j,1,radius,rise))
                    samples[k]=0;
            }
        }
        // Search at most half a diamond in either direction. A lower row
        // requires more inset at each end (one column per two native rows).
        static bool Supported(ReadOnlySpan<int> ridge,int i,int y,int step,int radius,int rise)
        {
            for(int d=1;d<=radius;d++)
            {
                int row=ridge[i+d*step];
                if(row>=0 && y-row<=Math.Min(rise,d*2))return true;
            }
            return false;
        }
    }

    // The inside edge of a rear-facing cliff often ends on the tip of a diamond.
    // Follow the adjoining high ground for at most one tile, across page seams.
    // A painted slope supplies its actual height even where there is no TMP underneath.
    void ContinueShelf(byte[] samples,float[]? slopeLift,int reach)
    {
        for(int i=pad;i<w-pad;i++)
        {
            int last=-1,crest=0;
            for(int j=pad-reach;j<h-pad;j++)
            {
                int k=j*w+i;
                byte value=samples[k];
                if(value!=0)
                {
                    last=j;
                    crest=value==CliffPixels.Face?0:value;
                    continue;
                }
                if(crest==0 || j-last>reach)continue;
                float lift=slopeLift?[k]??0;
                if((src.TileLabels?[k]??0)!=0 || (lift<=0 && Open(k)))
                {
                    crest=0;
                    continue;
                }
                // A generated slope under a TMP has its own absolute elevation.
                // Never add the two heights, or infer height from a palette colour.
                int support=(int)(Math.Max(src.HeightBuffer[k],lift)/15);
                if(support<=0){crest=0;continue;}
                if(j>=pad)samples[k]=(byte)Math.Min(crest,support);
            }
        }
    }

    bool Open(int k)=>src.Pixels[k*4+3]==0 || urban && src.Pixels[4*k]==(byte)UrbanSurface.Kind.Open;

    bool CanSeal(int k)
    {
        int label=src.TileLabels?[k]??0;
        if(Open(k) || label==Lane || ((CliffTag)label&CliffTag.Fissure)!=0)return false;
        // An isolated fleck inside a bank is not a navigable gap. Keep the water
        // and transparent channels of the actual terrain open.
        return tags[k]!=CliffTag.Skip || (label!=0 && ((CliffTag)label&CliffTag.Bank)!=0 && field[k].W>=.64f);
    }

    static int Datum(int label)=>(label>>7)-TerrainHeight.CliffRise;

    byte SampleCover(int k,int worldY,int z)
    {
        if(Open(k))return 0;
        int label=src.TileLabels?[k]??0;
        if(label==Lane)return 0;
        var family=(CliffTag)(label&127);
        if(label!=0 && z==0)z=EncodeRise(src.ZBuffer[k],worldY,Datum(label));
        if(tags[k]==CliffTag.Skip && (family&CliffTag.Cascade)==0 &&
            !(urban && family==(CliffTag.Rock|CliffTag.Bank) && z is >1 and <=FaceRise))return 0;
        if(family==CliffTag.Skip && z==0)
        {
            int n=nearest[k];
            if(n<0 || field[k].X<0)return 0;
            family=tags[n];
            if(!CliffKit.Face(tags[k]) && (family&(CliffTag.Ramp|CliffTag.Bank|CliffTag.Fissure))!=0)return 0;
        }
        return Cover(k,family,src.ZBuffer[k]+14-worldY,z);
    }

    static byte Shelf(int height)=>(byte)Math.Clamp(height/15,0,CliffPixels.Face-1);

    byte Cover(int k,CliffTag family,int height,int z)
    {
        const byte face=CliffPixels.Face;
        var edge=field[k];
        bool rock=CliffKit.Face(tags[k]);
        if((family&CliffTag.Fissure)!=0)
        {
            // Caverns have a separate water channel in Edges. Dark recesses
            // and the interior of a crevasse do not inherit an opaque roof.
            if((family&CliffTag.Bank)!=0)
                return edge.X>=0 && edge.Y>37 && coords[k].X<.35f ? face : (byte)0;
            return edge.X>=0 && RiftDrop(edge.Y,edge.X,lunar)<.5f ? face : (byte)0;
        }
        if((family&CliffTag.Material)==CliffTag.Wall)
        {
            if(rock)return face; // RestoreWalls already split the lane and the wall.
        }
        else if((family&CliffTag.Ramp)!=0)
        {
            // A sloping lane rises too. Only its upright shoulders and joined
            // return walls are solid. Keep the traversable surface clear.
            if(z==0)return rock ? face : (byte)0;
            if((z is >1 and <=FaceRise && Upright(src,k)) || (family!=CliffTag.Ramp && edge.X>=0))return face;
        }
        else if((family&CliffTag.Cascade)!=0)
        {
            return edge.X>=0 ? face : (byte)0;
        }
        else if(z is >1 and <=FaceRise || edge.X>=0)
            return face;
        // A rear-facing cliff can consist entirely of a high shelf.
        return z>FaceRise ? Shelf(height) : (byte)0;
    }
}
#endif
