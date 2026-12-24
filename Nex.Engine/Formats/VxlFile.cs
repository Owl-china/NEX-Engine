using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Nex.Engine.Formats;

/// <summary>
/// 体素模型（.vxl）。格式为 WW 的 Voxel Animation 容器：
/// 文件头(34 字节) → 内置调色板(768) → 分隔区(24) → 肢体头(28×N) → 体素数据区 → 肢体尾表(92×N)。
/// 数据区按「列」存储：每列是若干段 [间隙][数量][颜色,法线]×数量[冗余数量]，向上的 z 由间隙累加得到。
/// </summary>
public sealed class VxlFile
{
    /// <summary>文件头 + 内置调色板 + 分隔区之后的位置，也是尾表中肢体数据偏移的基准。</summary>
    private const int LimbHeaderBase = 802;

    private const int LimbHeaderSize = 28;
    private const int LimbFooterSize = 92;

    private VxlFile(IReadOnlyList<VxlFrame> frames)
    {
        Frames = frames;
    }

    /// <summary>模型的所有帧。绝大多数 RA2 载具只有 1 帧，MOD 可能用多帧做展开/收割动画。</summary>
    public IReadOnlyList<VxlFrame> Frames { get; }

    public int FrameCount => Frames.Count;

    /// <summary>第 0 帧的肢体，等价于原来的 Limbs 用法。</summary>
    public IReadOnlyList<VxlLimb> Limbs => Frames[0].Limbs;

    /// <summary>取指定帧的肢体，帧号越界时夹到有效范围内。</summary>
    public IReadOnlyList<VxlLimb> LimbsAt(int frame) => Frames[Math.Clamp(frame, 0, Frames.Count - 1)].Limbs;

    public static VxlFile Parse(byte[] data)
    {
        if (data.Length < LimbHeaderBase + LimbFooterSize)
            throw new InvalidDataException("VXL 文件长度不足");

        var signature = Encoding.ASCII.GetString(data, 0, 16);
        if (!signature.StartsWith("Voxel Animation", StringComparison.Ordinal))
            throw new InvalidDataException($"VXL 文件头无效：{signature}");

        var frameCount = (int)BitConverter.ToUInt32(data, 16);
        var limbCount = (int)BitConverter.ToUInt32(data, 20);
        var bodySize = (int)BitConverter.ToUInt32(data, 28);

        if (limbCount <= 0 || limbCount > 64)
            throw new InvalidDataException($"VXL 肢体数量异常：{limbCount}");

        // 旧版文件或字段异常时按单帧处理，保持原来的解析结果
        if (frameCount <= 0 || frameCount > 256)
            frameCount = 1;

        // 每帧的布局：肢体头(28×N) + 体素数据(bodySize) + 肢体尾表(92×N)
        var frameStride = LimbHeaderSize * limbCount + bodySize + LimbFooterSize * limbCount;
        var frames = new List<VxlFrame>(frameCount);

        for (var frame = 0; frame < frameCount; frame++)
        {
            var frameBase = LimbHeaderBase + frame * frameStride;
            var dataBase = frameBase + LimbHeaderSize * limbCount;
            var footerBase = dataBase + bodySize;

            // 第 0 帧必须完整，否则整个文件都不可用；后续帧越界就截断，
            // 避免非标准布局的模型把游戏启动打断
            if (footerBase + LimbFooterSize * limbCount > data.Length)
            {
                if (frame == 0)
                    throw new InvalidDataException("VXL 肢体尾表越界");
                break;
            }

            var limbs = new List<VxlLimb>(limbCount);
            for (var i = 0; i < limbCount; i++)
            {
                var name = ReadName(data, frameBase + i * LimbHeaderSize);

                var footer = footerBase + i * LimbFooterSize;
                var limbOffset = (int)BitConverter.ToUInt32(data, footer);
                var scale = BitConverter.ToSingle(data, footer + 12);
                var bounds = new float[6];
                for (var j = 0; j < 6; j++)
                    bounds[j] = BitConverter.ToSingle(data, footer + 64 + j * 4);

                var sizeX = data[footer + 88];
                var sizeY = data[footer + 89];
                var sizeZ = data[footer + 90];
                var normalType = data[footer + 91];

                if (sizeX == 0 || sizeY == 0 || sizeZ == 0)
                    throw new InvalidDataException($"肢体 {name} 的尺寸无效：{sizeX}x{sizeY}x{sizeZ}");

                limbs.Add(ReadLimb(data, name, scale, bounds, normalType, sizeX, sizeY, sizeZ, dataBase + limbOffset));
            }

            frames.Add(new VxlFrame(limbs));
        }

        return new VxlFile(frames);
    }

    /// <summary>肢体名字段只有前若干字节有效，后面紧跟的是整数字段。</summary>
    private static string ReadName(byte[] data, int offset)
    {
        var builder = new StringBuilder(16);
        for (var i = 0; i < 16; i++)
        {
            var value = data[offset + i];
            if (value < 32 || value > 126)
                break;

            builder.Append((char)value);
        }

        return builder.ToString();
    }

