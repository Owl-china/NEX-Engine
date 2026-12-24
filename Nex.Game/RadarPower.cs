using System;

namespace Nex.App;

/// <summary>
/// 雷达的供电状态：电力充足时正常显示小地图；电力不足时把开机动画倒放一遍（雷达收屏），
/// 播完后雷达屏停在第一帧；恢复供电后从第一帧重新播开机动画，和原版断电重开的表现一致。
/// 逻辑不依赖渲染，开机与收屏进度单独记，可单独测试。
/// </summary>
public sealed class RadarPower
{
    /// <summary>当前是否通着电。断电期间不允许显示或点击小地图。</summary>
    public bool IsPowered { get; private set; } = true;

    /// <summary>本次上电后经过的时间，供雷达开机动画取帧；断电时保持 0。</summary>
    public float BootElapsed { get; private set; }

    /// <summary>断电瞬间的开机进度，倒放从这里往回走。</summary>
    public float ShutdownOffset { get; private set; }

    /// <summary>断电后经过的时间，用于把开机进度往回退。</summary>
    public float ShutdownElapsed { get; private set; }

    /// <summary>是否正在倒放收屏动画（断电且动画还没退到头）。</summary>
    public bool IsShuttingDown(int frameCount) =>
        !IsPowered && ShutdownElapsed < ReverseStart(frameCount);

    /// <summary>倒放是否已经播完：此后雷达屏保持第一帧的收屏画面。</summary>
    public bool ShowStatic(int frameCount) =>
        !IsPowered && ShutdownElapsed >= ReverseStart(frameCount);

    /// <summary>逐帧推进供电状态：掉电立即开始倒放开机动画，恢复供电则把开机动画从头重播。</summary>
    public void Update(float dt, bool hasPower)
    {
        if (!hasPower)
        {
            if (IsPowered)
            {
                // 记下断电那一刻的开机进度，倒放就从这里往回退
                IsPowered = false;
                ShutdownOffset = BootElapsed;
                ShutdownElapsed = 0f;
                BootElapsed = 0f;
            }
            else
            {
                ShutdownElapsed += dt;
            }

            return;
        }

        if (!IsPowered)
        {
            IsPowered = true;
            BootElapsed = 0f;
            ShutdownOffset = 0f;
            ShutdownElapsed = 0f;
        }

        BootElapsed += dt;
    }

    /// <summary>
    /// 雷达屏当前该画第几帧：通电时按开机进度正放，断电时把开机进度往回退（倒放）。
    /// 倒放退到头后固定在第一帧，渲染层不再覆盖雪花。
    /// </summary>
    public int FrameIndex(int frameCount)
    {
        if (IsPowered)
            return SidebarRadarLayout.FrameIndex(BootElapsed, frameCount);

        var reverse = MathF.Max(0f, ReverseStart(frameCount) - ShutdownElapsed);
        return SidebarRadarLayout.FrameIndex(reverse, frameCount);
    }

    /// <summary>小地图是否已经可以显示并接受点击：必须通着电，且开机动画播完。</summary>
    public bool IsMapReady(int frameCount) =>
        IsPowered && SidebarRadarLayout.IsMapVisible(BootElapsed, frameCount);

    /// <summary>
    /// 倒放的起点：断电时开机已播到哪里；超过整段动画时长就按整段算，
    /// 免得雷达正常显示很久后断电，还要倒放一大段并不存在的动画。
    /// </summary>
    private float ReverseStart(int frameCount) =>
        MathF.Min(ShutdownOffset, SidebarRadarLayout.AnimationSeconds(frameCount));
}
