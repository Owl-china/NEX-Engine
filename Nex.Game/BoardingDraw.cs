#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using Nex.Core;

namespace Nex.App;

// 仅查询当前帧可见的目标。先完成常规排序，再把排在载具之后的乘员按原顺序
// 提到载具之前。脚点、地形裁切、绘制槽和其余物件的相对顺序都不变。
internal sealed class BoardingDraw
{
    private readonly Dictionary<Unit, int> _hosts = new();
    private readonly List<SceneItem> _result = new();
    private int[] _first = [], _next = [];

    internal bool Pending => _hosts.Count > 0;
    internal void Track(Unit host) => _hosts[host] = -1;

    internal void Apply(List<SceneItem> items, float range, Func<int, int, bool> overlap)
    {
        int n = items.Count;
        if (range <= 0) { _hosts.Clear(); return; }
        for (int i = 0; i < n; ++i)
            if (items[i].Unit is { } actor && _hosts.ContainsKey(actor)) _hosts[actor] = i;

        bool linked = false, changed = false;
        for (int i = n - 1; i >= 0; --i)
        {
            var passenger = items[i];
            if (passenger.Unit?.BoardingHost is not { } target ||
                !_hosts.TryGetValue(target, out int j) || j < 0) continue;
            var host = items[j];
            float x = passenger.X - host.X, y = passenger.Y - host.Y;
            // 地面乘员先于空中载具提交，但两者的体素模型仍共用深度缓冲。
            if (passenger.Air && !host.Air || x*x + y*y > range*range) continue;
            // 候乘只在画面交叠时调序。跨门动画则全程放在载具后，防止动作帧轮廓变化导致跳层。
            if (!overlap(passenger.DrawSlot, host.DrawSlot) && !passenger.Unit.ShowingEntry) continue;
            if (host.Air != passenger.Air) continue;
            if (!linked)
            {
                if (_first.Length < n) { _first = new int[n * 2]; _next = new int[n * 2]; }
                Array.Fill(_first, -1, 0, n);
                linked = true;
            }
            _next[i] = _first[j];
            _first[j] = i;
            changed |= i > j;
        }
        _hosts.Clear();
        if (!changed) return;

        // 一辆正在接人的车也可以是运输艇的乘员。先标记再递归，避免环或重复绘制。
        void Emit(int i)
        {
            int first = _first[i];
            if (first == -2) return;
            _first[i] = -2;
            for (int child = first; child >= 0; child = _next[child]) Emit(child);
            _result.Add(items[i]);
        }
        for (int i = 0; i < n; ++i) Emit(i);
        items.Clear();
        items.AddRange(_result);
        _result.Clear();
    }
}

internal sealed class UnitProjection
{
    private Vector3 _low, _high;
    private bool _solid;
    internal void Reset() => (_low, _high, _solid) = (new(float.MaxValue), new(float.MinValue), false);

    internal void Include(ReadOnlySpan<Vector3> corners, Matrix4x4 transform)
    {
        _solid = true;
        foreach (var corner in corners)
        {
            var p = Vector3.Transform(corner, transform);
            _low = Vector3.Min(_low, p);
            _high = Vector3.Max(_high, p);
        }
    }

    internal void Sprite(float left, float top, float right, float bottom)
        => (_low, _high, _solid) = (new(left, top, 0), new(right, bottom, 0), false);

    internal bool Overlaps(UnitProjection b) =>
        _low.X < b._high.X && _high.X > b._low.X && _low.Y < b._high.Y && _high.Y > b._low.Y;

    // VXL 的投影 Z 越大越靠前。只后移乘员所需的深度，保留模型内部的深度关系。
    // 精灵按提交顺序覆盖，没有 Z。
    internal float OffsetBehind(UnitProjection host) =>
        _solid && host._solid ? MathF.Min(0, host._low.Z - _high.Z - 1e-6f) : 0;
}

public sealed partial class Ra2Game
{
    private readonly BoardingDraw _boardingDraw = new();
    private readonly UnitProjection _passengerProjection = new(), _hostProjection = new();

    private void MeasureUnit(int slot, UnitProjection bounds)
    {
        ref readonly var row = ref _unitRows[slot];
        bounds.Reset();
        if (FramePose(slot, row.Actor, row.Key, out var art, out var model, out var projection))
            VehicleParts(row.Actor, art, model, projection, row.Frame, 1, 0, default, new(null, null, bounds));
        else if (TryGetUnitBodyRect(row.Actor, out var l, out var t, out var r, out var b, 1))
            bounds.Sprite(l, t, r, b);
    }

    private bool BoardingOverlap(int passenger, int host)
    {
        MeasureUnit(passenger, _passengerProjection);
        MeasureUnit(host, _hostProjection);
        if (!_passengerProjection.Overlaps(_hostProjection)) return false;
        _unitRows[passenger] = _unitRows[passenger] with { DepthOffset = _passengerProjection.OffsetBehind(_hostProjection) };
        return true;
    }
}
#endif
