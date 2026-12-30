using System;
using System.Linq;
using System.Numerics;
using System.Text;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static class MeshUnitProfileTests
{
    public static void Run(TestRunner t)
    {
        var legacy = MeshUnitProfile.Legacy;
        var profile = MeshUnitProfile.Parse(IniFile.ParseText(
            "[Mesh]\nFitBody=yes\nTurretPivot=yes\nMeasureTip=yes\nVisualScale=1.25\nNormalStrength=0.75"));
        var parts = new[]
        {
            MeshScene.Box("body", -3,-2,0, 3,2,1, MeshMaterial.Default),
            MeshScene.Box("turret", -1,-1,1, 1,1,2, MeshMaterial.Default),
            MeshScene.Box("barrel", 0,-.5f,1, 9,.5f,2, MeshMaterial.Default)
        };
        parts[1] = new MeshPart("turret", parts[1].Positions, parts[1].Normals, parts[1].Uvs,
            parts[1].Indices, parts[1].Material) { NodeOrigin = new Vector3(.5f, .2f, 1) };
        var prior = legacy.Prepare(parts);
        var current = profile.Prepare(parts);
        t.EqualFloat(12, prior.Bounds.ExtentXy, "旧模型仍按整车定尺");
        t.EqualFloat(3, prior.Bounds.CenterX, "旧模型仍按整车中心旋转");
        t.EqualFloat(6, current.Bounds.ExtentXy, "长炮管不缩小车身");
        t.EqualFloat(.5f, current.Bounds.CenterX, "轴心取实际座圈 X");
        t.EqualFloat(.2f, current.Bounds.CenterY, "轴心取实际座圈 Y");
        t.EqualFloat(1.25f, current.Model.FootprintCells(current.Body).Length, "美术倍率会改变显示");
        t.EqualFloat(prior.Length, current.Length, "显示尺寸不改变登记占地长");
        t.EqualFloat(prior.Width, current.Width, "显示尺寸不改变登记占地宽");
        t.EqualFloat(prior.LegacyMuzzleLength, current.LegacyMuzzleLength, "保留旧逻辑炮口");
        t.Check(prior.Tip == null && current.Tip.HasValue, "可选测量炮口");
        var tip = current.ProjectTip(36, 30)!.Value;
        t.EqualFloat(2.125f, tip.X, "前伸按实测尖端与非零轴心换算");
        t.EqualFloat(-.05f, tip.Y, "侧移按轴心换算");
        t.EqualFloat(11.25f, tip.Z, "炮口高度为缩放前像素");
        t.EqualFloat(.75f, current.Model.NormalStrength, "从 INI 读取法线系数");
        var bad = MeshUnitProfile.Parse(IniFile.ParseText("[Mesh]\nVisualScale=NaN\nNormalStrength=99\nFitBody=bad"));
        t.Equal(legacy, bad, "无效数值回退");
        var justHull = profile.Prepare(new[] { parts[0] });
        t.Check(!justHull.HasTurret && !justHull.HasBarrel && justHull.Tip == null, "缺少炮塔和炮管可回退");

        var imported = Read();
        t.Check(imported.CanSampleNormal && imported.Tangents.Length == 12, "导入带切线的 PNG 法线");
        t.EqualFloat(.5f, imported.Material.NormalScale, "glTF 法线自带倍率");
        t.Equal(new Vector3(9,5,7), imported.NodeOrigin!.Value, "保留父子变换后的地图轴心");
        t.EqualFloat(-1, imported.Tangents[3], "负缩放修正手性");
        t.Check(!Read(normals:false).CanSampleNormal, "关闭时不加载法线");
        t.Check(!Read(texCoord:1).CanSampleNormal, "不对 UV1 误用 UV0");
        t.Check(!Read(tangent:8).CanSampleNormal, "损坏切线不影响模型读取");
        t.Check(!Read(source:8).CanSampleNormal, "缺失 PNG 回落到顶点法线");
        var withTexture = imported.WithMaterial(imported.Material.WithBaseTexture(
            new DecodedImage(1,1,new byte[]{150,150,150,255})));
        t.Check(withTexture.CanSampleNormal && imported.NodeOrigin == withTexture.NodeOrigin, "补底色保留切线和节点");

        var flat = Render(128,128,255,1f);
        var off = Render(128,230,204,0f);
        var lit = Render(128,230,204,1f);
        var inverse = Render(128,230,204,1f,-1f);
        t.Check(flat.Pixels.SequenceEqual(off.Pixels), "中性法线与关闭结果逐字节相同");
        t.Check(!lit.Pixels.SequenceEqual(off.Pixels), "切线法线改变实际像素");
        t.Check(!lit.Pixels.SequenceEqual(inverse.Pixels), "副切线手性生效");
        t.Check(lit.Width == off.Width && lit.Height == off.Height && lit.AnchorX == off.AnchorX
            && lit.AnchorY == off.AnchorY && lit.Pixels.Where((_,i)=>i%4==3)
            .SequenceEqual(off.Pixels.Where((_,i)=>i%4==3)), "法线不改变覆盖与锚点");
    }

    private static VoxelRaster Render(byte r, byte g, byte b, float strength, float sign = 1f)
    {
        var material = new MeshMaterial(.6f,.6f,.6f)
        {
            NormalTexture = new DecodedImage(1,1,new byte[]{r,g,b,255})
        };
        var part = new MeshPart("body", new float[]{0,0,0,1,0,0,0,1,0},
            new float[]{0,0,1,0,0,1,0,0,1}, new float[]{0,0,1,0,0,1}, new[]{0,1,2}, material)
            { Tangents = new float[]{1,0,0,sign,1,0,0,sign,1,0,0,sign} };
        var model = new MeshModel(new[]{part}) { NormalStrength = strength };
        return model.Render(_=>true,0,36);
    }

    private static MeshPart Read(bool normals = true, int texCoord = 0, int tangent = 3, int source = 0)
    {
        var values = new float[]{0,0,0,1,0,0,0,0,1, 0,1,0,0,1,0,0,1,0, 0,0,1,0,0,1, 1,0,0,1,1,0,0,1,1,0,0,1};
        var bin = new byte[values.Length * sizeof(float)];
        Buffer.BlockCopy(values,0,bin,0,bin.Length);
        string json = $$$"""
        {"asset":{"version":"2.0"},"buffers":[{"uri":"data:application/octet-stream;base64,{{{Convert.ToBase64String(bin)}}}","byteLength":144}],
        "bufferViews":[{"buffer":0,"byteLength":144}],
        "accessors":[{"type":"VEC3","componentType":5126,"count":3,"bufferView":0},
         {"type":"VEC3","componentType":5126,"count":3,"bufferView":0,"byteOffset":36},
         {"type":"VEC2","componentType":5126,"count":3,"bufferView":0,"byteOffset":72},
         {"type":"VEC4","componentType":5126,"count":3,"bufferView":0,"byteOffset":96}],
        "images":[{"uri":"data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGNoeHYGAAQcAjNXcKynAAAAAElFTkSuQmCC"}],
        "textures":[{"source":{{{source}}}}],"materials":[{"normalTexture":{"index":0,"scale":0.5,"texCoord":{{{texCoord}}}}}],
        "meshes":[{"primitives":[{"material":0,"attributes":{"POSITION":0,"NORMAL":1,"TEXCOORD_0":2,"TANGENT":{{{tangent}}}}}]}],
        "nodes":[{"translation":[4,5,6],"children":[1]},{"translation":[1,2,3],"scale":[-1,2,1],"name":"turret","mesh":0}],"scenes":[{"nodes":[0]}]}
        """;
        return MeshScene.Parse(Encoding.UTF8.GetBytes(json),".",normals).Parts[0];
    }
}
