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
        float cos, float sin, Vector3 rgb, float strength, float fallback, float ao, float roughness, float metal)
    {
        if (!TryMappedNormal(part, i0, i1, i2, w0, w1, w2, rgb, strength,
            out _, out var p, out _)) return fallback;
        var n = new Vector3(cos*p.X - sin*p.Y, sin*p.X + cos*p.Y, p.Z);
        float sky = .5f + .5f * Math.Clamp(n.Z, -1f, 1f);
        float ambient = Shading.FillLight * (1f + Shading.SkyContrast * (sky - .5f))
            * (1f - Shading.OcclusionStrength * (1f - ao));
        float key = Math.Clamp(Vector3.Dot(n, Shading.Sun), 0f, 1f);
        if (key <= 0f) return ambient;
        // 使用建筑光和斜俯视相机的半程向量。粗糙度控制高光宽度，金属度控制反射权重。
        float nh = Math.Clamp(Vector3.Dot(n, Shading.Half), 0f, 1f);
        float gloss = 1f - roughness;
        float exponent = 5f + 75f * gloss * gloss;
        float highlight = MathF.Pow(nh, exponent) * (.40f + .60f * metal) * (.55f + .45f * gloss);
        return ambient + key * (Shading.KeyLight + Shading.Gloss * highlight);
    }
}
