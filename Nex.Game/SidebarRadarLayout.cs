using System;

namespace Nex.App;

/// <summary>
/// 雷达屏与小地图的几何：屏幕矩形、开机动画的一次性播放、格坐标换算。
/// 数值是逐像素扫描原版 radar.shp 量出来的，绘制与点击共用这一份。
/// </summary>
public static class SidebarRadarLayout
{
    // 雷达屏里真正能显示内容的那块矩形（相对侧边栏左上角，单位像素）。
    // 外圈是金属边框与装饰，只有中间这块是屏幕
    public const float ScreenLeft = 12f;
    public const float ScreenTop = 4f;
    public const float ScreenWidth = 142f;
    public const float ScreenHeight = 99f;

    /// <summary>雷达开机动画的播放速度（帧/秒）。</summary>
    public const float FrameRate = 12f;

    /// <summary>动画总时长；没有帧时视为没有动画。</summary>
    public static float AnimationSeconds(int frameCount) => frameCount > 0 ? frameCount / FrameRate : 0f;

    /// <summary>动画播完之后是否轮到小地图接管屏幕。</summary>
    public static bool IsMapVisible(float elapsed, int frameCount) =>
        elapsed >= AnimationSeconds(frameCount);

    /// <summary>
    /// 当前该画动画的第几帧。夹到最后一帧，保证只播一遍、不会循环回去。
    /// </summary>
    public static int FrameIndex(float elapsed, int frameCount)
    {
        if (frameCount <= 0)
            return 0;

        var frame = (int)(elapsed * FrameRate);
        return frame < 0 ? 0 : Math.Min(frame, frameCount - 1);
    }

    /// <summary>小地图每格的横向像素宽：地图横向满幅铺满屏幕，因此比纵向略宽。</summary>
    public static float CellWidth(int mapSize) => ScreenWidth / mapSize;

    /// <summary>小地图每格的纵向像素高。</summary>
    public static float CellHeight(int mapSize) => ScreenHeight / mapSize;

    /// <summary>小地图左上角 X。</summary>
    public static float MapLeft(float sidebarLeft) => sidebarLeft + ScreenLeft;

    /// <summary>小地图左上角 Y。</summary>
    public static float MapTop(float radarTop) => radarTop + ScreenTop;

    /// <summary>
    /// 把点击点换算成地图格。点在屏幕之外返回 false；
    /// 落在屏幕之内则换算，并把格号夹进地图范围，避免越界。
    /// </summary>
    public static bool TryTile(float x, float y, float sidebarLeft, float radarTop, int mapSize,
        out int tileX, out int tileY)
    {
        tileX = 0;
        tileY = 0;

        if (!TryPoint(x, y, sidebarLeft, radarTop, mapSize, out var fx, out var fy))
            return false;

        tileX = (int)fx;
        tileY = (int)fy;
        return true;
    }

    /// <summary>
    /// 把点击点换算成连续的地图坐标（不取整）。小地图拖动靠它做亚格级跟随：
    /// 每格在小地图上只有几个像素，取整会让镜头一格一格地跳。
    /// </summary>
    public static bool TryPoint(float x, float y, float sidebarLeft, float radarTop, int mapSize,
        out float tileX, out float tileY)
    {
        tileX = 0f;
        tileY = 0f;

        var left = MapLeft(sidebarLeft);
        var top = MapTop(radarTop);
        if (x < left || x >= left + ScreenWidth || y < top || y >= top + ScreenHeight)
            return false;

        tileX = Math.Clamp((x - left) / CellWidth(mapSize), 0f, mapSize - 1f);
        tileY = Math.Clamp((y - top) / CellHeight(mapSize), 0f, mapSize - 1f);
        return true;
    }
}
