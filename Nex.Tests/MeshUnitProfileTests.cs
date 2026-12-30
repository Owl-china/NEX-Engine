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
        CheckSurface(t);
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

    private static void CheckSurface(TestRunner t)
    {
        var profile = MeshUnitProfile.Parse(IniFile.ParseText(
            "[Mesh]\nBuildingLight=yes\nGroundShadow=yes\nShadowLength=0.4\nDetailTexture=yes\nDetailSamples=2\nFillLight=0.28\nKeyLight=0.75\nGloss=0.06\nTeamMask=yes\nUnlitMask=yes"));
        t.Check(profile.DetailSamples == 2 && MeshUnitProfile.Legacy.DetailSamples == 1,
            "增强采样需显式指定，旧资源保留单点显示采样");
        var lamp = new Vector3(-.6f, .25f, 1f);
        var basic = profile.Shading(lamp);
        var invalid = MeshUnitProfile.Parse(IniFile.ParseText("[Mesh]\nFillLight=NaN\nKeyLight=3\nGloss=-1\nShadowLength=4\nDetailSamples=16"));
        t.Equal(MeshUnitProfile.Legacy,invalid,"光照参数超出范围时回退");
        t.Check(profile.DetailTexture && profile.GroundShadow && profile.BuildingLight, "细节开关与受光独立接入");
        t.Check(MeshUnitProfile.Legacy.Shading(lamp).Sun==Vector3.Zero, "旧资产未改光向");
        t.Check(basic.Mask==null && basic.TeamRamp==null, "无蒙版时仍用底色");
        t.Equal(Vector3.Normalize(lamp),basic.Sun,"使用调用者的建筑主光");
        t.EqualFloat(.34f,basic.ShadowShift.X,"建筑影向右投影");
        t.EqualFloat(.07f,basic.ShadowShift.Y,"建筑影向下投影");
        t.Check(profile.Shading(Vector3.Zero).Sun==Vector3.Zero, "零光向回退");
        var pal = new byte[768];pal[48]=63;pal[52]=63;
        var palette=Palette.Load(pal);
        var maskR=new DecodedImage(1,1,new byte[] {255,0,0,255});
        var maskG=new DecodedImage(1,1,new byte[] {0,255,0,255});
        var red = profile.Shading(lamp,maskR,palette,16,1);
        var green = profile.Shading(lamp,maskG,palette,16,1);
        t.Check(profile.Shading(lamp,maskR,palette,256,2).TeamRamp==null,"越界色带回退");
        var flat = new MeshPart("body",new float[]{0,0,1, 1,0,1, 0,1,1},
            new float[]{0,0,1,0,0,1,0,0,1},new float[]{0,0,1,0,0,1},new[]{0,1,2},
            new MeshMaterial(1,1,1,new DecodedImage(1,1,new byte[]{150,166,185,255})));
        var bounds=new MeshBounds(0,0,0,1);
        MeshModel Model(MeshShading s)=>new(new[]{flat},1,bounds) {Shading=s};
        VoxelRaster Shade(MeshShading s)=>Model(s).Render(_=>true,0,36);
        bool EqualAlpha(VoxelRaster a,VoxelRaster b)=>a.AnchorX==b.AnchorX && a.AnchorY==b.AnchorY &&
            a.Width==b.Width && a.Height==b.Height && a.Pixels.Where((_,i)=>i%4==3).SequenceEqual(b.Pixels.Where((_,i)=>i%4==3));
        static int Channel(VoxelRaster f,int i) => f.Pixels.Where((_,j)=>j%4==i).Max();
        var plain=Shade(basic);
        var recolor=Shade(red);
        var unlit=Shade(green);
        t.Check(EqualAlpha(plain,recolor) && EqualAlpha(plain,unlit), "两路蒙版不改变覆盖");
        t.Check(Channel(recolor,0)>100 && Channel(recolor,1)==0 && Channel(recolor,2)==0,"红通道只选色带");
        t.Check(Math.Abs(Channel(unlit,1)-166)<=1 && Math.Abs(Channel(unlit,2)-185)<=1,"绿通道保留未受光底色");
        t.Check(Channel(plain,0)>Channel(Shade(profile.Shading(new Vector3(-1,0,.02f))),0), "顶面接受上方主光");
        var model=Model(basic);
        var elevated=model.RenderFootprint(_=>true,0,36);
        var vertical=Model(basic with {ShadowShift=Vector2.Zero}).RenderFootprint(_=>true,0,36);
        t.Check(elevated.AnchorX<vertical.AnchorX && elevated.AnchorY<vertical.AnchorY, "影子落在右下方");
        t.Check(vertical.AnchorY<plain.AnchorY && Channel(elevated,3)==255 && Channel(elevated,0)==0, "接触投影忽略顶面颜色和高度");
        var small=model.RenderWithDetail(_=>true,.34f,36,out var big);
        var original=model.Render(_=>true,.34f,36);
        t.Check(small.Pixels.SequenceEqual(original.Pixels) && EqualAlpha(small,original), "保留高分图时原拾取图逐字节相同");
        t.Check(big.Width==2*small.Width && big.Height==2*small.Height &&
            big.AnchorX==2*small.AnchorX && big.AnchorY==2*small.AnchorY,"显示图与逻辑图坐标成对");
        bool sameCoverage=true;
        for(int y=0;y<small.Height;y++)
        for(int x=0;x<small.Width;x++)
        {
            int p=4*(2*y*big.Width+2*x)+3,j=big.Width*4;
            int a=big.Pixels[p]+big.Pixels[p+4]+big.Pixels[p+j]+big.Pixels[p+j+4];
            sameCoverage &= a/4==small.Pixels[4*(y*small.Width+x)+3];
        }
        t.Check(sameCoverage, "二倍显示图保留原始子像素覆盖");
        var aa = new MeshModel(new[] { flat }, 1, bounds) { Shading=basic, DetailSamples=2 };
        var logical = aa.RenderWithDetail(_=>true,.34f,36,out var filtered);
        t.Check(logical.Pixels.SequenceEqual(original.Pixels) && EqualAlpha(logical, original),
            "二次采样不改变原帧、拾取轮廓或锚点");
        t.Check(big.Width==filtered.Width && big.Height==filtered.Height &&
            big.AnchorX==filtered.AnchorX && big.AnchorY==filtered.AnchorY, "高采样显示图保持同一投影");
        t.Check(filtered.Pixels.Where((_,i)=>i%4==3).Any(a=>a>0 && a<255) &&
            big.Pixels.Where((_,i)=>i%4==3).All(a=>a==0 || a==255), "边缘产生亚像素覆盖");
        t.Check(profile.Prepare(new[] {flat},1,basic).Model.DetailSamples == 2,
            "模型沿用旁文件输入的采样数");
        t.Check(aa.RenderFootprint(_=>true,0,36).Pixels.SequenceEqual(elevated.Pixels),
            "增强采样不改变接地阴影");
        model.RenderWithDetail(_=>false,0,36,out var none);
        t.Check(none.Width==0,"无可见网格时不生成增强纹理");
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
