using System;
using System.Text;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.Tests;

/// <summary>
/// glTF/GLB 素材的解析与烘焙测试。
/// 烘焙只验证 CPU 光栅化的结果（像素与锚点），不创建 OpenGL 纹理，
/// 所以能在没有窗口的测试环境里跑。
/// </summary>
internal static class MeshTests
{
    public static void Run(TestRunner runner)
    {
        ParsesGlbTriangle(runner);
        RoundTripsGlb(runner);
        BakesDemoTank(runner);
        ScalesDemoTank(runner);
        MeshUnitProfileTests.Run(runner);
    }

    /// <summary>手工拼一个最小 GLB：一个三角形、无索引、无材质。</summary>
    private static void ParsesGlbTriangle(TestRunner runner)
    {
        const string json = """
        {"asset":{"version":"2.0"},
         "buffers":[{"byteLength":36}],
         "bufferViews":[{"buffer":0,"byteOffset":0,"byteLength":36}],
         "accessors":[{"bufferView":0,"componentType":5126,"count":3,"type":"VEC3"}],
         "meshes":[{"primitives":[{"attributes":{"POSITION":0}}]}],
         "nodes":[{"mesh":0,"name":"hull"}],
         "scenes":[{"nodes":[0]}],
         "scene":0}
        """;

        // 顶点按 glTF 约定：v0 原点、v1 朝 +Z（车头）、v2 朝 +Y（向上）
        var bin = new byte[36];
        WriteFloat(bin, 0, 0f); WriteFloat(bin, 4, 0f); WriteFloat(bin, 8, 0f);
        WriteFloat(bin, 12, 0f); WriteFloat(bin, 16, 0f); WriteFloat(bin, 20, 1f);
        WriteFloat(bin, 24, 0f); WriteFloat(bin, 28, 1f); WriteFloat(bin, 32, 0f);

        var scene = MeshScene.Parse(BuildGlb(json, bin), ".");

        runner.Equal(1, scene.Parts.Count, "GLB 解析出一块网格");
        if (scene.Parts.Count == 0)
            return;

        var part = scene.Parts[0];
        runner.Equal("hull", part.Name, "保留节点名");
        runner.Equal(3, part.VertexCount, "顶点数");
        runner.Equal(3, part.Indices.Length, "无索引图元按顺序生成三角形");

        // 地图坐标：X = glTF Z、Y = glTF X、Z = glTF Y
        runner.EqualFloat(1f, part.Positions[3], "glTF +Z 映射到地图 +X（车头朝东）");
        runner.EqualFloat(1f, part.Positions[8], "glTF +Y 映射到地图 +Z（高度）");
    }

    /// <summary>导出器与解析器往返一致：节点名、顶点坐标都要对得上。</summary>
    private static void RoundTripsGlb(TestRunner runner)
    {
        var scene = MeshScene.CreateDemoTank();
        var parsed = MeshScene.Parse(scene.ToGlb(), ".");

        runner.Equal(scene.Parts.Count, parsed.Parts.Count, "GLB 往返后部件数量不变");
        for (var i = 0; i < Math.Min(scene.Parts.Count, parsed.Parts.Count); i++)
        {
            runner.Equal(scene.Parts[i].Name, parsed.Parts[i].Name, $"第 {i} 块部件的名字不变");
            runner.EqualFloat(scene.Parts[i].Positions[0], parsed.Parts[i].Positions[0],
                $"第 {i} 块部件的顶点坐标往返一致");
        }
    }

    /// <summary>程序生成的测试载具：烘焙出可见像素，且不同朝向的轮廓确实不同。</summary>
    private static void BakesDemoTank(TestRunner runner)
    {
        var scene = MeshScene.CreateDemoTank();
        runner.Equal(3, scene.Parts.Count, "测试载具拆成车体/炮塔/炮管三块");
        runner.Equal("turret", scene.Parts[1].Name, "炮塔节点名带 turret 关键字");

        var model = new MeshModel(scene.Parts, 1f);
        var facing0 = model.Render(_ => true, 0f, 36f);
        var facing90 = model.Render(_ => true, MathF.PI * 0.5f, 36f);

        runner.Check(facing0.Width > 0 && facing0.Height > 0, "朝向 0 的画布非空");
        runner.Check(CoveredPixels(facing0) > 20, "朝向 0 烘焙出可见像素");
        runner.Check(CoveredPixels(facing90) > 20, "朝向 90 烘焙出可见像素");
        runner.Check(facing0.Width != facing90.Width || facing0.Height != facing90.Height
            || DifferentPixels(facing0, facing90) > 20,
            "不同朝向烘焙出不同的轮廓");

        // 原点在模型中心、贴地，所以锚点必须落在画布内部
        runner.Check(facing0.AnchorX > 0f && facing0.AnchorX < facing0.Width, "锚点横坐标在画布内");
        runner.Check(facing0.AnchorY > 0f && facing0.AnchorY < facing0.Height, "锚点纵坐标在画布内");
    }

