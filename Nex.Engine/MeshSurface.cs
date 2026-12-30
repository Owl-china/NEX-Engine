using System;
using System.Numerics;
using Nex.Engine.Formats;

namespace Nex.Engine;

public sealed partial class MeshModel
{
    // 法线与 ORM 均按线性数据处理。旧路径和逐样本受光共用同一切线基。
    private static bool TryMappedNormal(MeshPart part, int i0, int i1, int i2, float w0, float w1, float w2,
        Vector3 rgb, float strength, out Vector3 n, out Vector3 mapped, out bool flat)
    {
        n = mapped = default;
        flat = false;
        var local = rgb * 2f - Vector3.One;
        const float neutral = 1.001f / 255f;
        if (MathF.Abs(local.X) <= neutral) local.X = 0f;
        if (MathF.Abs(local.Y) <= neutral) local.Y = 0f;
        if (local.Z <= 0f) return false;
        flat = local.X == 0f && local.Y == 0f;

        n = Interpolate(part.Normals, 3, i0, i1, i2, w0, w1, w2);
        var t = Interpolate(part.Tangents, 4, i0, i1, i2, w0, w1, w2);
        if (n.LengthSquared() < 1e-10f) return false;
        n = Vector3.Normalize(n);
        if (flat) { mapped = n; return true; }
        t -= n * Vector3.Dot(n, t);
        if (t.LengthSquared() < 1e-10f) return false;
        t = Vector3.Normalize(t);
        var b = Vector3.Cross(n, t) * part.Tangents[i0 * 4 + 3];
        var perturbed = n * local.Z + (t * local.X + b * local.Y) * strength;
        var length = perturbed.LengthSquared();
        if (!float.IsFinite(length) || length < 1e-10f) return false;
        mapped = perturbed / MathF.Sqrt(length);
        return true;
    }

    private float SurfaceLight(MeshPart part, int i0, int i1, int i2, float w0, float w1, float w2,
        float cos, float sin, Vector3 rgb, float strength, float fallback, float ao, float roughness, float metal,
        SurfaceDepth? sunlight, float x, float y, float depth)
    {
        if (!TryMappedNormal(part, i0, i1, i2, w0, w1, w2, rgb, strength,
            out var geom, out var p, out _)) return fallback;
        var n = new Vector3(cos*p.X - sin*p.Y, sin*p.X + cos*p.Y, p.Z);
        float sky = .5f + .5f * Math.Clamp(n.Z, -1f, 1f);
        float ambient = Shading.FillLight * (1f + Shading.SkyContrast * (sky - .5f))
            * (1f - Shading.OcclusionStrength * (1f - ao));
        float key = Math.Clamp(Vector3.Dot(n, Shading.Sun), 0f, 1f);
        if (key <= 0f) return ambient;
        if (sunlight != null)
        {
            var normal = new Vector3(cos*geom.X - sin*geom.Y, sin*geom.X + cos*geom.Y, geom.Z);
            key *= 1f - Shading.SelfShadow * sunlight.Occlusion(x, y, depth, normal);
        }
        // 使用建筑光和斜俯视相机的半程向量。粗糙度控制高光宽度，金属度控制反射权重。
        float nh = Math.Clamp(Vector3.Dot(n, Shading.Half), 0f, 1f);
        float gloss = 1f - roughness;
        float exponent = 5f + 75f * gloss * gloss;
        float highlight = MathF.Pow(nh, exponent) * (.40f + .60f * metal) * (.55f + .45f * gloss);
        return ambient + key * (Shading.KeyLight + Shading.Gloss * highlight);
    }

    // 与建筑一致的太阳投影。屏幕投影的精确逆变换还原表面点，斜率补偿减少亮面自遮挡。
    private sealed class SurfaceDepth
    {
        public readonly Vector2 Slope;
        public readonly float[] Depth;
        public readonly float Scale;
        public readonly int Side;
        public readonly float Center;

        public SurfaceDepth(Vector2 slope, float scale, int side)
        {
            Slope = slope;
            Scale = scale;
            Side = side;
            Center = .5f * side;
            Depth = new float[checked(side * side)];
            Array.Fill(Depth, float.MinValue);
        }

        public float Occlusion(float sx, float sy, float depth, Vector3 normal)
        {
            float z = (depth - 2f * sy) / 3f;
            float u = (sy + z + sx * .5f + Slope.X*z) * Scale + Center;
            float v = (sy + z - sx * .5f + Slope.Y*z) * Scale + Center;
            int x = (int)u, y = (int)v;
            if (x < 1 || y < 1 || x >= Side-1 || y >= Side-1) return 0;
            float den = normal.Z - Slope.X*normal.X - Slope.Y*normal.Y;
            if (den <= .04f) return 0;
            float gradX = normal.X / (Scale * den), gradY = normal.Y / (Scale * den);
            float limit = z + (u-x-.5f)*gradX + (v-y-.5f)*gradY + .62f / Scale;
            int k = x + y * Side;
            float occluded = 0;
            for (int r=-1; r<=1; r++)
            {
                float test = limit - r*gradY;
                int at = k + r*Side;
                float row = (Depth[at-1] > test+gradX ? 1 : 0) + (Depth[at] > test ? 2 : 0)
                    + (Depth[at+1] > test-gradX ? 1 : 0);
                occluded += row * (r == 0 ? 2 : 1);
            }
            return occluded / 16f;
        }
    }

    // 固定内存上限。根据投影的最大半径适配车辆，避免极端模型扩大烘焙画布。
    private SurfaceDepth? CastSurfaceShadow(Predicate<MeshPart> include, float cos, float sin)
    {
        if (Shading.SelfShadow <= 0 || Shading.Surface == null || Shading.Sun.Z <= .1f || NormalStrength <= 0)
            return null;
        var slope = new Vector2(-Shading.Sun.X, -Shading.Sun.Y) / Shading.Sun.Z;
        float radius = 0;
        foreach (var part in _parts)
        {
            if (!include(part)) continue;
            var p = part.Positions;
            for (int i = 0; i+2 < p.Length; i+=3)
            {
                float x = p[i] - _centerX, y = p[i+1] - _centerY, z = p[i+2] - _groundZ;
                radius = MathF.Max(radius, MathF.Abs(cos*x - sin*y + slope.X*z));
                radius = MathF.Max(radius, MathF.Abs(sin*x + cos*y + slope.Y*z));
            }
        }
        if (!float.IsFinite(radius) || radius < 1e-5f) return null;
        const int side = 192;
        float density = MathF.Min((side*.5f - 3f) / radius, 144f / _extentXy);
        var map = new SurfaceDepth(slope, density, side);
        foreach (var part in _parts)
            if (include(part))
                RasterizePart(part, cos, sin, density, -map.Center, -map.Center, side, side, map.Depth,
                    Array.Empty<byte>(), false, sunlight: map, fromLight: true);
        return map;
    }
}
