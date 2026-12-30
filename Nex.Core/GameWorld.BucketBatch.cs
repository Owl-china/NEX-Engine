#if NEX_BETA
using System;
using System.Threading.Tasks;

namespace Nex.Core;

public sealed partial class GameWorld
{
    private readonly record struct BucketMember(bool Included, bool OtherOwner, bool Foot, bool Stationary);

    private static BucketMember ClassifyBucket(Unit unit, int owner, bool forCrush, bool forSeparation) =>
        InBuckets(unit)
            ? new(true, forCrush && unit.Owner != owner, forCrush && !unit.IsVehicle,
                (forCrush || forSeparation) && !unit.IsTrafficMoving)
            : default;

    // 仅批处理移动后的覆盖框计算。块长与并行度影响任务开销，不参与碰撞规则。
    private const int CoverageBlockSize = 1024;
    private static readonly ParallelOptions CoverageOptions = new()
    {
        MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 8)
    };
    private bool CanBatchCoverage => _units.Count >= 8 * CoverageBlockSize && CoverageOptions.MaxDegreeOfParallelism > 1;
    private BucketMember[] _bucketMembers = [];
    private Action<int>? _measureBlock;

    // 本阶段不增删、移动或修改单位。每块独占两个数组的同一下标段，不写空间桶。
    private void MeasureCoverageBlock(int block)
    {
        int owner = _units[0].Owner;
        int begin = block * CoverageBlockSize;
        int end = Math.Min(begin + CoverageBlockSize, _units.Count);
        for (int i = begin; i < end; i++)
        {
            var unit = _units[i];
            var member = ClassifyBucket(unit, owner, true, false);
            if (member.Included) CoverageAt(i, unit);
            _bucketMembers[i] = member;
        }
    }

    private bool RegisterCrushBatch()
    {
        int count = _units.Count;
        if (_bucketMembers.Length < count) Array.Resize(ref _bucketMembers, _coverage.Length);
        int blocks = (count + CoverageBlockSize - 1) / CoverageBlockSize;
        Parallel.For(0, blocks, CoverageOptions, _measureBlock ??= MeasureCoverageBlock);

        // 一个单位可能覆盖多个桶。等待全部测量完成后，保持原有首个阻挡者和伤害顺序。
        bool mixed = false;
        for (int i = 0; i < count; i++)
        {
            var member = _bucketMembers[i];
            if (!member.Included) continue;
            mixed |= member.OtherOwner;
            RegisterBuckets(_units[i], _coverage[i], member.Foot, member.Stationary);
        }
        return mixed;
    }
}
#endif
