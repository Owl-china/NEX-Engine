using System;
using System.Collections.Generic;
using Nex.Core;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Nex.Tests")]

namespace Nex.App;

// 坐标以格角为原点。地面物件取落脚点，建筑保留完整的半开占地范围。
// 停靠物沿用母体占地，只在同一落点内提高顺序。
internal readonly record struct SceneItem(
    float X, float Y, float W, float H, Structure? Structure, Unit? Unit,
    int Decoration, int Scenery = -1, float Bias = 0)
{
    public static SceneItem Building(Structure s, Unit? occupant = null) =>
        new(s.X, s.Y, s.Width, s.Height, occupant == null ? s : null, occupant, -1);

    public static SceneItem Point(float x, float y, int index, float bias = 0) =>
        new(x, y, 0, 0, null, null, index, Bias: bias);

    public bool Air => Unit is { IsAircraft: true, Altitude: > .01f };
    public float Depth => X + Y + (W + H) * .5f + Bias;
    private int Rank => Structure != null || Scenery >= 0 ? 0 : Decoration >= 0 ? 1 : Unit == null ? 2 : 3;
    private int Id => Structure?.Id ?? Unit?.Id ?? (Scenery >= 0 ? Scenery : Decoration);

    public static int Compare(SceneItem a, SceneItem b)
    {
        int c = a.Air.CompareTo(b.Air);
        if (c == 0) c = a.Depth.CompareTo(b.Depth);
        if (c == 0) c = a.Rank.CompareTo(b.Rank);
        if (c == 0) c = a.X.CompareTo(b.X);
        if (c == 0) c = a.Id.CompareTo(b.Id);
        if (c == 0) c = a.Scenery.CompareTo(b.Scenery);
        return c;
    }

    // 两轴分别判断。正好落在左/上边界属于占地内，右/下边界已走出。
    private static bool EndsBefore(float start, float size, float other) =>
        size > 0 ? start + size <= other : start < other;

    public static int Relation(in SceneItem a, in SceneItem b)
    {
        bool behind = EndsBefore(a.X, a.W, b.X) || EndsBefore(a.Y, a.H, b.Y);
        bool ahead = EndsBefore(b.X, b.W, a.X) || EndsBefore(b.Y, b.H, a.Y);
        // 左右错开的对角物件互不遮挡。重合时也交给稳定的基础顺序。
        return behind == ahead ? 0 : behind ? -1 : 1;
    }
}

// 占地遮挡是偏序。把它直接塞进 Sort 比较器会破坏传递性。
// 先按中心纵深排，再就近建立遮挡约束。只有需要调序才运行拓扑排序。
internal sealed class SceneOrder
{
    private readonly List<(int Target, int Next)> _edges = new();
    private readonly List<SceneItem> _result = new();
    private readonly PriorityQueue<int, int> _ready = new();
    private int[] _head = Array.Empty<int>(), _degree = Array.Empty<int>();

    public void Sort(List<SceneItem> items)
    {
        items.Sort(SceneItem.Compare);
        int n = items.Count;
        float radius = 0;
        foreach (var item in items)
            radius = Math.Max(radius, (item.W + item.H) * .5f);
        if (radius == 0) return;

        if (_head.Length < n)
        {
            _head = new int[n * 2];
            _degree = new int[n * 2];
        }
        Array.Fill(_head, -1, 0, n);
        Array.Clear(_degree, 0, n);
        _edges.Clear();
        bool changed = false;
        int first = 0;
        for (int i = 0; i < n; ++i)
        {
            var a = items[i];
            if (a.W == 0) continue;
            // 只扫描建筑附近的纵深带，单位之间不做两两比较。
            float band = radius * 2 + 1;
            while (first < i && items[first].Depth < a.Depth - band) ++first;
            for (int j = first; j < n; ++j)
            {
                var b = items[j];
                if (b.Air || b.Depth > a.Depth + band) break;
                if (b.W > 0 && j <= i) continue;
                int order = SceneItem.Relation(a, b);
                if (order == 0) continue;
                int from = order < 0 ? i : j, to = order < 0 ? j : i;
                changed |= from > to;
                _edges.Add((to, _head[from]));
                _head[from] = _edges.Count - 1;
                ++_degree[to];
            }
        }
        if (!changed) return;

        _ready.Clear();
        _result.Clear();
        for (int i = 0; i < n; ++i)
            if (_degree[i] == 0) _ready.Enqueue(i, i);
        int fallback = 0;
        while (_result.Count < n)
        {
            // 非法交叠的自定义地图即使出现环，也按基础顺序解开，不漏画。
            if (!_ready.TryDequeue(out int i, out _))
            {
                while (_degree[fallback] < 0) ++fallback;
                i = fallback;
            }
            _degree[i] = -1;
            _result.Add(items[i]);
            for (int e = _head[i]; e >= 0; e = _edges[e].Next)
            {
                int j = _edges[e].Target;
                if (--_degree[j] == 0) _ready.Enqueue(j, j);
            }
        }
        items.Clear();
        items.AddRange(_result);
        _result.Clear();
    }
}
