using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

/// <summary>
/// 一辆体素载具的美术资源：一个 VXL（可含多个肢体、多帧）+ 一个可选的 HVA。
///
/// 原版把车体、炮塔、炮管各自当成一个 VXL，每个 VXL 里还可能拆成多个肢体，
/// 每个肢体在每一帧上都由 HVA 给出一个 3×4 变换矩阵。
/// Beta 实时绘制共享三维表面和每帧的部件矩阵。需要贴图时再按朝向合成精灵，
/// 绘制时和单肢体模型走完全相同的贴图路径。
/// 多帧精灵是按需烘焙的：游戏里载具绝大多数只用到第 0 帧，没必要开局就把
/// 所有帧 × 所有朝向都烘一遍。
/// </summary>
public sealed partial class VoxelUnitArt
{
    /// <summary>最多烘焙的帧数。异常 MOD 的 HVA 帧数可能很大，截断避免内存爆掉。</summary>
    private const int MaxBakedFrames = 16;

    private readonly VxlFile _vxl;
    private readonly HvaFile? _hva;
    private readonly Palette _palette;
    private readonly VplFile? _vpl;
    private readonly int _facings;
    private readonly float _brightness;
    private readonly Func<VxlLimb, float> _cellWidthFor;
    private readonly bool _syntheticRotorFrames;
    private readonly Dictionary<int, VoxelSprite[]> _frames = new();

    /// <summary>直升机的顶视地面影子，按帧缓存；旋翼影子要和本体用同一帧一起转。</summary>
    private readonly Dictionary<int, VoxelSprite[]> _groundShadows = new();

    private VoxelUnitArt(VxlFile vxl, HvaFile? hva, Palette palette, VplFile? vpl, int facings,
        float brightness, Func<VxlLimb, float> cellWidthFor, bool syntheticRotorFrames)
    {
        _vxl = vxl;
        _hva = hva;
        _palette = palette;
        _vpl = vpl;
        _facings = Math.Max(1, facings);
        _brightness = brightness;
        _cellWidthFor = cellWidthFor;
        _syntheticRotorFrames = syntheticRotorFrames;
    }

#if NEX_BETA
    // 同一份几何与已校正的 HVA，只替换所属色。贴图和表面缓存各自持有。
    internal VoxelUnitArt WithPalette(Palette palette) =>
        new(_vxl,_hva,palette,_vpl,_facings,_brightness,_cellWidthFor,_syntheticRotorFrames);
#endif

    /// <summary>读取并准备一份体素美术；VXL 不存在时返回 null（调用方可以跳过该单位）。</summary>
    public static VoxelUnitArt? Load(Ra2AssetLibrary library, string vxlName, string? hvaName,
        Palette palette, VplFile? vpl, int facings, float brightness, Func<VxlLimb, float> cellWidthFor)
    {
        var vxl = library.LoadVxl(vxlName);
        if (vxl is null)
            return null;

        HvaFile? hva = null;
        if (!string.IsNullOrWhiteSpace(hvaName))
        {
            // HVA 是可选资源：缺失或损坏都不应该让模型加载失败
            try
            {
                hva = library.LoadHva(hvaName);
            }
            catch (InvalidDataException)
            {
                hva = null;
            }
        }

        hva = NormalizeHva(hva, vxl, vxlName, out var syntheticRotorFrames);

        return new VoxelUnitArt(vxl, hva, palette, vpl, facings, brightness, cellWidthFor, syntheticRotorFrames);
    }

    /// <summary>
    /// 修正个别 HVA 的平移单位：夜莺直升机的旋翼 HVA 平移量按 1/12 体素导出，
    /// 直接使用会把两块旋翼甩到模型外几百格。缩回体素空间后正好还原原版
    /// 「前、后各一副旋翼」的摆位；旋转分量保持不变，用来播放旋翼自转。
    /// </summary>
    private const float HvaTranslationTolerance = 4f;
    private const float HvaTranslationUnitScale = 1f / 12f;

    /// <summary>旋翼补帧数量：原版 HVA 只有两帧，补到 12 帧后旋转看起来连续。</summary>
    private const int SyntheticRotorFrameCount = 12;

    /// <summary>宽而扁的肢体视为旋翼：XY 展开很大、Z 只有几层。</summary>
    private const float RotorMinSpan = 40f;
    private const float RotorMaxThickness = 8f;

