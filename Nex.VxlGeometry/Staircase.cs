using System;
using System.Numerics;

namespace Nex.VxlGeometry;

// Corners of an oriented, unit-size grid face, before splitting paint seams.
public readonly record struct Quad(int A, int B, int C, int D, int Color);

/// <summary>Fits straight segments to voxel boundary cross sections in all three axes.
/// No renderer, palette, asset format or device dependency. All coordinates are limb local.</summary>
public static class Staircase
{
    private const int MaxPitch = 8;
    private const int MaxIntervals = 6;
    private struct Link
    {
        public int Next, Prev, Upper;
    }
    private struct Fit
    {
        public int Rank;
        public Vector3 Move;
    }

    /// <summary>Updates the supplied fallback mesh in place. Returns the fitted vertex mask.
    /// Grid and mesh share indices. Limits below 0.2 mark a thin wall on that axis.</summary>
    public static bool[] Reconstruct(Vector3[] grid, Quad[] quads, Vector3[] mesh, Vector3[] limits)
    {
        int count = grid.Length;
        if (mesh.Length != count || limits.Length != count || ReferenceEquals(grid, mesh))
            throw new ArgumentException("Expected independent mesh and grid arrays of equal size.");
        var links = new Link[count];
        var fits = new Fit[count];
        var delta = new Vector3[count];
        var weight = new Vector3[count];
        var fitted = new bool[count];
        for (int axis = 0; axis < 3; axis++)
        {
            // A slice intersects unit faces at the midpoint of each axial edge.
            // Index the intersection by the lower vertex, never by a packed asset offset.
            for (int i = 0; i < count; i++) links[i] = new Link { Next = -1, Prev = -1, Upper = -1 };
            Array.Clear(fits);
            foreach (var q in quads)
            {
                int a = q.A, b = q.B, c = q.C, d = q.D;
                if (grid[a][axis] == grid[b][axis])
                {
                    if (grid[b][axis] == grid[c][axis]) continue;
                    (a, b, c, d) = (b, c, d, a);
                }
                if (grid[a][axis] > grid[b][axis]) (a, b, c, d) = (c, d, a, b);
                // a->b runs up, c->d down. Non-manifold corners terminate a trace.
                links[a].Upper = b;
                links[d].Upper = c;
                links[a].Next = links[a].Next == -1 ? d : -2;
                links[d].Prev = links[d].Prev == -1 ? a : -2;
            }
            for (int i = 0; i < count; i++)
            {
                int next = links[i].Next;
                if (next < 0 || links[i].Prev < 0 || links[next].Prev < 0 || links[next].Next < 0) continue;
                int after = links[next].Next;
                // A straight edge or an isolated right angle is not a staircase.
                var rise = grid[next] - grid[i];
                var run = grid[after] - grid[next];
                if (Vector3.Dot(rise, run) != 0) continue;
                Trace(i, rise, run, grid, links, fits);
            }
            for (int i = 0; i < count; i++)
            {
                if (fits[i].Rank == 0) continue;
                var mask = Vector3.One;
                mask[axis] = 0;
                delta[i] += fits[i].Move;
                weight[i] += mask;
            }
        }

        // Reuse the displacement buffer to retain the supplied fallback positions.
        // Each slice contributes only its two in-plane components. Paint seams and
        // neighbouring slices retain exactly the same point on their common edge.
        for (int i = 0; i < count; i++)
        {
            var correction = delta[i];
            delta[i] = mesh[i];
            if (weight[i] == Vector3.Zero) continue;
            var offset = mesh[i] - grid[i];
            for (int j = 0; j < 3; j++)
            {
                if (weight[i][j] == 0) continue;
                float bound = limits[i][j] < .2f ? limits[i][j] : .497f;
                offset[j] = Math.Clamp(correction[j] / weight[i][j], -bound, bound);
            }
            mesh[i] = grid[i] + offset;
            fitted[i] = true;
        }
        SurfaceFairing.Relax(quads, grid, mesh, limits, fitted, weight);
        GuardWinding(grid, quads, mesh, fitted, delta);
        return fitted;
    }

    // A few neighbouring slices may choose different slopes near a compound
    // curve. Smooth the reflected light across that transition, not the geometry.
    public static void FilterNormals(Quad[] faces, bool[] fitted, Vector3[] areaNormals)
    {
        var direction = new Vector3[areaNormals.Length];
        var sum = new Vector3[areaNormals.Length];
        static Vector3 Unit(Vector3 v) => v.LengthSquared() > .00001f ? Vector3.Normalize(v) : Vector3.Zero;
        for (int i = 0; i < direction.Length; i++) direction[i] = Unit(areaNormals[i]);
        void Pair(int a, int b)
        {
            if (!fitted[a] && !fitted[b]) return;
            float w = Math.Clamp((Vector3.Dot(direction[a], direction[b]) - .30f) * 2.5f, 0, 1);
            sum[a] += w * direction[b];
            sum[b] += w * direction[a];
        }
        for (int pass = 0; pass < 3; pass++)
        {
            Array.Clear(sum);
            foreach (var q in faces)
            {
                Pair(q.A, q.B); Pair(q.B, q.C); Pair(q.C, q.D); Pair(q.D, q.A);
            }
            for (int i = 0; i < direction.Length; i++)
                if (fitted[i]) direction[i] = Unit(3 * direction[i] + sum[i]);
        }
        for (int i = 0; i < direction.Length; i++)
            if (fitted[i]) areaNormals[i] = direction[i];
    }

