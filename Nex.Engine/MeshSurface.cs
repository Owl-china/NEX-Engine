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
        SurfaceDepth? sunlight, float x, float y, float depth, ref Vector3 color, float unlit, float gear)
    {
        if (!TryMappedNormal(part, i0, i1, i2, w0, w1, w2, rgb, strength,
            out var geom, out var p, out _)) return fallback;
        var n = new Vector3(cos*p.X - sin*p.Y, sin*p.X + cos*p.Y, p.Z);
        float sky = .5f + .5f * Math.Clamp(n.Z, -1f, 1f);
        float ambient = Shading.FillLight * (1f + Shading.SkyContrast * (sky - .5f))
            * (1f - Shading.OcclusionStrength * (1f - ao));
        float key = Math.Clamp(Vector3.Dot(n, Shading.Sun), 0f, 1f);
        float visible = 1f;
        if (key > 0f && sunlight != null)
        {
            var normal = new Vector3(cos*geom.X - sin*geom.Y, sin*geom.X + cos*geom.Y, geom.Z);
            visible -= Shading.SelfShadow * sunlight.Occlusion(x, y, depth, normal);
        }
        if (Shading.NaturalLight)
        {
            if (unlit < 1f)
                color = Vector3.Lerp(Daylight(Shading, color, n, key, visible, ao, roughness, metal, gear),color,unlit);
            return 1f;
        }
        if (key <= 0f) return ambient;
        key *= visible;
        // 使用建筑光和斜俯视相机的半程向量。粗糙度控制高光宽度，金属度控制反射权重。
        float nh = Math.Clamp(Vector3.Dot(n, Shading.Half), 0f, 1f);
        float gloss = 1f - roughness;
        float exponent = 5f + 75f * gloss * gloss;
        float highlight = MathF.Pow(nh, exponent) * (.40f + .60f * metal) * (.55f + .45f * gloss);
        return ambient + key * (Shading.KeyLight + Shading.Gloss * highlight);
    }


// 贴图和显示缓冲为 sRGB，只有光能与反射在近似线性的色域中相加。
    // 查找表在进图时只生成一遍，方向帧和调光器复用。
    private static class SurfaceColor
    {
        const int Size=4096;
        static readonly float[] In=Curve(false), Out=Curve(true);
        static float[] Curve(bool encode)
        {
            var v=new float[Size+1];
            for(int k=0;k<=Size;k++)
            {
                float x=k/(float)Size;
                v[k]=encode ? (x<=.0031308f ? x*12.92f : 1.055f*MathF.Pow(x,1f/2.4f)-.055f)
                            : (x<=.04045f ? x/12.92f : MathF.Pow((x+.055f)/1.055f,2.4f));
            }
            return v;
        }
        static int Key(float x) => (int)(Math.Clamp(x,0f,1f)*Size+.5f);
        internal static Vector3 Linear(Vector3 c) => new(In[Key(c.X)],In[Key(c.Y)],In[Key(c.Z)]);
        internal static Vector3 Display(Vector3 c)
        {
            // 只压缩接近过曝的亮部，沿同一比例保留所属色。
            float peak=MathF.Max(c.X,MathF.Max(c.Y,c.Z));
            if (peak>.74f)
                c *= (1f-.0676f/(peak-.48f))/peak;
            return new(Out[Key(c.X)],Out[Key(c.Y)],Out[Key(c.Z)]);
        }
    }

    // 方向帧烘焙使用固定的正交视线。天空补光随法线方向变化，直射沿用建筑主光。
    // GGX 分布使用 Smith 遮蔽，粗糙度下限和有限光源避免微小零件闪烁。
    internal static Vector3 Daylight(MeshShading light,Vector3 color,Vector3 normal,
        float cosine,float visible,float ao,float roughness,float metal,float gear=0f)
    {
        var albedo=SurfaceColor.Linear(color);
        float sky=Math.Clamp(normal.Z,-1f,1f);
        float occlusion=1f-light.OcclusionStrength*(1f-ao);
        float nv=Math.Clamp(Vector3.Dot(normal,ViewDirection),.045f,1f);
        float r=Math.Clamp(roughness,.36f,1f);
        float a2=r*r*r*r;
        float gloss=light.Gloss;
        float bounce=light.FillLight*light.FillLight*occlusion;
        var ambient=Vector3.Lerp(new Vector3(1.025f,.985f,.925f),new Vector3(.845f,.946f,1.088f),sky*.5f+.5f);
        var radiance=albedo*ambient*(bounce*(1f+sky*light.SkyContrast)*(1f-.46f*metal));

        // 蒙版 B 标记靠近地面的行走机构。地表漫反射随入射光、朝向和遮蔽变化。
        // 保留接缝，向阳面少补，补光不参与高光、轮廓、阴影或炮组深度计算。
        if (gear > 0f && light.GearFill > 0f)
        {
            float incident = .80f * light.FillLight * light.FillLight
                + .80f * light.KeyLight * light.KeyLight * MathF.Max(0f,light.Sun.Z);
            float hemisphere = Math.Clamp(1f - .82f * sky, .18f, 1.20f);
            float shade = 1f - .70f * cosine * visible;
            float diffuse = gear * light.GearFill * incident * hemisphere * shade * occlusion
                * (.55f + .45f * ao) * (1f - .34f * metal);
            radiance += albedo * new Vector3(1.015f, .99f, .955f) * diffuse;
        }

        // 金属表面反射环境，粗糙表面看到更宽、更暗的天空。
        float reflectedElevation=2f*nv*sky-ViewDirection.Z;
        float horizon=Math.Clamp(.5f+reflectedElevation*(1.2f-.82f*r),0f,1f);
        var env=Vector3.Lerp(new Vector3(.26f,.245f,.22f),new Vector3(.86f,.985f,1.19f),horizon);
        var f0=Vector3.Lerp(new Vector3(.035f),albedo,metal);
        radiance+=f0*env*(bounce*gloss*(1f-.56f*r)*(.36f+metal));
        if (cosine>0f && visible>0f)
        {
            float nh=Math.Clamp(Vector3.Dot(normal,light.Half),0,1);
            float vh=Math.Clamp(Vector3.Dot(ViewDirection,light.Half),0,1);
            float g=1f-vh;
            var fr=f0+(Vector3.One-f0)*(g*g*g*g*g);
            float d=1f+(a2-1f)*nh*nh;
            float smith=.5f/(cosine*MathF.Sqrt(a2+(1f-a2)*nv*nv)+nv*MathF.Sqrt(a2+(1f-a2)*cosine*cosine));
            float reflection=a2*smith/(d*d);
            reflection/=1f+.092f*reflection;
            var diffuse=albedo*(1f-metal)*(Vector3.One-fr);
            var specular=fr*(reflection*gloss);
            var sunlight=new Vector3(1.04f,1f,.938f)*(light.KeyLight*light.KeyLight*cosine*visible);
            radiance+=(diffuse+specular)*sunlight;
        }
        return SurfaceColor.Display(radiance);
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
            var point = FromView(sx, sy, depth);
            float z = point.Z;
            float u = (point.X + Slope.X*z) * Scale + Center;
            float v = (point.Y + Slope.Y*z) * Scale + Center;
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