    private static HvaFile? NormalizeHva(HvaFile? hva, VxlFile vxl, string name, out bool syntheticRotorFrames)
    {
        syntheticRotorFrames = false;

        if (hva is null || hva.FrameCount <= 0 || hva.LimbNames.Count == 0)
            return hva;

        var limbs = vxl.LimbsAt(0);
        if (limbs.Count == 0)
            return hva;

        var extent = 1f;
        foreach (var limb in limbs)
            extent = MathF.Max(extent, MathF.Max(limb.SizeX, MathF.Max(limb.SizeY, limb.SizeZ)));

        var maxTranslation = 0f;
        for (var frame = 0; frame < hva.FrameCount; frame++)
        {
            for (var limb = 0; limb < hva.LimbNames.Count; limb++)
            {
                var (x, y, z) = hva.GetTranslation(frame, limb);
                maxTranslation = MathF.Max(maxTranslation, MathF.Sqrt(x * x + y * y + z * z));
            }
        }

        // 已标定素材按文件单位换算。大型机身可能掩盖分离很远的旋翼，不能只靠最大边判断。
        syntheticRotorFrames = maxTranslation > extent * HvaTranslationTolerance;
        float scale = syntheticRotorFrames ? HvaTranslationUnitScale : 1f;
#if NEX_BETA
        if (UnitArtRules.HvaUnitsFor(name) is float units) scale = 1f / units;
#endif
        if (scale == 1f) return hva;

        var limbCount = hva.LimbNames.Count;
        return hva.WithTranslations(index =>
        {
            var frame = index / limbCount;
            var limb = index % limbCount;
            var (x, y, z) = hva.GetTranslation(frame, limb);
            return (x * scale, y * scale, z * scale);
        });
    }

    private static bool IsRotorLimb(VxlLimb limb)
        => limb.SizeZ <= RotorMaxThickness
            && limb.SizeX >= RotorMinSpan
            && limb.SizeY >= RotorMinSpan;

    /// <summary>可烘焙的帧数：旋翼模型用补出来的连续帧，其它模型取 VXL 与 HVA 的较大者。</summary>
    public int FrameCount => _syntheticRotorFrames
        ? SyntheticRotorFrameCount
        : Math.Min(Math.Max(_vxl.FrameCount, _hva?.FrameCount ?? 1), MaxBakedFrames);

    public bool HasHva => _hva is not null;

    public int Facings => _facings;

    /// <summary>指定帧的肢体数量；帧号越界时夹到有效范围。</summary>
    public int LimbCount(int frame) => LimbsAt(frame).Count;

    /// <summary>指定帧的第一个肢体（通常是主体），用于折算占地与烘焙残骸。</summary>
    public VxlLimb PrimaryLimb(int frame)
    {
        var limbs = LimbsAt(frame);
        return limbs[0];
    }

    /// <summary>
    /// 把第 0 帧以外的所有帧提前烘好。多帧模型（直升机旋翼 12 帧）如果留到运行时
    /// 边飞边烘，进入游戏后旋翼转到新帧时会集中烘焙 32 个朝向，造成一次明显卡顿；
    /// 在加载阶段一次烘完，代价只是进图多花一点时间，运行时就不会再卡。
    /// </summary>
    public void PrebakeFrames()
    {
        for (var frame = 1; frame < FrameCount; frame++)
            GetSprite(frame, 0);
    }

    /// <summary>
    /// 取直升机的地面影子：从模型顶部（旋翼）竖直投到地面的顶视轮廓，而不是侧视剪影。
    /// 和本体一样按当前旋翼帧烘焙，旋翼转动时地面上的桨叶影子会同步跟着转。
    /// </summary>
    public VoxelSprite? GetGroundShadow(int frame, int facing)
    {
        var clamp = Math.Min(Math.Clamp(frame, 0, FrameCount - 1), MaxBakedFrames - 1);
        if (!_groundShadows.TryGetValue(clamp, out var shadows))
        {
            var parts = BuildParts(clamp);
            if (parts.Count == 0)
                return null;

            shadows = VoxelSprite.BakeComposedGroundShadow(parts, _palette, _facings, _vpl);
            _groundShadows[clamp] = shadows;
        }

        var index = NormalizeFacing(facing);
        return index >= 0 && index < shadows.Length ? shadows[index] : null;
    }

