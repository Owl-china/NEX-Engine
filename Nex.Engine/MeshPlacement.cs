using System;
using System.Numerics;
using Nex.Engine.Formats;

namespace Nex.Engine;

/// <summary>从整车旋转中心到部件共用局部原点的偏移，单位为模型归一化后的格。随车身转动，与炮塔方向无关。</summary>
public readonly record struct MeshPlacement(Vector2 Offset)
{
    public Vector2 Screen(float bodyAngle, float cellWidth)
    {
        var (s, c) = MathF.SinCos(bodyAngle);
        float x = Offset.X * c - Offset.Y * s, y = Offset.X * s + Offset.Y * c;
        return new Vector2(x-y, (x+y)*.5f)*cellWidth;
    }
    public Vector2 World(float cellWidth, float worldStep)
        => worldStep > 0 ? Offset * (cellWidth / worldStep) : default;
}

public sealed partial class MeshModel
{
    public MeshPlacement Placement { get; init; }
    // 静态单位单独启用，序列图集沿用其已有的全帧包围盒。
    internal bool AlignCanvas { get; init; }

    public VoxelSprite BakeFacing(Predicate<MeshPart> include, float angle, float cellWidth, float brightness)
    {
        var sprite = VoxelSprite.FromRaster(Render(include,angle,cellWidth),brightness);
        sprite.MeshShift = Placement.Screen(angle,cellWidth);
        return sprite;
    }
}

public sealed partial class VoxelSprite
{
    // 只有网格方向帧携带此标记。为零也保持浮点投影，避免把各层左上角分别取整。
    public Vector2? MeshShift { get; internal set; }

    public float ProjectOrigin(float value) => MeshShift.HasValue ? value : MathF.Round(value);
}
