#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class Unit
{
    // 只记录已经通过伤害、维修条件的事件。表现层不查找附近的维修车或建筑。
    public float HpBeforeLastHit { get; private set; }
    public float SecondsSinceHit { get; private set; } = float.PositiveInfinity;
    private float _repairRate, _selfHealRate;
    private List<(float Delay, float Amount)>? _nextRepairs;

    internal void BeginHealthStep(float dt)
    {
        SecondsSinceHit += dt;
        _repairRate = _selfHealRate = 0;
        _nextRepairs?.Clear();
    }

    internal void HealContinuously(float rate, float dt, bool toHalf = false)
    {
        if (toHalf) _selfHealRate += rate;
        else _repairRate += rate;
        Heal(rate * dt);
    }

    internal void NoteNextRepair(float delay, float amount)
    {
        var queue = _nextRepairs ??= new();
        int i = queue.Count;
        while (i > 0 && queue[i - 1].Delay > delay) i--;
        queue.Insert(i, (delay, amount));
    }

    /// <summary>维持当前条件时的预计增量。每辆定向维修车只预告下一发，不预支后续指令。</summary>
    public float ProjectedRepair(float seconds)
    {
        if (seconds <= 0 || IsDead || IsLoaded || Hp >= MaxHp) return 0;
        float gain = 0, time = 0;
        // 外部维修和自愈同时生效时，按合计速率求到达半血的时刻。
        void Advance(float until)
        {
            float dt = until - time;
            float rate = _selfHealRate + _repairRate;
            if (_selfHealRate > 0 && rate > 0)
                gain += _selfHealRate * Math.Clamp((MaxHp * .5f - Hp - gain) / rate, 0, dt);
            gain += _repairRate * dt;
            time = until;
        }
        if (_nextRepairs != null)
            foreach (var (delay, amount) in _nextRepairs)
            {
                if (delay > seconds) break;
                Advance(Math.Max(time, delay));
                gain += amount;
            }
        Advance(seconds);
        return Math.Clamp(gain, 0, MaxHp - Hp);
    }
}
#endif