    /// <summary>直升机加载时把整圈旋翼帧的顶视影子提前烘好，避免飞行中每换一帧就卡一下。</summary>
    public void PrebakeGroundShadow()
    {
        for (var frame = 0; frame < FrameCount; frame++)
            GetGroundShadow(frame, 0);
    }

    private IReadOnlyList<VxlLimb> LimbsAt(int frame)
        => _vxl.LimbsAt(Math.Min(Math.Clamp(frame, 0, _vxl.FrameCount - 1), MaxBakedFrames - 1));

    /// <summary>取某帧某朝向上的合成精灵；没烘焙过就先烘焙这一帧的整帧。</summary>
    public VoxelSprite? GetSprite(int frame, int facing)
    {
        var sprites = EnsureFrame(frame);
        if (sprites is null)
            return null;

        var index = NormalizeFacing(facing);
        return index >= 0 && index < sprites.Length ? sprites[index] : null;
    }

#if NEX_BETA
    private Vector2? _waterline;
    internal Vector2 Waterline()
    {
        if (_waterline.HasValue) return _waterline.Value;
        // 在模型下部取一段船壳的实际外包尺寸，排除桅杆、雷达和旋翼。
        var parts=BuildParts(0);
        float floor=float.MaxValue;
        foreach(var (limb,hva,width) in parts)
        {
            var matrix=VoxelSurface.LimbMatrix(hva ?? HvaTransform.Identity,width);
            var corner=new Vector3(limb.Bounds[0],limb.Bounds[1],limb.Bounds[2]);
            floor=MathF.Min(floor,Vector3.Transform(corner,matrix).Z);
        }
        var min=new Vector2(float.MaxValue);
        var max=new Vector2(float.MinValue);
        foreach(var (limb,hva,width) in parts)
        {
            var matrix=VoxelSurface.LimbMatrix(hva ?? HvaTransform.Identity,width);
            var corner=new Vector3(limb.Bounds[0],limb.Bounds[1],limb.Bounds[2]);
            for(int z=0;z<limb.SizeZ;z++)
            for(int y=0;y<limb.SizeY;y++)
            for(int x=0;x<limb.SizeX;x++)
            {
                if(!limb.IsSolid(x,y,z) || limb.GetColor(x,y,z)==0) continue;
                var p=Vector3.Transform(corner+new Vector3(x,y,z),matrix);
                if(p.Z>floor+8) continue;
                var xy=new Vector2(p.X,p.Y);
                min=Vector2.Min(min,xy);
                max=Vector2.Max(max,xy);
            }
        }
        _waterline=max.X>min.X ? max-min+Vector2.One : new Vector2(50,18);
        return _waterline.Value;
    }

    private readonly Dictionary<VxlLimb, VoxelSurface> _surfaces = new();
    private readonly Dictionary<int,SolidPart[]> _solidFrames = new();
    // Keys refer to the VXL file order, even when the drawing order moves
    // the rotors behind the fuselage. Cache rest transforms, never live edits.
    private readonly record struct SolidPart(VoxelSurface Surface,Matrix4x4 Local,Matrix4x4 Rest,
        int Index,string? BodyKey,string? TowerKey,string? TubeKey)
    {
        internal Matrix4x4 Placed(ModelLayout? layout,string group)
        {
            if(BodyKey==null||layout is not {Poses.Count:>0})return Local;
            var key=group switch {ModelLayout.Tower=>TowerKey,ModelLayout.Tube=>TubeKey,_=>BodyKey};
            if(key==null||!layout.Poses.TryGetValue(key,out var pose))return Local;
            return ModelLayout.Pixels(pose.Animate(ModelLayout.Cells(Rest),ModelLayout.Cells(Local)));
        }
    }

