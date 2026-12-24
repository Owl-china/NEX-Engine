using Nex.App;

namespace Nex.Tests;

/// <summary>
/// 低电力雷达：通电后播开机动画；断电时同一段动画倒放（收屏），播完停在第一帧；
/// 恢复供电再把开机动画从头正放一遍。
/// </summary>
internal static class RadarPowerTests
{
    public static void Run(TestRunner t)
    {
        var radar = new RadarPower();

        // 20 帧开机动画按 12 帧/秒播完约 1.67 秒
        t.Check(!radar.IsMapReady(20), "通电初期开机动画未播完，小地图不可用");

        for (var i = 0; i < 40; i++)
            radar.Update(0.05f, true);

        t.Check(radar.IsPowered, "电力充足时雷达保持通电");
        t.Check(radar.IsMapReady(20), "开机动画播完后小地图可用");

        // 电力跌破零：从当前帧开始倒放收屏动画
        var lastFrame = radar.FrameIndex(20);
        radar.Update(0.05f, false);
        t.Check(!radar.IsPowered, "低电力时雷达掉线");
        t.Check(!radar.IsMapReady(20), "掉线时小地图不可点");
        t.Equal(lastFrame, radar.FrameIndex(20), "断电瞬间保持当前帧，不跳变");
        t.Check(radar.IsShuttingDown(20), "断电后开始倒放收屏动画");
        t.Check(!radar.ShowStatic(20), "倒放期间仍按动画帧播放");

        radar.Update(0.9f, false);
        t.Check(radar.FrameIndex(20) < lastFrame, "倒放中帧号往回退");
        t.Check(radar.IsShuttingDown(20), "倒放尚未播完");

        // 累计 1.75 秒已超过整段 1.67 秒，倒放退到头并停在第一帧
        radar.Update(0.8f, false);
        t.Equal(0, radar.FrameIndex(20), "倒放结束停在第一帧");
        t.Check(radar.ShowStatic(20), "倒放播完后停在第一帧的收屏画面");
        t.EqualFloat(0f, radar.BootElapsed, "掉线时开机进度归零");

        for (var i = 0; i < 20; i++)
            radar.Update(0.05f, false);
        t.EqualFloat(0f, radar.BootElapsed, "掉线期间开机进度不累积");

        // 电力恢复：重新从第一帧播开机动画
        radar.Update(0.05f, true);
        t.Check(radar.IsPowered, "恢复供电后雷达重新通电");
        t.Check(!radar.IsMapReady(20), "刚恢复供电时开机动画从头播放");
        t.Check(!radar.IsShuttingDown(20), "恢复供电后不再倒放");
        t.EqualFloat(0.05f, radar.BootElapsed, "恢复供电后开机进度重新计时");

        for (var i = 0; i < 40; i++)
            radar.Update(0.05f, true);
        t.Check(radar.IsMapReady(20), "重播完开机动画后小地图恢复可用");
    }
}
