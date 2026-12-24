using System;
using Nex.App;

namespace Nex.Tests;

/// <summary>
/// 镜头边界与小地图拖动：地图包围盒尺寸、超界夹取、地图小于视口时居中，
/// 以及小地图连续坐标换算（拖动靠它做亚格级跟随）。
/// </summary>
internal static class CameraLimitsTests
{
    private const int MapSizeProbe = 64;
    private const float TileWidthProbe = 60f;
    private const float TileHeightProbe = 30f;

    // 1920 宽窗口、168 宽侧边栏：战术视口原点与宽度
    private const float ViewOriginXProbe = 876f;
    private const float ViewOriginYProbe = 140f;
    private const float TacticalWidthProbe = 1752f;
    private const float ViewHeightProbe = 1080f;

    private const float SidebarLeftProbe = 1752f;
    private const float RadarTopProbe = 32f;

    public static void Run(TestRunner t)
    {
        MapExtent(t);
        ClampLargerMap(t);
        ClampSmallerMap(t);
        Invariants(t);
        MinimapContinuousPoint(t);
        NorthUpRadar(t);
    }

    private static void NorthUpRadar(TestRunner t)
    {
        foreach (var (width,height,start) in new[] { (1536,1536,1535), (500,500,499), (70,140,71) })
        {
            var radar=new RadarProjection(width,height,start,true);
            t.Check(radar.Width<=SidebarRadarLayout.ScreenWidth && radar.Height<=SidebarRadarLayout.ScreenHeight,
                "雷达正视图在屏幕内");
            if (width==height) t.Equal(radar.Width,2*radar.Height,"全球与综合试验场保留二比一比例");
            float a=(start+height)*.5f,b=a;
            var c=radar.Point(a,b);
            var east=radar.Point(a+1,b-1);
            var south=radar.Point(a+1,b+1);
            t.Check(east.X>c.X && east.Y==c.Y,"向东只向右移动");
            t.Check(south.Y>c.Y && south.X==c.X,"向南只向下移动");
            foreach (var (x,y) in new[] { (a,b), (a+8.75f,b-5.5f), (a-17.5f,b+4.25f) })
            {
                var p=radar.Point(x,y);
                t.Check(radar.TryWorld(p.X+radar.Left,p.Y+radar.Top,out float tx,out float ty) &&
                    Math.Abs(tx-x)<.001f && Math.Abs(ty-y)<.001f,"雷达标记和点击可逆");
            }
            t.Check(!radar.TryWorld(radar.Left,radar.Top-1,out _,out _) &&
                !radar.TryWorld(radar.Left+radar.Width,radar.Top,out _,out _),"边框和标尺不会触发跳转");
        }
    }

    private static void MapExtent(TestRunner t)
    {
        t.EqualFloat(3840f, CameraLimits.MapWidth(MapSizeProbe, TileWidthProbe), "64 格 × 60 像素，地图宽 3840");
        t.EqualFloat(1920f, CameraLimits.MapHeight(MapSizeProbe, TileHeightProbe), "64 格 × 30 像素，地图高 1920");

        // 地图最左列 (0,63) 的菱形左顶点：视口原点再往左半个地图宽
        t.EqualFloat(-1044f, CameraLimits.MapLeft(ViewOriginXProbe, MapSizeProbe, TileWidthProbe),
            "地图包围盒左边界是视口原点减去半张地图宽");
        t.EqualFloat(ViewOriginYProbe, CameraLimits.MapTop(ViewOriginYProbe), "地图上边界就是视口原点的 y");

        // 缩放到 0.5 时地图宽高减半
        t.EqualFloat(1920f, CameraLimits.MapWidth(MapSizeProbe, TileWidthProbe / 2f), "半倍缩放时地图宽减半");
        t.EqualFloat(960f, CameraLimits.MapHeight(MapSizeProbe, TileHeightProbe / 2f), "半倍缩放时地图高减半");
    }

