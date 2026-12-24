#if NEX_BETA
using System;
using Vortice.Direct3D12;

namespace Nex.Engine.Native;

// 每个交换链槽一个查询区。只在该槽原有围栏通过后读取，不阻塞当前帧。
internal sealed unsafe partial class DxRenderer
{
    private const int StampCount = 5;
    private ID3D12QueryHeap? _queries;
    private ID3D12Resource? _times;
    private double _tickMs;
    private readonly bool[] _hasTimes = new bool[Buffers];
    private int _stamp;
    private bool _noClock;
    private readonly double[] _totals = new double[4];
    private int _samples;

    internal void MarkGpu(int stage)
    {
        if (_noClock || stage != _stamp) return;
        if (_queries == null)
        {
            try
            {
                _queue.GetTimestampFrequency(out ulong hz).CheckError();
                if (hz == 0) { _noClock = true; return; }
                _tickMs = 1000d / hz;
                _queries = Own(_device.CreateQueryHeap<ID3D12QueryHeap>(
                    new QueryHeapDescription(QueryHeapType.Timestamp, Buffers * StampCount, 0)));
                _times = Own(_device.CreateCommittedResource(HeapType.Readback,
                    ResourceDescription.Buffer(Buffers * StampCount * 8), ResourceStates.CopyDest));
            }
            catch (SharpGen.Runtime.SharpGenException) { _noClock = true; return; }
        }
        Flush();
        _cmd.EndQuery(_queries, QueryType.Timestamp, (uint)(_index * StampCount + _stamp++));
    }

    private void ResolveGpu(bool present)
    {
        if (present && _stamp == StampCount - 1)
        {
            MarkGpu(StampCount - 1);
            _cmd.ResolveQueryData(_queries!, QueryType.Timestamp, (uint)(_index * StampCount),
                StampCount, _times!, (ulong)(_index * StampCount * 8));
            _hasTimes[_index] = true;
        }
        _stamp = 0;
    }

    private void ReadGpu()
    {
        if (!_hasTimes[_index]) return;
        _hasTimes[_index] = false;
        var p = _times!.Map<ulong>(0) + _index * StampCount;
        try
        {
            for (int i = 0; i < 4; i++) if (p[i+1] < p[i]) return;
            for (int i = 0; i < 4; i++) _totals[i] += (p[i+1] - p[i]) * _tickMs;
            _samples++;
        }
        finally { _times.Unmap(0); }
    }

    internal string TakeGpu()
    {
        if (_samples == 0) return "GPU ms  --";
        double t = _totals[0]/_samples, s = _totals[1]/_samples;
        double fx = _totals[2]/_samples, ui = _totals[3]/_samples;
        Array.Clear(_totals);
        _samples = 0;
        return $"GPU {t+s+fx+ui:F2} ms  地形 {t:F2}  场景 {s:F2}  特效 {fx:F2}  UI {ui:F2}";
    }
}
#endif
