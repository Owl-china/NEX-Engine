using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Nex.Engine.Formats;

/// <summary>
/// 一个肢体在某帧上的 3×4 变换矩阵（行优先存 12 个浮点数）。
/// HVA 的矩阵多数情况下只带平移，但原版允许在矩阵里写旋转/缩放，
/// 这里完整保留 12 个数，渲染时再按需要决定走快速路径还是重采样路径。
/// </summary>
public readonly struct HvaTransform
{
    private readonly float _m00;
    private readonly float _m01;
    private readonly float _m02;
    private readonly float _m03;
    private readonly float _m10;
    private readonly float _m11;
    private readonly float _m12;
    private readonly float _m13;
    private readonly float _m20;
    private readonly float _m21;
    private readonly float _m22;
    private readonly float _m23;

    public HvaTransform(float m00, float m01, float m02, float m03,
        float m10, float m11, float m12, float m13,
        float m20, float m21, float m22, float m23)
    {
        _m00 = m00; _m01 = m01; _m02 = m02; _m03 = m03;
        _m10 = m10; _m11 = m11; _m12 = m12; _m13 = m13;
        _m20 = m20; _m21 = m21; _m22 = m22; _m23 = m23;
    }

    /// <summary>不做任何变换。</summary>
    public static HvaTransform Identity => new(1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f);

    /// <summary>只有平移分量。</summary>
    public static HvaTransform Translation(float x, float y, float z) => new(1f, 0f, 0f, x, 0f, 1f, 0f, y, 0f, 0f, 1f, z);

    /// <summary>平移量：矩阵第 3、7、11 项。</summary>
    public (float X, float Y, float Z) Translation3 => (_m03, _m13, _m23);

    /// <summary>旋转/缩放部分是否为单位矩阵（单位矩阵可以走不重采样的快速路径）。</summary>
    public bool IsIdentityLinear =>
        _m00 == 1f && _m01 == 0f && _m02 == 0f &&
        _m10 == 0f && _m11 == 1f && _m12 == 0f &&
        _m20 == 0f && _m21 == 0f && _m22 == 1f;

    /// <summary>完整变换是否等同不做变换。</summary>
    public bool IsIdentity => IsIdentityLinear && _m03 == 0f && _m13 == 0f && _m23 == 0f;

    /// <summary>把一个体素坐标变换到肢体坐标系。</summary>
    public (float X, float Y, float Z) Apply(float x, float y, float z) =>
        (_m00 * x + _m01 * y + _m02 * z + _m03,
         _m10 * x + _m11 * y + _m12 * z + _m13,
         _m20 * x + _m21 * y + _m22 * z + _m23);

    /// <summary>
    /// 在现有变换之前再绕竖直轴旋转一段角度，并围绕指定枢轴转。
    /// 用来给只有两帧的旋翼 HVA 补出更多中间帧：肢体位置保持不动，
    /// 只有旋翼本身围绕自己的中心连续旋转。
    /// </summary>
    public HvaTransform WithRotationAroundZ(float angle, float pivotX, float pivotY)
    {
        var c = MathF.Cos(angle);
        var s = MathF.Sin(angle);

        // 新的线性部分 = Rz × 原线性部分
        var n00 = c * _m00 - s * _m10;
        var n01 = c * _m01 - s * _m11;
        var n02 = c * _m02 - s * _m12;
        var n10 = s * _m00 + c * _m10;
        var n11 = s * _m01 + c * _m11;
        var n12 = s * _m02 + c * _m12;

        // 绕枢轴旋转：平移量补上枢轴自身的位移
        var n03 = _m03 + pivotX - (c * pivotX - s * pivotY);
        var n13 = _m13 + pivotY - (s * pivotX + c * pivotY);

        return new HvaTransform(n00, n01, n02, n03,
            n10, n11, n12, n13,
            _m20, _m21, _m22, _m23);
    }
}

/// <summary>
/// 体素动画（.hva）：16 字节文件类型 → 帧数 → 肢体数 → 肢体名前表 → 每帧每肢体 12 个浮点数。
/// 12 个浮点是 3×4 变换矩阵（按存储顺序第 3、7、11 项是平移分量），
/// 原版用它把各个肢体摆到模型中的正确位置，矩阵里也可以带旋转。
/// </summary>
public sealed class HvaFile
{
    /// <summary>单元测试与只关心平移的调用方用的空动画。</summary>
    public static HvaFile Empty { get; } = new(1, Array.Empty<string>(), new float[12]);

    private HvaFile(int frameCount, IReadOnlyList<string> limbNames, float[] matrices)
    {
        FrameCount = frameCount;
        LimbNames = limbNames;
        Matrices = matrices;
    }

    public int FrameCount { get; }

    public IReadOnlyList<string> LimbNames { get; }

    /// <summary>长度 = 帧数 × 肢体数 × 12，按行优先存 3×4 矩阵。</summary>
    public float[] Matrices { get; }