    private static void ClampLargerMap(TestRunner t)
    {
        var left = CameraLimits.MapLeft(ViewOriginXProbe, MapSizeProbe, TileWidthProbe);
        var width = CameraLimits.MapWidth(MapSizeProbe, TileWidthProbe);

        // 地图 3840、视口 1752：镜头范围 [-1044, 1044]
        t.EqualFloat(-1044f, CameraLimits.ClampAxis(-5000f, left, width, TacticalWidthProbe),
            "镜头远在左边时夹到地图左边界");
        t.EqualFloat(1044f, CameraLimits.ClampAxis(5000f, left, width, TacticalWidthProbe),
            "镜头远在右边时夹到地图右边界");
        t.EqualFloat(-500f, CameraLimits.ClampAxis(-500f, left, width, TacticalWidthProbe),
            "范围内镜头保持原值");
        t.EqualFloat(-1044f, CameraLimits.ClampAxis(-1044f, left, width, TacticalWidthProbe),
            "正好压左边界时不移动");
        t.EqualFloat(1044f, CameraLimits.ClampAxis(1044f, left, width, TacticalWidthProbe),
            "正好压右边界时不移动");

        // 纵向：地图 1920、视口 1080，范围 [140, 980]
        t.EqualFloat(140f, CameraLimits.ClampAxis(0f, ViewOriginYProbe, 1920f, ViewHeightProbe),
            "镜头在上边界之外时夹到地图顶部");
        t.EqualFloat(980f, CameraLimits.ClampAxis(2000f, ViewOriginYProbe, 1920f, ViewHeightProbe),
            "镜头在下边界之外时夹到地图底部");
        t.EqualFloat(560f, CameraLimits.ClampAxis(560f, ViewOriginYProbe, 1920f, ViewHeightProbe),
            "初始纵向镜头在范围之内，不被挪动");

        // 缩放到 0.5：地图宽 1920 仍大于战术视口 1752，范围缩成 [-84, 84]
        var halfLeft = CameraLimits.MapLeft(ViewOriginXProbe, MapSizeProbe, TileWidthProbe / 2f);
        var halfWidth = CameraLimits.MapWidth(MapSizeProbe, TileWidthProbe / 2f);
        t.EqualFloat(-84f, CameraLimits.ClampAxis(-183f, halfLeft, halfWidth, TacticalWidthProbe),
            "半倍缩放的初始镜头只回夹一小段");
        t.EqualFloat(84f, CameraLimits.ClampAxis(999f, halfLeft, halfWidth, TacticalWidthProbe),
            "半倍缩放时右边界是 84");
    }

    private static void ClampSmallerMap(TestRunner t)
    {
        // 地图 960 高小于视口 1080：固定居中，两侧各留 60 像素
        var centered = ViewOriginYProbe + (960f - ViewHeightProbe) / 2f;
        t.EqualFloat(80f, centered, "960 高的地图在 1080 视口里居中的镜头值");
        t.EqualFloat(80f, CameraLimits.ClampAxis(-1000f, ViewOriginYProbe, 960f, ViewHeightProbe),
            "地图小于视口时，镜头在上方也被拉回居中");
        t.EqualFloat(80f, CameraLimits.ClampAxis(3000f, ViewOriginYProbe, 960f, ViewHeightProbe),
            "地图小于视口时，镜头在下方也被拉回居中");

        // 恰好等高：地图比视口不大于，按居中公式算出来仍是原点
        t.EqualFloat(500f, CameraLimits.ClampAxis(0f, 500f, 800f, 800f),
            "地图与视口等长时镜头固定在原点");
    }

