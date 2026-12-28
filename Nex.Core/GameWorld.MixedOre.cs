#if NEX_BETA
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class GameWorld
{
    // 只记录当前世界中尚未耗尽的宝石矿格。矿量与结算仍由原采矿流程处理。
    private readonly HashSet<int> _gemOreCells = new();

    public void AddGemField(int centerX, int centerY, int radius, int amount)
        => SetOreField(centerX, centerY, radius, amount, true);

    public bool IsGemCell(int x, int y)
        => IsInside(x, y) && _gemOreCells.Contains(CellKey(x, y));

    /// <summary>已采入且尚未卖出的宝石份数，包含被打断的采矿任务。</summary>
    public int HarvesterGemsOf(Unit unit)
        => _jobs.TryGetValue(unit.Id, out var job) ? job.OreMix.Gems : 0;

    // 每辆矿车的采矿任务拥有独立记录。卸货按入仓顺序逐份扣除。
    private sealed class CargoComposition
    {
        private readonly Queue<bool> _gems = new();
        public int Gems { get; private set; }

        public void Load(bool gem)
        {
            _gems.Enqueue(gem);
            if (gem)
                Gems++;
        }

        public bool Unload()
        {
            bool gem=_gems.TryDequeue(out bool stored) && stored;
            if(gem) Gems--;
            return gem;
        }
    }
}
#endif
