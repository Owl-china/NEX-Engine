using System;
using System.Linq;
using System.Numerics;
using System.Text;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static class MeshUnitProfileTests
{
    private static void CheckVariants(TestRunner t)
    {
        var options = MeshUnitProfile.Parse(IniFile.ParseText(
            "[Mesh]\nBetaOnly=yes\nVoxelFootprint=yes\nTurretScenes=3\nUnloadScene=1\nFitBody=yes\nCenterBody=yes"));
        t.Check(options.BetaOnly && options.VoxelFootprint && options.TurretScenes == 3 &&
            options.UnloadScene == 1, "读取可选网格场景与原占地配置");
        var invalid = MeshUnitProfile.Parse(IniFile.ParseText("[Mesh]\nTurretScenes=17\nUnloadScene=-1"));
        t.Check(invalid.TurretScenes == 0 && invalid.UnloadScene == 0 && !invalid.BetaOnly &&
            !invalid.VoxelFootprint, "越界场景回退且旧配置保持不变");
        var model = MeshScene.CreateDemoTank().ToGlb();
        int len = BitConverter.ToInt32(model,12);
        var doc = System.Text.Json.Nodes.JsonNode.Parse(Encoding.UTF8.GetString(model,20,len))!;
        int bytes = doc["buffers"]![0]!["byteLength"]!.GetValue<int>();
        doc["buffers"]![0]!["uri"] = "data:application/octet-stream;base64,"+Convert.ToBase64String(model,28+len,bytes);
        doc["scenes"]!.AsArray().Add(System.Text.Json.Nodes.JsonNode.Parse("{\"nodes\":[1]}"));
        doc["scenes"]!.AsArray().Add(System.Text.Json.Nodes.JsonNode.Parse("{\"nodes\":[999]}"));
        byte[] text = Encoding.UTF8.GetBytes(doc.ToJsonString());
        int warnings = 0;
        var scenes = MeshScene.ParseVariants(text,"",true,3, _ => warnings++);
        t.Check(scenes.Count == 2 && scenes[0].Parts.Count == 3 && scenes[1].Parts.Count == 1 &&
            warnings == 2, "附加场景独立读取，损坏和缺失的节点不影响默认场景");
        t.Check(MeshScene.ParseVariants(text,"",false,0).Count == 1, "没有声明时仅读取默认外观");
        var basis = options.Prepare(scenes[0].Parts);
        var extra = options.VariantModel(basis,scenes[1].Parts);
        var a = basis.Model.Render(p=>p.Name==scenes[1].Parts[0].Name,.31f,36);
        var b = extra.Render(_=>true,.31f,36);
        t.Check(a.Pixels.SequenceEqual(b.Pixels) && a.AnchorX == b.AnchorX && a.AnchorY == b.AnchorY &&
            basis.Model.Placement == extra.Placement, "附加上装复用车身落点与比例");
    }

    private static void CheckCamera(TestRunner t)
    {
        const float up = VoxelSprite.VerticalScale;
        t.EqualFloat(1.2247f, up, "与原版体素 30 度俯角一致");
#if NEX_BETA
        t.EqualFloat(Nex.Core.ModelLayout.Vertical, up, "素材操作图与游戏共用高度投影");
        t.EqualFloat(VoxelSurface.Vertical, up, "实时体素和烘焙方向帧高度一致");
#endif
        var z = MeshModel.ToView(0, 0, 1);
        var x = MeshModel.ToView(1, 0, 0);
        var y = MeshModel.ToView(0, 1, 0);
        t.Check(x.X == 1 && y.X == -1 && x.Y == .5f && y.Y == .5f && z.X == 0 && z.Y == -up,
            "正交相机保留 2:1 地面和完整竖直分量");
        bool same = true, inverse = true, parallel = true;
        for (int i = 0; i < 128; i++)
        {
            var (s,c) = MathF.SinCos(MathF.Tau * i / 128);
            var p = new Vector3(1.25f*c-.73f*s, 1.25f*s+.73f*c, .62f);
            var q = MeshModel.ToView(p.X,p.Y,p.Z);
            // NEX Studio Model 的正交相机，方位需加地图的 45°。
            double a = Math.PI * (i / 64d + .25d);
            double r = Math.Sqrt(2);
            double u = r*(1.25*Math.Cos(a)-.73*Math.Sin(a));
            double v = r*((1.25*Math.Sin(a)+.73*Math.Cos(a))*.5-.62*.866);
            same &= Math.Abs(q.X-u) < .0001 && Math.Abs(q.Y-v) < .0001;
            inverse &= Vector3.Distance(MeshModel.FromView(q.X,q.Y,q.Z),p) < 2e-6f;
            var q2 = MeshModel.ToView(p.X+1,p.Y+1,p.Z+1/up);
            parallel &= MathF.Abs(q2.X-q.X)+MathF.Abs(q2.Y-q.Y) < 2e-6f && q2.Z>q.Z;
        }
        t.Check(same, "128 个方向均等价于 NEX Studio 的 30 度正交相机");
        t.Check(inverse, "所有方向的自阴影反投影回到相同表面点");
        t.Check(parallel, "视线平行且沿视线的遮挡次序正确");
        var column = MeshScene.Box("body", -.5f,-.5f,0,.5f,.5f,1,MeshMaterial.Default);
        var model = MeshUnitProfile.Legacy.Prepare(new[]{column}).Model;
        static (int Width,int Height) Span(VoxelRaster frame)
        {
            int l=frame.Width,r=-1,u=frame.Height,b=-1;
            for(int y=0;y<frame.Height;y++)for(int x=0;x<frame.Width;x++)
                if(frame.Pixels[(y*frame.Width+x)*4+3]>0)
                {
                    l=Math.Min(l,x);r=Math.Max(r,x);u=Math.Min(u,y);b=Math.Max(b,y);
                }
            return (r-l+1,b-u+1);
        }
        var cube = Span(model.Render(_=>true,0,100));
        var floor = Span(model.RenderFootprint(_=>true,0,100));
        t.Check(cube.Width == floor.Width && Math.Abs(floor.Width-200)<=1 &&
            Math.Abs(floor.Height-100)<=1 && Math.Abs(cube.Height-floor.Height-100*up)<=1,
            "实际像素中单位立方体的底面为 2:1，竖边按 1.2247 投影");
    }

    public static void Run(TestRunner t)
    {
        CheckVariants(t);
        CheckCamera(t);
        CheckSurface(t);
        CheckMount(t);
        var lamp = Vector3.UnitZ;
        MeshUnitProfile Directed(string s) => MeshUnitProfile.Parse(IniFile.ParseText(
            "[Mesh]\nGroundShadow=yes\nBuildingLight=yes\nLightDirection=" + s));
        var fromRight = Directed("3, 0, 4").Shading(lamp);
        t.EqualFloat(.6f, fromRight.Sun.X, "可选光向在地图坐标中归一化");
        t.Check(fromRight.ShadowShift.X < 0, "投影跟随主光");
        t.Check(new[] { "", "0,1", "0,0,0", "1,2,-1", "NaN,1,1", "1,0,.01", "1e30,0,1" }
            .All(badDirection => Directed(badDirection).Shading(lamp).Sun == lamp), "非法光向跟随建筑");
        t.Equal(Vector3.Zero, (Directed("3,0,4") with { BuildingLight = false }).Shading(lamp).Sun, "尊重主光总开关");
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
        var preview = (profile with { DetailTexture = true, DetailSamples = 2 }).Prepare(parts).Model;
        var full = preview.RenderSlidingDirections(MeshUnitProfile.IsTurret, MeshUnitProfile.IsBarrel, 36, 8, 3, 4);
        var one = preview.RenderSlidingDirections(MeshUnitProfile.IsTurret, MeshUnitProfile.IsBarrel, 36, 8, 3, 4, 5);
        t.Check(one.Length == 5 && Enumerable.Range(0, 5).All(i => one[i].Length == 1 &&
            one[i][0].Detail.Pixels.SequenceEqual(full[i][5].Detail.Pixels)), "调光预览逐像素匹配批量方向帧");
        var centered = MeshUnitProfile.Parse(IniFile.ParseText(
            "[Mesh]\nCenterBody=yes\nFitBody=yes\nTurretPivot=yes\nVisualScale=1.25")).Prepare(parts);
        var placement = centered.Model.Placement;
        t.EqualFloat(.5f * 1.25f / 6, placement.Offset.X, "车身中心与炮塔轴心独立");
        t.EqualFloat(.2f * 1.25f / 6, placement.Offset.Y, "保留炮塔横向偏置");
        t.Check(!legacy.CenterBody && profile.Prepare(parts).Model.Placement.Offset == Vector2.Zero,
            "未选择车身中心的配置不更改原始模型位置");
        bool stable = true, poseEqual = true;
        for (int f = 0; f < 64; f++)
        {
            float angle = MathF.Tau * f / 64;
            var origin = placement.Screen(angle, 36);
            float x = (MathF.Cos(angle)*.5f-MathF.Sin(angle)*.2f)*7.5f;
            float y = (MathF.Sin(angle)*.5f+MathF.Cos(angle)*.2f)*7.5f;
            stable &= Vector2.Distance(origin, new Vector2(x-y,(x+y)*.5f)) < .0001f;
            var frame = centered.Model.RenderWithDetail(centered.Body, angle, 36, out var detail);
            var floor = centered.Model.RenderFootprint(centered.Body, angle, 36);
            stable &= frame.AnchorX*2==detail.AnchorX && frame.AnchorY*2==detail.AnchorY
                && MathF.Truncate(frame.AnchorX)==frame.AnchorX && MathF.Truncate(floor.AnchorY)==floor.AnchorY;
        }
        for (int i = 0; i < 5; i++)
        {
            var direct = preview.RenderSlidingDirections(MeshUnitProfile.IsTurret, MeshUnitProfile.IsBarrel, 36, 8, 3, 4, 5, i);
            poseEqual &= direct.Length == 1 && direct[0].Length == 1 &&
                direct[0][0].Detail.Pixels.SequenceEqual(full[i][5].Detail.Pixels);
        }
        t.Check(stable, "整圈共用投影网格，座圈按车体旋转");
        t.Check(poseEqual, "按需预览的后坐位置与全量烘焙一致");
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
        t.EqualFloat(11.25f * VoxelSprite.VerticalScale, tip.Z, "炮口高度与体素共用缩放前的竖直步长");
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

    private static void CheckMount(TestRunner t)
    {
        var settings = MeshUnitProfile.Parse(IniFile.ParseText(
            "[Mesh]\nDepthMount=yes\nRecoilSteps=4\nSurfaceMap=yes\nSkyContrast=0.40\nOcclusionStrength=.35\nBuildingLight=yes"));
        t.Check(settings.DepthMount && settings.RecoilSteps == 4 && settings.SurfaceMap, "共深度炮组与表面贴图单独启用");
        var bad = MeshUnitProfile.Parse(IniFile.ParseText(
            "[Mesh]\nRecoilSteps=0\nSelfShadow=3\nSkyContrast=1.1\nOcclusionStrength=NaN"));
        t.Equal(MeshUnitProfile.Legacy, bad, "无效采样档数和表面参数回退到旧资产配置");

        var turret = MeshScene.Box("turret", -.6f,-.6f,0,.6f,.6f,1.2f,new MeshMaterial(.95f,0,0));
        var inside = MeshScene.Box("barrel", -.1f,-.1f,.48f,.28f,.1f,.72f,new MeshMaterial(0,1,0));
        var outer = MeshScene.Box("barrel", 0,-.09f,.48f,1.5f,.09f,.72f,new MeshMaterial(0,1,0));
        MeshModel Mount(MeshPart tube,int samples,int workers) => new(new[]{tube,turret},1f,new MeshBounds(0,0,0,1.8f))
            { DetailTexture=true, DetailSamples=samples, BakeWorkers=workers };
        var a=Mount(inside,2,2).RenderSlidingDirections(MeshUnitProfile.IsTurret,MeshUnitProfile.IsBarrel,30,128,3,4);
        bool hidden=true, stable=true, visible=true;
        static bool Green(VoxelRaster v) => v.Pixels.Where((_,i)=>i%4==1).Any(x=>x!=0);
        static bool SameCanvas(VoxelRaster x,VoxelRaster y) => x.Width==y.Width && x.Height==y.Height
            && x.AnchorX==y.AnchorX && x.AnchorY==y.AnchorY;
        var b=Mount(outer,1,1).RenderSlidingDirections(MeshUnitProfile.IsTurret,MeshUnitProfile.IsBarrel,30,128,3,4);
        var c=Mount(outer,2,3).RenderSlidingDirections(MeshUnitProfile.IsTurret,MeshUnitProfile.IsBarrel,30,128,3,4);
        // 沿相机反方向（225°），收回到 1.32 的短管低于塔顶遮挡线。
        // 1.95 的长管即使满后坐仍越过该线，两种情况都要测。
        var longTube = MeshScene.Box("barrel",0,-.09f,.48f,1.95f,.09f,.72f,new MeshMaterial(0,1,0));
        var far = Mount(longTube,2,2).RenderSlidingDirections(MeshUnitProfile.IsTurret,MeshUnitProfile.IsBarrel,30,128,3,4);
        bool consistent=true;
        for (int f=0; f<128; f++)
        for (int p=0; p<=4; p++)
        {
            var inner=a[p][f];
            var actual=c[p][f];
            hidden &= !Green(inner.Frame) && !Green(inner.Detail) && inner.Detail.Pixels.SequenceEqual(a[0][f].Detail.Pixels);
            visible &= Green(far[p][f].Detail) && (p != 0 || Green(actual.Detail));
            stable &= SameCanvas(c[0][f].Frame,actual.Frame) && SameCanvas(c[0][f].Detail,actual.Detail)
                && actual.Frame.Width*2==actual.Detail.Width && actual.Frame.Height*2==actual.Detail.Height
                && actual.Frame.AnchorX*2==actual.Detail.AnchorX && actual.Frame.AnchorY*2==actual.Detail.AnchorY;
            consistent &= actual.Frame.Pixels.SequenceEqual(b[p][f].Frame.Pixels);
        }
        t.Check(hidden,"内部炮管在 128 个朝向及所有后坐位置均被遮住");
        t.Check(visible,"长管全后坐行程和短管伸出时在全方向均保留可见段");
        t.Check(Green(c[0][80].Detail) && !Green(c[4][80].Detail) && Green(c[4][16].Detail),
            "相机反向的短管后坐至塔顶以下被遮住，正向仍可见");
        t.Check(stable,"各档后坐不改变固定炮塔的锚点与边界");
        t.Check(consistent,"并行度与显示采样不改变共深度拾取帧");
        t.Check(!c[0][48].Detail.Pixels.SequenceEqual(c[4][48].Detail.Pixels),"后坐时炮口确实移动");

        var lamp=new Vector3(-.56f,.19f,.81f);
        var bright=new DecodedImage(1,1,new byte[]{255,122,140,255});
        var dark=new DecodedImage(1,1,new byte[]{0,122,140,255});
        t.Check(settings.Shading(lamp).Surface==null &&
            (settings with {SurfaceMap=false}).Shading(lamp,surface:bright).Surface==null,
            "缺失或未启用表面图时不影响原有受光");
        var panel = new MeshPart("body",new float[]{0,0,0,1,0,0,0,1,0},new float[]{0,0,1,0,0,1,0,0,1},
            new float[]{0,0,1,0,0,1},new[]{0,1,2},new MeshMaterial(.52f,.52f,.52f)
            { NormalTexture = new DecodedImage(1,1,new byte[]{128,128,255,255}) })
            { Tangents = new float[]{1,0,0,1,1,0,0,1,1,0,0,1} };
        VoxelRaster Shade(DecodedImage surface) => new MeshModel(new[]{panel})
            { NormalStrength=1f, Shading=settings.Shading(lamp,surface:surface) }.Render(_=>true,0,30);
        var blocker = MeshScene.Box("plate", -.22f,.23f,.52f,.22f,.67f,.54f,new MeshMaterial(.25f,.25f,.25f));
        VoxelRaster Overhang(float strength) => new MeshModel(new[]{panel,blocker})
            { NormalStrength=1f, Shading=settings.Shading(lamp,surface:bright) with { SelfShadow = strength } }
            .Render(_=>true,0,72);
        var cast = Overhang(.8f);
        var clear = Overhang(0f);
        t.Check(cast.Pixels.Where((_,i)=>i%4==3).SequenceEqual(clear.Pixels.Where((_,i)=>i%4==3)),
            "自阴影不改变覆盖");
        t.Check(cast.Pixels.Zip(clear.Pixels,(a,b)=>b-a).Any(d=>d>20) &&
            cast.Pixels.Zip(clear.Pixels,(a,b)=>a-b).All(d=>d<=0),"悬空件只削弱被挡直射光");
        var calibrated=MeshUnitProfile.Parse(IniFile.ParseText(
            "[Mesh]\nNaturalLight=yes\nSurfaceMap=yes\nBuildingLight=yes\nTeamMask=yes\nUnlitMask=yes\nGloss=0.43\nKeyLight=0.93\nFillLight=0.55\nOcclusionStrength=0.4"));
        var day=calibrated.Shading(Vector3.UnitZ,surface:bright);
        t.Check(day.NaturalLight && !settings.NaturalLight, "新材质按单位启用，旧配置保持原效果");
        Vector3 Response(Vector3 n,float r,float m,float ao=1,float exposure=1,float visible=1)
            => MeshModel.Daylight(day with { KeyLight=exposure },new Vector3(.52f,.55f,.61f),n,
                MathF.Max(0,n.Z),visible,ao,r,m);
        var toward=day.Half;
        t.Check(Response(toward,.37f,.9f).Length()>Response(toward,.85f,.9f).Length(),
            "同一金属迎光时抛光面的峰值高于粗糙面");
        t.Check(Response(toward,.4f,.02f).Length()<Response(toward,.4f,.87f).Length(),
            "金属与漆面的反射分开");
        t.Check(Response(toward,.5f,.08f,1,0)==Response(toward,.5f,.08f,1,1,0),
            "无直射光时没有残留太阳高光");
        t.Check(Response(-Vector3.UnitZ,.8f,.12f,.09f).Length()<Response(-Vector3.UnitZ,.8f,.12f).Length(),
            "环境闭塞降低背光面的亮度");
        t.Check(Enumerable.Range(0,101).All(i=>{
            var c=Response(Vector3.Normalize(new Vector3(.43f,.05f,(i-50)*.04f)),i/100f,1-i/100f,.12f,2);
            return float.IsFinite(c.LengthSquared()) && Vector3.Min(c,Vector3.One)==c && Vector3.Max(c,Vector3.Zero)==c;
        }),"掠射角、最强主光和极端粗糙度不会过曝溢出");
        var painted=panel.WithMaterial(panel.Material.WithBaseTexture(new DecodedImage(1,1,new byte[]{77,143,208,255})));
        VoxelRaster Sample(MeshShading s) => new MeshModel(new[]{painted}){ NormalStrength=1f, Shading=s }.Render(_=>true,0,30);
        var untouched=Sample(day with{Mask=new DecodedImage(1,1,new byte[]{0,255,0,255})});
        t.Check(Enumerable.Range(0,untouched.Pixels.Length/4).Any(i=>untouched.Pixels[4*i+3]==255 &&
            untouched.Pixels[4*i]==77 && untouched.Pixels[4*i+1]==143 && untouched.Pixels[4*i+2]==208),
            "自然光的绿色自发光区域保留原始颜色");
        var fill=MeshUnitProfile.Parse(IniFile.ParseText(
            "[Mesh]\nNaturalLight=yes\nSurfaceMap=yes\nBuildingLight=yes\nGearFill=0.42\nNormalStrength=1"));
        DecodedImage GearMask(byte r,byte g,byte b)=>new(1,1,new byte[]{r,g,b,255});
        var gear=fill.Shading(Vector3.UnitZ,GearMask(0,0,255),surface:bright);
        var flatGear=gear with{GearFill=0};
        t.Check(gear.Mask.HasValue && gear.GearFill==.42f && day.GearFill==0 && !fill.TeamMask && !fill.UnlitMask,
            "蓝通道可独立使用，默认不启用行走机构补光");
        t.Check(new[]{"-0.01","1.1","NaN","bad"}.All(v=>MeshUnitProfile.Parse(IniFile.ParseText("[Mesh]\nGearFill="+v)).GearFill==0),
            "行走机构补光无效或越界时禁用");
        var plainGear=Sample(flatGear);var filledGear=Sample(gear);
        t.Check(filledGear.Pixels.Where((_,i)=>i%4!=3).Sum(x=>(int)x)>plainGear.Pixels.Where((_,i)=>i%4!=3).Sum(x=>(int)x),
            "蓝通道有效时增加行走机构受光");
        t.Check(filledGear.Pixels.Where((_,i)=>i%4==3).SequenceEqual(plainGear.Pixels.Where((_,i)=>i%4==3)),
            "局部补光不改变透明度");
        t.Check(new[]{GearMask(0,0,0),GearMask(255,0,255),GearMask(0,255,255)}.All(m=>
            Sample(gear with{Mask=m}).Pixels.SequenceEqual(plainGear.Pixels)),"未标记区域、阵营色与免光件不额外补光");
        t.Check(Sample(gear with{Mask=null}).Pixels.SequenceEqual(plainGear.Pixels) &&
            fill.Shading(lamp,surface:bright).GearFill==0 && fill.Shading(lamp,GearMask(0,0,255)).GearFill==0,
            "缺少蓝蒙版或 ORM 沿用原受光");
        Vector3 Bounce(Vector3 n,float occlusion,float mask,MeshShading lampProfile)
            => MeshModel.Daylight(lampProfile,new Vector3(.3f),n,0,1,occlusion,.8f,.25f,mask);
        float Lift(Vector3 n,float occlusion)=>Bounce(n,occlusion,1,gear).Length()-Bounce(n,occlusion,0,gear).Length();
        t.Check(Lift(Vector3.UnitX,1)>Lift(Vector3.UnitZ,1) && Lift(Vector3.UnitX,.1f)<Lift(Vector3.UnitX,1),
            "侧面比顶面多接收地表反光，接缝保持遮蔽");
        t.Check(Bounce(Vector3.UnitX,1,1,gear with{KeyLight=0,FillLight=0})==Vector3.Zero,
            "关掉主光和补光时轮组不会自发光");
        t.Check(Sample(gear with{NaturalLight=false}).Pixels.SequenceEqual(Sample(flatGear with{NaturalLight=false}).Pixels),
            "旧受光不受蓝色通道影响");
        var fallback=calibrated.Shading(lamp);
        t.Check(Sample(fallback).Pixels.SequenceEqual(Sample(fallback with{NaturalLight=false}).Pixels),
            "自然光缺少 ORM 时回退相同底色和法线");
        var open=Shade(bright);
        var shaded=Shade(dark);
        t.Check(open.Pixels.Where((_,i)=>i%4==0).Max()>shaded.Pixels.Where((_,i)=>i%4==0).Max(),
            "AO 只影响暗部填充");
        t.Check(open.Pixels.Where((_,i)=>i%4==3).SequenceEqual(shaded.Pixels.Where((_,i)=>i%4==3)),
            "表面照明不改车辆轮廓");
    }

    private static void CheckSurface(TestRunner t)
    {
        var profile = MeshUnitProfile.Parse(IniFile.ParseText(
            "[Mesh]\nBuildingLight=yes\nGroundShadow=yes\nShadowLength=0.4\nDetailTexture=yes\nDetailSamples=2\nBakeWorkers=4\nFillLight=0.28\nKeyLight=0.75\nGloss=0.06\nTeamMask=yes\nUnlitMask=yes"));
        t.Check(profile.DetailSamples == 2 && MeshUnitProfile.Legacy.DetailSamples == 1,
            "增强采样需显式指定，旧资源保留单点显示采样");
        var lamp = new Vector3(-.6f, .25f, 1f);
        var basic = profile.Shading(lamp);
        var invalid = MeshUnitProfile.Parse(IniFile.ParseText("[Mesh]\nFillLight=NaN\nKeyLight=3\nGloss=-1\nShadowLength=4\nDetailSamples=16\nBakeWorkers=100"));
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
        var concurrent = profile.Prepare(new[] {flat},1,basic).Model;
        t.Check(concurrent.BakeWorkers == 4 && MeshUnitProfile.Legacy.BakeWorkers == 1,
            "方向帧按旁文件限制并行度，旧配置默认串行");
        t.Check(concurrent.DirectionWorkers == Math.Min(4, Environment.ProcessorCount),
            "不会超出可用处理器数");
        var pairs = concurrent.RenderDetailDirections(_=>true,36,9);
        bool exact = pairs.Length == 9;
        for (int i = 0; i < pairs.Length; i++)
        {
            var r = concurrent.RenderWithDetail(_=>true,MathF.PI*2f*i/pairs.Length,36,out var d);
            exact &= EqualAlpha(r,pairs[i].Frame) && EqualAlpha(d,pairs[i].Detail)
                && r.Pixels.SequenceEqual(pairs[i].Frame.Pixels) && d.Pixels.SequenceEqual(pairs[i].Detail.Pixels);
        }
        t.Check(exact, "串行与并行的索引、锚点、拾取帧和显示帧逐字节一致");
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
