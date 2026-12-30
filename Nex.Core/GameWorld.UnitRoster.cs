#if NEX_BETA
using System;
using System.Collections;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class GameWorld
{
    // 顺序和重复次数只由列表决定。渲染反复查询同一组选中成员和编队时共用索引。
    private sealed class UnitRoster : IReadOnlyList<Unit>
    {
        private const int IndexFrom = 64;
        private readonly List<Unit> _items;
        private HashSet<Unit>? _index;
        private bool _valid;

        public UnitRoster() => _items = new();
        public UnitRoster(UnitRoster source) => _items = new(source._items);
        public int Count => _items.Count;
        public Unit this[int index] => _items[index];
        public List<Unit>.Enumerator GetEnumerator() => _items.GetEnumerator();
        IEnumerator<Unit> IEnumerable<Unit>.GetEnumerator() => GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public bool Contains(Unit unit)
        {
            if (Count < IndexFrom) return _items.Contains(unit);
            if (!_valid)
            {
                _index ??= new HashSet<Unit>(Count);
                foreach (var member in _items) _index.Add(member);
                _valid = true;
            }
            return _index!.Contains(unit);
        }

        public void Add(Unit unit)
        {
            _items.Add(unit);
            if (_valid) _index!.Add(unit);
        }

        public void AddRange(List<Unit> units)
        {
            _items.AddRange(units);
            if (_valid) foreach (var unit in units) _index!.Add(unit);
        }

        public bool Remove(Unit unit)
        {
            if (_valid && !_index!.Contains(unit)) return false;
            if (!_items.Remove(unit)) return false;
            // SelectMany 允许重复引用。移除第一项后，后面可能还有同一成员。
            Invalidate();
            return true;
        }

        public void RemoveAll(Predicate<Unit> match)
        {
            if (_items.RemoveAll(match) != 0) Invalidate();
        }

        public void Clear()
        {
            _items.Clear();
            Invalidate();
        }

        private void Invalidate()
        {
            if (!_valid) return;
            _index!.Clear();
            _valid = false;
        }
    }
}
#endif
