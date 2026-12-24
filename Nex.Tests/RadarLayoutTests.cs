using System;
using Nex.App;

namespace Nex.Tests;

/// <summary>雷达屏与小地图：开机动画只播一次、格尺寸换算、点击换算成地图格。</summary>
internal static class RadarLayoutTests
{
    private const int FrameCount = 24;
    private const int MapSizeProbe = 64;

    private const float SidebarLeftProbe = 1752f;
    private const float RadarTopProbe = 32f;

    public static void Run(TestRunner t)
    {
        Animation(t);
        FrameIndexing(t);
        CellGeometry(t);
        TilePicking(t);
    }

    private static void Animation(TestRunner t)
    {
        t.EqualFloat(2f, SidebarRadarLayout.AnimationSeconds(FrameCount), "24 帧按 12 帧每秒播 2 秒");
        t.EqualFloat(0f, SidebarRadarLayout.AnimationSeconds(0), "没有动画帧时总时长为 0");

        t.Check(!SidebarRadarLayout.IsMapVisible(0f, FrameCount), "刚开机时不显示小地图");
        t.Check(!SidebarRadarLayout.IsMapVisible(0.5f, FrameCount), "动画播放中不显示小地图");
        t.Check(!SidebarRadarLayout.IsMapVisible(1.999f, FrameCount), "差一点播完时仍不显示小地图");
        t.Check(SidebarRadarLayout.IsMapVisible(2f, FrameCount), "动画播完的瞬间小地图接管屏幕");
        t.Check(SidebarRadarLayout.IsMapVisible(60f, FrameCount), "播完很久之后小地图仍在，不会再回到动画");
        t.Check(SidebarRadarLayout.IsMapVisible(0f, 0), "没有动画帧时小地图从一开始就可见");
    }

    private static void FrameIndexing(TestRunner t)
    {
        t.Equal(0, SidebarRadarLayout.FrameIndex(0f, FrameCount), "第 0 秒画第 0 帧");
        t.Equal(5, SidebarRadarLayout.FrameIndex(0.45f, FrameCount), "0.45 秒画第 5 帧");

        var previous = -1;
        for (var step = 0; step <= 100; step++)
        {
            var elapsed = step / 50f;
            var frame = SidebarRadarLayout.FrameIndex(elapsed, FrameCount);
            t.Check(frame >= previous, $"帧号随时间单调不减（{elapsed} 秒 -> 第 {frame} 帧）");
            t.Check(frame >= 0 && frame <= FrameCount - 1, $"帧号始终在 0~{FrameCount - 1} 内（第 {frame} 帧）");
            previous = frame;
        }

        t.Equal(FrameCount - 1, SidebarRadarLayout.FrameIndex(2f, FrameCount), "播到总时长时停在最后一帧");
        t.Equal(FrameCount - 1, SidebarRadarLayout.FrameIndex(60f, FrameCount), "很久之后仍停在最后一帧，不重播");
        t.Equal(0, SidebarRadarLayout.FrameIndex(1f, 0), "没有动画帧时返回第 0 帧");
        t.Equal(0, SidebarRadarLayout.FrameIndex(-1f, FrameCount), "负时间被夹到第 0 帧");
    }

    private static void CellGeometry(TestRunner t)
    {
        t.EqualFloat(142f, SidebarRadarLayout.ScreenWidth, "雷达屏宽 142 像素");
        t.EqualFloat(99f, SidebarRadarLayout.ScreenHeight, "雷达屏高 99 像素");

        t.EqualFloat(2.21875f, SidebarRadarLayout.CellWidth(MapSizeProbe), "64 格地图每格宽 2.21875 像素");
        t.EqualFloat(1.546875f, SidebarRadarLayout.CellHeight(MapSizeProbe), "64 格地图每格高 1.546875 像素");

        t.EqualFloat(SidebarLeftProbe + 12f, SidebarRadarLayout.MapLeft(SidebarLeftProbe), "小地图左边界贴齐雷达屏");
        t.EqualFloat(RadarTopProbe + 4f, SidebarRadarLayout.MapTop(RadarTopProbe), "小地图上边界贴齐雷达屏");

        // 动画结束后小地图和雷达方框一样大：整张地图正好铺满屏幕
        t.EqualFloat(SidebarRadarLayout.ScreenWidth,
            SidebarRadarLayout.CellWidth(MapSizeProbe) * MapSizeProbe, "64 列正好铺满雷达屏宽度");
        t.EqualFloat(SidebarRadarLayout.ScreenHeight,
            SidebarRadarLayout.CellHeight(MapSizeProbe) * MapSizeProbe, "64 行正好铺满雷达屏高度");

        // 地图越小格子越大：16 格时每格是 64 格的四倍
        t.EqualFloat(SidebarRadarLayout.CellWidth(MapSizeProbe) * 4f,
            SidebarRadarLayout.CellWidth(MapSizeProbe / 4), "16 格地图的每格宽度是 64 格的 4 倍");
    }

    private static void TilePicking(TestRunner t)
    {
        var left = SidebarRadarLayout.MapLeft(SidebarLeftProbe);
        var top = SidebarRadarLayout.MapTop(RadarTopProbe);
        var width = SidebarRadarLayout.ScreenWidth;
        var height = SidebarRadarLayout.ScreenHeight;

        int tx = -1;
        int ty = -1;

        t.Check(SidebarRadarLayout.TryTile(left + 1f, top + 1f, SidebarLeftProbe, RadarTopProbe, MapSizeProbe,
            out tx, out ty), "小地图左上角内一点可以命中");
        t.Equal(0, tx, "左上角落在第 0 列");
        t.Equal(0, ty, "左上角落在第 0 行");

        t.Check(SidebarRadarLayout.TryTile(left + width - 0.1f, top + height - 0.1f,
            SidebarLeftProbe, RadarTopProbe, MapSizeProbe, out tx, out ty), "小地图右下角内一点可以命中");
        t.Equal(MapSizeProbe - 1, tx, "右下角落在第 63 列");
        t.Equal(MapSizeProbe - 1, ty, "右下角落在第 63 行");

        t.Check(!SidebarRadarLayout.TryTile(left - 1f, top + 1f, SidebarLeftProbe, RadarTopProbe, MapSizeProbe,
            out _, out _), "左边界之外不命中");
        t.Check(!SidebarRadarLayout.TryTile(left + 1f, top - 1f, SidebarLeftProbe, RadarTopProbe, MapSizeProbe,
            out _, out _), "上边界之外不命中");
        t.Check(!SidebarRadarLayout.TryTile(left + width, top, SidebarLeftProbe, RadarTopProbe, MapSizeProbe,
            out _, out _), "正好压右边界算屏幕外");
        t.Check(!SidebarRadarLayout.TryTile(left, top + height, SidebarLeftProbe, RadarTopProbe, MapSizeProbe,
            out _, out _), "正好压下边界算屏幕外");

        // 地图格号永远不越界：右下角落点即使算出 16 也夹回 15
        t.Check(SidebarRadarLayout.TryTile(left + width - 0.01f, top + height - 0.01f,
            SidebarLeftProbe, RadarTopProbe, 16, out tx, out ty), "16 格地图右下角可以命中");
        t.Check(tx is >= 0 and <= 15, $"16 格地图的列号不越界（实际 {tx}）");
        t.Check(ty is >= 0 and <= 15, $"16 格地图的行号不越界（实际 {ty}）");
        t.Check(tx is >= 0 and <= MapSizeProbe - 1 && ty is >= 0 and <= MapSizeProbe - 1,
            $"64 格地图的格号不越界（实际 {tx},{ty}）");
    }
}