    /// <summary>
    /// 只取平移的旧接口。长度 = 帧数 × 肢体数 × 3，依次为 X/Y/Z 平移。
    /// 新代码请用 GetTransform，它保留旋转。
    /// </summary>
    public float[] Translations
    {
        get
        {
            var count = FrameCount * LimbNames.Count;
            var result = new float[count * 3];
            for (var i = 0; i < count; i++)
            {
                result[i * 3] = Matrices[i * 12 + 3];
                result[i * 3 + 1] = Matrices[i * 12 + 7];
                result[i * 3 + 2] = Matrices[i * 12 + 11];
            }

            return result;
        }
    }

    public (float X, float Y, float Z) GetTranslation(int frame, int limb)
    {
        var offset = (ClampFrame(frame) * Math.Max(1, LimbNames.Count) + ClampLimb(limb)) * 12;
        return (Matrices[offset + 3], Matrices[offset + 7], Matrices[offset + 11]);
    }

    /// <summary>取指定帧、指定肢体的完整变换矩阵；越界时夹到有效范围。</summary>
    public HvaTransform GetTransform(int frame, int limb)
    {
        var offset = (ClampFrame(frame) * Math.Max(1, LimbNames.Count) + ClampLimb(limb)) * 12;
        return new HvaTransform(
            Matrices[offset], Matrices[offset + 1], Matrices[offset + 2], Matrices[offset + 3],
            Matrices[offset + 4], Matrices[offset + 5], Matrices[offset + 6], Matrices[offset + 7],
            Matrices[offset + 8], Matrices[offset + 9], Matrices[offset + 10], Matrices[offset + 11]);
    }

    /// <summary>按肢体名字取变换；名字找不到时返回 null。</summary>
    public HvaTransform? GetTransform(int frame, string limbName)
    {
        var limb = IndexOfLimb(limbName);
        return limb < 0 ? null : GetTransform(frame, limb);
    }

    public int IndexOfLimb(string limbName)
    {
        for (var i = 0; i < LimbNames.Count; i++)
        {
            if (string.Equals(LimbNames[i], limbName, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return -1;
    }

    private int ClampFrame(int frame)
    {
        if (FrameCount <= 0)
            return 0;

        return Math.Clamp(frame, 0, FrameCount - 1);
    }

    private int ClampLimb(int limb)
    {
        var count = LimbNames.Count;
        if (count <= 0)
            return 0;

        return Math.Clamp(limb, 0, count - 1);
    }

    /// <summary>
    /// 返回一份替换了全部平移分量的副本，旋转矩阵保持不变。
    /// 用于个别 HVA 的平移量不是体素坐标时：保留旋翼自转，只按 VXL 的真实位置重新摆位。
    /// </summary>
    public HvaFile WithTranslations(Func<int, (float X, float Y, float Z)> translation)
    {
        var matrices = (float[])Matrices.Clone();
        var count = FrameCount * Math.Max(1, LimbNames.Count);
        for (var i = 0; i < count; i++)
        {
            var (x, y, z) = translation(i);
            matrices[i * 12 + 3] = x;
            matrices[i * 12 + 7] = y;
            matrices[i * 12 + 11] = z;
        }

        return new HvaFile(FrameCount, LimbNames, matrices);
    }

    public static HvaFile Parse(byte[] data)
    {
        if (data.Length < 24)
            throw new InvalidDataException("HVA 文件长度不足");

        var frameCount = (int)BitConverter.ToUInt32(data, 16);
        var limbCount = (int)BitConverter.ToUInt32(data, 20);
        if (frameCount <= 0 || limbCount <= 0 || limbCount > 64)
            throw new InvalidDataException($"HVA 头无效：{frameCount} 帧 / {limbCount} 肢体");

        var namesStart = 24;
        var framesStart = namesStart + limbCount * 16;
        if (framesStart + frameCount * limbCount * 48 > data.Length)
            throw new InvalidDataException("HVA 帧数据越界");

        var names = new List<string>(limbCount);
        for (var i = 0; i < limbCount; i++)
        {
            var builder = new StringBuilder(16);
            for (var j = 0; j < 16; j++)
            {
                var value = data[namesStart + i * 16 + j];
                if (value < 32 || value > 126)
                    break;

                builder.Append((char)value);
            }

            names.Add(builder.ToString());
        }

        var matrices = new float[frameCount * limbCount * 12];
        for (var frame = 0; frame < frameCount; frame++)
        {
            for (var limb = 0; limb < limbCount; limb++)
            {
                var matrix = framesStart + (frame * limbCount + limb) * 48;
                var target = (frame * limbCount + limb) * 12;

                // 12 个浮点按行优先存储，第 3、7、11 项是平移量
                for (var k = 0; k < 12; k++)
                    matrices[target + k] = BitConverter.ToSingle(data, matrix + k * 4);
            }
        }

        return new HvaFile(frameCount, names, matrices);
    }
}
