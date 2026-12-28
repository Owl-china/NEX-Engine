#if NEX_BETA
using System;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

internal sealed partial class OceanMesh
{
    // Use the existing black-eye shader, with the same water vertices and depth as the hull.
    // Projection jobs own disjoint ranges. Compact only visible ranges after the jobs join.
    private sealed class GyreSurface(SeaGyre site) : IDisposable
    {
        public readonly SeaGyre Site=site;
        public readonly SeafloorVertex[] Vertices=new SeafloorVertex[MaxPoints];
        public readonly bool[] Visible=new bool[MaxProjectionTiles];
        private readonly Texture _noise=CurrentField.Texture();
        public void Dispose()=>_noise.Dispose();

        public void Draw(SpriteRenderer renderer,WaterGrid grid,int first,int count,float time)
        {
            int tiles=0, perTile=grid.VerticesPerTile;
            for (int slot=first;slot<first+count;slot++)
            {
                if (!Visible[slot]) continue;
                if (slot!=tiles) Array.Copy(Vertices,slot*perTile,Vertices,tiles*perTile,perTile);
                tiles++;
            }
            if (tiles!=0) renderer.DrawLabSeabed(grid,tiles,Vertices,_noise,
                new SeafloorLight { Mode=new(1,time,LabFloor.Gyre,0) });
        }
    }

    private GyreSurface? _gyre;
    internal void PrepareGyre(SpriteRenderer renderer,SeaGyre site)
    {
        renderer.PrepareSeafloor();
        _gyre?.Dispose();
        _gyre=new(site);
    }
}
#endif