    private static void Invariants(TestRunner t)
    {
        // 地图大于视口时，夹取后的视口必须完整落在地图内
        var width = CameraLimits.MapWidth(MapSizeProbe, TileWidthProbe);
        var left = CameraLimits.MapLeft(ViewOriginXProbe, MapSizeProbe, TileWidthProbe);

        for (var camera = -5000f; camera <= 5000f; camera += 250f)
        {
            var clamped = CameraLimits.ClampAxis(camera, left, width, TacticalWidthProbe);
            t.Check(clamped >= left, $"视口左边不越过地图左边（镜头 {camera}）");
            t.Check(clamped + TacticalWidthProbe <= left + width, $"视口右边不越过地图右边（镜头 {camera}）");
            t.Check(MathF.Abs(CameraLimits.ClampAxis(clamped, left, width, TacticalWidthProbe) - clamped) < 1e-4f,
                $"重复夹取不再移动镜头（镜头 {camera}）");
        }

        // 高缩放时地图更大，范围仍成立
        var zoomedWidth = CameraLimits.MapWidth(MapSizeProbe, TileWidthProbe * 2f);
        var zoomedLeft = CameraLimits.MapLeft(ViewOriginXProbe, MapSizeProbe, TileWidthProbe * 2f);
        foreach (var camera in new[] { -100000f, -1f, 1f, 100000f })
        {
            var clamped = CameraLimits.ClampAxis(camera, zoomedLeft, zoomedWidth, TacticalWidthProbe);
            t.Check(clamped >= zoomedLeft && clamped + TacticalWidthProbe <= zoomedLeft + zoomedWidth,
                $"两倍缩放时视口仍被夹在地图内（镜头 {camera}）");
        }
    }

    private static void MinimapContinuousPoint(TestRunner t)
    {
        var left = SidebarRadarLayout.MapLeft(SidebarLeftProbe);
        var top = SidebarRadarLayout.MapTop(RadarTopProbe);

        float tx = -1f;
        float ty = -1f;

        // 第 10 列、第 20 行的格心：连续坐标应为 10.5 / 20.5
        t.Check(SidebarRadarLayout.TryPoint(
            left + (10f + 0.5f) * SidebarRadarLayout.CellWidth(MapSizeProbe),
            top + (20f + 0.5f) * SidebarRadarLayout.CellHeight(MapSizeProbe),
            SidebarLeftProbe, RadarTopProbe, MapSizeProbe, out tx, out ty),
            "小地图格心可以换算");
        t.EqualFloat(10.5f, tx, "格心的横向连续坐标是 10.5");
        t.EqualFloat(20.5f, ty, "格心的纵向连续坐标是 20.5");

        // 亚格位置保留小数：拖动时镜头才能按像素跟随
        t.Check(SidebarRadarLayout.TryPoint(
            left + 10.25f * SidebarRadarLayout.CellWidth(MapSizeProbe), top,
            SidebarLeftProbe, RadarTopProbe, MapSizeProbe, out tx, out ty),
            "格内任意位置可以换算");
        t.EqualFloat(10.25f, tx, "连续坐标保留 0.25 格的小数");
        t.EqualFloat(0f, ty, "贴着上边界时连续坐标为 0");

        // 屏幕外不命中
        t.Check(!SidebarRadarLayout.TryPoint(left - 1f, top + 1f, SidebarLeftProbe, RadarTopProbe,
            MapSizeProbe, out _, out _), "小地图左侧之外不命中");
        t.Check(!SidebarRadarLayout.TryPoint(left + SidebarRadarLayout.ScreenWidth, top,
            SidebarLeftProbe, RadarTopProbe, MapSizeProbe, out _, out _), "正好压右边界算屏幕外");

        // 右下角内一点：连续坐标夹在 63 以内，不会越界
        t.Check(SidebarRadarLayout.TryPoint(
            left + SidebarRadarLayout.ScreenWidth - 0.01f, top + SidebarRadarLayout.ScreenHeight - 0.01f,
            SidebarLeftProbe, RadarTopProbe, MapSizeProbe, out tx, out ty),
            "右下角内一点可以换算");
        t.Check(tx <= MapSizeProbe - 1f && ty <= MapSizeProbe - 1f,
            $"连续坐标不越界（实际 {tx},{ty}）");

        // 连续坐标取整后与整格接口一致
        int tix = -1;
        int tiy = -1;
        t.Check(SidebarRadarLayout.TryTile(left + 37.5f * SidebarRadarLayout.CellWidth(MapSizeProbe),
            top + 12.5f * SidebarRadarLayout.CellHeight(MapSizeProbe),
            SidebarLeftProbe, RadarTopProbe, MapSizeProbe, out tix, out tiy), "整格换算命中");
        t.Equal(37, tix, "第 37.5 列取整为 37");
        t.Equal(12, tiy, "第 12.5 行取整为 12");
    }
}