    /// <summary>导入模型统一缩放到 1 格车长，占地与炮口长度按同一比例换算。</summary>
    private static void ScalesDemoTank(TestRunner runner)
    {
        var scene = MeshScene.CreateDemoTank();
        var model = new MeshModel(scene.Parts, 1f);

        var (length, width) = model.FootprintCells(p => p.Name == "hull");
        runner.Check(length > 0.95f && length < 1.05f, $"车体长度缩放到 1 格（实际 {length:F2}）");
        runner.Check(width > 0.3f && width < 0.6f, $"车体宽度按比例换算（实际 {width:F2}）");

        var tip = model.MaxTipCells(p => p.Name == "barrel");
        runner.Check(tip > 0.35f && tip < 0.6f, $"炮口长度按比例换算（实际 {tip:F2}）");
    }

    private static int CoveredPixels(VoxelRaster raster)
    {
        var count = 0;
        for (var i = 3; i < raster.Pixels.Length; i += 4)
            if (raster.Pixels[i] > 0)
                count++;

        return count;
    }

    /// <summary>两张同尺寸精灵里颜色或透明度不同的像素数；尺寸不同直接视为完全不同。</summary>
    private static int DifferentPixels(VoxelRaster a, VoxelRaster b)
    {
        if (a.Width != b.Width || a.Height != b.Height)
            return int.MaxValue;

        var count = 0;
        for (var i = 0; i < a.Pixels.Length; i += 4)
        {
            if (a.Pixels[i + 3] != b.Pixels[i + 3])
            {
                count++;
                continue;
            }

            if (a.Pixels[i + 3] == 0)
                continue;

            if (a.Pixels[i] != b.Pixels[i] || a.Pixels[i + 1] != b.Pixels[i + 1]
                || a.Pixels[i + 2] != b.Pixels[i + 2])
            {
                count++;
            }
        }

        return count;
    }

    private static void WriteFloat(byte[] data, int offset, float value)
        => BitConverter.GetBytes(value).CopyTo(data, offset);

    /// <summary>按 GLB 容器格式拼字节：头 + JSON 块 + BIN 块，两个块都按 4 字节对齐。</summary>
    private static byte[] BuildGlb(string json, byte[] bin)
    {
        var jsonBytes = Encoding.UTF8.GetBytes(json);
        var jsonPadding = (4 - jsonBytes.Length % 4) % 4;
        var binPadding = (4 - bin.Length % 4) % 4;
        var total = 12 + 8 + jsonBytes.Length + jsonPadding + 8 + bin.Length + binPadding;

        var data = new byte[total];
        data[0] = (byte)'g';
        data[1] = (byte)'l';
        data[2] = (byte)'T';
        data[3] = (byte)'F';
        BitConverter.GetBytes(2u).CopyTo(data, 4);
        BitConverter.GetBytes((uint)total).CopyTo(data, 8);

        BitConverter.GetBytes((uint)(jsonBytes.Length + jsonPadding)).CopyTo(data, 12);
        Encoding.ASCII.GetBytes("JSON").CopyTo(data, 16);
        jsonBytes.CopyTo(data, 20);
        for (var i = 0; i < jsonPadding; i++)
            data[20 + jsonBytes.Length + i] = 0x20;

        var binStart = 20 + jsonBytes.Length + jsonPadding;
        BitConverter.GetBytes((uint)(bin.Length + binPadding)).CopyTo(data, binStart);
        Encoding.ASCII.GetBytes("BIN\0").CopyTo(data, binStart + 4);
        bin.CopyTo(data, binStart + 8);

        return data;
    }
}