    // Treat the first edge as a unit riser. Sample further risers in the same
    // direction, separated by horizontal treads. A valid digitized line with
    // slope m/n has a residual range strictly less than n at the riser bases.
    private static void Trace(int start, Vector3 rise, Vector3 run, Vector3[] grid, Link[] links, Fit[] fits)
    {
        Span<int> lengths = stackalloc int[MaxIntervals + 1];
        lengths[0] = 0;
        int at = links[start].Next;
        int bestM = 0, bestN = 0, bestEnd = 0;
        float center = 0;
        for (int m = 1; m <= MaxIntervals; m++)
        {
            int pitch = 0;
            while (links[at].Next >= 0 && links[at].Prev >= 0 &&
                   grid[links[at].Next] - grid[at] == run)
            {
                if (++pitch > MaxPitch) break;
                at = links[at].Next;
            }
            if (pitch == 0 || pitch > MaxPitch || links[at].Prev < 0 || links[at].Next < 0 ||
               grid[links[at].Next] - grid[at] != rise) break;
            int n = lengths[m] = lengths[m - 1] + pitch;
            at = links[at].Next;
            if (links[at].Prev < 0) break;
            int lo = 0, hi = 0;
            for (int j = 1; j < m; j++)
            {
                int r = j * n - lengths[j] * m;
                lo = Math.Min(lo, r);
                hi = Math.Max(hi, r);
            }
            if (hi - lo >= n) continue;
            if (m == 1)
            {
                // Two risers need matching flanks. Avoid shaving square recesses.
                int prev = links[start].Prev, next = links[at].Next;
                if (prev < 0 || next < 0 || grid[start] - grid[prev] != run || grid[next] - grid[at] != run) continue;
            }
            bestM = m; bestN = n; bestEnd = at;
            center = (lo + hi + n) * .5f;
        }
        if (bestM == 0) return;
        var normal = rise * bestN - run * bestM;
        var projection = normal / normal.LengthSquared();
        int rank = bestM * 64 + bestN;
        float band = (bestM + bestN) * .5f;
        // Extend along the two end treads only while inside the digital strip.
        int begin = start;
        for (int j = 0; j < MaxPitch; j++)
        {
            int prev = links[begin].Prev;
            if (prev < 0 || grid[begin] - grid[prev] != run || (j + 1) * bestM - center >= band) break;
            begin = prev;
        }
        bool tail = false;
        for (int i = begin; i >= 0; i = links[i].Next)
        {
            if (links[i].Next == -2 || links[i].Prev == -2) break;
            float residual = Vector3.Dot(grid[i] - grid[start], normal) - center;
            if (MathF.Abs(residual) >= band) break;
            var fit = new Fit { Rank = rank, Move = -residual * projection };
            if (fits[i].Rank < rank) fits[i] = fit;
            int upper = links[i].Upper;
            if (fits[upper].Rank < rank) fits[upper] = fit;
            tail |= i == bestEnd;
            int next = links[i].Next;
            if (tail && (next < 0 || grid[next] - grid[i] != run)) break;
        }
    }

    // A crease shared by conflicting fits must not turn either triangle inside
    // out. Verify the same short diagonal that the renderer will actually use.
    private static void GuardWinding(Vector3[] grid, Quad[] quads, Vector3[] mesh, bool[] fitted, Vector3[] fallback)
    {
        for (int pass = 0; pass < 4; pass++)
        {
            bool repaired = false;
            foreach (var q in quads)
            {
                if (!fitted[q.A] && !fitted[q.B] && !fitted[q.C] && !fitted[q.D]) continue;
                var a = mesh[q.A]; var b = mesh[q.B]; var c = mesh[q.C]; var d = mesh[q.D];
                var n = Vector3.Cross(grid[q.B] - grid[q.A], grid[q.D] - grid[q.A]);
                if (Vector3.DistanceSquared(a, c) > Vector3.DistanceSquared(b, d)) (a, b, c, d) = (b, c, d, a);
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), n) > .0001f &&
                   Vector3.Dot(Vector3.Cross(c - a, d - a), n) > .0001f) continue;
                mesh[q.A] = fallback[q.A]; mesh[q.B] = fallback[q.B]; mesh[q.C] = fallback[q.C]; mesh[q.D] = fallback[q.D];
                fitted[q.A] = fitted[q.B] = fitted[q.C] = fitted[q.D] = false;
                repaired = true;
            }
            if (!repaired) return;
        }
        // Pathological topology: prefer an intact limb to holes.
        fallback.CopyTo(mesh, 0);
        Array.Clear(fitted);
    }
}