    private static VxlLimb ReadLimb(byte[] data, string name, float scale, float[] bounds, int normalType,
        int sizeX, int sizeY, int sizeZ, int limbDataStart)
    {
        var limb = new VxlLimb(name, scale, bounds, normalType, sizeX, sizeY, sizeZ);

        var columns = sizeX * sizeY;
        var columnTable = limbDataStart;
        // 列起始表后面还有一张同样大小的列结束表，真正的体素段在两张表之后
        var voxelDataStart = limbDataStart + columns * 8;

        if (limbDataStart < 0 || voxelDataStart > data.Length)
            throw new InvalidDataException($"肢体 {name} 的数据偏移越界");

        for (var column = 0; column < columns; column++)
        {
            var offset = BitConverter.ToInt32(data, columnTable + column * 4);
            if (offset < 0)
                continue; // 空列

            var x = column % sizeX;
            var y = column / sizeX;
            var position = voxelDataStart + offset;
            var z = 0;

            while (z < sizeZ)
            {
                if (position + 1 >= data.Length)
                    throw new InvalidDataException($"肢体 {name} 的体素段越界");

                z += data[position++]; // 与上一个实心块的间隙
                if (z >= sizeZ)
                    break;

                var count = data[position++]; // 连续实心块数量
                for (var i = 0; i < count && z < sizeZ; i++)
                {
                    if (position + 1 >= data.Length)
                        throw new InvalidDataException($"肢体 {name} 的体素数据越界");

                    limb.SetVoxel(x, y, z, data[position], data[position + 1]);
                    position += 2;
                    z++;
                }

                position++; // 冗余的数量字节，原格式里重复了一次
            }
        }

        return limb;
    }
}

/// <summary>VXL 的一帧：该帧包含的全部肢体。绝大多数载具只有 1 帧，MOD 可能用多帧做动画。</summary>
public sealed class VxlFrame
{
    internal VxlFrame(IReadOnlyList<VxlLimb> limbs)
    {
        Limbs = limbs;
    }

    public IReadOnlyList<VxlLimb> Limbs { get; }
}

/// <summary>体素模型中的一个肢体（可理解为独立运动的一段）。</summary>
public sealed class VxlLimb
{
    private readonly bool[] _solid;
    private readonly byte[] _colors;
    private readonly byte[] _normals;

    internal VxlLimb(string name, float scale, float[] bounds, int normalType, int sizeX, int sizeY, int sizeZ)
    {
        Name = name;
        Scale = scale;
        Bounds = bounds;
        NormalType = normalType;
        SizeX = sizeX;
        SizeY = sizeY;
        SizeZ = sizeZ;

        var count = sizeX * sizeY * sizeZ;
        _solid = new bool[count];
        _colors = new byte[count];
        _normals = new byte[count];
    }

    public string Name { get; }

    public float Scale { get; }

    /// <summary>包围盒：前 3 个是最小值、后 3 个是最大值，体素坐标 0 对应的世界坐标是 (-最小值)。</summary>
    public float[] Bounds { get; }

    /// <summary>法线表类型：2 =  Tiberian Sun，4 = Red Alert 2。</summary>
    public int NormalType { get; }

    public int SizeX { get; }

    public int SizeY { get; }

    public int SizeZ { get; }

    public int VoxelCount { get; private set; }

    public bool IsSolid(int x, int y, int z)
    {
        if (x < 0 || y < 0 || z < 0 || x >= SizeX || y >= SizeY || z >= SizeZ)
            return false;

        return _solid[Index(x, y, z)];
    }

    public byte GetColor(int x, int y, int z) => _colors[Index(x, y, z)];

    public byte GetNormal(int x, int y, int z) => _normals[Index(x, y, z)];

    internal void SetVoxel(int x, int y, int z, byte color, byte normal)
    {
        var index = Index(x, y, z);
        if (!_solid[index])
            VoxelCount++;

        _solid[index] = true;
        _colors[index] = color;
        _normals[index] = normal;
    }

    // 每个实心体素只访问一次，按分类器复制到唯一的子网格。空分区不分配数组。
    public VxlLimb?[] Partition(int count, Func<int,int,int,int> classify)
    {
        var pieces = new VxlLimb?[count];
        for (int z=0; z<SizeZ; ++z)
            for (int y=0; y<SizeY; ++y)
                for (int x=0; x<SizeX; ++x)
                {
                    if (!IsSolid(x,y,z)) continue;
                    int slot=classify(x,y,z);
                    var subset=pieces[slot] ??= new VxlLimb(Name,Scale,Bounds,NormalType,SizeX,SizeY,SizeZ);
                    subset.SetVoxel(x,y,z,GetColor(x,y,z),GetNormal(x,y,z));
                }
        return pieces;
    }

    public int Index(int x, int y, int z) => (z * SizeY + y) * SizeX + x;

    /// <summary>
    /// 按模型 y 轴中线把肢体切成两半，只保留指定一侧的体素，包围盒保持原样。
    /// 天启的炮管体素把左右两根炮管并排烘在同一个肢体里，单独绘制时无法让它们分别后坐；
    /// 切成两半后各烘一套精灵，两根炮管就能按随机顺序各自退壳。
    /// </summary>
    public VxlLimb SliceHalfByY(bool positiveSide)
    {
        var mid = SizeY / 2;
        var result = new VxlLimb(Name, Scale, Bounds, NormalType, SizeX, SizeY, SizeZ);

        for (var z = 0; z < SizeZ; z++)
        {
            for (var y = 0; y < SizeY; y++)
            {
                if (positiveSide ? y < mid : y >= mid)
                    continue;

                for (var x = 0; x < SizeX; x++)
                {
                    if (IsSolid(x, y, z))
                        result.SetVoxel(x, y, z, GetColor(x, y, z), GetNormal(x, y, z));
                }
            }
        }

        return result;
    }
}
