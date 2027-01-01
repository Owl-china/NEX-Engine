#if NEX_BETA
using System;
using Nex.Engine.Formats;

namespace Nex.App;

internal static class TerrainFamilies
{
    // Global indices depend on the theater and installed catalog version.
    internal static int FindFamily(this TileSetCatalog catalog,string name,int count)
    {
        int start=0;
        foreach(var set in catalog.Sets)
        {
            if(set.FileName.Equals(name,StringComparison.OrdinalIgnoreCase) && set.TilesInSet>=count)
                return start;
            start+=set.TilesInSet;
        }
        return -1;
    }
}

internal static class BridgeApproach
{
    internal static bool IsSupport(string? family) =>
        string.Equals(family,"ovrps",StringComparison.OrdinalIgnoreCase) ||
        string.Equals(family,"ovrpsb",StringComparison.OrdinalIgnoreCase);

    // Accept stock road art only when its four corners agree with the actual
    // roadbed. Retaining walls use their own relative height from the TMP.
    internal static bool Tile(TileSetCatalog catalog,string family,int index,int part,
        WeatherLabSlope slope,ref int tile,ref byte sub,ref byte z)
    {
        int start=catalog.FindFamily(family,index+1);
        if(start<0 || !catalog.TryResolveTile(start+index,out int set,out int id) ||
           catalog.GetTileVariant(set,id,0) is not {} tmp || (uint)part>=tmp.Images.Count ||
           tmp.Images[part] is not {IsEmpty:false} img)return false;
        bool head=family=="Ovrps";
        int level=head?img.Height:slope.Level;
        if((!head || img.TerrainType!=15) && WeatherLabSlope.FromRamp(level,img.RampType)!=slope)return false;
        tile=start+index;
        sub=(byte)part;
        z=(byte)level;
        return true;
    }
}
#endif
