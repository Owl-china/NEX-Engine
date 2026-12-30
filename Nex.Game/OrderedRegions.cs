#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.App;

// 投影区域提供保守的包围框。命中规则由各自的精确判定决定。
internal interface IHitRegion
{
    (float Left, float Top, float Right, float Bottom) Bounds { get; }
    bool Hit(float x, float y);
}

// 保留最后登记优先。小集合直接倒查，只有大集合第一次被查询时才建桶。
internal sealed class OrderedRegions<T> where T : struct, IHitRegion
{
    private const int Side = 64, IndexFrom = 64;
    private readonly List<T> _items = new();
    private readonly List<(int Item, int Next)> _links = new();
    private int[]? _heads;
    private int _indexed;
    public int Count => _items.Count;

    public void Add(T item) => _items.Add(item);
    public void Clear()
    {
        _items.Clear();
        _indexed = 0;
    }

    // 以投影坐标的 128 个单位分格。周期重叠只会多查候选，不会影响精判。
    private static int Cell(float v) => (int)MathF.Floor(v / 128f);
    private static int Bucket(int x, int y) => (y & (Side-1)) * Side + (x & (Side-1));

    private void Build()
    {
        _heads ??= new int[Side * Side];
        Array.Clear(_heads);
        _links.Clear();
        for (int i = 0; i < Count; ++i)
        {
            var b = _items[i].Bounds;
            int x0 = Cell(b.Left), y0 = Cell(b.Top);
            // 每个区域在同一个桶中至多出现一次，包含跨整个周期的区域。
            int dx = (int)Math.Min(Side - 1, (long)Cell(b.Right) - x0);
            int dy = (int)Math.Min(Side - 1, (long)Cell(b.Bottom) - y0);
            for (int y = 0; y <= dy; ++y)
            for (int x = 0; x <= dx; ++x)
            {
                int bin = Bucket(x0+x, y0+y);
                _links.Add((i, _heads[bin]));
                _heads[bin] = _links.Count;
            }
        }
        _indexed = Count;
    }

    public bool TryFind(float x, float y, out T result)
    {
        bool indexed = Count >= IndexFrom;
        if (indexed && _indexed != Count) Build();
        int next = indexed ? _heads![Bucket(Cell(x), Cell(y))] : Count;
        while (next != 0)
        {
            int i;
            if (indexed) (i, next) = _links[next - 1];
            else i = --next;
            var candidate = _items[i];
            if (!candidate.Hit(x, y)) continue;
            result = candidate;
            return true;
        }
        result = default;
        return false;
    }
}
#endif