    private int FileIndex(int frame,VxlLimb limb)
    {
        var raw=LimbsAt(frame);
        for(int j=0;j<raw.Count;j++)if(ReferenceEquals(raw[j],limb))return j;
        throw new InvalidDataException("无法识别体素肢体。");
    }
    private SolidPart[] SolidParts(int frame)
    {
        frame = Math.Clamp(frame, 0, FrameCount - 1);
        if (_solidFrames.TryGetValue(frame, out var cached)) return cached;
        var parts = BuildParts(frame);
        var result = new SolidPart[parts.Count];
        for (var i = 0; i < parts.Count; ++i)
        {
            var (limb, transform, width) = parts[i];
            if (!_surfaces.TryGetValue(limb, out var surface))
                _surfaces[limb] = surface = new VoxelSurface(limb, _palette, _vpl, _brightness);
            var local=VoxelSurface.LimbMatrix(transform??HvaTransform.Identity,width);
            int index=FileIndex(frame,limb);
            var rest=local;
            if(parts.Count>1&&frame!=0)
                foreach(var prior in SolidParts(0))if(prior.Index==index){rest=prior.Local;break;}
            string? Key(string root)=>parts.Count>1?ModelLayout.LimbKey(root,index):null;
            result[i]=new(surface,local,rest,index,Key(ModelLayout.Body),Key(ModelLayout.Tower),Key(ModelLayout.Tube));
        }
        return _solidFrames[frame] = result;
    }
    internal Matrix4x4 LimbPlacement(int frame,int index,ModelLayout? layout,string group=ModelLayout.Body)
    {
        foreach(var part in SolidParts(frame))if(part.Index==index)return part.Placed(layout,group);
        throw new ArgumentOutOfRangeException(nameof(index));
    }

    // 棋盘和资源浏览器共享 VXL 的朝向约定，沿用各自的帧数和取景范围。
    internal Matrix4x4 FacingRotation(int facing) =>
        Matrix4x4.CreateRotationZ(NormalizeFacing(facing) * MathF.Tau / _facings);

    internal void PrepareLabMeshes()
    {
        foreach (var part in SolidParts(0)) part.Surface.PrepareGeometry();
    }

    internal void DrawSolid(SpriteRenderer renderer, int frame, Matrix4x4 model, Matrix4x4 projection, float alpha, float flash,
        UnitLight lighting = default, UnitPickSink pick = default, ModelLayout? layout=null, string group=ModelLayout.Body)
    {
        foreach (var part in SolidParts(frame))
            pick.DrawVoxels(renderer, part.Surface, part.Placed(layout,group) * model, projection, alpha, flash, lighting);
    }

    // 在 HVA 部件变换之后取支撑高度，翻转时不会绕模型原点钻进地面。
    internal float LowestZ(int frame, Matrix4x4 orientation, ModelLayout? layout=null, string group=ModelLayout.Body)
    {
        float z = float.PositiveInfinity;
        foreach (var part in SolidParts(frame))
        {
            var m = part.Placed(layout,group) * orientation;
            foreach (var point in part.Surface.Extents)
                z = MathF.Min(z, point.X*m.M13 + point.Y*m.M23 + point.Z*m.M33 + m.M43);
        }
        return z;
    }

    internal (float Left, float Top, float Right, float Bottom) SolidBounds(int frame, Matrix4x4 transform, ModelLayout? layout=null)
    {
        var min = new Vector2(float.MaxValue);
        var max = new Vector2(float.MinValue);
        foreach (var part in SolidParts(frame))
        {
            var matrix = part.Placed(layout,ModelLayout.Body) * transform;
            foreach (var point in part.Surface.Extents)
            {
                var p = Vector3.Transform(point, matrix);
                var xy = new Vector2(p.X, p.Y);
                min = Vector2.Min(min, xy);
                max = Vector2.Max(max, xy);
            }
        }
        return (min.X, min.Y, max.X, max.Y);
    }
#endif

    private int NormalizeFacing(int facing)
    {
        var index = facing % _facings;
        return index < 0 ? index + _facings : index;
    }

    private VoxelSprite[]? EnsureFrame(int frame)
    {
        var clamp = Math.Min(Math.Clamp(frame, 0, FrameCount - 1), MaxBakedFrames - 1);

        if (_frames.TryGetValue(clamp, out var cached))
            return cached;

        var parts = BuildParts(clamp);
        if (parts.Count == 0)
            return null;

        var baked = VoxelSprite.BakeComposed(parts, _palette, _facings, _vpl, _brightness);
        _frames[clamp] = baked;
        return baked;
    }

