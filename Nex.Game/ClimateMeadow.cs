#if NEX_BETA
using System;
using System.IO;
using System.Numerics;

namespace Nex.App;

internal sealed partial class TemperateHd
{
    // Match the base atlas projection. Only decode the tiers requested by land chunks.
    static class Pasture
    {
        static readonly Lazy<Material?> sheet = new(() => Load(Path.Combine(
            AppContext.BaseDirectory,"Assets","GroundV4","tem","Pasture.dds")));
        static readonly Lazy<byte[]?> full = new(() => sheet.Value?.Level(0));
        static readonly Lazy<byte[]?> halfSize = new(() => sheet.Value?.Level(1));
        static readonly Lazy<byte[]?> quarterSize = new(() => sheet.Value?.Level(2));

        public static byte[]? At(int scale) => (scale==4 ? full : scale==2 ? halfSize : quarterSize).Value;

        // Like meadow00..11, masks use the fine V4 plane at both 2x and 4x.
        static readonly Lazy<Material?> tufts = new(() => Load(Path.Combine(
            AppContext.BaseDirectory,"Assets","GroundV4","tem","PastureTufts.dds")));
        static readonly Lazy<byte[][]?> fine = new(() => Masks(0));
        static readonly Lazy<byte[][]?> coarse = new(() => Masks(1));
        public static byte[][]? TuftsAt(int scale) => (scale==1 ? coarse : fine).Value;

        // Four quadrants per channel, in meadow index order. Unpack once
        // so the masks can share sample4 and the meadow's variant selection.
        static byte[][]? Masks(int mip)
        {
            if(GroundV4Layout.Counts[0]!=12 || tufts.Value is not {} material)return null;
            var rgba=material.Level(mip);
            int w=1024>>mip,h=w/2;
            var planes=new byte[12][];
            for(int k=0;k<planes.Length;k++)
            {
                var plane=planes[k]=new byte[w*h];
                int x0=(k&1)*w,y0=((k>>1)&1)*h;
                for(int y=0;y<h;y++)
                {
                    int row=4*((y+y0)*2*w+x0)+(k>>2);
                    for(int x=0;x<w;x++)plane[y*w+x]=rgba[row+4*x];
                }
            }
            return planes;
        }

        static Material? Load(string file)
        {
            if(!File.Exists(file))return null;
            try { return new Material(file,2048); }
            catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                Console.WriteLine($"GroundV4 pasture fallback: {e.Message}");
                return null;
            }
        }
    }

    public sealed partial class Chunk
    {
        // Use classification before BrokenCover breaks up the soil. Bare soil, sand
        // and defined bank pixels must not acquire grass through the breakup field.
        float TurfCover(Vector4 landMix,float distance,float bank)
        {
            float meadow=1-arid-ice;
            if(meadow<=0 || distance>=-1.32f || bank>=.015f)return 0;
            return meadow*Smooth(-1.32f,-1.57f,distance)*Smooth(.015f,0,bank)
                *Smooth(.94f,.16f,landMix.X+landMix.Z);
        }

        Vector3 PastureColor(Vector3 ground,byte[] sheet,int pixel,float cover)
        {
            // Lookup shares both world phases and the irregular transition of the soil.
            // Keep regional tones, roots and forest shade under the straw and leaf detail.
            var tuft=Lookup(sheet,pixel);
            var crown=tuft+new Vector3(4,4,3)+(ground-new Vector3(89,87,52))*.36f;
            return Mix(ground,crown,.63f*cover);
        }

        // Weight each crown by its own coverage before the regional crossfade.
        // A bare patch in one variant must never tint the other one's grass.
        Vector3 TuftColor(Vector3 grass,V4Atlas meadow,byte[][] masks,float cover)
        {
            var (a,b,t)=GroundV4Layout.Pair(0,patch);
            int p=sample4>>2;
            float wa=(1-t)*masks[a][p],wb=t*masks[b][p];
            if(wa+wb==0)return grass;
            Vector3 Crown(int variant)
            {
                var detail=meadow.Read(0,sample4,variant,factor!=1);
                float straw=Smooth(48,117,detail.X);
                return detail+new Vector3(5,6,2)+new Vector3(21,16,8)*straw;
            }
            var delta=Vector3.Zero;
            if(wa>0)delta+=(Crown(a)-grass)*wa;
            if(wb>0)delta+=(Crown(b)-grass)*wb;
            return grass+delta*(cover*(.96f/255f));
        }
    }
}
#endif
