using System;

namespace Nex.App;

/// <summary>
/// 战术视口的镜头边界。等距地图在世界屏幕坐标里是一块矩形包围盒：
/// 左上角 (viewOriginX - 地图格宽×格数/2, viewOriginY)，尺寸是格宽×格数 与 格高×格数。
/// 镜头偏移必须让可见范围落在这块矩形里；地图比视口小时改为居中，两侧留出等宽的空白。
/// </summary>
public static class CameraLimits
{
    /// <summary>地图包围盒左边界（世界屏幕坐标，尚未减去镜头偏移）。</summary>
    public static float MapLeft(float viewOriginX, int mapSize, float tileWidth)
        => viewOriginX - MapWidth(mapSize, tileWidth) / 2f;

    /// <summary>地图包围盒上边界：第 (0,0) 格菱形的上顶点。</summary>
    public static float MapTop(float viewOriginY) => viewOriginY;

    /// <summary>地图包围盒宽度：横向满幅铺开，正好是 格宽×格数。</summary>
    public static float MapWidth(int mapSize, float tileWidth) => mapSize * tileWidth;

    /// <summary>地图包围盒高度：纵向满幅铺开，正好是 格高×格数。</summary>
    public static float MapHeight(int mapSize, float tileHeight) => mapSize * tileHeight;

    /// <summary>
    /// 夹取单个轴上的镜头偏移。地图比视口大时保证视口始终盖在地图内，
    /// 地图比视口小时把地图居中；两种情况下返回值都不会让镜头抖动。
    /// </summary>
    public static float ClampAxis(float camera, float mapOrigin, float mapLength, float viewLength)
    {
        if (mapLength <= viewLength)
            return mapOrigin + (mapLength - viewLength) / 2f;

        var max = mapOrigin + mapLength - viewLength;
        if (camera < mapOrigin)
            return mapOrigin;

        return camera > max ? max : camera;
    }
}