    /// <summary>把某帧的各个肢体、HVA 变换与格宽整理成烘焙用的列表。</summary>
    private List<(VxlLimb Limb, HvaTransform? Transform, float CellWidth)> BuildParts(int frame)
    {
        var limbs = LimbsAt(frame);
        var parts = new List<(VxlLimb Limb, HvaTransform? Transform, float CellWidth)>(limbs.Count);

        // 旋翼补帧：肢体位置、机身都固定用 HVA 第 0 帧，
        // 只有旋翼围绕自己的中心按帧号均匀旋转一整圈
        var rotorAngle = MathF.PI * 2f * frame / SyntheticRotorFrameCount;

        for (var limbIndex = 0; limbIndex < limbs.Count; limbIndex++)
        {
            var limb = limbs[limbIndex];

            // HVA 的肢体先按名字匹配（不同工具导出的顺序可能不一致），匹配不到再按序号
            HvaTransform? transform = null;
            if (_hva is not null)
            {
                var transformFrame = _syntheticRotorFrames ? 0 : frame;
                transform = _hva.GetTransform(transformFrame, limb.Name)
                    ?? _hva.GetTransform(transformFrame, limbIndex);

                if (_syntheticRotorFrames && transform is { } baseTransform && IsRotorLimb(limb))
                {
                    // HVA 的旋转本来就绕肢体本地原点（旋翼轴心）进行，
                    // 补帧必须保持同样的轴心，否则旋翼会一边转一边绕着包围盒中心漂
                    transform = baseTransform.WithRotationAroundZ(rotorAngle, 0f, 0f);
                }
            }

            parts.Add((limb, transform, _cellWidthFor(limb)));
        }

        // 合成时后画的肢体盖住先画的：旋翼必须压在机身上方，
        // 所以把宽而扁的旋翼肢体整体挪到列表最后，避免机身盖住旋翼
        if (parts.Count > 1)
        {
            var rotors = new List<(VxlLimb Limb, HvaTransform? Transform, float CellWidth)>();
            for (var i = parts.Count - 1; i >= 0; i--)
            {
                if (!IsRotorLimb(parts[i].Limb))
                    continue;

                rotors.Add(parts[i]);
                parts.RemoveAt(i);
            }

            rotors.Reverse();
            parts.AddRange(rotors);
        }

        return parts;
    }

    /// <summary>画该帧该朝向的剪影阴影；合成精灵只有一张，锚点和车体一致。</summary>
    public void DrawShadow(SpriteRenderer renderer, int frame, int facing, float originX, float originY,
        float scale, int offsetX, int offsetY)
    {
        var sprite = GetSprite(frame, facing);
        if (sprite is null)
            return;

        renderer.Draw(sprite.Shadow,
            originX - sprite.AnchorX * scale + offsetX,
            originY - sprite.AnchorY * scale + offsetY,
            sprite.Shadow.Width * scale, sprite.Shadow.Height * scale);
    }

    /// <summary>画该帧该朝向的合成精灵。offsetX/offsetY 是屏幕像素位移（炮管后坐用）。</summary>
    public void Draw(SpriteRenderer renderer, int frame, int facing, float originX, float originY,
        float scale, float offsetX = 0f, float offsetY = 0f)
    {
        var sprite = GetSprite(frame, facing);
        if (sprite is null)
            return;

        renderer.Draw(sprite.Texture,
            originX - sprite.AnchorX * scale + offsetX,
            originY - sprite.AnchorY * scale + offsetY,
            sprite.Texture.Width * scale, sprite.Texture.Height * scale);
    }

    /// <summary>该帧所有肢体包围盒在 +X（炮口方向）上的最大延伸（体素单位），用来估算炮口长度。</summary>
    public float MaxTipX(int frame)
    {
        var limbs = LimbsAt(frame);
        var maxX = 0f;
        foreach (var limb in limbs)
        {
            if (limb.Bounds.Length < 6)
                continue;

            maxX = MathF.Max(maxX, limb.Bounds[3]);
        }

        return maxX;
    }

    /// <summary>该帧所有肢体在 X 方向的最大长度与 Y 方向的最大宽度（体素单位），用于折算占地。</summary>
    public (float Length, float Width) FootprintExtents(int frame)
    {
        var limbs = LimbsAt(frame);
        var length = 0f;
        var width = 0f;
        foreach (var limb in limbs)
        {
            length = MathF.Max(length, limb.SizeX);
            width = MathF.Max(width, limb.SizeY);
        }

        return (length, width);
    }
}
