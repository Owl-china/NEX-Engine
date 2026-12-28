#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.Engine;

public sealed partial class VoxelSurface
{
    // 仅在拖框切到模型外接框时检查。VXL 面按四个顶点存储，正交投影后是平行四边形。
    // 在屏幕两轴和两条边的法向上检查分离轴，避免空翼角被选中或按放大后的像素面积逐点投射。
    public bool IntersectsBox(in Matrix4x4 transform, float left, float top, float right, float bottom)
    {
        var center = new Vector2(left + right, top + bottom) * .5f;
        var half = new Vector2(right - left, bottom - top) * .5f;
        var m = transform;
        Vector2 Project(int index)
        {
            var p = Vector3.Transform(_vertices[index], m);
            return new Vector2(p.X, p.Y);
        }
        static bool Outside(Vector2 edge, Vector2 other, Vector2 d, Vector2 half)
        {
            var n = new Vector2(-edge.Y, edge.X);
            return MathF.Abs(Vector2.Dot(d, n)) >= Vector2.Dot(half, Vector2.Abs(n)) +
                MathF.Abs(Vector2.Dot(other, n));
        }

        for (int i = 0; i < _vertices.Length; i += 4)
        {
            var p = Project(i);
            var a = (Project(i + 1) - p) * .5f;
            var b = (Project(i + 3) - p) * .5f;
            var d = p + a + b - center;
            var span = half + Vector2.Abs(a) + Vector2.Abs(b);
            if (MathF.Abs(d.X) >= span.X || MathF.Abs(d.Y) >= span.Y) continue;
            if (!Outside(a, b, d, half) && !Outside(b, a, d, half)) return true;
        }
        return false;
    }

    /// <summary>
    /// 把屏幕像素中心反投影成模型射线，沿射线检查实际占用的 VXL 格。
    /// 共用原始体素，避免为每个炮向烘焙贴图，或让远景简化、边缘平滑改变选取规则。
    /// </summary>
    public bool HitPixel(Matrix4x4 transform, float mouseX, float mouseY)
    {
        if (_faces.Length == 0) return false;
        // 正交投影。深度平移只改变射线起点，去掉它避免靠近格边缘时的数值误差。
        transform.M43 = 0;
        if (!Matrix4x4.Invert(transform, out var inverse)) return false;
        var origin = Vector3.Transform(new Vector3(mouseX + .5f, mouseY + .5f, 0), inverse);
        var ray = Vector3.Normalize(new Vector3(inverse.M31, inverse.M32, inverse.M33));
        var b = _limb.Bounds;
        origin -= new Vector3(b[0], b[1], b[2]) - new Vector3(.5f);
        var size = new Vector3(_limb.SizeX, _limb.SizeY, _limb.SizeZ);

        // 先用三个轴的区间裁去射线在模型外的部分。
        float enter = float.NegativeInfinity, exit = float.PositiveInfinity;
        for (int i = 0; i < 3; i++)
        {
            if (ray[i] == 0)
            {
                if (origin[i] < 0 || origin[i] >= size[i]) return false;
                continue;
            }
            float a = -origin[i] / ray[i], z = (size[i] - origin[i]) / ray[i];
            enter = MathF.Max(enter, MathF.Min(a, z));
            exit = MathF.Min(exit, MathF.Max(a, z));
            if (enter >= exit) return false;
        }

        // 三维 DDA 每步跨越最近的格面，棱、角上的同时交点只推进一次。
        var cell = Vector3.Truncate(Vector3.Clamp(origin + enter * ray, Vector3.Zero, size - Vector3.One));
        var next = new Vector3(float.PositiveInfinity);
        var step = new Vector3(Math.Sign(ray.X), Math.Sign(ray.Y), Math.Sign(ray.Z));
        var delta = Vector3.One / Vector3.Abs(ray);
        for (int i = 0; i < 3; i++)
            if (step[i] != 0)
                next[i] = (cell[i] + (step[i] > 0 ? 1 : 0) - origin[i]) / ray[i];

        while (true)
        {
            int x = (int)cell.X, y = (int)cell.Y, z = (int)cell.Z;
            if (_limb.IsSolid(x, y, z) && _limb.GetColor(x, y, z) != 0) return true;
            float t = MathF.Min(next.X, MathF.Min(next.Y, next.Z));
            if (t >= exit) return false;
            for (int i = 0; i < 3; i++)
            {
                if (next[i] != t) continue;
                cell[i] += step[i];
                if (cell[i] < 0 || cell[i] >= size[i]) return false;
                next[i] += delta[i];
            }
        }
    }
}
#endif
