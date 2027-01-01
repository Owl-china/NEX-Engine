#if NEX_BETA
using System;
using System.Numerics;
using System.Collections.Generic;

namespace Nex.App;

// One map, one catchment. Extend the existing flood fill onto the exposed bank.
// No flow vectors, collision cells or ice simulation state are written here.
internal sealed partial class SkirmishLandscape
{
    byte[]? backwater;

    void RegisterBasin(List<int> water)
    {
        backwater ??= new byte[_size*_size];
        foreach(int k in water)
        {
            int x=k%_size,y=k/_size;
            for(int j=Math.Max(0,y-3);j<=Math.Min(_size-1,y+3);j++)
            for(int i=Math.Max(0,x-3);i<=Math.Min(_size-1,x+3);i++)
            {
                int d=(i-x)*(i-x)+(j-y)*(j-y);
                int a=d<=3?255:d<=5?230:d<=8?156:d<=10?88:0;
                int p=j*_size+i;
                if(backwater[p]<a) backwater[p]=(byte)a;
            }
        }
    }

    float BasinNode(int x,int y) => backwater!=null && (uint)x<(uint)_size && (uint)y<(uint)_size
        ? backwater[y*_size+x]*(1f/255) : 0;

    // A corner belongs to four map squares. Both edges use precisely the same
    // value and vertex interpolation, including the one-cell inlets.
    float CornerWet(int x,int y) =>
        .25f*(BasinNode(x-1,y-1)+BasinNode(x,y-1)+BasinNode(x-1,y)+BasinNode(x,y));

    internal Vector4 BasinCorners(int x,int y) => backwater==null ? default :
        new(CornerWet(x,y),CornerWet(x+1,y),CornerWet(x,y+1),CornerWet(x+1,y+1));

    internal float BankAt(float px,float py)
    {
        if(backwater==null)return 0;
        float u=py/30+px/60, v=py/30-px/60;
        int x=(int)MathF.Floor(u),y=(int)MathF.Floor(v);
        return float.Lerp(float.Lerp(BasinNode(x,y),BasinNode(x+1,y),u-x),
                          float.Lerp(BasinNode(x,y+1),BasinNode(x+1,y+1),u-x),v-y);
    }
}

internal sealed partial class TemperateView
{
    internal SkirmishLandscape? Geography { get; set; }
}

internal sealed partial class OceanMesh
{
    // All colours are in the existing water vertex pipeline's byte domain.
    // Deltas go into the shared light grid, before sunlight and storm exposure.
    readonly record struct WaterOptics(Vector3 Deep,Vector3 Shelf,Vector3 Sand,Vector3 Delta,
        Vector3 DryShore,Vector3 Damp, float Foam,float BedContrast,float Cold)
    {
        internal static WaterOptics For(string? ext) => ext switch
        {
            ".sno" => new(new(0,-7,-6),new(29,30,27),new(16,19,21),new(3,4,4),
                new(128,141,151),new(47,45,40),.48f,.72f,1),
            ".des" => new(new(-4,-4,-7),new(32,42,28),new(38,27,14),new(6,-4,-7),
                new(159,133,98),new(52,35,21),.74f,.76f,0),
            ".tem" => new(new(-1,-1,-8),new(32,39,22),new(32,24,15),new(3,-1,-8),
                new(140,126,101),new(51,36,25),.81f,.79f,0),
            _ => new(default,new(38,48,28),new(52,32,19),default,
                new(147,133,111),new(37,22,11),1,1,0)
        };
    }

    // A mixed-climate map uses one water palette. Its dry edge still follows
    // the local ice climate, even if the floating ice texture is not ready.
    private static readonly WaterOptics SnowBank=WaterOptics.For(".sno");
    WaterOptics optics=WaterOptics.For(null);
    SkirmishLandscape? basinMap;

    // The daylight pass runs above the ocean mesh. Give it the same natural
    // coastline and freshwater limits, even across a mixed estuary.
    internal bool HasMarineLight => basinMap!=null && Laboratory==null && Floor!=null && Fresh?.Urban!=true;
    internal float MarineShare(int x,int y)
    {
        if(!HasMarineLight || Floor!.KindAt(x,y)==Nex.Core.WaterKind.None)return 0;
        var sky=MarineSky(x,y);
        if(sky==Vector4.Zero)return 0;
        var pools=basinMap!.BasinCorners(x,y);
        float fresh=Fresh?.Get(x,y).Sample(.5f,.5f).W ?? 0;
        return LakeWeight(sky,.5f,.5f)*(1-MathF.Max(fresh,LakeWeight(pools,.5f,.5f)));
    }

    // One RG pair per map texel. The GPU interpolates the two weights, not
    // discrete water kinds. Bake the actual bed material, not a screen mask.
    internal void WriteMarineLight(Span<byte> texel,int x,int y,byte coverage)
    {
        float marine=MarineShare(x,y);
        if(marine<=0)return;
        float sand=ShelfCover(Floor![x,y],x,y,OceanOptics.Config.ShelfRelief);
        texel[0]=(byte)(coverage*marine+.5f);
        texel[1]=(byte)(coverage*marine*sand+.5f);
    }

    internal void SetWaterOptics(SkirmishLandscape? geography,string extension)
    {
        ReleaseProjectionCache();
        basinMap=geography;
        optics=WaterOptics.For(geography==null ? null : extension);
    }

    static float LakeWeight(in Vector4 corners, float u, float v)
    {
        if(corners==Vector4.Zero)return 0;
        if(corners==Vector4.One)return 1;
        return float.Lerp(float.Lerp(corners.X,corners.Y,u),float.Lerp(corners.Z,corners.W,u),v);
    }
}
#endif
