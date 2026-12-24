using System;
using System.Numerics;

namespace Nex.VxlGeometry;

public static class SurfaceFairing
{
    // A pair of opposite edges should agree on a straight ramp. When the
    // independent slice fits disagree, distribute the discrepancy across all
    // four corners simultaneously. An extruded stair profile has zero error.
    internal static void Relax(Quad[] faces, Vector3[] grid, Vector3[] mesh, Vector3[] limits,
        bool[] fitted, Vector3[] corrections)
    {
        var count = new int[grid.Length];
        foreach (var q in faces)
        {
            count[q.A]++; count[q.B]++; count[q.C]++; count[q.D]++;
        }

        for (int pass=0;pass<7;pass++)
        {
            Array.Clear(corrections);
            foreach (var q in faces)
            {
                if (!fitted[q.A] && !fitted[q.B] && !fitted[q.C] && !fitted[q.D]) continue;
                var a=mesh[q.A]; var b=mesh[q.B]; var c=mesh[q.C]; var d=mesh[q.D];
                var closure=(a-b)+(c-d);
                var step=closure*.32f;
                corrections[q.A]-=step; corrections[q.C]-=step;
                corrections[q.B]+=step; corrections[q.D]+=step;
            }
            for (int i=0;i<mesh.Length;i++)
            {
                if (!fitted[i] || corrections[i].LengthSquared()<1e-12f) continue;
                var bound=limits[i];
                for (int j=0;j<3;j++) if (bound[j]>=.2f) bound[j]=.497f;
                var offset=mesh[i]-grid[i]+corrections[i]/count[i];
                mesh[i]=grid[i]+Vector3.Clamp(offset,-bound,bound);
            }
        }
    }

    // Blend shading across the join between fitted and unfitted regions.
    // All faces touching a ramp participate, including colour boundaries.
    public static bool[] ShadingRegion(Quad[] faces, bool[] fitted)
    {
        var region=(bool[])fitted.Clone();
        foreach (var q in faces)
            if (fitted[q.A] || fitted[q.B] || fitted[q.C] || fitted[q.D])
                region[q.A]=region[q.B]=region[q.C]=region[q.D]=true;
        return region;
    }
}
