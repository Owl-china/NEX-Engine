#if NEX_BETA
using System;
using System.IO;
using System.Numerics;
using AssetRipper.TextureDecoder.Bc;
using AssetRipper.TextureDecoder.Rgb.Formats;
using Nex.Engine.Formats;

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

        // Four columns by three rows, in meadow00..11 order. Each crown retains
        // its own colour and coverage, including the separately filtered 1x mip.
        static readonly Lazy<Bc7Dds?> tufts = new(LoadTufts);
        static readonly Lazy<byte[]?> fine = new(() => TuftPixels(0));
        static readonly Lazy<byte[]?> coarse = new(() => TuftPixels(1));
        public static byte[]? TuftsAt(int scale) => (scale==1 ? coarse : fine).Value;

        static Bc7Dds? LoadTufts()
        {
            string file=Path.Combine(AppContext.BaseDirectory,"Assets","GroundV4","tem","PastureTufts.dds");
            if(GroundV4Layout.Counts[0]!=12 || !File.Exists(file))return null;
            try { return Bc7Dds.Ground(file,4096,1536,2); }
            catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                Console.WriteLine($"GroundV4 tuft fallback: {e.Message}");
                return null;
            }
        }

        static byte[]? TuftPixels(int mip)
        {
            if(tufts.Value is not {} map)return null;
            Bc7.Decompress<ColorRGBA<byte>,byte>(map.Blocks(mip),map.Width>>mip,map.Height>>mip,out byte[] rgba);
            return rgba;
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
            return Mix(ground,crown,.71f*cover);
        }

        // Weight each crown by its own coverage before the regional crossfade.
        // A bare patch in one variant must never tint the other one's grass.
        Vector3 TuftColor(Vector3 grass,byte[] crowns,float cover)
        {
            var (a,b,t)=GroundV4Layout.Pair(0,patch);
            int w=factor==1 ? 512 : 1024;
            int row=sample4 & -(w*4);
            int origin=sample4+3*row;
            Vector3 Delta(int variant)
            {
                int p=origin+4*w*((variant&3)+(variant>>2)*(2*w));
                int alpha=crowns[p+3];
                if(alpha<2)return Vector3.Zero;
                return (new Vector3(crowns[p],crowns[p+1],crowns[p+2])-grass)*alpha;
            }
            var delta=t<=0 ? Delta(a) : t>=1 ? Delta(b) : Vector3.Lerp(Delta(a),Delta(b),t);
            return grass+delta*(cover*(.96f/255f));
        }
    }
}
#endif
