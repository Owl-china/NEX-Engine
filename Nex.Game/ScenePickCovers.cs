#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

internal sealed partial class UnitPickFrame
{
    // Before 是前景提交时已有的单位部件数。只有这些部件可能被它挡住。
    // 保留屏幕投影，避免在下一帧移动相机后用新坐标拾取旧画面。
    internal delegate bool BuildingTest(BuildingArt art, int u, int v, Structure building, float x, float y);
    private readonly record struct Cover(int Before, Vector4 Bounds,
        PixelCoverage? Sprite = null, byte[]? Pixels = null, int Width = 0, int Height = 0,
        Structure? Building = null, BuildingArt? Art = null, float Scale = 1)
    {
        internal bool Blocks(float x, float y, BuildingTest? test)
        {
            if (x < Bounds.X || y < Bounds.Y || x >= Bounds.Z || y >= Bounds.W) return false;
            if (Building != null)
                return test!(Art!, (int)((x - Bounds.X) / Scale), (int)((y - Bounds.Y) / Scale),
                    Building, x, y);
            int u = (int)((x - Bounds.X) * Width / (Bounds.Z - Bounds.X));
            int v = (int)((y - Bounds.Y) * Height / (Bounds.W - Bounds.Y));
            if (Sprite != null) return Sprite.Hit(u, v);
            return (uint)u < Width && (uint)v < Height &&
                Pixels![4 * (u + v * Width) + 3] > BuildingPickRules.Active.AlphaThreshold;
        }
    }

    private readonly List<Cover> _covers = new();
    private readonly List<Cover> _nearby = new();
    private readonly Dictionary<IDamageable, (int Start, int End)> _clips = new();
    private readonly List<Vector4> _rects = new();
    private BuildingTest? _buildingTest;
    private int _underwaterStart, _underwaterEnd;

    private void ResetCovers()
    {
        _covers.Clear();
        _nearby.Clear();
        _clips.Clear();
        _rects.Clear();
        _underwaterStart = _underwaterEnd = 0;
    }

    internal int PartCount => _parts.Count;

    // 水下模板由首个通过的片元占用，水面以上仍按实际绘制顺序覆盖。
    internal void FinishUnderwater(int first)
    {
        _underwaterStart = first;
        _underwaterEnd = _parts.Count;
        _parts.Reverse(first, _underwaterEnd - first);
    }

    // 与渲染端共用同一批 x,y,width,height 裁切矩形，输入阶段只读快照。
    internal void Occlude(IDamageable actor, ReadOnlySpan<Vector4> rectangles)
    {
        // 残骸、登车中的乘员仍需裁切。是否可选由记录实体部件时的 Present 单独判断。
        if (rectangles.IsEmpty) return;
        int first = _rects.Count;
        foreach (var r in rectangles) _rects.Add(r);
        _clips[actor] = (first, _rects.Count);
    }

    // 直接保留渲染端的矩形格式。地基、楼体和拾取共用本帧同一份屏幕范围。
    internal ReadOnlySpan<Vector4> TerrainSpans(IDamageable actor) =>
        _clips.TryGetValue(actor, out var range)
            ? CollectionsMarshal.AsSpan(_rects)[range.Start..range.End] : default;

    internal bool TerrainHidden(IDamageable actor, float px, float py)
    {
        foreach (ref readonly var r in TerrainSpans(actor))
            if (px >= r.X && px < r.X + r.Z && py >= r.Y && py < r.Y + r.W) return true;
        return false;
    }

    internal void CoverSprite(Vector4 bounds, PixelCoverage mask) =>
        _covers.Add(new(_parts.Count, bounds, mask, Width: mask.Width, Height: mask.Height));

    internal void CoverMapProp(Vector4 bounds, byte[] rgba, int width, int height) =>
        _covers.Add(new(_parts.Count, bounds, Pixels: rgba, Width: width, Height: height));

    internal void CoverBuilding(Vector4 bounds, Structure building, BuildingArt art, float scale, BuildingTest hit)
    {
        _buildingTest = hit;
        _covers.Add(new(_parts.Count, bounds, Building: building, Art: art, Scale: scale));
    }

    // 框选先剔除不与部件相交的前景。常规体素仍用原来的面片交集快速路径。
    private bool FindCovers(int index, Vector4 bounds)
    {
        _nearby.Clear();
        var covers = CollectionsMarshal.AsSpan(_covers);
        for (int i = covers.Length - 1; i >= 0 && covers[i].Before > index; --i)
        {
            var b = covers[i].Bounds;
            if (b.X < bounds.Z && b.Y < bounds.W && b.Z > bounds.X && b.W > bounds.Y)
                _nearby.Add(covers[i]);
        }
        return _nearby.Count != 0 || _clips.ContainsKey(_parts[index].Unit) ||
            (index >= _underwaterStart && index + 1 < _underwaterEnd);
    }

    private bool Hidden(int index, int x, int y, bool nearby = false)
    {
        var parts = CollectionsMarshal.AsSpan(_parts);
        var actor = parts[index].Unit;
        float px = x + .5f, py = y + .5f;
        if (TerrainHidden(actor, px, py)) return true;
        var covers = CollectionsMarshal.AsSpan(nearby ? _nearby : _covers);
        for (int i = covers.Length - 1; i >= 0 && covers[i].Before > index; --i)
            if (covers[i].Blocks(px, py, _buildingTest)) return true;
        if (index >= _underwaterStart && index < _underwaterEnd)
            for (int i = index + 1; i < _underwaterEnd; ++i)
                if (parts[i].Unit != actor && parts[i].Hit(x, y)) return true;
        return false;
    }
}

public sealed partial class Ra2Game
{
    private UnitPickFrame.BuildingTest? _testBuildingCover;

    private void TrackPickCover(in SceneItem item)
    {
        if (_unitPicks.PartCount == 0 || item.Unit != null) return;
        if (item.Structure is {} building)
        {
            if (!_buildingArt.TryGetValue(building.Type, out var art) || art.Frames.Count == 0) return;
            var (cx, bottom) = StructureAnchor(building.X, building.Y, building.Width, building.Height, art);
            float half = art.CanvasWidth * Zoom / 2f;
            _unitPicks.CoverBuilding(new(cx - half, bottom - art.CanvasHeight * Zoom, cx + half, bottom),
                building, art, Zoom, _testBuildingCover ??= HitStructureArt);
            return;
        }
        if (item.Scenery < 0 && item.Decoration < 0) return;
        var (ox, oy, z) = DecorationOrigin();
        if (item.Scenery >= 0)
        {
            var a = _scenery[item.Scenery];
            float x = ox + a.Left * z, y = oy + a.Top * z;
            _unitPicks.CoverMapProp(new(x, y, x + a.Width * z, y + a.Height * z),
                a.Pixels, a.Width * a.Scale, a.Height * a.Scale);
        }
        else
        {
            var d = _decorations[item.Decoration];
            float x = ox + d.X * z, y = oy + d.Y * z;
            _unitPicks.CoverSprite(new(x, y, x + d.Sprite.Width * z, y + d.Sprite.Height * z),
                d.Sprite.DisguiseMask);
        }
    }
}
#endif
