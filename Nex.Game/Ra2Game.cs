using System;
using System.Numerics;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Formats;
using Nex.Engine.Rendering;

namespace Nex.App;

/// <summary>
/// 游戏内容层：等距地形、单位与建筑渲染、矿石采集、建造与交互。
/// 渲染基于自研引擎的 OpenGL 精灵渲染器，素材直接来自原版 ra2.mix。
/// </summary>
public sealed partial class Ra2Game : GameHost
{
    private const int TileWidth = 60;
    private const int TileHeight = 30;

    /// <summary>内置沙盘的默认边长；读取原版地图后改用地图的 (宽 + 高 - 1)。</summary>
    private const int DefaultMapSize = 64;

    /// <summary>当前对局的世界格网边长：沙盘是 64，原版地图按尺寸动态计算。</summary>
    private int _mapSize = DefaultMapSize;

    /// <summary>单张地形纹理的最大边长；原版大地图会按比例缩小烘焙，避免超出显卡纹理上限。</summary>
    private const int MaxTerrainTextureSize = 8192;

    /// <summary>地形纹理的烘焙比例：1 表示逐像素，小于 1 表示大地图缩小采样。</summary>
    private float _terrainScale = 1f;
#if NEX_BETA
    private int _baseOffsetX, _baseOffsetY;
#endif

    /// <summary>中立建筑烘进地形时，画布底部预留的地面余量。</summary>
    private const int SceneryGroundInset = 8;
    // 1 表示一格地形 60×30 屏幕像素，与原版 RA2 的像素密度一致；
    // 滚轮在这个区间内缩放主视图
    private const float MinZoom = 0.5f;
    private const float MaxZoom = 2f;
    private const float ZoomStep = 1.2f;

    /// <summary>
    /// 建造动画每帧停留的秒数。原版 Buildup 播放得很快，若按建造总时长摊平
    /// （精炼厂 18 秒播 25 帧）会慢得发闷；这里固定成 20 帧/秒左右，
    /// 动画先播完，剩下的时间楼体停在末帧等建造完成。
    /// </summary>
    private const float BuildupFrameSeconds = 0.05f;

    /// <summary>动画播完、建造时间还没走完时压暗的强度，看起来像工地停电停工。</summary>
    private const float BuildupStalledDarkAlpha = 0.45f;

    private float _zoom = 1f;

    /// <summary>当前地图缩放系数，绘制与拾取都按它换算屏幕坐标。</summary>
    private float Zoom => _zoom;

    /// <summary>
    /// 体素载具的整体缩放系数。体素比例本来按一格地形宽度折算，
    /// 这里再压到原尺寸的六成左右：灰熊坦克的车宽能收进战争工厂的出门口，
    /// 进出厂房时车体不会再压到两侧墙体，和同格的步兵、建筑也更协调。
    /// </summary>
    private const float VoxelScale = 0.6f;

    /// <summary>
    /// 载物体素比例的标准值：RA2 的 VXL 尾表几乎都标 1/12，此时一格地形约 43 个体素。
    /// 资料片或 MOD 的模型若换成别的比例，就按比例自动放大或缩小，
    /// 不再一律按 43 体素硬算，体型才和模型自己的坐标系一致。
    /// </summary>
    private const float ReferenceLimbScale = 1f / 12f;

    /// <summary>
    /// 车体影子的屏幕偏移。原版场景的光源在右上方，地面上的影子一律落向左下：
    /// 树影、建筑阴影都朝左下铺，载具影子也照这个方向错开，横向让出 1 像素。
    /// 纵向只留 1 像素：顶视投影本身已经把整台车压到地面，阴影再往下让就会和车底脱开、看着像悬空。
    /// </summary>
    private const int ShadowOffsetX = -1;
    private const int ShadowOffsetY = 1;
#if NEX_BETA
    // Only directional object shadows on the Proving Ground. Do not dim the moving mountain
    // projection, weather clouds, contact colors or the object sprites themselves.
    private float ObjectShadow => HasRanges ? LabRanges.FixedShadowOpacity : 1f;

    // 只改变投影浓度。原有接触色、落点、预裁遮罩和选取轮廓保持不变。
    private float ObjectShadowAt(float x, float y) => ObjectShadow * _weatherOverlay.CloudTransmission(x, y);

    // 大建筑可跨越云边。四角分别采样，在同一次绘制中插值，主体与地基仍共用原图坐标。
    private void DrawStructureCast(Texture shadow, float x, float y, float w, float h, float alpha,
        int sx = 0, int sy = 0, int sw = 0, int sh = 0)
    {
        if (sw == 0) sw = shadow.Width;
        if (sh == 0) sh = shadow.Height;
        Renderer.DrawRegionShaded(shadow, sx, sy, sw, sh, x, y, w, h,
            alpha * ObjectShadowAt(x, y), alpha * ObjectShadowAt(x+w, y),
            alpha * ObjectShadowAt(x+w, y+h), alpha * ObjectShadowAt(x, y+h));
    }
#else
    private const float ObjectShadow = 1f;
    private static float ObjectShadowAt(float x, float y) => ObjectShadow;
#endif

    /// <summary>
    /// 残骸等仍用侧视剪影时的纵向压扁系数。等距投影里模型每升高 1 体素，屏幕纵坐标就上移半像素；
    /// 从正上方投到地面时要抹掉这部分高度贡献，纵向尺寸因此压掉一半，
    /// 影子才是一块贴地的平面轮廓，而不是把整辆车的立体剪影原样挪下来。
    /// 正常车体走的是顶视投影，那套影子本身已经压平，不再乘这个系数。
    /// </summary>
    private const float ShadowSquash = 0.5f;

    /// <summary>影子整体放大到 110%，比本体略大一圈，投影更有分量。</summary>
    private const float ShadowScale = 1.1f;

    /// <summary>
    /// 双管齐射时第二根炮管的后坐延迟（秒）。两根炮管不吃同一次后坐，
    /// 先开火的那根先退、另一根稍后跟上，先后顺序在每次攻击开始时随机。
    /// </summary>
    private const float SalvoRecoilDelay = 0.07f;

    /// <summary>单位调色板中属于阵营颜色的索引区间（RA2 约定为 16~31）。</summary>
    private const int PlayerColorStart = 16;

    /// <summary>
    /// 生成一条阵营色色带。原版 unittem.pal 的 16~31 是一条由亮到暗的红色渐变，
    /// SHP 的明暗完全靠在这条色带上取档位来画，所以替换阵营色时必须保持同样的亮暗顺序：
    /// 索引 16 是最亮的高光、索引 31 是最暗的阴影。
    /// 顺序一旦颠倒，高光会变暗、阴影会变亮，步兵身上就会出现明暗颠倒的杂斑。
    /// </summary>
    private static (byte R, byte G, byte B)[] HouseRamp(byte r, byte g, byte b)
    {
        // 与原版色带一致的 16 档亮度系数：255 递减到 32
        var factors = new[]
        {
            1.00f, 0.937f, 0.875f, 0.827f, 0.765f, 0.698f, 0.651f, 0.588f,
            0.525f, 0.475f, 0.412f, 0.349f, 0.302f, 0.235f, 0.173f, 0.125f,
        };

        var colors = new (byte R, byte G, byte B)[factors.Length];
        for (var i = 0; i < colors.Length; i++)
            colors[i] = ((byte)(r * factors[i]), (byte)(g * factors[i]), (byte)(b * factors[i]));

        return colors;
    }

    /// <summary>按一份现成的基色展开 16 档色带。</summary>
    private static (byte R, byte G, byte B)[] HouseRamp((byte R, byte G, byte B) baseColor)
        => HouseRamp(baseColor.R, baseColor.G, baseColor.B);

    // 原版 rules.ini 的 [Colors] 用 HSV 表示阵营色（色相 0~255 制）：
    // DarkBlue=153,214,212 换算成 RGB 约 (34,105,212)，DarkRed=0,230,255 约 (255,25,25)。
    // 用这两个基色展开成 16 档色带，建筑与单位的阵营色就与原版一致
    private static readonly (byte R, byte G, byte B)[] PlayerColors = HouseRamp(34, 105, 212);

    private static readonly (byte R, byte G, byte B)[] EnemyColors = HouseRamp(255, 25, 25);

    /// <summary>
    /// 建筑上的阵营色比单位沉稳一档。原版建筑 SHP 的阵营色像素大多取自色带的暗档，
    /// 单位则常用最亮的几档；建筑若直接套单位的基色，整栋楼会偏亮、偏艳、塑料感很重。
    /// 这里先把基色压暗、往灰里收一点，再按同样的 16 档形状展开，建筑就恢复原版那种低饱和的观感。
    /// </summary>
    private static readonly (byte R, byte G, byte B)[] PlayerBuildingColors = HouseRamp(MuteColor(34, 105, 212));

    private static readonly (byte R, byte G, byte B)[] EnemyBuildingColors = HouseRamp(MuteColor(255, 25, 25));

    /// <summary>保留色相，压低明度与饱和度，得到建筑用的沉稳基色。</summary>
    private static (byte R, byte G, byte B) MuteColor(byte r, byte g, byte b)
    {
        const float Darken = 0.72f;
        const float Desaturate = 0.80f;

        var luminance = 0.299f * r + 0.587f * g + 0.114f * b;
        return (
            (byte)((luminance + (r - luminance) * Desaturate) * Darken),
            (byte)((luminance + (g - luminance) * Desaturate) * Darken),
            (byte)((luminance + (b - luminance) * Desaturate) * Darken));
    }

    /// <summary>3x5 点阵数字，每行 3 位、共 5 行，用于资金与造价的像素字体。</summary>
    private static readonly string[] DigitGlyphs =
    {
        "111101101101111",
        "010010010010010",
        "111001111100111",
        "111001111001111",
        "101101111001001",
        "111100111001111",
        "111100111101111",
        "111001001001001",
        "111101111101111",
        "111101111001111",
    };

    /// <summary>
    /// 16×16 点阵汉字，只收录侧边栏悬停提示要用的几个字（宋体 14px 取阈值）。
    /// 引擎没有字体系统，界面汉字都烘焙在 cameo 里，运行时提示文字只能自带点阵。
    /// </summary>
    private static readonly Dictionary<char, string[]> UiGlyphs = new()
    {
        ['已'] = new[]
        {
            "................",
            "..###########...",
            "............#...",
            "............#...",
            "..#.........#...",
            "..#.........#...",
            "..###########...",
            "..#.............",
            "..#.............",
            "..#.............",
            "..#.............",
            "..#..........#..",
            "..#..........#..",
            "...###########..",
            "................",
            "................",
        },
        ['到'] = new[]
        {
            "............#...",
            ".#######....#...",
            "....#.......#...",
            "...#..#..#..#...",
            "..#....#.#..#...",
            ".#######.#..#...",
            "....#..#.#..#...",
            "....#....#..#...",
            ".#######.#..#...",
            "....#....#..#...",
            "....#.......#...",
            "....####....#...",
            ".####.......#...",
            "..........###...",
            "................",
            "................",
        },
        ['达'] = new[]
        {
            ".........#......",
            "..#......#......",
            "...#.....#......",
            "...#.#########..",
            ".........#......",
            ".........#......",
            ".###....#.#.....",
            "...#....#..#....",
            "...#...#....#...",
            "...#..#......#..",
            "...#.#.......#..",
            "...#............",
            "..#.#...........",
            ".#...#########..",
            "................",
            "................",
        },
        ['最'] = new[]
        {
            "...#########....",
            "...#.......#....",
            "...#########....",
            "...#.......#....",
            "...#########....",
            "................",
            ".#############..",
            "..#...#.........",
            "..#####.#####...",
            "..#...#.#...#...",
            "..#####..#.#....",
            "..#..###..#.....",
            ".####.#..#.#....",
            "......#.#...##..",
            "................",
            "................",
        },
        ['大'] = new[]
        {
            ".......#........",
            ".......#........",
            ".......#........",
            ".......#........",
            ".#############..",
            ".......#........",
            "......#.#.......",
            "......#.#.......",
            "......#.#.......",
            ".....#...#......",
            ".....#...#......",
            "....#.....#.....",
            "...#.......#....",
            ".##.........##..",
            "................",
            "................",
        },
        ['建'] = new[]
        {
            ".........#......",
            ".........#......",
            ".####.#######...",
            "....#....#..#...",
            "...#.#########..",
            "...#.....#..#...",
            "..#...#######...",
            "..###....#......",
            "....#.#######...",
            "..#.#....#......",
            "...#.#########..",
            "...#.....#......",
            "..#.#....#......",
            ".#...#########..",
            "................",
            "................",
        },
        ['造'] = new[]
        {
            ".........#......",
            "..#...#..#......",
            "...#..#######...",
            "...#.#...#......",
            ".........#......",
            ".....#########..",
            ".###............",
            "...#............",
            "...#..#######...",
            "...#..#.....#...",
            "...#..#.....#...",
            "...#..#######...",
            "..#.#...........",
            ".#...#########..",
            "................",
            "................",
        },
        ['上'] = new[]
        {
            ".......#........",
            ".......#........",
            ".......#........",
            ".......#........",
            ".......#........",
            ".......######...",
            ".......#........",
            ".......#........",
            ".......#........",
            ".......#........",
            ".......#........",
            ".......#........",
            ".......#........",
            ".#############..",
            "................",
            "................",
        },
        ['限'] = new[]
        {
            "................",
            "..####.######...",
            "..#..#.#....#...",
            "..#..#.#....#...",
            "..#.#..######...",
            "..#.#..#....#...",
            "..#..#.#....#...",
            "..#..#.######...",
            "..#..#.#..#..#..",
            "..#..#.#..#.#...",
            "..###..#...#....",
            "..#....#.#.#....",
            "..#....##...#...",
            "..#....#.....#..",
            "................",
            "................",
        },
        ['暂'] = new[]
        {
            "................",
            ".....#.....##...",
            "...#####.##.....",
            "....#.#..#......",
            "....####.#####..",
            "......#..#..#...",
            "...#####.#..#...",
            "......#.#...#...",
            ".....#######....",
            ".....#.....#....",
            ".....#######....",
            ".....#.....#....",
            ".....#######....",
            "................",
            "................",
            "................",
        },
        ['无'] = new[]
        {
            "................",
            "................",
            "....#########...",
            "........#.......",
            "........#.......",
            "........#.......",
            "...###########..",
            ".......#.#......",
            ".......#.#......",
            "......#..#......",
            ".....#...#...#..",
            "....#....#...#..",
            "...#......####..",
            "................",
            "................",
            "................",
        },
        ['可'] = new[]
        {
            "................",
            "................",
            "...###########..",
            "............#...",
            "............#...",
            "....######..#...",
            "....#....#..#...",
            "....#....#..#...",
            "....#....#..#...",
            "....######..#...",
            "....#.......#...",
            "............#...",
            "..........###...",
            "................",
            "................",
            "................",
        },
        ['用'] = new[]
        {
            "................",
            "................",
            "....#########...",
            "....#...#...#...",
            "....#...#...#...",
            "....#########...",
            "....#...#...#...",
            "....#...#...#...",
            "....#########...",
            "....#...#...#...",
            "....#...#...#...",
            "....#...#...#...",
            "...#......###...",
            "................",
            "................",
            "................",
        },
        ['停'] = new[]
        {
            "................",
            "......#...#.....",
            "......########..",
            ".....#..........",
            ".....#..#####...",
            "....##..#...#...",
            "...#.#..#####...",
            ".....#..........",
            ".....#.#######..",
            ".....#.#.....#..",
            ".....#..#####...",
            ".....#....#.....",
            ".....#...##.....",
            "................",
            "................",
            "................",
        },
        ['机'] = new[]
        {
            "................",
            ".....#..........",
            ".....#..####....",
            ".....#..#..#....",
            "...####.#..#....",
            ".....#..#..#....",
            "....###.#..#....",
            "....##.##..#....",
            "...#.#..#..#....",
            ".....#..#..#....",
            ".....#..#..#.#..",
            ".....#.#...#.#..",
            ".....##.....##..",
            "................",
            "................",
            "................",
        },
        ['位'] = new[]
        {
            "................",
            ".....#...#......",
            ".....#....#.....",
            "....#...........",
            "....#.########..",
            "...##...........",
            "....#..#....#...",
            "....#..#....#...",
            "....#...#...#...",
            "....#...#..#....",
            "....#...#..#....",
            "....#.....#.....",
            "....#.########..",
            "................",
            "................",
            "................",
        },
    };

    private const int PlayerOwner = Scenario.PlayerOwner;
    private const int EnemyOwner = Scenario.EnemyOwner;

    // 右侧侧栏以 168 像素为基准，盟军增强布局的显示与命中使用同一倍率。
#if NEX_BETA
    private bool AlliedEnhanced => _playerFaction==Faction.Allied && CommandSettings.Enhanced;
    private float SidebarScale => FlightUI ? AvRailScale : AlliedEnhanced?CommandSettings.Scale(Width,Height):1f;
    private float SidebarWidth => 168f * SidebarScale;
#else
    private const float SidebarScale = 1f;
    private const float SidebarWidth = 168f * SidebarScale;
#endif

    /// <summary>侧边栏左边界，也是战术视口的右边界。</summary>
#if !NEX_BETA
    private const bool _observing = false;
#endif
#if NEX_BETA
    private float SidebarLeft => _observing || FlightUI && _avHidden ? Width : Width - SidebarWidth;
#else
    private float SidebarLeft => _observing ? Width : Width - SidebarWidth;
#endif

#if NEX_BETA
    private float SidebarHudHeight => 16f*SidebarScale;
    private float SidebarRadarHeight => 110f*SidebarScale;
    private float SidebarRadarTop => 48*SidebarScale;
    private float ToolbarTop => SidebarRadarTop + SidebarRadarHeight;
    private float SidebarCameoTop => ToolbarTop + (69+(SplitBranches && Tab==3 ? 27 : 0))*SidebarScale;
    private float SidebarFooterTop => Height - 26*SidebarScale;
    private int SidebarCameoRows => Math.Max(0, (int)((SidebarFooterTop - SidebarCameoTop) / CameoCellHeight));
    private float SidebarUiBottom => Height;

#else
    // 原版侧边栏自上而下的分块高度：黑色经济显示带 20、顶部按钮条 32、雷达 110、标签条 16。
    // 顶部按钮条上叠着维修扳手与出售金币两枚蓝色胶囊按钮，点击后进入光标模式
    private const float SidebarHudHeight = 20f * SidebarScale;
    private const float SidebarRadarHeight = 110f * SidebarScale;
    private const float SidebarBottomHeight = 26f * SidebarScale;
    private float SidebarRadarTop => SidebarHudHeight;
    private float ToolbarTop => SidebarRadarTop + SidebarRadarHeight;
    private float SidebarCameoTop => ToolbarTop + (69+(SplitBranches && Tab==3 ? 27 : 0))*SidebarScale;

#endif
    // 建造槽按原版 50 像素一行排布：side2.shp 的每行槽位贴图正好 168×50
    private float CameoCellHeight => 50f * SidebarScale;

    /// <summary>
    /// 原版售卖光标在 mouse.shp 里的帧号：美元 S 周围绕着环形箭头，
    /// 这一帧左右对称、形状完整，适合取一帧静态显示。
    /// </summary>
    private const int SellCursorFrame = 133;

    /// <summary>
    /// 原版选择光标在 mouse.shp 里的首帧（rules.ini 的 Select=18,13,4）。
    /// 指针停在单位或建筑上时取这一帧静态显示，不播后面 12 帧的循环动画。
    /// </summary>
    private const int SelectCursorFrame = 18;

#if !NEX_BETA
    /// <summary>建造槽网格的固定行数：2 列 × 10 行，下方用侧栏底色补齐。</summary>
    private const int SidebarCameoRows = 10;

#endif
    // 侧栏左侧的电量格条：原版 powerp.shp 一格 12×2 像素，纵向铺满建造栏高度。
    // 取建造按钮左侧那条 22 像素窄边里的位置，格子正好塞进去，不压到 cameo 槽位
    private const float PowerRailLeft = 5f;
    private const float PowerRailCellWidth = 12f;
    private const float PowerRailCellHeight = 2f;

    /// <summary>电量格条对应的满格发电量：整条高度换满时点亮到这里，超过也只顶到槽位高度。</summary>
    private const int PowerRailFullPower = 200;

    /// <summary>
    /// 剩余长度（非绿色部分）里黄色占的比例，其余是底部的红色。
    /// 发电越足绿色越长，黄红两段从脚下一起变短
    /// </summary>
    private const float PowerRailYellowShare = 0.62f;

    // side2.shp 的每个 84×50 槽位里嵌着一块内凹黑框，60×48 的 cameo 就贴在这块凹槽里。
    // 原生底图上两列凹槽的横向起点分别是 24 与 86，凹槽内宽 56、内高 41（均按原生像素计）。
    private const float CameoFrameLeft0 = 24f;
    private const float CameoFrameLeft1 = 86f;
    private const float CameoFrameTop = 4f;
    private const float CameoFrameWidth = 56f;
    private const float CameoFrameHeight = 41f;

    // 建造按钮的屏幕位置：原版两列按钮各 60×48，左起 22 与 84，纵向只留 1 像素边。
    // 60×48 的 cameo 正好铺满整个按钮，凹槽的黑框画在按钮内侧 1 像素处。
    private const float CameoSlotLeft0 = 22f;
    private const float CameoSlotLeft1 = 84f;
    private const float CameoSlotTop = 1f;
    private const float CameoSlotWidth = 60f;
    private const float CameoSlotHeight = 48f;

    // 左下角选兵面板：图标格与建造栏 cameo 槽 1:1（60×48），
    // 带弹药的单位在格子右侧再留一条窄竖槽，供后续强化 / 状态图标使用
    private const float UnitPanelCellWidth = 60f;
    private const float UnitPanelCellHeight = 48f;
    private const float UnitPanelGap = 4f;
    private const float UnitPanelInfoHeight = 20f;
    private const float UnitPanelPadding = 6f;
    private const float UnitPanelMargin = 8f;
    private const float UnitPanelSlotWidth = 14f;
    private const float UnitPanelSlotGap = 2f;

    // 右下角独立建造面板：直接复用主建造栏 side2.shp 的整行槽位底图（168×50），
    // cameo 摆在与主建造栏完全相同的 22 / 84 位置，外观就是侧栏建造栏的一段，
    // 盟军阵营的金属边框也一并带上
    private const float ProductionPanelCellHeight = 50f;
    private const float ProductionPanelInfoHeight = 20f;
    private const float ProductionPanelPadding = 0f;
    private const float ProductionPanelGap = 0f;
    private const float ProductionPanelRowGap = 0f;
    private const float ProductionPanelMargin = 8f;
    private const int ProductionPanelColumns = 2;

    /// <summary>单列面板宽度：只取 side2 行左侧第一个槽位（含左侧金属边框）。</summary>
    private const float ProductionPanelSingleColumnWidth = 84f;

    /// <summary>两列面板宽度：整行 side2 槽位底图宽 168，和侧栏建造栏同宽。</summary>
    private const float ProductionPanelDoubleColumnWidth = 168f;

    // cameo 在槽位里的位置与主建造栏一致：两列分别在 x=22 / 84，宽 60 高 48
    private const float ProductionCameoLeft0 = 22f;
    private const float ProductionCameoLeft1 = 84f;
    private const float ProductionCameoTop = 1f;
    private const float ProductionCameoWidth = 60f;
    private const float ProductionCameoHeight = 48f;

    // 超级武器面板仍是单个 60×48 的 cameo，不套主建造栏槽位
    private const float SuperWeaponPanelCellWidth = 60f;
    private const float SuperWeaponPanelCellHeight = 48f;

    /// <summary>弹出 / 缩回的速度：每秒推进多少进度，约 0.7 秒完成一次滑入或滑出。</summary>
    private const float ProductionPanelSlideSpeed = 1.4f;

    /// <summary>一行的高度：图标格 + 血量条与数字占的信息区。默认行高，也是三行的初始值。</summary>
    private const float UnitPanelRowHeight = UnitPanelCellHeight + 2f + UnitPanelInfoHeight;

    /// <summary>拖拽调整行高时的上下限：太小看不清图标，太大把地图挡死。</summary>
    private const float UnitPanelMinRowHeight = 56f;
    private const float UnitPanelMaxRowHeight = 104f;

    /// <summary>行顶边那条拖拽把手的命中半高与视觉宽度。</summary>
    private const float UnitPanelResizeHandleHalfHeight = 4f;
    private const float UnitPanelResizeHandleWidth = 26f;

    /// <summary>相邻两行之间的间距。</summary>
    private const float UnitPanelRowGap = 4f;

#if !NEX_BETA
    /// <summary>建造槽最下沿，原版结尾图 side3.shp 就贴在这里给侧栏收口。</summary>
    private float SidebarFooterTop => SidebarCameoTop + CameoCellHeight * SidebarCameoRows;

    /// <summary>
    /// 侧栏可见界面的下边界（建造栏 + 结尾图）。再往下没有常驻底衬，空白处直接露出地图；
    /// 选中生产建筑后的建造按钮统一画在右下角独立建造面板里。
    /// </summary>
    private float SidebarUiBottom => SidebarFooterTop;

#endif
    // 建筑阴影：原版建筑 SHP 自带预先裁好的阴影帧，按黑色半透明铺在地形与基座上
    private const float BuildingShadowAlpha = 0.5f;

    private GameWorld _world = new(DefaultMapSize, DefaultMapSize);
    private readonly List<SceneItem> _drawOrder = new();
    private readonly SceneOrder _sceneOrder = new();

    /// <summary>整张地图的地形底图：载入时按原版瓦片拼贴烘成一张大纹理。</summary>
    private Texture _terrain = null!;

#if !NEX_BETA
    /// <summary>
    /// 每个地形分区一套水面动画帧。综合试验场的三块地形各用自己的水面贴图，
    /// 沙漠与雪地里的湖水才不会仍是温带的纹理。
    /// </summary>
    private Texture[][] _waterTiles = Array.Empty<Texture[]>();
#endif

    /// <summary>水域格子与所属地形分区。水面动画帧每帧只盖这些格子，其余地形保持静态。</summary>
    private (int X, int Y, int Zone)[] _waterCells = Array.Empty<(int, int, int)>();

    private Texture[] _oreTiles = Array.Empty<Texture>();

    /// <summary>地形烘焙画布的四周留白，容纳崖壁那种伸出本格的扩展区。</summary>
    private const int TerrainMargin = 120;

    /// <summary>烘好的地形纹理尺寸：整张地图的菱形网格再加四周留白。</summary>
    private int TerrainCanvasWidth => _mapSize * TileWidth + TerrainMargin * 2;
    private int TerrainCanvasHeight => _mapSize * TileHeight + TerrainMargin * 2;

    /// <summary>地图 (0,0) 格菱形左上角在烘焙画布里的位置。</summary>
    private int TerrainAnchorX => (_mapSize - 1) * TileWidth / 2 + TerrainMargin;
    private const int TerrainAnchorY = TerrainMargin;

    /// <summary>
    /// 岩地使用的崖块集内序号。cliff05/06/07 都是 2×2 模板，
    /// 整块岩区按 2×2 分块交替使用，拼出的崖壁就不会整片重复。
    /// </summary>
    private static readonly int[] RockPieces = { 4, 5, 6 };

    /// <summary>沙滩带宽度（像素），从陆地的水边往内算。</summary>
    private const int BeachBand = 18;

    /// <summary>浅水带宽度（像素），从水域的岸边往水心算，比沙滩带窄一档。</summary>
    private const int ShallowsBand = 12;

    /// <summary>
    /// 剧场参数：RA2 的三套剧场各有同名的一套素材，靠扩展名区分
    /// （温带 .tem、雪地 .sno、城市 .urb）。地形 TMP 与树/弹坑/矿石这些 SHP
    /// 都要从对应扩展名的文件里取，颜色则用剧场自己的 iso 调色板；
    /// 单位另有一套单位调色板，雪地剧场会把军服换成雪地迷彩。
    /// 默认温带，可用环境变量 RA2_THEATER 切换成 snow / urban，便于逐套核对观感。
    /// </summary>
    private sealed class TheaterProfile
    {
        private TheaterProfile(string name, string iniName, string extension,
            string isoPalette, string unitPalette, string resourcePalette,
            (byte R, byte G, byte B)[] beachShades, (byte R, byte G, byte B)[] shallowsShades,
            (byte R, byte G, byte B) minimapClear, (byte R, byte G, byte B) minimapWater,
            (byte R, byte G, byte B) minimapRock, char artLetter, char buildupLetter,
            string? alternateIniName = null)
        {
            Name = name;
            IniName = iniName;
            Extension = extension;
            IsoPalette = isoPalette;
            UnitPalette = unitPalette;
            ResourcePalette = resourcePalette;
            BeachShades = beachShades;
            ShallowsShades = shallowsShades;
            MinimapClear = minimapClear;
            MinimapWater = minimapWater;
            MinimapRock = minimapRock;
            ArtLetter = artLetter;
            BuildupLetter = buildupLetter;
            AlternateIniName = alternateIniName;
        }

        public string Name { get; }

        /// <summary>剧场 ini，列出每套瓦片的基名与数量。</summary>
        public string IniName { get; }

        /// <summary>瓦片扩展名（含点）。</summary>
        public string Extension { get; }

        /// <summary>地形 TMP / 树 / 弹坑 / 矿石使用的 iso 调色板。</summary>
        public string IsoPalette { get; }

        /// <summary>单位 SHP 使用的调色板。</summary>
        public string UnitPalette { get; }

        /// <summary>剧场资源调色板（temperat/snow/urban.pal）。</summary>
        public string ResourcePalette { get; }

        /// <summary>沙滩带的三档明暗，取自本剧场 shore 瓦片的采样值。</summary>
        public (byte R, byte G, byte B)[] BeachShades { get; }

        /// <summary>浅水带由近及远的三档色。</summary>
        public (byte R, byte G, byte B)[] ShallowsShades { get; }

        /// <summary>雷达小地图的三底色：平地、水面、岩地。</summary>
        public (byte R, byte G, byte B) MinimapClear { get; }
        public (byte R, byte G, byte B) MinimapWater { get; }
        public (byte R, byte G, byte B) MinimapRock { get; }

        /// <summary>
        /// 建筑素材的剧场字母（art.ini 的 NewTheater 会替换素材名的第二个字母）：
        /// 温带与城市用 G（generic.mix 里的 gg*），雪地用 A（snow.mix 里的 ga*）。
        /// </summary>
        public char ArtLetter { get; }

        /// <summary>
        /// 施工动画（Buildup）的剧场字母。原版 Buildup 只有真正的剧场版本，
        /// 没有 generic 版：温带 gt*、雪地 ga*、城市 gu*，
        /// 和本体用 gg* 的规则不同，必须分开放。
        /// </summary>
        public char BuildupLetter { get; }

        /// <summary>
        /// 本剧场 ini 缺失时借用的瓦片表。YR 的沙漠 / 月球 / 新城市剧场在部分安装里
        /// 只带瓦片（.des/.lun/.urb）与调色板，没有自己的 ini 时按原版做法借用
        /// 温带 / 城市的瓦片编号表，扩展名仍用本剧场的，这样瓦片还能对上格子。
        /// </summary>
        public string? AlternateIniName { get; }

        /// <summary>载入本剧场的瓦片表：本剧场 ini → 替代 ini → 温带。</summary>
        public TileSetCatalog? LoadCatalog(Ra2AssetLibrary library)
        {
            var catalog = TileSetCatalog.Load(library, IniName, Extension);
            if (catalog is not null)
                return catalog;

            if (AlternateIniName is not null)
            {
                catalog = TileSetCatalog.Load(library, AlternateIniName, Extension);
                if (catalog is not null)
                    return catalog;
            }

            return ReferenceEquals(this, Temperate)
                ? null
                : TileSetCatalog.Load(library, Temperate.IniName, Temperate.Extension);
        }

        public static readonly TheaterProfile Temperate = new(
            "温带", "temperat.ini", ".tem", "isotem.pal", "unittem.pal", "temperat.pal",
            new (byte R, byte G, byte B)[] { (226, 210, 152), (204, 186, 126), (182, 166, 110) },
            new (byte R, byte G, byte B)[] { (168, 160, 128), (132, 150, 130), (104, 124, 124) },
            (74, 94, 54), (34, 68, 108), (96, 88, 74), 'G', 'T');

        public static readonly TheaterProfile Snow = new(
            "雪地", "snow.ini", ".sno", "isosno.pal", "unitsno.pal", "snow.pal",
            new (byte R, byte G, byte B)[] { (240, 244, 248), (220, 230, 238), (198, 212, 224) },
            new (byte R, byte G, byte B)[] { (192, 212, 224), (152, 184, 202), (112, 150, 174) },
            (200, 208, 216), (54, 76, 96), (122, 124, 128), 'A', 'A');

        public static readonly TheaterProfile Urban = new(
            "城市", "urban.ini", ".urb", "isourb.pal", "uniturb.pal", "urban.pal",
            new (byte R, byte G, byte B)[] { (186, 186, 178), (160, 162, 156), (134, 138, 132) },
            new (byte R, byte G, byte B)[] { (150, 150, 136), (118, 128, 120), (88, 106, 110) },
            (150, 150, 145), (40, 64, 88), (100, 94, 88), 'G', 'U');

        // YR 新增剧场：素材在自己子包（isodes.mix / isolun.mix / urbann.mix）里，
        // 瓦片表 ini 在部分安装里没有，按原版做法借用温带 / 城市的编号表
        public static readonly TheaterProfile Desert = new(
            "沙漠", "desert.ini", ".des", "isodes.pal", "unitdes.pal", "desert.pal",
            new (byte R, byte G, byte B)[] { (232, 212, 170), (212, 188, 142), (190, 164, 116) },
            new (byte R, byte G, byte B)[] { (168, 176, 160), (134, 150, 140), (102, 122, 124) },
            (172, 150, 108), (42, 82, 116), (124, 106, 82), 'G', 'T', "temperat.ini");

        public static readonly TheaterProfile Lunar = new(
            "月球", "lunar.ini", ".lun", "isolun.pal", "unitlun.pal", "lunar.pal",
            new (byte R, byte G, byte B)[] { (126, 126, 132), (104, 104, 112), (84, 84, 92) },
            new (byte R, byte G, byte B)[] { (104, 108, 122), (82, 86, 102), (62, 66, 82) },
            (118, 118, 126), (52, 56, 78), (88, 88, 96), 'G', 'T', "temperat.ini");

        // 新城市（NEWURBAN）用的是城市瓦片的加长版：自己的 urbann.ini 优先，缺了就退回 urban.ini
        public static readonly TheaterProfile NewUrban = new(
#if NEX_BETA
            "新城市", "urbann.ini", ".ubn", "isoubn.pal", "unitubn.pal", "urbann.pal",
#else
            "新城市", "urbann.ini", ".urb", "isourb.pal", "uniturb.pal", "urbann.pal",
#endif
            new (byte R, byte G, byte B)[] { (186, 186, 178), (160, 162, 156), (134, 138, 132) },
            new (byte R, byte G, byte B)[] { (150, 150, 136), (118, 128, 120), (88, 106, 110) },
            (150, 150, 145), (40, 64, 88), (100, 94, 88), 'G', 'U', "urban.ini");

        public static TheaterProfile FromEnvironment()
        {
            var value = Environment.GetEnvironmentVariable("RA2_THEATER")?.Trim().ToLowerInvariant();
            return value switch
            {
                "snow" or "sno" => Snow,
                "urban" or "urb" => Urban,
                "newurban" or "ubn" => NewUrban,
                "desert" or "des" => Desert,
                "lunar" or "lun" => Lunar,
                _ => Temperate,
            };
        }

        /// <summary>该地图剧场有没有对应素材；只有完全未知的剧场才退回温带。</summary>
        public static bool IsSupported(string? theater)
        {
            var value = (theater ?? string.Empty).Trim().ToUpperInvariant();
            return value is "" or "TEMPERATE" or "SNOW" or "URBAN" or "NEWURBAN" or "DESERT" or "LUNAR";
        }

        /// <summary>按原版地图 [Map] Theater 选剧场；只有完全未知的剧场才退回温带。</summary>
        public static TheaterProfile FromMap(string? theater)
        {
            return (theater ?? string.Empty).Trim().ToUpperInvariant() switch
            {
                "SNOW" => Snow,
                "URBAN" => Urban,
                "NEWURBAN" => NewUrban,
                "DESERT" => Desert,
                "LUNAR" => Lunar,
                _ => Temperate,
            };
        }
    }

    private TheaterProfile _theater = TheaterProfile.FromEnvironment();

    /// <summary>地形分区编号：综合试验场从左到右依次是沙漠、温带、雪地。</summary>
    private const int ZoneDesert = 0;
    private const int ZoneTemperate = 1;
    private const int ZoneSnow = 2;
    private const int ZoneCount = 3;

    /// <summary>
    /// 综合试验场里沙漠与温带、温带与雪地的分界，按格坐标 x - y 划分；
    /// 等距投影下 x - y 相同的格子竖着排成一列，三条分界在屏幕上就是两道竖线。
    /// 分界选在基地与湖面之外，基地和湖水整片留在中间温带区。
    /// </summary>
    private const int WeatherLabDesertEdge = -28;
    private const int WeatherLabSnowEdge = 20;

    /// <summary>每块地形用的剧场资料；不是综合试验场时三块都指向当前剧场。</summary>
    private TheaterProfile[] _zoneTheaters = Array.Empty<TheaterProfile>();

    /// <summary>每块地形各自的瓦片表与地形调色板。</summary>
    private TileSetCatalog?[] _zoneCatalogs = Array.Empty<TileSetCatalog?>();
    private Palette?[] _zonePalettes = Array.Empty<Palette?>();

    /// <summary>每块地形各自的树木与岩石装饰素材。</summary>
    private List<DecorationSprite>[] _zoneTrees = { new(), new(), new() };
    private List<DecorationSprite>[] _zoneRocks = { new(), new(), new() };

    /// <summary>按沙漠 / 温带 / 雪地设置三块地形；不是综合试验场时三块都传当前剧场。</summary>
    private void SetTerrainZones(TheaterProfile desert, TheaterProfile temperate, TheaterProfile snow)
    {
        _zoneTheaters = new[] { desert, temperate, snow };
        _zoneCatalogs = new TileSetCatalog?[ZoneCount];
        _zonePalettes = new Palette?[ZoneCount];
    }

    /// <summary>载入每块地形的瓦片表与调色板；三块地形相同时共用同一份，不重复解析 ini。</summary>
    private void LoadZoneAssets(Ra2AssetLibrary library, Palette fallbackPalette)
    {
        var catalogs = new Dictionary<string, TileSetCatalog?>();
        var palettes = new Dictionary<string, Palette>();

        for (var zone = 0; zone < ZoneCount; zone++)
        {
            var profile = _zoneTheaters[zone];

            if (!catalogs.TryGetValue(profile.Extension, out var catalog))
            {
#if NEX_BETA
                catalog = GroundCatalog(profile, library);
#else
                catalog = profile.LoadCatalog(library);
#endif
                catalogs[profile.Extension] = catalog;
            }

            _zoneCatalogs[zone] = catalog;

            if (!palettes.TryGetValue(profile.IsoPalette, out var palette))
            {
                palette = library.LoadPalette(profile.IsoPalette) ?? fallbackPalette;
                palettes[profile.IsoPalette] = palette;
            }

            _zonePalettes[zone] = palette;
        }
    }

#if NEX_BETA
    private bool MixedGround => _weatherLab || (InFrontier && _volcanic==null);
#else
    private bool MixedGround => _weatherLab;
#endif

    private int TerrainZoneAt(int x, int y)
    {
#if NEX_BETA
        if (InFrontier) return Ember!=null ? ZoneTemperate : FrontierMap.Zone(x,y);
#endif
        if (!_weatherLab) return ZoneTemperate;
#if NEX_BETA
        if (_earth!=null) return EarthMap.Zone(_earth.Cell(x,y));
        if (_map is not null) return WeatherLabMap.Zone(x,y);
#endif

        var diagonal = x - y;
        if (diagonal <= WeatherLabDesertEdge)
            return ZoneDesert;

        return diagonal >= WeatherLabSnowEdge ? ZoneSnow : ZoneTemperate;
    }

    /// <summary>
    /// 岸边水域的浅水带贴图。水面动画帧每帧整体重画水格，会把烘在地形里的浅水带擦掉，
    /// 所以这里单独烘一层带透明底的小贴图，画完动画帧再逐格叠上去。
    /// </summary>
    private readonly List<(Texture Texture, int X, int Y)> _shoreBands = new();

    /// <summary>地图上的树与石头：原版剧场素材（tree01~30 / trock01~05）的 frame0 本体 + frame1 阴影。</summary>
    internal sealed class DecorationSprite
    {
        public DecorationSprite(byte[] body, byte[] shadow, int width, int height, int baseRow, int pixelScale = 1, int bodyScale = 0)
        {
            ShadowScale = pixelScale;
            BodyScale = bodyScale == 0 ? pixelScale : bodyScale;
            Body = body;
            Shadow = shadow;
            Width = width;
            Height = height;
            BaseRow = baseRow;
        }

        /// <summary>本体 RGBA。</summary>
        public byte[] Body { get; }

        /// <summary>阴影 RGBA（已压成半透明黑）。</summary>
        public byte[] Shadow { get; }

        public int Width { get; }

        public int Height { get; }

        /// <summary>本体最下面一行不透明像素在画布内的行号，用来把素材「落地」对齐到格子。</summary>
        public int BaseRow { get; }
#if NEX_BETA
        public SceneMaterial Material { get; init; }
        public bool IsGroundCover { get; init; }
        public bool StandingDetail { get; set; }
        public bool WindLoose { get; set; }
        public bool Sways { get; set; }
        // 与 GPU 纹理生命周期无关。降采样的候选树在源图释放前保留一位轮廓。
        private PixelCoverage? _pick;
        [System.Diagnostics.CodeAnalysis.AllowNull]
        public PixelCoverage DisguiseMask
        {
            get => _pick ??= new(Width * BodyScale, Height * BodyScale, Body);
            init => _pick = value;
        }
        public int GroundRadius { get; set; }
#endif
        private int ShadowScale { get; }
        private int BodyScale { get; }

        /// <summary>运行时绘制用的纹理：首次绘制时建一次，同一种素材的所有实例共用同一张。</summary>
        public Texture BodyTexture { get; private set; } = null!;

        public Texture ShadowTexture { get; private set; } = null!;

        public void EnsureTextures()
        {
#if NEX_BETA
            BodyTexture ??= SceneTextures.Body(Width * BodyScale, Height * BodyScale, Body, Material);
            if (!GraphicsQuality.Active.SceneryShadows) return;
#else
            BodyTexture ??= Texture.FromPixels(Width * BodyScale, Height * BodyScale, Body);
#endif
            ShadowTexture ??= Texture.FromPixels(Width * ShadowScale, Height * ShadowScale, Shadow);
        }
    }

    /// <summary>
    /// 幻影坦克伪装用的树：从剧场树素材里挑一棵宽度适中的，所有幻影共用同一棵，
    /// 伪装形态在画面上始终一致，不会每换一个单位就变一种树。
    /// </summary>
    private DecorationSprite? _disguiseTree;

    /// <summary>
    /// 地图上的树木/石头实例：画布坐标 + 所属格子。装饰物运行时绘制而不是烘进地形底图，
    /// 重型单位把障碍压平（地形变回平地）后，这里就自动不再画它。
    /// </summary>
    private readonly List<(DecorationSprite Sprite, int X, int Y, int CellX, int CellY)> _decorations = new();

    /// <summary>
    /// 原版弹坑与焦痕：crater01~12 / burnt01~12（扩展名随剧场），都是 120×120 画布的单帧 SHP，
    /// 用剧场调色板上色。小号铺单格，crater11/12 与 burnt11/12 的图形正好跨 2×2 格。
    /// </summary>
    private readonly List<Texture> _craterSmudges = new();
    private readonly List<Texture> _burnSmudges = new();

    /// <summary>
    /// smudge 的原始 RGBA 备份，与上面的贴图同序。贴图靠地图边缘时要用它
    /// 裁掉落在地图轮廓外的部分，才需要逐像素处理。
    /// </summary>
    private readonly List<byte[]> _craterPixels = new();
    private readonly List<byte[]> _burnPixels = new();

    /// <summary>
    /// 地形烘焙画布的逐像素占用掩码（255 有地形、0 透明）。
    /// 弹坑是 120×120 的整块贴图，靠近地图边缘会伸出菱形轮廓，
    /// 生成印记时按这张掩码把地图外的部分剪掉。
    /// </summary>
    private byte[]? _mapMask;

    /// <summary>一段原版动画：一组已经按 anim.pal 上好色的帧，按固定节奏播放。</summary>
    private sealed class AnimSequence
    {
        public AnimSequence(Texture[] frames, float rate, bool loop = false)
        {
            Frames = frames;
            Rate = rate;
            Loop = loop;
        }

        public Texture[] Frames { get; }

        /// <summary>每帧停留的秒数。</summary>
        public float Rate { get; }

        /// <summary>是否循环播放；乌云这类持续动画要循环，爆炸类播完就停在末帧。</summary>
        public bool Loop { get; }

        /// <summary>按已经过的时间取帧；不循环时放完停在最后一帧。</summary>
        public Texture? FrameAt(float age)
        {
            if (Frames.Length == 0)
                return null;

            var index = (int)MathF.Floor(age / Rate);
            if (Loop)
                index %= Frames.Length;

            return Frames[Math.Clamp(index, 0, Frames.Length - 1)];
        }

        public static AnimSequence? Load(Ra2AssetLibrary library, Palette palette, string name, float rate,
            bool loop = false)
        {
            var shp = library.LoadShp(name);
            if (shp is null || shp.Frames.Count == 0)
                return null;

            var frames = new Texture[shp.Frames.Count];
            for (var i = 0; i < frames.Length; i++)
            {
                var frame = shp.Frames[i];
                frames[i] = Texture.FromPixels(shp.CanvasWidth, shp.CanvasHeight,
                    palette.Blit(frame.Pixels, frame.Width, frame.Height,
                        shp.CanvasWidth, shp.CanvasHeight, frame.X, frame.Y));
            }

            return new AnimSequence(frames, rate, loop);
        }

#if NEX_BETA
        /// <summary>
        /// 超时空传送特效专用载入：原版 warpin / warpout 的像素值不是调色板索引，
        /// 而是「透明度档位」。直接查 anim.pal 会渲染出一圈彩虹杂色，
        /// 所以这里按索引当 alpha、统一用冷白色，得到原版的蓝白闪光。
        /// </summary>
        public static AnimSequence? LoadChrono(Ra2AssetLibrary library, string name, float rate)
        {
            var shp = library.LoadShp(name);
            if (shp is null || shp.Frames.Count == 0)
                return null;

            var frames = new Texture[shp.Frames.Count];
            for (var i = 0; i < frames.Length; i++)
            {
                var frame = shp.Frames[i];
                var rgba = new byte[shp.CanvasWidth * shp.CanvasHeight * 4];

                for (var y = 0; y < frame.Height; y++)
                {
                    var targetY = frame.Y + y;
                    if (targetY < 0 || targetY >= shp.CanvasHeight)
                        continue;

                    for (var x = 0; x < frame.Width; x++)
                    {
                        var index = frame.Pixels[y * frame.Width + x];
                        if (index == 0)
                            continue;

                        var targetX = frame.X + x;
                        if (targetX < 0 || targetX >= shp.CanvasWidth)
                            continue;

                        // 原版这段动画的像素值越高越不透明（170~203），照这个比例换成冷白色
                        var alpha = (byte)Math.Clamp(index * 5 / 4, 32, 255);
                        var target = (targetY * shp.CanvasWidth + targetX) * 4;
                        rgba[target] = 198;
                        rgba[target + 1] = 220;
                        rgba[target + 2] = 255;
                        rgba[target + 3] = alpha;
                    }
                }

                frames[i] = Texture.FromPixels(shp.CanvasWidth, shp.CanvasHeight, rgba);
            }

            return new AnimSequence(frames, rate);
        }
#endif
    }

    /// <summary>
    /// 原版战斗动画。炮口闪光取 GCMUZZLE，命中取 PIFF，
    /// 爆炸按原版 Explosion= 的写法拆成「闪光 + 燃烧 + 烟尘」三组同时播放。
    /// </summary>
    private AnimSequence? _muzzleAnim;
    private AnimSequence? _impactAnim;
    private AnimSequence? _explosionFlashAnim;
    private AnimSequence? _explosionFireAnim;
    private AnimSequence? _explosionSmokeAnim;

    /// <summary>超时空传送特效：warpout 是离开时的收缩闪光，warpin 是到达时的扩散闪光（原版素材）。</summary>
    private AnimSequence? _chronoOutAnim;
    private AnimSequence? _chronoInAnim;

    /// <summary>天气风暴的乌云动画（原版 WCCLOUD1~3），循环飘动。</summary>
    private AnimSequence?[] _weatherCloudAnims = Array.Empty<AnimSequence?>();

    /// <summary>天气风暴的闪电动画（原版 WCLBOLT1~3），画布底部对准落点。</summary>
    private AnimSequence?[] _weatherBoltAnims = Array.Empty<AnimSequence?>();

    /// <summary>当前画面压暗 / 染红程度，随风暴开始 / 结束平滑过渡。</summary>
    private float _weatherDarkness;

    /// <summary>上一帧的落雷计数，用来在每道闪电落下时触发一次短暂闪光。</summary>
    private int _lastWeatherStrikeVersion;

    /// <summary>抛射体表现素材：ini 里 Image= 指到 .vxl 的烘成 32 向精灵，指到 .shp 的读成帧序列。</summary>
    private readonly Dictionary<string, VoxelSprite[]> _projectileSprites =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, AnimSequence> _projectileAnims =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>弹头自带的命中动画（Warhead 段 Anim=），按动画名缓存。</summary>
    private readonly Dictionary<string, AnimSequence> _warheadAnims =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 弹壳美术：单位段 Casing= 写了素材名时按名字预载成 vxl 精灵。
    /// 没配或素材缺失时，绘制端退回程序化黄铜弹壳。
    /// </summary>
    private readonly Dictionary<string, VoxelSprite[]> _casingSprites =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>地面印记：弹坑、焦痕与废墟残迹。坐标是格子坐标，绘制时再按当前缩放换算。</summary>
    private readonly struct GroundDecal
    {
        public GroundDecal(Texture texture, float x, float y)
        {
            Texture = texture;
            X = x;
            Y = y;
        }

        public Texture Texture { get; }

        public float X { get; }

        public float Y { get; }
    }

    private readonly List<GroundDecal> _decals = new();

    /// <summary>已经留下弹坑的格子，防止同一格被反复射击时叠出十几层同样的坑。</summary>
    private readonly HashSet<int> _craterCells = new();

    /// <summary>已经处理过的特效；只对首次出现的命中与爆炸生成地面印记。</summary>
#if NEX_BETA
    /// <summary>
    /// 已经认领过的最后一个特效编号。特效按创建顺序追加，编号单调递增，
    /// 记一个水位就能只处理新出现的特效，不必每帧拿整张表互相比对。
    /// </summary>
    private int _lastSeenEffectId;
#else
    private readonly HashSet<Effect> _seenEffects = new();
#endif

#if NEX_BETA
    /// <summary>β 音效库：没装原版音效或没有声卡时为 null，整局静默。</summary>
    private SoundBank? _sound;

    /// <summary>上一帧各建筑的耐久，用来判断这一帧是否挨了打。</summary>
    private readonly Dictionary<int, float> _structureHealth = new();

    /// <summary>天气持续声切换（小雨 → 大雨、雨 → 雪、平原风 → 冷风）时的交叉淡化时长。</summary>
    private const float WeatherBedFadeSeconds = 0.9f;

    /// <summary>正在播的天气持续声：Key → 循环句柄。Key 不变就只调音量，不重起一段。</summary>
    private readonly Dictionary<string, int> _weatherBeds = new();

    /// <summary>这一帧该有哪几层持续声、该淡出哪几层；两张表每帧复用，不新建。</summary>
    private readonly List<WeatherBed> _bedTargets = new();
    private readonly List<string> _bedRetire = new();

    private float _cricketPulse = .65f;
    private float _dryPulse = .6f;
    private float _heatPulseUntil;

    /// <summary>下一次冰雹落地撞击声的时间点。</summary>
    private float _hailImpactUntil;

    /// <summary>下一次秃鹫 / 布谷鸟 / 乌鸦叫的时刻：鸟叫自带节奏，和虫鸣、风声互不干扰。</summary>
    private float _vultureUntil;
    private float _birdUntil;
    private float _crowUntil;
#endif

    /// <summary>建筑的静态快照，建筑从世界列表消失时用它来确认摧毁并补上废墟焦痕。</summary>
    private sealed class StructureSnapshot
    {
        public StructureSnapshot(Structure structure)
        {
            X = structure.X;
            Y = structure.Y;
            Width = structure.Width;
            Height = structure.Height;
        }

        public int X { get; }

        public int Y { get; }

        public int Width { get; }

        public int Height { get; }
    }

    private readonly Dictionary<int, StructureSnapshot> _structureSnapshots = new();

    /// <summary>地面印记上限：超出后从最旧的开始丢，长时间对战也不会无限堆积。</summary>
    private const int MaxDecals = 320;

    // 雷达屏与小地图的矩形、动画节奏、格坐标换算全部由 SidebarRadarLayout 提供，
    // 绘制与点击共用同一份数据，也可以单独测试
    private float MinimapLeft => SidebarLeft+SidebarRadarLayout.ScreenLeft*SidebarScale;

    private float MinimapTop => SidebarRadarTop+SidebarRadarLayout.ScreenTop*SidebarScale;

    private float MinimapWidth => SidebarRadarLayout.ScreenWidth*SidebarScale;

    private float MinimapHeight => SidebarRadarLayout.ScreenHeight*SidebarScale;

    private RadarProjection _radar;

    /// <summary>雷达底图在场景载入时生成一次。</summary>
    private Texture _minimapTerrain = null!;

    // 原版侧边栏素材（全部来自 ra2.mix，用 sidebar.pal 上色）
    private Texture _sidebarTop = null!;
    private Texture[] _sidebarRadarFrames = Array.Empty<Texture>();
    private Texture _sidebarTabs = null!;
    private Texture _sidebarCameo = null!;
    private Texture _sidebarBottom = null!;

    /// <summary>电量格条的五帧（powerp.shp）：0 暗格、1 绿、2 黄、3 红、4 灰。</summary>
    private Texture[] _powerCells = Array.Empty<Texture>();

    /// <summary>雷达供电状态：低电力时掉线，恢复后重播开机动画。</summary>
    private readonly RadarPower _radarPower = new();

    /// <summary>标签条上的四个页签图标：建筑、防御、步兵、载具。每张 SHP 有 5 帧，选中时循环播放。</summary>
    private Texture[][] _sidebarTabFrames = Array.Empty<Texture[]>();

    /// <summary>顶部按钮条上的维修、出售按钮贴图（repair.shp / sell.shp 首帧）。</summary>
    private Texture _sidebarRepairButton = null!;
    private Texture _sidebarSellButton = null!;

    /// <summary>维修光标：wrench.shp 首帧的扳手图标，静态贴在指针位置。</summary>
    private Texture _sidebarWrenchCursor = null!;

    /// <summary>出售光标：mouse.shp 里原版的售卖光标（美元 S 加环形箭头），静态绘制。</summary>
    private Texture _sidebarSellCursor = null!;

    /// <summary>选择光标：mouse.shp 里原版的选择光标首帧，指针停在可选目标上时静态显示。</summary>
    private Texture _sidebarSelectCursor = null!;

    /// <summary>维修 / 出售光标模式：点亮顶部按钮后，下一次点在自己的建筑上执行对应操作。</summary>
    private bool _repairMode;
    private bool _sellMode;

    private bool CursorModeActive => _repairMode || _sellMode;

    /// <summary>
    /// 建造栏的原版 cameo 图标，键是建筑类型或产品类型。
    /// 素材在 language.mix 内嵌的 cameo.mix 里，不在 ra2.mix 的查找链上，载入时单独打开。
    /// </summary>
    private readonly Dictionary<string, Texture> _cameos = new();

    /// <summary>
    /// 建造栏条目与原版 cameo 文件的对应关系，文件名取自 art.ini / rules.ini 的 Cameo= 字段。
    /// 机枪塔（gagun）在原版里没有 cameo，按钮退化成建筑本体缩略图。
    /// </summary>
    private static readonly (string Type, string File)[] CameoFiles =
    {
        (BuildingCatalog.Refinery, "REFICON.SHP"),
        (BuildingCatalog.PowerPlant, "POWRICON.SHP"),
        (BuildingCatalog.Barracks, "BRRKICON.SHP"),
        (BuildingCatalog.WarFactory, "GWEPICON.SHP"),
        (BuildingCatalog.Airfield, "HELIICON.SHP"),
        (BuildingCatalog.BattleLab, "TECHICON.SHP"),
        (BuildingCatalog.WeatherControl, "WETHICON.SHP"),
        (BuildingCatalog.ServiceDepot, "FIXICON.SHP"),
        (BuildingCatalog.RobotControlCenter, "RBCCICON.SHP"),
        (BuildingCatalog.SpySat, "ASATICON.SHP"),
        (BuildingCatalog.OrePurifier, "GOREPICON.SHP"),
        (BuildingCatalog.GapGenerator, "GAPICON.SHP"),
        (BuildingCatalog.Chronosphere, "CSPHICON.SHP"),
        (BuildingCatalog.NavalYard, "AYARICON.SHP"),
        (BuildingCatalog.Pillbox, "PILLICON.SHP"),
        (BuildingCatalog.ConcreteWall, "WALLICON.SHP"),
#if NEX_BETA
        (BuildingCatalog.PrismTower, "PRISICON.SHP"),
        (BuildingCatalog.GrandCannon, "GCANICON.SHP"),
        (BuildingCatalog.Patriot, "SAMICON.SHP"),
#endif
        ("gi", "GIICON.SHP"),
        ("gtnk", "GTNKICON.SHP"),
        ("harv", "AHRVICON.SHP"),
        ("amcv", "MCVICON.SHP"),
        ("fv", "FVICON.SHP"),
        ("mirage", "RTNKICON.SHP"),
        ("prism", "SREFICON.SHP"),
        ("robo", "ROBOICON.SHP"),
        ("bfort", "BFRTICON.SHP"),
        ("lcrf", "LANDICON.SHP"),
        ("dest", "DESTICON.SHP"),
        ("aegis", "AGISICON.SHP"),
        ("carrier", "CARRICON.SHP"),
        ("sub", "SUBICON.SHP"),
        ("orca", "FALCICON.SHP"),
        ("beag", "BEAGICON.SHP"),
        ("shad", "SHADICON.SHP"),
#if NEX_BETA
        ("action_" + BuildingCatalog.WeatherControl, "BOLTICON.SHP"),
        ("action_" + BuildingCatalog.Airfield, "APARICON.SHP"),
        ("action_" + BuildingCatalog.BattleLab, "FORCICON.SHP"),
        ("action_" + BuildingCatalog.SovietBattleLab, "FORCICON.SHP"),
        ("action_" + BuildingCatalog.SovietRadar, "SPYPICON.SHP"),
        ("action_" + BuildingCatalog.Chronosphere, "CHROICON.SHP"),
        ("action_" + BuildingCatalog.SovietIronCurtain, "IRCRICON.SHP"),
        ("action_" + BuildingCatalog.SovietMissileSilo, "NUKEICON.SHP"),
        // 苏军单位（β）：文件名取自原版 art(md).ini 的 Cameo=，并已在 cameo.mix / cameomd.mix 里逐一确认存在
        ("cons", "E2ICON.SHP"),
        ("flakt", "FLKTICON.SHP"),
        ("shk", "SHKICON.SHP"),
        ("ivan", "IVANICON.SHP"),
        ("deso", "DESOICON.SHP"),
        ("terror", "TRSTICON.SHP"),
        ("boris", "BRISICON.SHP"),
        ("lunr", "LUNRICON.SHP"),
        ("htnk", "HTNKICON.SHP"),
        ("mtnk", "MTNKICON.SHP"),
        ("ttnk", "TTNKICON.SHP"),
        ("v3", "V3ICON.SHP"),
        ("dron", "DRONICON.SHP"),
        ("htk", "HTKICON.SHP"),
        ("zep", "ZEPICON.SHP"),
        ("schp", "SCHPICON.SHP"),
        // 自爆卡车在原版里是隐藏单位，没有专属 cameo，借用 V3 火箭车的卡车图标
        ("dtruck", "V3ICON.SHP"),
        ("smcv", "SMCVICON.SHP"),
        ("hind", "HINDICON.SHP"),
        ("sapc", "SAPCICON.SHP"),
        ("hyd", "HOVRICON.SHP"),
        ("dred", "DREDICON.SHP"),
        ("sqd", "SQDICON.SHP"),
        ("tnkd", "TNKDICON.SHP"),
        ("dlph", "DLPHICON.SHP"),
        ("civan", "IVNCICON.SHP"),
        ("dog", "DOGICON.SHP"),
        ("spyp", "SPYPICON.SHP"),
        // 盟军步兵（β）：文件名取自原版 art(md).ini 的 Cameo=
        ("adog", "ADOGICON.SHP"),
        ("ggi", "GDGIICON.SHP"),
        ("jumpjet", "JJETICON.SHP"),
        ("spy", "SPYICON.SHP"),
        ("ghost", "SEALICON.SHP"),
        ("tany", "TANYICON.SHP"),
        ("cleg", "CLEGICON.SHP"),
        ("ccomand", "CCOMICON.SHP"),
        ("ptroop", "PSICICON.SHP"),
        ("snipe", "SNIPICON.SHP"),
        // 工程师：原版 art.ini 的 [ENGINEER] Cameo=ENGNICON（不是 ENGICON）
        ("engineer", "ENGNICON.SHP"),
        // 苏军建筑（β）：文件名取自原版 art(md).ini 的 Cameo=
        (BuildingCatalog.SovietPowerPlant, "NPWRICON.SHP"),
        (BuildingCatalog.SovietBarracks, "HANDICON.SHP"),
        (BuildingCatalog.SovietRefinery, "NREFICON.SHP"),
        (BuildingCatalog.SovietWarFactory, "NWEPICON.SHP"),
        (BuildingCatalog.SovietRadar, "NRADICON.SHP"),
        (BuildingCatalog.SovietNavalYard, "YARDICON.SHP"),
        (BuildingCatalog.SovietServiceDepot, "RFIXICON.SHP"),
        (BuildingCatalog.SovietBattleLab, "NTCHICON.SHP"),
        (BuildingCatalog.SovietNuclearReactor, "NRCTICON.SHP"),
        (BuildingCatalog.SovietIndustrialPlant, "INDPICON.SHP"),
        (BuildingCatalog.SovietIronCurtain, "IRONICON.SHP"),
        (BuildingCatalog.SovietMissileSilo, "MSSLICON.SHP"),
        (BuildingCatalog.SovietSentryGun, "PLTICON.SHP"),
        (BuildingCatalog.SovietFlakCannon, "FLAKICON.SHP"),
        (BuildingCatalog.SovietTeslaCoil, "TSLAICON.SHP"),
        (BuildingCatalog.SovietBunker, "BNKRICON.SHP"),
        (BuildingCatalog.SovietWall, "NWALICON.SHP"),
#endif
    };

    private readonly Dictionary<string, BuildingArt> _buildingArt = new();

    /// <summary>各归属的阵营色调色板，建筑贴图在第一次绘制该归属时按它现烘。</summary>
    private readonly Dictionary<int, Palette> _ownerPalettes = new();
    private readonly Dictionary<string, VoxelSprite[]> _voxelSprites = new();
    private readonly Dictionary<string, VoxelSprite[]> _turretSprites = new();

    /// <summary>IFV 的另外三个原版炮塔（1 机枪 / 2 维修臂 / 3 高科技），按档位索引；0 号仍用默认炮塔。</summary>
    private readonly Dictionary<(string,int), VoxelSprite[]> _ifvModeTurrets = new();

    /// <summary>炮塔开火动画的各帧精灵：类型 → 帧序号 → 8/32 朝向的一整套精灵。</summary>
    private readonly Dictionary<string, VoxelSprite[][]> _turretAnimSprites = new();
    private readonly Dictionary<string, VoxelSprite[]> _barrelSprites = new();

    /// <summary>
    /// 双管单位的炮管半片：按模型 y 轴中线把一个炮管体素切成左右两半，各烘一套精灵。
    /// 两根炮管各自绘制，才能按随机顺序先后后坐；单管单位不填这张表。
    /// </summary>
    private readonly Dictionary<string, (VoxelSprite[] Low, VoxelSprite[] High)> _barrelHalves = new();

    /// <summary>
    /// 走动作序列素材的单位：同目录下存在 <type>.seq.json 时按动作图集绘制。
    /// 动作图集与静态 mesh 的烘焙投影一致，只是每帧多了一张图，所以不会和 VXL/GLB 观感冲突。
    /// </summary>
    private readonly Dictionary<string, SequenceUnitArt> _sequenceArts = new();

    /// <summary>已经确认没有动作序列素材的类型，避免每帧重复查磁盘。</summary>
    private readonly HashSet<string> _sequenceArtMisses = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>多肢体/多帧/HVA 的完整美术，负责烘焙与按帧取图；旧的三张精灵表保留给图标与残骸。</summary>
    private readonly Dictionary<string, VoxelUnitArt> _unitArts = new();
    private readonly Dictionary<string, VoxelUnitArt> _turretArts = new();
    private readonly Dictionary<string, VoxelUnitArt> _barrelArts = new();

    /// <summary>载具残骸用的烧黑版本，与正常贴图同一套锚点和朝向，只是整体压暗。</summary>
    private readonly Dictionary<string, WreckArt> _wreckSprites = new();
    private readonly Dictionary<string, WreckArt> _wreckTurrets = new();
    private readonly Dictionary<string, WreckArt> _wreckBarrels = new();

    /// <summary>
    /// 残骸精灵表。β 版按朝向惰性烘焙：开局只登记烘焙函数，第一次真的画到某辆残骸时
    /// 才烘它当前的那一个朝向。α 版仍旧整表预烘，保持原有的启动行为，便于并排对比。
    /// </summary>
    private sealed class WreckArt
    {
        private readonly VoxelSprite?[] _slots;
        private readonly Func<int, VoxelSprite>? _bake;

        private WreckArt(VoxelSprite?[] slots, Func<int, VoxelSprite>? bake)
        {
            _slots = slots;
            _bake = bake;
        }

        /// <summary>整表已经烘好（α 版与 mesh 预烘路径）。</summary>
        public static WreckArt FromArray(VoxelSprite[] sprites) => new(sprites, null);

        /// <summary>按需烘焙：取第几个朝向才烘第几个。</summary>
        public static WreckArt Lazy(int facings, Func<int, VoxelSprite> bake)
            => new(new VoxelSprite?[Math.Max(1, facings)], bake);

        public VoxelSprite Get(int facing)
        {
            var index = facing % _slots.Length;
            if (index < 0)
                index += _slots.Length;

            return _slots[index] ??= _bake!(index);
        }
    }

    /// <summary>残骸亮度系数：车身、炮塔、炮管都压到这个档位，看起来像被火烧过。</summary>
    private const float WreckBrightness = 0.32f;

    /// <summary>
    /// 载具 VXL 的整体亮度系数：1.0 等于原版亮度，车身、炮塔、炮管共用同一个值，
    /// 三者一起提亮才不会出现车体亮、炮塔暗的色差。
    /// </summary>
    private const float UnitBrightness = 1.5f;

    /// <summary>已改用 glTF/GLB 模型的单位类型；这些类型的炮塔、炮管在加载时一并处理。</summary>
    private readonly HashSet<string> _meshTypes = new();
    // 完整炮组且没有独立炮管的兼容资产沿用原炮塔挂点，无需再烘体素帧。
    private readonly HashSet<string> _referenceTurret = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 允许走 mesh 素材的单位类型，来自 mesh 资产目录下的 mesh-units.txt。
    /// 只有列进清单的类型才会尝试用 <type>.glb 替换；没列进来的一律照旧用 VXL/SHP，
    /// 三种素材格式因此可以各自独立存在，谁也不会悄悄顶掉谁。
    /// </summary>
    private readonly HashSet<string> _meshEnabledTypes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>清单只读一次：第一次查 mesh 资产时把 mesh-units.txt 载进来。</summary>
    private bool _meshManifestLoaded;

    /// <summary>mesh 模型的整体尺度：导入模型单位不统一，统一缩放到这个车体长度（格）。</summary>
    private const float MeshTargetCells = 1f;

    /// <summary>炸飞的炮塔在空中的最高点（像素，按 1 倍缩放计）。</summary>
    private const float TurretFlightHeight = 28f;

    /// <summary>体素专用调色板（.vpl）；null 表示没找到，退回 .pal 的色带切分。</summary>
    private VplFile? _voxelVpl;

    private UnitArt _giArt = null!;
    private UnitArt _consArt = null!;
    private UnitArt _engineerArt = null!;
    private UnitArt _giArtEnemy = null!;
    private UnitArt _consArtEnemy = null!;
    private UnitArt _engineerArtEnemy = null!;

#if NEX_BETA
    /// <summary>β：苏军/盟军步兵的 SHP 美术，按类型名索引；缺素材时回退到动员兵。</summary>
    private readonly System.Collections.Generic.Dictionary<string, UnitArt> _extraInfantryArt =
        new(StringComparer.OrdinalIgnoreCase);
#endif

    /// <summary>
    /// 每个步兵当前显示的 SHP 朝向（单位 Id → 0~7 档）。用来给换向加迟滞，
    /// 避免朝向卡在两档交界线上时逐帧来回翻转。
    /// </summary>
    private readonly Dictionary<int, int> _infantrySpriteFacing = new();

    /// <summary>侧边栏页签状态：当前页签与建造模式下待放置的建筑。</summary>
    private readonly BuildTabState _tabs = new();

    /// <summary>当前处于建造模式时要放置的建筑类型，null 表示不在建造模式。</summary>
    private string? BuildType
    {
        get => _tabs.PendingStructure;
        set => _tabs.PendingStructure = value;
    }

#if !NEX_BETA
    private bool _buildKeyHeld;
#endif

    /// <summary>落子被拒后红框还要亮多久（秒），让玩家看清这一下为什么没成。</summary>
    private const float PlacementDeniedSeconds = 0.5f;

    private float _placementDeniedLeft;

#if !NEX_BETA
    /// <summary>D 键（展开/收起）的上一帧状态，保证按下瞬间只触发一次。</summary>
    private bool _deployKeyHeld;

    /// <summary>F 键（运输船逐个卸货）的上一次状态，保证按下瞬间只触发一次。</summary>
    private bool _unloadKeyHeld;
#endif

    /// <summary>
    /// 是否显示步兵占地框架（调试用，默认关闭）。这个菱形框是核对精灵脚底与格心用的，
    /// 不是点选范围。Beta 在实验室使用可选的 NexFootprint 绑定。
    /// </summary>
    private bool _showInfantryFootprint = false;

#if !NEX_BETA
    /// <summary>旧版 G 键的上一次状态。</summary>
    private bool _footprintKeyHeld;
#endif

#if !NEX_BETA
    /// <summary>X 键的上一次状态，保证甲板轮盘的开关只触发一次。</summary>
    private bool _deckKeyHeld;

    // C 键按下的沿：顺序切换飞机武器用
    private bool _cycleKeyHeld;
#endif

    /// <summary>航母甲板轮盘是否打开：选中航母后按 X 打开，用来挑甲板上停着的飞机。</summary>
    private bool _deckWheelOpen;

    /// <summary>轮盘对应的航母编号。</summary>
    private int _deckWheelCarrierId;

    /// <summary>轮盘里列出的飞机（按甲板机位顺序）。</summary>
    private readonly List<Unit> _deckWheelPlanes = new();

    // 轮盘内框选：打开轮盘后按住左键拖框，只圈选甲板飞机图标，不碰战场上的其他单位
    private bool _wheelBoxSelecting;
    private float _wheelBoxStartX;
    private float _wheelBoxStartY;

    // 飞机武器选择：选中飞机后按 X，在飞机左右各弹出一个小方框（对地 / 对空）
    private bool _weaponPickerOpen;
    private readonly List<Unit> _weaponPickerPlanes = new();

    /// <summary>武器选择方框的边长。</summary>
    private const float WeaponPickerBoxSize = 30f;

    /// <summary>方框中心离飞机落点的水平距离：飞机在中间，两个方框一边一个。</summary>
    private const float WeaponPickerSideOffset = 64f;

    /// <summary>方框中心相对飞机屏幕位置的竖直偏移（往上一点，避开机身下沿）。</summary>
    private const float WeaponPickerVerticalOffset = 30f;

    // 幻影坦克伪装轮盘：选中幻影坦克后按 X，在车顶弹出四个扇区（上=树，左/下/右=1/2/3 号备选）
    private bool _mirageWheelOpen;
    private int _mirageWheelUnitId = -1;

    /// <summary>轮盘内圆半径：中心留空，图标放在内外圆之间的环带上。</summary>
    private const float MirageWheelInnerRadius = 32f;

    /// <summary>轮盘外圆半径。</summary>
    private const float MirageWheelOuterRadius = 92f;

    /// <summary>轮盘在幻影坦克上方抬起的高度，避免盖住车体。</summary>
    private const float MirageWheelLift = 40f;

    private float _cameraX;
    private float _cameraY;
    private float _viewOriginX;
    private float _viewOriginY;

    // 右键拖动镜头（复刻原版）：按住右键移动平移视角；松手时没拖动过才算右键单击
    private bool _rightPanArmed;
    private bool _rightPanDragging;
    private int _rightPanStartX;
    private int _rightPanStartY;
    private int _rightPanLastX;
    private int _rightPanLastY;

    /// <summary>左键按在小地图上后保持为 true：镜头每帧跟着光标走，松手才结束拖动。</summary>
    private bool _minimapDragging;

    /// <summary>三行各自的行高，下标与 UnitPanelLayout.RowArmy/Air/Navy 对应；空行不占位置但保留设置。</summary>
    private readonly float[] _unitPanelRowHeights =
    {
        UnitPanelRowHeight, UnitPanelRowHeight, UnitPanelRowHeight,
    };

    /// <summary>正在拖拽调整行高的行；-1 表示当前没有拖动。</summary>
    private int _unitPanelResizeRow = -1;
    private float _unitPanelResizeStartY;
    private float _unitPanelResizeStartHeight;

    // 载员槽的点击区域：每帧绘制时重建，左键按这张表判断点中了哪个成员。
    // 现在只有航母甲板机位在用，以后运输船 / 运兵车等“能装载成员的单位”接进来时直接复用。
    private readonly List<UnitPanelDockSlot> _unitPanelDockSlots = new();

    /// <summary>右下角建造面板的弹出进度：0 完全缩回屏幕右侧外面，1 完全展开。</summary>
    private float _productionPanelSlide;

    // 缩回动画期间选择已经取消，仍要用最后一次的生产者把面板画完
    private Structure? _productionPanelStructure;
    private Unit? _productionPanelCarrier;
    private ProductDefinition[] _productionPanelProducts = Array.Empty<ProductDefinition>();

    /// <summary>超级武器面板的弹出进度；选中天气控制机时滑出，取消选择后缩回。</summary>
    private float _superWeaponPanelSlide;

    // 缩回期间仍要用最后一次选中的天气控制机把面板画完
    private Structure? _superWeaponPanelStructure;

    /// <summary>已经点下“释放”的天气控制机；非空时左键选择落点、右键取消。</summary>
#if NEX_BETA
    private (float X,float Y)? _chronoOrigin;
    private Structure? _targetFacility;
    private Structure? _superWeaponTargeting
    {
        get=>_targetFacility;
        set { _chronoOrigin=null; _chronoConsent=null; _targetFacility=value; }
    }
#else
    private Structure? _superWeaponTargeting;
#endif

    /// <summary>每道闪电落下时的短暂全屏闪光时长；风暴持续期间会反复触发。</summary>
    private const float WeatherFlashSeconds = 0.16f;
    private float _weatherFlashLeft;

#if NEX_BETA
    /// <summary>环境天气的雨丝、雪花与暴风雨闪电。粒子只存在于屏幕空间，不参与世界逻辑。</summary>
    private readonly WeatherOverlay _weatherOverlay = new();
    private byte[,]? _labCorners;
    private readonly ScenePlateaus _plateaus=new();

    /// <summary>
    /// 海面波浪：浪高随天气涨落，另有缓起缓落的潮汐。
    /// 水面白浪花、岸边扑浪与舰船起伏都读同一个浪面高度，三者永远对得上。
    /// </summary>
    private readonly SeaWaves _sea = new();
    private readonly OceanMesh _oceanMesh = new();
    private WaterDepthMap _waterDepth = null!;
    private Shoreline? _shoreline;
    private TemperateView? _temperateView;
    private TemperatePack? _temperatePack;
    // 常规地图只加载当前剧场。综合试验场的三个分区分别持有自己的调色板。
    private readonly TemperatePack?[] _groundPacks = new TemperatePack?[ZoneCount];
    private readonly TemperateView?[] _groundViews = new TemperateView?[ZoneCount];
    private void ReleaseGround()
    {
        foreach(var view in _groundViews) view?.Dispose();
        if (_groundViews[ZoneTemperate] == null) _temperateView?.Dispose();
        Array.Clear(_groundViews);
        Array.Clear(_groundPacks);
        _temperateView = null;
        _temperatePack = null;
    }
    private bool _coastPreview;
    private Texture? _originalLunarGround;
    private bool TerrainPreview => _coastPreview || _launchMode == "lunar";
    // A coastline preview needs the same depth ordering as play. Otherwise all
    // trees, even those behind a building, are drawn over the completed roof.
    private bool SortFieldPreview => _coastPreview && _launchMode!="riverbank" &&
        _theater.Extension is (".tem" or ".sno" or ".des") && _scenery.Count>0;

    /// <summary>自动天气排程：随机时刻、随机类型、随机时长，按剧场限定可选天气。</summary>
    // The local forecast is selected from the persistent climate regions in RegionalSky.cs.
    private bool _focusVortex, _checkWeatherSurface;

    /// <summary>命令行 --weather 指定的开局天气；null 或空表示晴天。</summary>
    private readonly string? _launchWeather;
    private string? _weatherOption=>_frontierSession==null?_launchWeather:_frontierSession.WeatherName;

    /// <summary>已播放的环境落雷计数，同组闪电只响一次。</summary>
    private int _lastAmbientStrike;
    private bool _ambientStormActive;

    private int _lastDischarge;

    /// <summary>上一帧是否有天气控制机的风暴，用来只在风暴开始时播前奏。</summary>
    private bool _wasStormActive;
#endif

    /// <summary>选兵面板里一条载员槽的命中信息：槽的矩形、每个按钮的高度和槽里的成员。</summary>
    private readonly record struct UnitPanelDockSlot(
        float Left, float Top, float Width, float Height, float ButtonHeight, List<Unit> Members);

    /// <summary>累计运行时间（秒），用于水面等循环动画。</summary>
    private float _elapsed;

    /// <summary>移动指令落点白框的持续时间（秒）：闪烁几下后淡出，给玩家“指令已收到”的反馈。</summary>
    private const float MoveFlashSeconds = 0.6f;
    private float _moveFlashLeft;
    private float _moveFlashX;
    private float _moveFlashY;

    /// <summary>闪框是否按 2×2 小格画（步兵移动指令专用）。</summary>
    private bool _moveFlashSmallCell;

    /// <summary>游戏内光源：昼夜环境光 + 每帧重建的临时点光源（炮口、爆炸、燃烧点）。</summary>
    private readonly LightField _lightField = new();

    /// <summary>抓帧时锁定某个时段（0~24 小时）；null 表示按运行时间自动循环。</summary>
    private readonly float? _fixedHour;

    // 抓帧模式：渲染到指定帧后存图并退出，窗口始终留在最底层
    private readonly string? _shotPath;
    private readonly int _shotFrame;
    private int _frames;

    // 坠机演示抓帧：一架飞机在画面中心起飞后被打下来，逐帧写 BMP 供合成 GIF
    private readonly string? _crashShotDirectory;
    private readonly int _crashDemoMode;
    private readonly string? _crashModelFolder;
    private readonly string _crashType;
    private Unit? _crashDemoPlane;
    private float _crashDemoTime;
    private int _crashDemoShotIndex;
    private bool _crashDemoKilled;

    // 外壳：启动先显示主菜单，再进入“测试模式”（现有红警地图）或“征服模式”（六边形战棋）
    private readonly string _launchMode;
    private GameMode _mode = GameMode.MainMenu;
    private MainMenuScene? _menu;
    private ConquestScene? _conquest;
    private bool _testAssetsLoaded;

    /// <summary>当前这一局使用的原版地图；null 表示内置沙盘。</summary>
    private MapFile? _map;

    /// <summary>素材加载时用的地图，换了地图就要整体重载地形与布景。</summary>
    private MapFile? _loadedMap;

    /// <summary>地图上真实存在的格；菱形之外的四角为 false，小地图据此压暗。</summary>
    private bool[]? _mapCells;

    /// <summary>
    /// 逐格的原始地形高度等级（原版 IsoMapPack5 的 Level，1 级等于半格高）。
    /// 崖壁、斜坡与台地都记在这一层里。没有高度表时按平地处理。
    /// </summary>
    private byte[]? _tileLevel;
#if NEX_BETA
    private byte[]? _rampTypes;
    private CliffRamp[] _mapRamps=[];
#endif

    /// <summary>整张地图的最高高度等级；雾霾按它把绝对高度换算成浓淡。</summary>
    private int _maxTileLevel;

    /// <summary>地图地形烘焙用的瓦片目录，标记地形与烘焙共用同一份。</summary>
    private TileSetCatalog? _mapTileCatalog;

    /// <summary>地图剧场没有素材、退回了温带：此时瓦片号含义对不上，只求能看清地面。</summary>
    private bool _theaterFallback;

    /// <summary>在地图选择界面点「开始」后暂存的地图，进入对局时读取。</summary>
    private MapEntry? _pendingMap;

    /// <summary>地图目录：首次打开选择界面时扫描，之后复用。</summary>
    private MapCatalog? _mapCatalog;

    /// <summary>遭遇战大厅 / 战役选择界面；同一时间只存在一个。</summary>
    private MapSelectScene? _mapSelect;

    /// <summary>命令行 --map 指定的遭遇战地图序号（1 起）；0 表示用内置沙盘。</summary>
    private readonly int _mapOrdinal;

    /// <summary>--map 是否从战役地图列表里取。</summary>
    private readonly bool _campaignMap;

    /// <summary>调试：开局把全图标成已探索，方便截图核对地图配置。</summary>
    private readonly bool _revealMap;

#if NEX_BETA
    /// <summary>
    /// 性能测试场：不摆建筑、树石与水面，只留一片平地给双方压测部队对冲。
    /// 由主菜单「性能测试」或 <c>--mode perf</c> 打开，α 版恒为 false。
    /// </summary>
    private bool _flatPerf;

    /// <summary>
    /// 性能测试场的最小边长。压测规模越大，平地按 <see cref="PerfMapSizeFor"/> 自动放大；
    /// 规模很小时保底这一块场地，镜头里才看得出两军对冲。
    /// </summary>
    private const int FlatPerfMapSize = 96;
#else
    private const bool _flatPerf = false;
#endif

    /// <summary>
    /// 综合试验场：生态地图、不设电脑对手、地图全亮、不自动切天气，
    /// 屏幕左上角一排按钮手动切换各种天气。
    /// </summary>
    private bool _weatherLab;

    /// <summary>当前世界载入时是不是综合试验场，用于在实验室与普通对局之间重开世界。</summary>
    private bool _loadedWeatherLab;
    private float _zoomBeforeWeatherLab = 1f;

    /// <summary>遭遇战是否已经分出胜负：一旦为 true，战场冻结并显示结算横幅。</summary>
    private bool _matchOver;
#if NEX_BETA
    private float _victoryClock;
    private float PoseClock=>_world.MatchSeconds+(_matchOver?Math.Max(0,_elapsed-_victoryClock):0);
#endif

    /// <summary>本局战报写到的文件路径；还没写或写失败时为 null，结算画面据此提示。</summary>
    private string? _battleReportPath;

    /// <summary>
    /// 玩家阵营：主菜单选择（β 版可选苏军），决定建造栏内容与开局阵容。
    /// 建造栏每次取条目都按它过滤，科技树前置仍由世界里的建筑决定。
    /// </summary>
    private Faction _playerFaction = Faction.Allied;

    /// <summary>电脑对手的难度：进对局时从主菜单读入，菜单返回时再写回。</summary>
    private AiDifficulty _difficulty = AiDifficulty.Normal;

    // 框选：记录按下点，拖动超过阈值才算框选，否则按单击处理
    private const float DragThreshold = 6f;
    private bool _boxSelecting;
    private float _boxStartX;
    private float _boxStartY;

    // 按下点落在单位/建筑上时先不选中：松开且没拖动才算单击，拖动则改为框选
    private Unit? _boxStartUnit;
    private Structure? _boxStartStructure;

    // 连续下达攻击 / 移动指令时，两次点击之间鼠标的轻微位移不该被当成拖框
    private const float OrderClickBoxLockSeconds = 0.35f;
    private float _lastOrderSeconds = float.NegativeInfinity;
    private bool _boxLocked;

#if !NEX_BETA
    // 旧版在已有选择时不允许重新拖框。
    private bool _boxBlockedBySelection;
#endif

#if !NEX_BETA
    private readonly bool[] _groupKeyHeld = new bool[10];
#endif

    // 双击识别窗口：在这个时间内再点同一个单位或同一个编队键，就算双击
    private const float DoubleClickSeconds = 0.4f;
    private Unit? _lastClickUnit;
    private float _lastClickSeconds = -999f;
#if NEX_BETA
    private Structure? _lastSiteClick;
    private float _lastSiteTime;
#endif
    private int _lastGroupKey;
    private float _lastGroupSeconds = -999f;

    // 选兵面板里双击图标：把当前选择收窄成被点的那一个单位
    private Unit? _lastPanelClickUnit;
    private float _lastPanelClickSeconds = -999f;

    public Ra2Game(string? shotPath = null, int shotFrame = 0, bool stayBehind = false, float? fixedHour = null,
        string? launchMode = null, string? faction = null, string? difficulty = null, int mapOrdinal = 0,
        bool campaignMap = false, bool revealMap = false, string? weather = null,
        string? crashShotDirectory = null, int crashDemoMode = 0, string? crashModelFolder = null, string? crashType = null)
        : base(BuildChannel.DisplayName, crashShotDirectory == null ? 1920 : 1280, crashShotDirectory == null ? 1080 : 720, stayBehind)
    {
        _shotPath = shotPath;
        _shotFrame = shotFrame;
        _fixedHour = fixedHour;
#if NEX_BETA
        ResetLabTime();
#endif
        _crashShotDirectory = crashShotDirectory;
        _crashDemoMode = crashDemoMode;
        _crashType = crashType ?? ProductCatalog.IntruderType;
        _crashModelFolder = crashShotDirectory == null ? null : crashModelFolder;
        _playerFaction = ParseFaction(faction);
        _difficulty = ParseDifficulty(difficulty);
        _mapOrdinal = mapOrdinal;
        _campaignMap = campaignMap;
        _revealMap = revealMap;
#if NEX_BETA
        _launchWeather = weather;
        // 落点探针：天气层靠它把雨滴落点分成「水面起涟漪」与「地面溅水花」
        _weatherOverlay.WaterProbe = IsWaterAtScreen;
#endif

        // 抓帧默认跑测试模式，保持原来的截图命令行为不变；
        // 显式写 --mode menu 时仍按主菜单渲染。
        var requestedMode = string.IsNullOrEmpty(launchMode) ? null : launchMode.ToLowerInvariant();
#if NEX_BETA
        // 旧抓帧命令和现有启动脚本继续定位同一张地图。
        if (requestedMode == "weatherlab") requestedMode = "provingground";
#endif
        _launchMode = requestedMode
            ?? (crashShotDirectory is not null ? "crashtest" : _shotPath is not null ? "test" : "menu");
    }

    /// <summary>命令行 --faction 参数：β 版认识 soviet，其余情况一律按盟军。</summary>
    private static Faction ParseFaction(string? name)
    {
#if NEX_BETA
        return string.Equals(name, "soviet", StringComparison.OrdinalIgnoreCase)
            ? Faction.Soviet
            : Faction.Allied;
#else
        _ = name;
        return Faction.Allied;
#endif
    }

    /// <summary>结算横幅与 HUD 用的难度名。</summary>
    private string DifficultyLabel => _difficulty switch
    {
        AiDifficulty.Easy => "简单",
        AiDifficulty.Hard => "困难",
#if NEX_BETA
        AiDifficulty.Nightmare => "噩梦",
        _ => "中等",
#else
        _ => "普通",
#endif
    };

    /// <summary>结算横幅与战报里用的玩家阵营名。</summary>
    private string FactionLabel => _playerFaction == Faction.Soviet ? "苏军" : "盟军";

    /// <summary>命令行 --difficulty 参数：easy / normal / hard / nightmare（Beta）。</summary>
    private static AiDifficulty ParseDifficulty(string? name)
        => name?.ToLowerInvariant() switch
        {
            "easy" => AiDifficulty.Easy,
            "hard" => AiDifficulty.Hard,
#if NEX_BETA
            "nightmare" => AiDifficulty.Nightmare,
#endif
            _ => AiDifficulty.Normal,
        };

#if NEX_BETA
    /// <summary>命令行 --weather 兼容旧拼写。未识别名称按晴天处理。</summary>
    private static (WeatherType Type, float Intensity) ParseWeather(string? name)
        => name?.Trim().ToLowerInvariant() switch
        {
            "wind" or "windy" => (WeatherType.Wind, 0.85f),
            "drizzle" or "lightrain" => (WeatherType.LightRain, 0.8f),
            "rain" or "rainy" => (WeatherType.Rain, 0.85f),
            "heavyrain" or "heavy" => (WeatherType.HeavyRain, 0.95f),
            "rainstorm" or "downpour" => (WeatherType.Rainstorm, 1f),
            "lightsnow" or "flurries" => (WeatherType.LightSnow, 0.8f),
            "snow" or "snowy" => (WeatherType.Snow, 0.85f),
            "heavysnow" => (WeatherType.HeavySnow, 0.95f),
            "blizzard" => (WeatherType.Blizzard, 1f),
            "storm" or "tempest" or "typhoon" or "hurricane" => (WeatherType.Storm, 1f),
            "sandstorm" or "dust" => (WeatherType.Sandstorm, 1f),
            "heat" or "hot" => (WeatherType.Heat, 1f),
            "smog" or "haze" => (WeatherType.Smog, 0.85f),
            "aurora" or "geomagnetic" or "极光" => (WeatherType.Aurora, 1f),
            "tornado" or "龙卷风" => (WeatherType.Tornado, 1f),
            "dustdevil" or "dust-devil" or "尘卷风" => (WeatherType.DustDevil, 1f),
            "firewhirl" or "firetornado" or "火龙卷" => (WeatherType.FireWhirl, 1f),
            "waterspout" or "seatornado" or "海龙卷" => (WeatherType.Waterspout, 1f),
            "emstorm" or "electromagneticstorm" or "电磁风暴" => (WeatherType.ElectromagneticStorm, 1f),
            "hail" or "hailstorm" => (WeatherType.Hail, 1f),
            "acidrain" or "acid" => (WeatherType.AcidRain, 0.9f),
            _ => (WeatherType.Clear, 0f),
        };

    /// <summary>把命令行天气落到当前世界上；抓帧直接从满强度开始，不用等淡入。</summary>
    private void ApplyRequestedWeather()
    {
        var request=PreviewWeather(_weatherOption);
        _world.SetWeather(request);
        _world.SnapWeather();
        var sky=_world.Weather;
        _checkWeatherSurface = sky.ColumnType!=WeatherType.Clear;
        _focusVortex = _weatherLab && WeatherEvents.Find(sky.ColumnType) is {Vortex:true,FocusInLab:true};
        _sea.SnapToTarget(sky.Type,sky.Intensity);
    }

    /// <summary>把天气色调乘进昼夜环境光：雨雪偏冷，暴风雨最暗，晴天原样返回。</summary>
    private static (float R, float G, float B) WeatherAmbient(
        (float R, float G, float B) ambient, WeatherState weather)
    {
        if (!weather.IsActive)
            return ambient;

        var (r, g, b) = weather.Type switch
        {
            WeatherType.Wind => (0.94f, 0.90f, 0.79f),
            WeatherType.LightRain => (0.93f, 0.95f, 0.99f),
            WeatherType.Rain => (0.80f, 0.85f, 0.93f),
            WeatherType.HeavyRain => (0.66f, 0.71f, 0.82f),
            WeatherType.Rainstorm => (0.50f, 0.54f, 0.66f),
            WeatherType.LightSnow => (0.93f, 0.95f, 0.99f),
            WeatherType.Snow => (0.88f, 0.92f, 0.98f),
            WeatherType.HeavySnow => (0.82f, 0.86f, 0.94f),
            WeatherType.Blizzard => (0.72f, 0.77f, 0.88f),
            WeatherType.Storm => (0.50f, 0.54f, 0.66f),
            WeatherType.Sandstorm => (0.78f, 0.67f, 0.52f),
            // 极热：阳光被晒得发白偏黄，整体提亮
            WeatherType.Heat => (1.06f, 1.01f, 0.91f),
            WeatherType.Smog => (0.88f, 0.87f, 0.80f),
            // 极光：极夜的青绿冷光，整体压暗偏青
            WeatherType.Aurora => (.67f, .78f, .92f),
            WeatherType.Tornado => (.58f, .64f, .66f),
            WeatherType.DustDevil => (.99f, .95f, .85f),
            WeatherType.FireWhirl => (.86f, .68f, .56f),
            WeatherType.Waterspout => (.68f, .79f, .85f),
            WeatherType.ElectromagneticStorm => (.49f, .51f, .73f),
            // 冰雹：冷白的阴天光，比雪更灰更硬
            WeatherType.Hail => (0.84f, 0.87f, 0.93f),
            // 酸雨：病态的黄绿腐蚀光，绿色压过一切
            WeatherType.AcidRain => (0.79f, 0.86f, 0.72f),
            _ => (1f, 1f, 1f),
        };

        var t = weather.Intensity;
        return (ambient.R * (1f + (r - 1f) * t),
            ambient.G * (1f + (g - 1f) * t),
            ambient.B * (1f + (b - 1f) * t));
    }

    // Automatic regional scheduling is advanced by AdvanceBattle at a fixed simulation step.
#endif

    protected override void Load()
    {
#if NEX_BETA
        try { LoadInitialScene(); }
        catch (OperationCanceledException) when (!Window.IsRunning) { }
    }

    private void LoadInitialScene()
    {
        RefreshGraphicsSettings();
#endif
        // 启动先显示主菜单；测试模式需要的原版素材在真正进入时再加载，
        // 这样没有 RA2_DIR 也能先看到菜单、进入征服模式。
#if NEX_BETA
        if (_launchMode=="frontiersetup")
        {
            _menu=new MainMenuScene();
            _menu.OpenFrontierSetup(_shotPath==null);
            _mode=GameMode.MainMenu;
            return;
        }
        if (_launchMode is "settings" or "hotkeys")
        {
            _menu = new MainMenuScene();
            _menu.OpenSettings();
            if(_launchMode=="hotkeys") CommandSettings.Editor=new KeyboardEditor(Bindings);
            _mode = GameMode.MainMenu;
            return;
        }
        if (_launchMode=="media" && Ra2AssetLibrary.FindGameDirectory() is {} assets)
        {
            _menu=new MainMenuScene();
            _mode=GameMode.MainMenu;
            _mediaBrowser=new MediaBrowser(assets,Environment.GetEnvironmentVariable("NEX_MEDIA_FILTER") ?? "");
            return;
        }
#endif
        switch (_launchMode)
        {
#if NEX_BETA
            case "frontier":
                _mapSize=FrontierMap.Width;
                _world=new GameWorld(_mapSize,_mapSize);
                InFrontier=true;
                LoadTestAssets(volcanic:_startFrontierVolcano);
                _mode=GameMode.Test;
                StartStudio();
                break;
            case "volcanic":
            case "volcanicdrill":
                _coastPreview=_launchMode=="volcanic";
                _mapSize=VolcanicTerrain.Width;
                _world=new GameWorld(_mapSize,_mapSize);
                LoadTestAssets(volcanic:true);
                FocusVolcanic();
                _mode=GameMode.Test;
                break;
            case "citygallery":
                _coastPreview=true;
                _mapSize=2*GallerySize-1;
                _world=new GameWorld(_mapSize,_mapSize);
                LoadTestAssets();
                FocusGallery();
                _mode=GameMode.Test;
                break;
            case "lunar":
                _mapSize = LunarLabMap.Width;
                _world = new GameWorld(_mapSize, _mapSize);
                LoadTestAssets(lunarLab: true);
                StartDrive();
                FocusLunar(_mapOrdinal);
                _mode = GameMode.Test;
                break;

            // 开发版建筑检查场，沿用沙盘逻辑，镜头对准现有基地。
            case "skills":
            case "buildings":
                _mapSize = DefaultMapSize;
                _world = new GameWorld(_mapSize, _mapSize);
                LoadTestAssets();
                _zoom = Math.Clamp(SidebarLeft / 970f, 1f, 2f);
                if (_launchMode == "skills")
                {
                    foreach (var factory in _world.Structures)
                        if (factory.Owner == PlayerOwner && BuildingCatalog.FactoryKind(factory.Type) == BuildingCatalog.Barracks)
                        {
                            _world.SelectStructure(factory);
                            break;
                        }
                }
                var basePoint = TileToScreen(25f,21f);
                _cameraX += basePoint.X - SidebarLeft / 2f;
                _cameraY += basePoint.Y - Height * .49f;
                _mode = GameMode.Test;
                break;
            case "strand":
            case "pond":
                goto case "test";
            case "coral":
            case "seagrass":
            case "trench":
            case "urban":
            case "riverbank":
            case "coast":
                _coastPreview = true;
                goto case "test";
#endif
            case "test":
#if NEX_BETA
                // 旧测试图的无地图入口改为综合试验场，指定的原版地图仍可单独抓帧。
                if (!_coastPreview && _mapOrdinal <= 0)
                    goto case "provingground";
#endif
                ResolveMapOption();
                _map = _pendingMap?.Map;
                _mapSize = _map is null ? DefaultMapSize : _map.Width + _map.Height - 1;
                _world = new GameWorld(_mapSize, _mapSize);
                LoadTestAssets();
#if NEX_BETA
                if (_coastPreview) FocusCoast();
                else if (_launchMode=="strand") StartLandingDrill();
                else if (_launchMode=="pond") StartPondDrill();
                else SpawnStressArmyIfRequested();
#endif
                _mode = GameMode.Test;
                break;

#if NEX_BETA
            case "perf":
                // 性能测试场：纯平地 + 双方压测部队，跑帧率用
                _flatPerf = true;
                _map = null;
                _mapSize = PerfMapSizeFor(StressPerSideRequested());
                _world = new GameWorld(_mapSize, _mapSize);
                LoadTestAssets();
                SpawnStressArmyIfRequested();
                _mode = GameMode.Test;
                break;

            case "worldmap":
                _worldMap=true;
                goto case "provingground";
            case "provingground":
                _labStartSite = (uint)_mapOrdinal < (_worldMap?WorldSites.Length:WeatherLabMap.Sites.Count) ? _mapOrdinal : 0;
                _weatherLab = true;
                _mapSize = _worldMap ? EarthMap.Width : WeatherLabMap.WorldSize;
                _world = new GameWorld(_mapSize, _mapSize);
                LoadTestAssets(weatherOcean: _launchMode=="provingground");
                _mode = GameMode.Test;
                break;

            case "motionlab":
            case "wakelab":
            case "fleetlab":
                // 动作抓帧仍使用固定坐标的小沙盘。
                _flatPerf = false;
                _weatherLab = true;
                _map = null;
                _mapSize = DefaultMapSize;
                _world = new GameWorld(_mapSize, _mapSize);
                LoadTestAssets();
                _mode = GameMode.Test;
                break;

            case "crashtest":
                // 坠机演示：纯平地、不摆建筑与敌军，只放一架飞机供逐帧抓图
                _flatPerf = true;
                _map = null;
                _mapSize = DefaultMapSize;
                // 镜头拉近并跟着飞机走：翻滚与压机头这些小姿态要放大才看得出来
                _zoom = 1.8f;
                _world = new GameWorld(_mapSize, _mapSize);
                LoadTestAssets();
                _mode = GameMode.Test;
                break;
#endif

            case "lobby":
            case "skirmish":
                _menu = new MainMenuScene();
                _mode = GameMode.MainMenu;
                EnterMapSelect(MapSelectMode.Skirmish);
                break;

            case "campaign":
                _menu = new MainMenuScene();
                _mode = GameMode.MainMenu;
                EnterMapSelect(MapSelectMode.Campaign);
                break;

            default:
                _menu = new MainMenuScene();
                _mode = GameMode.MainMenu;
                break;
        }
    }

    /// <summary>测试模式：加载原版 ra2.mix 里的地形、单位与建筑美术。</summary>
    private void LoadTestAssets(bool lunarLab = false, bool weatherOcean = false, bool volcanic = false)
    {
#if NEX_BETA
        _performance.StartLoad();
#endif
        if (_testAssetsLoaded)
            return;
#if NEX_BETA
        if(_pendingMap?.Mission is {} mission)
            _playerFaction=mission.Scenario.StartsWith('S')?Faction.Soviet:Faction.Allied;
        PlantingMap? wildlifeGround = null;
        bool? gyreMap = null;
        GraphicsQuality.BeginScene(Width, Height);
        var battleLayout=_pendingMap?.Volcano;
        var layout=battleLayout ?? (InFrontier && volcanic ? _frontierSession?.Volcano ?? FrontierVolcano.Load() : null);
        if(InFrontier || battleLayout!=null)volcanic=layout!=null;
        bool volcanoDemo=volcanic && battleLayout==null;
        string mapTitle = battleLayout!=null ? FrontierVolcano.Name :
            layout!=null ? FrontierMap.DisplayName+" · "+FrontierVolcano.Name :
            InFrontier ? FrontierMap.DisplayName : _worldMap ? "世界地图" :
            _weatherLab && _labStartSite>=0 ? WeatherLabMap.DisplayName :
            _pendingMap?.Label ?? (_launchMode switch
            {
                "lunar" => "月面试验场",
                "volcanic" or "volcanicdrill" => "熔火断岸",
                "citygallery" => "城市展区",
                _ => _flatPerf ? "性能测试" : "作战准备"
            });
        _briefingTitle = mapTitle;
        var loading=new MapLoading(Window,Renderer,mapTitle);
        loading.Show(MapLoadStep.Archives);
        if (weatherOcean) Renderer.StartSeafloor();
#endif

        // 地形、矿石、建筑与单位美术全部直接来自原版 ra2.mix：
        // 自研 MIX / TMP / SHP / PAL 解析，无任何第三方工具参与
        var gameDirectory = Ra2AssetLibrary.FindGameDirectory()
            ?? throw new DirectoryNotFoundException("未找到原版 ra2.mix，请设置环境变量 RA2_DIR 指向游戏目录");

        using (var library = Ra2AssetLibrary.Open(gameDirectory))
        {
#if NEX_BETA
            CheckGroundSource(gameDirectory);
#endif
            // 单位数值先落地，后面的布景才会按规则里的耐久、速度、武器生成单位
#if NEX_BETA
            var artRules = new SkirmishArtRules();
            _wildlifeShadowStrength=3.45f;
            _frontierRules = new();
            _mountainFlight = new();
            BindVolcanoTuning();
            LoadRules(library,sections=>
            {
                artRules.Merge(sections);
                _mountainFlight = _mountainFlight.Apply(sections);
                if (sections.TryGetValue("WildlifeShadows",out var wildlife) &&
                    wildlife.TryGetValue("StrengthPct",out var strength) && int.TryParse(strength,out int percent))
                    _wildlifeShadowStrength=Math.Clamp(percent,0,350)/100f;
                if (InFrontier || layout!=null) _frontierRules=_frontierRules.Apply(sections);
            });
            _world.Experience = PlayerExperience.Active;
            ScenePalette.Begin();
            // Resolve preview weather after the simulation terrain and climate map exist.
            if(layout!=null)_frontierRules=_frontierRules.Apply(layout.Sections);
            if(_frontierSession is {} form)
            {
                if(form.Action==MenuAction.OpenFrontier)
                {
                    var selection=UnitRules.ParseSections(form.Overrides());
                    _frontierRules=_frontierRules.Apply(selection);
                    artRules.Merge(selection);
                }
                else _frontierRules=form.Selection();
                if(form.Action==MenuAction.OpenProvingGround)
                {
                    _labClock.Reset(_frontierRules.LabHour);
                    if(!_frontierRules.LockHour)_labClock.Toggle();
                    _labHidden=_frontierRules.HideWeatherPanel;
                }
            }
            MatchArt = layout!=null ? new SkirmishArtProfile() :
                InFrontier ? artRules.Resolve("tem","Frontier",_frontierRules.Seed) : artRules.Resolve(!_weatherLab && !lunarLab && !_flatPerf && !_coastPreview &&
                _pendingMap != null && ReferenceEquals(_map,_pendingMap.Map) ? _pendingMap : null);
            // 地表素材回退不改变该地图的航行分区或声呐。
            var oceanBands = MatchArt.Bands;
#else
            LoadRules(library);
#endif

            // 美术规则决定每个类型实际用哪份 VXL/HVA（例如矿车是 cmin.vxl）
            LoadArtRules(library);
#if NEX_BETA
            loading.Show(MapLoadStep.Audio);
            // 音效库自己打开 language.mix 里的 audio.bag，句柄不随这个 using 释放；
            // 没有音效素材时返回 null，后面所有播放调用都静默跳过
            StopBattleAudio();
            StopWeatherBeds();
            _sound?.Dispose();
            _sound = _crashShotDirectory == null
                ? SoundBank.Create(library, gameDirectory) : null;
            _sound?.LoadAnnouncer(_playerFaction == Faction.Soviet);
            if(_sound is {IsAudible:true})_navalAudio.Register(_sound.RegisterClips);
            _mediaRules = new MediaRules(library.Media);
            Console.WriteLine(_sound is null
                ? "音效：未找到可用的音效包（audio.bag / audio.idx），全程静默"
                : $"音效：{_sound.SoundCount} 条采样 / {_sound.EventCount} 个事件{(_sound.IsAudible ? string.Empty : "（无音频设备，静默）")}");
#endif

#if NEX_BETA
            loading.Show(MapLoadStep.Map);
            if (volcanic)
            {
                var rules=layout?.Material(VolcanicRules.Loaded)??VolcanicView(VolcanicRules.Loaded,_coastPreview?_mapOrdinal:0);
                _volcanic=new VolcanicTerrain(rules,GraphicsQuality.Active,layout,_frontierRules);
                if(_coastPreview && _mapOrdinal is 8 or 9 && _volcanic.Rules.Flow>0)_volcanic.Activity.Preview();
                _map=_volcanic.Map;
            }
            if (_launchMode=="citygallery")
                _map=GalleryMap(GroundCatalog(TheaterProfile.Urban,library)
                    ?? throw new InvalidDataException("缺少城市剧场"));
            if (lunarLab)
            {
                var lunar = GroundCatalog(TheaterProfile.Lunar, library);
                if (lunar?.Extension != ".lun")
                    throw new InvalidDataException("缺少原版月球剧场");
                _map = LunarLabMap.Generate(lunar);
            }
            if (InFrontier && !volcanic || _weatherLab && _labStartSite >= 0)
            {
                SetTerrainZones(TheaterProfile.Desert, TheaterProfile.Temperate, TheaterProfile.Snow);
                LoadZoneAssets(library, library.LoadPalette("isotem.pal")
                    ?? throw new InvalidDataException("缺少温带地形调色板"));
                TileSetCatalog ZoneCatalog(int zone) => _zoneCatalogs[zone]
                    ?? throw new InvalidDataException($"缺少{_zoneTheaters[zone].Name}瓦片表");
                _earth = _worldMap ? new EarthMap() : null;
                _map = InFrontier ? GenerateFrontier() : _earth==null
                    ? WeatherLabMap.Generate(ZoneCatalog(ZoneDesert),ZoneCatalog(ZoneTemperate),ZoneCatalog(ZoneSnow),out _labCorners,_plateaus)
                    : _earth.Generate(ZoneCatalog(ZoneDesert),ZoneCatalog(ZoneTemperate),ZoneCatalog(ZoneSnow),out _labCorners,_plateaus);
            }
#endif
            // 地图自带的 Theater 决定瓦片扩展名、地形调色板与装饰物素材
            _theater = _map is null
                ? TheaterProfile.FromEnvironment()
                : TheaterProfile.FromMap(_map.Theater);

            // 布景只依赖世界逻辑；地形烘焙要先知道哪些格子是水域与岩地，所以布景放在地形之前。
            // 原版地图先按瓦片把地形标记好，基地车才知道该落在哪块空地上
            if (_map is not null)
            {
                MarkMapTerrain(library);
#if NEX_BETA
                RestoreBridges(library);
                if (battleLayout!=null) PrepareFrontierRanges();
                if (InFrontier) PopulateFrontier();
                else if (lunarLab || volcanoDemo || _launchMode=="citygallery") _world.PlayerFaction = _playerFaction;
                else if (_earth!=null) _earth.Populate(_world,_playerFaction,_labCorners!);
                else if (_weatherLab)
                {
                    if(_frontierSession?.Action==MenuAction.OpenProvingGround)
                    {
                        var lab=_frontierRules;
                        FrontierMap.ApplyBattleRules(_world,lab);
                        _world.AddCredits(PlayerOwner,lab.Credits-_world.Credits,GameWorld.LedgerEntry.Opening);
                        WeatherLabMap.Populate(_world,_playerFaction,lab.Base,lab.Tanks,lab.Fleet);
                    }
                    else WeatherLabMap.Populate(_world,_playerFaction);
                    if(HasRanges)PrepareRanges();
                }
                else if (_pendingMap?.Mission is {} operation) BuildCampaign(operation);
                else
#endif
                    MapScenario.Build(_world, _map, _playerFaction, skirmish: _pendingMap is { Campaign: false });
            }
#if NEX_BETA
            else if (_flatPerf && _frontierSession?.Action==MenuAction.OpenPerfTest)
            {
                _world.PlayerFaction=_playerFaction;
                _world.Fog.FullVisibility=_frontierRules.Reveal;
                if(_frontierRules.ExploreMap)_world.Fog.RevealAll();
            }
            else if (!_flatPerf)
            {
                // 性能测试场不摆基地车：纯平地只放双方压测部队
                Scenario.Build(_world, _playerFaction);

                // 综合试验场默认不设对手：敌方单位与建筑都不进场，免得开火、残骸与弹道干扰观察
                if (_weatherLab)
                {
                    _world.ClearUnits(Scenario.EnemyOwner);
                    _world.ClearStructures(Scenario.EnemyOwner);

                    // 使用沙盘海军测试湖的现有舰艇，驱逐舰的反潜子机由世界自动生成。
                    Unit? carrier = null;
                    foreach (var ship in _world.Units)
                    {
                        // 把前后两艘护航舰错开，避免遮住甲板。
                        if (ship.Type == ProductCatalog.AegisType)
                            ship.SetPosition(50.5f, 28.5f);
                        else if (ship.Type == ProductCatalog.SubmarineType)
                            ship.SetPosition(60.5f, 27.5f);
                        else if (GameWorld.IsCarrier(ship))
                            carrier = ship;
                    }
                    if (carrier is not null)
                    {
                        _world.SpawnParkedAircraft(ProductCatalog.CarrierIntruderType, carrier);
                        _world.SpawnParkedAircraft(ProductCatalog.CarrierBlackEagleType, carrier);
                    }
                }
            }
#else
            else
            {
                Scenario.Build(_world, _playerFaction);
            }
#endif

            // 大图已在生成时装入三套剧场；动作演示仍使用固定沙盘。
            if (_weatherLab && _map is null)
            {
                _theater = TheaterProfile.Temperate;
                SetTerrainZones(TheaterProfile.Desert, TheaterProfile.Temperate, TheaterProfile.Snow);
            }
            else if (!MixedGround)
            {
                SetTerrainZones(_theater, _theater, _theater);
            }

#if NEX_BETA
            if (_campaign==null && !_flatPerf && !MixedGround && !lunarLab && !volcanoDemo)
            {
                // 电脑对手：布景里的敌方基地车由它展开，之后自己补科技链、生产部队并发动进攻
                _world.EnemyAi = new SkirmishAi(_world, Scenario.EnemyOwner,
                    _playerFaction == Faction.Soviet ? Faction.Allied : Faction.Soviet, _difficulty);

                // 遭遇战要判胜负：建筑与基地车都被拔掉的一方出局
                _world.TrackOutcome = true;
            }
#else
            // 电脑对手：布景里的敌方基地车由它展开，之后自己补科技链、生产部队并发动进攻
            _world.EnemyAi = new SkirmishAi(_world, Scenario.EnemyOwner,
                _playerFaction == Faction.Soviet ? Faction.Allied : Faction.Soviet, _difficulty);

            // 遭遇战要判胜负：建筑与基地车都被拔掉的一方出局
            _world.TrackOutcome = true;
#endif

            if (_map is null)
            {
                // 基地北侧挖一片湖：海军船坞要贴着基地建在水上，登陆艇也才有活动水域
                // （性能测试场是纯平地，不挖水也不摆建筑）
                if (!_flatPerf)
                {
                    CarveWater();

                    // 沙盘：开局就把全部建筑摆好，方便一次看全所有建筑美术与动画
                    PlaceAllBuildings();
                }
            }

#if NEX_BETA
            loading.Show(MapLoadStep.Materials);
#endif
            var terrainPalette = library.LoadPalette(_theater.IsoPalette)
                ?? library.LoadPalette("isotem.pal")
                ?? throw new InvalidDataException($"ra2.mix 中找不到 {_theater.IsoPalette}");

            // 每块地形各自的瓦片表与调色板：综合试验场是沙漠 / 温带 / 雪地三套
            if (!MixedGround || _map is null) LoadZoneAssets(library, terrainPalette);
#if NEX_BETA
            ReleaseGround();
            if (_map is null || MixedGround)
            {
                for (int zone = 0; zone < ZoneCount; zone++)
                    if ((MixedGround || zone == ZoneTemperate) && _zoneCatalogs[zone]?.Extension == _zoneTheaters[zone].Extension)
                        _groundPacks[zone] = GroundPack(_zoneTheaters[zone], _zoneCatalogs[zone], library);
                _temperatePack = _groundPacks[ZoneTemperate];
            }
            else if (!volcanic && !_theaterFallback && _mapTileCatalog?.Extension == _theater.Extension)
                _temperatePack = GroundPack(_theater, _mapTileCatalog, library);
#endif

#if NEX_BETA
            BeginLandscape();
            if (_theaterFallback || _mapTileCatalog?.Extension != "." + MatchArt.Climate)
                MatchArt = new();
            _matchLandscape = RemasterSkirmish ? new SkirmishLandscape(_map!,_world,MatchArt)
            {
                VolcanicSoil=InFrontier ? new AshSoil(GraphicsQuality.Active,_frontierRules.Seed) : null
            } : null;
            if (!volcanic) PreparePlanting();
#endif
            // 树与石头要在整张地形烘完之后叠上去，所以素材先于地形载入；
            // 原版地图的树木已经烘在瓦片里，不再程序化撒点
            if ((_map is null || MixedGround) && !_flatPerf)
            {
                LoadDecorations(library);

                // 树木/碎石占格：这一格对普通单位不可通行，轻型载具只能绕行
                MarkDecorationCells();
                if (_map is not null) CollectDecorations();
            }

            // 弹坑与焦痕是运行时才贴到地面上的印记，同样在此之前把 SHP 资料读好
            LoadSmudges(library, terrainPalette);
#if NEX_BETA
            LoadWaterBursts();
#endif

            // 炮口、命中与爆炸全是原版动画 SHP，用动画调色板（anim.pal）上色
            LoadCombatAnimations(library);
#if NEX_BETA
            loading.Show(MapLoadStep.Projection);
#endif

            // 整张地形按原版瓦片拼贴烘成一张大纹理：沙盘逐格取变体，
            // 原版地图直接按 [IsoMapPack5] 的瓦片与层级拼贴；运行时地形只需贴一次
            _terrain = _map is null
                ? BuildTerrainTexture(library, terrainPalette)
                : BuildMapTerrainTexture(library, terrainPalette);

#if NEX_BETA
            loading.Show(MapLoadStep.Coast);
            bool mapInland = CanMapInland() && _waterCells.Length>0;
            bool paintOcean = _waterCells.Length>0 && _theater!=TheaterProfile.Lunar &&
                OceanOptics.Config is { Stage: >0, LagoonLight: >0 };
            if (mapInland || paintOcean) Renderer.StartInland();
            if (_waterCells.Length > 0) _oceanMesh.PreparePatterns(
                weatherOcean && _weatherLab && !_worldMap || mapInland,paintOcean);
            LoadPresetMarks();
            wildlifeGround = RemasterSkirmish ? _planting : null;
            if (!mapInland) PlantGroundCover();
            if (!mapInland || !CityWater) PrepareFirstGroundView();
            bool provingGround=_weatherLab && _labStartSite>=0 && !_worldMap && _earth==null;
            _waterDepth = _world.PrepareSea(_mapCells, (x,y) =>
                _shoreline != null && _shoreline.IsBeach(x,y) && _shoreline.Patch(x,y) is {} edge
                    ? edge[edge.Length/2].Distance : null,
                warm: _weatherLab || _theater==TheaterProfile.Temperate,
                warmAt: !MixedGround ? null : _earth!=null ? _earth.TemperateCoast : (x,y)=>TerrainZoneAt(x,y)==ZoneTemperate,
                trenchDistance: provingGround ? WeatherLabMap.TrenchDistance : null,
                sites: provingGround ? WeatherLabMap.DeepSites : null, bands: oceanBands);
            _oceanMesh.Floor = _waterDepth;
            InitializeRegionalWeather();
            _oceanMesh.SetWaterOptics(_temperateView?.Geography, _theater.Extension);
            if (mapInland || MapPonds && _waterCells.Length>0) StartMappedInland(mapInland);
            // A map with no flowing rivers still needs the full sea material.
            if (paintOcean && !Renderer.LabSurfaceReady) Renderer.PrepareInland();
            if (mapInland)
            {
                PlantGroundCover();
                // The first city chunk needs the same inland classification as
                // later chunks, including after a pan or a cache eviction.
                if (CityWater)
                {
                    if (_temperateView!=null) _temperateView.CityBasins=_oceanMesh.Fresh;
                    PrepareFirstGroundView();
                }
            }
            // All static scenery and shore masks must be registered before pinning VT roots.
            TemperateView.PreloadVirtualGround(_map is null || MixedGround ? _groundViews : [_temperateView],loading.Pages);
            loading.Show(MapLoadStep.Water);
            if (RemasterSkirmish && MatchArt.Ocean && _waterCells.Length > 0) StartSkirmishOcean();
            if(weatherOcean && provingGround && !TerrainPreview && !lunarLab && _map is not null)StartWeatherOcean();
            if (InFrontier)
                _frontierViews=layout!=null ? Array.ConvertAll(layout.Looks,v=>(v.Label,v.X,v.Y))
                    : FrontierMap.PrepareViews(_world,_frontierRules,(x,y)=>_oceanMesh.Fresh?.Get(x,y).Active==true);
            if(InFrontier && layout==null)SetBridgeView();
            if (_waterCells.Length>0 && !volcanic && !lunarLab && !_flatPerf)
                gyreMap=provingGround;
            _weatherOverlay.ReliefBasins=_oceanMesh.Fresh;
            _weatherOverlay.DaylightSea=_waterCells.Length>0 && !volcanic && !lunarLab &&
                _theater.Extension is (".tem" or ".des" or ".sno") && _oceanMesh.HasMarineLight
                ? _oceanMesh : null;
#else
            // 水面：water09~water13 是单格大小的 5 帧循环水纹，逐格覆盖不会有接缝。
            // water14 在这份素材包里不是水纹帧（菱形中间画着一簇水晶），
            // 混进循环会让湖面每隔两秒闪一片橙色杂点，所以不参与动画
            const int waterFrames = 5;
            _waterTiles = new Texture[ZoneCount][];
            for (var zone = 0; zone < ZoneCount; zone++)
            {
                var frames = new Texture[waterFrames];
                var zoneExtension = _zoneTheaters[zone].Extension;
                for (var i = 0; i < waterFrames; i++)
                {
                    // 个别安装缺少某种剧场的某帧水纹时退回温带那帧，湖面不会开天窗
                    var water = library.LoadTmp($"water{9 + i:D2}{zoneExtension}")
                        ?? library.LoadTmp($"water{9 + i:D2}{_theater.Extension}")
                        ?? throw new InvalidDataException($"ra2.mix 中找不到 water{9 + i:D2}{zoneExtension}");

                    frames[i] = BakeSingleTile(water, _zonePalettes[zone] ?? terrainPalette);
                }

                _waterTiles[zone] = frames;
            }
#endif

#if NEX_BETA
            loading.Show(MapLoadStep.Buildings);
#endif
            var unitPalette = library.LoadPalette(_theater.UnitPalette)
                ?? library.LoadPalette("unittem.pal")
                ?? throw new InvalidDataException($"ra2.mix 中找不到 {_theater.UnitPalette}");

            unitPalette = unitPalette.Remap(PlayerColorStart, PlayerColors);

            // SHP 名取自 art 的 Image=（[GI] 是 gi.shp、[CONS] 是 cons.shp）
            var giName = InfantryArtRules.ImageFor("gi") + ".shp";
            var giShp = library.LoadShp(giName)
                ?? throw new InvalidDataException($"ra2.mix 中找不到 {giName}");
            var consName = InfantryArtRules.ImageFor("cons") + ".shp";
            var consShp = library.LoadShp(consName)
                ?? throw new InvalidDataException($"ra2.mix 中找不到 {consName}");

            // 工程师用 engineer.shp；素材缺失时退回 cons.shp，不影响功能
            var engineerName = InfantryArtRules.ImageFor("engineer") + ".shp";
            var engineerShp = library.LoadShp(engineerName) ?? consShp;

            _giArt = new UnitArt(giShp, unitPalette);
            _consArt = new UnitArt(consShp, unitPalette);
            _engineerArt = new UnitArt(engineerShp, unitPalette);

            // 敌方沿用同一套 SHP，只替换阵营色区间
            var enemyPalette = unitPalette.Remap(PlayerColorStart, EnemyColors);
            _giArtEnemy = new UnitArt(giShp, enemyPalette);
            _consArtEnemy = new UnitArt(consShp, enemyPalette);
            _engineerArtEnemy = new UnitArt(engineerShp, enemyPalette);

#if NEX_BETA
            // 苏军/盟军步兵：按 art 的 Image= 找各自的 SHP；素材缺失时退回动员兵，不影响功能
            foreach (var extraInfantry in new[]
                     {
                         "flakt", "shk", "ivan", "deso", "terror", "boris", "lunr",
                         "adog", "ggi", "jumpjet", "spy", "ghost", "tany", "cleg",
                         "ccomand", "ptroop", "snipe", "civan", "dog",
                     })
            {
                var shpName = InfantryArtRules.ImageFor(extraInfantry) + ".shp";
                var shp = library.LoadShp(shpName) ?? consShp;
                _extraInfantryArt[extraInfantry] = new UnitArt(shp, unitPalette);
                _otherInfantry[extraInfantry] = new UnitArt(shp, enemyPalette);
            }
#endif

            LoadOreTiles(library);
#if NEX_BETA
            LoadMinerals(library);
#endif
            LoadSidebarArt(library);
            LoadCameos(library, gameDirectory);

            // 建筑美术只加载一份原始帧数据，阵营色在绘制时才替换纹理。
            // 本体按 art.ini 的 NewTheater 取通用素材（温带/城市 gg*、雪地 ga*），
            // 施工动画则用真正的剧场版本（gt* / ga* / gu*），两者字母不同
            _buildingArt[BuildingCatalog.ConstructionYard] =
                BuildingArt.ConstructionYard(library, _theater.ArtLetter, _theater.BuildupLetter);
            _buildingArt[BuildingCatalog.Refinery] =
                BuildingArt.Refinery(library, _theater.ArtLetter, _theater.BuildupLetter);
            _buildingArt[BuildingCatalog.PowerPlant] =
                BuildingArt.PowerPlant(library, _theater.ArtLetter, _theater.BuildupLetter);
            _buildingArt[BuildingCatalog.Barracks] =
                BuildingArt.Barracks(library, _theater.ArtLetter, _theater.BuildupLetter);
            _buildingArt[BuildingCatalog.WarFactory] =
                BuildingArt.WarFactory(library, _theater.ArtLetter, _theater.BuildupLetter);
            _buildingArt[BuildingCatalog.Airfield] =
                BuildingArt.Airfield(library, _theater.ArtLetter, _theater.BuildupLetter);
            _buildingArt[BuildingCatalog.BattleLab] =
                BuildingArt.BattleLab(library, _theater.ArtLetter, _theater.BuildupLetter);
            _buildingArt[BuildingCatalog.WeatherControl] =
                BuildingArt.WeatherControl(library, _theater.ArtLetter, _theater.BuildupLetter);

            // 盟军科技建筑：通用加载器拼 本体 + 可选基座 / 循环动画，素材缺失时跳过
            if (BuildingArt.TechBuilding(library, "gadept", _theater.ArtLetter, _theater.BuildupLetter,
                    bib: true, idleStem: "gadept_d") is { } depotArt)
                _buildingArt[BuildingCatalog.ServiceDepot] = depotArt;
            if (BuildingArt.TechBuilding(library, "gaorep", _theater.ArtLetter, _theater.BuildupLetter,
                    activeAnim: true, activeAnimSecondHalfDamaged: true) is { } orePurifierArt)
                _buildingArt[BuildingCatalog.OrePurifier] = orePurifierArt;
            if (BuildingArt.TechBuilding(library, "garobo", _theater.ArtLetter, _theater.BuildupLetter,
                    activeAnim: true, activeAnimSecondHalfDamaged: true) is { } robotControlArt)
                _buildingArt[BuildingCatalog.RobotControlCenter] = robotControlArt;
            if (BuildingArt.TechBuilding(library, "gaspst", _theater.ArtLetter, _theater.BuildupLetter,
                    activeAnim: true, activeAnimSecondHalfDamaged: true) is { } spySatArt)
                _buildingArt[BuildingCatalog.SpySat] = spySatArt;
            if (BuildingArt.TechBuilding(library, "gagap", _theater.ArtLetter, _theater.BuildupLetter,
                    activeAnim: true, activeAnimSecondHalfDamaged: true) is { } gapArt)
                _buildingArt[BuildingCatalog.GapGenerator] = gapArt;
            if (BuildingArt.TechBuilding(library, "gacsph", _theater.ArtLetter, _theater.BuildupLetter)
                is { } chronoArt)
                _buildingArt[BuildingCatalog.Chronosphere] = chronoArt;

#if NEX_BETA
            foreach (var (type,stem) in new (string,string)[] {
                (BuildingCatalog.PrismTower,"gapris"),(BuildingCatalog.GrandCannon,"gtgcan"),
                (BuildingCatalog.Patriot,"nasam") })
            {
                var native=BuildingArt.Defense(library,stem,_theater.ArtLetter,_theater.BuildupLetter)
                    ?? BuildingArt.Defense(library,stem,'g','t');
                if(native!=null) _buildingArt[type]=native;
            }

            // 苏军建筑：同一套通用加载器，素材缺失时跳过
            // 建造厂是独立加载的：NACNST 本体 + NACNST_A 吊臂 + NACNST_C 待机 + NACNSTMK 施工动画
            _buildingArt[BuildingCatalog.SovietConstructionYard] =
                BuildingArt.ConstructionYard(library, _theater.ArtLetter, _theater.BuildupLetter,
                    "nacnst", "nacnst_c");
            // 苏军电厂：NAPOWR_A 的 38 帧里，前 19 帧是完好态、后 19 帧是受损态
            // （art.ini 的 ActiveAnimDamaged=NAPOWR_AD 就指在后半段），
            // 整段循环会让完好的楼每隔一会儿闪出缺块、掉板的受损外观
            if (BuildingArt.TechBuilding(library, "napowr", _theater.ArtLetter, _theater.BuildupLetter,
                    activeAnim: true, activeAnimSecondHalfDamaged: true) is { } sovietPowerArt)
                _buildingArt[BuildingCatalog.SovietPowerPlant] = sovietPowerArt;
            if (BuildingArt.TechBuilding(library, "nahand", _theater.ArtLetter, _theater.BuildupLetter)
                is { } sovietBarracksArt)
                _buildingArt[BuildingCatalog.SovietBarracks] = sovietBarracksArt;
            if (BuildingArt.TechBuilding(library, "narefn", _theater.ArtLetter, _theater.BuildupLetter,
                    bib: true) is { } sovietRefineryArt)
                _buildingArt[BuildingCatalog.SovietRefinery] = sovietRefineryArt;
            // 苏军车厂：NAWEAP_A 是开门/关门的一次性门动画，不能按前后半切分
            if (BuildingArt.TechBuilding(library, "naweap", _theater.ArtLetter, _theater.BuildupLetter,
                    bib: true, activeAnim: true, doorAnim: true, underDoor: true) is { } sovietWarFactoryArt)
                _buildingArt[BuildingCatalog.SovietWarFactory] = sovietWarFactoryArt;
            if (BuildingArt.TechBuilding(library, "naradr", _theater.ArtLetter, _theater.BuildupLetter,
                    activeAnim: true, activeAnimBehindBody: true, activeAnimSecondHalfDamaged: true)
                is { } sovietRadarArt)
                _buildingArt[BuildingCatalog.SovietRadar] = sovietRadarArt;
            if (BuildingArt.TechBuilding(library, "nayard", _theater.ArtLetter, _theater.BuildupLetter)
                is { } sovietNavalYardArt)
                _buildingArt[BuildingCatalog.SovietNavalYard] = sovietNavalYardArt;
            if (BuildingArt.TechBuilding(library, "nadept", _theater.ArtLetter, _theater.BuildupLetter,
                    bib: true, idleStem: "nadept_b", activeAnimSecondHalfDamaged: true) is { } sovietDepotArt)
                _buildingArt[BuildingCatalog.SovietServiceDepot] = sovietDepotArt;
            if (BuildingArt.TechBuilding(library, "natech", _theater.ArtLetter, _theater.BuildupLetter)
                is { } sovietBattleLabArt)
                _buildingArt[BuildingCatalog.SovietBattleLab] = sovietBattleLabArt;
            if (BuildingArt.TechBuilding(library, "nanrct", _theater.ArtLetter, _theater.BuildupLetter,
                    activeAnim: true, activeAnimSecondHalfDamaged: true) is { } sovietNuclearArt)
                _buildingArt[BuildingCatalog.SovietNuclearReactor] = sovietNuclearArt;
            if (BuildingArt.TechBuilding(library, "naindp", _theater.ArtLetter, _theater.BuildupLetter)
                is { } sovietIndustrialArt)
                _buildingArt[BuildingCatalog.SovietIndustrialPlant] = sovietIndustrialArt;
            if (BuildingArt.TechBuilding(library, "nairon", _theater.ArtLetter, _theater.BuildupLetter)
                is { } ironCurtainArt)
                _buildingArt[BuildingCatalog.SovietIronCurtain] = ironCurtainArt;
            if (BuildingArt.TechBuilding(library, "namisl", _theater.ArtLetter, _theater.BuildupLetter)
                is { } missileSiloArt)
                _buildingArt[BuildingCatalog.SovietMissileSilo] = missileSiloArt;
            if (BuildingArt.TechBuilding(library, "nalasr", _theater.ArtLetter, _theater.BuildupLetter)
                is { } sentryArt)
                _buildingArt[BuildingCatalog.SovietSentryGun] = sentryArt;
            if (BuildingArt.TechBuilding(library, "naflak", _theater.ArtLetter, _theater.BuildupLetter)
                is { } flakArt)
                _buildingArt[BuildingCatalog.SovietFlakCannon] = flakArt;
            if (BuildingArt.TechBuilding(library, "natsla", _theater.ArtLetter, _theater.BuildupLetter,
                    activeAnim: true) is { } teslaArt)
                _buildingArt[BuildingCatalog.SovietTeslaCoil] = teslaArt;
            if (BuildingArt.TechBuilding(library, "nabnkr", _theater.ArtLetter, _theater.BuildupLetter)
                is { } bunkerArt)
                _buildingArt[BuildingCatalog.SovietBunker] = bunkerArt;
            if (BuildingArt.Defense(library, "nawall", _theater.ArtLetter, _theater.BuildupLetter)
                is { } sovietWallArt)
                _buildingArt[BuildingCatalog.SovietWall] = sovietWallArt;
#endif

            // 海军船坞：GAYARD 本体 + 施工动画 + 吊臂待机动画（GAYARD_A）
            _buildingArt[BuildingCatalog.NavalYard] =
                BuildingArt.NavalYard(library, _theater.ArtLetter, _theater.BuildupLetter);

            // 防御工事：碉堡与机枪塔，只有本体帧，素材缺失时按钮退化成空槽
            if (BuildingArt.Defense(library, "gapill", _theater.ArtLetter, _theater.BuildupLetter) is { } pillboxArt)
                _buildingArt[BuildingCatalog.Pillbox] = pillboxArt;
            if (BuildingArt.Defense(library, "gagun", _theater.ArtLetter, _theater.BuildupLetter) is { } gunArt)
                _buildingArt[BuildingCatalog.GunTurret] = gunArt;

            // 围墙：原版 GAWALL 是单格本体帧，含受损版本
            if (BuildingArt.Defense(library, "gawall", _theater.ArtLetter, _theater.BuildupLetter) is { } wallArt)
                _buildingArt[BuildingCatalog.ConcreteWall] = wallArt;

            // 建筑单独一套阵营色带：比单位更暗、更不饱和，贴近原版建筑的配色
            _ownerPalettes[PlayerOwner] = unitPalette.Remap(PlayerColorStart, PlayerBuildingColors);
            _ownerPalettes[EnemyOwner] = unitPalette.Remap(PlayerColorStart, EnemyBuildingColors);

            // 载具在原版是体素模型：超时空矿车、灰熊与 IFV（玩家）、犀牛与天启（敌方）。
            // 每份体素只按一种阵营色烘焙，因此这里的调色板要和布景里各载具的归属保持一致
#if NEX_BETA
            loading.Show(MapLoadStep.Models);
#endif
            _voxelVpl = LoadVoxelVpl(library, gameDirectory);
#if NEX_BETA
            _enemyVoxelColors = enemyPalette;
            foreach(var type in BattleMedia.MountTypes("WeaponSuperSites"))
                if(_buildingArt.TryGetValue(type,out var site) && _eventParts.TryGetValue(type,out var poses))
                    site.SetPoseBounds(poses[0].Frames[0]);
            LoadSiteMounts(library);
            var sovietVehiclePalette = unitPalette;
#else
            var sovietVehiclePalette = enemyPalette;
#endif

            // harv 是 CMIN 的美术键。共享采矿操作的其他车型由 BindMedia 按实际型号分别加载两种颜色。
            LoadVoxelUnit(library, unitPalette, "harv", "cmin.vxl");
#if !NEX_BETA
            LoadVoxelUnit(library, enemyPalette, "harv", "cmin.vxl", EnemyArtKey("harv"));
#endif
            LoadVoxelUnit(library, unitPalette, "amcv", "mcv.vxl");             // 基地车（盟军 MCV）
            LoadVoxelUnit(library, unitPalette, "gtnk", "gtnk.vxl");          // 灰熊
            LoadVoxelUnit(library, unitPalette, "fv", "fv.vxl");              // 多功能步兵车
            LoadVoxelUnit(library, unitPalette, "mirage", "rtnk.vxl");        // 幻影坦克
            LoadVoxelUnit(library, unitPalette, "prism", "sref.vxl");         // 光棱坦克
            LoadVoxelUnit(library, unitPalette, "robo", "robo.vxl");          // 机器人坦克（YR）
            LoadVoxelUnit(library, unitPalette, "bfort", "bfrt.vxl");         // 战斗要塞（YR）
            LoadVoxelUnit(library, unitPalette, "lcrf", "lcrf.vxl");          // 登陆艇（原版运输船）
            // 驱逐舰改用不带鱼鹰的舰体 destwo.vxl；鱼鹰作为独立单位 asw 停在背上的机位，
            // 起飞后甲板自然空出来（原版 dest.vxl 是合体模型，做不到分体）
            LoadVoxelUnit(library, unitPalette, "dest", "destwo.vxl");
            LoadVoxelUnit(library, unitPalette, "asw", "asw.vxl");            // 鱼鹰反潜机（驱逐舰自带）
            LoadVoxelUnit(library, unitPalette, "sub", "sub.vxl");            // 台风潜艇
            LoadVoxelUnit(library, unitPalette, "aegis", "aegis.vxl");        // 神盾巡洋舰
            LoadVoxelUnit(library, unitPalette, "carrier", "carrier.vxl");    // 航空母舰
            LoadVoxelUnit(library, unitPalette, "orca", "falc.vxl");          // 入侵者战机
            LoadVoxelUnit(library, unitPalette, "beag", "beag.vxl");          // 黑鹰战机
            LoadVoxelUnit(library, unitPalette, "shad", "shad.vxl");          // 夜莺直升机
#if !NEX_BETA
            LoadVoxelUnit(library, enemyPalette, "orca", "falc.vxl", EnemyArtKey("orca"));
#endif
            LoadVoxelUnit(library, sovietVehiclePalette, "htnk", "htnk.vxl");  // 犀牛
            LoadVoxelUnit(library, sovietVehiclePalette, "mtnk", "mtnk.vxl");  // 天启
            LoadVoxelUnit(library, sovietVehiclePalette, "ttnk", "ttnk.vxl");  // 磁能

#if NEX_BETA
            // 苏军载具：asset 存在才加载，缺素材的单位保持空模型，不影响整局加载
            LoadVoxelUnitIfPresent(library, unitPalette, "v3", "v3.vxl");
            LoadVoxelUnitIfPresent(library, unitPalette, "dron", "dron.vxl");
            LoadVoxelUnitIfPresent(library, unitPalette, "htk", "htk.vxl");
            LoadVoxelUnitIfPresent(library, unitPalette, "zep", "zep.vxl");
            LoadVoxelUnitIfPresent(library, unitPalette, "schp", "schp.vxl");
            LoadVoxelUnitIfPresent(library, unitPalette, "dtruck", "dtruck.vxl");
            LoadVoxelUnitIfPresent(library, unitPalette, "smcv", "smcv.vxl");
            LoadVoxelUnitIfPresent(library, unitPalette, "hind", "hind.vxl");
            LoadVoxelUnitIfPresent(library, unitPalette, "sapc", "sapc.vxl");
            LoadVoxelUnitIfPresent(library, unitPalette, "hyd", "hyd.vxl");
            LoadVoxelUnitIfPresent(library, unitPalette, "dred", "dred.vxl");
            LoadVoxelUnitIfPresent(library, unitPalette, "sqd", "sqd.vxl");
            LoadVoxelUnitIfPresent(library, unitPalette, "spyp", "spyp.vxl");
            // 新登记的飞行器沿用常规 VXL/HVA 加载和分体预热，不重复加载舰载共用机体。
            foreach (string aircraft in UnitRules.AircraftTypes)
            {
                string key = BaseAircraftArtType(aircraft);
                if (!_unitArts.ContainsKey(key) && UnitArtRules.IsVoxel(key) && !IsMeshUnitEnabled(key))
                    LoadVoxelUnitIfPresent(library, unitPalette, key, UnitArtRules.VoxelNameFor(key));
            }
#endif

            // 炮塔是独立体素文件，与原版一样建模在车体坐标系上，按同一锚点叠加即可对齐
            LoadVoxelTurret(library, unitPalette, "gtnk", "gtnktur.vxl");
            LoadVoxelTurret(library, unitPalette, "fv", "fvtur.vxl");
            LoadIfvModeTurrets(library, unitPalette);
            LoadVoxelTurret(library, unitPalette, "prism", "sreftur.vxl");
            LoadVoxelTurret(library, unitPalette, "robo", "robotur.vxl");
            LoadVoxelTurret(library, sovietVehiclePalette, "htnk", "htnktur.vxl");
            LoadVoxelTurret(library, sovietVehiclePalette, "mtnk", "mtnktur.vxl");
            LoadVoxelTurret(library, sovietVehiclePalette, "ttnk", "ttnktur.vxl");

            // 炮管在原版是第三个独立体素，只有三种主战坦克单独拆出来；
            // 它同样建模在车体坐标系上，随炮塔朝向一起转，用同一锚点叠加
            LoadVoxelBarrel(library, unitPalette, "gtnk", "gtnkbarl.vxl");
            LoadVoxelBarrel(library, sovietVehiclePalette, "htnk", "htnkbarl.vxl");
            LoadVoxelBarrel(library, sovietVehiclePalette, "mtnk", "mtnkbarl.vxl");

            // 抛射体表现素材：按 ini 里登记的全部抛射体预载，没登记素材的走内置曳光
            LoadProjectileArt(library, unitPalette);
#if NEX_BETA
            LoadVehicleMounts(library,unitPalette);
            BindMedia(library, unitPalette, enemyPalette);
            _hornetArt=null;
            if(BattleMedia.Setting("StrikeImage") is {Length:>0} image && library.Contains(WithArtExtension(image,".vxl")))
            {
                string custom="strike_"+image;
                LoadVoxelUnit(library,unitPalette,custom,WithArtExtension(image,".vxl"));
                if(_voxelSprites.ContainsKey(custom))_hornetArt=custom;
            }
#endif

            // 动作序列素材：布景里出现的单位若在 mesh 资产目录下有 <type>.seq.json，
            // 就按动作图集绘制（站立 / 行走 / 开火 / 倒地）。没有清单的类型继续走原有素材。
            LoadSequenceUnits();
        }
#if NEX_BETA
        loading.Show(MapLoadStep.Deployment);
#endif

        // 美术已经全部就位：把地图 [Units] / [Infantry] 里引擎能画的单位补进世界，
        // 没有模型或贴图的类型直接跳过，避免出现看不见却会开火的单位
        if (_map is not null)
        {
            // 综合试验场默认不设对手：地图上的敌方单位全部不生成，免得开火干扰观察
#if NEX_BETA
            if(_campaign!=null)_campaign.Start(CanRenderMapUnit);
            else
#endif
                MapScenario.SpawnMapUnits(_world, _map, CanRenderMapUnit,
                    _weatherLab ? side => side != Scenario.EnemyOwner : null);
            if (_revealMap || lunarLab)
                _world.Fog.RevealAll();
        }

#if NEX_BETA
        if (InFrontier && !volcanic && _frontierSession != null && _frontierRules.Opponent != 0)
            FrontierOpponent.Spawn(_world, _frontierRules);
        // The very first roll must also see ships from the map's [Units] section.
        if (gyreMap is {} laboratory) StartOceanGyres(laboratory);
        if (volcanoDemo && !InFrontier) DeployVolcanicDrill();
#endif
        CenterMapCamera();

        BuildMinimapTerrain();
#if NEX_BETA
        if (!_flatPerf && !lunarLab && !volcanic) CreateWildlife(wildlifeGround);
        IndexWindPlants();
        if (InFrontier)
            Console.WriteLine($"Frontier {_map!.Width}x{_map.Height} cells={_map.Tiles.Count} water={_waterCells.Length} civic={_frontierCity?.Sites.Count??0} props={_decorations.Count} animals={_wildlife?.Population??0} plateaus={_plateaus.Count} units={_world.Units.Count} credits={_world.Credits} visible={_world.Fog.FullVisibility}");
        else if (battleLayout?.Battle is {} match)
            Console.WriteLine($"Frontier {FrontierVolcano.Name} skirmish {_map!.Width}x{_map.Height} cells={_map.Tiles.Count} units={_world.Units.Count} minerals={match.Minerals.Length} ai={_world.EnemyAi?.Difficulty} outcome={_world.TrackOutcome} visible={_world.Fog.FullVisibility}");
        else if (RemasterSkirmish)
            Console.WriteLine($"SkirmishArt {_pendingMap!.Ordinal:D3} {MatchArt.Climate} ground={_temperateView!=null} props={_decorations.Count} animals={_wildlife?.Population ?? 0} peaks={_temperateView?.SkirmishPeakCount ?? 0}");
        if(HasRanges)BindOverlays();
#endif

        // 坠机演示：布景就位后在画面中心放一架飞机，起飞后由 Update 定时击落
        if (_crashShotDirectory is not null)
            SpawnCrashDemoPlane();

        _loadedMap = _map;
        _testAssetsLoaded = true;
        _loadedWeatherLab = _weatherLab;
#if NEX_BETA
        loading.Show(MapLoadStep.Camera);
        if (InFrontier)
        {
            _frontierOldZoom=_zoom;
            _frontierFolded=false;
            int view=_frontierSession?.StartView??(_launchMode=="frontier"?_mapOrdinal:0);
            if(layout!=null)
            {
                view=_frontierSession?.StartView??FrontierVolcano.SummitView;
                Console.WriteLine($"Frontier {FrontierVolcano.Name} peak={layout.Peak} camp={layout.Camp} views={layout.Looks.Length}");
            }
            FocusFrontier(view);
            if(layout!=null)
                foreach(var structure in _world.Structures)PrepareBuildingView(structure);
            ResetNavalTrials();
            loading.Show(MapLoadStep.Ready);
            return;
        }
        // 大图从观测站开场，动作演示沿用测试湖的镜头。
        if (_weatherLab)
        {
            _world.Fog.RevealAll();
            _zoomBeforeWeatherLab = _zoom;
            if (_map is not null)
            {
                PrepareLabView();
                // 观测站切入时会同时看到整座基地，提前准备建筑所有者对应的纹理。
                if (_oceanMesh.Laboratory != null)
                {
                    PrepareLabModels();
                    foreach (var structure in _world.Structures)
                    {
                        if (Math.Abs(structure.X-WeatherLabMap.Center) > 50 ||
                            Math.Abs(structure.Y-WeatherLabMap.Center) > 50) continue;
                        PrepareBuildingView(structure);
                    }
                }
                if (Environment.GetEnvironmentVariable("NEX_WILDLIFE_FOCUS")=="1") ObserveWildlife();
                loading.Show(MapLoadStep.Ready);
                return;
            }
            SetupMotionLab();
            _zoom = _launchMode=="motionlab" ? 2.15f : 1.65f;
            var lake = _launchMode=="motionlab" ? TileToScreen(50f,11.5f) : TileToScreen(51.5f, 24.5f);
            _cameraX += lake.X + TileWidth * Zoom / 2f - SidebarLeft * 0.6f;
            _cameraY += lake.Y - Height * 0.53f;
        }
#endif

        FocusPlayerCamera();
#if NEX_BETA
        if(_campaign!=null)BeginCampaignView();
        loading.Show(MapLoadStep.Ready);
#endif
    }

#if NEX_BETA
    private void PrepareFirstGroundView()
    {
        if (MixedGround || _map == null || _temperateView == null) return;
        // 仅预测需要的地块。最终相机仍在地图预置单位生成后按原顺序确定。
        var saved = (_viewOriginX, _viewOriginY, _cameraX, _cameraY, _zoom);
        try
        {
            CenterMapCamera();
            FocusPlayerCamera();
            if (_volcanic!=null && Ember?.Battle==null) FocusVolcanic();
            else if (_coastPreview) FocusCoast();
            ClampCamera();
            var anchor = TileToScreen(0f, 0f);
            _temperateView.PrepareFirstView(anchor.X + 30*Zoom, anchor.Y + 15*Zoom, Zoom, Width, Height);
        }
        finally
        {
            (_viewOriginX, _viewOriginY, _cameraX, _cameraY, _zoom) = saved;
        }
    }
#endif

    private void CenterMapCamera()
    {
        // 战术视口只占侧边栏左侧的空间，地图中心对准它的中心
        _viewOriginX = (Width - SidebarWidth) / 2f;
        _viewOriginY = 140f;

        // 地图中心对准窗口中心
        var mapCenterX = _viewOriginX - TileWidth * Zoom / 2f;
        var mapCenterY = _viewOriginY + _mapSize * (TileHeight * Zoom) / 2f;
        _cameraX = mapCenterX - Width / 2f;
        _cameraY = mapCenterY - Height / 2f;
    }

    private void FocusPlayerCamera()
    {
        if (_map is not null)
        {
            // 原版地图的出生点可能远离地图中心：镜头先对准玩家主基地（没有基地时对准第一辆车），
            // 否则开局看到的是地图中部未探索的黑雾
            float focusX = float.NaN;
            float focusY = float.NaN;

            foreach (var structure in _world.Structures)
            {
                if (structure.Owner != Scenario.PlayerOwner || structure.IsDead
                    || !BuildingCatalog.IsConstructionYard(structure.Type))
                    continue;

                focusX = structure.X + structure.Width / 2f;
                focusY = structure.Y + structure.Height / 2f;
                break;
            }

            if (float.IsNaN(focusX))
            {
                foreach (var unit in _world.Units)
                {
                    if (unit.Owner != Scenario.PlayerOwner)
                        continue;

                    focusX = unit.X;
                    focusY = unit.Y;
                    break;
                }
            }

            if (!float.IsNaN(focusX))
            {
                var tileWidth = TileWidth * Zoom;
                var tileHeight = TileHeight * Zoom;
                var worldX = _viewOriginX + (focusX - focusY) * (tileWidth / 2f);
                var worldY = _viewOriginY + (focusX + focusY) * (tileHeight / 2f) + tileHeight / 2f;
                _cameraX = worldX - SidebarLeft / 2f;
                _cameraY = worldY - Height / 2f;
            }
        }
    }

    /// <summary>地图单位是否值得生成：引擎里有对应模型或步兵贴图，否则会变成看不见却会开火的单位。</summary>
    private bool CanRenderMapUnit(string type)
    {
        if (type is "gi" or "cons" or "engineer")
            return true;

#if NEX_BETA
        if (_extraInfantryArt.ContainsKey(type))
            return true;
#endif

        return _unitArts.ContainsKey(type) || _voxelSprites.ContainsKey(type);
    }

    /// <summary>
    /// 沙盘布景：开局把玩家方全部建筑按网格摆好，省掉每次重开都要等建造的时间，
    /// 方便一次性看到所有建筑的美术与常驻动画。海军船坞由 <see cref="CarveWater"/> 摆在湖面上。
    /// 建筑先于树木撒点落位，<see cref="MarkDecorationCells"/> 会自动避开它们。
    /// </summary>
    private void PlaceAllBuildings()
    {
        void Place(string type, int x, int y)
        {
            var definition = BuildingCatalog.Get(type);
            _world.PlaceStructure(type, Scenario.PlayerOwner, x, y,
                definition.Width, definition.Height, 0);
        }

        Structure? PlaceAndKeep(string type, int x, int y)
        {
            var definition = BuildingCatalog.Get(type);
            return _world.PlaceStructure(type, Scenario.PlayerOwner, x, y,
                definition.Width, definition.Height, 0);
        }

#if NEX_BETA
        // 苏军沙盘：苏军科技链整体换位，避免和盟军那套摆在一起
        if (_world.PlayerFaction == Faction.Soviet)
        {
            Place(BuildingCatalog.SovietConstructionYard, 20, 14);
            Place(BuildingCatalog.SovietPowerPlant, 25, 14);
            Place(BuildingCatalog.SovietSentryGun, 19, 14);
            Place(BuildingCatalog.SovietFlakCannon, 24, 14);
            Place(BuildingCatalog.SovietRadar, 29, 14);
            Place(BuildingCatalog.SovietPowerPlant, 33, 14);

            Place(BuildingCatalog.SovietBarracks, 20, 18);
            Place(BuildingCatalog.SovietWarFactory, 23, 18);
            var sovietAirfield = PlaceAndKeep(BuildingCatalog.Airfield, 29, 18);
            Place(BuildingCatalog.SovietBattleLab, 33, 18);

            Place(BuildingCatalog.SovietRefinery, 25, 22);

            if (sovietAirfield is not null)
            {
                for (var i = 0; i < GameWorld.AirfieldPadCount; i++)
                    _world.SpawnParkedAircraft(i % 2 == 0 ? "orca" : "beag", sovietAirfield);
            }

            return;
        }
#endif

        // 基地与资源线
        Place(BuildingCatalog.ConstructionYard, 20, 18);
        Place(BuildingCatalog.PowerPlant, 24, 18);
        Place(BuildingCatalog.Refinery, 25, 24);

        // 全套建筑摆下来总耗电会超过一台电厂，补第二台，沙盘开局电力仍是正的
        Place(BuildingCatalog.PowerPlant, 31, 18);

        // 兵营 → 兵工厂 / 机场 → 作战实验室
        Place(BuildingCatalog.Barracks, 26, 18);
        Place(BuildingCatalog.WarFactory, 20, 23);
        var airfield = PlaceAndKeep(BuildingCatalog.Airfield, 25, 21);
        Place(BuildingCatalog.BattleLab, 28, 21);

        // 开局就在机场四个停机坪上停好四架飞机（入侵者/黑鹰交替），保持原版布景
        if (airfield is not null)
        {
            for (var i = 0; i < GameWorld.AirfieldPadCount; i++)
                _world.SpawnParkedAircraft(i % 2 == 0 ? "orca" : "beag", airfield);
        }

        // 防御工事：一座碉堡、一座机枪塔
        Place(BuildingCatalog.Pillbox, 19, 21);
        Place(BuildingCatalog.GunTurret, 18, 20);
    }

    /// <summary>
    /// 在基地西侧挖一片湖：海军船坞只能建在水上，登陆艇也只有这片水域可以航行。
    /// 南岸留出足够的水格，出厂的船只才不会挤在岸边。
    /// </summary>
    private void CarveWater()
    {
        // 主体：x 8~16、y 28~35，避开 (18,24) 的基地车展开位与基地各建筑
        _world.FillTerrain(8, 28, 9, 8, TerrainType.Water);

        // 北侧延伸一小块，让湖面不是一个方方正正的池子
        _world.FillTerrain(10, 25, 7, 3, TerrainType.Water);

        // 湖东岸预置一座完工的船坞，方便直接测试登陆艇；
        // 正常流程里船坞仍要兵工厂建成后才能在建造范围内自己盖。
        // 苏军玩家摆苏军船坞，否则摆盟军船坞。
#if NEX_BETA
        var yard = _world.PlayerFaction == Faction.Soviet
            ? BuildingCatalog.SovietNavalYardDef
            : BuildingCatalog.NavalYardDef;
#else
        var yard = BuildingCatalog.NavalYardDef;
#endif
        _world.PlaceStructure(yard.Type, Scenario.PlayerOwner, 12, 31, yard.Width, yard.Height, 0);
    }

    /// <summary>
    /// 载入单位数值，必须在布景搭建之前调用：Scenario.Build 会按规则生成单位，晚读就用不上实际数值。
    /// 先读 ra2.mix 里的原版 rules(md).ini，再用工程目录下的 rules\rulesmd.ini 覆盖同名键。
    /// β 版最后再叠一层 rules\rulesmd.beta.ini（只影响 β，α 读不到这份文件）。
    /// 本地文件不存在时直接用素材包里的数值；两者都没有则保留规则表里的内置默认值。
    /// library 为 null 时只读本地 ini，供无头模拟复用同一套数值。
    /// </summary>
    internal static void LoadRules(Ra2AssetLibrary? library,
        Action<Dictionary<string,Dictionary<string,string>>>? onLayer = null)
    {
        UnitRules.ResetDamageSmoke();
#if NEX_BETA
        UnitRules.ResetTransportDoors();
        WeatherEvents.Reset();
        NavalRules.Reset();
        MotionBindings.Reset();
#endif
#if NEX_BETA
        _loadedLandscape = new LandscapeRules();
        ScenePalette.Loaded = new();
        CliffArt.Loaded = new CliffArt();
        VolcanicRules.Loaded = new();
        CliffRampRules.Loaded = new CliffRampRules();
#endif
#if NEX_BETA
        WadingStyle.Active = new();
        SnowTrackStyle.Active = new();
        UnitBarStyle.Active = new();
        UnitDetailStyle.Active = new();
        AlliedConsoleRules.Active = new();
        AvionicsRules.Active = new();
        PlayerExperience.Active = new();
        AlliedRadarRules.Active = new();
        PowerMeterRules.Active = new();
        DrawerRules.Active = new();
        RankStyle.Active = new();
        BuildingPickRules.Active = new();
        UnitPickRules.Active = new();
        CliffTerrainRules.Active = new();
        AlliedPresentation.Active = new();
        static Dictionary<string,Dictionary<string,string>> ReadVisualIni(string text)
        {
            // Use the engine parser: multiple blocks of the same section merge, and a
            // comment after a closing bracket (e.g. MirageWH) does not eat the header.
            var result=new Dictionary<string,Dictionary<string,string>>(StringComparer.OrdinalIgnoreCase);
            foreach(var section in IniFile.ParseText(text).Sections)
            {
                var row=result[section.Name]=new(StringComparer.OrdinalIgnoreCase);
                foreach(var (key,raw) in section.Values)
                {
                    int comment=raw.IndexOf(';');
                    row[key]=comment<0?raw:raw[..comment].TrimEnd();
                }
            }
            return result;
        }
        var referenceRules=library?.Media.Read("rulesmd.ini")??library?.ReadFile("rulesmd.ini")??library?.ReadFile("rules.ini");
        if(referenceRules!=null)BattleMedia.Apply(ReadVisualIni(Encoding.Latin1.GetString(referenceRules)));
        var referenceArt=library?.Media.Read("artmd.ini")??library?.ReadFile("artmd.ini")??library?.ReadFile("art.ini");
        if(referenceArt!=null)BattleMedia.ApplyWeaponArt(ReadVisualIni(Encoding.Latin1.GetString(referenceArt)));
        if(FindLocalRules("artmd.ini") is {} artPath)
            BattleMedia.ApplyWeaponArt(ReadVisualIni(File.ReadAllText(artPath,Encoding.UTF8)));
#endif
#if NEX_BETA
        CloudSettings.Loaded = new();
        OceanOptics.Config = OceanOptics.Default;
        _shipSinking=new();
        _navalAudio=new();
        _breakupRules=new();
        InlandWater.Config = new();
        // 先组成同一份原版快照，再按键合并本地覆盖。无媒体包的回归和正式游戏走同一条路径。
        var betaPath = FindLocalRules("rulesmd.beta.ini");
        var unitPath = FindLocalRules("OriginalUnits.beta.ini");
        var buildingPath = FindLocalRules("OriginalBuildings.beta.ini");
        OriginalUnits? imported = null;
        if (betaPath != null || unitPath != null || buildingPath != null)
        {
            static string ReadTable(string? path, string name) => path != null ? File.ReadAllText(path)
                : throw new FileNotFoundException("Beta 规则缺少配套文件", name);
            imported = OriginalUnits.Compose(ReadTable(unitPath,"OriginalUnits.beta.ini") + "\n" +
                ReadTable(buildingPath,"OriginalBuildings.beta.ini"), ReadTable(betaPath,"rulesmd.beta.ini"));
        }
#endif
        var data = library?.ReadFile("rules(md).ini") ?? library?.ReadFile("rules.ini");
        if (data is not null)
        {
            var original = Encoding.Latin1.GetString(data);
#if NEX_BETA
            var legacy = UnitRules.ParseSections(original);
            imported?.FilterLegacy(legacy);
            LoadRuleTables(legacy,onLayer,false);
#else
            LoadRuleTables(original,onLayer,false);
#endif
        }

        // 再用工程目录下的 rules\rulesmd.ini 覆盖同名键（无头模拟走的也是这一份）
#if NEX_BETA
        FlightCrashSystem.Load(FindLocalRules("FlightCrash.json"));
#endif
        var localPath = FindLocalRules("rulesmd.ini");
        if (localPath is not null)
        {
            // 本地文件是 UTF-8（含中文注释），数值本身仍是 ASCII
            LoadRuleTables(File.ReadAllText(localPath, Encoding.UTF8),onLayer);
        }

#if NEX_BETA
        if (imported != null)
        {
            imported.Install();
            LoadRuleTables(imported.Sections, onLayer, presentation: false);
            BattleMedia.Apply(imported.PresentationSections());
        }
        DeathTypes.Load(FindLocalRules("DeathTypes.ini") ?? FindLocalRules("DeathTypes.json"));
        DeathConditions.Load(FindLocalRules("DeathConditions.ini"));
        CrashSurfaces.Load(FindLocalRules("CrashSurfaces.ini"));
        DeathEvents.Load(FindLocalRules("DeathEvents.ini"));
#endif
    }

    /// <summary>
    /// 把一份 ini 文本喂给所有规则表：单位、步兵、弹头、抛射体、武器。
    /// 武器的弹头 / 抛射体只按引用名解析，避免把原版 ini 里上千个美术段误当成弹道定义。
    /// </summary>
    private static void LoadRuleTables(string iniText,
        Action<Dictionary<string,Dictionary<string,string>>>? onLayer,bool presentation=true)
    {
#if NEX_BETA
        LoadRuleTables(UnitRules.ParseSections(iniText), onLayer, presentation);
    }

    private static void LoadRuleTables(Dictionary<string,Dictionary<string,string>> sections,
        Action<Dictionary<string,Dictionary<string,string>>>? onLayer, bool presentation=true)
    {
        InfantryRules.LoadFromSections(sections);
        UnitRules.LoadFromSections(sections);
#else
        InfantryRules.LoadFromIni(iniText);
        UnitRules.LoadFromIni(iniText);
        var sections = UnitRules.ParseSections(iniText);
#endif
        AlliedConsoleRules.Active = AlliedConsoleRules.Active.Apply(sections);
#if NEX_BETA
        WeatherEvents.Apply(sections);
        NavalRules.Active.Apply(sections);
        MotionBindings.Apply(sections);
#endif
#if NEX_BETA
        WadingStyle.Active = WadingStyle.Active.Apply(sections);
        SnowTrackStyle.Active = SnowTrackStyle.Active.Apply(sections);
        UnitBarStyle.Active = UnitBarStyle.Active.Apply(sections);
        UnitDetailStyle.Active = UnitDetailStyle.Active.Apply(sections);
        AvionicsRules.Active = AvionicsRules.Active.Apply(sections);
        PlayerExperience.Active = PlayerExperience.Active.Apply(sections);
        AlliedRadarRules.Active = AlliedRadarRules.Active.Apply(sections);
        PowerMeterRules.Active = PowerMeterRules.Active.Apply(sections);
        DrawerRules.Active = DrawerRules.Active.Apply(sections);
        RankStyle.Active = RankStyle.Active.Apply(sections);
        BuildingPickRules.Active = BuildingPickRules.Active.Apply(sections);
        UnitPickRules.Active = UnitPickRules.Active.Apply(sections);
        CliffTerrainRules.Active = CliffTerrainRules.Active.Apply(sections);
        if(presentation) BattleMedia.Apply(sections);
#endif
#if NEX_BETA
        _loadedLandscape = _loadedLandscape.Overlay(sections);
        ScenePalette.Loaded = ScenePalette.Loaded.Apply(sections);
        CliffArt.Loaded = CliffArt.Loaded.Apply(sections);
        VolcanicRules.Loaded = VolcanicRules.Loaded.Apply(sections);
        CliffRampRules.Loaded = CliffRampRules.Loaded.Apply(sections);
#endif
#if NEX_BETA
        CloudSettings.Loaded = CloudSettings.Loaded.Apply(sections);
        OceanOptics.Config = OceanOptics.Config.Read(sections);
        _shipSinking=_shipSinking.Read(sections);
        _navalAudio=_navalAudio.Read(sections);
        _breakupRules.Apply(sections);
        InlandWater.Config = InlandWater.Config.Read(sections);
#endif
        onLayer?.Invoke(sections);
        WeaponRules.LoadFromSections(sections);
        ProjectileRules.LoadFromSections(sections, WeaponRules.ReferencedProjectiles);
        WarheadRules.LoadFromSections(sections, WeaponRules.ReferencedWarheads);
    }

#if NEX_BETA
    // 画质必须在主菜单预览和检查上一局资源能否复用之前确定。
    internal static void RefreshGraphicsSettings() =>
        GraphicsQuality.Reload(FindLocalRules(GraphicsQuality.FileName));
#endif

    /// <summary>工程目录下的 rules\&lt;文件名&gt;：先找当前工作目录，再找程序输出目录。</summary>
    private static string? FindLocalRules(string fileName)
    {
        var candidates = new[]
        {
            Path.Combine(Environment.CurrentDirectory, "rules", fileName),
            Path.Combine(AppContext.BaseDirectory, "rules", fileName),
        };

        foreach (var path in candidates)
            if (File.Exists(path))
                return path;

        return null;
    }

    /// <summary>
    /// 载入美术规则：先读 ra2.mix 里的 art(md).ini，再用工程目录下的 rules\artmd.ini 覆盖同名键。
    /// 与 rulesmd.ini 一样，本地文件只负责「改哪几个键」，缺省值仍是内置表。
    /// </summary>
    private static void LoadArtRules(Ra2AssetLibrary library)
    {
#if NEX_BETA
        UnitArtRules.ResetPresentationOverrides();
#endif
        var data = library.ReadFile("artmd.ini") ?? library.ReadFile("art.ini");
        if (data is not null)
        {
            var original = Encoding.Latin1.GetString(data);
            UnitArtRules.LoadFromIni(original);
            InfantryArtRules.LoadFromIni(original);
        }

        var candidates = new[]
        {
            Path.Combine(Environment.CurrentDirectory, "rules", "artmd.ini"),
            Path.Combine(AppContext.BaseDirectory, "rules", "artmd.ini"),
        };

        foreach (var path in candidates)
        {
            if (!File.Exists(path))
                continue;

            var localText = File.ReadAllText(path, Encoding.UTF8);
            UnitArtRules.LoadFromIni(localText);
            InfantryArtRules.LoadFromIni(localText);
            break;
        }
    }

    private void LoadOreTiles(Ra2AssetLibrary library)
    {
        var resourcePalette = library.LoadPalette(_theater.ResourcePalette)
            ?? library.LoadPalette("temperat.pal")
            ?? throw new InvalidDataException($"ra2.mix 中找不到 {_theater.ResourcePalette}");

        // 矿石模板后缀随剧场变化（.tem / .sno / .urb），实测是 60x60 画布的 SHP
        // （每格菱形位于画布下半部），按储量分三档：小 / 中 / 大
        var names = new[] { $"tib05{_theater.Extension}", $"tib01{_theater.Extension}", $"tib02{_theater.Extension}" };
        _oreTiles = new Texture[names.Length];

        for (var i = 0; i < names.Length; i++)
        {
            var shp = library.LoadShp(names[i])
                ?? throw new InvalidDataException($"ra2.mix 中找不到 {names[i]}");

            var frame = shp.Frames[0];
            _oreTiles[i] = Texture.FromPixels(
                shp.CanvasWidth,
                shp.CanvasHeight,
                resourcePalette.Blit(frame.Pixels, frame.Width, frame.Height, shp.CanvasWidth, shp.CanvasHeight, frame.X, frame.Y));
        }
    }

    /// <summary>
    /// 载入建造栏的原版 cameo 图标。RA2 的图标在 language.mix 内嵌的 cameo.mix，
    /// YR 新增单位（机器人坦克、战斗要塞）的图标在 langmd.mix 内嵌的 cameomd.mix，
    /// 两个子包都不在 ra2.mix 的查找链上，所以要单独打开；
    /// 上色用 cameo 专用的 cameo.pal，缺这份时退回侧边栏的 sidebar.pal。
    /// </summary>
    private void LoadCameos(Ra2AssetLibrary library, string gameDirectory)
    {
        var palette = library.LoadPalette("cameo.pal") ?? library.LoadPalette("sidebar.pal");
        if (palette is null)
            return;

        var sources = new List<(MixArchive Root, MixArchive Cameo)>();
        foreach (var (rootName, nestedName) in new[] { ("language.mix", "cameo.mix"), ("langmd.mix", "cameomd.mix") })
        {
            var path = Path.Combine(gameDirectory, rootName);
            if (!File.Exists(path))
                continue;

            var root = MixArchive.OpenFile(path);
            var cameo = root.OpenNested(nestedName);
            if (cameo is null)
            {
                root.Dispose();
                continue;
            }

            sources.Add((root, cameo));
        }

        try
        {
            foreach (var (type, name) in CameoFiles)
            {
                foreach (var (_, cameo) in sources)
                {
#if NEX_BETA
                    var data = type == "harv" && _playerFaction == Faction.Soviet
                        ? cameo.ReadFile("HARVICON.SHP") ?? cameo.ReadFile(name) : cameo.ReadFile(name);
#else
                    var data = cameo.ReadFile(name);
#endif
                    if (data is null)
                        continue;

                    var shp = ShpFile.Parse(data);
                    if (shp.Frames.Count == 0)
                        continue;

                    _cameos[type] = FrameTexture(shp, 0, palette, BuildingCatalog.Get(type).Type != type);
                    break;
                }
            }
        }
        finally
        {
            foreach (var (root, _) in sources)
                root.Dispose();
        }
    }

    /// <summary>
    /// 载入原版侧边栏素材：顶部资金条、雷达屏动画、标签条、建造槽底图与底边。
    /// 这些 SHP 统一用 sidebar.pal 上色，索引 0 保留为透明，可直接叠在世界之上。
    /// </summary>
    private void LoadSidebarArt(Ra2AssetLibrary library)
    {
        var palette =
#if NEX_BETA
            (_playerFaction==Faction.Soviet ? library.LoadPalette("ra2/sidec02/sidebar.pal") : null) ??
#endif
            library.LoadPalette("sidebar.pal")
            ?? throw new InvalidDataException("ra2.mix 中找不到 sidebar.pal");

        _sidebarTop = FrameTexture(RequireShp(library, "top.shp"), 0, palette);
#if NEX_BETA
        _sidebarTabs = FrameTexture(RequireShp(library, "side1.shp"), 0, palette);
#else
        _sidebarTabs = FrameTexture(RequireShp(library, "tabs.shp"), 0, palette);
#endif
        _sidebarCameo = FrameTexture(RequireShp(library, "side2.shp"), 0, palette);
        _sidebarBottom = FrameTexture(RequireShp(library, "side3.shp"), 0, palette);
#if NEX_BETA
        LoadCommandArt(library, palette);
#endif

        // 侧栏左侧的电量格条素材：每帧一格 12×2 像素，依次是暗格、绿、黄、红、灰
        var powerCells = SidebarSprite(library, "powerp.shp");
        _powerCells = powerCells==null ? Array.Empty<Texture>() : new Texture[powerCells.Frames.Count];
        if(powerCells!=null)
            for (var i = 0; i < _powerCells.Length; i++)
                _powerCells[i] = FrameTexture(powerCells, i, palette);

        // 标签条上的四个页签图标：建筑、防御、步兵、载具。
        // 原版把四张图标分别存成 tab00~tab03，每张 5 帧；包里缺哪一张就沿用前一张，界面上仍有四个按钮
        _sidebarTabFrames = new Texture[4][];
        for (var i = 0; i < _sidebarTabFrames.Length; i++)
        {
            var shp = SidebarSprite(library,$"tab{i:D2}.shp") ?? RequireShp(library, "tab00.shp");
            var frames = new Texture[shp.Frames.Count];
            for (var f = 0; f < frames.Length; f++)
                frames[f] = FrameTexture(shp, f, palette);
            _sidebarTabFrames[i] = frames;
        }

        // 雷达屏是 33 帧的开机动画，只在进场时播一次，之后由小地图占满屏幕。
        // 这份素材是纯装饰，而且部分 MOD 里的 radar.shp 用了引擎不支持的帧编码
        // （实测报过「未知的 SHP 帧格式 4」），读不出来就跳过开机动画，不能让它拖垮整局加载
        try
        {
            var radar = RequireShp(library, "radar.shp");
            _sidebarRadarFrames = new Texture[radar.Frames.Count];
            for (var i = 0; i < radar.Frames.Count; i++)
                _sidebarRadarFrames[i] = FrameTexture(radar, i, palette);
        }
        catch (InvalidDataException)
        {
            _sidebarRadarFrames = Array.Empty<Texture>();
        }

        // 顶部按钮条上的维修 / 出售按钮，以及点击后指针变成的原版扳手 / 售卖光标。
        // 两个光标都只取原版贴图的一帧，指针位置保持静态，不做循环动画
        var repair = RequireShp(library, "repair.shp");
        _sidebarRepairButton = FrameTexture(repair, 0, palette);
        var sell = RequireShp(library, "sell.shp");
        _sidebarSellButton = FrameTexture(sell, 0, palette);

#if NEX_BETA
        LoadRepairWrench(library,palette);
#else
        _sidebarWrenchCursor = FrameTexture(RequireShp(library, "wrench.shp"), 0, palette);
#endif

        var mouse = RequireShp(library, "mouse.shp");
#if NEX_BETA
        LoadBattlePointers(library, mouse, palette);
#endif
        _sidebarSellCursor = FrameTexture(mouse, SellCursorFrame, palette);
        _sidebarSelectCursor = FrameTexture(mouse, SelectCursorFrame, palette);
    }

    private ShpFile? SidebarSprite(Ra2AssetLibrary library,string name)
    {
#if NEX_BETA
        if (_playerFaction==Faction.Soviet && library.LoadShp("ra2/sidec02/"+name) is {} soviet) return soviet;
#endif
        return library.LoadShp(name);
    }

    private ShpFile RequireShp(Ra2AssetLibrary library, string name)
        => SidebarSprite(library,name) ?? throw new InvalidDataException($"ra2.mix 中找不到 {name}");

    /// <summary>把 SHP 的某一帧按调色板上色，合成整张画布大小的纹理。</summary>
    private static Texture FrameTexture(ShpFile shp, int index, Palette palette, bool portrait = false)
    {
        var frame = shp.Frames[Math.Clamp(index, 0, shp.Frames.Count - 1)];
        var rgba = palette.Blit(frame.Pixels, frame.Width, frame.Height,
            shp.CanvasWidth, shp.CanvasHeight, frame.X, frame.Y);
#if NEX_BETA
        if (portrait && UnitBarStyle.Active.Tactical)
            return Texture.FromLinearPixels(shp.CanvasWidth, shp.CanvasHeight, rgba);
#endif
        return Texture.FromPixels(shp.CanvasWidth, shp.CanvasHeight, rgba);
    }

    /// <summary>从 RGBA 像素缓冲里裁一块矩形出来（每像素 4 字节）。</summary>
    private static byte[] CropPixels(byte[] source, int sourceWidth, int x, int y, int width, int height)
    {
        var result = new byte[width * height * 4];
        for (var row = 0; row < height; row++)
            Array.Copy(source, ((y + row) * sourceWidth + x) * 4, result, row * width * 4, width * 4);
        return result;
    }

    /// <summary>
    /// 按肢体自带的比例换算一格地形在屏幕上的宽度，交给体素烘焙使用。
    /// 这里固定按 1 倍缩放烘焙，不带当前 Zoom：精灵绘制时统一再乘 Zoom，
    /// 若烘焙时也带上 Zoom，滚轮缩放后运行时新烘的精灵（飞机压坡度就是按需新烘的）
    /// 会被放大两次，而预热好的精灵只放大一次，同一架飞机就会时而大时而小。
    /// </summary>
    private float CellWidthFor(VxlLimb limb)
    {
        var ratio = limb.Scale > 0.0001f ? ReferenceLimbScale / limb.Scale : 1f;
        return TileWidth * UnitArtRules.DefaultModelScale * ratio;
    }

    /// <summary>按类型取模型大小：art 段写了 ModelScale= 就用它，没写沿用引擎统一的 0.6。</summary>
    private float CellWidthFor(VxlLimb limb, string type)
    {
        var ratio = limb.Scale > 0.0001f ? ReferenceLimbScale / limb.Scale : 1f;
        return TileWidth * UnitArtRules.ModelScaleFor(type) * ratio;
    }

#if NEX_BETA
    /// <summary>β：素材存在才加载体素，缺文件时跳过而不是让整局加载失败。</summary>
    private void LoadVoxelUnitIfPresent(Ra2AssetLibrary library, Palette palette, string type, string fileName)
    {
        // 与 LoadVoxelUnit 采用同一映射。逻辑名对应的文件可能不存在（如 DTRUCK → TRUCKA）。
        if (UnitArtRules.Get(type) != null) fileName = UnitArtRules.VoxelNameFor(type);
        if (library.Contains(fileName)) LoadVoxelUnit(library, palette, type, fileName);
    }
#endif

    /// <summary>
    /// 载入车体美术：文件名优先取 art 规则（Image=），多肢体按 HVA 摆位后合成一张精灵。
    /// 第 0 帧按 32 个朝向预热，其余帧在第一次绘制时再烘。
    /// </summary>
    private void LoadVoxelUnit(Ra2AssetLibrary library, Palette palette, string type, string fileName,
        string? artKey = null)
    {
        var artRule = UnitArtRules.Get(type);
        var vxlName = artRule is null ? fileName : UnitArtRules.VoxelNameFor(type);
        var hvaName = artRule is null ? HvaSidecar(fileName) : UnitArtRules.HvaNameFor(type);

        if (IgnoresHva(type))
            hvaName = null;

        if (TryLoadMeshUnit(type, palette, out var preserveFootprint))
        {
            // 只取原素材肢体包围盒，不预烘体素帧。美术替换保留与原 VXL 相同的通行尺寸。
            if (preserveFootprint && artKey == null && library.Contains(vxlName))
            {
                var original = VoxelUnitArt.Load(library, vxlName, hvaName, palette, _voxelVpl,
                    Unit.Facings, UnitBrightness, limb => CellWidthFor(limb, type));
                if (original != null) RegisterUnitFootprint(type, original);
            }
            return;
        }

        var art =
#if NEX_BETA
            _crashModelFolder != null && type == _crashType && artKey == null
            ? VoxelUnitArt.LoadCrashPreview(_crashModelFolder, palette, _voxelVpl, UnitBrightness)
            :
#endif
            VoxelUnitArt.Load(library, vxlName, hvaName, palette, _voxelVpl, Unit.Facings, UnitBrightness,
            limb => CellWidthFor(limb, type))
            ?? throw new InvalidDataException($"ra2.mix 中找不到 {vxlName}");

        CacheVoxelBody(type,vxlName,art,palette,artKey);
#if NEX_BETA
        if (artKey == null)
            CacheVoxelBody(type,vxlName,art.WithPalette(_enemyVoxelColors),_enemyVoxelColors,EnemyArtKey(type));
#endif
    }

    private void CacheVoxelBody(string type,string vxlName,VoxelUnitArt art,Palette palette,string? artKey)
    {
        var key = artKey ?? type;
#if NEX_BETA
        if (UnitRules.Get(type) is { Aircraft:true })
        {
            string profile = _crashModelFolder!=null && type==_crashType && artKey==null ? "f22" : type;
            art.PrepareFailure(FlightCrashSystem.For(profile,UnitRules.Get(type)?.Helicopter==true), profile);
        }
#endif
        _unitArts[key] = art;
        _voxelSprites[key] = CompositeSprites(art, vxlName);

        // 多帧模型（直升机旋翼）在加载阶段就把整圈帧烘完，避免进游戏后第一次转起来时集中烘焙造成卡顿
        art.PrebakeFrames();

        // 顶视影子（从模型顶部竖直投到地面的轮廓）也提前烘好：第一次画到时才不会卡一下。
        // 直升机的旋翼、坦克的车体都走这条路，地面上的影子才是俯视轮廓而不是侧视剪影
        art.PrebakeGroundShadow();

        // 残骸仍用烧黑的第 0 帧主体，保持原有的残骸表现
        var limb = art.PrimaryLimb(0);
#if NEX_BETA
        // β：只登记烘焙函数，等到真的画到这辆车的残骸时再烘它当前那一个朝向
        var wreckCellWidth = CellWidthFor(limb, type);
        _wreckSprites[key] = WreckArt.Lazy(Unit.Facings, facing =>
            VoxelSprite.BakeFacing(limb, palette, wreckCellWidth, facing, Unit.Facings, _voxelVpl, WreckBrightness));
#else
        _wreckSprites[key] = WreckArt.FromArray(VoxelSprite.Bake(limb, palette, CellWidthFor(limb, type), Unit.Facings,
            _voxelVpl, WreckBrightness));
#endif

        // 按车体的俯视轮廓折算占地尺寸：换用更大的 VXL 时占地自动跟着变，
        // 不用再去改 UnitCatalog 里的表
        if (artKey == null) RegisterUnitFootprint(type, art);
    }

#if NEX_BETA
    private Palette _enemyVoxelColors = null!;
#endif
    /// <summary>红方车体和部件使用统一的键后缀，和玩家选择的国家无关。</summary>
    private const string EnemyArtKeySuffix = "@enemy";

    private readonly Dictionary<string, string> _enemyArtKeys = new(StringComparer.Ordinal);
    private string EnemyArtKey(string type)
    {
        if (!_enemyArtKeys.TryGetValue(type, out var key))
            _enemyArtKeys.Add(type, key = type + EnemyArtKeySuffix);
        return key;
    }

    /// <summary>
    /// 舰载型与机场型是同一架飞机：模型、图标都直接复用基础机型的那一套，
    /// 这里把舰载型号映射回基础类型，各处按类型查美术时就不会落空。
    /// </summary>
    private static string BaseAircraftArtType(string type) => type switch
    {
        ProductCatalog.CarrierIntruderType => ProductCatalog.IntruderType,
        ProductCatalog.CarrierBlackEagleType => ProductCatalog.BlackEagleType,
        _ => type,
    };

    /// <summary>先按型号与动作选外观，再按单位归属选颜色。</summary>
    private string ArtKeyOf(Unit unit)
    {
#if NEX_BETA
        if(_hornetArt is {} strike && unit.CarrierStrike && unit.WeaponName==BattleMedia.Setting("StrikePayload"))
            return unit.Owner==EnemyOwner&&_voxelSprites.ContainsKey(EnemyArtKey(strike))?EnemyArtKey(strike):strike;
        var type = BaseAircraftArtType(ModelTypeOf(unit));
#else
        var type = BaseAircraftArtType(unit.Type);
#endif
        return unit.Owner == EnemyOwner && _voxelSprites.ContainsKey(EnemyArtKey(type))
            ? EnemyArtKey(type)
            : type;
    }

    /// <summary>
    /// 炮塔、炮管等部件的体素键：敌方有单独烘焙的一套（@enemy）就用那一套，
    /// 没烘过（或素材缺失）时退回类型键，与车体共用的旧行为保持一致。
    /// </summary>
    private string PartArtKeyOf(Unit unit, Dictionary<string, VoxelSprite[]> parts)
    {
#if NEX_BETA
        var type = ModelTypeOf(unit);
#else
        var type = unit.Type;
#endif
        if (unit.Owner != EnemyOwner) return type;
        var key = EnemyArtKey(type);
        return parts.ContainsKey(key) ? key : type;
    }

    /// <summary>把一份美术的第 0 帧按全部朝向烘成旧接口使用的数组。</summary>
    private static VoxelSprite[] CompositeSprites(VoxelUnitArt art, string name)
    {
        var sprites = new VoxelSprite[art.Facings];
        for (var facing = 0; facing < sprites.Length; facing++)
        {
            sprites[facing] = art.GetSprite(0, facing)
                ?? throw new InvalidDataException($"无法烘焙 {name} 的朝向 {facing}");
        }

        return sprites;
    }

    /// <summary>与 VXL 同名的 HVA 文件，例如 gtnk.vxl → gtnk.hva。</summary>
    private static string HvaSidecar(string vxlName) => Path.ChangeExtension(vxlName, ".hva");

    /// <summary>
    /// 不套 HVA 的载具。这些 .hva 只有一个肢体、一帧、没有动画，平移量恰好是「包围盒中心的相反数」——
    /// 作者是用它把整车重新居中，而不是摆位。本引擎本来就把模型原点对准格子中心，
    /// 再叠加这份平移，整车反而离开自己占的格子：cmin 下沉约 50 体素（近两格），gtnk 下沉约 10 像素。
    /// 车体、炮塔、炮管共用同一个平移，所以三者一起跳过，相互之间仍然对齐。
    /// 顺带也消除了「活着」与「残骸」两套贴图的落点差：残骸本来用的就是未套 HVA 的原始肢体。
    /// </summary>
    private static bool IgnoresHva(string type) =>
#if NEX_BETA
        BattleMedia.WeaponEffects && BattleMedia.Flag("WeaponIgnoreHva",type) ||
#endif
        type is "harv" or "gtnk";

    /// <summary>
    /// 由体素包围盒换算出该类型的占地尺寸（格）：X 是车头方向，Y 是横向，
    /// 于是长 = SizeX、宽 = SizeY，载具旋转时占地矩形跟着转。
    /// 想给某个单位固定成 1×2 之类的方块占地，改 UnitCatalog 里的手动表即可。
    /// </summary>
    private void RegisterUnitFootprint(string type, VoxelUnitArt art)
    {
        var limb = art.PrimaryLimb(0);
        var cellsPerVoxel = CellWidthFor(limb, type) / TileWidth / VoxelSprite.VoxelsPerCell;
        var (length, width) = art.FootprintExtents(0);
        UnitCatalog.RegisterFootprint(type, width * cellsPerVoxel, length * cellsPerVoxel);
    }

    /// <summary>炮塔独立烘焙，绘制时与车体共用同一个脚点锚点；素材缺失时直接跳过。</summary>
    private void LoadVoxelTurret(Ra2AssetLibrary library, Palette palette, string type, string fileName,
        string? artKey = null)
    {
        bool referenceOnly = _meshTypes.Contains(type);
        if (referenceOnly && !_referenceTurret.Contains(type)) return;

        var artRule = UnitArtRules.Get(type);

        // art 里 Turret=no 的单位即使目录里恰好有 <Image>tur.vxl 也不该挂炮塔
        if (artRule is { HasTurret: false })
            return;

        var vxlName = artRule is null ? fileName : UnitArtRules.TurretVoxelNameFor(type);
        var hvaName = IgnoresHva(type) ? null : HvaSidecar(vxlName);

        var art = VoxelUnitArt.Load(library, vxlName, hvaName, palette, _voxelVpl,
            Unit.TurretFacings, UnitBrightness, limb => CellWidthFor(limb, type));
        if (art is null)
            return;

        if (referenceOnly)
        {
            RegisterTurretMount(type, art, artKey);
            return;
        }
        CacheVoxelTurret(library, type,vxlName,art,palette,artKey);
#if NEX_BETA
        if (artKey == null || artKey == type)
            CacheVoxelTurret(library, type,vxlName,art.WithPalette(_enemyVoxelColors),_enemyVoxelColors,EnemyArtKey(type));
#endif
    }

    private void CacheVoxelTurret(Ra2AssetLibrary library, string type,string vxlName,VoxelUnitArt art,Palette palette,string? artKey)
    {
        var key = artKey ?? type;
        _turretArts[key] = art;
        _turretSprites[key] = CompositeSprites(art, vxlName);

        // 炮塔开火动画：光棱坦克的 sreftur1~3.vxl 就在 ra2.mix 的 local 里，
        // 开火后按序号逐帧替换炮塔模型；缺任何一帧就整套放弃，退回静态炮塔。
        if (UnitArtRules.Get(type) is { TurretAnimFrames: > 0 } artRule)
            LoadTurretAnimationFrames(library, palette, type, key, vxlName, artRule.TurretAnimFrames);

        var limb = art.PrimaryLimb(0);
#if NEX_BETA
        var wreckCellWidth = CellWidthFor(limb, type);
        _wreckTurrets[key] = WreckArt.Lazy(Unit.TurretFacings, facing =>
            VoxelSprite.BakeFacing(limb, palette, wreckCellWidth, facing, Unit.TurretFacings, _voxelVpl, WreckBrightness));
#else
        _wreckTurrets[key] = WreckArt.FromArray(VoxelSprite.Bake(limb, palette, CellWidthFor(limb, type), Unit.TurretFacings,
            _voxelVpl, WreckBrightness));
#endif

        RegisterTurretMount(type, art, artKey);
    }

    private void RegisterTurretMount(string type, VoxelUnitArt art, string? artKey)
    {
#if NEX_BETA
        if((artKey == null || artKey == type) && BattleMedia.UseBarrel(type))
            BattleMedia.RegisterBarrels(type,art.MuzzleTips(false,TileWidth*.5f));
#endif
        var limb = art.PrimaryLimb(0);
        // 没有单独炮管体素的单位（IFV、磁能坦克）用炮塔尖端估炮口，避免闪光压在车体中心；
        // 炮口长度是类型自身的属性，@enemy 版本与基础版完全相同，不再重复登记
        if (artKey is null && UnitCatalog.MuzzleLengthFor(type) <= 0f)
        {
            var cellsPerVoxel = CellWidthFor(limb, type) / TileWidth / VoxelSprite.VoxelsPerCell;
            UnitCatalog.RegisterMuzzleLength(type, art.MaxTipX(0) * cellsPerVoxel);
        }
    }

    /// <summary>
    /// 多功能步兵车另外三个原版炮塔：fvtur1.vxl（机枪）、fvtur2.vxl（维修臂）、fvtur3.vxl（高科技）。
    /// 0 号导弹炮塔仍由 <see cref="LoadVoxelTurret"/> 按默认 fvtur.vxl 装载。
    /// </summary>
    private void LoadIfvModeTurrets(Ra2AssetLibrary library, Palette palette)
    {
        if (_meshTypes.Contains("fv"))
            return;

        for (var mode = 1; mode <= 3; mode++)
        {
            var vxlName = $"fvtur{mode}.vxl";
            var art = VoxelUnitArt.Load(library, vxlName, null, palette, _voxelVpl,
                Unit.TurretFacings, UnitBrightness, limb => CellWidthFor(limb, "fv"));
            if (art is null)
                continue;

#if NEX_BETA
            var red = art.WithPalette(_enemyVoxelColors);
            var redKey = (EnemyArtKey("fv"),mode);
            _modeModels[redKey] = red;
            _ifvModeTurrets[redKey] = CompositeSprites(red, vxlName);
            _modeModels[("fv",mode)] = art;
#endif
            _ifvModeTurrets[("fv",mode)] = CompositeSprites(art, vxlName);
        }
    }

    /// <summary>
    /// 炮塔开火动画：按 &lt;炮塔基名&gt;1.vxl、2.vxl … 逐帧装载整套炮塔精灵（光棱坦克为 sreftur1~3）。
    /// 任意一帧缺失就放弃整套动画，退回静态炮塔，避免播到一半换模型。
    /// </summary>
    private void LoadTurretAnimationFrames(Ra2AssetLibrary library, Palette palette, string type, string key, string turretVxl, int frames)
    {
        var stem = Path.GetFileNameWithoutExtension(turretVxl);
        var stages = new VoxelSprite[frames][];
#if NEX_BETA
        var stageArts = new VoxelUnitArt[frames];
#endif

        for (var i = 0; i < frames; i++)
        {
            var vxlName = $"{stem}{i + 1}.vxl";
            var art = VoxelUnitArt.Load(library, vxlName, HvaSidecar(vxlName), palette, _voxelVpl,
                Unit.TurretFacings, UnitBrightness, limb => CellWidthFor(limb, type));

            if (art is null)
                return;

#if NEX_BETA
            stageArts[i] = art;
#endif
            stages[i] = CompositeSprites(art, vxlName);
        }

#if NEX_BETA
        for (var i = 0; i < frames; i++) _stageModels[(key,i)] = stageArts[i];
#endif
        _turretAnimSprites[key] = stages;
    }

    /// <summary>炮管与炮塔同坐标系、同锚点，只是单独一个体素文件；同时登记炮口长度。</summary>
    private void LoadVoxelBarrel(Ra2AssetLibrary library, Palette palette, string type, string fileName,
        string? artKey = null)
    {
        if (_meshTypes.Contains(type))
            return;

        var artRule = UnitArtRules.Get(type);

        if (artRule is { HasBarrel: false }
#if NEX_BETA
            && BattleMedia.Field("WeaponVehicleMounts",type)==null
#endif
            )
            return;

        var vxlName = artRule is null ? fileName : UnitArtRules.BarrelVoxelNameFor(type);
        var hvaName = IgnoresHva(type) ? null : HvaSidecar(vxlName);

        var art = VoxelUnitArt.Load(library, vxlName, hvaName, palette, _voxelVpl,
            Unit.TurretFacings, UnitBrightness, limb => CellWidthFor(limb, type));
        if (art is null)
            return;

        CacheVoxelBarrel(type,vxlName,art,palette,artKey);
#if NEX_BETA
        if (artKey == null || artKey == type)
            CacheVoxelBarrel(type,vxlName,art.WithPalette(_enemyVoxelColors),_enemyVoxelColors,EnemyArtKey(type));
#endif
    }

    private void CacheVoxelBarrel(string type,string vxlName,VoxelUnitArt art,Palette palette,string? artKey)
    {
        var key = artKey ?? type;
        _barrelArts[key] = art;
#if NEX_BETA
        if(key==type && BattleMedia.UseBarrel(type))
            BattleMedia.RegisterBarrels(type,art.MuzzleTips((UnitRules.Get(type)?.Salvo??1)>1,TileWidth*.5f));
#endif
        _barrelSprites[key] = CompositeSprites(art, vxlName);

        var limb = art.PrimaryLimb(0);
#if NEX_BETA
        var wreckCellWidth = CellWidthFor(limb, type);
        _wreckBarrels[key] = WreckArt.Lazy(Unit.TurretFacings, facing =>
            VoxelSprite.BakeFacing(limb, palette, wreckCellWidth, facing, Unit.TurretFacings, _voxelVpl, WreckBrightness));
#else
        _wreckBarrels[key] = WreckArt.FromArray(VoxelSprite.Bake(limb, palette, CellWidthFor(limb, type), Unit.TurretFacings,
            _voxelVpl, WreckBrightness));
#endif

        // 双管单位（天启）：把炮管体素按 y 中线切成左右两半各烘一套精灵，
        // 绘制时两根炮管才能按随机顺序各自后坐；单管单位继续用整根炮管。
        if ((UnitRules.Get(type)?.Salvo ?? 1) > 1)
        {
#if NEX_BETA
            _splitModels[key] = (new VoxelSurface(limb.SliceHalfByY(false), palette, _voxelVpl, UnitBrightness),
                new VoxelSurface(limb.SliceHalfByY(true), palette, _voxelVpl, UnitBrightness),
                VoxelSurface.LimbMatrix(HvaTransform.Identity, CellWidthFor(limb, type)));
#endif
            _barrelHalves[key] = (
                VoxelSprite.Bake(limb.SliceHalfByY(false), palette, CellWidthFor(limb, type), Unit.TurretFacings, _voxelVpl,
                    UnitBrightness),
                VoxelSprite.Bake(limb.SliceHalfByY(true), palette, CellWidthFor(limb, type), Unit.TurretFacings, _voxelVpl,
                    UnitBrightness));
        }

        // 炮口长度 = 炮管包围盒在 +X 方向的最远点，换算成格；炮口闪光就落在真正的枪口。
        // 它与调色板无关，@enemy 版本不再重复登记
        if (artKey is null)
        {
            var cellsPerVoxel = CellWidthFor(limb, type) / TileWidth / VoxelSprite.VoxelsPerCell;
            UnitCatalog.RegisterMuzzleLength(type, art.MaxTipX(0) * cellsPerVoxel);
        }
    }

    /// <summary>
    /// 尝试用 mesh 资产目录下的同名 glTF/GLB 模型替代 VXL/SHP。
    /// 只处理 mesh-units.txt 清单里列出的单位类型：清单为空时一份模型都不会加载，
    /// 原有 VXL 与 SHP 的单位保持原样，三种素材格式并列共存。
    /// 节点名里带 turret 的拆成炮塔、带 barrel/gun 的拆成炮管，其余当车体，
    /// 三块共用同一投影。Beta 可通过同名 .mesh.ini 选择车身尺寸、炮塔轴心和法线贴图。
    /// 方向数跟随 Unit，Beta 残骸按需烘焙。
    /// </summary>
    private bool TryLoadMeshUnit(string type, Palette palette, out bool preserveFootprint)
    {
        preserveFootprint = false;
        if (!IsMeshUnitEnabled(type))
            return false;

        var path = FindMeshAsset(type);
        if (path is null)
            return false;

        Dictionary<int,MeshScene> scenes;
        var profile = MeshUnitProfile.Load(path, WriteMeshInfo);
#if !NEX_BETA
        if (profile.BetaOnly) return false;
        profile = MeshUnitProfile.Legacy;
#endif
        try
        {
            scenes = MeshScene.ParseVariants(File.ReadAllBytes(path), Path.GetDirectoryName(path) ?? "",
                profile.NormalStrength > 0f, Math.Max(profile.TurretScenes, profile.UnloadScene), WriteMeshInfo);
        }
        catch (Exception exception)
        {
            // 单个模型损坏不该拖垮整局游戏：记一条日志，继续用原版 VXL
            WriteMeshLog(type, path, exception);
            return false;
        }

        var scene = scenes[0];
        if (scene.Parts.Count == 0)
            return false;

        // UE 之类工具导出的 glb 经常只留几何、把材质和图集丢掉，模型会渲染成纯白。
        // 同目录下放一张 <类型>.png 就当作基础色贴图补回去，模型自带贴图时以模型为准。
        if (LoadMeshSidecarTexture(type, path) is { } sidecarTexture)
        {
            foreach (int index in new List<int>(scenes.Keys))
                scenes[index] = ApplyTexture(scenes[index], sidecarTexture);
            scene = scenes[0];
        }

        var unit = BakeMeshUnit(type, path, profile, scenes, palette, TileWidth * Zoom * VoxelScale);
        preserveFootprint = profile.VoxelFootprint;
        if (profile.VoxelFootprint && unit.HasTurret && !unit.HasBarrel)
            _referenceTurret.Add(type);
        if (unit.HasBarrel)
        {
            UnitCatalog.RegisterMuzzleLength(type, unit.LegacyMuzzleLength);
#if NEX_BETA
            if (BattleMedia.UseBarrel(type) && unit.ProjectTip(TileWidth * VoxelScale, TileWidth * .5f) is { } tip)
            {
                var port = new FireOffset(tip.X, tip.Y, tip.Z);
                if (profile.CenterBody)
                    BattleMedia.RegisterAnchoredBarrel(type, port, unit.Model.Placement.World(TileWidth * VoxelScale, TileWidth * .5f));
                else
                    BattleMedia.RegisterBarrels(type, port);
                WriteMeshInfo(FormattableString.Invariant($"{type} cap=({tip.X:F4},{tip.Y:F4},{tip.Z:F3})"));
            }
#endif
        }

        UnitCatalog.RegisterFootprint(type, unit.Width, unit.Length);
        if (profile != MeshUnitProfile.Legacy)
            WriteMeshInfo(FormattableString.Invariant($"{type} mesh center=({unit.Bounds.CenterX:F3},{unit.Bounds.CenterY:F3}) span={unit.Bounds.ExtentXy:F3} scale={profile.VisualScale:F3} normals={unit.NormalParts}/{scene.Parts.Count} strength={profile.NormalStrength:F3} footprint={unit.Length:F4}x{unit.Width:F4} voxelFootprint={profile.VoxelFootprint}"));

        _meshTypes.Add(type);
        WriteMeshInfo($"{type} <- {path}（{scene.Parts.Count} 块网格）");
        return true;
    }

    /// <summary>mesh 部件的烧黑精灵：β 版按朝向惰性烘焙，α 版照旧整表预烘。</summary>
    private static WreckArt MeshWreck(MeshModel model, Predicate<MeshPart> include, float cellWidth, int directions)
    {
#if NEX_BETA
        return WreckArt.Lazy(directions, facing => model.BakeFacing(
            include, MathF.PI * 2f * facing / directions, cellWidth, WreckBrightness));
#else
        return WreckArt.FromArray(model.Bake(include, cellWidth, directions, WreckBrightness));
#endif
    }

    /// <summary>
    /// 把布景里出现的单位类型扫一遍：凡是 mesh 资产目录下带 <type>.seq.json 的，
    /// 都在进游戏时把动作图集读成纹理，避免第一次开火时才卡一下。
    /// </summary>
    private void LoadSequenceUnits()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var unit in _world.Units)
        {
            if (seen.Add(unit.Type))
                TryGetSequenceArt(unit.Type, out _);
        }
    }

    /// <summary>
    /// 取某个类型的动作序列美术。第一次询问时查磁盘，之后走正/负缓存；
    /// 只有同目录存在 <type>.seq.json 才启用，其余单位继续用 VXL / SHP / 静态 mesh。
    /// </summary>
    private bool TryGetSequenceArt(string type, out SequenceUnitArt art)
    {
        if (_sequenceArts.TryGetValue(type, out art!))
            return true;

        if (_sequenceArtMisses.Contains(type))
            return false;

        var path = FindSequenceAsset(type);
        if (path is null)
        {
            _sequenceArtMisses.Add(type);
            return false;
        }

        try
        {
            art = SequenceUnitArt.Load(path);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException
            or JsonException or NotSupportedException)
        {
            WriteMeshLog(type, path, exception);
            _sequenceArtMisses.Add(type);
            return false;
        }

        _sequenceArts[type] = art;

        // 占地按整份动作的目标格数登记：动画图集烘进去的尺寸就是 1 倍缩放下的格数
        UnitCatalog.RegisterFootprint(type, art.TargetCells, art.TargetCells);
        WriteMeshInfo($"{type} <- {path}（{art.Actions.Count} 个动作）");
        return true;
    }

    /// <summary>动作序列清单的位置：和 glTF/GLB 单位共用同一套 mesh 资产目录。</summary>
    private static string? FindSequenceAsset(string type)
    {
        foreach (var directory in MeshAssetDirectories())
        {
            var candidate = Path.Combine(directory, type + ".seq.json");
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    /// <summary>
    /// mesh 资产目录：环境变量 NEX_ASSETS 优先，其次可执行文件旁、
    /// 仓库根和工作目录下的 assets/mesh/units。同名 .glb 优先于 .gltf。
    /// 和 assets/units 分开存放，VXL/SHP 散装素材不受影响。
    /// </summary>
    private static string? FindMeshAsset(string type)
    {
        foreach (var directory in MeshAssetDirectories())
        {
            foreach (var extension in new[] { ".glb", ".gltf" })
            {
                var candidate = Path.Combine(directory, type + extension);
                if (File.Exists(candidate))
                    return candidate;
            }
        }

        return null;
    }

    private static IEnumerable<string> MeshAssetDirectories()
    {
        var overrideDirectory = Environment.GetEnvironmentVariable("NEX_ASSETS");
        if (!string.IsNullOrWhiteSpace(overrideDirectory))
        {
            yield return overrideDirectory;
            // 独立试装清单（包括空清单）不能混入已安装车型。
            if (File.Exists(Path.Combine(overrideDirectory, "mesh-units.txt"))) yield break;
        }

        var baseDirectory = AppContext.BaseDirectory;
        yield return Path.Combine(baseDirectory, "assets", "mesh", "units");
        yield return Path.GetFullPath(Path.Combine(baseDirectory, "..", "..", "..", "..", "assets", "mesh", "units"));
        yield return Path.Combine(Directory.GetCurrentDirectory(), "assets", "mesh", "units");
#if NEX_BETA
        // FrontierBuild 的产物目录比 bin/Beta 深，使用启动器传入的同一套素材根。
        var game = Environment.GetEnvironmentVariable("RA2_DIR");
        if (!string.IsNullOrWhiteSpace(game) && Directory.Exists(game) &&
            Directory.GetParent(game) is { } assets)
            yield return Path.Combine(assets.FullName, "mesh", "units");
#endif
    }

    /// <summary>
    /// 该单位是否在 mesh-units.txt 清单里登记过。清单每个非空行写一个单位类型，
    /// 行尾可用 # 写注释；不带清单时返回 false，也就是说原版素材永远是默认选项。
    /// </summary>
    private bool IsMeshUnitEnabled(string type)
    {
        if (!_meshManifestLoaded)
        {
            _meshManifestLoaded = true;
            foreach (var directory in MeshAssetDirectories())
            {
                var manifest = Path.Combine(directory, "mesh-units.txt");
                if (!File.Exists(manifest))
                    continue;

                foreach (var rawLine in File.ReadAllLines(manifest))
                {
                    var line = rawLine;
                    var comment = line.IndexOf('#');
                    if (comment >= 0)
                        line = line[..comment];

                    line = line.Trim();
                    if (line.Length > 0)
                        _meshEnabledTypes.Add(line);
                }
            }
        }

        return _meshEnabledTypes.Contains(type);
    }

    /// <summary>模型解析失败时写一条日志；日志本身也写不出来就静默放过。</summary>
    private static void WriteMeshLog(string type, string path, Exception exception)
        => WriteMeshInfo($"{type} <- {path}{Environment.NewLine}{exception}");

    /// <summary>把 mesh 加载情况追加到 %TEMP%\nex-mesh.log，方便确认哪个单位走了模型替换。</summary>
    private static void WriteMeshInfo(string line)
    {
        try
        {
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "nex-mesh.log"),
                $"[{DateTime.Now:HH:mm:ss}] {line}{Environment.NewLine}");
        }
        catch (IOException)
        {
        }
    }

    /// <summary>
    /// 模型同目录下的同名 PNG，例如 foo.glb 配 foo.png。
    /// 只给「模型自己没带贴图」的部件兜底；解码失败就当没有，不让一张图拖垮整个单位。
    /// </summary>
    private static DecodedImage? LoadMeshSidecarTexture(string type, string modelPath)
    {
        var directory = Path.GetDirectoryName(modelPath);
        if (string.IsNullOrEmpty(directory))
            return null;

        var path = Path.Combine(directory, type + ".png");
        if (!File.Exists(path))
            return null;

        try
        {
            var image = PngDecoder.Decode(path);
            WriteMeshInfo($"{type} 贴图 <- {path}（{image.Width}×{image.Height}）");
            return image;
        }
        catch (Exception exception) when (exception is InvalidDataException or NotSupportedException
            or IOException or FormatException)
        {
            WriteMeshInfo($"{type} 贴图 {path} 解码失败：{exception.Message}");
            return null;
        }
    }

    /// <summary>把贴图挂到没有贴图的部件上；MeshPart 与 MeshMaterial 都是只读的，这里重建一份场景。</summary>
    private static MeshScene ApplyTexture(MeshScene scene, DecodedImage texture)
    {
        var textured = new MeshScene();
        foreach (var part in scene.Parts)
        {
            var material = part.Material.Texture is null
                ? part.Material.WithBaseTexture(texture)
                : part.Material;
            textured.Add(part.WithMaterial(material));
        }

        return textured;
    }

    /// <summary>
    /// 找体素专用调色板 voxels.vpl：环境变量 RA2_VPL 指向的文件优先（便于换一份调色板做对照），
    /// 其次 ra2.mix 里的 voxels.vpl，最后游戏目录里的散装文件。
    /// 都找不到就返回 null，体素继续用 unittem.pal 的色带切分。
    /// </summary>
    private static VplFile? LoadVoxelVpl(Ra2AssetLibrary library, string gameDirectory)
    {
        var overridePath = Environment.GetEnvironmentVariable("RA2_VPL");
        if (!string.IsNullOrWhiteSpace(overridePath))
        {
            // 显式关掉 .vpl：体素改用调色板自带的色带切分
            var text = overridePath.Trim();
            if (text.Equals("none", StringComparison.OrdinalIgnoreCase)
                || text.Equals("off", StringComparison.OrdinalIgnoreCase)
                || text == "0")
            {
                return null;
            }

            if (File.Exists(text))
                return VplFile.LoadFile(text);
        }

        // 换用别的 .vpl：RA2_VPL_NAME 既可以写 ra2.mix 里的名字，也可以写游戏目录下的文件名
        var name = Environment.GetEnvironmentVariable("RA2_VPL_NAME");
        if (string.IsNullOrWhiteSpace(name))
            name = "voxels.vpl";
        else
            name = name.Trim();

        var packed = library.LoadVpl(name);
        if (packed is not null)
            return packed;

        var loosePath = Path.Combine(gameDirectory, name);
        return File.Exists(loosePath) ? VplFile.LoadFile(loosePath) : null;
    }

#if NEX_BETA
    // 独立看岸模式停在离开局视野最近的潮线上，只播放海面，不推进战局。
    private void FocusCoast()
    {
        if (_launchMode=="citygallery"){FocusGallery();return;}
        if (_launchMode=="urban" && _map!=null)
        {
            // Independent of the gameplay camera. Offsets are native projection pixels.
            var parts=(Environment.GetEnvironmentVariable("NEX_URBAN_VIEW")??"").Split(',');
            int Arg(int i,int fallback)=>i<parts.Length && int.TryParse(parts[i],out var n)?n:fallback;
            _zoom=Math.Clamp(Arg(2,180),100,400)/100f;
            _cameraX=_viewOriginX+Arg(0,0)*Zoom-Width/2f;
            _cameraY=_viewOriginY+((_map.Width+_map.Height)*15+Arg(1,0))*Zoom-Height/2f;
            return;
        }
        if (_shoreline == null) return;
        if (FocusMarineView()) return;
        if (_launchMode == "riverbank" && _temperateView != null && _mapOrdinal == 42)
        {
            // 对齐《常温地形高清样板 02》河湾的投影中心和原生取景宽度。
            _zoom = MathF.Min(Width/640f,Height/360f);
            _cameraX = _viewOriginX + 103*30*_zoom - Width/2f;
            _cameraY = _viewOriginY + (285*15+15)*_zoom - Height/2f;
            return;
        }
        var best = float.PositiveInfinity;
        var center = ScreenToTile(SidebarLeft / 2, Height / 2);
        (int X, int Y)? focus = null;
        foreach (var (x,y,_) in _waterCells)
        {
            if (!_shoreline.IsBeach(x,y) || _shoreline.Patch(x,y) is not { } patch
                || MathF.Abs(patch[patch.Length / 2].Distance) > 0.28f) continue;
            var dx = x - center.X;
            var dy = y - center.Y;
            if (dx*dx + dy*dy >= best) continue;
            best = dx*dx + dy*dy;
            focus = (x,y);
        }
        if (focus is not { } target) return;
        _zoom = 1.8f;
        var point = TileToScreen(target.X, target.Y);
        _cameraX += point.X + TileHeight * Zoom - Width / 2f;
        _cameraY += point.Y - GroundLift(target.X, target.Y) - Height / 2f;
    }
#endif

    protected override void Update(float delta)
    {
#if NEX_BETA
        if (_studio!=null && !PumpStudio())return;
        if (_crashShotDirectory != null) delta = 1f / 30f;
        if (_ecoTrace) EcoFrame(ref delta);
        // 音效库的内部时钟用于「同一事件最小间隔」保护
        _sound?.Update(delta);
        if (_optionsOpen) { SilenceTerrainSounds(); UpdateBattleOptions(); return; }
        if (_mode==GameMode.Test && UpdateCampaignMedia(delta))return;
        JournalRequested = CommandSettings.Editor==null && Bindings.Pressed(Input,"NexJournal");
        if (CommandSettings.Editor==null && UpdateMediaBrowser(delta))
        {
            FadeBattleSources();
            if (_shotPath is not null && ++_frames>=_shotFrame)
            {
                CaptureFrame(_shotPath);
                Window.Close();
            }
            return;
        }
#endif

        if (_mode != GameMode.Test)
        {
            UpdateShell(delta);
            return;
        }

#if NEX_BETA
        BindPowers(_powerLook);
        if(_powerNotice>0)_powerNotice-=delta;
        CheckKeyboardWorld();
        _performance.Keys(Bindings.Pressed(Input,"NexPerformance"),Bindings.Pressed(Input,"NexLimit"));
        if (UpdateObserver(ref delta)) { SilenceTerrainSounds(); return; }
#endif
        _elapsed += delta;
#if NEX_BETA
        if(_weatherLab) _labClock.Advance(delta);
#endif

        if (_moveFlashLeft > 0f)
            _moveFlashLeft = MathF.Max(0f, _moveFlashLeft - delta);

#if NEX_BETA
        if ((_matchOver || TerrainPreview || _overview) && Input.IsKeyDown(Key.Escape))
#else
        if (Input.IsKeyDown(Key.Escape))
#endif
        {
#if NEX_BETA
            if (TerrainPreview) { Window.Close(); return; }
#endif
            ReturnToMenu(escapeHeld: true);
            return;
        }

#if NEX_BETA
        if (!_observing && _earth!=null && UpdateEarthOverview())
        {
            FadeBattleSources();
            return;
        }
#endif
        // Review moves only the camera. No battle input or world ticks after the outcome.
        if (_matchOver)
        {
#if NEX_BETA
            if (ReviewingResult)
            {
                PanBattleCamera(delta,true);
                ClampCamera();
            }
#endif
            return;
        }

        if (_crashShotDirectory != null) { UpdateSimulation(delta); return; }
#if NEX_BETA
        if (!_observing && !CampaignInputLocked) UpdateBattleInput(delta);
#else
        if (!_observing) UpdateBattleInput(delta);
#endif
#if NEX_BETA
        else ClampCamera();
        if (_optionsOpen || FlightUI && _avPaused) { SilenceTerrainSounds(); return; }
        if (_volcanic is { SeaAudio: {} seaSounds, Eruptions: {} bursts } terrain)
        {
            terrain.AdvanceSea(_elapsed);
            seaSounds.Step(this,bursts,delta);
        }
        if (TerrainPreview) { _gyreAudio.Silence(this); return; }
#endif
        UpdateSimulation(delta);
    }

    private void UpdateBattleInput(float delta)
    {
#if NEX_BETA
        PanBattleCamera(delta,false);
#else
        var speed = 600f * Zoom * delta;
        if (Input.IsKeyDown(Key.Left) || Input.IsKeyDown(Key.A))
            _cameraX -= speed;

        if (Input.IsKeyDown(Key.Right))
            _cameraX += speed;

        if (Input.IsKeyDown(Key.Up))
            _cameraY -= speed;

        if (Input.IsKeyDown(Key.Down) || Input.IsKeyDown(Key.S))
            _cameraY += speed;

#endif
        // 鼠标滚轮缩放主视图，锚点是光标下的那个世界点
#if NEX_BETA
        if (_weatherLab) { UpdateLabToggle(); UpdateLabTime(); }
        UpdateSidebar();
        if(DeckOn) UpdateFlightDeck(delta);
        if(FlightUI) UpdateAvionics();
#endif
        UpdateZoom();
#if NEX_BETA
        if (TerrainPreview)
        {
            if (_originalLunarGround != null) UpdateLunar(delta);
            if (_volcanic is { Rules.Flow: >0 }) _volcanic.Activity.Input(Input.IsKeyDown(Key.Space));
            ClampCamera();
            _sea.Update(delta, _world.Weather);
            if (_shotPath != null && ++_frames >= _shotFrame)
            {
                CaptureFrame(_shotPath);
                Window.Close();
            }
            return;
        }
#endif

#if !NEX_BETA
        // Q/W/E/R 切换侧边栏页签：主建造栏、防御、步兵、载具
        UpdateTabHotkeys();

        // B 键在按下瞬间切到当前页签的下一个建筑，走完最后一个之后退出建造模式
        var buildKeyDown = Input.IsKeyDown(Key.B);
        if (buildKeyDown && !_buildKeyHeld)
        {
            var items = SidebarItems;
            var index = BuildType is null ? -1 : Array.FindIndex(items, item => item.StructureType == BuildType);
            var next = index + 1;
            while (next < items.Length && items[next].StructureType is null)
                next++;

            BuildType = next >= items.Length ? null : items[next].StructureType;
            if (BuildType is not null)
            {
                _repairMode = false;
                _sellMode = false;
            }
        }
        _buildKeyHeld = buildKeyDown;

#endif
        // 落子被拒的红框按帧衰减，亮半秒后回到普通预览色
        if (_placementDeniedLeft > 0f)
            _placementDeniedLeft = MathF.Max(0f, _placementDeniedLeft - delta);

#if !NEX_BETA
        // D 键在按下瞬间让选中的 GI 展开/收起（rules.ini 的 Deployer=yes）。
        // 原版部署后不能移动、改用副武器开火，这里的行为一致。
        // D 不再是镜头右移键，横向移动改用右方向键。
        var deployKeyDown = Input.IsKeyDown(Key.D);
        if (deployKeyDown && !_deployKeyHeld)
        {
            foreach (var unit in _world.SelectedUnits)
            {
                // 直升机按 D 是落地/起飞开关，其它单位仍是原版的部署
                if (unit.IsHelicopter)
                {
                    unit.ToggleHelicopterLanding();
                }
                else
                {
                    unit.ToggleDeploy();
                }
            }
        }
        _deployKeyHeld = deployKeyDown;

        // F 键让选中的运输船把人放下来：最后上船的先出来，一个一个下船
        var unloadKeyDown = Input.IsKeyDown(Key.F);
        if (unloadKeyDown && !_unloadKeyHeld)
        {
            foreach (var unit in _world.SelectedUnits)
                _world.OrderUnloadAll(unit);
        }
        _unloadKeyHeld = unloadKeyDown;
#endif

        // G 键切换步兵占地框架，核对图像与体积位置时打开，确认完关掉即可
#if !NEX_BETA
        var footprintKeyDown = Input.IsKeyDown(Key.G);
        if (footprintKeyDown && !_footprintKeyHeld)
            _showInfantryFootprint = !_showInfantryFootprint;
        _footprintKeyHeld = footprintKeyDown;

        // X 键先关闭现有轮盘，再按所选单位切换潜深或打开专属面板。
        var deckKeyDown = Input.IsKeyDown(Key.X);
        if (deckKeyDown && !_deckKeyHeld)
        {
            if (_mirageWheelOpen)
                CloseMirageWheel();
            else if (_weaponPickerOpen)
                CloseWeaponPicker();
            else if (!TryOpenMirageWheel() && !TryOpenWeaponPicker())
                ToggleCarrierDeckWheel();
        }
        _deckKeyHeld = deckKeyDown;

        // C 键：顺序切换选中飞机的武器（对地 ↔ 对空），天上飞行时也能用
        var cycleKeyDown = Input.IsKeyDown(Key.C);
        if (cycleKeyDown && !_cycleKeyHeld)
        {
            var aircraft = new List<Unit>();
            foreach (var unit in _world.SelectedUnits)
                if (unit.IsAircraft && !unit.IsDead && !unit.IsLoaded && unit.MaxAmmo > 0)
                    aircraft.Add(unit);

            if (aircraft.Count > 0)
                _world.CycleAircraftWeapon(aircraft);
        }
        _cycleKeyHeld = cycleKeyDown;
#endif

#if NEX_BETA
        _battleHandler ??= HandleBattleButton;
        Input.DispatchBattleButtons(_battleHandler);
#else
        if (Input.LeftPressed)
            HandleLeftClick();
        else if (Input.LeftReleased)
        {
            if (_wheelBoxSelecting)
                FinishDeckWheelBoxSelection();
            else if (_boxSelecting)
                FinishBoxSelection();
        }

#endif
        // 选中面板行高拖拽：按住期间每帧跟着光标改高度，松手结束
        if (_unitPanelResizeRow >= 0)
            UpdateUnitPanelResize();

        // 小地图按住拖动：松手前的每一帧都让镜头跟随光标
        UpdateMinimapDrag();

#if NEX_BETA
        if (_optionsOpen) return;
        FollowSubject();
#else
        UpdateControlGroups();
#endif

        // 右键：拖动就是平移主视图，单击（没拖动）才执行原来的取消 / 退出操作
        UpdateRightMouse();

        // 键盘平移、滚轮缩放、双击居中、小地图跳转都会改镜头，统一在这里夹回地图边界
        ClampCamera();
    }

    private void UpdateSimulation(float delta)
    {
#if NEX_BETA
        if (_superWeaponTargeting is { } target &&
            (target.IsDead || target.Owner != PlayerOwner || !target.IsSuperWeaponReady))
            _superWeaponTargeting = null;
#else
        UpdateProductionPanel(delta);
        UpdateSuperWeaponPanel(delta);
#endif

#if NEX_BETA
        ConnectCrashSurfaces();
        if (!_observing) AdvanceMotionLab(delta);
        AdvanceBattle(delta);
#else
        _world.Update(delta);
#endif

#if NEX_BETA
        // 世界这一帧攒下的音效（阵亡、建筑倒塌）在这里统一播掉
        PlayWorldSoundCues();
        AnnouncePower();
        UpdateBattleAudio(delta);
        UpdateSiteAudio();
        UpdateStructureDamageSounds();
        UpdateOpeningHints();
        if(DeckOn)RefreshConsoleOrders();
        UpdateAmbientSound();
#endif

        // 胜负由世界在每帧末尾结算：一出结果就冻结更新，让结算横幅停在屏幕上，
        // 同时把这一局的战报写进文件，关掉游戏后还能回看
        if (_world.Outcome != SkirmishOutcome.Ongoing && !_matchOver)
        {
            _matchOver = true;
#if NEX_BETA
            ResetBuildingChoice();
            _victoryClock=_elapsed;
            _displayCredits=_world.Credits;
            _creditRoll=_world.Credits;
            _noticeTime=0;
            LeaveObserver();
            FadeBattleSources();
            _campaignMedia?.Finish(_world.Outcome==SkirmishOutcome.Victory);
#endif
            SaveBattleReport();
        }

        // 风暴期间天空整体压暗，结束后平滑恢复；每落一道闪电闪一下
        var stormActive = _world.WeatherStorms.Count > 0;
#if NEX_BETA
        // 天气控制机的风暴：起势播前奏，之后每落一道雷补一记雷声
        if (stormActive && !_wasStormActive)
            _sound?.Play("WeatherIntro", 0.85f);
        _wasStormActive = stormActive;
#endif
        var darknessTarget = stormActive ? 0.5f : 0f;
        var darknessStep = delta * 0.9f;
        _weatherDarkness = _weatherDarkness < darknessTarget
            ? MathF.Min(darknessTarget, _weatherDarkness + darknessStep)
            : MathF.Max(darknessTarget, _weatherDarkness - darknessStep);
        if (_world.WeatherStrikeVersion != _lastWeatherStrikeVersion)
        {
            _lastWeatherStrikeVersion = _world.WeatherStrikeVersion;
            _weatherFlashLeft = WeatherFlashSeconds;
#if NEX_BETA
            _sound?.Play("WeatherStrike", 0.9f);
#endif
        }

#if NEX_BETA
        // 环境天气：推进地图上的雨丝、雪花与暴风雨闪电，数量随强度平滑增减。
        // 风向以世界层为准，表现层的风纹与飞行单位的受力用的是同一个方向
        var weatherAnchor = TileToScreen(0, 0);
        _weatherOverlay.SetView(_world, weatherAnchor.X, weatherAnchor.Y, Zoom, _maxTileLevel, _mapCells, (int)SidebarLeft, Height);
        if (_checkWeatherSurface)
        {
            _checkWeatherSurface = false;
            if (!_weatherOverlay.HasVortexSurface(_world.ColumnWeather.ColumnType))
            {
                _focusVortex = false;
                _world.SetWeather(WeatherType.Clear,0);
                _world.SnapWeather();
                _sea.SnapToTarget(WeatherType.Clear,0);
            }
        }
        _weatherOverlay.WindDirection = _world.WindDirection;
        UpdateAshWind(delta);
        _weatherOverlay.VortexFraction=_battleClock.Fraction;
        var observed=LocalWeather;
        _weatherOverlay.SetLocalSky(observed);
        _weatherOverlay.Update(delta, observed.Type, observed.Intensity, Width, Height);
        if (_focusVortex && _weatherLab && _world.Vortex.Active)
        {
            // 只在选中风柱时校正一次，随后玩家可以自由移走镜头。
            _focusVortex = false;
            var deltaView = _weatherOverlay.LabFrameCorrection();
            if (deltaView != default)
            {
                _cameraX += deltaView.X;
                _cameraY += deltaView.Y;
                ClampCamera();
            }
        }
        // 海面波浪：浪势跟着雨势慢慢涨落，潮汐自行起落；舰船与白浪花都读这一份状态
        // 降雨换档时粒子强度会重置为零。海况有自己的渐变速度，直接追踪目标，避免升级时先退浪。
        _sea.Update(delta, _world.Weather);
        _oceanMesh.Laboratory?.AdvanceFlow(_sea,_world.WindDirection);
        UpdateFleet(delta);
        if(_iceDrift!=null)AdvanceFloeRun(delta);
        UpdateWeatherAudio();
#endif

        // 命中与爆炸会在世界里生成短命特效；这里把它们翻译成留在地上的永久印记，
        // 同时留意建筑何时消失，好在原地撒出一片废墟焦痕
        SpawnDecalsFromEffects();
#if NEX_BETA
        long ecoStart=_ecoTrace?System.Diagnostics.Stopwatch.GetTimestamp():0;
        _wildlife?.Advance(delta);
        if (_ecoTrace) _ecoUpdateTicks=System.Diagnostics.Stopwatch.GetTimestamp()-ecoStart;
#endif
        TrackDestroyedStructures();

#if NEX_BETA
        _radarPower.Update(delta, _campaign?.RadarBlocked!=true && (_world.HasRadar(PlayerOwner) ||
            (_weatherLab || _revealMap) && _world.HasPower(PlayerOwner)));
        if(FlightUI)UpdateAvPower(delta);
        if(UseAlliedSignal)SampleAlliedSignal(delta);
#else
        _radarPower.Update(delta, _world.HasPower(PlayerOwner));
#endif

        RefreshLighting();

        // 坠机演示：按时间轴击落飞机并逐帧写出 BMP
        if (_crashShotDirectory is not null)
            UpdateCrashDemo(delta);

        // 抓帧模式：跑到指定帧后把画面写成 BMP 并退出
        if (_shotPath is not null && ++_frames >= _shotFrame)
        {
            CaptureFrame(_shotPath);
            Window.Close();
        }
    }

    // ---- 坠机演示抓帧（--crashshots，用于生成演示 GIF 与视觉回归） ----

    /// <summary>
    /// 抓帧专用。只创建一个单位，避免通过反复生成和击毁候选单位选择模式。
    /// </summary>
    private void SpawnCrashDemoPlane()
    {
        var center=_mapSize/2f;
        _world.Fog.RevealAll();
        var plane=_world.Spawn(_crashType,Scenario.PlayerOwner,center-8,center,4f);
        if(!plane.IsAircraft) throw new ArgumentException("演示需要已注册的飞行单位");
        plane.SetCrashPreview((CrashKind)_crashDemoMode,
            _crashModelFolder!=null ? "f22" : null);
        _crashDemoPlane=plane;
        plane.SetBodyAngle(-.12f);
        plane.TakeOff();
        plane.MoveTo(center+24,center-4);
    }

    /// <summary>坠机演示时间轴：起飞、击落、逐帧抓图，统一录到 7.7 秒。</summary>
    private void UpdateCrashDemo(float delta)
    {
        _crashDemoTime += delta;

        // 兜底：万一没有选中飞机或飞机一直不坠地，演示也不该把进程挂住
        if (_crashDemoTime >= 30f)
        {
            Window.Close();
            return;
        }

        if (!_crashDemoKilled && _crashDemoTime >= 2f && _crashDemoPlane is { } plane)
        {
            _crashDemoKilled = true;
            plane.TakeDamage(plane.MaxHp);
        }

        // 镜头跟着飞机走：惯性滑翔会飞出十几格，跟着拍才看得清轨迹与碎片
        if (_crashDemoPlane is { } tracked && !tracked.IsLoaded)
        {
            _zoom = _crashModelFolder == null ? 3.65f : 3.84f;
            var (screenX, screenY) = RawFeetPosition(tracked);
            float targetX = Width * (.47f + .025f * (tracked.IsDead ? tracked.CrashProgress : 0));
            float targetY = Height * .53f + AircraftHoverLift(tracked) * .93f;
            // 近地阶段固定跟随地面，让反弹高度在镜头里可见。
            if (tracked.IsDead && tracked.CrashMode == CrashKind.Skip)
            {
                float low = Math.Clamp((2.5f - tracked.Altitude) / 1.4f, 0, 1);
                targetY = float.Lerp(targetY, Height * .64f, low);
            }
            _cameraX += (screenX - targetX) * .39f;
            _cameraY += (screenY - targetY) * .39f;
        }

        if (_crashDemoKilled && _crashDemoPlane is { IsCrashing: false })
        {
            if (_crashDemoTime >= 7.7f)
            {
                Window.Close();
                return;
            }
        }

        // 固定步长，起飞后开始记录。
        if (_crashDemoTime >= 1.2f)
            CaptureFrame(Path.Combine(_crashShotDirectory!, $"f{_crashDemoShotIndex++:D4}.bmp"));
    }

#if NEX_BETA
    /// <summary>综合试验场的按钮：标签、天气类型与演示强度。</summary>
    private static readonly (string Label, WeatherType Type, float Intensity)[] WeatherLabButtons =
    {
        ("晴朗", WeatherType.Clear, 0f),
        ("刮风", WeatherType.Wind, 1f),
        ("小雨", WeatherType.LightRain, 0.6f),
        ("中雨", WeatherType.Rain, 0.8f),
        ("大雨", WeatherType.HeavyRain, 0.9f),
        ("暴雨", WeatherType.Rainstorm, 1f),
        ("小雪", WeatherType.LightSnow, 0.6f),
        ("中雪", WeatherType.Snow, 0.8f),
        ("大雪", WeatherType.HeavySnow, 0.9f),
        ("暴风雪", WeatherType.Blizzard, 1f),
        ("暴风雨", WeatherType.Storm, 1f),
        ("沙尘暴", WeatherType.Sandstorm, 1f),
        ("极热", WeatherType.Heat, 1f),
        ("雾霾", WeatherType.Smog, 0.9f),
        ("极光", WeatherType.Aurora, 1f),
        ("冰雹", WeatherType.Hail, 1f),
        ("酸雨", WeatherType.AcidRain, 0.9f),
        ("龙卷风", WeatherType.Tornado, 1f),
        ("尘卷风", WeatherType.DustDevil, 1f),
        ("火龙卷", WeatherType.FireWhirl, 1f),
        ("海龙卷", WeatherType.Waterspout, 1f),
        ("电磁风暴", WeatherType.ElectromagneticStorm, 1f),
    };

    /// <summary>风向按钮：8 向，顺序与屏幕罗盘一致（上、右上、右、右下、下、左下、左、左上）。</summary>
    private static readonly string[] WindDirectionLabels =
    {
        "上", "右上", "右", "右下", "下", "左下", "左", "左上",
    };

    private float LabDirPanelTop => LabPanelTop + LabPanelHeight + 12f;
    private const float LabDirPanelWidth = 580f;
    private const float LabDirPanelHeight = 132f;
    private const float LabDirButtonWidth = 104f;
    private const float LabDirButtonHeight = 34f;
    private const float LabDirRowStep = 42f;
    private const int LabDirColumns = 4;

    private const float LabPanelLeft = 22f;
    private float LabPanelTop => _performance.Visible ? 140f : 22f;
    private const float LabPanelWidth = 580f;
    private float LabPanelHeight => (HasOceanSites ? 352f : 310f)+(HasRanges?(_rangeIndex>=12?82f:40f):0f);
    private const float LabButtonWidth = 104f;
    private const float LabButtonHeight = 40f;
    private const float LabButtonGap = 8f;
    private const float WeatherButtonHeight = 31f;
    private const float LabRowStep = 36f;
    private const int LabColumns = 5;

    // 五境前哨仅在手动气象或命令行预览下允许选点。自动排程仍使用世界内的独立选点。
    private bool FrontierWeatherPreview => InFrontier && (_weatherOption!=null || FlightUI && _avManual);

    private bool HandleWeatherLabClick()
    {
        if (!_weatherLab && !FrontierWeatherPreview)
            return false;

        if (_weatherLab && OverLabToggle)
        {
            ToggleLabPanel();
            return true;
        }
        if (Input.IsKeyDown(Key.Control) && Input.IsKeyDown(Key.Shift) && !IsPointerOverInterface()
            && (!_weatherLab || _labHidden || Input.MouseX<LabPanelLeft || Input.MouseX>=LabPanelLeft+LabPanelWidth
                || Input.MouseY<LabPanelTop || Input.MouseY>=LabDirPanelTop+LabDirPanelHeight)
            && WeatherEvents.Find(_world.ColumnWeather.ColumnType) is { Enabled:true,Vortex:true,Impact.LabPlacement:true } point)
        {
            if (_weatherOverlay.PlaceVortex(Input.MouseX,Input.MouseY,point.Type))
                _focusVortex=false;
            return true;
        }
        if (!_weatherLab || _labHidden) return false;

        if (HandleLabTime()) return true;
        if (_map is not null && HandleLabViewClick()) return true;
        var hit = HitTestWeatherLab(Input.MouseX, Input.MouseY);
        if (hit >= 0)
        {
            var (_, type, intensity) = WeatherLabButtons[hit];
            if(!WeatherEvents.Schedule[type].Enabled)return true;
            if (WeatherEvents.Find(type) is { } profile)
            {
                if (!profile.Enabled || profile.Vortex && !_weatherOverlay.HasVortexSurface(type)) return true;
                intensity = profile.Preview;
            }
            if (WeatherEvents.Find(type) is { Vortex: true } v)
            {
                _weatherOverlay.RestartVortex();
                _focusVortex = v.FocusInLab;
            }
            _world.SetWeather(type, intensity);
            _world.SnapWeather();
            return true;
        }

        // 风向按钮：写进世界层，表现层每帧从这里取，飞行单位也按这个方向吃风
        var dir = HitTestWindPanel(Input.MouseX, Input.MouseY);
        if (dir < 0)
            return Input.MouseX >= LabPanelLeft && Input.MouseX < LabPanelLeft + LabPanelWidth &&
                Input.MouseY >= LabPanelTop && Input.MouseY < LabDirPanelTop + LabDirPanelHeight;

        if (dir == ShadowButton) _weatherOverlay.ShowShadows = !_weatherOverlay.ShowShadows;
        else if (dir == ShaftButton) _weatherOverlay.ShowShafts = !_weatherOverlay.ShowShafts;
        else _world.WindDirection = dir;
        return true;
    }

    private const int ShadowButton = 8, ShaftButton = 9;

    private (float Left, float Top) WindPanelPosition(int i)
    {
        int col = i < ShadowButton ? i % LabDirColumns : LabDirColumns;
        int row = i < ShadowButton ? i / LabDirColumns : i - ShadowButton;
        return (LabPanelLeft + 14f + col * (LabDirButtonWidth + LabButtonGap),
            LabDirPanelTop + 44f + row * LabDirRowStep);
    }

    private int HitTestWindPanel(float mouseX, float mouseY)
    {
        for (var i = 0; i <= ShaftButton; i++)
        {
            var (left, top) = WindPanelPosition(i);
            if (mouseX >= left && mouseX <= left + LabDirButtonWidth
                && mouseY >= top && mouseY <= top + LabDirButtonHeight)
            {
                return i;
            }
        }

        return -1;
    }

    private int HitTestWeatherLab(float mouseX, float mouseY)
    {
        for (var i = 0; i < WeatherLabButtons.Length; i++)
        {
            var col = i % LabColumns;
            var row = i / LabColumns;
            var left = LabPanelLeft + 14f + col * (LabButtonWidth + LabButtonGap);
            var top = LabPanelTop + 44f + row * LabRowStep;
            if (mouseX >= left && mouseX <= left + LabButtonWidth
                && mouseY >= top && mouseY <= top + WeatherButtonHeight)
            {
                return i;
            }
        }

        return -1;
    }

    private void DrawWeatherWarning(WeatherWarning warning)
    {
        foreach (var item in WeatherLabButtons)
        {
            if (item.Type != warning.Type) continue;
            const string title = "极端天气预警";
            var message = $"{SkyLabel(warning)}将在 {warning.SecondsRemaining} 秒后抵达";
            float titleWidth = UiText.Measure(title, 18).Width;
            float width = titleWidth + UiText.Measure($"{SkyLabel(warning)}将在 {WeatherScheduler.WarningSeconds} 秒后抵达", 18).Width + 60;
            float x = MathF.Round((SidebarLeft - width) * .5f);
            const float y = 24;
            Renderer.Fill(x, y, width, 42, .08f, .055f, .03f, .93f);
            Renderer.Fill(x, y, 4, 42, 1f, .62f, .16f, 1f);
            Renderer.Fill(x + titleWidth + 30, y + 10, 1, 21, 1f, .75f, .4f, .55f);
            UiText.Draw(Renderer, title, x + 16, y + 8, 18, (255, 188, 80));
            UiText.Draw(Renderer, message, x + titleWidth + 44, y + 8, 18, (255, 242, 219));
            Renderer.Fill(x, y + 40, width * warning.SecondsRemaining / Math.Max(1,WeatherScheduler.WarningSeconds),
                2, 1f, .62f, .16f, 1f);
            break;
        }
    }

    /// <summary>左上角的天气按钮面板：当前天气高亮，鼠标悬停加亮。</summary>
    private void DrawWeatherLab()
    {
        if (_labHidden)
        {
            if (ShowLabToggle) DrawLabToggle();
            return;
        }

        Renderer.Fill(LabPanelLeft, LabPanelTop, LabPanelWidth, LabPanelHeight,
            0.03f, 0.05f, 0.05f, 0.82f);
        Renderer.Fill(LabPanelLeft, LabPanelTop, LabPanelWidth, 2f, 0.55f, 0.72f, 0.62f, 0.9f);
        Renderer.Fill(LabPanelLeft, LabPanelTop + LabPanelHeight - 2f, LabPanelWidth, 2f,
            0.55f, 0.72f, 0.62f, 0.9f);

        DrawLabHeader();
        DrawLabTime();
        if (_map is not null) DrawLabViews();

        var current = LocalWeather.Type;
        for (var i = 0; i < WeatherLabButtons.Length; i++)
        {
            var col = i % LabColumns;
            var row = i / LabColumns;
            var left = LabPanelLeft + 14f + col * (LabButtonWidth + LabButtonGap);
            var top = LabPanelTop + 44f + row * LabRowStep;

            var item = WeatherLabButtons[i];
            bool enabled = WeatherEvents.Schedule[item.Type].Enabled &&
                (WeatherEvents.Find(item.Type) is not { Vortex: true } || _weatherOverlay.HasVortexSurface(item.Type));
            var active = current == item.Type;
            var hovered = enabled && Input.MouseX >= left && Input.MouseX <= left + LabButtonWidth
                && Input.MouseY >= top && Input.MouseY <= top + WeatherButtonHeight;

            Renderer.Fill(left, top, LabButtonWidth, WeatherButtonHeight,
                active ? 0.13f : hovered ? 0.09f : 0.05f,
                active ? 0.24f : hovered ? 0.16f : 0.08f,
                active ? 0.22f : hovered ? 0.16f : 0.08f, 0.96f);

            var borderAlpha = active ? 1f : hovered ? 0.8f : 0.35f;
            var borderR = active ? 0.45f : 0.60f;
            var borderG = active ? 0.78f : 0.70f;
            var borderB = active ? 0.68f : 0.66f;
            Renderer.Fill(left, top, LabButtonWidth, 1.5f, borderR, borderG, borderB, borderAlpha);
            Renderer.Fill(left, top + WeatherButtonHeight - 1.5f, LabButtonWidth, 1.5f,
                borderR, borderG, borderB, borderAlpha);
            Renderer.Fill(left, top, 1.5f, WeatherButtonHeight, borderR, borderG, borderB, borderAlpha);
            Renderer.Fill(left + LabButtonWidth - 1.5f, top, 1.5f, WeatherButtonHeight,
                borderR, borderG, borderB, borderAlpha);

            const float labelSize = 17f;
            var labelWidth = UiText.Measure(item.Label, labelSize).Width;
            UiText.Draw(Renderer, item.Label,
                left + (LabButtonWidth - labelWidth) / 2f, top + 5f, labelSize,
                !enabled ? ((byte)107, (byte)111, (byte)112) : active ? ((byte)250, (byte)246, (byte)224) : ((byte)198, (byte)204, (byte)190));
        }

        // 风向面板：8 向罗盘，高亮的是当前风向
        Renderer.Fill(LabPanelLeft, LabDirPanelTop, LabDirPanelWidth, LabDirPanelHeight,
            0.03f, 0.05f, 0.05f, 0.82f);
        Renderer.Fill(LabPanelLeft, LabDirPanelTop, LabDirPanelWidth, 2f, 0.55f, 0.72f, 0.62f, 0.9f);
        Renderer.Fill(LabPanelLeft, LabDirPanelTop + LabDirPanelHeight - 2f, LabDirPanelWidth, 2f,
            0.55f, 0.72f, 0.62f, 0.9f);

        string windCaption = WeatherEvents.Find(current) is { Vortex:true,Impact.LabPlacement:true } p
            ? (p.Water ? "风向   /   Ctrl + Shift + 左键在水面放置海龙卷" : "风向   /   Ctrl + Shift + 左键在陆地放置风柱")
            : "风向   /   8 向       影响云影、风纹、飘落物与飞行速度";
        UiText.Draw(Renderer, windCaption,
            LabPanelLeft + 14f, LabDirPanelTop + 10f, 18f, (225, 228, 210));

        for (var i = 0; i <= ShaftButton; i++)
        {
            var (left, top) = WindPanelPosition(i);
            var (label, active) = i switch
            {
                ShadowButton => (GraphicsQuality.Active.CloudShadows ? "云影" : "云影·受限", _weatherOverlay.ShowShadows),
                ShaftButton => (GraphicsQuality.Active.LightShafts ? "穿云光" : "光束·受限", _weatherOverlay.ShowShafts),
                _ => (WindDirectionLabels[i], _weatherOverlay.WindDirection == i)
            };
            var hovered = Input.MouseX >= left && Input.MouseX <= left + LabDirButtonWidth
                && Input.MouseY >= top && Input.MouseY <= top + LabDirButtonHeight;

            Renderer.Fill(left, top, LabDirButtonWidth, LabDirButtonHeight,
                active ? 0.13f : hovered ? 0.09f : 0.05f,
                active ? 0.24f : hovered ? 0.16f : 0.08f,
                active ? 0.22f : hovered ? 0.16f : 0.08f, 0.96f);

            var borderAlpha = active ? 1f : hovered ? 0.8f : 0.35f;
            var borderR = active ? 0.45f : 0.60f;
            var borderG = active ? 0.78f : 0.70f;
            var borderB = active ? 0.68f : 0.66f;
            Renderer.Fill(left, top, LabDirButtonWidth, 1.5f, borderR, borderG, borderB, borderAlpha);
            Renderer.Fill(left, top + LabDirButtonHeight - 1.5f, LabDirButtonWidth, 1.5f,
                borderR, borderG, borderB, borderAlpha);
            Renderer.Fill(left, top, 1.5f, LabDirButtonHeight, borderR, borderG, borderB, borderAlpha);
            Renderer.Fill(left + LabDirButtonWidth - 1.5f, top, 1.5f, LabDirButtonHeight,
                borderR, borderG, borderB, borderAlpha);

            const float dirLabelSize = 17f;
            var dirLabelWidth = UiText.Measure(label, dirLabelSize).Width;
            UiText.Draw(Renderer, label,
                left + (LabDirButtonWidth - dirLabelWidth) / 2f, top + 7f, dirLabelSize,
                active ? ((byte)250, (byte)246, (byte)224) : ((byte)198, (byte)204, (byte)190));
        }
    }
#endif

    private void HandleLeftClick()
    {
#if NEX_BETA
        if (ClickSkillPanel() || ClickUnitDetails()) return;
        // 手动选点和试验场面板先处理左键，避免同时选中背后的单位。
        if ((FrontierWeatherPreview || !(FlightUI && _labHidden)) && HandleWeatherLabClick())
            return;
#endif

        // 选中面板的行顶边是拖拽把手：按在把手上只调整行高，不往战场或其他界面透传
        if (TryStartUnitPanelResize())
            return;

        // 天气风暴瞄准中：左键落点、右键取消
        if (_superWeaponTargeting is not null)
        {
            HandleSuperWeaponTargetLeftClick();
            return;
        }

        // 幻影坦克伪装轮盘打开时接管战场左键：只判断四个扇区，点空白处不穿透
        if (_mirageWheelOpen)
        {
            HandleMirageWheelLeftClick();
            return;
        }

        // 武器选择方框打开时：点方框就切武器，点其他地方什么都不做（左键不关闭，右键才关）
        if (_weaponPickerOpen)
        {
            HandleWeaponPickerLeftClick();
            return;
        }

        // 甲板轮盘打开时接管战场上的左键：点图标选中（Shift 反选），拖框只圈选甲板飞机。
        // 点空白不会关闭轮盘，也不透传给战场；关闭轮盘统一走右键。
        // 侧边栏（含小地图）上的点击仍交给下面的界面逻辑处理
        if (_deckWheelOpen && !(Input.MouseX >= SidebarLeft && Input.MouseY < SidebarUiBottom))
        {
            HandleDeckWheelLeftClick();
            return;
        }

        // 选兵面板里的图标：双击只保留这个单位的选择，方便从混合编队里挑出单个单位
        if (TryHandleUnitPanelClick())
            return;

#if !NEX_BETA
        // 天气控制机的充能面板：点图标进入瞄准
        if (TryClickSuperWeaponPanel())
            return;

        // 右下角独立建造面板：点图标下单，点面板空白也不往世界里透传
        if (TryClickProductionPanel())
            return;

#endif
        // 点小地图等于把镜头跳到那里，优先于面板与世界拾取；
        // 同时记下拖动状态，按住不放时镜头会随光标连续移动
        if (TryMinimapJump())
        {
            _minimapDragging = true;
            return;
        }

        // 侧边栏属于界面，必须先于世界拾取拦截；顶部的维修 / 出售按钮优先于其他面板
        if (TryClickTopButtons() || TryClickTabBar() || TryClickBuildPanel())
            return;

        // 侧栏空槽和底边同样拦截战场输入。
        if (Input.MouseX >= SidebarLeft && Input.MouseY < SidebarUiBottom)
            return;

        // 左下角选兵面板是浮在地图上的界面：点在面板上不往世界里透传，
        // 否则点图标会变成给选中的部队下达移动指令
        if (TryGetUnitPanelRect(out var panelLeft, out var panelTop, out var panelRight, out var panelBottom)
            && Input.MouseX >= panelLeft && Input.MouseX <= panelRight
            && Input.MouseY >= panelTop && Input.MouseY <= panelBottom)
        {
            // 右侧载员槽（航母甲板机位）：点色条直接选中对应的飞机，
            // 等于多了一条不开甲板轮盘也能挑飞机的路；其余面板区域仍然只挡点击
            TryClickUnitPanelDockSlot();
            return;
        }

        var tile = ScreenToTile(Input.MouseX, Input.MouseY);

#if NEX_BETA
        if (_skillTarget != null) { CommitSkillTarget(); return; }
#endif
        // 按住 Alt + 左键点单位 / 建筑 / 树木：选中的幻影坦克复制成那个目标
        if (Input.IsKeyDown(Key.Alt)
#if NEX_BETA
            && !Input.IsKeyDown(Key.Control) && !_planning
#endif
            && TryHandleMirageDisguiseClick(tile.X, tile.Y))
            return;

        // 维修 / 出售光标模式只认自己的建筑，右键退出。
        // 点到空地留在模式里方便继续找目标，右键随时取消
        if (CursorModeActive)
        {
#if NEX_BETA
            var target = PickStructureAtScreen(Input.MouseX, Input.MouseY);
#else
            var target = PickWorldStructure(tile.X, tile.Y);
#endif
            if (target is not null && target.Owner == PlayerOwner)
            {
                if (_repairMode)
                {
#if NEX_BETA
                    _world.ToggleRepair(target);
#else
                    if (_world.IsRepairing(target) || target.Hp < target.MaxHp)
                    {
                        _world.ToggleRepair(target);
                        _repairMode = false;
                    }
#endif
                }
#if NEX_BETA
                else if (FlightUI) RequestSale(target);
#endif
                else if (_world.Sell(target))
                {
#if !NEX_BETA
                    _sellMode = false;
#endif
#if NEX_BETA
                    _sellMode = BattleRules.Active?.Economy.Has("ContinuousSell") == true;
                    PlayAt("SellBuilding", target.CenterX, target.CenterY, 0.8f);
#endif
                }
#if NEX_BETA
                else Notice(target.IsInvulnerable ? "受保护设施无法出售" : "当前设施无法出售或撤销");
#endif
            }
            else if (target is not null)
                _placementDeniedLeft = PlacementDeniedSeconds;

            return;
        }

        if (BuildType is not null)
        {
#if NEX_BETA
            if (!BuildPlacement.CanSelect(_world, BuildType))
            {
                BuildType = null;
                return;
            }
#endif
            var definition = BuildingCatalog.Get(BuildType);

            // 与预览共用同一份判定：预览是红的，这一下就落不下去，也不会悄悄扣钱
#if NEX_BETA
            tile = DrawerBuildPoint();
#endif
            var result = BuildPlacement.Evaluate(_world, definition, tile.X, tile.Y);
            if (!result.CanPlace)
            {
                _placementDeniedLeft = PlacementDeniedSeconds;
#if NEX_BETA
                _sound?.Play(result.Status == PlacementStatus.NoCredits
                    ? "EVA_InsufficientFunds" : "EVA_CannotDeployHere", .85f);
#endif
                return;
            }

#if NEX_BETA
            bool prepaid=_world.BuildingBill(PlayerOwner,definition.Type) is { Ready:true };
            var placed = prepaid
                ? _world.PlaceReadyBuilding(PlayerOwner,definition.Type,result.OriginX,result.OriginY,BuildPlacement.Radius)
                : _world.PlaceStructure(definition.Type,PlayerOwner,result.OriginX,result.OriginY,
                    definition.Width,definition.Height,definition.Cost,complete:false);
#else
            var placed = _world.PlaceStructure(
                definition.Type, PlayerOwner, result.OriginX, result.OriginY,
                definition.Width, definition.Height, definition.Cost, complete: false);
#endif

            if (placed is not null)
            {
                _placementDeniedLeft = 0f;
#if NEX_BETA
                bool repeat=!prepaid && DeckOn && DeckRules.ShiftBuild && _shiftAtPress && BuildPlacement.CanSelect(_world,definition.Type);
                if (prepaid) _buildingOrigins.Remove(definition.Type);
                if (!repeat) BuildType=null;
                if (DeckOn) DeckReport(Title(new(definition.Type,null,null))+(prepaid?" · 已部署":" · 已开工"),placed.CenterX,placed.CenterY);
                if(_dxSite is {} previous){_world.Ruins.Remove(previous);_dxSite=null;}
                if (FlightUI && !repeat) _world.SelectStructure(placed);
#else
                BuildType=null;
#endif
#if !NEX_BETA
                _world.SelectStructure(placed);
#else
                _refreshAt = 0;
                if (!prepaid) _sound?.Play("EVA_Building", .8f);
                PlayAt("PlaceBuilding", placed.CenterX, placed.CenterY, 0.9f);
#endif
            }

            return;
        }

#if NEX_BETA
        // 普通命令统一在松手时提交，拖框不向起点误发攻击。Ctrl 强制攻击保留按下时的修饰键。
        if (TryRouteClick()) return;
        if (Input.IsKeyDown(Key.Control) && TryLeftClickAttack(pickNow: true))
            return;
#else
        // 已选中自己的单位时，左键就是攻击键：点到敌方单位或建筑就下达攻击。
        // 点空地不在这里处理，松手时按单击改成移动指令
        if (TryLeftClickAttack())
            return;

#endif
        // 单位 / 建筑与空地一样先记下按下点：不拖动才算单击选中，
        // 一旦拖动就按框选处理，避免从建筑或单位上长按拖框时把它选中。
        // 只认鼠标落在单位可见像素上的点击，不再按格心距离兜底
        _boxStartUnit = PickUnitAtScreen(Input.MouseX, Input.MouseY);
        _boxStartStructure = _boxStartUnit is null
            ? PickStructureAtScreen(Input.MouseX, Input.MouseY)
            : null;

#if NEX_BETA
        if(_boxStartStructure!=_lastSiteClick || AdditiveSelectionDown)_lastSiteClick=null;
#endif
        if (_boxStartUnit is null)
            ClearClickChain();

        _boxSelecting = true;
        // 连点期间提高拖动阈值，仍可主动框选下一队。
        _boxLocked =
#if NEX_BETA
            Bindings.RecentOrderDragGuard &&
#endif
            _elapsed - _lastOrderSeconds <= OrderClickBoxLockSeconds;
#if !NEX_BETA
        _boxBlockedBySelection = HasOwnSelectedUnits();
#endif
        _boxStartX = Input.MouseX;
        _boxStartY = Input.MouseY;
    }

    /// <summary>当前是否有属于玩家的存活单位被选中（不分配临时列表，供每帧判定用）。</summary>
    private bool HasOwnSelectedUnits()
    {
        foreach (var unit in _world.SelectedUnits)
            if (unit.Owner == PlayerOwner && !unit.IsDead)
                return true;

        return false;
    }

    /// <summary>松开且没有拖动时才算单击选中单位；双击同类仍然整组选中。</summary>
    private void ClickUnit(Unit unit)
    {
#if NEX_BETA
        if (ModifySelection(new[] { unit }, false)) return;
#endif
        // 带 Shift / Ctrl 时不走双击，免得把加选的收尾动作变成整组替换
        if (!AdditiveSelectionDown && unit == _lastClickUnit
            && _elapsed - _lastClickSeconds <= DoubleClickSeconds)
        {
            SelectAllVisibleOfType(unit);
            ClearClickChain();
            return;
        }

        _lastClickUnit = unit;
        _lastClickSeconds = _elapsed;

        // 选中飞机后点己方航母：直接下令返航，落到甲板机位上（航母在开动也能落）
        if (!AdditiveSelectionDown && TryOrderAircraftReturnToCarrier(unit))
        {
            ClearClickChain();
            return;
        }

#if !NEX_BETA
        if (AdditiveSelectionDown)
            _world.ToggleSelection(unit);
        else
#endif
            _world.Select(unit);

#if NEX_BETA
        // 选中自己的部队时回一句语音；选中敌方单位保持安静
        if (unit.Owner == PlayerOwner && !unit.IsDead)
            PlayUnit(_world.SelectionVoice(unit), unit, 0.85f);
#endif
    }

    /// <summary>点空地或点建筑时断开双击链，下一次点到同一单位不会误判为双击。</summary>
    private void ClearClickChain()
    {
        _lastClickUnit = null;
        _lastClickSeconds = -999f;
    }

    /// <summary>
    /// 选中当前视野内所有与样本单位同归属、同类型的活单位（双击选择的实现）。
    /// 只抓屏幕上的单位：视野外的不拉进来，镜头不会因为选了一整队而突然跳动。
    /// </summary>
    private void SelectAllVisibleOfType(Unit sample)
    {
        var picked = new List<Unit>();
#if NEX_BETA
        var visible = UnitsOnTacticalScreen(sample.Owner);
        foreach (var unit in sample.IsWildlife ? _world.NeutralInfantry : _world.Units)
#else
        foreach (var unit in _world.Units)
#endif
        {
            // 双击整组同理：甲板上的飞机不算在可框选 / 可成组的范围里
            if (unit.Owner != sample.Owner || unit.Type != sample.Type || unit.IsDead || unit.IsLoaded
                || unit.IsDockedOnCarrier || IsHiddenFromPlayer(unit))
                continue;

#if NEX_BETA
            if (!visible.Contains(unit)) continue;
#else
            var tile = TileToScreen(unit.X, unit.Y);
            var feetX = tile.X + TileWidth * Zoom / 2f;
            var feetY = tile.Y + TileHeight * Zoom / 2f;

            if (feetX < 0f || feetX > Width || feetY < 0f || feetY > Height)
                continue;

            // 被侧栏挡在下面的单位不参与框选；侧栏下边界以下属于主视图
            if (feetX > SidebarLeft && feetY < SidebarUiBottom)
                continue;

#endif
            picked.Add(unit);
        }

        if (picked.Count > 0)
        {
            _world.SelectMany(picked);

#if NEX_BETA
            // 双击整组选中：只回一句，不按人头叠放
            if (sample.Owner == PlayerOwner)
                PlayUnit(_world.SelectionVoice(sample), sample, 0.85f);
#endif
        }
    }

    /// <summary>带修饰键的选择保留未命中的成员。</summary>
    private bool AdditiveSelectionDown =>
#if NEX_BETA
        SelectionMode(false) != SelectionChange.Replace;
#else
        Input.IsKeyDown(Key.Shift) || Input.IsKeyDown(Key.Control);
#endif

    /// <summary>
    /// 框选松手：拖动幅度够大就选中框内自己的单位；没拖动则按单击处理，
    /// 选中按下点上的单位或建筑，点在空地上就取消选择。
    /// </summary>
    private void FinishBoxSelection()
    {
        _boxSelecting = false;
        var locked = _boxLocked;
        _boxLocked = false;
#if !NEX_BETA
        var blocked = _boxBlockedBySelection;
        _boxBlockedBySelection = false;
#endif

        var startUnit = _boxStartUnit;
        var startStructure = _boxStartStructure;
        _boxStartUnit = null;
        _boxStartStructure = null;

        var dx = Input.MouseX - _boxStartX;
        var dy = Input.MouseY - _boxStartY;

        // 连击下达指令期间即使鼠标带一点位移也按单击处理，不进入框选
#if NEX_BETA
        if (!InputState.IsBoxDrag(dx, dy, locked))
        {
            if (IsPointerOverInterface()) return;
            if (startStructure?.IsDead == true || (startUnit != null &&
                (!UnitPickFrame.Present(startUnit) || _world.GetUnit(startUnit.Id) != startUnit))) return;
            if (startUnit != null && IsHiddenFromPlayer(startUnit)) return;
            if (startStructure != null && IsHiddenFromPlayer(startStructure)) return;
            // Shift 点空地或建筑不改队列，也不下达交货、返航、下车等命令。
            if (AdditiveSelectionDown && startUnit == null) { ClearClickChain(); return; }
            if (!AdditiveSelectionDown && startUnit != null && TryPointerAction(startUnit)) return;
            if (!AdditiveSelectionDown && startStructure!=null && startStructure==_world.SelectedStructure &&
                startStructure.Owner==PlayerOwner && _world.Evacuate(startStructure)) return;
            if (!AdditiveSelectionDown && TryLeftClickAttack(startUnit, startStructure)) return;
#else
        if (locked || (MathF.Abs(dx) < DragThreshold && MathF.Abs(dy) < DragThreshold))
        {
#endif
            if (startUnit is not null)
                ClickUnit(startUnit);
            else if (startStructure is not null)
            {
                // 选中矿车时点自己的精炼厂是交货指令；选中飞机时点自己的机场是返航降落
                if (!TryOrderHarvesterDelivery(startStructure) && !TryOrderAircraftReturn(startStructure))
                {
                    ClearClickChain();
#if NEX_BETA
                    bool twice=_lastSiteClick==startStructure && _world.SelectedStructure==startStructure &&
                        _elapsed-_lastSiteTime<=Bindings.TapTime;
                    _lastSiteClick=twice?null:startStructure;
                    _lastSiteTime=_elapsed;
                    if(twice && startStructure.Owner==PlayerOwner && _world.SetPrimaryExit(startStructure))
                    {
                        _sound?.Play(_skills.PrimaryExitSound,_skills.PrimaryExitVolume);
                        Notice("已设为主厂，同类单位完工后从这里出厂");
                    }
#endif
                    _world.SelectStructure(startStructure);
                }
            }
            else if (!AdditiveSelectionDown)
            {
                // 没有点中任何实体：选中自己的部队就按左键移动，选中建筑则执行该建筑的地面指令；
                // Shift / Ctrl 按住时点空地是加选的收尾动作，不该给部队下达指令
                LeftClickGround();
            }

            return;
        }

#if !NEX_BETA
        // 已经选中部队时不做框选：拖动松手按移动处理，落到光标所在格；
        // Shift / Ctrl 拖动只用于加选，这里既不加选也不下达移动，避免误操作
        if (blocked)
        {
            if (!AdditiveSelectionDown)
                LeftClickGround();

            return;
        }

#endif
        var left = MathF.Min(_boxStartX, Input.MouseX);
        var right = MathF.Max(_boxStartX, Input.MouseX);
        var top = MathF.Min(_boxStartY, Input.MouseY);
        var bottom = MathF.Max(_boxStartY, Input.MouseY);

        var picked = new List<Unit>();
#if NEX_BETA
        var roster = _unitPicks.CollectBox(_world, PlayerOwner, _unitHits, left, top, right, bottom);
        // 保留世界顺序，避免渲染层次改变编队和语音的首个单位。
        foreach (var unit in roster)
            if (_unitHits.Contains(unit)) picked.Add(unit);
#else
        foreach (var unit in _world.Units)
        {
            // 框选只抓自己的单位，与原版一致；船上载着的、停在航母甲板上的都不参与框选
            // （甲板上的飞机只能在航母轮盘里挑，避免框选时被一起拉进队列）
            if (unit.Owner != PlayerOwner || unit.IsDead || unit.IsLoaded || unit.IsDockedOnCarrier)
                continue;

            // 飞机和步兵按“本体”框选：用这一帧真正画出来的像素矩形（含高度抬升与放大倍率），
            // 而不是地面上的脚点。步兵脚点在格子前角、模型往上长，只测格心的话框住人也选不中
            if (unit.IsAircraft || UnitCatalog.IsInfantry(unit.Type))
            {
                if (!TryGetUnitBodyRect(unit, out var bodyLeft, out var bodyTop, out var bodyRight, out var bodyBottom))
                    continue;

                if (bodyLeft > right || bodyRight < left || bodyTop > bottom || bodyBottom < top)
                    continue;

                picked.Add(unit);
                continue;
            }

            var tile = TileToScreen(unit.X, unit.Y);
            var feetX = tile.X + TileWidth * Zoom / 2f;
            var feetY = tile.Y + TileHeight * Zoom / 2f;

            if (feetX >= left && feetX <= right && feetY >= top && feetY <= bottom)
                picked.Add(unit);
        }

        // 从单位身上开始拖框时，不把它自己算进框选结果
        if (startUnit is not null)
            picked.Remove(startUnit);
#endif

#if NEX_BETA
        if (ModifySelection(picked, true)) return;
#else
        if (AdditiveSelectionDown)
        {
            foreach (var unit in picked)
                _world.AddToSelection(unit);
            return;
        }
#endif

        if (picked.Count > 0)
        {
            _world.SelectMany(picked);

#if NEX_BETA
            // 框选同样只回一句，按框里第一个单位的类型取语音
            if (picked[0].Owner == PlayerOwner)
                PlayUnit(_world.SelectionVoice(picked[0]), picked[0], 0.85f);
#endif
        }
        else
            _world.ClearSelection();
    }

    /// <summary>
    /// 左键单击空地：选中自己的部队时走过去，单体矿车点到矿格则改成采那片矿；
    /// 选中基地主建筑时原地打包成基地车并开往目标点，选中生产建筑时把集结点设在这里。
    /// 什么都没选中才清空选择。
    /// </summary>
    private void LeftClickGround()
    {
        // 按下在战场上、松开滑进了侧栏，算作没点中地面
        if (Input.MouseX >= SidebarLeft && Input.MouseY < SidebarUiBottom)
            return;

        // ScreenToTile 反算的是「格角」世界点，而单位、影子、终点标记都按
        // 「世界点 + 半格宽」绘制（TileToScreen 的锚点）。这里先减掉半格宽再反算，
        // 鼠标下的世界点才和画面上的位置一致，点哪、闪框和终点旗就落在哪
#if NEX_BETA
        var tile = DrawerBuildPoint();
#else
        var tile = ScreenToTile(Input.MouseX - (TileWidth * Zoom / 2f), Input.MouseY);
#endif

        var units = OwnSelectedUnits();
        if (units.Count > 0)
        {
            if (!_world.IsInside(tile.X, tile.Y))
                return;

#if NEX_BETA
            if(TryBridgeOrder(units,tile.X,tile.Y))return;
#endif
            // 选中的全是矿车时保留自动采矿：点到哪格矿就去采那格，采满自动回矿场；
            // 点别处则打断采矿先执行移动，几秒后矿车会自己回去接着采
            var allHarvesters = true;
            foreach (var unit in units)
            {
                if (unit.Type != ProductCatalog.HarvesterType)
                {
                    allHarvesters = false;
                    break;
                }
            }

            if (allHarvesters)
            {
                var cellX = (int)MathF.Floor(tile.X);
                var cellY = (int)MathF.Floor(tile.Y);
                if (_world.OreAt(cellX, cellY) > 0)
                {
                    foreach (var harvester in units)
                        _world.OrderHarvest(harvester, cellX, cellY);

                    FlashMoveTarget(cellX + 0.5f, cellY + 0.5f);

#if NEX_BETA
                    PlayUnit(_world.HarvestVoice(units[0],delivery:false), units[0], 0.85f);
#endif
                    return;
                }
            }

#if !NEX_BETA
            foreach (var unit in units)
                if (unit.Type == "harv")
                    _world.CancelHarvest(unit);
#endif

            // 运输船与普通单位一样按左键移动：船里有没有人都只是开过去，
            // 想让乘客下船只能按 F 键逐个放出
#if NEX_BETA
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
            _world.OrderMoveGroup(units, tile.X, tile.Y);
#if NEX_BETA
            _orders.SampleMove(started, units.Count);
#endif

#if NEX_BETA
            // 移动指令的回应语音：按第一个被选中单位的类型取，混编队伍只回一句
            PlayUnit(UnitSounds.Move(_world.VoiceTypeOf(units[0])), units[0], 0.85f);
#endif

            // 步兵以小格为移动单位：闪框落在它实际要去的小格中心；含载具时仍按整格闪
            var allInfantry = units.Count > 0;
            foreach (var unit in units)
            {
                if (!UnitCatalog.IsInfantry(unit.Type))
                {
                    allInfantry = false;
                    break;
                }
            }

            if (allInfantry)
            {
                var goalX = tile.X;
                var goalY = tile.Y;
                var bestDistance = float.MaxValue;
                foreach (var unit in units)
                {
                    if (unit.State != UnitState.Moving)
                        continue;

                    var dx = unit.GoalX - tile.X;
                    var dy = unit.GoalY - tile.Y;
                    var distance = dx * dx + dy * dy;
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        goalX = unit.GoalX;
                        goalY = unit.GoalY;
                    }
                }

                FlashMoveTarget(goalX, goalY, smallCell: true);
            }
            else
            {
                FlashMoveTarget(tile.X, tile.Y);
            }

            return;
        }

        // 基地主建筑：点空白地面 = 原地打包成基地车，再开往目标点
        var yard = _world.SelectedStructure;
        if (yard is not null && yard.Owner == PlayerOwner
            && BuildingCatalog.IsConstructionYard(yard.Type))
        {
            if (_world.IsInside(tile.X, tile.Y)
                && PickWorldUnit(tile.X, tile.Y, 0.9f) is null
                && PickWorldStructure(tile.X, tile.Y) is null
                && _world.BeginPackStructure(yard, tile.X, tile.Y))
            {
                FlashMoveTarget(tile.X, tile.Y);
            }

            return;
        }

        // 生产建筑：点地面 = 给它指定集结点，出厂单位会走到那里
        var factory = _world.SelectedStructure;
        if (factory is not null && factory.Owner == PlayerOwner
            && ProductCatalog.ForFactory(factory.Type).Length > 0)
        {
            if (_world.IsInside(tile.X, tile.Y))
            {
                _world.SetRallyPoint(factory, tile.X, tile.Y);
#if NEX_BETA
                // 集结点确认音：沿用原版界面点击音效，和建造栏按钮同一套素材
                _sound?.Play("MenuClick", 0.75f);
#endif
            }

            return;
        }

        _world.ClearSelection();
    }

    /// <summary>记下移动指令的落点并重置白框动画，让玩家看到指令确实收到了。</summary>
    private void FlashMoveTarget(float x, float y, bool smallCell = false)
    {
#if NEX_BETA
        _moveFlashDeck = AimAtDeck();
#endif
        _lastOrderSeconds = _elapsed;
        _moveFlashX = x;
        _moveFlashY = y;
        _moveFlashSmallCell = smallCell;
        _moveFlashLeft = MoveFlashSeconds;
    }

    /// <summary>
    /// 玩家已选中自己的单位时，左键就是攻击键：点到敌方单位或建筑就下达攻击指令。
    /// 按住 Ctrl 是强制攻击，友军、自己的建筑与空地都能打（空地按射击地面处理）。
    /// 点空地不按 Ctrl 时留给松手时按移动处理。
    /// </summary>
    private bool TryLeftClickAttack(Unit? pressedUnit = null, Structure? pressedStructure = null, bool pickNow = false)
    {
        var attackers = OwnSelectedUnits();
        if (attackers.Count == 0)
            return false;

        var tile = ScreenToTile(Input.MouseX, Input.MouseY);
#if NEX_BETA
        // Ctrl 在按下时立即下令。普通单击沿用按下时的目标，松开不重新拾取邻格建筑。
        if (pickNow)
        {
            pressedUnit = PickUnitAtScreen(Input.MouseX, Input.MouseY);
            if (pressedUnit == null) pressedStructure = PickStructureAtScreen(Input.MouseX, Input.MouseY);
        }
        if (pressedUnit == null && pressedStructure == null && !_world.IsInside(tile.X, tile.Y))
#else
        if (!_world.IsInside(tile.X, tile.Y))
#endif
            return false;

        // Ctrl 强制攻击：不看归属，友军与自己的建筑也能打；点空地则是强制开火射击地面
        var forceAttack = Input.IsKeyDown(Key.Control);

#if !NEX_BETA
        var target = pressedStructure != null ? null : pressedUnit ?? PickUnitAtScreen(Input.MouseX, Input.MouseY)
            ?? PickWorldUnit(tile.X, tile.Y, 0.9f, includeAircraft: false);

#else
        var target = pressedUnit;
        var specialTarget = (IDamageable?)target ?? pressedStructure;
        if (!forceAttack && specialTarget != null)
        {
            if (target != null && attackers.Count == 1 && target == attackers[0] && _world.OrderDetonate(target)) return true;
            var eligible = attackers.FindAll(u=>_world.BombCommand(u,specialTarget)
                || specialTarget is Structure tower && u.IsCharging(tower));
            if (eligible.Count != 0)
            {
                _world.OrderAttack(eligible,specialTarget);
                _lastOrderSeconds=_elapsed;
                return true;
            }
        }
        if (!forceAttack && target!=null && attackers.Exists(u=>u.CanRepair(target)))
        {
            _world.OrderAttack(attackers.FindAll(u=>u.CanRepair(target)),target);
            _lastOrderSeconds=_elapsed;
            return true;
        }
#endif
        // 点自己的运输船：把选中的其他载具派上去一起装船（Ctrl 仍然是强制攻击）
        if (!forceAttack && target is { IsDead: false, CargoCapacity: > 0 }
            && target.Owner == PlayerOwner
            && attackers.Exists(unit => unit != target && !unit.IsNaval))
        {
            var speaker = _world.TryOrderLoad(attackers, target);
#if NEX_BETA
            if(speaker==null)
            {
                if(_world.Experience.OrderFeedback) Notice("无法登乘，请检查舱位、机型和降落状态");
                return true;
            }
#endif
            _lastOrderSeconds = _elapsed;

#if NEX_BETA
            // 上船同样是移动指令，回一句「收到」
            PlayUnit(UnitSounds.Move(_world.VoiceTypeOf(speaker)), speaker, 0.85f);
#endif
            return true;
        }

        if (target is not null && (forceAttack || target.Owner != PlayerOwner))
        {
#if NEX_BETA
            if (RejectAttackInput(attackers,target,target.X,target.Y)) return true;
#endif
            var speaker = _world.TryOrderAttack(attackers, target);
#if NEX_BETA
            if(speaker==null)
            {
                if(_world.Experience.OrderFeedback) Notice("所选单位无法攻击该目标");
                return true;
            }
#endif
            _lastOrderSeconds = _elapsed;

#if NEX_BETA
            PlayUnit(_world.AttackVoice(speaker), speaker, 0.85f);
#endif
            return true;
        }

#if !NEX_BETA
        var structure = pressedStructure ?? PickWorldStructure(tile.X, tile.Y);
#else
        var structure = pressedStructure;
        if (forceAttack && structure!=null && structure.Owner!=PlayerOwner && attackers.TrueForAll(u=>u.IsInfiltrator) &&
            _world.OrderCashRaid(attackers,structure))
        {
            PlayUnit(BattleMedia.Cue(attackers[0].Type,"VoiceSpecialAttack",UnitSounds.Attack(attackers[0].Type)),attackers[0],.85f);
            return true;
        }
        if (!forceAttack && structure is {IsDead:false,IsUnderConstruction:false} && structure.Owner==PlayerOwner)
        {
            bool service=false;
            foreach(var u in attackers)
                if (_world.OrderService(u,structure))service=true;
            if(service)
            {
                _lastOrderSeconds=_elapsed;
                return true;
            }
            var entering=attackers.FindAll(u=>_world.CanGarrison(u,structure) ||
                u.CanRepairBuilding && (structure.Hp<structure.MaxHp || _world.HasCharge(structure)));
            if (entering.Count!=0)
            {
                var speaker=_world.TryOrderAttack(entering,structure);
                if(speaker==null)
                {
                    if(_world.Experience.OrderFeedback) Notice("当前不能进入该建筑");
                    return true;
                }
                PlayUnit(BattleMedia.Cue(_world.VoiceTypeOf(speaker),"VoiceSpecialAttack"),speaker,.85f);
                _lastOrderSeconds=_elapsed;
                return true;
            }
        }
#endif
        if (structure is not null && (forceAttack || structure.Owner != PlayerOwner))
        {
#if NEX_BETA
            if (RejectAttackInput(attackers,structure,structure.CenterX,structure.CenterY)) return true;
#endif
            var speaker = _world.TryOrderAttack(attackers, structure);
#if NEX_BETA
            if(speaker==null)
            {
                if(_world.Experience.OrderFeedback) Notice("所选单位无法攻击该建筑");
                return true;
            }
#endif
            _lastOrderSeconds = _elapsed;

#if NEX_BETA
            PlayUnit(_world.AttackVoice(speaker,building:true), speaker, 0.85f);
#endif
            return true;
        }

#if NEX_BETA
        if (forceAttack)
        {
            // 空地强制射击与地表探针共用格心和高度，贴岸射击不会错到邻格。
            tile = SurfacePointAt(Input.MouseX,Input.MouseY);
            if (!_world.IsInside(tile.X,tile.Y)) return false;
            if (RejectAttackInput(attackers,null,tile.X,tile.Y)) return true;
            var speaker = _world.TryOrderAttackGround(attackers, tile.X, tile.Y);
#if NEX_BETA
            if(speaker==null)
            {
                if(_world.Experience.OrderFeedback) Notice("所选单位无法向此处开火");
                return true;
            }
#endif
            FlashMoveTarget(tile.X, tile.Y);

#if NEX_BETA
            // 强制开火（Ctrl + 点空地）也算攻击指令，回应同一句语音
            PlayUnit(_world.AttackVoice(speaker), speaker, 0.85f);
#endif
            return true;
        }
#endif

        return false;
    }

    /// <summary>
    /// 选中矿车后点自己的精炼厂：让这些矿车立刻开去卸货（不必等采满），
    /// 卸完会自己回去继续采矿。返回 false 表示这不是交货指令，按选中建筑处理。
    /// </summary>
    private bool TryOrderHarvesterDelivery(Structure structure)
    {
        // 施工中的矿场还不能交货，点它时按普通建筑处理（切换选中）
        if (structure.Owner != PlayerOwner ||
#if NEX_BETA
            !BuildingCatalog.IsRefinery(structure.Type) ||
#else
            structure.Type != BuildingCatalog.Refinery ||
#endif
            structure.IsUnderConstruction)
            return false;

        var harvesters = OwnSelectedUnits().FindAll(unit => unit.Type == "harv");
        if (harvesters.Count == 0)
            return false;

        foreach (var harvester in harvesters)
            _world.OrderDeliver(harvester, structure);
#if NEX_BETA
        PlayUnit(_world.HarvestVoice(harvesters[0],delivery:true), harvesters[0], 0.85f);
#endif

        return true;
    }

    /// <summary>
    /// 选中飞机后点自己的机场：让这些飞机立刻返航，飞回机位降落装填。
    /// 返回 false 表示这不是返航指令，按选中建筑处理。
    /// </summary>
    private bool TryOrderAircraftReturn(Structure structure)
    {
        if (structure.Owner != PlayerOwner || structure.Type != BuildingCatalog.Airfield
            || structure.IsUnderConstruction || structure.IsDead)
            return false;

        var aircraft = OwnSelectedUnits().FindAll(unit => unit.IsAircraft && unit.IsAirborne);
        if (aircraft.Count == 0)
            return false;

        _world.OrderAircraftReturn(aircraft, structure);
        _lastOrderSeconds = _elapsed;
        return true;
    }

    /// <summary>
    /// 选中飞机后点自己的航母：让这些飞机立刻返航，落到航母甲板的空机位上；
    /// 航母在移动也没关系，进近途中会持续对准它当前的位置。
    /// 返回 false 表示这不是返航指令，按选中单位处理。
    /// </summary>
    private bool TryOrderAircraftReturnToCarrier(Unit carrier)
    {
        if (carrier.Owner != PlayerOwner || carrier.IsDead || !GameWorld.IsCarrier(carrier))
            return false;

        var aircraft = OwnSelectedUnits().FindAll(unit => unit.IsAircraft && unit.IsAirborne);
        if (aircraft.Count == 0)
            return false;

        _world.OrderAircraftReturn(aircraft, carrier);
        _lastOrderSeconds = _elapsed;
        return true;
    }

    /// <summary>当前选中的、属于玩家的存活单位，攻击指令只让这些单位服从。</summary>
    private List<Unit> OwnSelectedUnits()
    {
        var units = new List<Unit>();
        foreach (var unit in _world.SelectedUnits)
            if (unit.Owner == PlayerOwner && !unit.IsDead)
                units.Add(unit);

        return units;
    }

    /// <summary>
    /// 敌方单位/建筑只有在视野内才画得出来、点得中。
    /// 己方实体不参与可见性判断：自己的部队永远以自己的视角可见。
    /// </summary>
    private bool IsHiddenFromPlayer(Unit unit) =>
        unit.Owner != PlayerOwner && !_world.Fog.IsVisible(unit);

    private bool IsHiddenFromPlayer(Structure structure) =>
        structure.Owner != PlayerOwner && !_world.Fog.IsVisible(structure);

    /// <summary>
    /// 按格坐标拾取最近的可见单位。迷雾里的敌人不能被选中或被当作攻击目标，
    /// 因此不能直接用世界层的最近距离查询，必须逐个按可见性筛一遍。
    /// </summary>
    private Unit? PickWorldUnit(float x, float y, float radius, bool includeAircraft = true)
    {
        Unit? best = null;
        var bestDistance = radius;

        foreach (var unit in _world.Units)
        {
            // 飞在天上的飞机按本体点选，不能退化成按脚下的地面格点选（那等于点影子）
            if (unit.IsAircraft && !includeAircraft)
                continue;

            if (unit.IsDead || unit.IsLoaded || unit.IsDockedOnCarrier || IsHiddenFromPlayer(unit))
                continue;

            var dx = unit.X - x;
            var dy = unit.Y - y;
            var distance = MathF.Sqrt(dx * dx + dy * dy);
            if (distance <= bestDistance)
            {
                best = unit;
                bestDistance = distance;
            }
        }

        return best;
    }

    /// <summary>建筑拾取同样跳过迷雾里的敌方建筑。</summary>
    private Structure? PickWorldStructure(float x, float y)
    {
        var structure = _world.PickStructure(x, y);
        return structure is not null && !IsHiddenFromPlayer(structure) ? structure : null;
    }

    /// <summary>
    /// 按屏幕坐标点选建筑：与单位同一套思路，先看这一帧真正画出来的像素，
    /// 点不到任何像素时才退回占地格。
    /// 高一点的楼（地堡的圆顶、雷达、烟囱）原本只有脚下那几格能点，
    /// 楼体本身明明在眼前却选不中，看起来就是「模型往左上偏移」；
    /// 改成按贴图像素判定后，鼠标落在楼体任何一处都能选中它。
    /// </summary>
    private Structure? PickStructureAtScreen(float mouseX, float mouseY)
    {
        // 反向读取上次呈现的队列，重叠像素优先命中眼前那座楼。
        for (int i = _drawOrder.Count - 1; i >= 0; --i)
        {
            if (_drawOrder[i].Structure is not {} structure) continue;
            if (structure.IsDead || IsHiddenFromPlayer(structure))
                continue;

            if (!_buildingArt.TryGetValue(structure.Type, out var art) || art.Frames.Count == 0)
                continue;

            // 与 DrawStructure 完全相同的落点：锚点减去半张画布宽、整张画布高
            var (centerX, bottomY) = StructureAnchor(structure.X, structure.Y,
                structure.Width, structure.Height, art);
            var left = centerX - art.CanvasWidth * Zoom / 2f;
            var top = bottomY - art.CanvasHeight * Zoom;

            var canvasX = (int)MathF.Floor((mouseX - left) / Zoom);
            var canvasY = (int)MathF.Floor((mouseY - top) / Zoom);

#if NEX_BETA
            if (!HitStructureArt(art, canvasX, canvasY, structure, mouseX, mouseY))
#else
            if (!HitStructureArt(art, canvasX, canvasY, structure))
#endif
                continue;

            return structure;
        }

#if NEX_BETA
        if (!BuildingPickRules.Active.FootprintFallback) return null;
        var (tileX, tileY) = SurfacePointAt(mouseX, mouseY);
        var fallback = PickWorldStructure(tileX, tileY);
        return fallback != null && _unitPicks.TerrainHidden(fallback, mouseX, mouseY) ? null : fallback;
#else
        var (tileX, tileY) = ScreenToTile(mouseX, mouseY);
        return PickWorldStructure(tileX, tileY);
#endif
    }

#if !NEX_BETA
    /// <summary>画布坐标是否落在建筑本体或基座（Bib）的不透明像素上。</summary>
    private bool HitStructureArt(BuildingArt art, int canvasX, int canvasY, Structure structure)
    {
        var damage = DamageState(structure);
        if (HitShpFrame(art.Frames[Math.Clamp(damage, 0, art.Frames.Count - 1)], canvasX, canvasY))
            return true;

        return art.BibFrames is { Count: > 0 } bib
            && HitShpFrame(bib[Math.Clamp(damage, 0, bib.Count - 1)], canvasX, canvasY);
    }

#endif
    private static bool HitShpFrame(ShpFrame frame, int canvasX, int canvasY)
    {
        var x = canvasX - frame.X;
        var y = canvasY - frame.Y;
        return x >= 0 && y >= 0 && x < frame.Width && y < frame.Height
            && frame.Pixels[y * frame.Width + x] != 0;
    }



    /// <summary>
    /// 按屏幕坐标点选单位：命中判定用这一帧真正画出来的像素范围（不是整张画布），
    /// 所以点在步兵身上（包括头部和躯干）选中的就是眼前这个人，
    /// 点在他旁边的空地上不会选中他。
    /// </summary>
    private Unit? PickUnitAtScreen(float mouseX, float mouseY)
    {
#if NEX_BETA
        return _unitPicks.Pick(_world, PlayerOwner, mouseX, mouseY, UnitPickRules.Active.EdgePixels);
#else
        Unit? best = null;
        var bestDistance = float.MaxValue;

        foreach (var unit in _world.Units)
        {
            // 船上载着的单位跟着船走、不参与绘制，也不能被点选：选中运输船时只操作船
            if (unit.IsDead || unit.IsLoaded || unit.IsDockedOnCarrier || IsHiddenFromPlayer(unit)
                || !TryGetUnitBodyRect(unit, out var left, out var top, out var right, out var bottom))
                continue;

            if (mouseX < left || mouseX > right || mouseY < top || mouseY > bottom)
                continue;

            // 命中框会互相重叠（贴在一起的单位更明显）：取脚点离指针最近的那个，
            // 而不是按绘制顺序取最靠前的。否则同一排两个单位永远只能选中站在前面的那个
            var feet = FeetPosition(unit);
            var dx = feet.X - mouseX;
            var dy = feet.Y - mouseY;
            var distance = dx * dx + dy * dy;
            if (distance < bestDistance)
            {
                best = unit;
                bestDistance = distance;
            }
        }

        return best;
#endif
    }

    /// <summary>单位脚下锚点的屏幕坐标（格子中心），与 DrawUnit 的落点一致。</summary>
    private (float X, float Y) FeetPosition(Unit unit)
    {
#if NEX_BETA
        if(unit.ExternallyLifted)
        {
            var ground=SurfaceFeetPosition(unit);
            return (ground.X,ground.Y-unit.RenderWindHeight(_battleClock.Fraction)*Zoom);
        }
        if (unit.HasJetpack && !unit.IsDead)
        {
            var ground=SurfaceFeetPosition(unit);
            return (ground.X,ground.Y-unit.Altitude*TileHeight*Zoom);
        }
#endif
        // Beta 停机位和母舰使用同一组三维基向量。Alpha 保留离散朝向。
        if (unit.IsDockedOnCarrier && FindUnit(unit.HomeCarrierId) is { } carrier)
        {
            var carrierFeet = SurfaceFeetPosition(carrier);
#if NEX_BETA
            if (carrier.IsNaval && !carrier.IsHovering && !carrier.IsDead)
                return DeckFeet(unit, carrier, carrierFeet);
#endif

            var pads = UnitArtRules.DeckPadsFor(carrier.Type);
            var pad = pads[Math.Clamp(unit.ParkedPadIndex, 0, pads.Length - 1)];

            // 机位数值是按基准 0.6 的舰体写好的，航母改用更大的 ModelScale 时机位要等比放大，
            // 否则甲板画大了而飞机仍停在原来靠里的位置
            var padScale = UnitArtRules.ModelScaleFor(carrier.Type) / UnitArtRules.DefaultModelScale;
            var angle = MathF.PI * 2f * carrier.Facing / Unit.Facings;
            var cos = MathF.Cos(angle);
            var sin = MathF.Sin(angle);

            // 机位在舰体坐标系里的偏移，按等距投影换成屏幕像素（与 TileToScreen 同一套变换）
            var offsetX = (cos * pad.Forward - sin * pad.Lateral) * padScale;
            var offsetY = (sin * pad.Forward + cos * pad.Lateral) * padScale;
            var tileWidth = TileWidth * Zoom;
            var tileHeight = TileHeight * Zoom;

            var local = new Vector2(MathF.Round((offsetX - offsetY) * tileWidth / 2f),
                MathF.Round((offsetX + offsetY) * tileHeight / 2f));
            return (MathF.Round(carrierFeet.X) + MathF.Round(local.X),
                MathF.Round(carrierFeet.Y) + MathF.Round(local.Y));
        }

        return SurfaceFeetPosition(unit);
    }

    // 舰体平移保留亚像素精度，避免缓慢升沉时逐像素跳动。
    private (float X, float Y) SurfaceFeetPosition(Unit unit)
    {
        var feet = RawFeetPosition(unit);
#if NEX_BETA
        if (unit.IsNaval && (!unit.IsHovering || SinkingCraft(unit)) && (!unit.IsDead || _fleet.ContainsKey(unit)))
        {
            var offset = HullMotion(unit).Offset;
            var scale = TileHeight * Zoom;
            return (feet.X + offset.X * scale, feet.Y + offset.Y * scale);
        }
#endif
        return feet;
    }

    /// <summary>按编号取活着单位，用于把甲板飞机挂到母舰的绘制基准上。</summary>
    private Unit? FindUnit(int? unitId)
    {
        return unitId is int id && _world.GetUnit(id) is { IsDead: false } unit ? unit : null;
    }

    private (float X, float Y) RawFeetPosition(Unit unit)
    {
#if NEX_BETA
        var (x, y) = unit.RenderPosition(_battleClock.Fraction);
#else
        var (x, y) = (unit.X, unit.Y);
#endif
        var flat = FlatFeet(unit, x, y);
#if NEX_BETA
        return (flat.X, flat.Y - UnitSurfaceLift(unit, x, y));
#else
        return (flat.X, flat.Y - GroundLift(x, y));
#endif
    }

    private (float X, float Y) FlatFeet(Unit unit, float x, float y)
    {
        var feet = FlatGroundPoint(x, y);
#if NEX_BETA
        // x/y 已包含格内位置。地面车和步兵的脚点与 UnitLayer 的 x+y 使用同一基准。
        feet.Y += unit.RenderFootOffset(_battleClock.Fraction) * TileHeight * Zoom;
#else
        if (unit.IsVehicle) feet.Y += TileHeight * Zoom / 2f;
#endif
        return feet;
    }

    /// <summary>
    /// 飞机按当前高度换算出的绘制倍率：落地时取母港基准（机场 1 倍、航母甲板 0.6 倍），
    /// 爬到巡航高度统一长到 1.25 倍。绘制和点选判定都用这一个函数，保证两者永远一致。
    /// </summary>
    private static float AircraftDrawScale(Unit unit)
    {
        // 坠毁过程中的飞机仍按高度缩放：从巡航大小一路缩回地面尺寸
        if (!unit.IsAircraft || (unit.IsDead && !unit.IsCrashing))
            return 1f;

        // 直升机固定按 art 里的 ModelScale（0.6）绘制，不跟着高度放大；
        // 只有固定翼飞机才在爬升到巡航高度时放大到 1.25 倍。
        // 停靠在机场/甲板上时也可以单独用 DockScale 调整大小（没写保持原样 1.0）
        if (unit.IsHelicopter)
        {
            var heliDocked = unit.HomeCarrierId is not null
                || (unit.HomeAirfieldId is not null && unit.Altitude <= 0.01f);
            if (!heliDocked)
                return 1f;

            return UnitArtRules.Get(unit.Type)?.DockScale
                ?? UnitArtRules.Get(BaseAircraftArtType(unit.Type))?.DockScale
                ?? 1f;
        }

        var ratio = unit.FlightAltitude > 0.01f
            ? Math.Clamp(unit.Altitude / unit.FlightAltitude, 0f, 1f)
            : 0f;

        // 飞机专用的倍率可逐机型配置：art 段 DockScale= 停靠大小、CruiseScale= 巡航大小。
        // 先看机型自己的段，再看它共用的基础机型段（舰载型 orca_cv/beag_cv 可单独配）。
        // 都没写时沿用引擎默认：舰载停靠 0.6、机场停机 1.0，巡航 1.25
        var ownArt = UnitArtRules.Get(unit.Type);
        var baseArt = UnitArtRules.Get(BaseAircraftArtType(unit.Type));
        var dockScale = ownArt?.DockScale ?? baseArt?.DockScale;
        var cruiseScaleSetting = ownArt?.CruiseScale ?? baseArt?.CruiseScale;

        var onCarrierDeck = unit.HomeCarrierId is not null;
        var docked = onCarrierDeck
            || (unit.HomeAirfieldId is not null && unit.Altitude <= 0.01f);
        var groundedScale = docked
            ? dockScale ?? (onCarrierDeck ? CarrierDeckScale : 1f)
            : 1f;

        var cruiseScale = cruiseScaleSetting ?? AircraftFullAltitudeScale;

        return groundedScale + (cruiseScale - groundedScale) * ratio;
    }

    /// <summary>飞机高度造成的影子横向偏移（像素）：太阳在左上，飞得越高影子越往右下跑。</summary>
    private float AircraftShadowShiftX(Unit unit) => (FlightHeight(unit) - ReliefBelow(unit)) * 2.6f * Zoom;

    /// <summary>飞机高度造成的影子纵向偏移（像素）：等距视角下纵向约为横向的一半。</summary>
    private float AircraftShadowShiftY(Unit unit) =>
        ((FlightHeight(unit) - ReliefBelow(unit)) * 1.3f - ReliefBelow(unit) * TileHeight) * Zoom;

#if NEX_BETA
    private float FlightHeight(Unit unit) => unit.RenderAltitude(_battleClock.Fraction);
    private float ReliefBelow(Unit unit) => unit.RenderSurface(_battleClock.Fraction);
#else
    private static float FlightHeight(Unit unit) => unit.Altitude;
    private static float ReliefBelow(Unit unit) => 0f;
#endif

    /// <summary>飞机按高度抬离地面的像素距离；停在航母甲板上还要再抬高一层甲板。</summary>
    private float AircraftHoverLift(Unit unit)
    {
        // 坠毁中的飞机仍有高度：只有真正坠地、变成地面残骸之后才不再抬升
        if (!unit.IsAircraft || (unit.IsDead && !unit.IsCrashing))
            return 0f;

        var lift = FlightHeight(unit) * TileHeight * Zoom;
#if NEX_BETA
        lift += unit.DriveBob(_elapsed) * TileHeight * Zoom;
#endif

        // 直升机悬停时轻微上下浮动：本体与影子分开，看起来是停在空中而不是钉在半空
        if (unit.IsHelicopter && unit.IsAirborne && !unit.IsLanding)
            lift += MathF.Sin(_elapsed * 2.2f + unit.Id * 0.7f) * 0.05f * TileHeight * Zoom;

        if (unit.IsDockedOnCarrier)
        {
            // 甲板高度来自 art 段的 DeckPad*（第三个值），落舰后每帧按当前机位刷新
            lift += unit.DeckHeight * TileHeight * Zoom;

            // 甲板高度差取整到整像素：落点已经是整数，抬升再带小数的话，
            // 船一开动飞机就会在相邻像素间来回跳，看起来是抖动
            lift = MathF.Round(lift);
        }

        return lift;
    }

    private bool TryGetUnitBodyRect(Unit unit, out float left, out float top, out float right, out float bottom,
        float shrink = .8f)
    {
        // 旧版点选框向内收，登车遮挡使用原尺寸。
        const float margin = 0f;

        left = top = right = bottom = 0f;
        var artKey = ArtKeyOf(unit);
        var feet = FeetPosition(unit);

        // 飞机停在空中：命中框跟着本体一起抬高（含停航母甲板的那一层），
        // 否则鼠标点到的只是它在地面的影子
        if (unit.IsAircraft && !unit.IsDead)
            feet = (feet.X, feet.Y - AircraftHoverLift(unit));

        // 飞机按高度会放大到 1.25 倍，判定矩形必须用与绘制完全相同的倍率，
        // 不然本体上半截点不中、只有靠近影子的下半截能选中
        var bodyScale = Zoom * AircraftDrawScale(unit);

        float drawLeft;
        float drawTop;
        Texture texture;

        if (_voxelSprites.TryGetValue(artKey, out var sprites))
        {
            var sprite = sprites[unit.Facing];

            texture = sprite.Texture;

            // 与 DrawUnit 完全一致：精灵按当前倍率缩放绘制，判定矩形也必须按同一比例缩放
            drawLeft = MathF.Round(feet.X) - sprite.AnchorX * bodyScale;
            drawTop = MathF.Round(feet.Y) - sprite.AnchorY * bodyScale;
        }
        else if (TryGetSequenceArt(InfantryVisual(unit), out var sequence))
        {
            var (action, frame) = SelectSequenceFrame(unit, sequence);
            var direction = SequenceDirection(unit.Facing, sequence.Directions);

            // 图集的 OpaqueBounds 覆盖的是整张图，这里按当前动作的那一格算矩形
            drawLeft = MathF.Round(feet.X) - action.AnchorX(frame, direction) * bodyScale;
            drawTop = MathF.Round(feet.Y) - action.AnchorY(frame, direction) * bodyScale;

            left = drawLeft;
            top = drawTop;
            right = drawLeft + action.CellWidth * bodyScale;
            bottom = drawTop + action.CellHeight * bodyScale;

            var frameCenterX = (left + right) * 0.5f;
            var frameCenterY = (top + bottom) * 0.5f;
            var frameHalfWidth = MathF.Max((right - left) * 0.5f * shrink, 4f);
            var frameHalfHeight = MathF.Max((bottom - top) * 0.5f * shrink, 6f);
            left = frameCenterX - frameHalfWidth;
            right = frameCenterX + frameHalfWidth;
            top = frameCenterY - frameHalfHeight;
            bottom = frameCenterY + frameHalfHeight;
            return true;
        }
        else
        {
            var art = GetArt(unit);
            var frameIndex = SelectFrame(unit, art);
            var frame = art.GetFrame(frameIndex);
            if (frame is null)
                return false;

            texture = frame;

            // 与 DrawUnit 同一套落点：按动作段的固定基准把脚底对齐格心
            drawLeft = MathF.Round(feet.X - texture.Width * bodyScale / 2f);
            drawTop = MathF.Round(feet.Y - (texture.Height - InfantryAnchorInset(unit, art)) * bodyScale);
        }

        var bounds = texture.OpaqueBounds;
        left = drawLeft + bounds.Left * bodyScale - margin;
        top = drawTop + bounds.Top * bodyScale - margin;
        right = drawLeft + bounds.Right * bodyScale + margin;
        bottom = drawTop + bounds.Bottom * bodyScale + margin;

        // 以轮廓中心为基准再收一圈，留一个最小像素尺寸，避免小精灵被收成零尺寸
        var centerX = (left + right) * 0.5f;
        var centerY = (top + bottom) * 0.5f;
        var halfWidth = MathF.Max((right - left) * 0.5f * shrink, 4f);
        var halfHeight = MathF.Max((bottom - top) * 0.5f * shrink, 6f);
        left = centerX - halfWidth;
        right = centerX + halfWidth;
        top = centerY - halfHeight;
        bottom = centerY + halfHeight;
        return true;
    }

#if !NEX_BETA
    private void UpdateControlGroups()
    {
        for (var number = 1; number <= 9; number++)
        {
            var down = Input.IsKeyDown(0x30 + number);
            var wasDown = _groupKeyHeld[number];
            _groupKeyHeld[number] = down;

            if (!down || wasDown)
                continue;

            if (Input.IsKeyDown(Key.Control))
            {
                _world.AssignControlGroup(number);
                continue;
            }

            var units = _world.ControlGroup(number);
            if (units.Count == 0)
                continue;

            _world.SelectMany(units);

            // 连按同一个编队键：把镜头移到这支队伍的中心，不用再手动拖过去
            if (number == _lastGroupKey && _elapsed - _lastGroupSeconds <= DoubleClickSeconds)
                CenterCameraOn(units);

            _lastGroupKey = number;
            _lastGroupSeconds = _elapsed;
        }
    }

#endif
    /// <summary>把镜头居中到一批单位的平均位置：世界坐标先投影到屏幕，再反过来平移相机。</summary>
    private void CenterCameraOn(IReadOnlyList<Unit> units)
    {
        float sumX = 0f;
        float sumY = 0f;

        foreach (var unit in units)
        {
            var tile = TileToScreen(unit.X, unit.Y);
            sumX += tile.X + TileWidth * Zoom / 2f;
            sumY += tile.Y + TileHeight * Zoom / 2f;
        }

        var centerX = sumX / units.Count;
        var centerY = sumY / units.Count;

        // 战术视口的中心（右侧还被侧边栏占掉一条），单位平均点落到这里
        _cameraX += centerX - SidebarLeft / 2f;
        _cameraY += centerY - Height / 2f;
    }

#if NEX_BETA
    /// <summary>
    /// 建筑挨打时按剩余血量播普通受损 / 金属受损声。
    /// 记录上一帧血量做比较，避免去改世界层的伤害结算路径。
    /// </summary>
    private void UpdateStructureDamageSounds()
    {
        foreach(var unit in _world.Units)
        {
            if(unit.Owner!=PlayerOwner || unit.IsLoaded) continue;
            if(_radarHp.TryGetValue(unit.Id,out float hp) && unit.Hp<hp){ RememberAttack(unit.X,unit.Y); if(DeckOn) DeckAlarm(unit.X,unit.Y,unit.Type,false,unit.Id); }
            if(unit.IsDead)_radarHp.Remove(unit.Id);
            else _radarHp[unit.Id]=unit.Hp;
        }
        foreach (var structure in _world.Structures)
        {
            if(DeckOn)ObserveConstruction(structure);
            if (structure.IsDead || structure.IsPacking || (structure.IsUnderConstruction &&
                (structure.Owner!=PlayerOwner || !_world.Experience.SiteAlerts)))
            {
                _structureHealth[structure.Id] = structure.Hp;
                continue;
            }

            if (_structureHealth.TryGetValue(structure.Id, out var previous) && structure.Hp < previous - 0.5f)
            {
                if(structure.Owner==PlayerOwner)
                {
                    bool fresh = RememberAttack(structure.CenterX,structure.CenterY);
                    if(DeckOn) DeckAlarm(structure.CenterX,structure.CenterY,structure.Type,true,structure.Id);
                    if(structure.IsUnderConstruction && !_observing && (_warnedSites.Add(structure.Id) || fresh))
                    {
                        Notice(DeckTitle(structure.Type)+"工地遇袭   ·   "+CommandHint("CenterOnRadarEvent","定位"));
                    }
                }
                var heavy = structure.Hp <= structure.MaxHp * 0.5f;
                PlayAt(heavy ? UnitSounds.BuildingMetalDamaged : UnitSounds.BuildingDamaged,
                    structure.CenterX, structure.CenterY, 0.55f);
            }

            _structureHealth[structure.Id] = structure.Hp;
        }
    }

    /// <summary>
    /// 环境声循环与可见事件分开。电磁脉冲即时播放，额外的滚雷分组延迟到达。
    /// </summary>
    private void UpdateWeatherAudio()
    {
        if (_sound is null || !_sound.IsAudible) return;
        var weather = LocalWeather;
        bool storm = weather.Type == WeatherType.Storm;
        if (storm && !_ambientStormActive)
            _sound.Play("WeatherIntro", 0.8f);
        _ambientStormActive = storm;
        UpdateWeatherBeds(weather);

        // 只给真实陆地落点补近场撞击声，硬地偏脆，积雪吸收冲击。
        if (weather.Type == WeatherType.Hail && weather.Intensity > 0.05f
            && _weatherOverlay.HailImpact > .035f && _elapsed >= _hailImpactUntil)
        {
            _sound.PlayHailImpact((.10f + .38f * _weatherOverlay.HailImpact) * weather.Intensity);
            _hailImpactUntil = _elapsed + 0.09f
                + (float)Random.Shared.NextDouble() * (0.46f - 0.30f * weather.Intensity);
        }

        if (_weatherOverlay.StrikeVersion != _lastAmbientStrike)
        {
            _lastAmbientStrike = _weatherOverlay.StrikeVersion;

            if (storm)
                _sound.Play("WeatherStrike", _weatherOverlay.StrikeVolume * (0.78f + (float)Random.Shared.NextDouble() * 0.14f));
        }
        if (_lastMagneticThunder!=_weatherOverlay.ThunderVersion)
        {
            _lastMagneticThunder=_weatherOverlay.ThunderVersion;
            if (weather.ElectricIntensity>0)
                _sound.PlayMagneticThunder(_weatherOverlay.ThunderVolume,_weatherOverlay.DistantThunder);
        }
        if (_weatherOverlay.PulseVersion != _lastDischarge)
        {
            _lastDischarge = _weatherOverlay.PulseVersion;
            if (weather.ElectricIntensity>0)
                _sound.PlayDischargePulse(.32f * weather.ElectricIntensity * (WeatherEvents.Find(WeatherType.ElectromagneticStorm)?.Sound ?? 1));
        }
    }

    private int _lastMagneticThunder;

    private void StopWeatherBeds()
    {
        foreach (int handle in _weatherBeds.Values)
            _sound?.StopLoop(handle, .5f);
        _weatherBeds.Clear();
        _ambientStormActive = false;
        _lastAmbientStrike = _weatherOverlay.StrikeVersion;
        _lastMagneticThunder = _weatherOverlay.ThunderVersion;
        _lastDischarge = _weatherOverlay.PulseVersion;
    }

    /// <summary>
    /// 把这一帧该有的天气持续声对齐到正在播的那几层。
    /// Key 相同 = 同一段声音，只改目标音量；Key 不同 = 换了一层，旧层淡出、新层淡入，交叉过渡。
    /// </summary>
    private void UpdateWeatherBeds(WeatherState weather)
    {
        if (_sound is null)
            return;

        // 干风与虫鸣各自缓慢变化。
        if (_elapsed >= _heatPulseUntil)
        {
            _cricketPulse = 0.05f + (float)Random.Shared.NextDouble() * 0.95f;
            _dryPulse = 0.45f + (float)Random.Shared.NextDouble() * 0.55f;
            _heatPulseUntil = _elapsed + 4f + (float)Random.Shared.NextDouble() * 5f;
        }

        _bedTargets.Clear();
        WeatherAudioPlan.Collect(
            new WeatherAudioInput(
                weather.Type,
                weather.Intensity,
                _cricketPulse,
                _dryPulse, _weatherOverlay.Daylight),
            _bedTargets);

        for(int i=0;i<WeatherMembers.Capacity;i++)
        {
            var child=weather.Members[i];
            float power=weather.PowerOf(child);
            if(power>0)WeatherAudioPlan.AddCompanion(new(child,power,
                _cricketPulse,_dryPulse,_weatherOverlay.Daylight),_bedTargets);
        }
        foreach (var bed in _bedTargets)
        {
            if (_weatherBeds.TryGetValue(bed.Key, out var handle) && handle != 0)
            {
                _sound.SetLoopVolume(handle, bed.Volume);
                continue;
            }

            var started = _sound.PlayWeatherBed(bed.Key, bed.Volume);
            if (started != 0)
                _weatherBeds[bed.Key] = started;
        }

        // 目标里没有的层：淡出后摘下，声道等它自己收完再回收
        _bedRetire.Clear();
        foreach (var pair in _weatherBeds)
        {
            var keep = false;
            for (var i = 0; i < _bedTargets.Count; i++)
            {
                if (_bedTargets[i].Key != pair.Key)
                    continue;

                keep = true;
                break;
            }

            if (!keep)
                _bedRetire.Add(pair.Key);
        }

        for (var i = 0; i < _bedRetire.Count; i++)
        {
            if (!_weatherBeds.Remove(_bedRetire[i], out var handle))
                continue;

            _sound.StopLoop(handle, WeatherBedFadeSeconds);
        }
    }

    /// <summary>
    /// 屏幕点是否落在水面上：天气层用它决定雨滴落点溅起的是地面水花还是水面涟漪。
    /// 反算前先减掉半格宽，和鼠标选格用的是同一套换算（TileToScreen 的锚点在格子左上角），
    /// 镜头缩放、平移之后落点依然对得上真正的水域。
    /// </summary>
    private bool IsWaterAtScreen(float screenX, float screenY)
    {
        if (_weatherOverlay.HeatGlintFilter is not {} sea)
            return WeatherTerrainAt(screenX, screenY) == TerrainType.Water;
        var point=SurfacePointAt(screenX,screenY,terrainOnly:true);
        int x=(int)MathF.Floor(point.X),y=(int)MathF.Floor(point.Y);
        return _world.TerrainAt(x,y)==TerrainType.Water && sea.MarineShare(x,y)<=0;
    }

    private TerrainType WeatherTerrainAt(float screenX, float screenY)
    {
        var point = SurfacePointAt(screenX,screenY,terrainOnly:true);
        return _world.TerrainAt((int)MathF.Floor(point.X),(int)MathF.Floor(point.Y));
    }

    private (float X,float Y) SurfacePointAt(float screenX, float screenY,bool terrainOnly=false)
    {
        var (tileX, tileY) = ScreenToTile(screenX - TileWidth * Zoom / 2f, screenY);
        bool decks=!terrainOnly && _bridgeTop>0 && AimAtDeck();
        int top=decks ? Math.Max(_maxTileLevel,_bridgeTop) : _maxTileLevel;
        if (top==0) return (tileX,tileY);
        // 从最高处向后逐格穿过视线。一级坡的交点可以是小数，不能只试整数高度。
        int x=(int)MathF.Floor(tileX+.5f*top);
        int y=(int)MathF.Floor(tileY+.5f*top);
        (float X,float Y)? wall=null;
        while (x+1>tileX && y+1>tileY)
        {
            float u=tileX-x,v=tileY-y;
            if (_world.IsInside(x,y))
            {
                // The severed deck keeps its command plane for engineers.
                if (decks && _world.BridgeAt(x,y) is {} span)
                {
                    float h=span.Level*.5f;
                    if (u+h>=0 && u+h<1 && v+h>=0 && v+h<1)return (tileX+h,tileY+h);
                }
                // 垂直崖面没有水平交点，未命中任何平台时光标应落在岩地。
                if (wall==null && _world.TerrainAt(x,y)==TerrainType.Rock) wall=(x+.5f,y+.5f);
                float lift=CellSurface(x,y).RayLift(u,v);
                if (u+lift>=0 && u+lift<1 && v+lift>=0 && v+lift<1)
                    return (tileX+lift,tileY+lift);
            }
            if (u<=v) x--;
            if (v<=u) y--;
        }
        return wall ?? (tileX,tileY);
    }

    /// <summary>
    /// 偶发鸟鸣与环境循环分开，按日照控制活跃度。
    /// </summary>
    private void UpdateAmbientSound()
    {
        if (_sound is null)
            return;

        // 极热：秃鹫在沙丘上空盘旋，隔一阵才嘶叫一声；掷不到就再空一段，不做成固定节拍
        if (LocalWeather.Type == WeatherType.Heat && _weatherOverlay.Daylight > .18f && _elapsed >= _vultureUntil)
        {
            if (Random.Shared.NextDouble() < 0.25)
            {
                var call = _sound.PlayVulture(.25f + Random.Shared.NextSingle() * .18f);
                _vultureUntil = _elapsed + (call > 0f ? call : 2f)
                    + 6f + (float)Random.Shared.NextDouble() * 12f;
            }
            else
            {
                _vultureUntil = _elapsed + 4f + (float)Random.Shared.NextDouble() * 7f;
            }
        }

        // 雾霾：能见度低、四下安静，只有偶尔传来的布谷鸟（或其他鸟）叫，音量压得比虫鸣低一档
        if (LocalWeather.Type is WeatherType.Clear or WeatherType.Smog && _weatherOverlay.Daylight > .12f && _elapsed >= _birdUntil)
        {
            if (Random.Shared.NextDouble() < 0.35)
            {
                var call = _sound.PlayCuckoo((LocalWeather.Type == WeatherType.Clear ? .32f : .15f) + Random.Shared.NextSingle() * .12f);
                _birdUntil = _elapsed + (call > 0f ? call : 1.5f)
                    + 5f + (float)Random.Shared.NextDouble() * 10f;
            }
            else
            {
                _birdUntil = _elapsed + 3.5f + (float)Random.Shared.NextDouble() * 6f;
            }
        }

        // 刮风与沙尘暴：荒野上空偶尔掠过一群乌鸦，稀稀拉拉几声就飞远，间隔比布谷鸟更长
        if (LocalWeather.Type is WeatherType.Wind or WeatherType.Sandstorm && _elapsed >= _crowUntil)
        {
            if (Random.Shared.NextDouble() < 0.3)
            {
                // 乌鸦一叫就是连着好几声「嘎」，同样的峰值下听感比秃鹫、布谷鸟突出，
                // 所以音量压得再低一档，只作为风声之上的远景点缀
                var call = _sound.PlayCrow(.22f + Random.Shared.NextSingle() * .11f);
                _crowUntil = _elapsed + (call > 0f ? call : 2f)
                    + 7f + (float)Random.Shared.NextDouble() * 13f;
            }
            else
            {
                _crowUntil = _elapsed + 5f + (float)Random.Shared.NextDouble() * 8f;
            }
        }

    }

    /// <summary>取走世界层这一帧攒下的音效事件并播掉；没音效库时直接丢弃，不让队列涨。</summary>
    private void PlayWorldSoundCues()
    {
        var cues = _world.SoundCues;
        if (cues.Count > 0 && _sound is not null)
        {
            for (var i = 0; i < cues.Count; i++)
            {
                var cue = cues[i];
                if (cue.Position is { } point)
                    PlayAt(cue.Name, point.X, point.Y, .9f);
                else
                    _sound.Play(cue.Name, .9f);
            }
        }

        if (cues.Count > 0)
            _world.ClearSoundCues();
    }
#endif

#if !NEX_BETA
    private bool TryClickBuildPanel()
    {
        var items = SidebarItems;
        var buttonWidth = CameoSlotWidth * SidebarScale;
        var buttonHeight = CameoSlotHeight * SidebarScale;

#if NEX_BETA
        var start = BuildPageStart(items.Length);
        var count = Math.Min(BuildItemsPerPage, items.Length - start);
#else
        const int start = 0;
        var count = items.Length;
#endif

        for (var local = 0; local < count; local++)
        {
            var (x, y) = BuildButtonOrigin(local);
            if (!IsInButton(x, y, x + buttonWidth, y + buttonHeight))
                continue;

            var item = items[start + local];
            if (item.StructureType is not null)
            {
                // 前置建筑没造出来时按钮是锁着的：吃掉这次点击，不进入放置模式
                if (!_world.IsUnlocked(PlayerOwner, item.StructureType))
                    return true;

                // 同时在造的建筑已到上限：按钮压暗且点不动，等前面某座完工
                if (!_world.CanStartConstruction(PlayerOwner))
                    return true;

                BuildType = BuildType == item.StructureType ? null : item.StructureType;
                _repairMode = false;
                _sellMode = false;
            }
            else
            {
                // 科技树前置没建成时按钮是锁着的：吃掉这次点击，不下单
                if (!_world.IsProductUnlocked(PlayerOwner, item.ProductType!))
                    return true;

                EnqueueProduct(item.ProductType!);
            }

#if NEX_BETA
            _sound?.Play("MenuBuild", 0.75f);
#endif
            return true;
        }

        return false;
    }

    /// <summary>右键点建造栏里已排队的单位：取消最新一个并退还造价，命中时返回 true。</summary>
    private bool TryCancelProduct()
    {
        var items = SidebarItems;
        var buttonWidth = CameoSlotWidth * SidebarScale;
        var buttonHeight = CameoSlotHeight * SidebarScale;

#if NEX_BETA
        var start = BuildPageStart(items.Length);
        var count = Math.Min(BuildItemsPerPage, items.Length - start);
#else
        const int start = 0;
        var count = items.Length;
#endif

        for (var local = 0; local < count; local++)
        {
            var (x, y) = BuildButtonOrigin(local);
            if (!IsInButton(x, y, x + buttonWidth, y + buttonHeight))
                continue;

            var item = items[start + local];
            return item.ProductType is not null && _world.CancelProduction(PlayerOwner, item.ProductType);
        }

        return false;
    }

    /// <summary>
    /// 步兵/载具按钮：常规单位在自己那些能造它的工厂里挑排队最短的一座下单；
    /// 舰载型只能由航母自己造，所以在己方航母里挑排队最短的一艘。
    /// </summary>
    private void EnqueueProduct(string productType)
    {
        if (ProductCatalog.IsCarrierDeckVariant(productType))
        {
            Unit? carrier = null;
            var shortest = int.MaxValue;

            foreach (var unit in _world.Units)
            {
                if (unit.Owner != PlayerOwner || unit.IsDead || !GameWorld.IsCarrier(unit))
                    continue;

                var queued = _world.ProductionQueueCount(unit, productType);
                if (queued >= shortest)
                    continue;

                shortest = queued;
                carrier = unit;
            }

            if (carrier is not null)
                _world.EnqueueProduction(carrier, productType);

            return;
        }

        Structure? factory = null;
        var factoryShortest = int.MaxValue;

        foreach (var structure in _world.Structures)
        {
            if (structure.Owner != PlayerOwner || structure.IsDead || structure.IsUnderConstruction)
                continue;

            var definition = ProductCatalog.Get(productType);
            if (definition is null || definition.FactoryType != BuildingCatalog.FactoryKind(structure.Type))
                continue;

            var queued = _world.ProductionQueueCount(structure, productType);
            if (queued >= factoryShortest)
                continue;

            factoryShortest = queued;
            factory = structure;
        }

        if (factory is not null)
            _world.EnqueueProduction(factory, productType);
    }

    private bool TryClickTabBar()
    {
        int branch=CommandBranchAt();
        if(branch>=0){_branch=branch;return true;}
        int tab=TabAt();
        if(tab<0)return false;
        var previous=_tabs.Current;
        _tabs.Select((BuildTab)tab);
        OnSidebarTab(previous);
        return true;
    }

    private void UpdateTabHotkeys()
    {
        var previous=_tabs.Current;
        if(_tabs.UpdateHotkeys(Input.IsKeyDown(Key.Q),Input.IsKeyDown(Key.W),
            Input.IsKeyDown(Key.E),Input.IsKeyDown(Key.R))!=null)
            OnSidebarTab(previous);
        UpdateToolHotkeys();
    }

    private bool TryClickTopButtons()
    {
        int tool=ToolAt();
        if(tool<0)return false;
        ToggleTool(tool);
        return true;
    }

#endif
    private bool IsInButton(float left, float top, float right, float bottom)
    {
        return Input.MouseX >= left && Input.MouseX <= right && Input.MouseY >= top && Input.MouseY <= bottom;
    }

    /// <summary>
    /// 右键只负责取消：先退出维修 / 出售 / 建造模式，点建造栏里的排队产品则退款取消，
    /// 其余情况取消当前选择（单位与建筑一起取消），不再下达移动或攻击指令。
    /// </summary>
    /// <summary>
    /// 右键拖动主视图（复刻原版）：在战场上按住右键移动就平移镜头，
    /// 超过拖动阈值后不再触发右键单击的取消逻辑；单击仍然照旧。
    /// 界面区域（侧栏 / 选兵面板）上的右键保持原来的即时行为。
    /// </summary>
    private void UpdateRightMouse()
    {
        if (Input.RightPressed)
        {
            if (IsPointerOverInterface())
            {
                HandleRightClick();
                _rightPanArmed = false;
                _rightPanDragging = false;
            }
            else
            {
                _rightPanArmed = true;
                _rightPanDragging = false;
                _rightPanStartX = Input.MouseX;
                _rightPanStartY = Input.MouseY;
                _rightPanLastX = Input.MouseX;
                _rightPanLastY = Input.MouseY;
            }

            return;
        }

        if (!_rightPanArmed)
            return;

#if NEX_BETA
        if (Input.RightDown || Input.RightReleased)
#else
        if (Input.RightDown)
#endif
        {
            var dx = Input.MouseX - _rightPanLastX;
            var dy = Input.MouseY - _rightPanLastY;
            _rightPanLastX = Input.MouseX;
            _rightPanLastY = Input.MouseY;

            if (!_rightPanDragging)
            {
                var totalX = Input.MouseX - _rightPanStartX;
                var totalY = Input.MouseY - _rightPanStartY;
                _rightPanDragging = MathF.Abs(totalX) >= DragThreshold || MathF.Abs(totalY) >= DragThreshold;
                if (!_rightPanDragging && Input.RightDown) return;
                if (!_rightPanDragging) dx = dy = 0;
            }

            // β 按需求把拖拽方向整体颠倒：手往左拖，镜头向右平移，手往右拖镜头向左
#if NEX_BETA
            _cameraX -= dx;
            _cameraY -= dy;
#else
            _cameraX += dx;
            _cameraY += dy;
#endif
            if (Input.RightDown) return;
        }

        if (Input.RightReleased)
        {
            // 从来没拖动过：按普通右键单击处理（取消选择、退出建造 / 光标模式等）
            if (!_rightPanDragging)
                HandleRightClick();

            _rightPanArmed = false;
            _rightPanDragging = false;
        }
    }

    /// <summary>光标是否落在侧栏或右下角选兵面板等界面区域上。</summary>
    private bool IsPointerOverInterface()
    {
#if NEX_BETA
        if(InFrontier && FrontierHit()>=0)return true;
        if(DeckOn && (DeckHit()!=0||OnLabControls))return true;
        if (OverSkillPanel || OverTime || _timeDragging) return true;
#endif
        if (Input.MouseX >= SidebarLeft && Input.MouseY < SidebarUiBottom)
            return true;

        return TryGetUnitPanelRect(out var panelLeft, out var panelTop, out var panelRight, out var panelBottom)
            && Input.MouseX >= panelLeft && Input.MouseX <= panelRight
            && Input.MouseY >= panelTop && Input.MouseY <= panelBottom;
    }

    private void HandleRightClick()
    {
#if NEX_BETA
        if (_skillTarget != null) { _skillTarget = null; return; }
        if (OverSkillPanel && !SkillModal && _superWeaponTargeting == null && !CursorModeActive && BuildType == null)
        {
            CancelSkillProduction();
            return;
        }
        if(OverTime || _timeDragging) return;
#endif
        // 天气风暴瞄准中：右键取消，不落到世界或其他界面
        if (_superWeaponTargeting is not null)
        {
            _superWeaponTargeting = null;
            return;
        }

        // 幻影坦克伪装轮盘打开时，右键先把它收起来
        if (_mirageWheelOpen)
        {
            CloseMirageWheel();
            return;
        }

        // 武器选择方框打开时，右键只负责收起方框
        if (_weaponPickerOpen)
        {
            CloseWeaponPicker();
            return;
        }

        // 甲板轮盘打开时，右键先把它收起来
        if (_deckWheelOpen)
        {
            CloseCarrierDeckWheel();
            return;
        }

#if NEX_BETA
        if (TryCancelProduct()) return;
#endif
        // 战场上右键退出维修和出售模式
        if (CursorModeActive)
        {
            _repairMode = false;
            _sellMode = false;
            return;
        }

        if (BuildType is not null)
        {
            BuildType = null;
            return;
        }

#if !NEX_BETA
        // 右键建造栏里排队的产品 = 取消最新一个并退款
        if (TryCancelProduct())
            return;

        // 右下角建造面板压在侧边栏上，右键要先给它处理，不能被侧边栏拦截
        if (TryClickProductionPanelRightClick())
            return;

#endif
        // 侧边栏属于界面，右键落在上面不改变世界里的选择
        if (Input.MouseX >= SidebarLeft && Input.MouseY < SidebarUiBottom)
            return;

        // 左下角选兵面板同样是界面，右键点它不该把当前选择清空
        if (TryGetUnitPanelRect(out var panelLeft, out var panelTop, out var panelRight, out var panelBottom)
            && Input.MouseX >= panelLeft && Input.MouseX <= panelRight
            && Input.MouseY >= panelTop && Input.MouseY <= panelBottom)
            return;

        _world.ClearSelection();
    }

    /// <summary>主菜单 / 征服模式的更新入口；测试模式仍走原来的 Update 主流程。</summary>
    private void UpdateShell(float delta)
    {
        if (_mode == GameMode.MainMenu)
        {
            _menu ??= new MainMenuScene();
#if NEX_BETA
            var action = UpdateClientMenu(delta);
#else
            var action = _menu.Update(Input, delta, Width, Height);
#endif

            if (action == MenuAction.OpenSkirmish)
                EnterMapSelect(MapSelectMode.Skirmish);
            else if (action == MenuAction.OpenCampaign)
                EnterMapSelect(MapSelectMode.Campaign);
#if NEX_BETA
            else if (action is MenuAction.OpenPerfTest or MenuAction.OpenFrontier or
                MenuAction.OpenFrontierVolcano or MenuAction.OpenProvingGround)
            {
                // 实验室菜单和数字键共用同一个确认入口。
                if (_menu.ReadyFrontier is not {} selected)
                {
                    _menu.OpenFrontierSetup(_shotPath==null,action);
                    return;
                }
                _frontierSession=selected;
                _menu.ReleaseFrontierSetup();
                _pendingMap=null;
                _flatPerf=action==MenuAction.OpenPerfTest;
                _labStartSite=action==MenuAction.OpenProvingGround?selected.StartView:-1;
                if(_flatPerf)
                {
                    _previousPerfHud=_performance.Visible;
                    _performance.Visible=selected["PerformanceHud"]!=0;
                }
                EnterTestMode(weatherLab:action==MenuAction.OpenProvingGround,
                    frontier:action is MenuAction.OpenFrontier or MenuAction.OpenFrontierVolcano,
                    volcano:action==MenuAction.OpenFrontierVolcano);
            }
#endif
            else if (action == MenuAction.Quit)
                Window.Close();
        }
        else if (_mode is GameMode.SkirmishLobby or GameMode.CampaignSelect)
        {
            var scene = _mapSelect;
            var action = scene?.Update(Input, delta, Width, Height) ?? MapSelectAction.None;
            if (action == MapSelectAction.Start && scene is not null)
            {
                _pendingMap = scene.SelectedMap;
#if NEX_BETA
                _flatPerf = false;
#endif
                if (_menu is not null)
                {
                    _menu.SelectedFaction = scene.SelectedFaction;
                    _menu.SelectedDifficulty = scene.SelectedDifficulty;
                }

                EnterTestMode();
            }
            else if (action == MapSelectAction.Back)
            {
                ReturnToMenu(escapeHeld: true);
            }
        }
        else if (_mode == GameMode.Conquest)
        {
            _conquest ??= new ConquestScene(Width, Height, BuildConquestUnitArt());
            if (_conquest.Update(Input, delta, Width, Height) == ConquestSceneAction.BackToMenu)
                ReturnToMenu(escapeHeld: false);
        }

        if (_shotPath is not null && ++_frames >= _shotFrame)
        {
            CaptureFrame(_shotPath);
            Window.Close();
        }
    }

    private void DrawShell()
    {
#if !NEX_BETA
        Window.CursorVisible = true;
#endif
        Window.Clear(0.030f, 0.045f, 0.038f);

        if (_mode == GameMode.MainMenu)
            _menu?.Draw(Renderer, Input, Width, Height);
        else if (_mode is GameMode.SkirmishLobby or GameMode.CampaignSelect)
            _mapSelect?.Draw(Renderer, Input, Width, Height);
        else if (_mode == GameMode.Conquest)
            _conquest?.Draw(Renderer, Input, Width, Height);
    }

    /// <summary>命令行 --map 序号：按遭遇战地图列表取一张，供开发期抓帧验证。</summary>
    private void ResolveMapOption()
    {
        if (_mapOrdinal <= 0)
            return;

        var gameDirectory = Ra2AssetLibrary.FindGameDirectory();
        if (gameDirectory is null)
            return;

        _mapCatalog ??= MapCatalog.Load(gameDirectory);
        var maps = _campaignMap ? _mapCatalog.CampaignMaps : _mapCatalog.SkirmishMaps;
        var index = _mapOrdinal - 1;
        if (index >= 0 && index < maps.Count)
            _pendingMap = maps[index];
    }

    /// <summary>打开地图选择界面：第一次打开时扫描游戏目录里的地图包。</summary>
    private void EnterMapSelect(MapSelectMode mode)
    {
        var gameDirectory = Ra2AssetLibrary.FindGameDirectory();
        if (gameDirectory is null)
        {
            _menu ??= new MainMenuScene();
            _menu.Status = "未找到原版游戏目录，无法读取地图";
            return;
        }

        try
        {
            _mapCatalog ??= MapCatalog.Load(gameDirectory);
        }
        catch (Exception exception)
        {
            _menu ??= new MainMenuScene();
            _menu.Status = "读取地图失败：" + exception.Message;
            return;
        }

#if NEX_BETA
        _mapSelect = arriving ?? CreateSelector(_mapCatalog, mode);
        ClearArrival();
        _mapSelect.OnOpen(Input);
#else
        _mapSelect = new MapSelectScene(_mapCatalog, mode,
            _menu?.SelectedFaction ?? _playerFaction,
            _menu?.SelectedDifficulty ?? _difficulty)
        {
            Catalog = _mapCatalog,
        };
#endif
        _mode = mode == MapSelectMode.Skirmish ? GameMode.SkirmishLobby : GameMode.CampaignSelect;
    }

    /// <summary>进入测试模式：第一次进入才加载原版素材，失败时退回菜单并显示原因。</summary>
    private void EnterTestMode(bool weatherLab = false, bool frontier = false, bool volcano = false)
    {
        if (_weatherLab)
            _zoom = _zoomBeforeWeatherLab;
        _weatherLab = weatherLab;
#if NEX_BETA
        RefreshGraphicsSettings();
        float entryZoom=_zoom;
        InFrontier = frontier;
        _worldMap = false; // 世界地图仅保留开发命令行入口。
        _labHidden = _labToggleHeld = _labSuppressReveal = false;
        ResetLabTime();
#endif

        // 主菜单里选的阵营与难度；α 版只有盟军、难度固定普通
#if NEX_BETA
        if (_menu is not null)
        {
            _playerFaction = _menu.SelectedFaction;
            _difficulty = _menu.SelectedDifficulty;
            if (_frontierSession!=null)
            {
                _frontierPreviousFaction=_playerFaction;
                _playerFaction=_frontierSession.Faction;
            }
        }
#else
        _playerFaction = Faction.Allied;
#endif

        try
        {
            // 每次从菜单进来都按新对局处理；上一局已经打完的话下面会换一个干净世界
            _matchOver = false;
            _battleReportPath = null;

            // 遭遇战大厅/战役选择页点了「开始」才带地图；直接从菜单进来沿用内置沙盘
            _map = _pendingMap?.Map;
            _mapSize = _map is null ? DefaultMapSize : _map.Width + _map.Height - 1;

#if NEX_BETA
            if (InFrontier) _mapSize=FrontierMap.Width;
            else if (_weatherLab)
                _mapSize = WeatherLabMap.WorldSize;
            else if (_map is null && _flatPerf)
                _mapSize = PerfMapSizeFor(StressPerSideRequested());
#endif

            // 从对局退回主菜单再进来、且换了阵营、换了地图或上一局已经分出胜负：
            // 载具的阵营色是按加载时的阵营烘的，换阵营必须整体重载一次素材（并换一个干净世界），
            // 否则苏军坦克会沿用盟军局里的敌方红色；打完的局也要重开，免得一进来就停在结算画面
            if (frontier || _world.Width != _mapSize
#if NEX_BETA
                || _frontierSession!=null
#endif
                || (_testAssetsLoaded
                    && (
#if NEX_BETA
                        _pendingMap?.Mission!=null || _pendingMap?.Volcano!=null || GraphicsQuality.Active != GraphicsQuality.Selected(Width, Height) ||
#endif
                        _world.PlayerFaction != _playerFaction
                        || _world.Outcome != SkirmishOutcome.Ongoing
                        || _world.EnemyAi?.Difficulty != _difficulty
                        || !ReferenceEquals(_loadedMap, _map)
                        || _loadedWeatherLab != _weatherLab)))
            {
                ResetBattleWorld();
            }

            LoadTestAssets(weatherOcean: weatherLab,volcanic: frontier && volcano);

#if NEX_BETA
            // 大规模单位压测：环境变量 NEX_STRESS=<每边坦克数> 时开局直接摆两军对冲
            if(!InFrontier) SpawnStressArmyIfRequested();
            if(_flatPerf && _frontierSession!=null)_world.Fog.Recompute(_world,PlayerOwner);
            if(_frontierSession!=null && _shotPath==null)
            {
                try {_frontierSession.Save(_frontierSession.SavePath);}
                catch(Exception e) when(e is IOException or UnauthorizedAccessException)
                {Console.Error.WriteLine($"{_frontierSession.Title}仅本局生效，未能保存设置。{e.Message}");}
            }
#endif

            _mode = GameMode.Test;
        }
#if NEX_BETA
        catch (OperationCanceledException) when (!Window.IsRunning) { }
#endif
        catch (Exception exception)
        {
#if NEX_BETA
            if(frontier || _frontierSession!=null || _pendingMap?.Volcano!=null || _pendingMap?.Mission!=null)
            {
                InFrontier=false;
                _weatherLab=false;
                _flatPerf=false;
                _labStartSite=-1;
                CloseFrontierSession();
                _zoom=entryZoom;
                ResetBattleWorld();
            }
#endif
            _menu ??= new MainMenuScene();
            _menu.Status = "测试模式加载失败：" + exception.Message;
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "crash.log"), exception.ToString());
        }
    }

#if NEX_BETA
    /// <summary>
    /// 压测规模：每边多少辆。没设 NEX_STRESS 时按 2000 对 2000；
    /// 设成 0 或负数表示不摆压测部队。
    /// </summary>
    private int StressPerSideRequested()
    {
        if(_frontierSession?.Action==MenuAction.OpenPerfTest)return _frontierSession["StressPerSide"];
        var raw = Environment.GetEnvironmentVariable("NEX_STRESS");
        if (string.IsNullOrWhiteSpace(raw))
            return EcoStressRequested?500:2000;

        return int.TryParse(raw, out var perSide) ? Math.Clamp(perSide, 0, 20000) : 0;
    }

    internal static StressFormation PerfFormation(int perSide) =>
        new(perSide,perSide>0 && EcoStressRequested?160:FlatPerfMapSize);

    private static int PerfMapSizeFor(int perSide)=>PerfFormation(perSide).Size;

    /// <summary>
    /// 在性能测试场里摆出双方压测部队，并让两军对冲。
    /// 菜单使用本图设置。直达模式仍读取 NEX_STRESS。
    /// </summary>
    private void SpawnStressArmyIfRequested()
    {
        // 压测部队只出现在性能测试场，其他模式与综合试验场保持原样
        if (!_flatPerf || _weatherLab)
            return;

        var perSide = StressPerSideRequested();
        if (perSide <= 0)
            return;

        // 玩家与电脑各用自己阵营的坦克，配色才能一蓝一红
        var playerType = _playerFaction == Faction.Soviet ? "htnk" : "gtnk";
        var enemyType = _playerFaction == Faction.Soviet ? "gtnk" : "htnk";

        // 压测场直接摆成「一对一并肩」的格网：每辆蓝车旁边就站着一辆红车，
        // 间距在坦克射程之内，开局全部单位同时开火——测的就是大规模交火本身的成本。
        // 摆成两个方阵对冲的话只有最前排能打到人，后排光走路，量不到对战负载
        var formation=PerfFormation(perSide);
        var pitch=formation.Pitch;

        var playerUnits = new List<Unit>(perSide);
        var enemyUnits = new List<Unit>(perSide);

        for (var i = 0; i < perSide; i++)
        {
            var (x,y)=formation.Position(i);

            // 第五个参数是移动速度：给 0 的车会钉在原地
            playerUnits.Add(_world.Spawn(playerType, Scenario.PlayerOwner, x, y, 1.6f));
            enemyUnits.Add(_world.Spawn(enemyType, EcoStress?1+i%8:Scenario.EnemyOwner, x + pitch, y, 1.6f));
        }

        // 两军对冲：每辆车点名攻击正对面的那辆，由单位状态机自己走进射程开火。
        // 只下移动指令的话，移动中的单位不会自动索敌，8000 辆车只会堵成一堵墙、一炮不放
        for (var i = 0; i < playerUnits.Count; i++)
        {
            _world.OrderAttack(new[] { playerUnits[i] }, enemyUnits[i]);
            _world.OrderAttack(new[] { enemyUnits[i] }, playerUnits[i]);
        }
        if(EcoStress)SetupEcoStress();
    }
#endif

    /// <summary>换一个干净世界并清掉上一局追加的贴图列表，供重开对局使用。</summary>
    private void ResetBattleWorld()    {
        _world = new GameWorld(_mapSize, _mapSize);
#if NEX_BETA
        ClearCampaign();
        _detailSlide=default;
        SyncCargoPage(null);
        // 重开对局时先收起上一局的海况，启动天气由 LoadTestAssets 在读取配置后统一应用。
        _sea.SnapToTarget(WeatherType.Clear,0);
        // 自动天气重新排程，避免沿用上一局剩下的计时
        _weatherSchedule.Reset();
#endif
#if NEX_BETA
        ReleaseBattleMarks();
        ReleaseRankBadges();
        _unitBarAtlas?.Dispose();
        _unitBarAtlas = null;
        _unitBadgeAtlas?.Dispose();
        _unitBadgeAtlas = null;
        _largeBadgeAtlas?.Dispose();
        _largeBadgeAtlas = null;
        ReleaseWaterBursts();
#endif
        _decals.Clear();

        // 素材加载会把树、石头、弹坑焦痕与岸边水带追加进列表；
        // 重载前先清空，避免同一批贴图被追加两份
        // 三块地形的树、石头在重新载入时会换成新列表，旧列表先清空
        foreach (var sprites in new[] { _zoneTrees, _zoneRocks })
            foreach (var group in sprites)
            {
                foreach (var sprite in group)
                {
                    sprite.BodyTexture?.Dispose();
                    sprite.ShadowTexture?.Dispose();
                }
                group.Clear();
            }
        _disguiseTree = null;
        _zoneTheaters = Array.Empty<TheaterProfile>();
        _zoneCatalogs = Array.Empty<TileSetCatalog?>();
        _zonePalettes = Array.Empty<Palette?>();
        _craterSmudges.Clear();
        _burnSmudges.Clear();
        _craterPixels.Clear();
        _burnPixels.Clear();
#if NEX_BETA
        foreach (var band in _shoreBands)
            band.Texture.Dispose();
#endif
        _shoreBands.Clear();

        _tabs.Select(BuildTab.Structures);
#if NEX_BETA
        ResetSidebar();
#else
        _branch=-1;_heldRepair=_heldSell=false;
#endif
        // 地形与地图掩码都随世界一起失效，下次载入按新地图重新生成
        _mapCells = null;
        _tileLevel = null;
        _maxTileLevel = 0;
        _decorations.Clear();
#if NEX_BETA
        _standingRoots.Clear();
#endif
        _drawOrder.Clear();
        ReleaseScenery();
#if NEX_BETA
        ReleaseV1();
        ReleaseWeaponClips();
        ReleaseShotArt();
        ReleaseFieldArt();
        _wildlife?.Dispose();
        _wildlife=null;
        _ecoAi=null;
        _lastSeenEffectId=0;
#endif
        _terrain?.Dispose();
        _minimapTerrain?.Dispose();
#if NEX_BETA
        _detailTerrain?.Dispose();_detailTerrain=null;
        _volcanic?.Dispose();
        _volcanic=null;
        _coldLava?.Dispose();
        _coldLava=null;
        _oceanMesh.ReleaseSkirmishOcean();
        _oceanMesh.SetWaterOptics(null,string.Empty);
        _weatherOverlay.ReliefBasins=null;
        _matchLandscape = null;
        MatchArt = new();
        ReleaseWeatherOcean();
        ReleaseLunar();
        _earthAtlas?.Dispose();
        _earthAtlas=null;
        _earth=null;
        _overview=false;
        _weatherOverlay.LabSurface = null;
        _weatherOverlay.WaterLevels = null;
        _weatherOverlay.Banks = null;
        _labCorners = null;
        ReleaseRanges();
        ReleaseFrontierRanges();
        _frontierViews=[];
        _frontierCity=null;
        ReleaseSun();
        _weatherOverlay.ReleaseWeatherTextures();
        _plateaus.Clear();
        _rampTypes = null;
        _mapRamps=[];
        _shoreline = null;
        _lastContact.Clear();
        _washMarks.Clear();
        _footWaves.Clear();
        ReleaseGround();
#endif
        _mapTileCatalog = null;
        _testAssetsLoaded = false;
    }

    private void EnterConquestMode()
    {
        _conquest ??= new ConquestScene(Width, Height, BuildConquestUnitArt());
        _mode = GameMode.Conquest;
    }

    /// <summary>
    /// 征服模式的单位美术：苏军 / 盟军的坦克与步兵素材。
    /// 只读需要的几份 SHP / VXL，读完就关掉素材包；找不到原版目录时返回 null，
    /// 棋盘会退回矢量棋子，不影响进入征服模式。
    /// </summary>
    private ConquestUnitArt? BuildConquestUnitArt()
    {
        var gameDirectory = Ra2AssetLibrary.FindGameDirectory();
        if (gameDirectory is null)
            return null;

        try
        {
            using var library = Ra2AssetLibrary.Open(gameDirectory);

            var palette = library.LoadPalette(_theater.UnitPalette)
                ?? library.LoadPalette("unittem.pal");
            if (palette is null)
                return null;

            return ConquestUnitArt.Load(
                library,
                palette.Remap(PlayerColorStart, PlayerColors),
                palette.Remap(PlayerColorStart, EnemyColors),
                LoadVoxelVpl(library, gameDirectory));
        }
        catch (Exception exception)
        {
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "conquest-art.log"),
                exception.ToString());
            return null;
        }
    }

    private void ReturnToMenu(bool escapeHeld)
    {
#if NEX_BETA
        ClearCampaign();
        // A dedicated studio process must never reuse its static tables for another map.
        if(_studio!=null){Window.Close();return;}
        _detailSlide=default;
        SyncCargoPage(null);
        if(InFrontier)
        {
            _zoom=_frontierOldZoom;
            InFrontier=false;
            _frontierViews=[];
            ReleaseFrontierRanges();
            _frontierCity=null;
        }
        CloseFrontierSession();
        ReleasePowers();
        FadeBattleSources();
        StopWeatherBeds();
#endif
        _menu ??= new MainMenuScene();
        _menu.Status = null;
        // 菜单里的阵营按钮回显当前对局的阵营，避免显示与实际不一致
        _menu.SelectedFaction = _playerFaction;
        _menu.SelectedDifficulty = _difficulty;
        if (escapeHeld)
            _menu.SuppressEscape();

        // 回菜单后下一次进入遭遇战要重新选地图，避免沿用上一局的地图
        _mapSelect = null;
        _pendingMap = null;
        _mode = GameMode.MainMenu;
    }


    protected override void Draw()
    {
#if NEX_BETA
        DrawFrameContent();
        if (_mode==GameMode.Test) DrawPowerNotice();
        if(_mode==GameMode.Test && !_optionsOpen && _campaign!=null)DrawCampaignHud();
        // 仅在最终 UI 上方绘制一次。暂停、结算、侧栏也走相同的指针路径。
        DrawGamePointer();
    }

    private void DrawFrameContent()
    {
        _unitPicks.Begin(_world);
#endif
#if NEX_BETA
        if (_mediaBrowser is not null)
        {
            Window.Clear(0.032f,0.058f,0.075f);
            _mediaBrowser.Draw(Renderer, Width, Height);
            return;
        }
#endif
        if (_mode != GameMode.Test)
        {
            DrawShell();
            return;
        }

        Window.Clear(0.07f, 0.09f, 0.07f);

#if NEX_BETA
        if (_overview && _earth!=null) { DrawEarthOverview(); return; }
        // 地图先铺一层同尺寸的矩形底板，菱形四角不再露出清屏黑
        if (_performance.Profiling) Renderer.MarkGpu(0);
        var cameraOrigin=(_cameraX,_cameraY);
        try
        {
        var shake=CameraShake();
        _cameraX+=shake.X;_cameraY+=shake.Y;
        if(!TerrainPreview)QueueLavaPaint();
        DrawMapBackdrop();
        var weatherOrigin = TileToScreen(0, 0);
        if (!TerrainPreview)
        {
            _weatherOverlay.SetView(_world, weatherOrigin.X, weatherOrigin.Y, Zoom, _maxTileLevel, _mapCells, (int)SidebarLeft, Height);
            if (!_theater.Extension.Equals(".lun", StringComparison.OrdinalIgnoreCase))
                _weatherOverlay.PrepareCloudLight(Width, Height, LocalWeather.Type, _weatherDarkness, LightingPhase,
                    _optical && _oceanMesh.Laboratory is { ViewStage: 2, Style.Shafts: > 0 } ? _waterDepth : null);
        }
#endif
        DrawTerrain();
#if NEX_BETA
        if (_performance.Profiling) Renderer.MarkGpu(1);
        if (TerrainPreview)
        {
            if (_originalLunarGround != null) DrawLunarDrive();
            if (_launchMode is "urban" or "citygallery" || SortFieldPreview) DrawCityPreview();
            else if (_coastPreview && FieldEnabled && _launchMode != "riverbank")
            {
                DrawOre();
                foreach (var decoration in _decorations)
                    if (IsDecorationInView(decoration)) DrawDecorationBody(decoration);
            }
            if (_performance.Profiling) { Renderer.MarkGpu(2); Renderer.MarkGpu(3); }
            return;
        }
        if(UseSun && GraphicsQuality.Active.MountainShadows) _plateaus.DrawLight(Renderer,weatherOrigin.X+30*Zoom,weatherOrigin.Y+15*Zoom,Zoom,Width,Height,_sunDirect,_sunLow,ObjectShadow);
        _weatherOverlay.PavedSurface = TemperatePack.Fourth && _temperateView != null ? _pavedCells : null;
        DrawWindTrail();
        _weatherOverlay.DrawSurface(Renderer, Width, Height, _mapCells, _labCorners);
#endif
        DrawOre();
        // 弹坑与焦痕是贴在地面上的印记，压在地形与矿之上、单位与建筑之下
        DrawDecals();
#if NEX_BETA
        DrawGroundOverlays();
        DrawIrradiatedCells();
#endif
        // 高度网格暂时关闭，需要恢复时取消下一行注释即可
        // DrawAircraftAltitudeGrids();
        DrawScene();
#if NEX_BETA
        if (_performance.Profiling) Renderer.MarkGpu(2);
        DrawFootWaves(front:true);
        _weatherOverlay.DrawUnitSpray(Renderer);
#endif

#if NEX_BETA
        if (!_observing && !(FlightUI && _avHidden)) DrawRallyPoint();
#else
        if (!_observing) DrawRallyPoint();
#endif

        // 天气风暴：闪电先从云层里劈下来，再把乌云压在闪电上方，最后整体压暗
        DrawCombatEffects();
#if NEX_BETA
        DrawDangerMarkers();
        if(PowerOn)DrawPowerSignals();
        else
#endif
        DrawWeatherStormClouds();

#if NEX_BETA
        // 云影和散射光在战争迷雾下合成，战场延伸到侧栏下方，不能在侧栏左侧截断。
        Renderer.SetLightingPass(true);
        if (UseSun) DrawSun();
        if (!_theater.Extension.Equals(".lun", StringComparison.OrdinalIgnoreCase))
            _weatherOverlay.DrawCloudLight(Renderer);
        Renderer.SetLightingPass(false);
        // 雾、风沙和雪粉位于单位上方、战争迷雾之下。
        DrawGroundWeather(surface: false);
        DrawEruption();
#endif

        // 迷雾压在世界之上、建造预览之下：没探索过的地方全黑，探索过但当前没视野的地方压暗
        if (_crashShotDirectory != null)
            Renderer.ScreenMultiply(.74f,.76f,.79f,Width,Height);
        else if (!_weatherLab) DrawFog();

        // 高空飞机统一在迷雾后提交一次，投影仍留在地面。
        // 敌方飞机依旧按可见性过滤。
#if NEX_BETA
        Renderer.SetLightingPass(false,foreground:true);
#endif
        DrawForeground();

        // Fixed materials can follow the world exposure without receiving
        // flashes, moving shadows or point lights. Keep actor occlusion intact.
#if NEX_BETA
        Renderer.SetLightingPass(true);
#endif
        DrawWeatherDarkness();
#if NEX_BETA
        if (Ember?.TintFixedRock == true) Renderer.SetLightingPass(false);
#endif
        ApplyAmbient();
#if NEX_BETA
        Renderer.SetLightingPass(true);
#endif
        DrawLights();
#if NEX_BETA
        Renderer.SetLightingPass(false);
        // Weather is in the world. Keep orders and hover information in front.
        _weatherOverlay.DrawVortex(Renderer, _world.ColumnWeather.ColumnType, Width, Height);
#endif

        // 路径折线与落点白框都压在迷雾与飞机之上，保证走在阴影里的格子也能看到
        if (!_observing
#if NEX_BETA
            && !(FlightUI && _avHidden)
#endif
        )
        {
#if NEX_BETA
            DrawOrderLines();
            if(_planning) DrawPlannedRoute();
#else
            DrawMovePaths();
#endif
            DrawAttackLines();
            DrawAircraftTethers();
#if NEX_BETA
            if(FieldArt)DrawFieldExits();
#endif
            DrawMoveFlash();
            DrawSuperWeaponTargeting();
#if NEX_BETA
            if (DeckOn && !(FlightUI && _avHidden)) DrawDeckWorld();
#endif
        }
        DrawWeatherFlash();

#if NEX_BETA
        // 雾霾的空气层：镜头与战场之间那层灰黄薄纱，压在迷雾、明暗与降水粒子之下
        DrawHaze();
#endif

#if NEX_BETA
        // 环境天气的降水粒子压在战场与迷雾之上、界面之下：镜头怎么动都铺满视口
        _weatherOverlay.Pointer(Input.MouseX < SidebarLeft ? Input.MouseX : -500, Input.MouseY);
        _weatherOverlay.Draw(Renderer, Width, Height, LocalWeather.Type);
        RefractMelt();
        // 镜头尚未还原。标签和本体同一投影，天气与指令线不会盖住耐久读数。
        if (!FlightUI || !_avHidden) DrawUnitBars();
        }
        finally { (_cameraX,_cameraY)=cameraOrigin; JoinLavaPaint(); }
        if (_observing)
        {
            if (_performance.Profiling) Renderer.MarkGpu(3);
            DrawObserver();
            return;
        }
#endif

        if (_crashShotDirectory != null) return;
#if NEX_BETA
        if (FlightUI && _avHidden && !_matchOver)
        {
            if (!_wasHidden) _hiddenSince=_elapsed;
            _wasHidden=true;
            if(_elapsed-_hiddenSince < _world.Experience.HideNoticeSeconds)
            {
                var gHidden=new OpsCanvas(Input,Width,Height,Renderer);
                gHidden.Box(gHidden.W/2-190,28,380,38,(5,14,21),.88f);
                gHidden.Text((_avPaused?"已暂停":"战斗继续")+"   ·   Esc / "+AvKeyName(AvRules.KeyHide)+" 恢复界面",
                    gHidden.W/2,35,16,(195,228,216),1,.5f,360);
            }
            return;
        }
        _wasHidden=false;
#endif
        if (BuildType is not null)
            DrawBuildGhost();

#if NEX_BETA
        if (_performance.Profiling) Renderer.MarkGpu(3);
#endif
        DrawSidebar();
        DrawHud();
#if NEX_BETA
        if(Input.IsKeyDown(Key.Alt) && (!FlightUI || !_avHidden && _world.SelectedUnits.Count==1 &&
            _world.SelectedUnits[0].Ship.Class!=ShipClass.None) && !HasSelectedMirage() && !IsPointerOverInterface()) DrawDepthHint();
        // 综合试验场的按钮面板压在最上层，不会被雨雪粒子盖住
        if (_weatherLab && !(FlightUI && _labHidden))
        {
            DrawWeatherLab();
            DrawOpticsFlag();
            DrawVolcanoWarning();
        }
        else if (!FlightUI && !_matchOver && _weatherSchedule.Warning is { } warning)
            DrawWeatherWarning(warning);
#endif
        DrawMinimap();
#if NEX_BETA
        if(AlliedEnhanced)DrawAlliedScope();
#endif
        DrawBuildPanel();
        DrawUnitPanel();
#if NEX_BETA
        if (FlightUI) DrawAvHud();
        else DrawSkillPanel();
        if(DeckOn && !FlightUI)DrawDeckOverlay();
        if(ShowFrontierBar)DrawFrontierBar();
        DrawSidebarTip();
        DrawCombatGuidance();
        if (_noticeTime>0 || _saving!=null)
        {
            string message=_saving!=null?"正在保存录像…":_notice;
            float available=Math.Max(120,SidebarLeft);
            float x=available/2f;
            float top=BattleNoticeY;
            float width=Math.Min(available,UiText.Measure(message,17).Width+32);
            Renderer.Fill(x-width*.5f,top,width,38,.022f,.054f,.066f,.94f);
            var overlay=new OpsCanvas(Input,Width,Height,Renderer,1);
            overlay.Text(message,x,top+7,17,(188,225,210),1,.5f,width-20);
        }
#endif
#if !NEX_BETA
        // 两个面板都贴屏幕右边界；建造面板后画，切换选择时由它盖住正在缩回的超级武器面板
        DrawSuperWeaponPanel();
        DrawProductionPanel();
#endif
        // 轮盘先画，框选的白框压在轮盘之上，拖框时才不会被环带盖住
        DrawCarrierDeckWheel();
        DrawWeaponPicker();
        DrawMirageWheel();
        DrawBoxSelection();

#if !NEX_BETA
        var hoverSelectable = IsCursorOverSelectable();
        var disguiseCursor = MirageDisguiseCursorActive();
        Window.CursorVisible = !CursorModeActive && !hoverSelectable && !disguiseCursor;
        DrawCursorMode(hoverSelectable && !disguiseCursor);
        DrawMirageDisguiseCursor(disguiseCursor);
#endif

        DrawMatchResult();
#if NEX_BETA
        DrawPerformance();
        if (_optionsOpen) DrawBattleOptions();
#endif
    }


    private BattleReport CurrentBattleReport() => new(_world,DifficultyLabel,FactionLabel
#if NEX_BETA
        ,_briefingTitle
#endif
    );

    /// <summary>
    /// 遭遇战结算：压暗整屏并居中显示「任务完成 / 任务失败」，
    /// 下面列出阵营、难度、用时、双方战损与剩余资金，最后提示按 Esc 回主菜单重开一局。
    /// </summary>
    private void DrawMatchResult()
    {
        if (!_matchOver)
            return;

#if NEX_BETA
        if(ReviewingResult) return;
#endif
        var report = CurrentBattleReport();
        var victory = report.Victory;

        Renderer.Fill(0f, 0f, Width, Height, 0f, 0f, 0f, 0.58f);

#if NEX_BETA
        // 结算底板用原版对话框面板（bkgdmd.shp），再压一层暗色让战报文字读得清
        var resultPanel = ShellArt.DialogBackdrop;
        if (resultPanel is not null)
        {
            ShellArt.DrawContain(Renderer, resultPanel, Width * 0.16f, Height * 0.18f,
                Width * 0.68f, Height * 0.64f, out _, out _, out _, out _);
            Renderer.Fill(Width * 0.16f, Height * 0.18f, Width * 0.68f, Height * 0.64f, 0f, 0f, 0f, 0.62f);
        }
#endif

        var title = report.Title;
        var titleColor = victory ? ((byte)238, (byte)222, (byte)142) : ((byte)236, (byte)118, (byte)96);
        const float titleSize = 64f;
        var (titleWidth, titleHeight) = UiText.Measure(title, titleSize);
        UiText.Draw(Renderer, title, (Width - titleWidth) / 2f, Height * 0.32f, titleSize, titleColor);

        // 战报只取一次，横幅上的统计行与落盘文件里的那几行必然是同一组数字
        var detail = report.Detail;
        const float detailSize = 22f;
        var (detailWidth, _) = UiText.Measure(detail, detailSize);
        UiText.Draw(Renderer, detail, (Width - detailWidth) / 2f, Height * 0.32f + titleHeight + 18f,
            detailSize, (214, 212, 198));

        // 战后统计：阵营、难度、用时、双方损失的单位与建筑、玩家手里剩下的资金
        var stats = report.Lines;
        const float statSize = 20f;
        var statTop = Height * 0.32f + titleHeight + 72f;
        for (var i = 0; i < stats.Count; i++)
        {
            var (lineWidth, _) = UiText.Measure(stats[i], statSize);
            UiText.Draw(Renderer, stats[i], (Width - lineWidth) / 2f, statTop + i * 30f,
                statSize, (206, 206, 192));
        }

        var hint = "按 Esc 返回主菜单";
#if NEX_BETA
        if (_world.Experience.ReviewKey is >0 and var review)
            hint = "按住 "+KeyBindings.Format(review)+" 回看战场   ·   方向键移动镜头   ·   "+hint;
#endif
        const float hintSize = 18f;
        var (hintWidth, _) = UiText.Measure(hint, hintSize);
        var hintTop = statTop + stats.Count * 30f + 26f;
        UiText.Draw(Renderer, hint, (Width - hintWidth) / 2f, hintTop, hintSize, (150, 156, 148));

        // 战报落盘位置：目录不可写时如实提示，别让人以为文件已经存好
        var reportHint = _battleReportPath is null
            ? "战报保存失败：exe 目录不可写"
            : $"战报已保存到 reports\\{Path.GetFileName(_battleReportPath)}";
        var (reportWidth, _) = UiText.Measure(reportHint, hintSize);
        UiText.Draw(Renderer, reportHint, (Width - reportWidth) / 2f, hintTop + 24f,
            hintSize, (150, 156, 148));
    }

    /// <summary>
    /// 分出胜负时把战报写进 exe 目录下的 reports：一局一份、文件名带时间戳，
    /// 关掉游戏后仍能回看这一局打了多久、双方损失多少。写不进去只影响提示文案，
    /// 不会把已经结束的对局一起弄崩。
    /// </summary>
    private void SaveBattleReport()
    {
        var report = CurrentBattleReport();
        try
        {
            var directory = Path.Combine(AppContext.BaseDirectory, "reports");
            Directory.CreateDirectory(directory);

            var now = DateTime.Now;
            var path = Path.Combine(directory, $"battle-report-{now:yyyyMMdd-HHmmss-fff}.txt");
            File.WriteAllText(path, report.ToText(now.ToString("yyyy-MM-dd HH:mm:ss")));
            _battleReportPath = path;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _battleReportPath = null;
        }
    }

    /// <summary>按住 Alt 且选中了幻影坦克、指针在战场上时，进入伪装目标选择状态。</summary>
    private bool MirageDisguiseCursorActive()
        => Input.IsKeyDown(Key.Alt) && !_mirageWheelOpen && HasSelectedMirage() && !IsPointerOverInterface();

    /// <summary>幻影坦克伪装目标指示：青色准星圆环，提示当前左键是在“复制目标”而不是普通操作。</summary>
    private void DrawMirageDisguiseCursor(bool active)
    {
        if (!active)
            return;

        const float radius = 11f;
        const int segments = 24;
        var centerX = Input.MouseX;
        var centerY = Input.MouseY;

        // 常态圆环
        Renderer.BeginLineBatch();
        for (var i = 0; i < segments; i++)
        {
            var a0 = MathF.PI * 2f * i / segments;
            var a1 = MathF.PI * 2f * (i + 1) / segments;
            Renderer.AddLine(
                centerX + MathF.Cos(a0) * radius, centerY + MathF.Sin(a0) * radius,
                centerX + MathF.Cos(a1) * radius, centerY + MathF.Sin(a1) * radius,
                1.6f, 0.34f, 0.95f, 0.74f, 1f);
        }

        // 四个方向的短准星刻线，和中心点
        Renderer.AddLine(centerX, centerY - radius - 6f, centerX, centerY - radius + 2f, 1.8f, 0.34f, 0.95f, 0.74f, 1f);
        Renderer.AddLine(centerX, centerY + radius - 2f, centerX, centerY + radius + 6f, 1.8f, 0.34f, 0.95f, 0.74f, 1f);
        Renderer.AddLine(centerX - radius - 6f, centerY, centerX - radius + 2f, centerY, 1.8f, 0.34f, 0.95f, 0.74f, 1f);
        Renderer.AddLine(centerX + radius - 2f, centerY, centerX + radius + 6f, centerY, 1.8f, 0.34f, 0.95f, 0.74f, 1f);
        Renderer.EndLineBatch();

        Renderer.Fill(centerX - 1.5f, centerY - 1.5f, 3f, 3f, 0.34f, 0.95f, 0.74f, 1f);
    }

    /// <summary>光标模式：在指针位置画出原版维修扳手或售卖图标，代替系统箭头。</summary>
    private void DrawCursorMode(bool hoverSelectable)
    {
        // 两个光标都取原版贴图的单帧，指针位置保持静止，不做循环播放；
        // 普通状态下停在可选目标上时，换成原版的选择光标
#if NEX_BETA
        if (Input.MouseX >= SidebarLeft) return;
#endif
        var cursor = _repairMode ? _sidebarWrenchCursor
            : _sellMode ? _sidebarSellCursor
            : hoverSelectable ? _sidebarSelectCursor
            : null;
        if (cursor is null)
            return;

        // 三类光标的热点都在正中心（原版分别为 Center,Middle）
        Renderer.Draw(cursor,
            Input.MouseX - cursor.Width / 2f, Input.MouseY - cursor.Height / 2f,
            cursor.Width, cursor.Height);
    }

    /// <summary>
    /// 指针是否停在可以点选的单位、步兵或建筑上。拾取逻辑与左键点选保持一致，
    /// 侧栏界面、视口之外、建造预览和维修 / 出售模式下不算，免得和别的光标冲突。
    /// </summary>
    private bool IsCursorOverSelectable()
    {
#if NEX_BETA
        if (_weatherLab && (OverLabToggle || OverTime)) return false;
#endif
        if (CursorModeActive || BuildType is not null)
            return false;

        if (Input.MouseX < 0f || Input.MouseX >= Width
            || Input.MouseY < 0f || Input.MouseY >= Height)
            return false;

        // 侧栏界面优先
        if (Input.MouseX >= SidebarLeft && Input.MouseY < SidebarUiBottom)
            return false;

        // 与点选共用可见轮廓和地基判定。
        if (PickUnitAtScreen(Input.MouseX, Input.MouseY) is not null)
            return true;

#if NEX_BETA
        return PickStructureAtScreen(Input.MouseX, Input.MouseY) is not null;
#else
        var tile = ScreenToTile(Input.MouseX, Input.MouseY);
        return PickWorldStructure(tile.X, tile.Y) is not null;
#endif
    }

    /// <summary>
    /// 选中单位面板：浮在地图左下角，海陆空各占一行。
    /// 每个单位占一个 cameo 图标格，图标下方显示血量条与血量数字，再下一行是军衔、击杀经验，飞机另外显示弹药。
    /// 拖动每行顶边的把手可以单独调整该行行高，图标格按 60:48 等比缩放。
    /// 带弹药的单位右侧留一条窄竖槽，后续强化 / 状态图标就画在这里。
    /// </summary>
    private void DrawUnitPanel()
    {
        // 载员槽的命中表每帧重建：面板收起或内容变化时不会留下上一帧的幽灵区域
        _unitPanelDockSlots.Clear();
#if NEX_BETA
        var detail = DetailHost;
        if (detail==null && (_detailHost==null || DetailSuppressed || !SkillCatalog.Eligible(_detailHost,PlayerOwner)))
            _detailSlide=default;
        _detailSlide.Update(detail!=null,_elapsed,UnitDetailStyle.Active.SlideMs,DeckMotion);
        // 收起期间仅保留绘制所需的旧单位和页码。命中和操作始终只看当前选择。
        if (_detailSlide.Retracting && _detailHost is {} previous)
        {
            CancelPassengerGesture();
            DrawUnitDetails(previous);
        }
        else SyncCargoPage(detail);
        if (FlightUI && detail == null) return;
        if (detail != null)
        {
            DrawUnitDetails(detail);
            return;
        }
#endif
        var units = SelectedLivingUnits();
        if (units is null)
            return;

        var rows = UnitPanelLayout.Group(units);
        GetUnitPanelRect(rows, out var panelLeft, out var panelTop, out var panelRight, out var panelBottom);

        var panelWidth = panelRight - panelLeft;
        var panelHeight = panelBottom - panelTop;

        // 底衬：50% 半透明黑色，能隐约看到下面的地形，又保证图标与文字清晰
        Renderer.Fill(panelLeft, panelTop, panelWidth, panelHeight, 0f, 0f, 0f, 0.5f);
        Renderer.Fill(panelLeft, panelTop, panelWidth, 1f, 0.36f, 0.42f, 0.30f, 0.7f);
        Renderer.Fill(panelLeft, panelBottom - 1f, panelWidth, 1f, 0.14f, 0.18f, 0.13f, 0.7f);

        // 从最下一行（陆军）往上排：空兵种不占位置，只选到海军时它仍然贴着左下角
        var rowTop = panelBottom - UnitPanelPadding;
        var shown = 0;

        for (var row = 0; row < UnitPanelLayout.RowCount; row++)
        {
            var group = rows[row];
            if (group.Count == 0)
                continue;

            shown += group.Count;
            var rowHeight = _unitPanelRowHeights[row];
            rowTop -= rowHeight;

            DrawUnitPanelRow(group, panelLeft + UnitPanelPadding, rowTop, rowHeight);
            DrawUnitPanelResizeHandle(panelLeft, panelRight, rowTop, row);

            rowTop -= UnitPanelRowGap;
        }

        // 有行被截断时，在面板上方标出总数量，避免只看到一部分而不知道还有多少
        if (shown < units.Count)
            DrawNumber(units.Count, panelRight - 14f, panelTop - 18f, 2f);
    }

    /// <summary>画一行单位图标：行高决定图标格大小，从左边界依次向右排。</summary>
    private void DrawUnitPanelRow(List<Unit> units, float left, float top, float rowHeight)
    {
        var cellWidth = UnitPanelCellWidthOf(rowHeight);
        var cellHeight = UnitPanelCellHeightOf(rowHeight);
        var entryX = left;

        foreach (var unit in units)
        {
            var bx = entryX;
            var by = top;

            // 图标格不再单独压底色：整块面板已经是 50% 黑，格子再叠一层会变成 75%，
            // 和面板其余区域深浅不一致；cameo 直接画在半透明底上
            if (_cameos.TryGetValue(BaseAircraftArtType(unit.Type), out var cameo))
                Renderer.Draw(cameo, bx, by, cellWidth, cellHeight);
            else
                DrawUnitIcon(unit, bx, by, cellWidth, cellHeight);

            // 边框即状态：展开的金黄、开火的红、行进的蓝、待机的青绿
            var (br, bg, bb) = unit.State switch
            {
                UnitState.Deploying or UnitState.Undeploying => (0.98f, 0.80f, 0.24f),
                UnitState.Attacking => (0.94f, 0.34f, 0.28f),
                UnitState.Moving => (0.36f, 0.62f, 0.96f),
                _ => unit.IsDeployed ? (0.98f, 0.80f, 0.24f) : (0.42f, 0.80f, 0.56f),
            };
            Renderer.Fill(bx, by, cellWidth, 2f, br, bg, bb, 1f);
            Renderer.Fill(bx, by + cellHeight - 2f, cellWidth, 2f, br, bg, bb, 1f);
            Renderer.Fill(bx, by, 2f, cellHeight, br, bg, bb, 1f);
            Renderer.Fill(bx + cellWidth - 2f, by, 2f, cellHeight, br, bg, bb, 1f);

#if NEX_BETA
            float portraitHeight=cameo is null ? cellHeight : RankInsignia.CameoPortraitHeight(cellHeight);
            var mark=RankInsignia.Portrait(unit,bx,by,cellWidth,portraitHeight,2);
            DrawRankBadge(unit,mark.X,mark.Y);
            if(DeckOn)DrawDeckRank(unit,mark.X,mark.Y);
#endif
            DrawUnitIconInfo(unit, bx, by + cellHeight + 2f, cellWidth);

            // 右侧窄槽：航母画成可点击的甲板机位（停着的飞机各占一条色块），
            // 其它带弹药的单位先留空，后续强化图标画进这里
            var docked = _world.DockedAircraft(unit);
            if (docked.Count > 0)
                DrawUnitDockSlots(unit, bx + cellWidth + UnitPanelSlotGap, by, rowHeight, docked);
            else if (unit.HasAmmoReadout)
                DrawUnitEnhancementSlot(bx + cellWidth + UnitPanelSlotGap, by, rowHeight, unit);

            entryX += UnitPanelEntryWidth(cellWidth, unit.HasAmmoReadout || docked.Count > 0) + UnitPanelGap;
        }
    }

    /// <summary>行顶边的拖拽把手：一条短横线加两端短竖线，悬停或拖动时变亮。</summary>
    private void DrawUnitPanelResizeHandle(float left, float right, float top, int row)
    {
        var hovered = _unitPanelResizeRow == row
            || (MathF.Abs(Input.MouseY - top) <= UnitPanelResizeHandleHalfHeight
                && Input.MouseX >= left && Input.MouseX <= right);
        var (r, g, b, a) = hovered
            ? (0.92f, 0.86f, 0.52f, 1f)
            : (0.34f, 0.40f, 0.33f, 0.9f);

        var center = (left + right) * 0.5f;
        var handleLeft = center - UnitPanelResizeHandleWidth * 0.5f;
        var handleRight = handleLeft + UnitPanelResizeHandleWidth;

        Renderer.Fill(handleLeft, top - 2f, UnitPanelResizeHandleWidth, 2f, r, g, b, a);
        Renderer.Fill(handleLeft, top - 4f, 2f, 6f, r, g, b, a);
        Renderer.Fill(handleRight - 2f, top - 4f, 2f, 6f, r, g, b, a);
    }

    /// <summary>行高换算成图标格高度：去掉图标与信息区之间的 2 像素缝和底部信息区。</summary>
    private static float UnitPanelCellHeightOf(float rowHeight)
        => MathF.Max(18f, rowHeight - 2f - UnitPanelInfoHeight);

    /// <summary>图标格保持 cameo 的 60:48 比例，行高变化时宽高一起缩放。</summary>
    private static float UnitPanelCellWidthOf(float rowHeight)
        => UnitPanelCellHeightOf(rowHeight) * (UnitPanelCellWidth / UnitPanelCellHeight);

    /// <summary>一个单位条目占的宽度：图标格 +（有弹药或载员槽时的那条窄竖槽与间隙）。</summary>
    private static float UnitPanelEntryWidth(float cellWidth, bool hasSlot)
    {
        return cellWidth + (hasSlot ? UnitPanelSlotGap + UnitPanelSlotWidth : 0f);
    }

    /// <summary>选中条目右侧的弹仓竖槽。</summary>
    private void DrawUnitEnhancementSlot(float left, float top, float height, Unit unit)
    {
        Renderer.Fill(left, top, UnitPanelSlotWidth, height, 0.03f, 0.04f, 0.03f, 0.9f);
        Renderer.Fill(left, top, UnitPanelSlotWidth, 1f, 0.24f, 0.28f, 0.22f, 0.95f);
        Renderer.Fill(left, top + height - 1f, UnitPanelSlotWidth, 1f, 0.10f, 0.12f, 0.10f, 0.95f);
        Renderer.Fill(left, top, 1f, height, 0.24f, 0.28f, 0.22f, 0.95f);
        Renderer.Fill(left + UnitPanelSlotWidth - 1f, top, 1f, height, 0.10f, 0.12f, 0.10f, 0.95f);

#if NEX_BETA
        int mid = (int)MathF.Round(left + UnitPanelSlotWidth / 2);
        int y = (int)MathF.Round(top + 3);
        var style = UnitBarStyle.Active.Payload;
        var ground = AmmoGauge.For(unit, AircraftWeaponKind.Ground, style);
        var air = AmmoGauge.For(unit, AircraftWeaponKind.Air, style);
        DrawAmmoStack(ground, mid, y, 10, 1);
        DrawAmmoStack(air, mid, y + (ground.Visible ? 22 : 0), 10, 1);
#else
        // 槽内前两行：对地（黄）、对空（白）；打空的一类压暗，一眼看出还剩哪种弹
        var rowY = top + 3f;
        DrawAmmoReadout(left + 2f, rowY, unit.GroundAmmo, 0.96f, 0.82f, 0.28f, air: false);
        DrawAmmoReadout(left + 2f, rowY + 10f, unit.AirAmmo, 0.92f, 0.93f, 0.90f, air: true);
#endif
    }

#if !NEX_BETA
    /// <summary>竖槽里的一行弹药：彩色弹形图标 + 两位以内的余量数字。</summary>
    private void DrawAmmoReadout(float x, float y, int ammo, float r, float g, float b, bool air)
    {
        var dim = ammo <= 0 ? 0.35f : 1f;
        DrawAmmoGlyph(x, y, air, r * dim + 0.05f, g * dim + 0.05f, b * dim + 0.05f);

        // 图标 5 像素宽，留 1 像素缝后画数字（像素 1 → 每位 3 像素宽）
        DrawNumber(Math.Max(0, ammo), x + 6f, y - 0.5f, 1f, r * dim, g * dim, b * dim);
    }

    /// <summary>5×5 的弹药图标：对地画成小炸弹，对空画成带尾翼的细导弹。</summary>
    private void DrawAmmoGlyph(float x, float y, bool air, float r, float g, float b)
    {
        if (air)
        {
            // 导弹：竖直弹体 + 尖头 + 两侧尾翼
            Renderer.Fill(x + 1.5f, y + 1f, 2f, 3.5f, r, g, b, 1f);
            Renderer.Fill(x + 1.5f, y + 0.5f, 2f, 0.5f, r, g, b, 1f);
            Renderer.Fill(x, y + 3f, 1.5f, 1.5f, r, g, b, 1f);
            Renderer.Fill(x + 3.5f, y + 3f, 1.5f, 1.5f, r, g, b, 1f);
            return;
        }

        // 炸弹：圆胖弹体 + 引信 + 尾部两片翼
        Renderer.Fill(x + 1f, y + 1.5f, 3f, 3f, r, g, b, 1f);
        Renderer.Fill(x + 2f, y + 0.5f, 1f, 1f, r, g, b, 1f);
        Renderer.Fill(x, y + 4f, 2f, 1f, r, g, b, 1f);
        Renderer.Fill(x + 3f, y + 4f, 2f, 1f, r, g, b, 1f);
    }
#endif

    /// <summary>
    /// 载员槽：把单位里装载的成员画成可点击的长条按钮（航母甲板机位是第一处使用者）。
    /// 空机位画暗色占位，成员按兵种上色：入侵者白、黑鹰红、其它金色。
    /// 点击判定见 <see cref="TryClickUnitPanelDockSlot"/>；以后运输船、运兵车这类
    /// “能装载成员的单位”接进来时，只要提供自己的成员列表即可复用整套绘制与点击逻辑。
    /// </summary>
    private void DrawUnitDockSlots(Unit unit, float left, float top, float height, List<Unit> members)
    {
        // 绘制与命中都按固定机位数排版，空位不会被后面的飞机顶掉位置
        var slotCount = Math.Max(GameWorld.CarrierPadCount, members.Count);
        var buttonHeight = MathF.Max(6f, (height - 2f - (slotCount - 1) * 2f) / slotCount);

        Renderer.Fill(left, top, UnitPanelSlotWidth, height, 0.03f, 0.04f, 0.03f, 0.92f);

        for (var i = 0; i < slotCount; i++)
        {
            var buttonTop = top + 1f + i * (buttonHeight + 2f);

            var (r, g, b) = i < members.Count
                ? DockSlotColorOf(members[i])
                : (0.10f, 0.12f, 0.10f);

            Renderer.Fill(left + 2f, buttonTop, UnitPanelSlotWidth - 4f, buttonHeight, r, g, b,
                i < members.Count ? 1f : 0.9f);
        }

        _unitPanelDockSlots.Add(new UnitPanelDockSlot(left, top, UnitPanelSlotWidth, height,
            buttonHeight, members));
    }

    /// <summary>载员槽里成员的色条颜色：入侵者为白，黑鹰为红，其它兵种用金色。</summary>
    private static (float R, float G, float B) DockSlotColorOf(Unit member)
        => BaseAircraftArtType(member.Type) switch
        {
            ProductCatalog.IntruderType => (0.94f, 0.94f, 0.90f),
            ProductCatalog.BlackEagleType => (0.86f, 0.24f, 0.20f),
            _ => (0.94f, 0.78f, 0.28f),
        };

    /// <summary>
    /// 飞机装填读条：对地金色、对空青色，各自按自己的装填计时从左侧长出来。
    /// 两类弹仓分开计时、可以同时补，所以可能会同时看到两条。
    /// </summary>
    private void DrawUnitRearmBars(Unit unit, float left, float infoTop, float width)
    {
        if (!unit.IsAircraft)
            return;

        // 刚停稳 1 秒内还没开始补弹，不画读条
        if (_world.IsRearmSettling(unit))
            return;

        // 血量数字和军衔文字都挤在左侧，只在右半边放两条读条，长度约为图标格的一半
        const float barThickness = 4f;
        const float topInset = 6f;

        var barLeft = left + width * 0.52f;
        var barWidth = width - (barLeft - left) - 2f;
        if (barWidth <= 4f)
            return;

        var ground = _world.RearmProgressOf(unit, AircraftWeaponKind.Ground);
        if (ground < 1f)
            DrawRearmBar(barLeft, infoTop + topInset, barWidth, ground, barThickness, 0.98f, 0.78f, 0.22f);

        var air = _world.RearmProgressOf(unit, AircraftWeaponKind.Air);
        if (air < 1f)
            DrawRearmBar(barLeft, infoTop + topInset + barThickness + 1f, barWidth, air,
                barThickness, 0.45f, 0.85f, 0.98f);
    }

    /// <summary>画一条装填读条：底槽压暗，进度从左侧长出来。</summary>
    private void DrawRearmBar(float left, float top, float width, float progress,
        float thickness, float r, float g, float b)
    {
        Renderer.Fill(left, top, width, thickness, 0.04f, 0.05f, 0.04f, 0.9f);
        Renderer.Fill(left, top, width * Math.Clamp(progress, 0f, 1f), thickness, r, g, b, 1f);
    }

    /// <summary>
    /// 选兵面板载员槽的左键判定：点中色条就等于选中那架飞机（Shift 反选），
    /// 相当于不开甲板轮盘也能把甲板上的飞机拎出来指挥。
    /// </summary>
    private bool TryClickUnitPanelDockSlot()
    {
        foreach (var slot in _unitPanelDockSlots)
        {
            if (Input.MouseX < slot.Left || Input.MouseX > slot.Left + slot.Width
                || Input.MouseY < slot.Top || Input.MouseY > slot.Top + slot.Height)
                continue;

            var index = (int)((Input.MouseY - slot.Top - 1f) / (slot.ButtonHeight + 2f));
            if (index < 0 || index >= slot.Members.Count)
                return false;

            var member = slot.Members[index];
            if (member.IsDead || member.IsLoaded)
                return false;

#if NEX_BETA
            if (ModifySelection(new[] { member }, false)) return true;
#else
            if (AdditiveSelectionDown)
                _world.ToggleSelection(member);
            else
#endif
                _world.Select(member);

#if NEX_BETA
            PlayUnit(_world.SelectionVoice(member), member, 0.85f);
#endif

            return true;
        }

        return false;
    }

    /// <summary>当前选中的活单位（按选择顺序）；没有选中单位或选中的是建筑时返回 null。</summary>
    private List<Unit>? SelectedLivingUnits()
    {
        if (_world.SelectedStructure is not null)
            return null;

        var selected = _world.SelectedUnits;
        if (selected.Count == 0)
            return null;

        // 阵亡但还在尸体动画里的单位不再占格子
        var units = new List<Unit>(selected.Count);
        foreach (var unit in selected)
            if (!unit.IsDead)
                units.Add(unit);

        return units.Count > 0 ? units : null;
    }

    /// <summary>
    /// 左下角选兵面板的屏幕矩形（贴着屏幕左下角）。
    /// 面板宽度取最宽的一行；高度按实际有内容的兵种行数累加，空行不占位置。
    /// </summary>
    private void GetUnitPanelRect(List<Unit>[] rows,
        out float left, out float top, out float right, out float bottom)
    {
        var usedRows = 0;
        var width = UnitPanelPadding * 2f;
        var height = UnitPanelPadding * 2f;

        for (var row = 0; row < rows.Length; row++)
        {
            var group = rows[row];
            if (group.Count == 0)
                continue;

            usedRows++;

            var rowHeight = _unitPanelRowHeights[row];
            height += rowHeight;

            // 条目宽度不统一：行高决定图标格宽度，带弹药或载员槽的单位再多一条窄竖槽
            var cellWidth = UnitPanelCellWidthOf(rowHeight);
            var rowWidth = UnitPanelPadding * 2f;
            for (var i = 0; i < group.Count; i++)
                rowWidth += UnitPanelEntryWidth(cellWidth,
                        group[i].HasAmmoReadout || _world.DockedAircraft(group[i]).Count > 0)
                    + (i > 0 ? UnitPanelGap : 0f);

            if (rowWidth > width)
                width = rowWidth;
        }

        height += MathF.Max(0, usedRows - 1) * UnitPanelRowGap;

        left = UnitPanelMargin;
        bottom = Height - UnitPanelMargin;
        top = bottom - height;
        right = left + width;
    }

    /// <summary>按当前选择算面板矩形，供点击拦截用；没有面板时返回 false。</summary>
    private bool TryGetUnitPanelRect(out float left, out float top, out float right, out float bottom)
    {
#if NEX_BETA
        if (FlightUI && DetailHost == null) { left=top=right=bottom=0; return false; }
        if (DetailHost is {} host)
        {
            var d = DetailLayout(host);
            left = d.X * d.Scale;
            top = d.Y * d.Scale;
            right = (d.X + d.W) * d.Scale;
            bottom = (d.Y + d.H) * d.Scale;
            return true;
        }
#endif
        left = top = right = bottom = 0f;

        var units = SelectedLivingUnits();
        if (units is null)
            return false;

        GetUnitPanelRect(UnitPanelLayout.Group(units), out left, out top, out right, out bottom);
        return true;
    }

    /// <summary>检查左键是否按在某一行顶边的把手上；按中就进入拖拽调整行高。</summary>
    private bool TryStartUnitPanelResize()
    {
        // 侧边栏上的点击优先交给侧栏，即使面板特别宽也不抢它的操作
        if (Input.MouseX >= SidebarLeft)
            return false;

        if (!TryGetUnitPanelRect(out var left, out _, out var right, out var bottom))
            return false;

        if (Input.MouseX < left || Input.MouseX > right)
            return false;

        var units = SelectedLivingUnits();
        if (units is null)
            return false;

        var rows = UnitPanelLayout.Group(units);
        var rowTop = bottom - UnitPanelPadding;

        for (var row = 0; row < UnitPanelLayout.RowCount; row++)
        {
            if (rows[row].Count == 0)
                continue;

            rowTop -= _unitPanelRowHeights[row];

            if (MathF.Abs(Input.MouseY - rowTop) <= UnitPanelResizeHandleHalfHeight)
            {
                _unitPanelResizeRow = row;
                _unitPanelResizeStartY = Input.MouseY;
                _unitPanelResizeStartHeight = _unitPanelRowHeights[row];
                return true;
            }

            rowTop -= UnitPanelRowGap;
        }

        return false;
    }

    /// <summary>
    /// 选兵面板上的左键：落在某个图标上时接管这次点击。
    /// 在双击窗口内再次点到同一个图标，就把当前选择收窄成那一个单位。
    /// </summary>
    private bool TryHandleUnitPanelClick()
    {
#if NEX_BETA
        if (FlightUI && DetailHost == null) return false;
#endif
        if (!TryPickUnitPanelIcon(Input.MouseX, Input.MouseY, out var unit))
        {
            _lastPanelClickUnit = null;
            return false;
        }

#if NEX_BETA
        if (unit != null && (_shiftAtPress || Input.IsKeyDown(Key.Shift)) &&
            ModifySelection(new[] { unit }, false)) return true;
#endif
        if (unit == _lastPanelClickUnit
            && _elapsed - _lastPanelClickSeconds <= DoubleClickSeconds)
        {
            _world.Select(unit);
            _lastPanelClickUnit = null;
            _lastPanelClickSeconds = -999f;

#if NEX_BETA
            PlayUnit(_world.SelectionVoice(unit!), unit!, 0.85f);
#endif
            return true;
        }

        _lastPanelClickUnit = unit;
        _lastPanelClickSeconds = _elapsed;
        return true;
    }

    /// <summary>把屏幕坐标映射到选兵面板里的单位图标；没落在任何条目上返回 false。</summary>
    private bool TryPickUnitPanelIcon(float x, float y, out Unit? unit)
    {
        unit = null;

        // 侧边栏优先，即使面板特别宽也不抢它的点击
        if (x >= SidebarLeft)
            return false;

        if (!TryGetUnitPanelRect(out var left, out var top, out var right, out var bottom))
            return false;

        if (x < left || x > right || y < top || y > bottom)
            return false;

        var units = SelectedLivingUnits();
        if (units is null)
            return false;

        var rows = UnitPanelLayout.Group(units);
        var rowTop = bottom - UnitPanelPadding;

        for (var row = 0; row < UnitPanelLayout.RowCount; row++)
        {
            var group = rows[row];
            if (group.Count == 0)
                continue;

            var rowHeight = _unitPanelRowHeights[row];
            rowTop -= rowHeight;

            var cellWidth = UnitPanelCellWidthOf(rowHeight);
            var entryX = left + UnitPanelPadding;

            foreach (var candidate in group)
            {
                var entryWidth = UnitPanelEntryWidth(cellWidth, candidate.HasAmmoReadout || _world.DockedAircraft(candidate).Count > 0);
                if (x >= entryX && x <= entryX + entryWidth
                    && y >= rowTop && y <= rowTop + rowHeight)
                {
                    unit = candidate;
                    return true;
                }

                entryX += entryWidth + UnitPanelGap;
            }

            rowTop -= UnitPanelRowGap;
        }

        return false;
    }

    /// <summary>
    /// 拖动把手时按光标纵向位移改行高。面板底边固定，所以行变高时整块面板向上长，
    /// 并且不会顶出屏幕上沿。
    /// </summary>
    private void UpdateUnitPanelResize()
    {
        if (_unitPanelResizeRow < 0)
            return;

        if (!Input.LeftDown)
        {
            _unitPanelResizeRow = -1;
            return;
        }

        var units = SelectedLivingUnits();
        if (units is null)
        {
            _unitPanelResizeRow = -1;
            return;
        }

        var height = Math.Clamp(
            _unitPanelResizeStartHeight + (_unitPanelResizeStartY - Input.MouseY),
            UnitPanelMinRowHeight, UnitPanelMaxRowHeight);

        // 先扣掉其它行、行距与内边距，剩下的空间才是当前行的上限
        var rows = UnitPanelLayout.Group(units);
        var usedRows = 0;
        var reserved = UnitPanelPadding * 2f;
        for (var row = 0; row < UnitPanelLayout.RowCount; row++)
        {
            if (rows[row].Count == 0)
                continue;

            usedRows++;
            if (row != _unitPanelResizeRow)
                reserved += _unitPanelRowHeights[row];
        }

        reserved += MathF.Max(0, usedRows - 1) * UnitPanelRowGap;
        var limit = Height - UnitPanelMargin - 8f - reserved;
        if (limit > UnitPanelMinRowHeight)
            height = MathF.Min(height, limit);

        _unitPanelRowHeights[_unitPanelResizeRow] = height;
    }

    /// <summary>
    /// 图标下方的信息区：血量条 + 血量数字；第二行是军衔方块、击杀进度（击杀数/下一级门槛），
    /// 有弹药的飞机在右侧再显示当前弹药，弹药见底转红、低于三分之一转黄。
    /// </summary>
    private void DrawUnitIconInfo(Unit unit, float left, float top, float width)
    {
#if NEX_BETA
        float ratio = UnitBarStyle.Ratio(unit);
        var color = UnitBarStyle.Active.Color(ratio);
        var (hr, hg, hb) = (color.R / 255f, color.G / 255f, color.B / 255f);
#else
        var ratio = unit.MaxHp <= 0f ? 0f : MathF.Max(0f, unit.Hp / unit.MaxHp);
        var (hr, hg, hb) = ratio > 0.5f ? (0.36f, 0.92f, 0.44f)
            : ratio > 0.25f ? (0.96f, 0.78f, 0.22f)
            : (0.94f, 0.32f, 0.26f);
#endif

        Renderer.Fill(left, top, width, 3f, 0.06f, 0.08f, 0.06f, 0.95f);
        Renderer.Fill(left, top, width * ratio, 3f, hr, hg, hb, 1f);

        // 血量数字向上取整，残血时不会显示成 0
        DrawNumber((int)MathF.Ceiling(unit.Hp), left, top + 5f, 1.5f, hr, hg, hb);

        if (unit.CanPromote)
        {
            var pipX = left;
            var pipY = top + 14f;
#if !NEX_BETA
            for (var rank = 0; rank < unit.Rank && rank < Unit.MaxRank; rank++)
            {
                Renderer.Fill(pipX, pipY, 5f, 5f, 0.95f, 0.80f, 0.30f, 1f);
                Renderer.Fill(pipX + 1f, pipY + 1f, 3f, 3f, 0.55f, 0.42f, 0.10f, 1f);
                pipX += 7f;
            }

            if (pipX > left)
                pipX += 2f;

#endif
            var kills = unit.Kills;
#if NEX_BETA
            if (unit.UsesExperience)
            {
                DrawNumber(kills, pipX, pipY, 1f);
                var start = pipX + NumberWidth(kills,1f) + 4;
                float length = Math.Max(0,left+width-start-2);
                if (length>4)
                {
                    Renderer.Fill(start,pipY+2,length,3,.12f,.16f,.18f,1);
                    if (unit.RankProgress>0)
                        Renderer.Fill(start,pipY+2,length*unit.RankProgress,3,.95f,.80f,.30f,1);
                }
            }
            else
#endif
            {
#if NEX_BETA
            var next=unit.NextRankCount;
            if(next>0)kills=unit.RankCounter;
#else
            var next = NextRankKills(unit.Rank);
#endif
            if (next > 0)
            {
                DrawNumber(kills, pipX, pipY, 1f);
                var slashX = pipX + NumberWidth(kills, 1f) + 1f;
                DrawSlash(slashX, pipY, 1f);
                DrawNumber(next, slashX + 6f, pipY, 1f, 0.95f, 0.80f, 0.30f);
            }
            else
                DrawNumber(kills, pipX, pipY, 1f, 0.95f, 0.80f, 0.30f);
            }
        }
        else
        {
            // 不能升级的功能性单位不显示军衔经验，改画它们自己的功能条
            DrawUnitFunctionGauge(unit, left, top + 14f, width);
        }

        // 两类弹仓的余量在右侧竖槽显示。

        // 装填读条画在信息行右侧的空白处，比竖槽里的小条更醒目
        DrawUnitRearmBars(unit, left, top, width);
    }

    /// <summary>
    /// 不能升级的单位的功能条：目前矿车显示这一车矿石值多少钱（金色条表示满载比例，
    /// 数字是卸货后能拿到的信用点），其它功能性单位（基地车等）暂时留空。
    /// </summary>
    private void DrawUnitFunctionGauge(Unit unit, float left, float y, float width)
    {
        if (unit.Type != ProductCatalog.HarvesterType)
            return;

        var cargo = Math.Max(0, _world.HarvesterCargoOf(unit));
        var ratio = Math.Clamp(cargo / (float)GameWorld.HarvesterCapacity(unit), 0f, 1f);

        // 条是满载进度，数字直接换算成钱：按实际矿种与当前结算倍率估价
#if NEX_BETA
        var credits = _world.CargoValue(unit);
#else
        var credits = cargo * GameWorld.CreditsPerOre;
#endif
        var textWidth = NumberWidth(credits, 1f);
        var barWidth = MathF.Max(4f, width - textWidth - 2f);

        Renderer.Fill(left, y, barWidth, 3f, 0.05f, 0.07f, 0.05f, 0.95f);
        Renderer.Fill(left, y, barWidth * ratio, 3f, 0.98f, 0.78f, 0.22f, 1f);

        DrawNumber(credits, left + barWidth + 2f, y - 1f, 1f, 0.98f, 0.78f, 0.22f);
    }

#if !NEX_BETA
    /// <summary>升到下一级所需的累计击杀数；已满级返回 0。</summary>
    private static int NextRankKills(int rank)
    {
        if (rank >= Unit.MaxRank)
            return 0;

        return rank switch
        {
            0 => Unit.VeteranKillCount,
            1 => Unit.EliteKillCount,
            2 => Unit.AceKillCount,
            _ => Unit.HeroKillCount,
        };
    }
#endif

    /// <summary>DrawNumber 画出来的数字宽度（像素），用于右对齐与排版。</summary>
    private static float NumberWidth(int number, float pixel)
    {
        var digits = MathF.Max(1, Math.Abs(number).ToString().Length);
        return digits * 5f * pixel - 2f * pixel;
    }

    /// <summary>5×5 像素字模里的斜杠，用来分隔击杀数与升级门槛。</summary>
    private void DrawSlash(float x, float y, float pixel)
    {
        for (var row = 0; row < 5; row++)
            Renderer.Fill(x + (4 - row) * pixel, y + row * pixel, pixel, pixel, 0.62f, 0.62f, 0.56f, 1f);
    }

    /// <summary>把单位的当前帧缩略绘制到面板格子里，保持原始比例并居中。</summary>
    private void DrawUnitIcon(Unit unit, float left, float top, float width, float height)
    {
        Texture? texture;
        if (_voxelSprites.TryGetValue(ArtKeyOf(unit), out var sprites))
        {
            texture = sprites[unit.Facing].Texture;
        }
        else if (TryGetSequenceArt(unit.Type, out var sequence))
        {
            // 缩略图同样按图集取一格：当前动作、当前朝向，比例不会被整张图集撑歪
            var (action, frame) = SelectSequenceFrame(unit, sequence);
            var direction = SequenceDirection(unit.Facing, sequence.Directions);

            var iconPadding = 3f * SidebarScale;
            var iconScale = MathF.Min((width - iconPadding) / action.CellWidth,
                (height - iconPadding) / action.CellHeight);
            var iconWidth = action.CellWidth * iconScale;
            var iconHeight = action.CellHeight * iconScale;
            Renderer.DrawRegion(action.Atlas,
                direction * action.CellWidth, frame * action.CellHeight, action.CellWidth, action.CellHeight,
                left + (width - iconWidth) / 2f, top + (height - iconHeight) / 2f, iconWidth, iconHeight);
            return;
        }
        else
        {
            var art = GetArt(unit);
            texture = art.GetFrame(SelectFrame(unit, art));
        }

        if (texture is null)
            return;

        var padding = 3f * SidebarScale;
        var scale = MathF.Min((width - padding) / texture.Width, (height - padding) / texture.Height);
        var iconW = texture.Width * scale;
        var iconH = texture.Height * scale;
        Renderer.Draw(texture, left + (width - iconW) / 2f, top + (height - iconH) / 2f, iconW, iconH);
    }

    private (byte R,byte G,byte B) RadarCellColor(int x,int y)
    {
#if NEX_BETA
        if (_volcanic!=null) return VolcanicTerrain.RadarColor(_volcanic.At(x,y));
#endif
        // 综合试验场三块地形在小地图上也各用自己剧场的底色
        var zoneTheater = _zoneTheaters.Length > 0
            ? _zoneTheaters[TerrainZoneAt(x, y)]
            : _theater;

        return _world.TerrainAt(x, y) switch
        {
#if NEX_BETA
            _ when _world.IsBeach(x,y) => _waterDepth[x,y].Pond
                ? ((byte)48,(byte)86,(byte)87) : ((byte)160,(byte)151,(byte)109),
            TerrainType.Water when _waterDepth[x,y].Bed==Seabed.Coral => ((byte)97,(byte)157,(byte)147),
            TerrainType.Water when _waterDepth[x,y].Bed==Seabed.Grass => ((byte)43,(byte)100,(byte)83),
            TerrainType.Water when _waterDepth[x,y].Bed==Seabed.Trench => ((byte)14,(byte)28,(byte)53),
            TerrainType.Water when _waterDepth[x,y].Bed==Seabed.Sinkhole => ((byte)7,(byte)16,(byte)34),
            TerrainType.Water when _waterDepth[x,y].Bed==Seabed.SeaCave => ((byte)12,(byte)26,(byte)49),
            TerrainType.Water => _waterDepth[x,y].Kind switch
            {
                WaterKind.Shallow => ((byte)78,(byte)130,(byte)128),
                WaterKind.Coastal => ((byte)53,(byte)99,(byte)116),
                WaterKind.Ocean => ((byte)23,(byte)42,(byte)67),
                _ => ((byte)37,(byte)65,(byte)89)
            },
#else
            TerrainType.Water => zoneTheater.MinimapWater,
#endif
            TerrainType.Rock => zoneTheater.MinimapRock,
            _ => zoneTheater.MinimapClear,
        };
    }

    /// <summary>
    /// 载入时按地图尺寸烘焙雷达底图：草地、水域、岩地各一种颜色。
    /// 地形不会变，小地图每帧只需要在底图上叠动态内容（矿石、单位、视野框）。
    /// </summary>
    private void BuildMinimapTerrain()
    {
#if NEX_BETA
        if (_map!=null)
        {
            _minimapTerrain=BuildFrontRadar();
            return;
        }
#endif
        _radar=new RadarProjection(_mapSize,_mapSize,0,false);
        var pixels = new byte[_mapSize * _mapSize * 4];
        for (var y = 0; y < _mapSize; y++)
        {
            for (var x = 0; x < _mapSize; x++)
            {
                var (r,g,b)=RadarCellColor(x,y);

                // 原版地图是菱形，四角的格子不存在，底图上压暗成地图外
                if (_mapCells is not null && !_mapCells[y * _mapSize + x])
                    (r, g, b) = (18, 22, 20);

                var index = (y * _mapSize + x) * 4;
                pixels[index] = (byte)r;
                pixels[index + 1] = (byte)g;
                pixels[index + 2] = (byte)b;
                pixels[index + 3] = 255;
            }
        }

        _minimapTerrain = Texture.FromPixels(_mapSize, _mapSize, pixels);
    }

    /// <summary>
    /// 雷达屏里的小地图：地形底图 + 矿石黄斑 + 阵营色建筑方块与单位点，再套一圈视野框。
    /// 雷达开机完成后按地图投影比例居中显示。
    /// </summary>
    private void DrawMinimap()
    {
        // 断电时先把开机动画倒放一遍；退到头后侧边栏那张雷达图就停在第一帧（收屏状态），
        // 不再覆盖雪花，右上角的雷达图标始终保持第一帧的样子；供电正常但开机动画没播完时先让动画自己演
#if NEX_BETA
        if(UseAlliedSignal&&!_scopeReady)return;
#endif
        if (!_radarPower.IsMapReady(_sidebarRadarFrames.Length))
            return;

        float scale=SidebarScale;
        float left=MinimapLeft+_radar.Left*scale,top=MinimapTop+_radar.Top*scale;
        if (_radar.Projected)
            Renderer.Fill(MinimapLeft,MinimapTop,MinimapWidth,MinimapHeight,.035f,.073f,.077f,1f);
        Renderer.Draw(_minimapTerrain,left,top,_radar.Width*scale,_radar.Height*scale);
#if NEX_BETA
        if (FlightUI) Renderer.Fill(left,top,_radar.Width*scale,_radar.Height*scale,.03f,.12f,.21f,.40f);
#endif

#if NEX_BETA
        bool cacheContacts=UseAlliedSignal,collecting=false;
#endif
        void Marker(float x,float y,float w,float h,float r,float g,float b,float alpha)
        {
#if NEX_BETA
            if(collecting)_signalContacts.Add(new(x,y,w,h,r,g,b,alpha));
#endif
            var (cx,cy)=_radar.Point(x,y);
            float x0=MathF.Max(0,cx-w*.5f),y0=MathF.Max(0,cy-h*.5f);
            float x1=MathF.Min(_radar.Width,cx+w*.5f),y1=MathF.Min(_radar.Height,cy+h*.5f);
            if (x1>x0 && y1>y0)
                Renderer.Fill(left+x0*scale,top+y0*scale,(x1-x0)*scale,(y1-y0)*scale,r,g,b,alpha);
        }

        foreach (var (ox,oy,_) in _world.OreCells())
            Marker(ox+.5f,oy+.5f,Math.Max(1,_radar.ScaleX),Math.Max(1,_radar.ScaleY),.90f,.76f,.22f,1f);

        // 地形与矿石画完先盖迷雾，未探索的格子把底图一并遮住
        if (!_weatherLab) DrawMinimapFog(left, top);
#if NEX_BETA
        bool sample=!cacheContacts||ShouldSampleContacts();
        if(cacheContacts&&sample)_signalContacts.Clear();
        collecting=cacheContacts&&sample;
        if(sample)
#endif
        {
            foreach (var structure in _world.Structures)
            {
                if (structure.IsDead || IsHiddenFromPlayer(structure))
                    continue;

                var (r, g, b) = structure.Owner == PlayerOwner
                    ? (0.30f, 0.52f, 0.95f)
                    : (0.94f, 0.24f, 0.22f);
                float span=structure.Width+structure.Height;
                Marker(structure.X+structure.Width*.5f,structure.Y+structure.Height*.5f,
                    Math.Max(2,(_radar.Projected ? span : structure.Width)*_radar.ScaleX),
                    Math.Max(2,(_radar.Projected ? span : structure.Height)*_radar.ScaleY),r,g,b,.95f);
            }

            foreach (var unit in _world.Units)
            {
                if (unit.IsDead || IsHiddenFromPlayer(unit)
#if NEX_BETA
                    || !_world.OnRadar(unit,PlayerOwner)
#endif
                    )
                    continue;

                var (r, g, b) = unit.Owner == PlayerOwner
                    ? (0.52f, 0.82f, 1f)
                    : (1f, 0.50f, 0.44f);
                Marker(unit.X,unit.Y,3,3,r,g,b,1f);
            }
        }
#if NEX_BETA
        else
        {
            foreach(var p in _signalContacts)Marker(p.X,p.Y,p.W,p.H,p.R,p.G,p.B,p.Alpha);
        }
#endif

        float x0,y0,x1,y1;
#if NEX_BETA
        if (_radar.Projected)
            (x0,y0,x1,y1)=RadarWindow();
        else
#endif
        {
            // 视野框：把屏幕四角还原成格坐标，取包围矩形后只描四条边
            var (c0x, c0y) = ScreenToTile(0f, 0f);
            var (c1x, c1y) = ScreenToTile(Width, 0f);
            var (c2x, c2y) = ScreenToTile(0f, Height);
            var (c3x, c3y) = ScreenToTile(Width, Height);

            var minX = MathF.Min(MathF.Min(c0x, c1x), MathF.Min(c2x, c3x));
            var maxX = MathF.Max(MathF.Max(c0x, c1x), MathF.Max(c2x, c3x));
            var minY = MathF.Min(MathF.Min(c0y, c1y), MathF.Min(c2y, c3y));
            var maxY = MathF.Max(MathF.Max(c0y, c1y), MathF.Max(c2y, c3y));
            (x0,y0)=_radar.Point(minX,minY);
            (x1,y1)=_radar.Point(maxX,maxY);
        }

        float vx=left+Math.Max(0,x0)*scale,vy=top+Math.Max(0,y0)*scale;
        float vr=left+Math.Min(_radar.Width,x1)*scale,vb=top+Math.Min(_radar.Height,y1)*scale;

        if (vr <= vx || vb <= vy)
            return;

#if NEX_BETA
        if (_earth!=null) DrawLongitudeScale(left,top,(vx+vr)*.5f);
#endif
        Renderer.Fill(vx, vy, vr - vx, 1f, 0.94f, 0.94f, 0.86f, 0.85f);
        Renderer.Fill(vx, vb - 1f, vr - vx, 1f, 0.94f, 0.94f, 0.86f, 0.85f);
        Renderer.Fill(vx, vy, 1f, vb - vy, 0.94f, 0.94f, 0.86f, 0.85f);
        Renderer.Fill(vr - 1f, vy, 1f, vb - vy, 0.94f, 0.94f, 0.86f, 0.85f);
    }

    private (FogOfWar Fog, long Revision, int Size) _radarFogKey;
    private readonly List<(int X, int Y, int Width, float Alpha)> _radarFogRuns = new();

    /// <summary>
    /// 小地图上的迷雾：未探索格压黑、已探索但当前不可见格压暗、可见格保持原样。
    /// 按行把连续同状态的格子合并成一段，64×64 的覆盖只要少量填充调用。
    /// </summary>
    private void DrawMinimapFog(float left, float top,float heightScale=1)
    {
        int columns=_radar.Projected ? _radar.Width : _mapSize;
        int rows=_radar.Projected ? _radar.Height : _mapSize;
        FogState SampleFog(int x,int y)
        {
            if (!_radar.Projected) return _world.Fog.StateAt(x,y);
            var (tx,ty)=_radar.World(x+.5f,y+.5f);
            return _world.Fog.StateAt(tx,ty);
        }
        var key = (_world.Fog, _world.Fog.Revision, _mapSize);
        if (_radarFogKey != key)
        {
            _radarFogRuns.Clear();
            for (var y = 0; y < rows; y++)
            {
                var x = 0;
                while (x < columns)
                {
                    var state = SampleFog(x,y);
                    var start = x;

                    while (x < columns && SampleFog(x,y) == state)
                        x++;

                    if (state == FogState.Visible)
                        continue;

                    var alpha = state == FogState.Unexplored ? UnexploredAlpha : ExploredAlpha;
                    _radarFogRuns.Add((start, y, x - start, alpha));
                }
            }
            _radarFogKey = key;
        }
        float cellX=SidebarScale*_radar.Width/columns,cellY=SidebarScale*_radar.Height/rows*heightScale;
        foreach (var run in _radarFogRuns)
            Renderer.Fill(left + run.X * cellX, top + run.Y * cellY,
                run.Width * cellX, cellY, 0f, 0f, 0f, run.Alpha);
    }

    /// <summary>
    /// 把小地图上的光标位置换算成镜头目标：该格菱形的中心落在战术视口中心。
    /// 用连续坐标而不是整格，拖动时镜头才能平滑跟随；横向中心按侧边栏左侧的战术区算。
    /// </summary>
    private bool TryMinimapJump()
    {
#if NEX_BETA
        if(UseAlliedSignal&&(!_scopeReady||_avJammed))return false;
        if(DeckOn && _lens && _scopeReady && DeckRadarWorld(out float lx,out float ly))
        {
            FocusHotkey(lx,ly);
            return true;
        }
#endif
        // 雷达还没开机完成或处于断电状态时地图不在屏幕上，这时点这块区域不算点小地图
        if (!_radarPower.IsMapReady(_sidebarRadarFrames.Length))
            return false;

#if NEX_BETA
        if (_radar.Projected)
        {
            if (!_radar.TryWorld((Input.MouseX-MinimapLeft)/SidebarScale,(Input.MouseY-MinimapTop)/SidebarScale,out float x,out float y))
                return false;
            _cameraX=_viewOriginX+(x-y)*TileWidth*Zoom*.5f-SidebarLeft*.5f;
            _cameraY=_viewOriginY+(x+y)*TileHeight*Zoom*.5f-GroundLift(x,y)-Height*.5f;
            return true;
        }
#endif
        if (!SidebarRadarLayout.TryPoint((Input.MouseX-SidebarLeft)/SidebarScale, (Input.MouseY-SidebarRadarTop)/SidebarScale, 0, 0, _mapSize,
                out var tx, out var ty))
            return false;

        var tileWidth = TileWidth * Zoom;
        var tileHeight = TileHeight * Zoom;

        // 与 TileToScreen 同一套投影，再加半格，对准菱形中心而不是包围盒左上角
        var worldX = _viewOriginX - tileWidth / 2f + (tx - ty) * (tileWidth / 2f) + tileWidth / 2f;
        var worldY = _viewOriginY + (tx + ty) * (tileHeight / 2f) + tileHeight / 2f;

        _cameraX = worldX - SidebarLeft / 2f;
        _cameraY = worldY - Height / 2f;
        return true;
    }

    /// <summary>
    /// 小地图拖动：左键按住期间每帧把镜头跟到光标位置，松手结束。
    /// 光标拖出雷达屏时换算失败，镜头停在最后一次有效位置，拖动状态保留到松手。
    /// </summary>
    private void UpdateMinimapDrag()
    {
        if (!_minimapDragging)
            return;

        if (!Input.LeftDown)
        {
            _minimapDragging = false;
            return;
        }

        TryMinimapJump();
    }

    /// <summary>
    /// 把镜头夹回地图包围盒：地图比视口大时不让视口露出地图外的空白，
    /// 地图比视口小时把地图居中。横向视口只算侧边栏左侧的战术区。
    /// </summary>
    private void ClampCamera()
    {
#if NEX_BETA
        if (_volcanic!=null && Zoom<MinimumViewZoom())
            ZoomAround(MinimumViewZoom(),Width*.5f,Height*.5f);
#endif
        var tileWidth = TileWidth * Zoom;
        var tileHeight = TileHeight * Zoom;
#if NEX_BETA
        if (_weatherLab && _map is not null)
        {
            // 格网包围盒的四角没有瓦片，限制在实际等距地图范围内。
            float w = (_map.Width - 1) * tileWidth, h = (_map.Height - 1 - _maxTileLevel * .5f) * tileHeight;
            _cameraX = CameraLimits.ClampAxis(_cameraX, _viewOriginX - w/2, w, Width);
            _cameraY = CameraLimits.ClampAxis(_cameraY, _viewOriginY + _map.Width * tileHeight/2, h, Height);
            return;
        }
        if (_map is not null && _mapCells != null)
        {
            // 原版地图的有效范围由 x-y 和 x+y 决定。格网外接方框的四角没有地形，
            // 镜头贴边时要避开最外排的半格锯齿和被高度抬起的底边。
            float w = (_map.Width - 1) * tileWidth;
            float h = (_map.Height - 1 - _maxTileLevel * .5f) * tileHeight;
            float top = _viewOriginY + (_map.Width + 2) * tileHeight * .5f;
            if(_campaign?.View is {} area)
            {
                var left=_viewOriginX-w/2+area.X*tileWidth;
                top+=area.Y*tileHeight;
                _cameraX=CameraLimits.ClampAxis(_cameraX,left,(area.Width-1)*tileWidth,SidebarLeft);
                _cameraY=CameraLimits.ClampAxis(_cameraY,top,(area.Height-1)*tileHeight,Height);
                return;
            }
            float margin = Math.Max(2f, 2f * Zoom);
            if (w > margin * 2 && h > margin * 2)
            {
                float viewport = Ember!=null && !_observing ? SidebarLeft : Width;
                _cameraX = CameraLimits.ClampAxis(_cameraX, _viewOriginX - w/2 + margin, w - 2*margin, viewport);
                _cameraY = CameraLimits.ClampAxis(_cameraY, top + margin, h - 2*margin, Height);
                return;
            }
        }
#endif
        _cameraX = CameraLimits.ClampAxis(
            _cameraX,
            CameraLimits.MapLeft(_viewOriginX, _mapSize, tileWidth),
            CameraLimits.MapWidth(_mapSize, tileWidth),
            SidebarLeft);

        _cameraY = CameraLimits.ClampAxis(
            _cameraY,
#if NEX_BETA
            // β：包围盒上边界是 (0,0) 格菱形的上顶点，不是格中心，往上不再露出半格底板
            CameraLimits.MapTop(_viewOriginY) - tileHeight / 2f,
#else
            CameraLimits.MapTop(_viewOriginY),
#endif
            CameraLimits.MapHeight(_mapSize, tileHeight),
            Height);
    }

#if !NEX_BETA
    /// <summary>
    /// 移动路径指示线：把选中单位的剩余路点连成一条平滑的白色曲线，
    /// 曲线经过的就是它接下来要走的格子。
    /// </summary>
    private void DrawMovePaths()
    {
        var units = _world.SelectedUnits;
        if (units.Count == 0)
            return;

        const float thickness = 2f;
        const float alpha = 0.85f;

        var batched = false;

        foreach (var unit in units)
        {
            if (unit.IsDead || !unit.HasPath)
                continue;

            var waypoints = unit.Waypoints;
            var index = unit.WaypointIndex;
            if (index >= waypoints.Count)
                continue;

            // 指示线从单位脚下出发：步兵的落点在格子前角，不能直接拿格心，
            // 否则线会从脚底下方半格的地方冒出来，和本体对不上
            var start = FeetPosition(unit);

            // 飞机把路径起点拉到本体上（含空中高度与航母甲板层），
            // 让指示线从机头底下出发；否则线会从地面的影子里冒出来，看着像贴地飞
            if (unit.IsAircraft && !unit.IsDead)
                start = (start.X, start.Y - AircraftHoverLift(unit));

            var points = new List<(float X, float Y)>(waypoints.Count - index + 1)
            {
                start,
            };
            for (var i = index; i < waypoints.Count; i++)
                points.Add(GroundPointOf(waypoints[i].X, waypoints[i].Y));

            if (!batched)
            {
                Renderer.BeginLineBatch();
                batched = true;
            }

            DrawSmoothPath(points, thickness, alpha, unit.Type == ProductCatalog.HarvesterType);
        }

        if (batched)
            Renderer.EndLineBatch();

        // 终点标记画在曲线之上：椭圆圈住目标格，旗杆插在圆心
        foreach (var unit in units)
        {
            if (unit.IsDead || !unit.HasPath)
                continue;

            var waypoints = unit.Waypoints;
            if (unit.WaypointIndex >= waypoints.Count)
                continue;

            var goal = waypoints[waypoints.Count - 1];
            var center = GroundPointOf(goal.X, goal.Y);
            DrawPathGoal(center.X, center.Y, UnitCatalog.IsInfantry(unit.Type));
        }
    }

#endif
    /// <summary>
    /// 高度网格（Demo）：只在选中的己方飞机周围铺一层悬浮网格，网格平面按飞机高度抬升，
    /// 范围是圆盘状，边缘用透明度渐隐到地面；不同高度档位的格子大小不同——飞得越高格子越疏。
    /// </summary>
    private void DrawAircraftAltitudeGrids()
    {
        var units = _world.SelectedUnits;
        if (units.Count == 0)
            return;

        const float radiusCells = 3.2f;
        const float lineAlpha = 0.5f;
        const float thickness = 1.4f;

        var batched = false;

        foreach (var unit in units)
        {
            if (unit.IsDead || !unit.IsAircraft || unit.Altitude <= 0.01f)
                continue;

            // 当前高度决定网格密度：越矮越密（0.5 格），爬高后逐档变疏（1 格 / 2 格）
            var step = unit.Altitude <= 2.5f ? 0.5f : unit.Altitude <= 5.5f ? 1f : 2f;
            var lift = AircraftHoverLift(unit);

            var minX = MathF.Floor(unit.X - radiusCells);
            var maxX = MathF.Ceiling(unit.X + radiusCells);
            var minY = MathF.Floor(unit.Y - radiusCells);
            var maxY = MathF.Ceiling(unit.Y + radiusCells);

            if (!batched)
            {
                Renderer.BeginLineBatch();
                batched = true;
            }

            // 格点：悬浮网格平面上的交点（已按高度抬升）
            (float X, float Y) Point(float gx, float gy)
            {
                var p = CellCenterOf(gx, gy);
                return (p.X, p.Y - lift);
            }

            // 圆盘状范围 + 距离衰减：网格和空地之间是渐隐的，不是硬边
            float AlphaOf(float gx, float gy)
            {
                var dx = gx - unit.X;
                var dy = gy - unit.Y;
                var fade = 1f - MathF.Sqrt(dx * dx + dy * dy) / radiusCells;
                return fade <= 0f ? 0f : lineAlpha * Math.Clamp(fade * 1.8f, 0f, 1f);
            }

            // 井字网格：两个方向各画一组长线，只在线段中点算一次透明度
            for (var gy = minY; gy <= maxY; gy += step)
            {
                for (var gx = minX; gx < maxX; gx += step)
                {
                    var alpha = AlphaOf(gx + step * 0.5f, gy);
                    if (alpha <= 0.02f)
                        continue;

                    var from = Point(gx, gy);
                    var to = Point(gx + step, gy);
                    Renderer.AddLine(from.X, from.Y, to.X, to.Y, thickness, 1f, 1f, 1f, alpha);
                }
            }

            for (var gx = minX; gx <= maxX; gx += step)
            {
                for (var gy = minY; gy < maxY; gy += step)
                {
                    var alpha = AlphaOf(gx, gy + step * 0.5f);
                    if (alpha <= 0.02f)
                        continue;

                    var from = Point(gx, gy);
                    var to = Point(gx, gy + step);
                    Renderer.AddLine(from.X, from.Y, to.X, to.Y, thickness, 1f, 1f, 1f, alpha);
                }
            }
        }

        if (batched)
            Renderer.EndLineBatch();
    }

    /// <summary>
    /// 攻击连线：选中的己方单位正在攻击敌方目标时，从本体拉一条红色直线到目标中心，
    /// 和绿色移动路径线区分开，一眼能看出谁在打谁。
    /// </summary>
#if NEX_BETA
    private readonly HashSet<IDamageable> _fieldTargets=new();
#endif
    private void DrawAttackLines()
    {
#if NEX_BETA
        _fieldTargets.Clear();
#endif
        var units = _world.SelectedUnits;
        if (units.Count == 0)
            return;

        var batched = false;

        foreach (var unit in units)
        {
            if (unit.IsDead || unit.Target is not { } target || target.IsDead)
                continue;

#if NEX_BETA
            var start = OrderAnchor(unit);
#else
            var start = CellCenterOf(unit.X, unit.Y);
            if (unit.IsAircraft)
                start = (start.X, start.Y - AircraftHoverLift(unit));
#endif

            var end = TargetScreenPoint(target);
            if (float.IsNaN(end.X) || float.IsNaN(end.Y))
                continue;

            if (!batched)
            {
                Renderer.BeginLineBatch();
                batched = true;
            }

#if NEX_BETA
            if(FieldArt && target.Owner!=PlayerOwner)
            {
                if(target is Unit enemy && IsHiddenFromPlayer(enemy) ||
                   target is Structure site && IsHiddenFromPlayer(site)) continue;
                Renderer.AddLine(start.X,start.Y,end.X,end.Y,1.25f,1,.36f,.26f,.65f);
                if(_fieldTargets.Add(target))
                {
                    float t=DeckMotion?Math.Clamp((_elapsed-_lastOrderSeconds)*1000/DeckRules.FeedbackMs,0,1):1;
                    DrawLockCorners(FieldCanvas,end.X,end.Y,10+7*(1-t)*(1-t),(255,107,89),.94f);
                }
                continue;
            }
#endif
            Renderer.AddLine(start.X, start.Y, end.X, end.Y, 2f, 1f, 0.26f, 0.22f, 0.8f);
        }

        if (batched)
            Renderer.EndLineBatch();
    }

    /// <summary>攻击目标在屏幕上的落点：单位取本体（飞机含高度），建筑取占地中心。</summary>
    private (float X, float Y) TargetScreenPoint(IDamageable target)
    {
        switch (target)
        {
#if NEX_BETA
            case Unit unit:
                return OrderAnchor(unit);
            case Structure structure:
                return GroundPointOf(structure.CenterX, structure.CenterY);
#else
            case Unit unit:
                var feet = FeetPosition(unit);
                return unit.IsAircraft ? (feet.X, feet.Y - AircraftHoverLift(unit)) : feet;

            case Structure structure:
                return CellCenterOf(structure.CenterX, structure.CenterY);
#endif

            default:
                return (float.NaN, float.NaN);
        }
    }

    /// <summary>
    /// 飞机高度指示沿用机身到地面投影的连线。战术样式用低对比度的断环标记落点。
    /// </summary>
    private void DrawAircraftTethers()
    {
        var units = _world.SelectedUnits;
        if (units.Count == 0)
            return;

        var batched = false;

        foreach (var unit in units)
        {
            if (unit.IsDead || !unit.IsAircraft || unit.Altitude <= 0.01f)
                continue;

            var feet = FeetPosition(unit);
            var lift = AircraftHoverLift(unit);
            if (lift <= 0.5f)
                continue;

            // 高度柱的落点跟着影子一起往右下偏：线越长越斜，读起来就是「离地更远」
            var groundX = feet.X + AircraftShadowShiftX(unit);
            var groundY = feet.Y + AircraftShadowShiftY(unit);
#if NEX_BETA
            var body = OrderAnchor(unit);
#else
            var body = (feet.X, Y: feet.Y - lift);
#endif

            if (!batched)
            {
                Renderer.BeginLineBatch();
                batched = true;
            }

#if NEX_BETA
            if (FieldArt)
            {
                DrawFieldTether(body.X,body.Y,groundX,groundY);
                continue;
            }
#endif
            // 白色高度柱：越矮越粗、越高越细
            var tetherThickness = Math.Clamp(3.5f - unit.Altitude * 0.35f, 1f, 3.5f);

            // 高度柱：从本体垂到地面影子，等距视角里高度就是屏幕上的竖直位移
            Renderer.AddLine(body.X, body.Y, groundX, groundY, tetherThickness, 1f, 1f, 1f, 0.85f);

            // 地面一端的圆：压成 2:1 的椭圆，和地格透视一致
            const float radiusX = 7f;
            const float radiusY = 3.5f;
            const int segments = 16;
            var previous = (X: groundX + radiusX, Y: groundY);
            for (var i = 1; i <= segments; i++)
            {
                var angle = MathF.PI * 2f * i / segments;
                var x = groundX + MathF.Cos(angle) * radiusX;
                var y = groundY + MathF.Sin(angle) * radiusY;
                Renderer.AddLine(previous.X, previous.Y, x, y, tetherThickness, 1f, 1f, 1f, 0.85f);
                previous = (x, y);
            }
        }

        if (batched)
            Renderer.EndLineBatch();
    }

#if !NEX_BETA
    /// <summary>路径终点：与地形同样斜压的椭圆圈，圆心插一面小旗。步兵用小格尺寸。</summary>
    private void DrawPathGoal(float centerX, float centerY, bool smallCell)
    {
        // 步兵以 2×2 小格为移动单位：终点圈和旗子都缩成半格大小
        var scale = smallCell ? 0.5f : 1f;
        var radiusX = 20f * scale;
        var radiusY = 10f * scale;
        const int segments = 28;
        var thickness = 2f * scale;
        const float alpha = 0.9f;

        // 等距视角下地面上的正圆被压成 2:1 的扁椭圆，这样圈才和地格贴合
        Renderer.BeginLineBatch();
        var previousX = centerX + radiusX;
        var previousY = centerY;
        for (var i = 1; i <= segments; i++)
        {
            var angle = MathF.PI * 2f * i / segments;
            var x = centerX + MathF.Cos(angle) * radiusX;
            var y = centerY + MathF.Sin(angle) * radiusY;
            Renderer.AddLine(previousX, previousY, x, y, thickness, 1f, 1f, 1f, alpha);
            previousX = x;
            previousY = y;
        }
        Renderer.EndLineBatch();

        // 旗杆从圆心往上立，三角旗朝右飘
        var poleHeight = 30f * scale;
        var topY = centerY - poleHeight;
        Renderer.DrawLine(centerX, centerY, centerX, topY, thickness, 1f, 1f, 1f, 1f);
        Renderer.FillTriangle(centerX, topY,
            centerX + 14f * scale, topY + 5f * scale, centerX, topY + 11f * scale,
            1f, 0.24f, 0.20f, 0.95f);
    }

    /// <summary>用 Catmull-Rom 样条把路点串成平滑曲线，按 4 像素左右的步长细分成短线。</summary>
    private void DrawSmoothPath(List<(float X, float Y)> points, float thickness, float alpha,
        bool harvester = false)
    {
        if (points.Count < 2)
            return;

        const float sampleStep = 4f;
        var previous = points[0];

        for (var i = 0; i < points.Count - 1; i++)
        {
            var p0 = points[Math.Max(0, i - 1)];
            var p1 = points[i];
            var p2 = points[i + 1];
            var p3 = points[Math.Min(points.Count - 1, i + 2)];

            var chord = MathF.Sqrt((p2.X - p1.X) * (p2.X - p1.X) + (p2.Y - p1.Y) * (p2.Y - p1.Y));
            var steps = Math.Max(2, (int)MathF.Ceiling(chord / sampleStep));

            for (var step = 1; step <= steps; step++)
            {
                var t = (float)step / steps;
                var point = CatmullRom(p0, p1, p2, p3, t);
                // 矿车的路线用黄色标出，一眼能分清哪些是运矿的车
                if (harvester)
                    Renderer.AddLine(previous.X, previous.Y, point.X, point.Y,
                        thickness, 0.98f, 0.86f, 0.30f, alpha);
                else
                    Renderer.AddLine(previous.X, previous.Y, point.X, point.Y,
                        thickness, 0.35f, 1f, 0.35f, alpha);
                previous = point;
            }
        }
    }

    /// <summary>Catmull-Rom 插值：曲线严格经过 p1、p2，p0/p3 只负责给出切线方向。</summary>
    private static (float X, float Y) CatmullRom(
        (float X, float Y) p0, (float X, float Y) p1, (float X, float Y) p2, (float X, float Y) p3,
        float t)
    {
        var t2 = t * t;
        var t3 = t2 * t;

        var x = 0.5f * (2f * p1.X
            + (-p0.X + p2.X) * t
            + (2f * p0.X - 5f * p1.X + 4f * p2.X - p3.X) * t2
            + (-p0.X + 3f * p1.X - 3f * p2.X + p3.X) * t3);

        var y = 0.5f * (2f * p1.Y
            + (-p0.Y + p2.Y) * t
            + (2f * p0.Y - 5f * p1.Y + 4f * p2.Y - p3.Y) * t2
            + (-p0.Y + 3f * p1.Y - 3f * p2.Y + p3.Y) * t3);

        return (x, y);
    }

#endif
    /// <summary>地格坐标（可以是小数）对应的屏幕中心点。</summary>
    private (float X, float Y) CellCenterOf(float cellX, float cellY)
    {
        var tile = TileToScreen(cellX, cellY);
        return (tile.X + TileWidth * Zoom / 2f,
            tile.Y + TileHeight * Zoom / 2f - GroundLift(cellX, cellY));
    }

    /// <summary>
    /// 任意世界点（可以是小数，例如小格中心）对应的屏幕位置。
    /// 和单位落点用同一套投影：小格中心不能再按「格子索引 + 半格」换算，否则会偏到斜对角的格子。
    /// </summary>
    private (float X, float Y) GroundPointOf(float worldX, float worldY)
    {
        var point = FlatGroundPoint(worldX, worldY);
        return (point.X, point.Y - GroundLift(worldX, worldY));
    }

    private (float X, float Y) FlatGroundPoint(float worldX, float worldY)
    {
        var tile = TileToScreen(worldX, worldY);
        return (tile.X + TileWidth * Zoom / 2f, tile.Y);
    }

    /// <summary>
    /// 移动指令落点提示：在目标格上闪一个白色空心菱形框，闪烁几次后淡出消失。
    /// 只描边不填充，不会挡住地面的单位与建筑；新的移动指令会重新触发一遍。
    /// </summary>
    /// <summary>各类超级武器的标记配色：天气青、铁幕红、超时空紫、核弹橙。</summary>
    private static (float R, float G, float B) SuperWeaponColor(string type) => type switch
    {
        BuildingCatalog.SovietIronCurtain => (0.95f, 0.34f, 0.30f),
        BuildingCatalog.Chronosphere => (0.72f, 0.55f, 1f),
        BuildingCatalog.SovietMissileSilo => (1f, 0.62f, 0.24f),
        _ => (0.55f, 0.92f, 1f),
    };

    /// <summary>超级武器瞄准：按整格方阵或作用半径标示范围。</summary>
    private void DrawSuperWeaponTargeting()
    {
        var source = _superWeaponTargeting;
        if (source is null)
            return;

#if NEX_BETA
        if (IsPointerOverInterface()) return;
        var tile = SurfacePointAt(Input.MouseX, Input.MouseY);
        if (_world.IsInside(tile.X,tile.Y)) DrawSupportArea(source,tile.X,tile.Y);
#else
        var tile = ScreenToTile(Input.MouseX, Input.MouseY);
        if (!_world.IsInside(tile.X, tile.Y))
            return;

        var (cr, cg, cb) = SuperWeaponColor(source.Type);
        var radius = GameWorld.SuperWeaponRadiusFor(source.Type);

        var (sx, sy) = TileToScreen(tile.X, tile.Y);
        var cx = sx + TileWidth * Zoom / 2f;
        var cy = sy + TileHeight * Zoom / 2f;
        var rx = radius * TileWidth * Zoom / 2f;
        var ry = radius * TileHeight * Zoom / 2f;
        var pulse = 0.55f + 0.25f * (0.5f + 0.5f * MathF.Sin(_elapsed * 7f));

        Renderer.BeginLineBatch();

        const int steps = 48;
        var previousX = cx + rx;
        var previousY = cy;
        for (var i = 1; i <= steps; i++)
        {
            var angle = MathF.Tau * i / steps;
            var x = cx + MathF.Cos(angle) * rx;
            var y = cy + MathF.Sin(angle) * ry;
            Renderer.AddLine(previousX, previousY, x, y, 2f, cr, cg, cb, pulse);
            previousX = x;
            previousY = y;
        }

        Renderer.AddLine(cx - 10f, cy, cx + 10f, cy, 1.5f, cr, cg, cb, 0.95f);
        Renderer.AddLine(cx, cy - 6f, cx, cy + 6f, 1.5f, cr, cg, cb, 0.95f);
        Renderer.EndLineBatch();
#endif
    }

    /// <summary>
    /// 天气风暴的全屏压暗：整场都是深蓝黑色，不做红色天幕。
    /// 画在世界、闪电和乌云之后，让地形和单位一起变暗，界面不受影响。
    /// </summary>
    private void DrawWeatherDarkness()
    {
        if (_weatherDarkness <= 0.002f)
            return;

#if NEX_BETA
        if(PowerOn)
        {
            Renderer.Fill(0,0,Width,Height,ClassicPower?.37f:.022f,.045f,ClassicPower?.046f:.172f,_weatherDarkness*.64f);
            return;
        }
#endif
        Renderer.Fill(0f, 0f, Width, Height, 0.01f, 0.02f, 0.06f, _weatherDarkness);
    }

    /// <summary>
    /// 风暴上空的乌云群：不是只放三朵，而是按固定种子撒出十几朵 WCCLOUD，
    /// 前 2.5 秒从外圈向目标中心收拢，同时错开动画相位，形成「散开的云聚成一团」。
    /// 绘制顺序在所有闪电之后，所以云压在闪电上方。
    /// </summary>
    private void DrawWeatherStormClouds()
    {
        if (_weatherCloudAnims.Length == 0)
            return;

        const int cloudCount = 26;

        foreach (var storm in _world.WeatherStorms)
        {
            var fadeIn = MathF.Min(1f, storm.Elapsed / 0.9f);
            var fadeOut = MathF.Min(1f, MathF.Max(0f, (storm.Duration - storm.Elapsed) / 1.4f));
            var alpha = 0.32f * fadeIn * fadeOut;
            if (alpha <= 0.01f)
                continue;

            // 0.2 秒后开始收拢，正好在前奏结束时聚到目标点上空，随后才开始落雷
            var gather = Math.Clamp(
                (storm.Elapsed - 0.2f) / (GameWorld.WeatherStormWarningSeconds - 0.2f), 0f, 1f);
            gather = gather * gather * (3f - 2f * gather);

            for (var i = 0; i < cloudCount; i++)
            {
                var type = i % _weatherCloudAnims.Length;
                var seed = i * 0.6180339f + storm.X * 0.017f + storm.Y * 0.031f;
                var angle = i * 2.399963f + seed * 0.37f;

                // 从更外圈收拢，聚到中心后大范围重叠，连成一整片云海
                var startDistance = GameWorld.WeatherStormRadius * (1.25f + 0.95f * Frac(seed * 3.7f));
                var targetDistance = GameWorld.WeatherStormRadius * (0.12f + 0.5f * Frac(seed * 5.3f));
                var distance = startDistance + (targetDistance - startDistance) * gather;

                var drift = storm.Elapsed * 0.12f * (i % 2 == 0 ? 1f : -1f);
                var x = storm.X + MathF.Cos(angle + drift) * distance;
                var y = storm.Y + MathF.Sin(angle + drift) * distance * 0.7f;

                // 主云明显放大，肉眼看到的是连成一片的大云层，而不是一朵朵小云
                var scale = 1.9f + 1.3f * Frac(seed * 7.1f);
                var age = storm.Elapsed + Frac(seed * 11.3f) * 6f;
                var instanceAlpha = alpha * (0.65f + 0.35f * Frac(seed * 13.7f));

                // 云层抬到 7 格高度，闪电从 7 格以下劈出，云始终盖在闪电上
                DrawWeatherCloud(type, x, y, age, scale, instanceAlpha, 7f * TileHeight * Zoom);

                // 每朵大云旁边点缀一朵中小型云，位置和高度略微错开
                var smallSeed = seed + 4.7f;
                var smallAngle = angle + 0.4f + 0.6f * Frac(smallSeed * 2.3f);
                var smallDistance = distance + 1.0f + 1.2f * Frac(smallSeed * 3.1f);
                var smallX = storm.X + MathF.Cos(smallAngle + drift * 0.8f) * smallDistance;
                var smallY = storm.Y + MathF.Sin(smallAngle + drift * 0.8f) * smallDistance * 0.7f;
                var smallScale = 0.7f + 0.45f * Frac(smallSeed * 5.7f);
                var smallAge = storm.Elapsed + Frac(smallSeed * 7.9f) * 6f;
                var smallAlpha = alpha * (0.5f + 0.3f * Frac(smallSeed * 9.1f));
                var smallLift = 7f * TileHeight * Zoom
                    + (Frac(smallSeed * 11.3f) - 0.5f) * TileHeight * Zoom;

                DrawWeatherCloud((type + 1) % _weatherCloudAnims.Length,
                    smallX, smallY, smallAge, smallScale, smallAlpha, smallLift);
            }
        }
    }

    private static float Frac(float value) => value - MathF.Floor(value);

    private void DrawWeatherCloud(int index, float x, float y, float age, float scale, float alpha,
        float screenLift)
    {
        if (index < 0 || index >= _weatherCloudAnims.Length)
            return;

        DrawAnimSequence(_weatherCloudAnims[index], x, y, age, scale, alpha, screenLift);
    }

    /// <summary>天气风暴命中瞬间的全屏青白色闪光，随时间淡出。</summary>
    private void DrawWeatherFlash()
    {
        if (_weatherFlashLeft <= 0f)
            return;

        // 闪电瞬间是偏白的亮光，不做成蓝色，否则和红色天幕冲突
        var alpha = 0.30f * (_weatherFlashLeft / WeatherFlashSeconds);
#if NEX_BETA
        if(PowerOn)alpha*=PowerOptions.Flash;
        Renderer.SetLightingPass(true);
#endif
        Renderer.Fill(0f, 0f, Width, Height, 1f, 0.88f, 0.82f, alpha);
#if NEX_BETA
        Renderer.SetLightingPass(false);
#endif
    }

#if NEX_BETA
    /// <summary>
    /// 雾霾的空气层：整幅画面蒙一层冷灰薄纱。它压在迷雾、明暗与降水粒子之上，
    /// 表示镜头与战场之间也浮着尘雾；更浓的雾体由贴地那层负责。
    /// </summary>
    private void DrawHaze()
    {
        var weather = LocalWeather;
        if (weather.Type != WeatherType.Smog || weather.Intensity <= 0.01f)
            return;

        var intensity = Math.Clamp(weather.Intensity, 0f, 1f);
        // 整屏一层很薄的白色雾：连没有浓雾团的地方也蒙着一点水汽，画面不再干硬
        Renderer.Fill(0f, 0f, Width, Height, 0.77f, 0.80f, 0.82f, 0.045f * intensity * (.3f + .7f * _weatherOverlay.Daylight));
    }

    private void DrawGroundWeather(bool surface)
    {
        var type = LocalWeather.Type;
        if (WeatherOverlay.SurfaceReflection(type) == surface &&
            !_theater.Extension.Equals(".lun", StringComparison.OrdinalIgnoreCase))
            _weatherOverlay.DrawGroundWeather(Renderer, Width, Height, type,
                _oceanMesh.ActiveFresh!=null);
    }
#endif

    private void DrawMoveFlash()
    {
        if (_moveFlashLeft <= 0f)
            return;

        // 小格闪框按世界点精确落位；整格闪框对齐点击处的格子中心，避免偏半个格子
#if NEX_BETA
        var center = _moveFlashSmallCell
            ? MoveFlashPoint(_moveFlashX, _moveFlashY)
            : MoveFlashPoint(MathF.Floor(_moveFlashX)+.5f, MathF.Floor(_moveFlashY)+.5f);
#else
        var center = _moveFlashSmallCell
            ? GroundPointOf(_moveFlashX, _moveFlashY)
            : GroundPointOf(MathF.Floor(_moveFlashX)+.5f, MathF.Floor(_moveFlashY)+.5f);
#endif
        var centerX = center.X;
        var centerY = center.Y;

        // 步兵以小格为移动单位：闪框缩成半格大小，正好框住一个小格
        var halfWidth = _moveFlashSmallCell ? TileWidth * Zoom / 4f : TileWidth * Zoom / 2f;
        var halfHeight = _moveFlashSmallCell ? TileHeight * Zoom / 4f : TileHeight * Zoom / 2f;

        // 剩余时间越少整体越淡，闪烁用绝对正弦让明暗快速交替
        var remaining = _moveFlashLeft / MoveFlashSeconds;
#if NEX_BETA
        if(FieldArt)
        {
            DrawFieldMove(FieldCanvas,centerX,centerY,Math.Clamp(halfWidth,10,34),DeckMotion?1-remaining:.5f);
            return;
        }
#endif
        var blink = 0.5f + 0.5f * MathF.Abs(MathF.Sin(_elapsed * MathF.PI * 6f));

        Renderer.StrokeDiamond(
            centerX, centerY, halfWidth, halfHeight,
            2f, 1f, 1f, 1f, remaining * blink);
    }

    /// <summary>
    /// 选中生产建筑时画出它的集结点：地面一圈绿色菱形 + 一面小旗，
    /// 与选中环同色，一眼能看出新出厂的单位会走到哪里。
    /// </summary>
    private void DrawRallyPoint()
    {
        var structure = _world.SelectedStructure;
        if (structure is null || structure.IsDead || !structure.HasRally)
            return;

        var tile = TileToScreen(structure.RallyX, structure.RallyY);
        var x = tile.X + TileWidth * Zoom / 2f;
        var y = tile.Y + TileHeight * Zoom / 2f - GroundLift(structure.RallyX, structure.RallyY);

        Renderer.FillDiamond(x, y, 30f, 15f, 0.36f, 0.92f, 0.44f, 0.10f);
        Renderer.FillDiamond(x, y, 18f, 9f, 0.40f, 0.94f, 0.48f, 0.24f);

        // 旗杆与三角旗：旗尖朝右，自上而下逐行收窄
        Renderer.Fill(x - 1f, y - 32f, 2f, 32f, 0.86f, 0.88f, 0.84f, 1f);
        for (var row = 0; row < 8; row++)
            Renderer.Fill(x + 1f, y - 32f + row * 2f, 18f - row * 2f, 2f,
                0.42f, 0.94f, 0.48f, 1f);
    }

    /// <summary>框选时跟随鼠标的白色矩形边框，只描边不填充。</summary>
    private void DrawBoxSelection()
    {
        // 轮盘里的框选用自己的一套起点；普通框选仍按 _boxSelecting / _boxLocked 判断
        var startX = _boxStartX;
        var startY = _boxStartY;
#if NEX_BETA
        var active = _boxSelecting;
#else
        var active = _boxSelecting && !_boxLocked && !_boxBlockedBySelection;
#endif
        if (_wheelBoxSelecting)
        {
            startX = _wheelBoxStartX;
            startY = _wheelBoxStartY;
            active = true;
        }

        if (!active || !Input.LeftDown)
            return;

        var dx = Input.MouseX - startX;
        var dy = Input.MouseY - startY;
#if NEX_BETA
        if (!InputState.IsBoxDrag(dx, dy, !_wheelBoxSelecting && _boxLocked))
#else
        if (MathF.Abs(dx) < DragThreshold && MathF.Abs(dy) < DragThreshold)
#endif
            return;

        var left = MathF.Min(startX, Input.MouseX);
        var right = MathF.Max(startX, Input.MouseX);
        var top = MathF.Min(startY, Input.MouseY);
        var bottom = MathF.Max(startY, Input.MouseY);

#if NEX_BETA
        if(FieldArt)
        {
            DrawFieldSelection(left,top,right,bottom);
            return;
        }
#endif
        Renderer.Fill(left, top, right - left, 1f, 1f, 1f, 1f, 1f);
        Renderer.Fill(left, bottom - 1f, right - left, 1f, 1f, 1f, 1f, 1f);
        Renderer.Fill(left, top, 1f, bottom - top, 1f, 1f, 1f, 1f);
        Renderer.Fill(right - 1f, top, 1f, bottom - top, 1f, 1f, 1f, 1f);
    }

#if NEX_BETA
    /// <summary>
    /// 地图底板（β）：等距地图的包围盒在屏幕上正好是一块矩形，菱形四角原本露出清屏底色，
    /// 这里先按剧场铺一层和地面同调的地图底色，让整个地图区域看起来是一整块矩形地图。
    /// </summary>
    private void DrawMapBackdrop()
    {
        var tileWidth = TileWidth * Zoom;
        var tileHeight = TileHeight * Zoom;
        var left = CameraLimits.MapLeft(_viewOriginX, _mapSize, tileWidth) - _cameraX;
        var top = CameraLimits.MapTop(_viewOriginY) - tileHeight / 2f - _cameraY;
        var width = CameraLimits.MapWidth(_mapSize, tileWidth);
        var height = CameraLimits.MapHeight(_mapSize, tileHeight);

        var name = _theater.Name;
        var (r, g, b) = name.Contains("SNOW", StringComparison.OrdinalIgnoreCase)
            ? (0.56f, 0.60f, 0.63f)
            : name.Contains("DESERT", StringComparison.OrdinalIgnoreCase)
                ? (0.52f, 0.45f, 0.31f)
                : name.Contains("URBAN", StringComparison.OrdinalIgnoreCase)
                    ? (0.29f, 0.30f, 0.27f)
                    : (0.17f, 0.20f, 0.13f);

        Renderer.Fill(left, top, width, height, r, g, b, 1f);
    }
#endif

    private void DrawTerrain()
    {
        // 整张地形已在载入时烘成一张大纹理：草地变体拼贴、崖块、水面静止帧都在里面。
        // 每帧只按地图原点与相机偏移整块贴一次，地形本身没有逐格开销
        var anchor = TileToScreen(0f, 0f);

        // 地形底图按烘焙比例烘好：大地图可能是缩小采样的，
        // 绘制时按 1/烘焙比例 放大回世界尺寸，才能和逐格绘制的单位、建筑对齐
        var scale = Zoom / _terrainScale;
        float baseX = anchor.X - TerrainAnchorX * Zoom, baseY = anchor.Y - TerrainAnchorY * Zoom;
#if NEX_BETA
        baseX += _baseOffsetX * scale;
        baseY += _baseOffsetY * scale;
#endif
        var groundTexture = _terrain;
#if NEX_BETA
        if (_originalLunarGround != null) groundTexture = LunarTexture();
        if (_volcanic!=null) DrawLavaGround(_volcanic,anchor.X+30*Zoom,anchor.Y+15*Zoom);
        else
#endif
        Renderer.Draw(groundTexture, baseX, baseY, groundTexture.Width * scale, groundTexture.Height * scale);
#if NEX_BETA
        if (_lunarDetail != null && groundTexture != _originalLunarGround)
            _lunarDetail.Draw(Renderer,baseX,baseY,scale,Width,Height,_lunarLight);
#endif
#if NEX_BETA
        if (_map is null || MixedGround)
        {
            foreach (var view in _groundViews)
                view?.Draw(Renderer, anchor.X + 30*Zoom, anchor.Y + 15*Zoom, Zoom, Width, Height);
        }
        else _temperateView?.Draw(Renderer, anchor.X + 30*Zoom, anchor.Y + 15*Zoom, Zoom, Width, Height);
        // 行走痕迹只压在最终地表底图上。岸线、水面、地图贴花、阴影和天气覆盖层随后绘制。
        if (!TerrainPreview)
        {
            // Pin the same visible cliff pages for imprints, bodies, shadows and picking.
            BeginTerrainCover();
            _weatherOverlay.DrawTracks(Renderer, Width, Height, _visibleFaces);
            DrawWashMarks(mud:true);
        }
        _volcanic?.DrawVents(Renderer,anchor.X+30*Zoom,anchor.Y+15*Zoom,Zoom,Width,Height,_elapsed);
        if (TerrainPreview && !SortFieldPreview && _launchMode is not ("lunar" or "urban" or "citygallery"))
            foreach (var prop in _scenery)
                if (SceneryVisible(prop)) DrawScenery(prop);
#endif

#if !NEX_BETA
        // 水面动画帧叠在烘好的水面底色上：每帧只重画水格，其余地形保持不动。
        // 综合试验场三块地形各有一套水纹，水格按自己所属的分区取帧
        if (_map is null && _waterTiles.Length > 0 && _waterTiles[0].Length > 0)
        {
            var waterFrame = (int)(_elapsed / 0.4f) % _waterTiles[0].Length;
            var tileWidth = TileWidth * Zoom;
            var tileHeight = TileHeight * Zoom;

            // 相邻菱形各向外压 1px 消除等距网格的采样缝，但临岸的水格不能外扩：
            // 水面越界盖到岸上的沙带，岸边就会多出一圈随瓦片网格起伏的暗色台阶
            foreach (var (tx, ty, zone) in _waterCells)
            {
                var position = TileToScreen(tx, ty);
                if (position.X < -tileWidth || position.X > Width
                    || position.Y < -tileHeight || position.Y > Height)
                {
                    continue;
                }

                var water = _waterTiles[Math.Min(zone, _waterTiles.Length - 1)][waterFrame];
                var overlap = IsInlandWater(tx, ty) ? 1f : 0f;
                Renderer.Draw(water, position.X - overlap, position.Y - overlap,
                    tileWidth + overlap * 2f, tileHeight + overlap * 2f);
            }
        }

#endif
        // 岸线浅水带必须盖在动画帧之后：动画每帧整格重画水面，
        // 如果只烘进地形底图，岸边那一圈浅水色会被一帧一帧地擦掉
        if (_shoreBands.Count > 0)
        {
            var tileWidth = TileWidth * Zoom;
            var tileHeight = TileHeight * Zoom;

            foreach (var (band, x, y) in _shoreBands)
            {
                var position = TileToScreen(x, y);
                if (position.X < -tileWidth || position.X > Width
                    || position.Y < -tileHeight || position.Y > Height)
                {
                    continue;
                }

                // 按原尺寸贴，和烘进地形底图的沙带逐像素对齐；
                // 像水格那样外扩就会把贴图拉伸出半像素，岸线反而多出一圈错位的锯齿
                Renderer.Draw(band, position.X, position.Y, tileWidth, tileHeight);
            }
        }

        // 网格在水面底图之上绘制，临岸时保留浅水带
#if NEX_BETA
        if(_iceDrift!=null)ReadyIce();
        DrawSeaAndSubmarines();
        if(_iceDrift!=null)DrawIce();
        if(TemperatePack.Fourth && _map!=null && !_weatherLab)
            _temperateView?.DrawFalls(Renderer,anchor.X+30*Zoom,anchor.Y+15*Zoom,Zoom,Width,Height,_sea.Time);
        DrawImpactRipples();
        DrawFootWaves();
        DrawWashMarks(mud:false);
        DrawDecalList(_mapStamps);
        RefreshBridgeDecks();
        foreach (var (shadow,owner) in _deckShadows)
            if (owner?.Intact!=false && SceneryVisible(shadow)) DrawScenery(shadow);
#endif

        // 树木与石头的影子在运行时绘制；本体放在场景队列里，按纵深和单位、建筑一起排序
        DrawDecorationShadows();
    }

#if NEX_BETA
    /// <summary>
    /// 沙盘和原版地图都在相同的世界坐标下投影 Blender 动态海面。
    /// </summary>
    private readonly List<(int X, int Y, float Left, float Top)> _labWaterView = new();

    private void DrawSeaWaves()
    {
        var size = TileHeight * Zoom;
        var lab = _oceanMesh.Laboratory;
        bool started = false;
        var visible = _waterCells.AsSpan();
        if (lab != null)
        {
            SelectLabWater(size);
            visible = default;
        }
        else if (_weatherLab && _map is not null)
        {
            int rowOrigin=_map.Width-1;
            // 只遍历穿过屏幕的行，避免逐帧扫描整片远洋。
            int FirstRow(float screenY)
            {
                int depth = (int)MathF.Floor((screenY + _cameraY - _viewOriginY) * 2 / size);
                int row = (depth - rowOrigin) >> 1;
                int lo = 0, hi = _waterCells.Length;
                while (lo < hi)
                {
                    int mid = (lo+hi) / 2;
                    var c = _waterCells[mid];
                    if (((c.X + c.Y - rowOrigin) >> 1) < row) lo = mid+1;
                    else hi = mid;
                }
                return lo;
            }
            visible = visible[FirstRow(-2*size)..FirstRow(Height+2*size)];
        }
        foreach (var (x, y, _) in visible)
        {
            var tile = TileToScreen(x, y);
            var topX = tile.X + size;
            // 侧栏只覆盖右上方，下面仍是可见地图。海面和底层水格共用窗口边界。
            if (topX < -size || topX > Width + size)
                continue;
            var topY = tile.Y - (_weatherOverlay.WaterLevels is {} levels
                ? levels[y*_mapSize+x]*TileHeight*Zoom*.5f : GroundLift(x, y));
            if (topY < -1.5f * size || topY > Height + size * 0.5f)
                continue;
            if (!started) BeginWater();
            _oceanMesh.Cell(Renderer, _sea, x, y, topX, topY, size, _waterDepth[x, y], _shoreline?.Patch(x, y));
        }

        // Additional visible water below the sloping quay top uses the same wave batch.
        if(lab==null && _temperateView is { QuayCorners.Count:>0 } view)
            foreach(var corner in view.QuayCorners)
            {
                int x=corner.X,y=corner.Y;
                var (nextX,nextY)=Shoreline.QuayChannel(x,y,corner.Slant);
                if(_shoreline?.HasChannel(nextX,nextY)!=true || _shoreline.Patch(nextX,nextY)==null)continue;
                var tile=TileToScreen(x,y);
                float sx=tile.X+size,sy=tile.Y-corner.Level*size*.5f;
                if(sx< -size || sx>Width+size || sy< -size || sy>Height+size)continue;
                if(!started)BeginWater();
                _oceanMesh.Cell(Renderer,_sea,x,y,sx,sy,size,default,CliffSurface.Apron(corner.Slant),corner.Slant);
            }

        // 先完成本帧的裁剪再选细分档，跨区跳转首帧也受预算约束。
        lab?.Begin(Zoom, _cameraX, _cameraY);
        if (lab != null && _labWaterView.Count > 0)
        {
            PrepareOceanLight(lab);
            BeginWater();
            var origin = TileToScreen(WeatherLabMap.Center, WeatherLabMap.Center);
            _oceanMesh.BeginSurface(Renderer, _sea, new(origin.X,origin.Y), Zoom,
                LightingPhase, Width, Height, _weatherOverlay.ShowShafts);
            try
            {
                foreach (var (x,y,left,top) in _labWaterView)
                    _oceanMesh.Cell(Renderer, _sea, x, y, left, top, size, _waterDepth[x, y], _shoreline?.Patch(x, y));
                _oceanMesh.Flush(Renderer);
            }
            finally { if (lab.SinglePass) Renderer.EndLabSurface(); }
        }
        else if (started) _oceanMesh.Flush(Renderer);
        if (started)
        {
            if(_optical)_wildlife?.DrawWaterShadows();
            FinishWeatherOcean();
            _oceanMesh.DrawShoreSpray(Renderer,_sea);
        }

        void BeginWater()
        {
            _oceanMesh.DetailedBanks = TemperatePack.Fourth && _temperateView != null;
            _oceanMesh.SunStrength = UseSun?_sunDirect:0;
            _oceanMesh.ShoreSnow = _weatherOverlay.ShoreSnow;
            _oceanMesh.ShoreRain = _weatherOverlay.ShoreRain;
            _oceanMesh.Clouds = !_weatherOverlay.HasCloudMap || TerrainPreview || _theater.Extension.Equals(".lun",StringComparison.OrdinalIgnoreCase) ? null : _weatherOverlay;
            var inland=lab==null || _anyInlandInView ? _oceanMesh.ActiveFresh : null;
            bool onlyInland=inland!=null && (lab!=null ? _allInlandInView : inland.EntireMap);
            _oceanMesh.Begin(_sea, Zoom, _map is not null, Height, _labWaterView.Count,inland,onlyInland);
            if (lab==null && _oceanMesh.UsesSurface)
            {
                var tile=TileToScreen(0,0);
                _oceanMesh.BeginSurface(Renderer,_sea,new(tile.X,tile.Y),Zoom,LightingPhase,Width,Height,false);
            }
            started = true;
        }
    }
#endif

    /// <summary>单格地形模板：把菱形地块展开成一张 60×30 的贴图。</summary>
    private static Texture BakeSingleTile(TmpFile template, Palette palette)
    {
        var surface = new IsoTileSurface(template.BlockWidth, template.BlockHeight);
        surface.DrawTile(template, 0, 0, 0, 0, 0, palette);
        return Texture.FromPixels(surface.Width, surface.Height, surface.Pixels);
    }

    /// <summary>
    /// 按 [IsoMapPack5] 标记地形：水瓦片集算水域、崖壁集算岩地，菱形之外的四角也按岩地处理，
    /// 寻路与建造就不会跑出地图。标记只写逻辑，画面由 <see cref="BuildMapTerrainTexture"/> 负责。
    /// </summary>
    private void MarkMapTerrain(Ra2AssetLibrary library)
    {
#if NEX_BETA
        var catalog = GroundCatalog(_theater, library);
#else
        var catalog = _theater.LoadCatalog(library);
#endif
        var fallbackTheater = _map is not null && !TheaterProfile.IsSupported(_map.Theater);
        if (catalog is null && _theater.Name != "温带")
        {
            // 剧场素材缺失时退回温带，地图至少还能画出来
            _theater = TheaterProfile.FromMap("TEMPERATE");
#if NEX_BETA
            catalog = GroundCatalog(_theater, library);
#else
            catalog = _theater.LoadCatalog(library);
#endif
            fallbackTheater = true;
        }

        if (catalog is null || _map is null)
            throw new InvalidDataException($"NEX 地形包中缺少 {_theater.Name} 剧场定义");

        _mapTileCatalog = catalog;
        _mapCells = new bool[_mapSize * _mapSize];
        _tileLevel = new byte[_mapSize * _mapSize];
        _maxTileLevel = 0;
        _theaterFallback = fallbackTheater;
#if NEX_BETA
        _rampTypes = null;
        _mapRamps=[];
        // 布景早于地表烘焙，先备好共享地表和建造判定需要的坡形。
        var labSurface = _weatherLab ? new WeatherLabSurface(_labCorners, _earth, _map, _zoneCatalogs[ZoneDesert]) { Plateaus=_plateaus.ToArray(), CastOpacity=ObjectShadow } : null;
        _weatherOverlay.LabSurface = labSurface;
        var foundations = new FoundationKind[_tileLevel.Length];
        var pieces = !_weatherLab && !fallbackTheater ? new CliffRampTemplates() : null;
#endif

        // 先把整张方格网标成岩地：菱形之外没有瓦片，自然不可通行
        _world.FillTerrain(0, 0, _mapSize, _mapSize, TerrainType.Rock);

        foreach (var tile in _map.Tiles)
        {
            if (tile.X < 0 || tile.Y < 0 || tile.X >= _mapSize || tile.Y >= _mapSize)
                continue;

            _mapCells[tile.Y * _mapSize + tile.X] = true;

            // 原版高度等级：地图把台地、崖壁与斜坡都记在 Level 里，烘焙时按它上移半格/级；
            // 这里存一份同样的等级，单位、建筑与雾霾才能跟着地形一起起伏
            _tileLevel[tile.Y * _mapSize + tile.X] = tile.Level;
            if (tile.Level > _maxTileLevel)
                _maxTileLevel = tile.Level;

            // 退回别的剧场时瓦片号含义完全不同，水/崖壁的判定会整片误判，
            // 这时候一律按平地处理，至少不会把能盖房子的地方标成岩地
            var terrain = TerrainType.Clear;
            var zone = MixedGround ? TerrainZoneAt(tile.X,tile.Y) : ZoneTemperate;
            if (MixedGround) catalog = _zoneCatalogs[zone]!;
#if NEX_BETA
            if (_volcanic!=null) terrain=_volcanic.TerrainAt(tile.X,tile.Y);
            else
#endif
            if (!fallbackTheater && catalog.TryResolveTile(tile.TileIndex, out var setNumber, out var markVariant))
            {
                if (setNumber == catalog.WaterSet)
                    terrain = TerrainType.Water;
                else if (setNumber == catalog.CliffSet)
                    terrain = TerrainType.Rock;
#if NEX_BETA
                else if (!_weatherLab && (setNumber == catalog.PaveTile
                    || IsPavedTile(catalog.GetSet(setNumber)?.FileName, markVariant)))
                {
                    _pavedCells ??= new bool[_mapSize * _mapSize];
                    _pavedCells[tile.Y * _mapSize + tile.X] = true;
                }

                if (labSurface != null)
                    foundations[tile.Y * _mapSize + tile.X] = labSurface.FoundationAt(tile.X, tile.Y, zone == ZoneDesert);
                else if (terrain == TerrainType.Clear)
                {
                    var tmp = catalog.GetTileVariant(setNumber, markVariant, 0);
                    if(pieces!=null && tmp!=null && (setNumber==catalog.SlopeSetPieces || setNumber==catalog.SlopeSetPieces2))
                        pieces.Register(tmp,tile);
                    var image = tmp != null && tile.SubTileIndex < tmp.Images.Count
                        ? tmp.Images[tile.SubTileIndex] : null;
                    // 同一坡口模板同时包含可走的路面和不可走的侧壁。只认当前子格。
                    if (image is { IsEmpty:false, TerrainType:15 }
                        && (CliffTerrainRules.Active.IsCliffSet(catalog.GetSet(setNumber)?.FileName) || BridgeApproach.IsSupport(catalog.GetSet(setNumber)?.FileName)))
                        terrain = TerrainType.Rock;
                    byte ramp = image?.RampType ?? 0;
                    int cell = tile.Y * _mapSize + tile.X;
                    if (setNumber == catalog.RampBase || ramp != 0)
                        foundations[cell] = FoundationKind.Slope;
                    if (ramp != 0)
                    {
                        _rampTypes ??= new byte[_tileLevel.Length];
                        bool steep = ramp is >=13 and <=16;
                        if (steep ? CliffTerrainRules.Active.SteepSlopes : WeatherLabSlope.MaskForRamp(ramp)!=0)
                        {
                            _rampTypes[cell] = ramp;
                            _maxTileLevel = Math.Max(_maxTileLevel,tile.Level+(steep ? 2 : TerrainHeight.SlopeRise));
                        }
                    }
                }
#endif
            }

            _world.FillTerrain(tile.X, tile.Y, 1, 1, terrain);
        }

        // 把同一份高度表交给世界层：寻路与建造会按高差判断能不能走、能不能盖
#if NEX_BETA
        _world.SetTileLevels(_tileLevel, foundations);
        if(pieces!=null)_mapRamps=pieces.Resolve(_world);
#else
        _world.SetTileLevels(_tileLevel);
#endif
    }

    /// <summary>格坐标的地形高度等级。越界或缺少高度时按平地处理。</summary>
    private int TileLevelAtCell(int cellX, int cellY)
    {
        if (_tileLevel is null || cellX < 0 || cellY < 0 || cellX >= _mapSize || cellY >= _mapSize)
            return 0;

        return _tileLevel[cellY * _mapSize + cellX];
    }

    /// <summary>世界点所在格的地形高度等级（格心坐标直接落在自己的格子里）。</summary>
    private int TileLevelAt(float worldX, float worldY)
        => TileLevelAtCell((int)MathF.Floor(worldX), (int)MathF.Floor(worldY));

    /// <summary>
    /// 地面点要抬高的屏幕像素：等距投影里每升 1 级上移半格高，
    /// 与地形烘焙时 IsoTileSurface 的偏移完全一致，单位与地面标记才贴得住斜坡与台地。
    /// </summary>
    private float GroundLift(float worldX, float worldY)
        => GroundLevel(worldX, worldY) * TileHeight * Zoom / 2f;

#if NEX_BETA
    private WeatherLabSlope CellSurface(int x,int y)
    {
        if (_labCorners is { } h && _world.TerrainAt(x,y)!=TerrainType.Rock)
            return WeatherLabSlope.At(h,x,y);
        int z=TileLevelAtCell(x,y);
        int type=_rampTypes?[y*_mapSize+x] ?? 0;
        return type==0 ? new(z,z,z,z) : WeatherLabSlope.FromRamp(z,type);
    }
#endif

    private float GroundLevel(float worldX, float worldY)
    {
#if NEX_BETA
        if (_lunarGround != null) return _lunarGround.Level(worldX,worldY);
        if (worldX>=0 && worldY>=0 && worldX<_mapSize && worldY<_mapSize)
        {
            int x=(int)worldX, y=(int)worldY;
            return CellSurface(x,y).Height(worldX-x,worldY-y);
        }
#endif
        return TileLevelAt(worldX, worldY);
    }

    /// <summary>
    /// 建筑要抬高的屏幕像素：取占地范围内最高的那一格。
    /// 跨在斜坡或崖边上的楼以坡顶为基准，下缘才不会被埋进坡体里。
    /// </summary>
    private float StructureLift(int originX, int originY, int width, int height) =>
        StructureLevel(originX,originY,width,height) * TileHeight * Zoom / 2f;

    private int StructureLevel(int originX, int originY, int width, int height)
    {
        if (_tileLevel is null || _maxTileLevel <= 0)
            return 0;

        var level = 0;
        for (var y = originY; y < originY + height; y++)
        {
            for (var x = originX; x < originX + width; x++)
            {
                var cellLevel = TileLevelAtCell(x, y);
                if (cellLevel > level)
                    level = cellLevel;
            }
        }

        return level;
    }

#if NEX_BETA
    // 原版岸块里也画有半格海水。按本剧场水纹识别水色，保留岸上的沙石和原始调色板。
    private static Palette ShoreWaterPalette(TileSetCatalog catalog, Palette palette, out int[] counts)
    {
        counts = catalog.WaterHistogram();
        var colors = new (byte R, byte G, byte B)[255];
        for (var k = 1; k < 256; k++)
        {
            var (r, g, b) = palette.GetColor(k);
            colors[k - 1] = (r, g, b);
            // 沙滩与海水之间也有抖色过渡，按颜色距离渐变，避免漏出一串旧水色暗点。
            var nearest = 36 * 36;
            for (var i = 1; i < counts.Length; i++)
            {
                if (counts[i] < 2) continue;
                var (wr, wg, wb) = palette.GetColor(i);
                if (wb < wr || wb < wg) continue;
                var dr = r - wr;
                var dg = g - wg;
                var db = b - wb;
                nearest = Math.Min(nearest, dr * dr + dg * dg + db * db);
            }
            var mix = 1f - Math.Clamp((MathF.Sqrt(nearest) - 10f) / 26f, 0f, 1f);
            var luma = Math.Clamp((r + g + b) / 3 - 74, -28, 32);
            colors[k - 1] = ((byte)float.Lerp(r, 125 + 1.3f * luma, mix),
                (byte)float.Lerp(g, 144 + luma, mix), (byte)float.Lerp(b, 130 + luma, mix));
        }
        return palette.Remap(1, colors);
    }
#endif

    /// <summary>
    /// 原版地图的地形烘焙：按 [IsoMapPack5] 的记录顺序把每个瓦片画到对应格，
    /// 层级直接取记录里的 Level，崖壁的扩展区也会一并展开。
    /// 大地图（原版最大 150×150，画布接近 18000 像素）按比例缩小采样，避免超出纹理上限。
    /// </summary>
    private Texture BuildMapTerrainTexture(Ra2AssetLibrary library, Palette palette)
    {
#if NEX_BETA
        if (_volcanic!=null) return PrepareLavaGround(palette,_volcanic);
#endif
        var catalog = _mapTileCatalog
            ?? _theater.LoadCatalog(library)
            ?? throw new InvalidDataException($"NEX 地形包中缺少 {_theater.Name} 剧场定义");

        var canvasWidth = TerrainCanvasWidth;
        var canvasHeight = TerrainCanvasHeight;
        var maxDimension = Math.Max(canvasWidth, canvasHeight);
        var scale = maxDimension <= MaxTerrainTextureSize ? 1f : MaxTerrainTextureSize / (float)maxDimension;

        var surfaceWidth = Math.Max(1, (int)(canvasWidth * scale));
        var surfaceHeight = Math.Max(1, (int)(canvasHeight * scale));
#if !NEX_BETA
        var surface = new IsoTileSurface(surfaceWidth, surfaceHeight);
#else
        var shorePalette = ShoreWaterPalette(catalog, palette, out var waterColors);
        var waterLevels = _weatherOverlay.WaterLevels = _weatherLab ? null : WeatherSurfaceGrid.WaterProjection(_world);
        _shoreline = new Shoreline(_mapSize, waterLevels ?? _tileLevel!, waterColors);
        _weatherOverlay.Banks = !_weatherLab && TemperatePack.Fourth && _temperatePack!=null ? _shoreline : null;
        var labSurface = _weatherOverlay.LabSurface;
        if (MixedGround)
        {
            for (int i = 0; i < ZoneCount; i++)
                _groundViews[i] = _groundPacks[i]?.CreateView(_zonePalettes[i] ?? palette, _shoreline);
            foreach (var view in _groundViews)
                if (view != null) view.LabSurface = labSurface;
            _temperateView = _groundViews[ZoneTemperate];
            TemperateView.LinkZones(_groundViews[ZoneDesert], _temperateView, _groundViews[ZoneSnow],
                (InFrontier?FrontierMap.West:WeatherLabMap.West)*30+15,
                (InFrontier?FrontierMap.East:WeatherLabMap.East)*30-15);
        }
        else if(!_theaterFallback && catalog.Extension is ".urb" or ".ubn" &&
                Environment.GetEnvironmentVariable("NEX_URBAN_HD")!="0")
        {
            _temperateView=new TemperateView(palette,_shoreline,catalog.Extension==".ubn");
            Console.WriteLine($"Urban HD {catalog.Extension} | {GraphicsQuality.Active.Level}");
        }
        else if (!_theaterFallback && _launchMode!="lunar" && catalog.Extension==".lun" &&
            CliffArt.Begin(GraphicsQuality.Active,"lun") is {} lunarCliffs)
            _temperateView=new TemperateView(palette,_shoreline,false,lunarCliffs);
        else _temperateView = _temperatePack?.CreateView(palette, _shoreline);
        if(_temperateView!=null)_temperateView.MapRamps=_mapRamps;
        if (!MixedGround && _temperateView != null && _temperatePack != null && TemperatePack.Fourth
            && !_theaterFallback && catalog.Extension is (".tem" or ".sno" or ".des"))
            _temperateView.Geography=_matchLandscape ?? new SkirmishLandscape(_map!,_world,MatchArt);
        if (InFrontier) ConfigureFrontierGround();
        else if (RemasterSkirmish && _temperateView != null)
        {
            if (MatchArt.GroundStrength > 0) _temperateView.Landscape = _matchLandscape;
            if (MatchArt.Mountains)
                _temperateView.UseSkirmishMountains(MatchArt.Climate,MatchArt.MountainStrength,
                    MountainTerrain,_map!,MatchArt.PeakLimit,MatchArt.PeakWidth);
        }
        bool repairGround = _pendingMap is { Campaign:false, Volcano:null } &&
            ReferenceEquals(_pendingMap.Map,_map) && !MixedGround && !_theaterFallback &&
            catalog.Extension is ".tem" or ".sno" or ".des" or ".urb" or ".ubn";
        if (_temperateView!=null) _temperateView.RepairGround=repairGround;
        var beaches = new List<MapTileEntry>();
        var ground = new List<IsoTileSurface.TileDraw>(_earth==null ? _map!.Tiles.Count : 0);
        var baseCliffs = labSurface != null && CliffTerrainRules.Active.PreserveBase
            ? new List<IsoTileSurface.TileDraw>() : null;
        var soil = _launchMode == "lunar" && _theater == TheaterProfile.Lunar && scale == 1f
            ? new LunarSoil(TerrainAnchorX+30,TerrainAnchorY+_mapSize*15) : null;
#endif

        foreach (var original in _map!.Tiles)
        {
            var tile = original;
            if (tile.X < 0 || tile.Y < 0 || tile.X >= _mapSize || tile.Y >= _mapSize)
                continue;
#if NEX_BETA
            // 只更正渲染副本，保留原地图和寻路、建造的高度。
            if (waterLevels != null && waterLevels[tile.Y*_mapSize+tile.X] != tile.Level)
                tile = new MapTileEntry { X=tile.X,Y=tile.Y,Level=waterLevels[tile.Y*_mapSize+tile.X],
                    TileIndex=tile.TileIndex,SubTileIndex=tile.SubTileIndex,IceGrowth=tile.IceGrowth };
#endif

            var (nativeX, nativeY) = TerrainCanvasPosition(tile.X, tile.Y);
#if NEX_BETA
            int zone = TerrainZoneAt(tile.X,tile.Y);
            var pack = MixedGround ? _groundPacks[zone] : _temperatePack;
            // 世界地形按像素混合三个剧场，整块使用同一个高清缓存。
            var view = MixedGround && _earth==null ? _groundViews[zone] : _temperateView;
            if (_earth!=null && _world.TerrainAt(tile.X,tile.Y)==TerrainType.Water &&
                WaterNeighborMask(tile.X,tile.Y)==15) continue;
            if (MixedGround)
            {
                catalog = _zoneCatalogs[zone]!;
                palette = _zonePalettes[zone]!;
            }
#endif
            var resolved = catalog.TryResolveTile(tile.TileIndex, out var setNumber, out var indexInSet);
            var tmp = resolved ? catalog.GetTileVariant(setNumber, indexInSet, 0) : null;

            if (tmp is null || tile.SubTileIndex >= tmp.Images.Count
#if NEX_BETA
                || (repairGround && tmp.Images[tile.SubTileIndex].IsEmpty)
#endif
                )
            {
                // 退回别的剧场时瓦片号对不上，缺图或没这号子块的格用平地补上，避免整片黑块
#if NEX_BETA
                if (catalog.ClearTile >= 0
#else
                if (_theaterFallback && catalog.ClearTile >= 0
#endif
                    && catalog.GetTileVariant(catalog.ClearTile, 0, 0) is { } fill)
                {
#if NEX_BETA
                    view?.Register("clear",fill,new MapTileEntry { X=tile.X,Y=tile.Y,Level=tile.Level });
                    ground.Add(new(fill, 0, nativeX, nativeY, tile.X + tile.Y, tile.Level, palette));
#else
                    surface.DrawTile(fill, 0, nativeX, nativeY,
                        tile.X + tile.Y, tile.Level, palette, scale);
#endif
                }

                continue;
            }

#if NEX_BETA
            // 地形随机化：同号瓦片往往带多张可互换的变体图（a..z 后缀），
            // 原来一律取第 0 张，整片草地就成了同一张图按格平铺，网格感很重。
            // 这里按「模板原点」做确定性散列挑图：同一格每帧都是同一张，
            // 相邻格却各不相同；多格模板的所有子块也取同一张变体，图案不会拼错。
            if (setNumber != catalog.WaterSet && IsInterchangeableGround(tmp))
            {
                var originX = tile.X - tile.SubTileIndex % tmp.Width;
                var originY = tile.Y - tile.SubTileIndex / tmp.Width;
                if (catalog.GetTileRandom(setNumber, indexInSet, originX, originY) is { } pick
                    && tile.SubTileIndex < pick.Images.Count
                    && IsInterchangeableGround(pick))
                {
                    tmp = pick;
                }
            }
#endif

            var tilePalette = palette;
#if NEX_BETA
            ushort shoreOwner=0;
            if (setNumber == catalog.ShorePieces || setNumber == catalog.WaterSet)
                tilePalette = MixedGround ? palette : shorePalette;
            if (setNumber == catalog.ShorePieces && !_theaterFallback && _theater != TheaterProfile.Lunar
                && (tmp.Images[tile.SubTileIndex].IsFlatGround ||
                    (_theater == TheaterProfile.Snow &&
                    tmp.Images[tile.SubTileIndex] is { IsEmpty:false, Height:0, RampType:0 })))
            {
                _shoreline.Register(tile, tmp.Images[tile.SubTileIndex]);
                if(repairGround) shoreOwner=Shoreline.Owner(tile.X,tile.Y);
                beaches.Add(tile);
            }
            if (MixedGround && setNumber != catalog.WaterSet && tile.Level == 0 &&
                (WaterNeighborMask(tile.X, tile.Y) != 0 ||
                 _world.TerrainAt(tile.X-1, tile.Y-1) == TerrainType.Water ||
                 _world.TerrainAt(tile.X+1, tile.Y-1) == TerrainType.Water ||
                 _world.TerrainAt(tile.X-1, tile.Y+1) == TerrainType.Water ||
                 _world.TerrainAt(tile.X+1, tile.Y+1) == TerrainType.Water))
            {
                _shoreline.RegisterBank(tile.X, tile.Y);
                beaches.Add(tile);
            }
            // 岩脚、桥头和码头的一部分水画在陆地模板里。先按原始调色板取水域，
            // 让标准和高清画面共用同一片水面，不依赖高清材质包。
            var family = catalog.GetSet(setNumber)?.FileName.ToLowerInvariant() ?? "";
            if(family.StartsWith('m') && view?.UseCliffTemplate(family)==true)
                (family,tmp)=CliffKit.DisplayTemplate(catalog,family,indexInSet,tmp);
            soil?.Register(family, nativeX, nativeY, tile.Level, tile.SubTileIndex, tmp.Width, tmp.Height);
            if (!MixedGround && !_theaterFallback && _theater != TheaterProfile.Lunar
                && setNumber != catalog.ShorePieces && setNumber != catalog.WaterSet)
                _shoreline.RegisterInset(tile, tmp.Images[tile.SubTileIndex], family, _world);
            // 同一模板提供 BC7 颜色、岸线分类与高清材质控制。
            if(InFrontier && _labCorners is {} relief && BridgeApproach.IsSupport(family) &&
               tmp.Images[tile.SubTileIndex].TerrainType==15)
            {
                // Back the vertical parts with the same continuous embankment as the adjoining bank.
                var slope=WeatherLabSlope.At(relief,tile.X,tile.Y);
                int ramp=WeatherLabSlope.Templates[slope.Mask];
                if(catalog.GetTileVariant(ramp>0?catalog.RampBase:catalog.ClearTile,Math.Max(0,ramp-1),0) is {} backing)
                {
                    view?.Register(ramp>0?"slope":"clear",backing,new MapTileEntry { X=tile.X,Y=tile.Y,Level=(byte)slope.Level });
                    ground.Add(new(backing,0,nativeX,nativeY,tile.X+tile.Y-1,slope.Level,palette));
                }
            }
            view?.Register(family,tmp,tile,indexInSet);
            if(InFrontier && family is "proad" or "p_end" or "prslpe")
            {
                // Adjacent TMP subtiles overlap. Keep the full road in both climate caches at a seam.
                for(int offset=-2;offset<=2;offset++)
                {
                    int neighbor=TerrainZoneAt(tile.X+offset,tile.Y);
                    if(zone==neighbor || _groundViews[neighbor] is not {} other || _zoneCatalogs[neighbor] is not {} cat)continue;
                    int start=cat.FindFamily(family,indexInSet+1);
                    if(start>=0 && cat.TryResolveTile(start+indexInSet,out int set,out int part) &&
                       cat.GetTileVariant(set,part,0) is {} road && tile.SubTileIndex<road.Images.Count)
                        other.Register(family,road,tile,indexInSet);
                    break;
                }
            }
            if (pack != null) tilePalette = palette;
            else if(view?.UseCliffTemplate(family)==true && family.StartsWith("wclif",StringComparison.Ordinal))
                tilePalette=shorePalette;
            if (_earth==null)
                ground.Add(new(tmp, tile.SubTileIndex, nativeX, nativeY, tile.X + tile.Y, tile.Level, tilePalette, shoreOwner));
            if (baseCliffs != null && setNumber == catalog.CliffSet)
                baseCliffs.Add(new(tmp, tile.SubTileIndex, nativeX, nativeY,
                    tile.X + tile.Y - (_earth==null ? 0 : 2*EarthMap.Center), tile.Level, tilePalette));
#else
            surface.DrawTile(tmp, tile.SubTileIndex,
                nativeX, nativeY,
                tile.X + tile.Y, tile.Level, tilePalette, scale);
#endif
        }

#if NEX_BETA
        SurfaceWindow window;
        if (_earth==null)
            window = SurfaceWindow.Fit(ground,scale,surfaceWidth,surfaceHeight);
        else
        {
            int x=(int)((TerrainAnchorX-EarthMap.Center*30)*scale);
            int y=(int)((TerrainAnchorY+EarthMap.Center*15)*scale);
            window=SurfaceWindow.Clip(x,y,x+(int)(EarthMap.Size*60*scale)+2,
                y+(int)(EarthMap.Size*30*scale)+2,surfaceWidth,surfaceHeight);
        }
        _baseOffsetX=window.X;
        _baseOffsetY=window.Y;
        var surface = new IsoTileSurface(window.Width,window.Height) { OffsetX=window.X, OffsetY=window.Y };
        if (_earth==null)
        {
            surface.DrawTiles(ground,scale);
            if(repairGround) TerrainGaps.Repair(surface,scale,TerrainAnchorX+TileWidth/2,
                TerrainAnchorY+TileHeight/2,catalog,palette,_temperateView);
        }
        else
        {
            // 只填充有效矩形。远洋不注册高清瓦片，水面仍由 OceanMesh 按视野绘制。
            int x0=(int)((TerrainAnchorX-EarthMap.Center*30)*scale);
            int y0=(int)((TerrainAnchorY+EarthMap.Center*15)*scale);
            int x1=x0+(int)(EarthMap.Size*60*scale)+2,y1=y0+(int)(EarthMap.Size*30*scale)+2;
            for(int row=y0;row<y1;row++)
                for(int col=x0;col<x1;col++)
                {
                    int k=((row-surface.OffsetY)*surface.Width+col-surface.OffsetX)*4;
                    surface.Pixels[k]=32; surface.Pixels[k+1]=64;
                    surface.Pixels[k+2]=83; surface.Pixels[k+3]=255;
                }
        }
        labSurface?.PaintBase(surface, scale, TerrainAnchorX + TileWidth/2, TerrainAnchorY + TileHeight/2,
            _temperateView?.Zones, _map.Tiles);
        // 混色只覆盖连续地表。使用原有深度和子格绘制顺序恢复墙面及 TMP 扩展区。
        if (baseCliffs is { Count: >0 }) surface.DrawTiles(baseCliffs, scale);
        _shoreline.ClipInsets(surface, TerrainAnchorX, TerrainAnchorY, scale);
        _shoreline.Build(_world);
        foreach (var tile in beaches)
        {
            var (sx, sy) = TerrainCanvasPosition(tile.X, tile.Y);
            _shoreline.Bake(surface, tile.X, tile.Y, sx, sy - tile.Level * TileHeight / 2,
                scale, _zoneTheaters[TerrainZoneAt(tile.X,tile.Y)] == TheaterProfile.Snow);
        }
#endif
        // 地图的树、矿、路灯和中立建筑不在 [IsoMapPack5] 里，
        // 按 [Terrain] / [Structures] 叠到同一张地形图上，作为静态景物
#if NEX_BETA
        if (InFrontier) BakeFrontierCity(surface,scale);
#endif
        if (!MixedGround) BakeMapScenery(surface, library, palette, scale);
#if NEX_BETA
        UrbanDecks(surface,scale);
        PlaceBridgeHuts(surface,scale,library);
#endif

        // 原版地图保留自己的水面底图，水格仅用于浪面叠加，按原图高度投影。
#if NEX_BETA
        var waterCells = new List<(int X, int Y, int Zone)>();
        if (!MixedGround)
        {
            foreach (var cell in _shoreline.Insets)
                waterCells.Add((cell.X,cell.Y,0));
            foreach (var tile in beaches)
                if (_shoreline.Patch(tile.X, tile.Y) != null)
                    waterCells.Add((tile.X, tile.Y, 0));
        }
        bool clipCity=CityWater && (CanMapInland() || MapPonds);
        foreach (var tile in _map.Tiles)
        {
            if (_world.TerrainAt(tile.X, tile.Y) != TerrainType.Water)
            {
                if (MixedGround && _shoreline.IsBeach(tile.X,tile.Y) && _shoreline.Patch(tile.X,tile.Y) != null)
                    waterCells.Add((tile.X,tile.Y,0));
                continue;
            }
            if (clipCity || _temperateView?.IsUrban == true)
                _shoreline.ClipWater(surface,TerrainAnchorX,TerrainAnchorY,scale,tile.X,tile.Y,
                    clipCity ? tile.Level : null);
            waterCells.Add((tile.X, tile.Y, 0));
            if (MixedGround)
            {
                var (sx, sy) = TerrainCanvasPosition(tile.X, tile.Y);
                _shoreline.Bake(surface, tile.X, tile.Y, sx, sy, scale, _zoneTheaters[TerrainZoneAt(tile.X,tile.Y)] == TheaterProfile.Snow);
            }
        }
        _waterCells = waterCells.ToArray();
#else
        _waterCells = Array.Empty<(int X, int Y, int Zone)>();
#endif

        // 地形掩码按原生画布尺寸索引，缩小烘焙时不再生成；弹坑只在沙盘里程序化生成
        _mapMask = null;
        _terrainScale = scale;
#if NEX_BETA
        if (soil != null) BakeLunar(soil,surface);
#endif

        return Texture.FromPixels(surface.Width, surface.Height, surface.Pixels);
    }

#if NEX_BETA
    /// <summary>
    /// 整张模板都是同一高度的纯平面地块：只有这种瓦片换用同号变体图才不会错位，
    /// 斜坡、崖壁、悬挑和水面动画帧一律保持原图。
    /// </summary>
    private static bool IsInterchangeableGround(TmpFile tmp)
    {
        if (tmp.Images.Count == 0)
            return false;

        foreach (var image in tmp.Images)
        {
            if (!image.IsFlatGround)
                return false;
        }

        return true;
    }
#endif

    /// <summary>
    /// 仅把平面素材烘入地形，树木、路灯和中立建筑保留为独立景物。
    /// 这些对象不参与寻路与战斗，只负责还原地图原貌。
    /// </summary>
    private void BakeMapScenery(IsoTileSurface surface, Ra2AssetLibrary library, Palette palette, float scale)
    {
        if (_map is null)
            return;

        ReleaseScenery();
        MapIni? artIni = null;
        try
        {
            var artData =
#if NEX_BETA
                library.Media.Read("artmd.ini") ??
#endif
                library.ReadFile("artmd.ini") ?? library.ReadFile("art.ini");
            if (artData is not null)
                artIni = MapIni.Parse(artData);
        }
        catch
        {
            artIni = null;
        }

        var cache = new Dictionary<string, (int Width, int Height, byte[] Pixels)?>(StringComparer.OrdinalIgnoreCase);
#if NEX_BETA
        var v1Scenery = new Dictionary<(string,string),(DecodedImage Body,DecodedImage Shadow)>();
#endif
        var items = new List<(int X, int Y, int Depth, string Type, bool Building)>();

        // 建筑 SHP（含地图上的中立民用楼）用的是剧场单位调色板 unittem/unitsno/uniturb；
        // 地形调色板 isotem 等在同一批索引上是另一组颜色，拿它去解建筑会解出
        // 大片绿色噪点和品红描边，楼体看上去就像缺了半边。树、路灯、矿这些叠加物仍走地形调色板
        var buildingPalette = library.LoadPalette(_theater.UnitPalette)
            ?? library.LoadPalette("unittem.pal")
            ?? palette;

#if NEX_BETA
        // 早期 CITY 系列公寓使用独立城市色表。单位色表在这些索引上预留了品红色。
        var cityPalette = library.LoadPalette("city" + _theater.Extension[1..] + ".pal")
            ?? library.LoadPalette("citytem.pal") ?? palette;
#endif
        foreach (var overlay in _map.Overlays)
        {
#if NEX_BETA
            if(overlay.RuntimeData!=null)continue;
#endif
            items.Add((overlay.X, overlay.Y, overlay.X + overlay.Y, overlay.Name, false));
        }

        foreach (var structure in _map.Structures)
        {
            var neutral = MapScenario.IsNeutralOwner(structure.Owner, _playerFaction);
            var known = MapScenario.TryGetBuildingType(structure.Type, out _);

            // 参与逻辑的建筑由结构渲染器自己画，这里只补中立的和引擎没有类型的
#if NEX_BETA
            if (_campaign!=null ? _campaign.Opening.Placed(structure) : !neutral && known)
#else
            if (!neutral && known)
#endif
                continue;

#if NEX_BETA
            string type=structure.Type;
            if(type.Equals(BridgeHutType,StringComparison.OrdinalIgnoreCase) && LinkedHut(structure.X,structure.Y))continue;
            if(type.Length==8 && type.StartsWith("CAPOWR",StringComparison.OrdinalIgnoreCase) &&
                (type[6]=='0' && type[7] is >= '1' and <= '8' || type[6]=='A' && type[7] is >= 'A' and <= 'D' ||
                 type[6]=='T' && type[7] is >= 'A' and <= 'F') &&
                Environment.GetEnvironmentVariable("NEX_CIVIC_HD")!="0")
                type="CAPOWR";
            items.Add((structure.X,structure.Y,structure.X+structure.Y,type,true));
#else
            items.Add((structure.X, structure.Y, structure.X + structure.Y, structure.Type, true));
#endif
        }

#if NEX_BETA
        if (_launchMode=="citygallery")GalleryItems(items);
        var civic=PrepareCivic(System.Linq.Enumerable.Select(
            System.Linq.Enumerable.Where(items,i=>i.Building),i=>i.Type));
#endif
        if (items.Count == 0)
            return;

        // 等距投影按 X+Y 从远到近叠，后画的景物盖住前面的
        items.Sort(static (a, b) => a.Depth.CompareTo(b.Depth));

        foreach (var item in items)
        {
            if (item.X < 0 || item.Y < 0 || item.X >= _mapSize || item.Y >= _mapSize)
                continue;

#if NEX_BETA
            if (!item.Building && SkipBeachObject(item.Type, item.X, item.Y)) continue;
            if (!item.Building && QueueMapArt(item.Type, item.X, item.Y)) continue;
            if (item.Building && civic.TryGetValue(item.Type,out var sprite))
            {
                AddCivic(surface,scale,item.Type,item.X,item.Y,sprite);
                continue;
            }
            if (item.Building && BakeV1Scenery(surface,item.Type,item.X,item.Y,scale,v1Scenery)) continue;
#endif
            // 树、灌木这类景物在原版里按剧场扩展名命名（tree10.tem / tree10.sno），
            // 之前只按 .shp 找，找不到就整天跳过，地图上的植被便成片消失
            if (!TryResolveSceneryShp(library, artIni, item.Type, item.Building, out var shpName))
                continue;

            // 建筑与叠加物用两套不同的调色板，缓存键要分开
            var cacheKey = (item.Building ? "B|" : "T|") + shpName;
            if (!cache.TryGetValue(cacheKey, out var decoded))
            {
                var colors = item.Building ? buildingPalette : palette;
#if NEX_BETA
                if (item.Building && item.Type.StartsWith("CITY",StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(item.Type.AsSpan(4),out _))
                    colors = cityPalette;
#endif
                decoded = LoadSceneryFrame(library, colors, shpName);
                cache[cacheKey] = decoded;
            }

            if (decoded is null)
                continue;

            var (canvasWidth, canvasHeight, rgba) = decoded.Value;
            var (cornerX, cornerY) = TerrainCanvasPosition(item.X, item.Y);

            int destX;
            int destY;
            if (item.Building)
            {
                // 建筑以占地菱形最下端为基准：画布水平居中、底部再留一点地面余量
                destX = cornerX + TileWidth / 2 - canvasWidth / 2;
                destY = cornerY + TileHeight - canvasHeight + SceneryGroundInset;
            }
            else
            {
                // 矿、树、路灯的 SHP 画布本身就是一格大小，左上角对齐格子即可
                destX = cornerX;
                destY = cornerY;
            }

            if (item.Building || IsStandingProp(item.Type))
            {
                AddScenery(item.Type, item.X, item.Y, destX, destY, canvasWidth, canvasHeight, rgba);
                continue;
            }
            surface.BlendSprite(rgba, canvasWidth, canvasHeight, destX, destY, scale);
#if NEX_BETA
            // 河湾样板按原样只展示地表，常规海岸视图与对局保留树木、道路和建筑。
            if (_launchMode != "riverbank")
                _temperateView?.Scenery(rgba,canvasWidth,canvasHeight,
                    destX-TerrainAnchorX-30,destY-TerrainAnchorY-15,
                    !item.Building && (item.Type.StartsWith("TREE",StringComparison.OrdinalIgnoreCase) ||
                        item.Type.StartsWith("TROCK",StringComparison.OrdinalIgnoreCase)));
#endif
        }
    }

    /// <summary>
    /// 景物素材的候选文件名。树、灌木、石头这些叠加物在原版里按剧场扩展名命名
    /// （tree10.tem / tree10.sno / tree10.urb），内容仍是 SHP，所以先试扩展名版本；
    /// 建筑则先查 art.ini 的 Image，再按 NewTheater 规则换文件名里的剧场字母。
    /// </summary>
    private IEnumerable<string> SceneryCandidates(string stem, string type, bool building)
    {
        if (!building)
        {
            yield return stem + _theater.Extension;
            yield return stem + ".tem";
        }

        yield return stem + ".shp";

        if (stem.Length > 1)
        {
            // 新剧场建筑把第二字母换成剧场字母（ga → gs/gu）
            var chars = stem.ToCharArray();
            chars[1] = _theater.ArtLetter;
            yield return new string(chars) + ".shp";

            // 树木等叠加物常用首字母区分剧场（TREE14 → STREE14）
            if (!building)
            {
                chars = stem.ToCharArray();
                chars[0] = _theater.ArtLetter;
                yield return new string(chars) + ".shp";
                yield return new string(chars) + _theater.Extension;
            }
        }

        if (!string.Equals(stem, type, StringComparison.OrdinalIgnoreCase))
        {
            yield return type + ".shp";
            if (!building)
                yield return type + _theater.Extension;
        }
    }

    private bool TryResolveSceneryShp(Ra2AssetLibrary library, MapIni? artIni, string type, bool building,
        out string shpName)
    {
        var stem = type;
        if (building && artIni?.Get(type) is { } section)
        {
            var image = section.Read("Image");
            if (!string.IsNullOrWhiteSpace(image))
                stem = image.Trim();
        }

#if NEX_BETA
        if (building && _mediaRules is {} rules)
        {
            stem=MediaRules.Field(rules.Rules.GetSection(type),"Image") ?? stem;
            stem=MediaRules.Field(rules.Art.GetSection(stem),"Image") ?? stem;
        }
#endif
        foreach (var candidate in SceneryCandidates(stem, type, building))
        {
            if (library.Contains(candidate))
            {
                shpName = candidate;
                return true;
            }
        }

        shpName = string.Empty;
        return false;
    }

    /// <summary>解码景物 SHP 的第一帧；找不到文件或解析失败时返回 null。</summary>
    private static (int Width, int Height, byte[] Pixels)? LoadSceneryFrame(Ra2AssetLibrary library,
        Palette palette, string shpName)
    {
        try
        {
            var data = library.ReadFile(shpName);
            if (data is null)
                return null;

            var shp = ShpFile.Parse(data);
            if (shp.Frames.Count == 0)
                return null;

            var frame = shp.Frames[0];
            var rgba = palette.Blit(frame.Pixels, frame.Width, frame.Height,
                shp.CanvasWidth, shp.CanvasHeight, frame.X, frame.Y);
            return (shp.CanvasWidth, shp.CanvasHeight, rgba);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 载入时把整张地图烘成一张大纹理：草地逐格按瓦片集的变体拼贴，
    /// 水面先铺静止帧（动画帧运行时覆盖），岩地再叠上崖块。
    /// 综合试验场的三块地形各用各自的瓦片表、调色板与水面贴图。
    /// </summary>
    private Texture BuildTerrainTexture(Ra2AssetLibrary library, Palette palette)
    {
        // 水面底色用 water09 的静止帧，运行时再由 water09~water13 的动画帧逐格覆盖；
        // 缺某种剧场的这帧水纹时退回温带那帧
        var waterTemplates = new TmpFile?[ZoneCount];
        for (var zone = 0; zone < ZoneCount; zone++)
        {
            if (_zoneCatalogs[zone] is null)
                throw new InvalidDataException(
                    $"ra2.mix 中找不到 {_zoneTheaters[zone].IniName}（{_zoneTheaters[zone].Name}剧场）");

            var zoneWaterName = $"water09{_zoneTheaters[zone].Extension}";
            waterTemplates[zone] = library.LoadTmp(zoneWaterName)
                ?? library.LoadTmp($"water09{_theater.Extension}")
                ?? throw new InvalidDataException($"ra2.mix 中找不到 {zoneWaterName}");
        }

        var surface = new IsoTileSurface(TerrainCanvasWidth, TerrainCanvasHeight);
#if NEX_BETA
        var banks = new List<(int X, int Y, int Zone)>();
        _shoreline = new Shoreline(_mapSize, new byte[_mapSize * _mapSize], Array.Empty<int>());
        for (int zone = 0; zone < ZoneCount; zone++)
            _groundViews[zone] = _groundPacks[zone]?.CreateView(_zonePalettes[zone] ?? palette, _shoreline);
        _temperateView = _groundViews[ZoneTemperate];
        if (_weatherLab)
            TemperateView.LinkZones(_groundViews[ZoneDesert],_temperateView,_groundViews[ZoneSnow],
                WeatherLabDesertEdge*30+15,WeatherLabSnowEdge*30-15);
#endif
        var waterCells = new List<(int X, int Y, int Zone)>();

        for (var ty = 0; ty < _mapSize; ty++)
        {
            for (var tx = 0; tx < _mapSize; tx++)
            {
                var (sx, sy) = TerrainCanvasPosition(tx, ty);
                var depth = tx + ty;
                var zone = TerrainZoneAt(tx, ty);
                var catalog = _zoneCatalogs[zone]!;
                var zonePalette = _zonePalettes[zone] ?? palette;

                if (_world.TerrainAt(tx, ty) == TerrainType.Water)
                {
                    var water = waterTemplates[zone]!;
#if NEX_BETA
                    if (_groundPacks[zone] != null)
                    {
                        water = catalog.GetTileVariant(catalog.WaterSet, 8, 0) ?? water;
                        _groundViews[zone]?.Register("water", water, new MapTileEntry { X = (short)tx, Y = (short)ty });
                    }
#endif
                    surface.DrawTile(water, 0, sx, sy, depth, 0, zonePalette);
                    waterCells.Add((tx, ty, zone));
#if NEX_BETA
                    // 雪岸沿用雪地调色板里的浅水带，避免露出暖色湿沙。
                    if (_zoneTheaters[zone] == TheaterProfile.Snow && _groundViews[zone] == null)
#endif
                    {
                        var landMask = LandNeighborMask(tx, ty);
                        if (landMask != 0)
                            BakeShoreBand(tx, ty, sx, sy, landMask, zone);
                    }
                    continue;
                }

                // 岩地先用草地打底：崖块的菱形之间留有缝，缝隙里露出的是脚下草地而不是画布底色
#if NEX_BETA
                // 沙盘草地也按坐标散列挑变体，避免固定的 4×4 晶格留下可辨认的重复图案
                if (catalog.GetTileRandom(catalog.ClearTile, 0, tx, ty) is { } clear)
#else
                if (catalog.GetTile(catalog.ClearTile, 0, tx, ty) is { } clear)
#endif
                {
#if NEX_BETA
                    if (_groundPacks[zone] != null)
                    {
                        _groundViews[zone]?.Register("clear", clear, new MapTileEntry { X = (short)tx, Y = (short)ty });
                    }
#endif
                    surface.DrawTile(clear, 0, sx, sy, depth, 0, zonePalette);
                }

                // 临水的草地朝水的那几条边铺沙滩带，水和陆之间不再是一条直接切开的硬线
                if (_world.TerrainAt(tx, ty) is TerrainType.Clear or TerrainType.Decoration)
                {
                    var waterMask = WaterNeighborMask(tx, ty);
#if NEX_BETA
                    if (_zoneTheaters[zone] == TheaterProfile.Snow && _groundViews[zone] == null)
                    {
                        if (waterMask != 0)
                            PaintShoreBand(surface, 0, 0, sx, sy, waterMask,
                                _zoneTheaters[zone].BeachShades, BeachBand, false);
                        continue;
                    }
                    // 一并覆盖对角邻格，水湾转角的样条与两条岸边相接。
                    if (waterMask != 0 || _world.TerrainAt(tx-1, ty-1) == TerrainType.Water
                        || _world.TerrainAt(tx+1, ty-1) == TerrainType.Water
                        || _world.TerrainAt(tx-1, ty+1) == TerrainType.Water
                        || _world.TerrainAt(tx+1, ty+1) == TerrainType.Water)
                    {
                        _shoreline.RegisterBank(tx, ty);
                        banks.Add((tx, ty, zone));
                    }
#else
                    if (waterMask != 0)
                        PaintShoreBand(surface, 0, 0, sx, sy, waterMask,
                            _zoneTheaters[zone].BeachShades, BeachBand, false);
#endif
                }
            }
        }

#if NEX_BETA
        _shoreline.Build(_world);
        foreach (var bank in banks)
            if (_shoreline.Patch(bank.X, bank.Y) != null) waterCells.Add(bank);
        // 潮线两侧都要铺湿砂，退潮时才不会在雪地或沙漠露出旧的蓝色水格边缘。
        foreach (var (x, y, zone) in waterCells)
        {
            var (sx, sy) = TerrainCanvasPosition(x, y);
            _shoreline.Bake(surface, x, y, sx, sy, 1f, _zoneTheaters[zone] == TheaterProfile.Snow);
        }
#endif
        // 岩地：按 2×2 分块，四格全是岩地才放一个崖块模板，块与块之间换用不同模板
        var blockIndex = 0;
        for (var by = 0; by + 1 < _mapSize; by += 2)
        {
            for (var bx = 0; bx + 1 < _mapSize; bx += 2)
            {
                if (!IsRockBlock(bx, by))
                    continue;

                var zone = TerrainZoneAt(bx, by);
                var catalog = _zoneCatalogs[zone];
                if (catalog is null)
                    continue;

                var piece = RockPieces[blockIndex++ % RockPieces.Length];
                var cliff = catalog.GetTileVariant(catalog.CliffSet, piece, 0);
                if (cliff is null)
                    continue;

                var cliffPalette = _zonePalettes[zone] ?? palette;

                for (var image = 0; image < cliff.Images.Count; image++)
                {
                    var cellX = bx + image % cliff.Width;
                    var cellY = by + image / cliff.Width;
                    var (sx, sy) = TerrainCanvasPosition(cellX, cellY);

                    var art = cliff;
#if NEX_BETA
                    // 沙盘从零级起放置，只有上沿升四级。逻辑和两层画面共用子格高度。
                    byte level = TerrainHeight.CliffLevel(0, cliff.Images[image].Height != 0);
                    _tileLevel ??= new byte[_mapSize * _mapSize];
                    _tileLevel[cellY * _mapSize + cellX] = level;
                    _maxTileLevel = Math.Max(_maxTileLevel, level);
                    if (_groundPacks[zone] != null)
                    {
                        _groundViews[zone]?.Register("cliff", cliff, new MapTileEntry
                            { X = (short)cellX, Y = (short)cellY, SubTileIndex = (byte)image, Level = level });
                    }
#else
                    const byte level = 1;
#endif
                    surface.DrawTile(art, image, sx, sy, cellX + cellY, level, cliffPalette);
                }
            }
        }

#if NEX_BETA
        _world.SetTileLevels(_tileLevel);
#endif
        _waterCells = waterCells.ToArray();

        // 装饰物最后叠：树与石头压在所有地形瓦片之上，阴影不会盖到水面上
        CollectDecorations();

        // 地图轮廓掩码：弹坑与焦痕运行时才生成，靠它把伸出地图边界的部分剪掉
        _mapMask = new byte[surface.Width * surface.Height];
        for (var i = 0; i < _mapMask.Length; i++)
            _mapMask[i] = surface.Pixels[i * 4 + 3];

        _terrainScale = 1f;
#if NEX_BETA
        _baseOffsetX = _baseOffsetY = 0;
#endif
        return Texture.FromPixels(surface.Width, surface.Height, surface.Pixels);
    }

    /// <summary>
    /// 载入各块地形的装饰素材（tree01~30 / trock01~05）。
    /// 每块都是两帧：0 为本体，1 为阴影。阴影帧在原版调色板下偏青，
    /// 这里统一压成半透明黑，混进草地后才像真的投影。
    /// 沙漠只取原版 .des 里的仙人掌（树号 28~30），雪地取覆雪的 .sno 树木。
    /// </summary>
    private void LoadDecorations(Ra2AssetLibrary library)
    {
        var cache = new Dictionary<string, (List<DecorationSprite> Trees, List<DecorationSprite> Rocks)>();

        for (var zone = 0; zone < ZoneCount; zone++)
        {
            var profile = _zoneTheaters[zone];
            if (!cache.TryGetValue(profile.Extension, out var sprites))
            {
                sprites = (new List<DecorationSprite>(), new List<DecorationSprite>());
                var palette = _zonePalettes[zone]
                    ?? throw new InvalidDataException($"ra2.mix 中找不到 {profile.IsoPalette}");

                foreach (var index in DecorationTreeIndices(profile))
                    TryAddDecoration(library, palette, $"tree{index:D2}{profile.Extension}", sprites.Trees);

                for (var i = 1; i <= 5; i++)
                    TryAddDecoration(library, palette, $"trock{i:D2}{profile.Extension}", sprites.Rocks);
#if NEX_BETA
                // 新增编号没有原版 SHP。仅扩充已经具备岩石的剧场，保留旧地图占格。
                if (_naturalField && sprites.Rocks.Count > 0)
                    for (int id = 6; id <= _landscape.RockVariants; id++)
                        if (FieldDecoration($"TROCK{id:D2}", profile.Extension) is { } stone)
                            sprites.Rocks.Add(stone);
#endif

                cache[profile.Extension] = sprites;
            }

#if NEX_BETA
            foreach (var tree in sprites.Trees) tree.Sways = true;
#endif
            _zoneTrees[zone] = sprites.Trees;
            _zoneRocks[zone] = sprites.Rocks;
        }

        // 幻影坦克的伪装树：取一棵宽度不超过两格、树冠完整的树，
        // 太小的灌木盖不住车体，太大的树又会在空旷地面显得突兀。
        // 综合试验场的伪装形态取中间温带区那套树，站在哪块地形上都像原版的一棵树
        _disguiseTree = null;
        foreach (var tree in _zoneTrees[ZoneTemperate])
        {
            if (tree.Width > TileWidth * 2 || tree.Height < 40)
                continue;

            if (_disguiseTree is null || tree.Width > _disguiseTree.Width)
                _disguiseTree = tree;
        }

        _disguiseTree ??= _zoneTrees[ZoneTemperate].Count > 0 ? _zoneTrees[ZoneTemperate][0] : null;
    }

    /// <summary>
    /// 某种地形该铺哪些树号。沙漠剧场里只有 28~30 号是仙人掌，其余是温带阔叶树，
    /// 所以沙漠区只取这三号，沙地上才不会突兀地长出一片绿树林。
    /// </summary>
    private static int[] DecorationTreeIndices(TheaterProfile profile)
    {
        if (ReferenceEquals(profile, TheaterProfile.Desert))
            return DesertCactusTreeIndices;

        var indices = new int[30];
        for (var i = 0; i < indices.Length; i++)
            indices[i] = i + 1;

        return indices;
    }

    /// <summary>原版沙漠剧场里的仙人掌素材号（tree28 / tree29 / tree30 的 .des 版本）。</summary>
    private static readonly int[] DesertCactusTreeIndices = { 28, 29, 30 };

    private void TryAddDecoration(Ra2AssetLibrary library, Palette palette, string name,
        List<DecorationSprite> target)
    {
        var shp = library.LoadShp(name);
        if (shp is null || shp.Frames.Count < 2)
            return;

#if NEX_BETA
        if (FieldDecoration(Path.GetFileNameWithoutExtension(name), Path.GetExtension(name)) is { } art)
        {
            target.Add(art);
            return;
        }
#endif
        var body = BlitFrame(shp, shp.Frames[0], palette);
        var shadow = BlitFrame(shp, shp.Frames[1], palette);
        byte castAlpha = 110;
#if NEX_BETA
        castAlpha = _landscape.ShadowAlpha(castAlpha);
#endif
        for (var i = 3; i < shadow.Length; i += 4)
        {
            if (shadow[i] == 0)
                continue;

            shadow[i - 3] = 0;
            shadow[i - 2] = 0;
            shadow[i - 1] = 0;
            shadow[i] = castAlpha;
        }

        target.Add(new DecorationSprite(body, shadow, shp.CanvasWidth, shp.CanvasHeight,
            FindBaseRow(body, shp.CanvasWidth, shp.CanvasHeight)));
    }

    private static byte[] BlitFrame(ShpFile shp, ShpFrame frame, Palette palette)
        => palette.Blit(frame.Pixels, frame.Width, frame.Height,
            shp.CanvasWidth, shp.CanvasHeight, frame.X, frame.Y);

    /// <summary>本体最下面一行不透明像素的行号；用它把素材的落点对齐到格子。</summary>
    private static int FindBaseRow(byte[] rgba, int width, int height)
    {
        for (var y = height - 1; y >= 0; y--)
        {
            var rowStart = y * width * 4;
            for (var x = 0; x < width; x++)
                if (rgba[rowStart + x * 4 + 3] != 0)
                    return y;
        }

        return height;
    }

    /// <summary>
    /// 把装饰物实际落到的格子标成装饰占位：寻路与建造都会绕开这些格，
    /// 只有能碾压的重型单位才能压过去。标记规则必须和 <see cref="CollectDecorations"/> 完全一致。
    /// </summary>
    private void MarkDecorationCells()
    {
        for (var y = 0; y < _mapSize; y++)
            for (var x = 0; x < _mapSize; x++)
                if (CanDecorate(x, y) && PickDecoration(x, y) is not null)
                    _world.FillTerrain(x, y, 1, 1, TerrainType.Decoration);
    }

    /// <summary>
    /// 把树与石头撒到草地上：树成片分布，石头零星点缀，只落在空旷的平地。
    /// 按地图纵深从远到近画，前面的树自然压住后面的树；阴影与本体分两遍画，
    /// 相邻两棵树的影子就不会落到对方树冠上。
    /// </summary>
    private void CollectDecorations()
    {
        _decorations.Clear();
#if NEX_BETA
        _standingRoots.Clear();
#endif

        for (var depth = 0; depth <= (_mapSize - 1) * 2; depth++)
        {
            for (var tx = Math.Max(0, depth - _mapSize + 1); tx <= Math.Min(_mapSize - 1, depth); tx++)
            {
                var ty = depth - tx;
                if (!CanDecorate(tx, ty))
                    continue;

                var sprite = PickDecoration(tx, ty);
                if (sprite is null)
                    continue;

                var (sx, sy) = TerrainCanvasPosition(tx, ty);

                // 素材的落地行对齐到格子中心偏下一点，树根看起来是站在这一格里；
                // 落地行在未投影菱形纵向的 80% 处，树根和接触影共用该点的真实坡高。
                var x = sx + TileWidth / 2 - sprite.Width / 2;
                var y = sy + TileHeight - 6 - sprite.BaseRow
                    - (int)MathF.Round(GroundLevel(tx+.8f,ty+.8f) * (TileHeight / 2));

                _decorations.Add((sprite, x, y, tx, ty));
            }
        }
    }

    /// <summary>
    /// 树木/石头的影子贴在地形层上（它们本来就是平的）；本体不在这里画，
    /// 而是和单位、建筑一起按纵深排序，前面的树冠才能挡住后面的载具与建筑。
    /// </summary>
    // 两次绘制共用本帧的可见性及存活判断，不跨帧复用动态状态。
    private readonly List<int> _visibleDecorations = new();
    private void DrawDecorationShadows()
    {
        _visibleDecorations.Clear();
        if (_decorations.Count == 0)
            return;

        var (left, top, scale) = DecorationOrigin();

        var (first, last) = VisibleDecorations();
        for (int i = first; i < last; i++)
        {
            var decoration = _decorations[i];
            if (!IsDecorationInView(decoration) || !IsDecorationAlive(decoration))
                continue;

            _visibleDecorations.Add(i);
#if NEX_BETA
            if (!GraphicsQuality.Active.SceneryShadows) continue;
#endif
            decoration.Sprite.EnsureTextures();
            float x = left + decoration.X * scale, y = top + decoration.Y * scale;
            float width = decoration.Sprite.Width * scale;
            Renderer.Draw(decoration.Sprite.ShadowTexture, x, y, width, decoration.Sprite.Height * scale,
                ObjectShadowAt(x + width * .5f, y + decoration.Sprite.BaseRow * scale));
        }
    }

    /// <summary>画一棵树/一块石头的本体，由场景队列按纵深顺序调用。</summary>
    private void DrawDecorationBody((DecorationSprite Sprite, int X, int Y, int CellX, int CellY) decoration)
    {
        var (left, top, scale) = DecorationOrigin();

        decoration.Sprite.EnsureTextures();
#if NEX_BETA
        if (decoration.Sprite.Sways && GraphicsQuality.Active.Allows(QualityLevel.Low))
        {
            DrawCrown(decoration.Sprite,left+decoration.X*scale,top+decoration.Y*scale,scale,1);
            return;
        }
#endif
        Renderer.Draw(decoration.Sprite.BodyTexture,
            left + decoration.X * scale, top + decoration.Y * scale,
            decoration.Sprite.Width * scale, decoration.Sprite.Height * scale);
    }

    /// <summary>
    /// 幻影坦克的伪装形态：在原地画一棵与剧场植被同款的树，树根对齐单位脚底。
    /// 影子与本体一起画，看起来就是地图上普通的一棵树。
    /// </summary>
    private void DrawDisguiseTree(Unit unit, float feetX, float feetY, float alpha = 1f)
    {
        if (_disguiseTree is null || alpha <= 0.001f)
            return;

        _disguiseTree.EnsureTextures();

        var scale = Zoom;
        var width = _disguiseTree.Width * scale;
        var height = _disguiseTree.Height * scale;
        var left = MathF.Round(feetX - width * 0.5f);
        var top = MathF.Round(feetY - _disguiseTree.BaseRow * scale - 4f * scale);

        if (_disguiseTree.ShadowTexture is {} shadow)
            Renderer.Draw(shadow, left, top, width, height, alpha * ObjectShadowAt(feetX, feetY));
#if NEX_BETA
        _unitPicks.Sprite(unit, _disguiseTree.DisguiseMask, left, top, width, height);
        if (GraphicsQuality.Active.Allows(QualityLevel.Low))
        {
            DrawCrown(_disguiseTree,left,top,scale,alpha);
            return;
        }
#endif
        Renderer.Draw(_disguiseTree.BodyTexture, left, top, width, height, alpha);
    }

#if NEX_BETA
    private void DrawCrown(DecorationSprite sprite,float x,float y,float scale,float alpha)
    {
        float width=sprite.Width*scale, height=sprite.Height*scale;
        var force=_weatherOverlay.CrownMotion(x+width*.5f,y+sprite.BaseRow*scale);
        float shift=MathF.Min(6.3f*scale,height*.087f);
        Renderer.DrawCrown(sprite.BodyTexture,x,y,width,height,sprite.BaseRow*scale,
            force.X*shift,force.Y*shift*.61f,alpha);
    }
#endif

    /// <summary>画布坐标 → 屏幕坐标的换算基准，和地形底图保持同一套缩放与锚点。</summary>
    private (float Left, float Top, float Scale) DecorationOrigin()
    {
        var anchor = TileToScreen(0f, 0f);
        var scale = Zoom;
        return (anchor.X - TerrainAnchorX * scale, anchor.Y - TerrainAnchorY * scale, scale);
    }

    // CollectDecorations 按 x+y 排序。给树冠、阴影和高地保留额外的屏外范围。
    private (int First, int Last) VisibleDecorations()
    {
        if (!_weatherLab || _map is null) return (0, _decorations.Count);
        int LowerBound(float y)
        {
            float depth = (y + _cameraY - _viewOriginY) * 2 / (TileHeight * Zoom);
            int lo = 0, hi = _decorations.Count;
            while (lo < hi)
            {
                int mid = (lo+hi)/2;
                var d = _decorations[mid];
                if (d.CellX+d.CellY < depth) lo = mid+1;
                else hi = mid;
            }
            return lo;
        }
        return (LowerBound(-256*Zoom), LowerBound(Height + (256 + _maxTileLevel*15)*Zoom));
    }

    /// <summary>装饰物是否可能出现在视口内，按整张素材画布做保守裁剪。</summary>
    private bool IsDecorationInView((DecorationSprite Sprite, int X, int Y, int CellX, int CellY) decoration)
    {
        var (left, top, scale) = DecorationOrigin();
        var x = left + decoration.X * scale;
        var y = top + decoration.Y * scale;
        var width = decoration.Sprite.Width * scale;
        var height = decoration.Sprite.Height * scale;

        return x + width >= 0f && x <= Width && y + height >= 0f && y <= Height;
    }

    /// <summary>障碍还在：那一格地形仍是装饰占位（被重型单位压平后会变回平地）。</summary>
    private bool IsDecorationAlive((DecorationSprite Sprite, int X, int Y, int CellX, int CellY) decoration)
        =>
#if NEX_BETA
            !_world.WindPlantRemoved(decoration.CellX,decoration.CellY,decoration.Sprite.IsGroundCover) &&
            (decoration.Sprite.IsGroundCover
                ? !_scorched.Contains(decoration.CellY*_world.Width+decoration.CellX) && GroundDetailVisible(decoration.CellX, decoration.CellY, decoration.Sprite.GroundRadius)
                : (_map is not null && !MixedGround) ||
                   _world.TerrainAt(decoration.CellX, decoration.CellY) == TerrainType.Decoration);
#else
            _world.TerrainAt(decoration.CellX, decoration.CellY) == TerrainType.Decoration;
#endif

    /// <summary>
    /// 装饰物只能落在空旷的平地上：水域、岩地、矿田与建筑（含一圈邻格）都跳过，
    /// 单位开局站位也避开，免得树直接长在步兵身上。
    /// </summary>
    private bool CanDecorate(int x, int y)
    {
#if NEX_BETA
        if (_planting?.IsCoast(x,y) == true) return false;
        // 阻挡寻路的树木和岩石避开连续坡面，装饰占位和实际绘制保持一致。
        if (MixedGround && _labCorners is { } h && WeatherLabMap.KeepRampClear(h,x,y)) return false;
        if (_weatherLab && _launchMode == "motionlab" && x is >= 44 and <= 55 && y is >= 6 and <= 16)
            return false;
#endif
        // 地图最上角几格放不下完整的树，画布上边距会被切掉
        if (x + y < 4)
            return false;

        // 已经被标成装饰占位的格子也要继续算「可装饰」，否则撒点和重绘对不上
        var terrain = _world.TerrainAt(x, y);
        if (terrain is not (TerrainType.Clear or TerrainType.Decoration) || _world.OreAt(x, y) > 0)
            return false;

        for (var dy = -1; dy <= 1; dy++)
            for (var dx = -1; dx <= 1; dx++)
                if (_world.IsOccupied(x + dx, y + dy))
                    return false;

        foreach (var unit in _world.Units)
        {
            if (Math.Abs(unit.X - (x + 0.5f)) < 1.2f && Math.Abs(unit.Y - (y + 0.5f)) < 1.2f)
                return false;
        }

        return true;
    }

    /// <summary>按确定性的规则挑一块装饰物：树成簇，石头零星；三块地形各用各自的素材。</summary>
    private DecorationSprite? PickDecoration(int x, int y)
    {
        var zone = TerrainZoneAt(x, y);
        var trees = _zoneTrees[zone];
        var rocks = _zoneRocks[zone];

        if (CrashTreeAt(x,y) is not bool tree) return null;
        if (trees.Count > 0 && tree)
        {
            var index = (int)(Hash01(x * 71 + 13, y * 83 + 7) * trees.Count);
#if NEX_BETA
            index = ClimateTree(x, y, zone, trees.Count, index);
            index = GroveTree(x, y, zone, trees.Count, index);
#endif
            return trees[Math.Min(index, trees.Count - 1)];
        }

        if (rocks.Count > 0 && Hash01(x * 17 + 3, y * 29 + 5) < 0.02f)
        {
            var index = (int)(Hash01(x * 131 + 29, y * 47 + 11) * rocks.Count);
            return rocks[Math.Min(index, rocks.Count - 1)];
        }

        return null;
    }

    /// <summary>
    /// 森林区：低频噪声高过阈值的地方成片长树，密度再按格哈希随机。
    /// 地图最外圈几格压低了阈值、提高了密度，像原版地图那样用林子围出战场边界。
    /// </summary>
    private static bool TryPickTree(int x, int y, int mapSize)
    {
        var edge = Math.Min(Math.Min(x, y), Math.Min(mapSize - 1 - x, mapSize - 1 - y));
        var nearEdge = edge < 6;
        var threshold = nearEdge ? 0.40f : 0.52f;
        var density = nearEdge ? 0.34f : 0.26f;

        return ClusterNoise(x, y) >= threshold
            && Hash01(x * 3 + 11, y * 5 + 17) < density;
    }

    /// <summary>把两个整数打散成 0~1 的确定性哈希，不依赖随机数种子，每次载入结果一致。</summary>
    private static float Hash01(int x, int y)
    {
        var h = unchecked((uint)(x * 73856093) ^ (uint)(y * 19349663));
        h ^= h >> 13;
        h *= 0x5bd1e995;
        h ^= h >> 15;
        return (h & 0xFFFFFF) / 16777216f;
    }

    /// <summary>按 6 格一组的格点做平滑插值，得到成片分布的低频噪声。</summary>
    private static float ClusterNoise(int x, int y)
    {
        const int cell = 6;
        var gx = x / cell;
        var gy = y / cell;
        var fx = (x % cell) / (float)cell;
        var fy = (y % cell) / (float)cell;
        fx = fx * fx * (3f - 2f * fx);
        fy = fy * fy * (3f - 2f * fy);

        var top = Hash01(gx, gy) + (Hash01(gx + 1, gy) - Hash01(gx, gy)) * fx;
        var bottom = Hash01(gx, gy + 1) + (Hash01(gx + 1, gy + 1) - Hash01(gx, gy + 1)) * fx;
        return top + (bottom - top) * fy;
    }

    /// <summary>
    /// 载入弹坑与焦痕素材。剧场 smudge 是 craterNN / burntNN 的 SHP（扩展名随剧场），
    /// 画布 120×120，只有 frame0 有图案（frame1 是空帧），统一用剧场调色板上色。
    /// </summary>
    private void LoadSmudges(Ra2AssetLibrary library, Palette palette)
    {
#if NEX_BETA
        if (TryLoadBattleMarks()) return;
#endif
        for (var i = 1; i <= 12; i++)
            AddSmudgeSprite(library, palette, $"crater{i:D2}{_theater.Extension}", _craterSmudges, _craterPixels);

        for (var i = 1; i <= 12; i++)
            AddSmudgeSprite(library, palette, $"burnt{i:D2}{_theater.Extension}", _burnSmudges, _burnPixels);
    }

    private static void AddSmudgeSprite(Ra2AssetLibrary library, Palette palette, string name,
        List<Texture> target, List<byte[]> pixels)
    {
        var shp = library.LoadShp(name);
        if (shp is null || shp.Frames.Count == 0)
            return;

        var frame = shp.Frames[0];
        var rgba = palette.Blit(frame.Pixels, frame.Width, frame.Height,
            shp.CanvasWidth, shp.CanvasHeight, frame.X, frame.Y);
        target.Add(Texture.FromPixels(shp.CanvasWidth, shp.CanvasHeight, rgba));
        pixels.Add(rgba);
    }

    /// <summary>
    /// 载入原版战斗动画。素材名取自 rules/art 里的常用写法：
    /// GCMUZZLE 是炮口闪光，PIFF 是轻武器命中，
    /// 爆炸按原版 Explosion= 的组合拆成 S_BANG48（闪光）、S_BRNL58（燃烧）、S_TUMU60（烟尘）。
    /// </summary>
    private void LoadCombatAnimations(Ra2AssetLibrary library)
    {
        var palette = library.LoadPalette("anim.pal")
            ?? library.LoadPalette("unittem.pal")
            ?? throw new InvalidDataException("ra2.mix 中找不到 anim.pal");

        _muzzleAnim = AnimSequence.Load(library, palette, "gcmuzzle.shp", 0.05f);
#if NEX_BETA
        LoadGatherAnimation(library, palette, BattleRules.Active?.Row("NexHarvest"));
        LoadAlliedParts(library,palette);
        LoadWeaponClips(library,palette);
#endif
        _impactAnim = AnimSequence.Load(library, palette, "piff.shp", 0.06f);
        _explosionFlashAnim = AnimSequence.Load(library, palette, "s_bang48.shp", 0.1f);
        _explosionFireAnim = AnimSequence.Load(library, palette, "s_brnl58.shp", 0.1f);
        _explosionSmokeAnim = AnimSequence.Load(library, palette, "s_tumu60.shp", 0.1f);
        LoadVehicleSmoke(library, palette);

        // 超时空传送：直接取原版 warpin / warpout 两段 SHP，矿车返矿时出发与到达各播一次
#if NEX_BETA
        // 原版这两段动画用「像素值=透明度」的方式发光，不能按调色板上色
        _chronoOutAnim = AnimSequence.LoadChrono(library, "warpout.shp", 0.05f);
        _chronoInAnim = AnimSequence.LoadChrono(library, "warpin.shp", 0.05f);
#else
        _chronoOutAnim = AnimSequence.Load(library, palette, "warpout.shp", 0.05f);
        _chronoInAnim = AnimSequence.Load(library, palette, "warpin.shp", 0.05f);
#endif

        // 天气风暴：原版 art.ini 里 WCCLOUD1~3 是 AltPalette=yes，必须用单位色盘而不是 anim.pal；
        // WCLBOLT1~3 没有 AltPalette，继续用动画色盘。
        var cloudPalette = library.LoadPalette(_theater.UnitPalette)
            ?? library.LoadPalette("unittem.pal")
            ?? palette;

        _weatherCloudAnims = new[]
        {
            AnimSequence.Load(library, cloudPalette, "wccloud1.shp", 0.375f, loop: true),
            AnimSequence.Load(library, cloudPalette, "wccloud2.shp", 0.375f, loop: true),
            AnimSequence.Load(library, cloudPalette, "wccloud3.shp", 0.375f, loop: true),
        };
        _weatherBoltAnims = new[]
        {
            AnimSequence.Load(library, palette, "wclbolt1.shp", 0.06f),
            AnimSequence.Load(library, palette, "wclbolt2.shp", 0.06f),
            AnimSequence.Load(library, palette, "wclbolt3.shp", 0.06f),
        };

        // 弹头可以自带命中动画（Warhead 段的 Anim=），这里按名字统一预载
        foreach (var name in WarheadRules.Names)
        {
            var rule=WarheadRules.Get(name);
            var animName = rule?.Anim;
            if (animName is not { Length: > 0 })
                continue;

            var anim = AnimSequence.Load(library, palette, WithArtExtension(animName, ".shp"), 0.06f);
            if (anim is not null)
            {
                _warheadAnims[name] = anim;
                _warheadAnims[animName] = anim;
            }
        }
#if NEX_BETA
        foreach (var name in System.Linq.Enumerable.Concat(DeathTypes.Animations,DeathEvents.Animations))
            if (!_warheadAnims.ContainsKey(name) &&
                AnimSequence.Load(library,palette,WithArtExtension(name,".shp"),.06f) is {} custom)
                _warheadAnims[name] = custom;
#endif
    }

    /// <summary>
    /// 预载抛射体表现素材：Image= 指向 .vxl 的烘成 32 向精灵（炮弹小模型、导弹本体），
    /// 指向 .shp 的读成帧序列（尾焰、特殊弹道）。两种都不存在就留空，绘制时退回内置曳光。
    /// </summary>
    private void LoadProjectileArt(Ra2AssetLibrary library, Palette unitPalette)
    {
        var animPalette = library.LoadPalette("anim.pal") ?? unitPalette;
#if NEX_BETA
        LoadShotArt(library,unitPalette,animPalette);
#else
        var loaded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 只预载本工程载具实际用到的武器所引用的抛射体：
        // 原版 rules 里还有上百种武器，把它们的素材全烘一遍只会白白拖慢启动
        foreach (var weaponName in UnitRules.PrimaryWeapons)
        {
            var projectile = ProjectileRules.Get(WeaponRules.Get(weaponName)?.Projectile);
            if (projectile?.Image is not { Length: > 0 } image || !loaded.Add(projectile.Name))
                continue;

            if (TryBakeProjectileVxl(library, unitPalette, projectile.Name, image))
                continue;

            var anim = AnimSequence.Load(library, animPalette, WithArtExtension(image, ".shp"), 0.06f);
            if (anim is not null)
                _projectileAnims[projectile.Name] = anim;
        }

#endif
        // 弹壳素材：只预载单位段 Casing= 写了名字的，找不到就退回程序化黄铜弹壳
        foreach (var casingName in UnitRules.CasingArts)
            TryBakeVxl(library, unitPalette, casingName, casingName, _casingSprites);
    }

    /// <summary>把抛射体的 .vxl 烘成 32 向精灵；文件不存在返回 false，由调用方改试 SHP。</summary>
    private bool TryBakeProjectileVxl(Ra2AssetLibrary library, Palette palette, string name, string image)
        => TryBakeVxl(library, palette, name, image, _projectileSprites);

    /// <summary>
    /// 把一个 .vxl 烘成 32 向精灵塞进指定缓存；文件不存在返回 false。
    /// 同名的 .hva（可省）会自动套上，用来摆位或让模型带姿态；缺失或损坏都按没有处理。
    /// </summary>
    private bool TryBakeVxl(Ra2AssetLibrary library, Palette palette, string name, string image,
        Dictionary<string, VoxelSprite[]> target)
    {
        var vxlName = WithArtExtension(image, ".vxl");
        var vxl = library.LoadVxl(vxlName);
        if (vxl is null || vxl.FrameCount == 0)
            return false;

        var limbs = vxl.LimbsAt(0);
        if (limbs.Count == 0)
            return false;

        HvaFile? hva = null;
        try
        {
            hva = library.LoadHva(HvaSidecar(vxlName));
        }
        catch (InvalidDataException)
        {
            hva = null;
        }

        var parts = new List<(VxlLimb Limb, HvaTransform? Transform, float CellWidth)>(limbs.Count);
        for (var limbIndex = 0; limbIndex < limbs.Count; limbIndex++)
        {
            var limb = limbs[limbIndex];

            // 和载具一样先按肢体名匹配，匹配不到再按序号
            var transform = hva?.GetTransform(0, limb.Name) ?? hva?.GetTransform(0, limbIndex);
            parts.Add((limb, transform, CellWidthFor(limb)));
        }

        target[name] = VoxelSprite.BakeComposed(parts, palette, Unit.Facings, _voxelVpl);
        return true;
    }

    /// <summary>素材名补扩展名：已经写了 .vxl / .shp 的原样返回。</summary>
    private static string WithArtExtension(string name, string extension)
        => name.EndsWith(".vxl", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".shp", StringComparison.OrdinalIgnoreCase)
                ? name
                : name + extension;

    /// <summary>
    /// 每帧把新出现的特效转成地面印记：命中留弹坑，爆炸留焦痕。
    /// 特效本身几秒后消失，印记会一直留到被数量上限挤掉。
    /// </summary>
    private void SpawnDecalsFromEffects()
    {
        foreach (var effect in _world.Effects)
        {
#if NEX_BETA
            if (effect.Id <= _lastSeenEffectId)
                continue;

            _lastSeenEffectId = effect.Id;
            if (!effect.VisualOnly && _wildlife!=null && (effect.Kind is EffectKind.Explosion or EffectKind.Impact) && (_weatherLab || _world.Fog.StateAt((int)effect.X,(int)effect.Y)==FogState.Visible))
                _wildlife.Blast(effect);
#else
            if (!_seenEffects.Add(effect))
                continue;
#endif

#if NEX_BETA
            if(!effect.NoSprite && (effect.Anchor==null || effect.Kind==EffectKind.Explosion ||
                effect.Anim!=null && BattleMedia.ArtFlag(effect.Anim,"Crater") &&
                _world.TerrainAt((int)effect.X,(int)effect.Y)!=TerrainType.Water))
#endif
            if (effect.Altitude<=0) switch (effect.Kind)
            {
                case EffectKind.Impact:
                    AddImpactCrater(effect.X, effect.Y, effect.Size);
                    break;

                case EffectKind.Explosion:
                    AddExplosionScorch(effect.X, effect.Y, effect.Size);
                    break;
            }

#if NEX_BETA
            // 开火音效挂在炮口特效上（世界层按武器段名挑好事件）。
            // 爆炸按体量分档：建筑倒塌用大爆炸，载具残骸用小一号的炮爆，
            // 闪电这种小特效（Size 0.5~0.8）不出爆炸声，免得盖住别的声音
            var cue=effect.Kind==EffectKind.Explosion
                ? NavalAudio.Explosion(effect,_world.TerrainAt((int)MathF.Floor(effect.X),(int)MathF.Floor(effect.Y)))
                : effect.Sound;
            if(cue is WaterImpact.DepthBlast or WaterImpact.ShellBlast or WaterImpact.HeavyBlast or WaterImpact.BombBlast
                && !_world.Fog.IsVisible(effect.X,effect.Y))continue;
            PlayAt(cue, effect.X, effect.Y, 0.9f);
#endif
        }

#if !NEX_BETA
        // 特效到期后会从世界列表移除，这里同步清掉引用，集合才不会越积越大
        _seenEffects.RemoveWhere(effect => !ContainsEffect(effect));
#endif
    }

#if !NEX_BETA
    private bool ContainsEffect(Effect effect)
    {
        foreach (var current in _world.Effects)
            if (ReferenceEquals(current, effect))
                return true;

        return false;
    }
#endif

    /// <summary>命中弹坑：一格只留一个，避免同一个目标反复挨打时叠出一摞同款弹坑。</summary>
    private void AddImpactCrater(float x, float y, float size)
    {
        if (_craterSmudges.Count == 0)
            return;

        var key = CellKey(x, y);
        if (!_craterCells.Add(key))
            return;

        // 打建筑（命中体积更大）用 2×2 的大弹坑，打单位用小号
        var index = size >= 1.2f
            ? 10 + (int)(Hash01((int)x * 41 + 5, (int)y * 67 + 9) * 2)
            : (int)(Hash01((int)x * 31 + 7, (int)y * 53 + 3) * 10);
        AddSmudge(_craterSmudges, _craterPixels, index, x, y);
    }

    /// <summary>爆炸焦痕：建筑级爆炸铺 2×2 的 burnt11/12，载具爆炸用中号的 burnt07~10。</summary>
    private void AddExplosionScorch(float x, float y, float size)
    {
        if (_burnSmudges.Count == 0)
            return;

        var index = size >= 2.2f
            ? 10 + (int)(Hash01((int)x * 23 + 11, (int)y * 37 + 5) * 2)
            : 6 + (int)(Hash01((int)x * 19 + 3, (int)y * 43 + 13) * 4);
        AddSmudge(_burnSmudges, _burnPixels, index, x, y);
    }

    /// <summary>建筑被摧毁后，在占地内再撒几块小焦痕与小弹坑，让原地像一片烧过的废墟。</summary>
    private void AddStructureRuin(StructureSnapshot ruin)
    {
        var count = 3 + (int)(Hash01(ruin.X * 53 + 9, ruin.Y * 61 + 5) * 3);
        for (var i = 0; i < count; i++)
        {
            var x = ruin.X + Hash01(ruin.X + i * 17 + 3, ruin.Y + i * 29 + 7) * ruin.Width;
            var y = ruin.Y + Hash01(ruin.X + i * 41 + 11, ruin.Y + i * 13 + 2) * ruin.Height;

            var key = CellKey(x, y);
            if (!_craterCells.Add(key))
                continue;

            if (_burnSmudges.Count > 0 && Hash01(ruin.X + i * 7 + 1, ruin.Y + i * 19 + 3) < 0.5f)
            {
                var burn = (int)(Hash01(ruin.X + i * 11, ruin.Y + i * 23) * 6);
                AddSmudge(_burnSmudges, _burnPixels, burn, x, y);
            }
            else if (_craterSmudges.Count > 0)
            {
                var crater = (int)(Hash01(ruin.X + i * 13, ruin.Y + i * 31) * 8);
                AddSmudge(_craterSmudges, _craterPixels, crater, x, y);
            }
        }
    }

    /// <summary>地面印记按由旧到新排列；超过上限时丢掉最旧的一块，避免长时间对战无限堆积。</summary>
    private void AddSmudge(List<Texture> textures, List<byte[]> pixels, int index, float x, float y)
    {
        if (textures.Count == 0)
            return;

        index = Math.Clamp(index, 0, textures.Count - 1);
#if NEX_BETA
        if (_battleStamps.Count != 0)
        {
            PutBattleMark(ReferenceEquals(textures,_burnSmudges),index,x,y,false);
            return;
        }
#endif
        var texture = textures[index];

        // 只在地图边缘附近才需要逐像素裁掉轮廓外的部分，内部一律共用原贴图
        if (NearMapEdge(x, y) && pixels.Count == textures.Count)
            texture = ClipToMap(pixels[index], texture.Width, texture.Height, x, y);

        if (_decals.Count >= MaxDecals)
            _decals.RemoveAt(0);

        _decals.Add(new GroundDecal(texture, x, y));
    }

    /// <summary>印记画布有 120 像素见方，离边界不足 3 格时就可能伸出菱形轮廓。</summary>
    private bool NearMapEdge(float x, float y)
        => x < 3f || y < 3f || x > _mapSize - 4f || y > _mapSize - 4f;

    /// <summary>
    /// 按地形占用掩码把贴图里落到地图外的像素置透明。贴图坐标与烘焙画布 1:1，
    /// 原点用「格左上角 + 居中偏移」，与 DrawDecals 的光栅位置完全一致。
    /// </summary>
    private Texture ClipToMap(byte[] rgba, int width, int height, float x, float y)
    {
        if (_mapMask is null)
            return Texture.FromPixels(width, height, rgba);

        var (cellX, cellY) = TerrainCanvasPosition((int)MathF.Floor(x), (int)MathF.Floor(y));
        var originX = cellX + (TileWidth - width) / 2;
        var originY = cellY + (TileHeight - height) / 2;

        var clipped = (byte[])rgba.Clone();
        for (var v = 0; v < height; v++)
        {
            var maskY = originY + v;
            for (var u = 0; u < width; u++)
            {
                var pixel = (v * width + u) * 4;
                if (clipped[pixel + 3] == 0)
                    continue;

                var maskX = originX + u;
                if (maskX < 0 || maskY < 0 || maskX >= TerrainCanvasWidth || maskY >= TerrainCanvasHeight
                    || _mapMask[maskY * TerrainCanvasWidth + maskX] == 0)
                {
                    clipped[pixel + 3] = 0;
                }
            }
        }

        return Texture.FromPixels(width, height, clipped);
    }

    /// <summary>把格坐标压成一个整数键；越界坐标夹回地图范围内。</summary>
    private int CellKey(float x, float y)
    {
        var cx = Math.Clamp((int)MathF.Floor(x), 0, _mapSize - 1);
        var cy = Math.Clamp((int)MathF.Floor(y), 0, _mapSize - 1);
        return cy * _mapSize + cx;
    }

    /// <summary>
    /// 建筑不会移动，第一次见到时登记一份快照；某一帧它在世界列表里消失就补上废墟焦痕。
    /// 世界层在血量归零的当帧就会移除建筑，所以「消失」等同于「被摧毁」；
    /// 唯一例外是出售与打包收起，这类有序拆除不留焦痕，世界层会单独记下来。
    /// </summary>
    private void TrackDestroyedStructures()
    {
        foreach (var structure in _world.Structures)
            _structureSnapshots.TryAdd(structure.Id, new StructureSnapshot(structure));

        var destroyed = new List<int>();
        foreach (var (id, snapshot) in _structureSnapshots)
        {
            if (StructureExists(id))
                continue;

            destroyed.Add(id);

            if (_world.WasDismantled(id))
            {
                // 拆除是干净的撤离：只丢掉快照，不在地面补任何痕迹
                _world.ForgetDismantled(id);
                continue;
            }

            AddStructureRuin(snapshot);
        }

        foreach (var id in destroyed)
            _structureSnapshots.Remove(id);
    }

    private bool StructureExists(int id)
    {
        foreach (var structure in _world.Structures)
            if (structure.Id == id)
                return true;

        return false;
    }

    /// <summary>把弹坑、焦痕与废墟铺在地形与矿田之上、单位与建筑之下。</summary>
    private void DrawDecals() => DrawDecalList(_decals);

    private void DrawDecalList(List<GroundDecal> decals)
    {
        if (decals.Count == 0)
            return;

        var tileWidth = TileWidth * Zoom;
        var tileHeight = TileHeight * Zoom;

        foreach (var decal in decals)
        {
            var position = TileToScreen(decal.X, decal.Y);
            float scale = Zoom;
#if NEX_BETA
            if (_battleStamps.Count != 0) scale *= .5f;
#endif
            var drawWidth = decal.Texture.Width * scale;
            var drawHeight = decal.Texture.Height * scale;
            var left = position.X + (tileWidth - drawWidth) / 2f;
            var top = position.Y + (tileHeight - drawHeight) / 2f;
#if NEX_BETA
            top -= GroundLift(decal.X, decal.Y);
#endif

            if (left + drawWidth < 0f || left > Width
                || top + drawHeight < 0f || top > Height)
            {
                continue;
            }

            Renderer.Draw(decal.Texture, left, top, drawWidth, drawHeight);
        }
    }

    /// <summary>地图格在烘焙画布里的像素位置：该格菱形的左上角。</summary>
    private (int X, int Y) TerrainCanvasPosition(int x, int y)
        => (TerrainAnchorX + (x - y) * TileWidth / 2, TerrainAnchorY + (x + y) * TileHeight / 2);

    /// <summary>4×4 Bayer 抖动矩阵，数值 0~15，用来把过渡带做成像素风的点阵淡出。</summary>
    private static readonly int[,] Bayer4 =
    {
        { 0, 8, 2, 10 },
        { 12, 4, 14, 6 },
        { 3, 11, 1, 9 },
        { 15, 7, 13, 5 },
    };

    /// <summary>
    /// 在一格菱形范围内沿指定的边画过渡带。mask 的 1/2/4/8 分别对应 NE/SE/SW/NW 四条边。
    /// 陆地格把沙色按抖动混进草地（translucent=false）；水域格写半透明浅水色，
    /// 让底下的水面纹理透出来（translucent=true），岸边就不会浮出一条亮边。
    /// 带宽只用低频起伏，逐像素噪声会把岸线打成锯齿；越贴边越实，向内淡出。
    /// targetOrigin 是目标画布对应这格左上角的偏移，cellX/cellY 是该格在烘焙画布里的位置，
    /// 取样用绝对坐标，跨格拼起来才不会在格子交界处断掉。
    /// </summary>
    private static void PaintShoreBand(IsoTileSurface target, int targetOriginX, int targetOriginY,
        int cellX, int cellY, int mask, (byte R, byte G, byte B)[] shades, int band, bool translucent)
    {
        for (var y = 0; y < TileHeight; y++)
        {
            var length = 4 * (y < 15 ? y + 1 : 29 - y);
            if (length <= 0)
                continue;

            var left = 30 - length / 2;
            var upper = y < 15;

            for (var x = 0; x < length; x++)
            {
                var fromLeft = x;
                var fromRight = length - 1 - x;

                var side = 0;
                if (fromLeft <= band)
                    side = upper ? 8 : 4;
                if (fromRight <= band && fromRight < fromLeft)
                    side = upper ? 1 : 2;
                if (side == 0 || (mask & side) == 0)
                    continue;

                var distance = side is 1 or 2 ? fromRight : fromLeft;
                var canvasX = cellX + left + x;
                var canvasY = cellY + y;
                var px = canvasX - targetOriginX;
                var py = canvasY - targetOriginY;
                if (px < 0 || py < 0 || px >= target.Width || py >= target.Height)
                    continue;

                // 岸线宽度只用低频正弦起伏：像自然的海岸线那样缓，不会逐像素跳成锯齿
                var wobble = Math.Sin(canvasY * 0.42 + canvasX * 0.06) * 1.6
                    + Math.Sin(canvasY * 0.17 + 1.7) * 1.2;
                var localBand = Math.Max(2.0, band + wobble);

                var reach = 1.0 - distance / (localBand + 1.0);
                if (reach <= 0)
                    continue;

                var offset = (py * target.Width + px) * 4;

                if (translucent)
                {
                    // 浅水带是半透明的：靠近岸线不透明度高，往水心迅速化开，
                    // 底下水管纹理依然可见，交界处自然没有一条硬线
                    var step = Math.Clamp((int)((1.0 - reach) * shades.Length * 0.92), 0, shades.Length - 1);
                    var shade = shades[step];
                    var alpha = (byte)Math.Clamp((int)(reach * 200), 0, 255);
                    if (alpha == 0)
                        continue;

                    target.Pixels[offset] = shade.R;
                    target.Pixels[offset + 1] = shade.G;
                    target.Pixels[offset + 2] = shade.B;
                    target.Pixels[offset + 3] = alpha;
                    continue;
                }

                // 陆地一侧：外沿一段保持实色，向内用抖动点掉，草地和沙滩之间是颗粒过渡
                if (Bayer4[px & 3, py & 3] / 15.0 >= Math.Min(1.0, reach * 1.6))
                    continue;

                var grain = unchecked(canvasX * 73856093 ^ canvasY * 19349663);
                var pick = (int)((uint)grain >> 3) & 15;
                var sand = shades[pick < 9 ? 0 : pick < 13 ? 1 : 2];

                var noise = ((canvasX * 7 + canvasY * 13) & 7) - 3;
                target.Pixels[offset] = (byte)Math.Clamp(sand.R + noise, 0, 255);
                target.Pixels[offset + 1] = (byte)Math.Clamp(sand.G + noise, 0, 255);
                target.Pixels[offset + 2] = (byte)Math.Clamp(sand.B + noise, 0, 255);
                target.Pixels[offset + 3] = 255;
            }
        }
    }

    /// <summary>把一格的浅水带单独烘成 60×30 的透明底贴图，运行时叠在动画水面上。</summary>
    private void BakeShoreBand(int x, int y, int cellX, int cellY, int mask, int zone)
    {
        var surface = new IsoTileSurface(TileWidth, TileHeight);
        var shades = _zoneTheaters.Length > zone ? _zoneTheaters[zone].ShallowsShades : _theater.ShallowsShades;
        PaintShoreBand(surface, cellX, cellY, cellX, cellY, mask, shades, ShallowsBand, true);
        _shoreBands.Add((Texture.FromPixels(surface.Width, surface.Height, surface.Pixels), x, y));
    }

    /// <summary>四邻全是水的水格：可以安全外扩 1px 压住网格缝，不会盖到岸上。</summary>
    private bool IsInlandWater(int x, int y)
        => _world.TerrainAt(x, y - 1) == TerrainType.Water
            && _world.TerrainAt(x + 1, y) == TerrainType.Water
            && _world.TerrainAt(x, y + 1) == TerrainType.Water
            && _world.TerrainAt(x - 1, y) == TerrainType.Water;

    /// <summary>四邻中哪几格是水：1=NE、2=SE、4=SW、8=NW。</summary>
    private int WaterNeighborMask(int x, int y)
    {
        var mask = 0;
        if (_world.TerrainAt(x, y - 1) == TerrainType.Water) mask |= 1;
        if (_world.TerrainAt(x + 1, y) == TerrainType.Water) mask |= 2;
        if (_world.TerrainAt(x, y + 1) == TerrainType.Water) mask |= 4;
        if (_world.TerrainAt(x - 1, y) == TerrainType.Water) mask |= 8;
        return mask;
    }

    /// <summary>四邻中哪几格是干地（草地或岩地）：1=NE、2=SE、4=SW、8=NW。</summary>
    private int LandNeighborMask(int x, int y)
    {
        var mask = 0;
        if (IsDryLand(x, y - 1)) mask |= 1;
        if (IsDryLand(x + 1, y)) mask |= 2;
        if (IsDryLand(x, y + 1)) mask |= 4;
        if (IsDryLand(x - 1, y)) mask |= 8;
        return mask;
    }

    /// <summary>岩地也算干地：地图外沿按草地处理，岸边不会出现突兀的缺口。</summary>
    private bool IsDryLand(int x, int y)
    {
        var terrain = _world.TerrainAt(x, y);
        return terrain is TerrainType.Clear or TerrainType.Rock or TerrainType.Decoration;
    }

    /// <summary>四格全是岩地才算一个完整的 2×2 岩块。</summary>
    private bool IsRockBlock(int x, int y)
        => _world.TerrainAt(x, y) == TerrainType.Rock
            && _world.TerrainAt(x + 1, y) == TerrainType.Rock
            && _world.TerrainAt(x, y + 1) == TerrainType.Rock
            && _world.TerrainAt(x + 1, y + 1) == TerrainType.Rock;

    private void DrawOre()
    {
        var tileWidth = TileWidth * Zoom;
        var tileHeight = TileHeight * Zoom;

        foreach (var (x, y, amount) in _world.OreCells())
        {
            var position = TileToScreen(x, y);
            if (position.X < -tileWidth || position.X > Width || position.Y < -tileHeight * 3f || position.Y > Height)
                continue;

            int stage = amount >= 26 ? 2 : amount >= 12 ? 1 : 0;
#if NEX_BETA
            var texture = MineralAt(x, y, amount, stage);
#else
            var texture = _oreTiles[stage];
#endif

            // 矿石画布是 60x60，一格菱形占据画布下半部，因此向上偏移一格高度对齐地形；
            // 台地上的矿再按地形等级整体抬起，不会被坡体遮住
            Renderer.Draw(texture, position.X, position.Y - tileHeight - GroundLift(x + 0.5f, y + 0.5f),
                tileWidth, tileHeight * 2f);
        }
    }

    // 飞机和矿车停靠时作为母体的一部分参与遮挡，离开后恢复独立脚点。
    private SceneItem UnitLayer(Unit unit, (float X, float Y)? position = null)
    {
        var anchor = unit;
        float bias = 0;
        if (SceneItem.OnPad(unit))
        {
            if (unit.HomeCarrierId is { } cid && _world.GetUnit(cid) is { IsDead: false } carrier)
            {
                anchor = carrier;
                bias = .01f;
            }
            else if (unit.HomeAirfieldId is { } aid && _world.GetStructure(aid) is { IsDead: false } airfield)
                return SceneItem.Building(airfield, unit);
        }
#if NEX_BETA
        var (x, y) = anchor == unit && position.HasValue ? position.Value : anchor.RenderPosition(_battleClock.Fraction);
        if(unit.ExternallyLifted)bias+=unit.RenderWindHeight(_battleClock.Fraction)/TileHeight;
#else
        var (x, y) = (anchor.X, anchor.Y);
#endif
        if (unit.Type == "harv")
            foreach (var refinery in _world.Structures)
                if (!refinery.IsDead && BuildingCatalog.IsRefinery(refinery.Type) &&
                    refinery.Contains((int)MathF.Floor(x), (int)MathF.Floor(y)))
                    return SceneItem.Building(refinery, unit);

#if NEX_BETA
        return new SceneItem(x, y, 0, 0, null, unit, -1, Bias: bias, DeckLevel: UnitDeckOrder(anchor,x,y));
#else
        return new SceneItem(x, y, 0, 0, null, unit, -1, Bias: bias);
#endif
    }

#if NEX_BETA
    private float _windDepthScale;
#endif

    private void DrawScene()
    {
        _drawOrder.Clear();
#if NEX_BETA
        int previousRows = _rowCount;
        _rowCount = 0;
#endif

        foreach (var structure in _world.Structures)
        {
            // 迷雾外的敌方建筑不画；己方建筑永远可见，不参与可见性判断
            if (IsHiddenFromPlayer(structure))
                continue;

            // 完全落在视口外的建筑不必进队列：缩放后一张建筑贴图可达数百像素，
            // 不剔除的话每帧都要为看不见的楼做多次纹理绑定与四边形绘制
            if (!IsStructureInView(structure))
                continue;

            _drawOrder.Add(SceneItem.Building(structure));
        }

        foreach (var unit in _world.Units)
        {
#if NEX_BETA
            if (IsHiddenFromPlayer(unit) || unit.IsLoaded && !unit.ShowingEntry)
#else
            if (IsHiddenFromPlayer(unit) || unit.IsLoaded)
#endif
                continue;
#if NEX_BETA
            if(unit.IsMissileBody)continue; // already drawn at the projectile's sampled pose
            if(unit.IsDead && (unit.SankOnDeck || _sunkModels.Contains(unit)))continue;
            var position = unit.RenderPosition(_battleClock.Fraction);
            if (!TryFrameFeet(unit, position, out var feet)) continue;
            if (unit.IsNaval && unit.IsDead && (!unit.IsHovering || SinkingCraft(unit)) &&
                (!_fleet.TryGetValue(unit,out var sinking) || sinking.Motion.Flooding >= 1)) continue;
            _drawOrder.Add(UnitLayer(unit, position) with { DrawSlot = QueueUnitRow(unit, feet, position) });
#else
            if (IsUnitInView(unit)) _drawOrder.Add(UnitLayer(unit));
#endif
        }

#if NEX_BETA
        // 即使世界层立即回收了阵亡单位，表现层仍可独立播完下沉过程。
        foreach (var (ship,track) in _fleet)
            if (!track.Present && ship.IsDead && track.Motion.Flooding < 1 &&
                !IsHiddenFromPlayer(ship) && IsUnitInView(ship))
                _drawOrder.Add(UnitLayer(ship));
#endif
        // 树木与石头也进同一个队列：纵深比单位/建筑大的树画在后面，
        // 于是开进树林的载具会被前面的树冠挡住，建筑同样会被树遮住
        foreach (int i in _visibleDecorations)
        {
#if NEX_BETA
            QueueDecoration(i);
#else
            var decoration = _decorations[i];
            _drawOrder.Add(SceneItem.Point(decoration.CellX + .8f, decoration.CellY + .8f, i));
#endif
        }

#if NEX_BETA
        long queueStart=_ecoTrace?System.Diagnostics.Stopwatch.GetTimestamp():0;
        QueueWindContacts();
        _wildlife?.Queue();
        if(TerrainPreview)BeginTerrainCover();
        QueueRanges();
        if(InFrontier || Ember!=null) QueueFrontierRanges();
        if (_ecoTrace) _ecoDrawTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-queueStart;
#endif
#if NEX_BETA
        if(_iceDrift!=null && _waterDepth.Ice is {} polar)
            for(int i=0;i<polar.Pieces.Count;i++){
                var berg=polar.Pieces[i];
                if(berg.Berg && IceInView(berg, out _, out _, out _))_drawOrder.Add(SceneItem.Point(berg.X,berg.Y,FirstBerg-i));
            }
#endif
        QueueScenery();
#if NEX_BETA
        PrepareUnitRows(previousRows);
        if (_boardingDraw.Pending)
            _boardingDraw.Apply(_drawOrder, TransportSettings.Active.BoardingDrawRange, BoardingOverlap);
#else
        _sceneOrder.Sort(_drawOrder);
#endif

        // 场景里的精灵先记录成四边形，最后按纹理分段用客户端顶点数组一次提交。
        // 记录顺序与逐个绘制完全一致，遮挡关系不变；几百个单位的阴影、车体、炮塔
        // 不再各自产生一次 glBegin/glEnd 与逐顶点调用。
        // 中途遇到纯色填充或加色混合时，批处理会自动先把已记录的部分提交掉
        Renderer.BeginSpriteBatch();

        _unitLabels.Clear();
        _buildingLabels.Clear();
#if NEX_BETA
        _repairMarks.Clear();
#endif
        // 地基、杂草边和投影先落到地面，不能跨到相邻建筑、车身或树冠上。
        foreach (var item in _drawOrder)
            if (item.Structure is {} building)
#if NEX_BETA
                DrawTerrainFoundation(item, building);
#else
                DrawStructure(building, true);
#endif
        foreach (var item in _drawOrder)
            if (item.Unit is {} actor)
#if NEX_BETA
                // Deck shadows land on the span itself, after the water and hull pass.
                if (item.DeckLevel < 0) DrawTerrainUnit(actor, item.DrawSlot, true);
#else
                DrawUnitShadow(actor, item.DrawSlot);
#endif

        DrawSettledDebris();
#if NEX_BETA
        // 飞沫在水面和投影之上，所有实体之前。相邻舰船也能遮住水滴，避免高光透到甲板上。
        foreach(var item in _drawOrder)
        {
            if(item.Unit is not { IsDead:false, IsLoaded:false } boat) continue;
            if(boat.IsHovering && _hoverTracks.TryGetValue(boat,out var hover)) DrawCushionSpray(hover);
            else if(boat.IsNaval && !boat.IsHovering) DrawShipSpray(boat);
        }
        float windScale=_windDepthScale=_weatherOverlay.BeginWindScene(Renderer);
        float vortexDepth=_weatherOverlay.WindSceneDepth;
        bool pendingVortex=windScale==0 && float.IsFinite(vortexDepth);
#endif
        foreach (var item in _drawOrder)
        {
#if NEX_BETA
            TrackPickCover(item);
            if (windScale>0)
                Renderer.WindDistance(WeatherOverlay.WindDepth(item, vortexDepth, windScale));
            else if(pendingVortex)pendingVortex=_weatherOverlay.DrawVortexFoot(Renderer,item.Depth);
#endif
#if NEX_BETA
            bool covered = item.Structure is {} site ? BeginTerrainClip(_unitPicks.TerrainSpans(site))
                : item.Unit==null && ClipSceneItem(item);
#endif
            if (item.Structure is not null)
                DrawStructure(item.Structure, false);
            else if (item.Scenery >= 0)
                DrawScenery(_scenery[item.Scenery]);
            else if (item.Unit is not null)
            {
                if (!item.Air)
#if NEX_BETA
                {
                    if (item.DeckLevel >= 0) DrawTerrainUnit(item.Unit, item.DrawSlot, true);
                    DrawTerrainUnit(item.Unit, item.DrawSlot, false);
                }
#else
                    DrawUnit(item.Unit, item.DrawSlot);
#endif
            }
#if NEX_BETA
            else if (item.Decoration <= FirstWindContact) DrawWindContact(FirstWindContact-item.Decoration);
            else if (item.Decoration <= FirstBerg) DrawIcePiece(_waterDepth.Ice!.Pieces[FirstBerg-item.Decoration]);
            else if (item.Decoration <= -2)
            {
                long started=_ecoTrace?System.Diagnostics.Stopwatch.GetTimestamp():0;
                _wildlife!.Draw(item.Decoration);
                if (_ecoTrace) _ecoDrawTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-started;
            }
#endif
            else if (item.Decoration >= 0)
                DrawDecorationBody(_decorations[item.Decoration]);
#if NEX_BETA
            if (covered) Renderer.EndOcclusion();
#endif
        }

#if NEX_BETA
        Renderer.SetLightingPass(false);
        if (windScale>0)
        {
            Renderer.EndWindSurfaces();
            _weatherOverlay.DrawVortexFoot(Renderer);
        }
        else if (pendingVortex) _weatherOverlay.DrawVortexFoot(Renderer);
#endif
        Renderer.EndSpriteBatch();
#if NEX_BETA
        if (TerrainPreview)
        {
            DrawForeground();
            DrawUnitBars();
        }
#endif
    }

    /// <summary>
    /// 视口裁剪跟随实际画布，同时留出地基、阴影和动画的余量。
    /// </summary>
    private bool IsStructureInView(Structure structure)
    {
        if (!_buildingArt.TryGetValue(structure.Type, out var art))
            return false;

#if NEX_BETA
        var (left,top,right,bottom) = StructureViewBounds(structure,art);
#else
        var bottomCell = TileToScreen(structure.X + structure.Width - 1, structure.Y + structure.Height - 1);

        var halfWidth = art.CanvasWidth * Zoom / 2f + TileWidth * Zoom;
        var canvasHeight = art.CanvasHeight * Zoom;
        var lift = StructureLift(structure.X, structure.Y, structure.Width, structure.Height);

        var left = bottomCell.X - halfWidth;
        var right = bottomCell.X + halfWidth;
        var top = bottomCell.Y - canvasHeight - lift;
        var bottom = bottomCell.Y + TileHeight * Zoom * 2f - lift;

#endif
        return right >= 0f && left <= Width && bottom >= 0f && top <= Height;
    }

    /// <summary>单位精灵是否可能出现在视口内；留出一格半加固定像素的余量覆盖载具与残骸的伸出部分。</summary>
    private bool IsUnitInView(Unit unit) => IsUnitInView(unit, FeetPosition(unit));

    private float UnitMargin => 160f * Zoom + 16f;
    private bool UnitXInView(float x) => x >= -UnitMargin && x <= Width + UnitMargin;
    private bool IsUnitInView(Unit unit, (float X, float Y) feet)
        => UnitXInView(feet.X) && UnitYInView(unit, feet.Y);

    private bool UnitYInView(Unit unit, float y)
    {
        var bottom = Height + UnitMargin;
#if NEX_BETA
        if (unit.IsAircraft) bottom += AircraftHoverLift(unit);
#endif
        return y >= -UnitMargin && y <= bottom;
    }

    /// <summary>未探索区域的遮挡强度：纯黑，地形与建筑都完全看不见。</summary>
    private const float UnexploredAlpha = 1f;

    /// <summary>已探索但没有当前视野的遮挡强度：保留地形轮廓，整体压暗。</summary>
    private const float ExploredAlpha = 0.55f;

    private (FogOfWar Fog, long Revision, int X0, int Y0, int X1, int Y1) _fogKey;
    private readonly List<(int X, int Y, float Top, float Right, float Bottom, float Left)> _fogTiles = new();
    /// <summary>迷雾遮挡强度场：逐格基础值，平滑后作为菱形四角的透明度来源。</summary>
    private float[,] _fogField = new float[0, 0];

    /// <summary>平滑时用的中转缓冲，与 _fogField 轮流交换，避免每帧重新分配。</summary>
    private float[,] _fogFieldScratch = new float[0, 0];

    /// <summary>
    /// 战争迷雾覆盖层：只遍历视口范围内的格子。
    /// 未探索全黑、已探索但当前不可见压暗、可见格完全透明。
    /// 逐格遮挡强度先做两遍 3x3 平滑，再按菱形四角插值绘制，
    /// 于是迷雾边缘是一条连续渐变的柔和曲线，而不是一格格的硬折线。
    /// </summary>
    private void DrawFog()
    {
        var tileWidth = TileWidth * Zoom;
        var tileHeight = TileHeight * Zoom;

        // 屏幕四角还原成格坐标，取包围矩形；多留一格避免视野边缘缺角
        var (c0x, c0y) = ScreenToTile(0f, 0f);
        var (c1x, c1y) = ScreenToTile(Width, 0f);
        var (c2x, c2y) = ScreenToTile(0f, Height);
        var (c3x, c3y) = ScreenToTile(Width, Height);

        var minX = (int)MathF.Floor(MathF.Min(MathF.Min(c0x, c1x), MathF.Min(c2x, c3x))) - 1;
        var maxX = (int)MathF.Ceiling(MathF.Max(MathF.Max(c0x, c1x), MathF.Max(c2x, c3x))) + 1;
        var minY = (int)MathF.Floor(MathF.Min(MathF.Min(c0y, c1y), MathF.Min(c2y, c3y))) - 1;
        var maxY = (int)MathF.Ceiling(MathF.Max(MathF.Max(c0y, c1y), MathF.Max(c2y, c3y))) + 1;

        minX = Math.Max(0, minX);
        minY = Math.Max(0, minY);
        maxX = Math.Min(_mapSize - 1, maxX);
        maxY = Math.Min(_mapSize - 1, maxY);

        // 只复用格子空间的透明度，镜头移动时始终用当前投影。
        var key = (_world.Fog, _world.Fog.Revision, minX, minY, maxX, maxY);
        if (_fogKey != key)
        {
            var fieldMinX = Math.Max(0, minX - 2);
            var fieldMinY = Math.Max(0, minY - 2);
            var fieldMaxX = Math.Min(_mapSize - 1, maxX + 2);
            var fieldMaxY = Math.Min(_mapSize - 1, maxY + 2);
            var fieldWidth = fieldMaxX - fieldMinX + 1;
            var fieldHeight = fieldMaxY - fieldMinY + 1;

            if (_fogField.GetLength(0) < fieldWidth || _fogField.GetLength(1) < fieldHeight)
            {
                _fogField = new float[fieldWidth, fieldHeight];
                _fogFieldScratch = new float[fieldWidth, fieldHeight];
            }

            // 基础遮挡强度：越界格按未探索算，地图外沿因此同样融进黑雾
            for (var ty = fieldMinY; ty <= fieldMaxY; ty++)
            {
                for (var tx = fieldMinX; tx <= fieldMaxX; tx++)
                {
                    _fogField[tx - fieldMinX, ty - fieldMinY] = FogAlphaAt(tx, ty);
                }
            }

            // 一遍加权均值把一格的突变摊开成一格宽的渐变带，边缘才有雾的柔软感；
            // 核不能再宽，否则柔和带会把视野边缘吃掉一圈。
            SmoothFogField(fieldWidth, fieldHeight);

            // 每个菱形四角各取相邻四格的平均值。共享角的取值在任何一格里都一致，
            // 因此相邻菱形在公共边上透明度自然衔接，整片迷雾是连续的渐变面。
            _fogTiles.Clear();

            for (var ty = minY; ty <= maxY; ty++)
            {
                for (var tx = minX; tx <= maxX; tx++)
                {
                    var fx = tx - fieldMinX;
                    var fy = ty - fieldMinY;

                    var top = FogCorner(fieldWidth, fieldHeight, fx, fy, fx - 1, fy - 1);
                    var right = FogCorner(fieldWidth, fieldHeight, fx, fy, fx + 1, fy - 1);
                    var bottom = FogCorner(fieldWidth, fieldHeight, fx, fy, fx + 1, fy + 1);
                    var left = FogCorner(fieldWidth, fieldHeight, fx, fy, fx - 1, fy + 1);

                    if (top < FogInvisibleThreshold && right < FogInvisibleThreshold
                        && bottom < FogInvisibleThreshold && left < FogInvisibleThreshold)
                        continue;

                    _fogTiles.Add((tx, ty, top, right, bottom, left));
                }
            }
            _fogKey = key;
        }

        Renderer.BeginDiamondBatch();
        foreach (var tile in _fogTiles)
        {
            var position = TileToScreen(tile.X, tile.Y);
            var centerX = position.X + tileWidth / 2f;
            var centerY = position.Y + tileHeight / 2f;
            Renderer.FogTile(centerX, centerY, tileWidth / 2f, tileHeight / 2f,
                tile.Top, tile.Right, tile.Bottom, tile.Left);
        }
        Renderer.EndDiamondBatch();
    }

    /// <summary>六格以下的遮挡强度肉眼看不出来，直接丢弃，省掉大片空菱形的绘制。</summary>
    private const float FogInvisibleThreshold = 0.004f;

    /// <summary>某格的基础遮挡强度：未探索全黑、已探索但当前不可见压暗、可见完全透明。</summary>
    private float FogAlphaAt(int x, int y) => _world.Fog.StateAt(x, y) switch
    {
        FogState.Unexplored => UnexploredAlpha,
        FogState.Explored => ExploredAlpha,
        _ => 0f,
    };

    /// <summary>对遮挡强度场做一遍 3x3 加权均值（中心权重更高），结果写回 _fogField。</summary>
    private void SmoothFogField(int width, int height)
    {
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var sum = 0f;
                for (var oy = -1; oy <= 1; oy++)
                {
                    var weightY = oy == 0 ? 2 : 1;
                    for (var ox = -1; ox <= 1; ox++)
                    {
                        var weight = weightY * (ox == 0 ? 2 : 1);
                        var sx = Math.Clamp(x + ox, 0, width - 1);
                        var sy = Math.Clamp(y + oy, 0, height - 1);
                        sum += _fogField[sx, sy] * weight;
                    }
                }

                _fogFieldScratch[x, y] = sum / 16f;
            }
        }

        (_fogField, _fogFieldScratch) = (_fogFieldScratch, _fogField);
    }

    /// <summary>菱形某一角的透明度：取共享这个角的四格（本格 + 相邻两格 + 对角格）的平均。</summary>
    private float FogCorner(int width, int height, int x0, int y0, int x1, int y1)
    {
        var ax = Math.Clamp(x0, 0, width - 1);
        var ay = Math.Clamp(y0, 0, height - 1);
        var bx = Math.Clamp(x1, 0, width - 1);
        var by = Math.Clamp(y1, 0, height - 1);

        return (_fogField[ax, ay] + _fogField[bx, ay] + _fogField[ax, by] + _fogField[bx, by]) * 0.25f;
    }

    private void DrawStructure(Structure structure, bool ground)
    {
        if (!_buildingArt.TryGetValue(structure.Type, out var art))
            return;

        var (centerX, bottomY) = StructureAnchor(structure.X, structure.Y, structure.Width, structure.Height, art);

        var drawWidth = art.CanvasWidth * Zoom;
        var drawHeight = art.CanvasHeight * Zoom;
        var left = centerX - drawWidth / 2f;
        var top = bottomY - drawHeight;

        // 贴图顶部有透明留白，血条和烟雾要贴在实际可见的楼顶，不能按画布高度算
        var visibleTop = top + art.TopInset * Zoom;

#if NEX_BETA
        bool buildup = ShowsBuildup(structure);
        var v1 = buildup || DamageState(structure)==0 || UsesAlliedAttachment(structure.Type)
            ? V1For(structure.Type,structure.Owner,structure.X,structure.Y) : null;
#else
        bool buildup = structure.IsUnderConstruction;
#endif
        if (buildup)
        {
#if NEX_BETA
            if (v1 != null && DrawV1Construction(structure,v1,
                left+v1.Left(art)*Zoom,top+v1.Top(art)*Zoom,StructureLabelX(structure,centerX),ground)) return;
#endif
            var textures = art.TexturesFor(structure.Owner, PaletteFor(structure.Owner));
            DrawConstruction(structure, art, textures, centerX, bottomY, drawWidth, drawHeight, visibleTop, ground);
        }
        else
        {
            Texture body;
#if NEX_BETA
            if (!ground && v1 == null && V1Id(structure.Type) != null)
                _ = V1IdleSeconds(structure); // 回退素材同样从建筑首次显示时计时
            if (v1 != null)
            {
                left += v1.Left(art)*Zoom;
                top += v1.Top(art)*Zoom;
                drawWidth = v1.Layout.W*Zoom;
                drawHeight = v1.Layout.H*Zoom;
                visibleTop = top;
                body = v1.Body;
                // 完工后只替换 V1 的活动部件。卸矿动画仍由下方独立播放。
                DrawV1(v1,left,top,1f,structure.X,structure.Y,structure,ground);
                if (ground) return;
                if (art.SpecialAnimation != null && _world.IsUnloadingAt(structure)
                    && art.TexturesFor(structure.Owner,PaletteFor(structure.Owner)).SpecialAnimation is {} unload)
                    Renderer.Draw(unload.Frame(_elapsed,false,structure.Id),
                        centerX-art.CanvasWidth*Zoom/2f,bottomY-art.CanvasHeight*Zoom,
                        art.CanvasWidth*Zoom,art.CanvasHeight*Zoom);
            }
            else
#endif
            {
                var damage = DamageState(structure);
#if NEX_BETA
                // 受损时仍保留地面一层，避免在残损本体上叠出完好基座轮廓。
                if (ground && damage>0 && V1For(structure.Type,structure.Owner,structure.X,structure.Y) is {} damaged)
                {
                    float fx=left+damaged.Left(art)*Zoom, fy=top+damaged.Top(art)*Zoom;
                    DrawFoot(FootTexture(damaged,structure.X,structure.Y,fx,fy),damaged.Layout,fx,fy,.82f,false);
                }
#endif
                var textures = art.TexturesFor(structure.Owner, PaletteFor(structure.Owner));
                if (ground)
                {
                    DrawBuildingShadow(art.BibShadows, damage >= 2 ? 1 : 0, left, top, drawWidth, drawHeight);
                    DrawBuildingBib(textures, damage, left, top, drawWidth, drawHeight);
                    DrawBuildingShadow(art.Shadows, damage, left, top, drawWidth, drawHeight);
                    return;
                }
                DrawBuildingUnderParts(structure, textures, left, top, drawWidth, drawHeight);
                body = textures.Frames[Math.Min(damage, textures.Frames.Length - 1)];
                Renderer.Draw(body, left, top, drawWidth, drawHeight);
                DrawBuildingAnimations(structure, art, textures, left, top, drawWidth, drawHeight);
            }
#if NEX_BETA
            DrawSiteParts(structure,art,centerX,bottomY);
            DrawSiteMount(structure);
            // The northern foundation vertex projects to the centre of the SHP canvas.
            if (!ground && _world.IsRepairing(structure) && structure.Hp < structure.MaxHp &&
                GameWorld.CanRepairSite(structure))
                _repairMarks.Add((centerX,bottomY-art.CanvasHeight*Zoom*.5f));
#endif

            // 与单位一样，刚被指定为攻击目标时整栋楼加亮闪一下
            var flash = _world.AttackFlashOf(structure);
            if (flash > 0f)
            {
                Renderer.BeginAdditive();
                Renderer.Draw(body, left, top, drawWidth, drawHeight, flash);
                Renderer.EndAdditive();
            }

            // 超级武器充能完毕时在楼顶亮起一个标记，不用选中也能看到可以放了
            if (structure.Owner == PlayerOwner && GameWorld.IsSuperWeaponStructure(structure.Type)
                && structure.IsSuperWeaponReady)
            {
                var (br, bg, bb) = SuperWeaponColor(structure.Type);
                DrawSuperWeaponReadyBeacon(StructureLabelX(structure,centerX), visibleTop - 14f, br, bg, bb);
            }

            QueueStructureLabel(structure,StructureLabelX(structure,centerX),visibleTop);
        }
    }

    /// <summary>超级武器就绪标记：楼顶上方一颗呼吸的菱形，颜色按武器类型区分。</summary>
    private void DrawSuperWeaponReadyBeacon(float x, float y, float r, float g, float b)
    {
        var pulse = 0.5f + 0.5f * MathF.Sin(_elapsed * 5f);
        var size = 5f + 2.5f * pulse;
        var alpha = 0.55f + 0.35f * pulse;

        Renderer.BeginLineBatch();
        Renderer.AddLine(x, y - size, x + size, y, 2f, r, g, b, alpha);
        Renderer.AddLine(x + size, y, x, y + size, 2f, r, g, b, alpha);
        Renderer.AddLine(x, y + size, x - size, y, 2f, r, g, b, alpha);
        Renderer.AddLine(x - size, y, x, y - size, 2f, r, g, b, alpha);
        Renderer.EndLineBatch();
    }

#if NEX_BETA
    // SHP 以占地后顶点作为画布中心。高清贴图的裁切量、施工帧和动画都相对此点。
    // 返回画布中心 X、画布下沿 Y 和实际地格前缘 Y。透明留白、吊臂和门廊不参与定位。
    internal static (float CenterX, float BottomY, float FrontY) ProjectBuilding(
        float tileLeft, float tileTop, float lift, int width, int height, int canvasHeight, float zoom)
    {
        float rearY = tileTop - lift;
        return (tileLeft + TileWidth * .5f * zoom, rearY + canvasHeight * .5f * zoom,
            rearY + (width + height) * TileHeight * .5f * zoom);
    }
#endif

    // 画布中心与矩形占地的视觉中心不同。文字、耐久和施工条使用占地中心。
    private float StructureLabelX(Structure structure, float centerX)
    {
#if NEX_BETA
        return centerX + (structure.Width - structure.Height) * TileWidth * .25f * Zoom;
#else
        return centerX;
#endif
    }


    private (float CenterX, float BottomY) StructureAnchor(int originX, int originY, int width, int height, BuildingArt art)
        => StructureAnchor(originX,originY,width,height,art,out _);

    private (float CenterX, float BottomY) StructureAnchor(int originX, int originY, int width, int height,
        BuildingArt art, out float vertexY)
    {
#if NEX_BETA
        var start = TileToScreen(originX,originY);
        var p = ProjectBuilding(start.X,start.Y,StructureLift(originX,originY,width,height),
            width,height,art.CanvasHeight,Zoom);
        vertexY = p.FrontY;
        return (p.CenterX,p.BottomY);
#else
        var bottomCell = TileToScreen(originX + width - 1, originY + height - 1);
        var vertexX = bottomCell.X + TileWidth * Zoom / 2f;
        // 楼上缘的落点同样按地形高度上移，跨坡的建筑才不会陷进地里
        vertexY = bottomCell.Y + TileHeight * Zoom
            - StructureLift(originX, originY, width, height);

        if (art.HasBib)
        {
            // 坡道尖点是画布坐标，先减画布中心得到它相对画布左边缘的偏移，
            // 再让这个尖点落到占地最下端顶点上
            var canvasCenterX = vertexX - (art.BibTipX - art.CanvasWidth / 2f) * Zoom;
            var canvasBottomY = vertexY + (art.CanvasHeight - art.BibTipY) * Zoom;
            return (canvasCenterX, canvasBottomY);
        }

        // 菱形占地包围盒的水平中心比重心格偏 (宽-高)/2 格
        var footprintCenterX = vertexX - (width - height) * TileHeight * Zoom / 2f;

        // 美术偏心量是 1 倍缩放下的屏幕像素，同样按当前缩放换算；
        // 画布下方若有空白（实验室、船坞），按 GroundInsetY 把画布下移，楼体才落在地面上
        return (footprintCenterX - art.AnchorOffsetX * Zoom, vertexY + art.GroundInsetY * Zoom);
#endif
    }

    /// <summary>取归属对应的阵营色调色板；未知归属退回玩家配色。</summary>
    private Palette PaletteFor(int owner)
    {
        if (_ownerPalettes.TryGetValue(owner, out var palette))
            return palette;

        return _ownerPalettes[PlayerOwner];
    }

    /// <summary>建筑损坏程度：0 未损、1 受损、2 重损，对应 SHP 的三帧本体。</summary>
    private static int DamageState(Structure structure)
    {
        var ratio = structure.Hp / MathF.Max(1f, structure.MaxHp);
        if (ratio > 2f / 3f)
            return 0;

        return ratio > 1f / 3f ? 1 : 2;
    }

    /// <summary>铺一层预裁阴影。阴影帧本身只有单色索引，已在上传纹理时改画成纯黑。</summary>
    private void DrawBuildingShadow(Texture?[]? shadows, int index, float left, float top, float width, float height)
    {
        if (shadows is null || index < 0 || index >= shadows.Length)
            return;

        var shadow = shadows[index];
        if (shadow is null)
            return;

#if NEX_BETA
        // 原版建筑的阴影帧是「被本体挡住的部分已经裁掉」的残片，相对本体的落点
        // 已经烘在帧自己的 X/Y 里，必须和本体按 1:1 原位叠加。
        // 一旦整体放大，残片就会离开建筑边缘：贴着楼根的地方露出亮缝，
        // 外侧则漂出一块与楼体不相连的黑块，看上去就是阴影缺了一块
        DrawStructureCast(shadow, left, top, width, height, BuildingShadowAlpha * SunShadow);
#else
        // 影子按 110% 放大，并以建筑中心为基准向四周各扩 5%
        var growX = width * (ShadowScale - 1f) * 0.5f;
        var growY = height * (ShadowScale - 1f) * 0.5f;
        Renderer.Draw(shadow, left - growX, top - growY,
            width + growX * 2f, height + growY * 2f, BuildingShadowAlpha);
#endif
    }

    /// <summary>Bib 是建筑脚下的混凝土垫层，和本体使用同一张画布，直接原地叠加。</summary>
    private void DrawBuildingBib(BuildingTextures textures, int damage, float left, float top, float width, float height)
    {
        if (textures.BibFrames is null || textures.BibFrames.Length == 0)
            return;

        var index = damage >= 2 && textures.BibFrames.Length > 1 ? 1 : 0;
        var bib = textures.BibFrames[index];
        if (bib is null)
            return;

        Renderer.Draw(bib, left, top, width, height);
    }

    /// <summary>
    /// 叠加 art.ini 登记的动画：常驻部件循环播放，卸矿动画只在有矿车卸货时才出现。
    /// 车厂的门动画改成「平时停在首帧（门关），出厂瞬间整段播一遍」，避免门开着时厂房露出空洞。
    /// </summary>
    /// <summary>
    /// 画在楼体之前的一层：门下件（UnderDoorAnim，补掉大门处的透明洞）与 art.ini 里
    /// ActiveAnimZAdjust 为负的动画（雷达碟座、车厂门内侧）。这些部件本来就该被楼体挡住一截，
    /// 压在本体上会显得浮空、错位。
    /// </summary>
    private void DrawBuildingUnderParts(Structure structure, BuildingTextures textures,
        float left, float top, float width, float height)
    {
        if (textures.UnderDoorAnimation is { Frames.Length: > 0 } underDoor)
            Renderer.Draw(underDoor.Frames[0], left, top, width, height);

        foreach (var animation in textures.Animations)
        {
            if (!animation.BehindBody || animation.Frames.Length == 0)
                continue;

            Renderer.Draw(animation.Frame(_elapsed, DamageState(structure) > 0, structure.Id),
                left, top, width, height);
        }
    }

    private int DoorFrameIndex(Structure structure, float rate, int count)
    {
        var start = _world.DoorAnimationStart(structure);
        var age = _world.MatchSeconds - start;
        if (start < 0f || age < 0f || rate <= 0f) return 0;
        int index = (int)(age / rate);
        return index < count ? index : 0;
    }

    private void DrawBuildingAnimations(Structure structure, BuildingArt art, BuildingTextures textures,
        float left, float top, float width, float height)
    {
        var damaged = DamageState(structure) > 0;

        for (var i = 0; i < textures.Animations.Count; i++)
        {
            var animation = textures.Animations[i];

            // 背层动画已经在 DrawBuildingUnderParts 里垫在楼体下面了
            if (animation.BehindBody)
                continue;

            if (i == art.DoorAnimationIndex && animation.Frames.Length > 0)
            {
                // 出厂后按动画速度走一遍；播完（或还没出过厂）回到首帧，门保持关闭
                var index = DoorFrameIndex(structure, animation.Rate, animation.Frames.Length);
                Renderer.Draw(animation.Frames[index], left, top, width, height);
                continue;
            }

            Renderer.Draw(animation.Frame(_elapsed, damaged, structure.Id), left, top, width, height);
        }

        var special = textures.SpecialAnimation;
        if (special is not null && _world.IsUnloadingAt(structure))
            Renderer.Draw(special.Frame(_elapsed, false, structure.Id), left, top, width, height);
    }

    private static int BuildupIndex(float seconds, int count) =>
        Math.Clamp((int)(seconds / BuildupFrameSeconds), 0, count - 1);

    private static float ConstructionReveal(float height, float topInset, float progress) =>
        MathF.Max(1f, height - topInset) * Math.Clamp(progress, .04f, 1f);

    /// <summary>
    /// 现场施工和已完工的侧栏成品共用原版 Buildup 帧，缺帧时自下而上逐层显露。
    /// 只有真实工地显示黄色施工进度。
    /// </summary>
    private void DrawConstruction(Structure structure, BuildingArt art, BuildingTextures textures,
        float bottomX, float bottomY, float drawWidth, float drawHeight, float visibleTop, bool ground)
    {
        var left = bottomX - drawWidth / 2f;
        var top = bottomY - drawHeight;
        var progress = Math.Clamp(structure.BuildProgress, 0f, 1f);

        if (textures.BuildupFrames is { Length: > 0 } buildup && (structure.IsUnderConstruction || buildup.Length>1))
        {
#if NEX_BETA
            var builtSeconds = BuildFrameTime(structure,buildup.Length);
#else
            var builtSeconds = progress * structure.BuildSeconds + structure.BuildupSkipSeconds;
#endif
            var index = BuildupIndex(builtSeconds, buildup.Length);

            // Buildup 也有预裁阴影，和本体一样先铺阴影再铺楼
            if (ground && art.BuildupShadows is { } buildupShadows
                && index < buildupShadows.Length
                && buildupShadows[index] is { } buildupShadow)
            {
#if NEX_BETA
                // 预裁阴影残片必须和本体 1:1 叠放，放大就会脱开楼体（同 DrawBuildingShadow）
                DrawStructureCast(buildupShadow, left, top, drawWidth, drawHeight, BuildingShadowAlpha * SunShadow);
#else
                var growX = drawWidth * (ShadowScale - 1f) * 0.5f;
                var growY = drawHeight * (ShadowScale - 1f) * 0.5f;
                Renderer.Draw(buildupShadow, left - growX, top - growY,
                    drawWidth + growX * 2f, drawHeight + growY * 2f, BuildingShadowAlpha);
#endif
            }

            if (ground) return;
            Renderer.Draw(buildup[index], left, top, drawWidth, drawHeight);

            // 动画已经播完、建造时间却还没走完：给楼体压一层同形的暗色，像工地停了电，
            // 等进度到 1 切回正常绘制时颜色自然恢复。
            // 打包回基地车是倒放，进度从一开始就比动画长，不能压这层暗色，
            // 否则整栋楼会先「变暗等一会儿」再开始拆
            if (structure.IsUnderConstruction && !structure.IsPacking
                && builtSeconds >= buildup.Length * BuildupFrameSeconds
                && art.BuildupEndDark is { } stalledDark)
            {
                Renderer.Draw(stalledDark, left, top, drawWidth, drawHeight, BuildupStalledDarkAlpha);
            }
        }
        else
        {
            // 只按建筑本体的可见高度计算，避免把画布顶部的透明留白也算进施工进度
            var texture = textures.Frames[0];
#if NEX_BETA
            bool still = StaticSite(structure);
            progress = BuildupProgress(structure);
#else
            const bool still = false;
#endif
            var revealed = ConstructionReveal(drawHeight, art.TopInset * Zoom, progress);

            // 基座（原版只有精炼厂、战车工厂有）跟着本体一起从地面升起来，
            // 否则完工的瞬间会突然多出一整块混凝土垫层
            if (ground && textures.BibFrames is { Length: > 0 } bibFrames && bibFrames[0] is { } bibBody)
                Renderer.DrawRegion(bibBody, 0f, texture.Height - revealed / Zoom, texture.Width, revealed / Zoom,
                    left, bottomY - revealed, drawWidth, revealed, 0.95f);

            if (ground) return;
            Renderer.DrawRegion(texture, 0f, texture.Height - revealed / Zoom, texture.Width, revealed / Zoom,
                left, bottomY - revealed, drawWidth, revealed, 0.95f);

            // 静态工地冻结附属部件，其他模式沿用逐层显露。
            foreach (var animation in textures.Animations)
                Renderer.DrawRegion(animation.Frame(still ? 0 : _elapsed, false, structure.Id),
                    0f, texture.Height - revealed / Zoom, texture.Width, revealed / Zoom,
                    left, bottomY - revealed, drawWidth, revealed, 0.95f);

            // 施工前沿画一条亮黄线，标明当前盖到的高度
            if (structure.IsUnderConstruction && !still) Renderer.Fill(left, bottomY - revealed - 1f, drawWidth, 2f, 0.98f, 0.84f, 0.30f, 0.9f);
        }

        QueueStructureLabel(structure,StructureLabelX(structure,bottomX),visibleTop);
    }

    // 进度条只属于真实工地。成品播放搭建画面时，选中仍显示实际血量。
    private void QueueStructureLabel(Structure site,float x,float top)
    {
        if (site.IsPacking) return;
        bool show=site==_world.SelectedStructure;
#if NEX_BETA
        show|=site.PrimaryExit;
#endif
        if (site.IsUnderConstruction || (!_observing && site.Owner==PlayerOwner && show))
            _buildingLabels.Add((site,x,top,site.IsUnderConstruction));
    }

    /// <summary>施工进度条：黄色填充，替代耐久条，完工后自动消失。</summary>
    private void DrawConstructionBar(Structure structure, float centerX, float topY)
    {
        var barWidth = MathF.Max(44f, structure.Width * TileWidth * Zoom * 0.55f);
        const float barHeight = 5f;

        var x = centerX - barWidth / 2f;
        var y = topY - 10f;
        var ratio = Math.Clamp(structure.BuildProgress, 0f, 1f);

        Renderer.Fill(x - 1f, y - 1f, barWidth + 2f, barHeight + 2f, 0.04f, 0.04f, 0.04f, 0.85f);
        Renderer.Fill(x, y, barWidth * ratio, barHeight, 0.98f, 0.80f, 0.26f, 0.95f);
    }

    /// <summary>
    /// 收集当帧光源：环境光按昼夜相位取色；临时光源来自炮口闪光、命中、爆炸、
    /// 燃烧残骸与受损建筑的火点。全部是表现层数据，世界逻辑不感知它的存在。
    /// </summary>
    private void RefreshLighting()
    {
#if NEX_BETA
        var phase = LightingPhase;
#else
        var phase = _fixedHour is { } hour ? DayNightCycle.PhaseOfHour(hour) : DayNightCycle.Phase(_elapsed);
#endif
        var ambient = DayNightCycle.AmbientAt(phase);
#if NEX_BETA
        // 雨雪天整体偏冷偏暗；暴风雨压得更狠，和天气控制机的全屏压暗互不干扰
        _weatherOverlay.Daylight = MathF.Max(0f, MathF.Cos(phase * MathF.PI * 2f));
        ambient = WeatherAmbient(UseSun?SunAmbient(phase):ambient, LocalWeather);
#endif

        _lightField.Begin(ambient);
#if NEX_BETA
        _weaponLights.Clear();
#endif
        foreach (var effect in _world.Effects)
        {
#if NEX_BETA
            if(effect.Anchor is {} anchor)
            {
                _weaponLights.Collect(effect,anchor,BattleMedia);
                continue;
            }
#endif
            AddEffectLight(effect,1f-effect.Progress);
        }
#if NEX_BETA
        foreach(var (effect,remaining) in _weaponLights.Values)
            AddEffectLight(effect,remaining);
#endif

        void AddEffectLight(Effect effect,float remaining)
        {
            if (FogAffectsLights && !_world.Fog.IsVisible(effect.X, effect.Y)) return;
            switch (effect.Kind)
            {
                case EffectKind.Muzzle:
                    // 炮口闪光：小而暖，一瞬即逝
                    _lightField.Add(effect.X, effect.Y, 1.6f, 0.85f * remaining, 1f, 0.72f, 0.30f);
                    break;

                case EffectKind.Impact:
                    // 命中：先亮后收，半径随命中体积（打建筑比打单位大）
                    _lightField.Add(effect.X, effect.Y, 1.2f + effect.Size * 1.3f,
                        0.90f * remaining * remaining, 1f, 0.78f, 0.42f);
                    break;

                case EffectKind.Explosion:
                    // 建筑被摧毁的大火球：范围最大、最亮，随后随火球扩散衰减
                    _lightField.Add(effect.X, effect.Y, effect.Size * 1.5f,
                        1.10f * remaining, 1f, 0.52f, 0.16f);
                    break;
            }
        }

        // 受损建筑内部还在燃烧：损伤越重火点越亮，并用闪烁表现火苗跳动
        foreach (var structure in _world.Structures)
        {
            var lost = 1f - structure.Hp / MathF.Max(1f, structure.MaxHp);
            if (lost < 0.25f || (FogAffectsLights && IsHiddenFromPlayer(structure)))
                continue;

            var flicker = 0.78f + 0.22f * MathF.Sin(_elapsed * 8f + structure.Id * 1.7f);
            _lightField.Add(structure.X + structure.Width / 2f, structure.Y + structure.Height / 2f,
                0.8f + lost * 1.8f, (0.22f + lost * 0.55f) * flicker, 1f, 0.45f, 0.16f);
        }
#if NEX_BETA
        // 由相同的天气透光率调节直射和侧影，避免再乘一次环境色。
        var sky = WeatherAmbient((1f, 1f, 1f), LocalWeather);
        float transmission = Math.Clamp(1f - 2.1f * (1f - sky.G), .12f, 1f);
        if(UseSun) RefreshSun(phase,transmission);
        _unitLighting.Begin(_lightField, _weatherOverlay.Daylight, transmission);
#endif
    }

    /// <summary>夜色统一压暗：环境光接近纯白时跳过，省掉一次整屏绘制。</summary>
    private void ApplyAmbient()
    {
        var ambient = _lightField.Ambient;
        if (ambient.R >= 0.999f && ambient.G >= 0.999f && ambient.B >= 0.999f)
            return;

#if NEX_BETA
        if(ApplyMagmaAmbient(ambient.R,ambient.G,ambient.B))return;
#endif
        Renderer.ScreenMultiply(ambient.R, ambient.G, ambient.B, Width, Height);
    }

    /// <summary>
    /// 把点光源画成径向渐变光晕：外圈大而淡、内圈小而亮，两层叠加后中心更亮、
    /// 边缘平滑落到零，不会像叠色块那样出现硬边台阶。
    /// 加色混合保证光只提亮地面、单位和建筑，不会盖掉原有的像素细节。
    /// </summary>
    private void DrawLights()
    {
#if NEX_BETA
        DrawRangeGlow();
#endif
        var lights = _lightField.Lights;
        if (lights.Count == 0)
            return;

        var tileWidth = TileWidth * Zoom;
        var tileHeight = TileHeight * Zoom;

        Renderer.BeginAdditive();

        foreach (var light in lights)
        {
            var position = TileToScreen(light.X, light.Y);
            var centerX = position.X + tileWidth / 2f;
            var centerY = position.Y + tileHeight / 2f;
            var halfWidth = light.Radius * tileWidth * 0.62f;

            // 光晕整个在视口外时直接跳过
            if (centerX + halfWidth * 1.3f < 0f || centerX - halfWidth * 1.3f > Width
                || centerY + halfWidth * 0.65f < 0f || centerY - halfWidth * 0.65f > Height)
                continue;

            var peak = light.Intensity * 0.32f;

            // 外圈：范围大、亮度低，负责把光摊开；内圈：范围小、亮度高，是火源的核心
            Renderer.FillGlow(centerX, centerY, halfWidth * 1.25f, halfWidth * 0.625f,
                light.R, light.G, light.B, peak);
            Renderer.FillGlow(centerX, centerY, halfWidth * 0.5f, halfWidth * 0.25f,
                light.R, light.G, light.B, peak);
        }

        Renderer.EndAdditive();
    }

    /// <summary>弹道与一次性特效：曳光弹、炮口闪光、命中与摧毁爆炸。</summary>
    private void DrawCombatEffects()
    {
#if NEX_BETA
        DrawAlliedSupport();
        DrawSiloFlights();
#endif
        var tileWidth = TileWidth * Zoom;
        var tileHeight = TileHeight * Zoom;

        foreach (var shell in _world.Shells)
        {
#if NEX_BETA
            DrawWeaponFlight(shell);
#else
            DrawProjectile(shell, tileWidth, tileHeight);
#endif
        }

        foreach (var effect in _world.Effects)
        {
            if (SettledDebris(effect) || !ShowCombatEffect(effect)) continue;
#if NEX_BETA
            if(effect.Anchor is {} anchor)
            {
                DrawWeaponEvent(effect,anchor);
                continue;
            }
#endif
            switch (effect.Kind)
            {
                case EffectKind.Muzzle:
                    // 炮口闪光：原版 GCMUZZLE 序列，只播开头几帧就随特效一起消失
                    DrawAnimSequence(_muzzleAnim, effect.X, effect.Y, effect.Age, 0.8f, 1f);
                    break;

#if NEX_BETA
                case EffectKind.WaterSplash:
                    DrawWaterBurst(effect);
                    break;
#endif
                case EffectKind.Impact:
                {
                    // 命中：弹头自带 Anim= 就用它，否则轻武器用 PIFF 火星；
                    // 打体积更大的建筑时放大一号
                    var impactAnim = effect.Anim is { Length: > 0 } animName
                        && _warheadAnims.TryGetValue(animName, out var custom)
                            ? custom
                            : _impactAnim;
                    DrawAnimSequence(impactAnim, effect.X, effect.Y, effect.Age,
                        effect.DeathScale ?? (effect.Size >= 1.2f ? 2.0f : 1.2f), 1f, effect.Altitude * TileHeight * Zoom);
                    break;
                }

                case EffectKind.Explosion:
                    // 原版 Explosion= 是一组动画同时生成：闪光、燃烧、烟尘各播各的序列，
                    // 叠在一起才是完整的爆炸。建筑（Size 更大）用整套原尺寸，载具缩一号
                    var scale = effect.DeathScale ?? (effect.Size >= 2.2f ? 1.1f : 0.8f);
                    float lift = effect.Altitude * TileHeight * Zoom;
                    DrawAnimSequence(_explosionFlashAnim, effect.X, effect.Y, effect.Age, scale, 1f, lift);
                    DrawAnimSequence(_explosionFireAnim, effect.X, effect.Y, effect.Age, scale * 0.9f, 1f, lift);
                    DrawAnimSequence(_explosionSmokeAnim, effect.X, effect.Y, effect.Age, scale * 1.1f, 0.9f, lift);
                    break;

                case EffectKind.Crush:
                    // 碾压扬尘：借用烟尘序列的前几帧，缩小并降透明度
                    DrawAnimSequence(_explosionSmokeAnim, effect.X, effect.Y, effect.Age, 0.45f, 0.55f);
                    break;

                case EffectKind.ChronoOut:
                case EffectKind.ChronoIn:
                    // 超时空传送：原版 warpout / warpin 序列，按格中心播放，放完随特效一起消失
                    DrawAnimSequence(
                        effect.Kind == EffectKind.ChronoOut ? _chronoOutAnim : _chronoInAnim,
                        effect.X, effect.Y, effect.Age, 1.4f, 1f);
                    break;

                case EffectKind.Casing:
                    DrawCasing(effect, tileWidth, tileHeight);
                    break;

                case EffectKind.WingShard:
                    DrawWingShard(effect, tileWidth, tileHeight);
                    break;

                case EffectKind.Lightning:
#if NEX_BETA
                    if(PowerOn)DrawPowerBolt(effect);
                    else
#endif
                    DrawLightning(effect, tileWidth, tileHeight);
                    break;
            }
        }
    }

    /// <summary>
    /// 天气风暴的闪电：优先用原版 WCLBOLT1~3 的三帧动画，画布底边对准落点向上劈；
    /// 素材缺失时才退回程序化折线。落点再叠一圈快速衰减的青白色光晕。
    /// </summary>
    private void DrawLightning(Effect effect, float tileWidth, float tileHeight)
    {
        var (screenX, screenY) = TileToScreen(effect.X, effect.Y);
        var impactX = screenX + tileWidth / 2f;
        var impactY = screenY + tileHeight / 2f;
        var fade = 1f - MathF.Min(1f, effect.Age / effect.Duration);
        if (fade <= 0f)
            return;

        var boltIndex = (int)(effect.X * 13.7f + effect.Y * 7.3f) & int.MaxValue;
        var boltAnim = _weatherBoltAnims.Length > 0
            ? _weatherBoltAnims[boltIndex % _weatherBoltAnims.Length]
            : null;
        var boltTexture = boltAnim?.FrameAt(effect.Age);

        if (boltTexture is not null)
        {
            // 闪电从 7 格高度劈到地面，顶部被 7 格高的云层盖住；宽度略放大，更有雷暴感
            var boltHeight = 7f * TileHeight * Zoom;
            var boltWidth = boltTexture.Width * (boltHeight / boltTexture.Height) * 1.4f;
            Renderer.Draw(boltTexture, impactX - boltWidth / 2f, impactY - boltHeight,
                boltWidth, boltHeight, fade);
        }
        else
        {
            // 兜底：程序化折线，形状由落点坐标决定，不会每帧乱抖
            var seed = (int)(effect.X * 73856093f) ^ (int)(effect.Y * 19349663f) ^ 0x5bd1e995;
            float NextRandom()
            {
                seed = seed * 1664525 + 1013904223;
                return ((seed >> 8) & 0xFFFF) / 65535f;
            }

            var startY = MathF.Max(0f, impactY - 430f * Zoom);
            var startX = impactX + (NextRandom() - 0.5f) * 140f * Zoom;
            const int segments = 7;

            var previousX = startX;
            var previousY = startY;

            Renderer.BeginLineBatch();
            for (var i = 1; i <= segments; i++)
            {
                var t = i / (float)segments;
                var nextX = startX + (impactX - startX) * t
                    + (i < segments ? (NextRandom() - 0.5f) * 48f * Zoom : 0f);
                var nextY = startY + (impactY - startY) * t;

                Renderer.AddLine(previousX, previousY, nextX, nextY, 5f, 0.35f, 0.72f, 1f, 0.28f * fade);
                Renderer.AddLine(previousX, previousY, nextX, nextY, 1.6f, 0.88f, 0.97f, 1f, 0.95f * fade);

                previousX = nextX;
                previousY = nextY;
            }
            Renderer.EndLineBatch();
        }

        // 落点光晕：一圈快速衰减的青白色亮斑
        var glowWidth = 40f * Zoom;
        var glowHeight = 18f * Zoom;
        Renderer.Fill(impactX - glowWidth / 2f, impactY - glowHeight / 2f,
            glowWidth, glowHeight, 0.65f, 0.92f, 1f, 0.32f * fade);
    }

    /// <summary>
    /// 抛出的弹壳：从炮塔侧面弹出后按重力落地，快消失时淡出。
    /// Casing= 配了 vxl 就画小模型并按翻滚角取朝向；没配素材时画一颗程序化黄铜弹壳。
    /// </summary>
    private void DrawCasing(Effect effect, float tileWidth, float tileHeight)
    {
        var (screenX, screenY) = TileToScreen(effect.X, effect.Y);
        var x = screenX + tileWidth / 2f;
        var y = screenY + tileHeight / 2f - effect.Altitude * tileHeight - GroundLift(effect.X, effect.Y);

        if (effect.Anim is { Length: > 0 } artName
            && _casingSprites.TryGetValue(artName, out var sprites) && sprites.Length > 0)
        {
            // 翻滚角折算成朝向索引，弹壳在空中会一路翻着转
            var index = (int)MathF.Round(effect.Spin / (MathF.PI * 2f) * sprites.Length);
            var sprite = sprites[((index % sprites.Length) + sprites.Length) % sprites.Length];
            var scale = Zoom * 0.5f;
            Renderer.Draw(sprite.Texture,
                MathF.Round(x - sprite.AnchorX * scale), MathF.Round(y - sprite.AnchorY * scale),
                sprite.Texture.Width * scale, sprite.Texture.Height * scale);
            return;
        }

        // 程序化弹壳：一小颗黄铜色方块，落地后随年龄淡出
        var alpha = Math.Clamp((1f - effect.Progress) * 3f, 0f, 1f);
        var size = MathF.Max(3f, 4f * Zoom);
        Renderer.Fill(MathF.Round(x), MathF.Round(y), size, size * 0.5f, 0.88f, 0.72f, 0.28f, alpha);
    }

    /// <summary>
    /// 坠机撕下来的翼片：一小块金属板，在空中翻滚着落地，落地后先停住再淡出。
    /// 翻滚用投影宽度模拟——转到侧面对镜头时只剩一条窄边，翻过来又重新展开。
    /// </summary>
    private void DrawWingShard(Effect effect, float tileWidth, float tileHeight)
    {
        var (screenX, screenY) = TileToScreen(effect.X, effect.Y);
        var x = screenX + tileWidth / 2f;
        var y = screenY + tileHeight / 2f - effect.Altitude * tileHeight - GroundLift(effect.X, effect.Y);
        var fade = Math.Clamp((1f - effect.Progress) * 2.2f, 0f, 1f);
        if (fade <= 0f)
            return;

        var length = MathF.Max(5f, effect.Size * tileWidth * 1.3f);
        var halfLength = length * 0.5f;
        var halfWidth = length * 0.16f * MathF.Max(0.18f, MathF.Abs(MathF.Cos(effect.Spin * 1.6f)));

        var dirX = MathF.Cos(effect.Spin);
        var dirY = MathF.Sin(effect.Spin) * 0.6f;
        var dirLength = MathF.Max(0.001f, MathF.Sqrt(dirX * dirX + dirY * dirY));
        var ux = dirX / dirLength;
        var uy = dirY / dirLength;
        var vx = -uy;
        var vy = ux;

        var p1x = x - ux * halfLength + vx * halfWidth;
        var p1y = y - uy * halfLength + vy * halfWidth;
        var p2x = x + ux * halfLength + vx * halfWidth;
        var p2y = y + uy * halfLength + vy * halfWidth;
        var p3x = x + ux * halfLength - vx * halfWidth;
        var p3y = y + uy * halfLength - vy * halfWidth;
        var p4x = x - ux * halfLength - vx * halfWidth;
        var p4y = y - uy * halfLength - vy * halfWidth;

        // 翼片落地前拖一小截深色烟痕，空中翻滚的轨迹更明显
        if (effect.Altitude > 0.02f)
            Renderer.DrawLine(x - effect.VelocityX * tileWidth * 0.12f,
                y - effect.VelocityY * tileHeight * 0.12f, x, y,
                MathF.Max(1f, 1.8f * Zoom), 0.22f, 0.22f, 0.24f, fade * 0.35f);

        // 上下两半用深浅两色，翻滚时能看出金属板的厚度
        Renderer.FillTriangle(p1x, p1y, p2x, p2y, p3x, p3y,
            0.82f, 0.84f, 0.86f, fade * 0.95f);
        Renderer.FillTriangle(p1x, p1y, p3x, p3y, p4x, p4y,
            0.5f, 0.52f, 0.55f, fade * 0.95f);
    }

    /// <summary>
    /// 画一发在飞的抛射体：
    /// 1. 抛射体登记了 .vxl 就画体素小模型（可随飞行方向旋转，如坦克炮弹）；
    /// 2. 登记了 .shp 就按飞行进度播帧（如导弹尾焰）；
    /// 3. 两者都没有就退回引擎内置曳光弹；
    /// 另外按 Trail= 画一条由远到近淡出的烟尾，Arcing / Missile 会自动抬高飞行高度。
    /// </summary>
#if !NEX_BETA
    private void DrawProjectile(Shell shell, float tileWidth, float tileHeight)
    {
        var to = TileToScreen(shell.X, shell.Y);

        var projectile = shell.Projectile;
        var liftTiles = shell.Altitude + (projectile is { Kind: ProjectileKind.Missile } ? 0.35f : 0.40f);
        var headX = to.X + tileWidth / 2f;
        // 弹头也跟着地面高度走：打在台地上或从台地上打出去的炮弹不会整条贴在山脚
        var headY = to.Y + tileHeight / 2f - liftTiles * tileHeight - GroundLift(shell.X, shell.Y);

        if (projectile is { Trail: true })
            DrawProjectileTrail(shell, tileWidth, tileHeight, liftTiles);

        if (projectile is null)
        {
            DrawShellTracer(shell, tileWidth, tileHeight);
            return;
        }

        // 隐形弹道只留烟尾，不画本体
        if (projectile.Invisible)
            return;

        if (_projectileSprites.TryGetValue(projectile.Name, out var sprites) && sprites.Length > 0)
        {
            var facing = projectile.Rotates ? FacingTowards(shell, sprites.Length) : 0;
            var sprite = sprites[((facing % sprites.Length) + sprites.Length) % sprites.Length];
            var scale = Zoom * projectile.Scale;
            Renderer.Draw(sprite.Texture,
                MathF.Round(headX - sprite.AnchorX * scale),
                MathF.Round(headY - sprite.AnchorY * scale),
                sprite.Texture.Width * scale, sprite.Texture.Height * scale);
            return;
        }

        if (_projectileAnims.TryGetValue(projectile.Name, out var anim) && anim.Frames.Length > 0)
        {
            // 整段 SHP 摊到整段飞行上：起飞时是第一帧，命中时正好播完
            var age = shell.Progress * anim.Frames.Length * anim.Rate;
            var frame = anim.FrameAt(age);
            if (frame is not null)
            {
                var scale = Zoom * projectile.Scale;
                Renderer.Draw(frame, MathF.Round(headX - frame.Width * scale / 2f),
                    MathF.Round(headY - frame.Height * scale / 2f),
                    frame.Width * scale, frame.Height * scale);
            }

            return;
        }

        // 素材没加载成功：退回曳光，至少还能看出弹道
        DrawShellTracer(shell, tileWidth, tileHeight);
    }

    /// <summary>导弹烟尾：按采样点由旧到新逐渐变粗变亮，末端用柔边圆点避免方块感。</summary>
    private void DrawProjectileTrail(Shell shell, float tileWidth, float tileHeight, float liftTiles)
    {
        var trail = shell.Trail;
        for (var i = 0; i < trail.Count; i++)
        {
            var strength = (i + 1f) / trail.Count;
            var point = TileToScreen(trail[i].X, trail[i].Y);
            var px = point.X + tileWidth / 2f;
            var py = point.Y + tileHeight / 2f - liftTiles * tileHeight * 0.8f
                - GroundLift(trail[i].X, trail[i].Y);
            var size = (2f + 5f * strength) * Zoom;

            Renderer.FillGlow(px, py, size, size, 0.64f, 0.62f, 0.60f, 0.42f * strength);
        }
    }

    /// <summary>引擎内置曳光：没有登记抛射体素材时的兜底表现。</summary>
    private void DrawShellTracer(Shell shell, float tileWidth, float tileHeight)
    {
        var from = TileToScreen(shell.StartX, shell.StartY);
        var to = TileToScreen(shell.X, shell.Y);

        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        var length = MathF.Max(1f, MathF.Sqrt(dx * dx + dy * dy));

        // 弹头抬高到车体中线，尾巴朝发射点拖出一串逐渐变暗的光点；同样按地面高度抬起
        var headX = to.X + tileWidth / 2f;
        var headY = to.Y + tileHeight / 2f - 12f - GroundLift(shell.X, shell.Y);
        var trailX = dx / length;
        var trailY = dy / length;

        // 轻武器（步枪/机枪）的弹道是贴着地面的一线细光，点更小、更密、拖得更短；
        // 坦克炮弹才用原来那种粗、长、带明显弹头的曳光
        var smallArms = shell.SmallArms;
        var points = smallArms ? 4 : 8;
        var spacing = smallArms ? 3.5f : 7f;
        var headSize = smallArms ? 2.5f : 6f;
        var stepFade = smallArms ? 0.20f : 0.115f;

        for (var i = points - 1; i >= 0; i--)
        {
            // i=0 是弹头，越往后越暗越细
            var fade = 1f - i * stepFade;
            var px = headX - trailX * i * spacing;
            var py = headY - trailY * i * spacing;
            var size = headSize - i * (headSize / (points + 2f));

            Renderer.Fill(px - size / 2f, py - size / 2f, size, size,
                1f, 0.80f * fade + 0.12f, 0.30f * fade, fade);
        }
    }

    /// <summary>飞行方向对应的朝向序号，用于给体素抛射体挑一张随方向旋转的精灵。</summary>
    private static int FacingTowards(Shell shell, int facings)
    {
        var dx = shell.TargetX - shell.StartX;
        var dy = shell.TargetY - shell.StartY;
        var angle = MathF.Atan2(dy, dx);
        return (int)MathF.Round(angle / (MathF.PI * 2f) * facings);
    }

#endif
    /// <summary>
    /// 把一段原版动画按已经过的时间贴到格子上：SHP 画布中心对齐格子中心，
    /// 与 smudge 的定位规则一致。scale 在这里统一处理大小号爆炸的差异。
    /// </summary>
    private void DrawAnimSequence(AnimSequence? anim, float tileX, float tileY, float age,
        float scale, float alpha, float screenLift = 0f)
    {
        var texture = anim?.FrameAt(age);
        if (texture is null)
            return;

        var tile = TileToScreen(tileX, tileY);
        var tileWidth = TileWidth * Zoom;
        var tileHeight = TileHeight * Zoom;
        var drawWidth = texture.Width * Zoom * scale;
        var drawHeight = texture.Height * Zoom * scale;
        var left = tile.X + (tileWidth - drawWidth) / 2f;
        if (left + drawWidth < 0f || left > Width) return;
        // 爆炸、枪口火光与低空云都贴着自己的格子，同样随地形高度抬升
        var top = tile.Y + (tileHeight - drawHeight) / 2f - screenLift - GroundLift(tileX, tileY);

        if (top + drawHeight < 0f || top > Height)
            return;

        Renderer.Draw(texture, left, top, drawWidth, drawHeight, alpha);
    }

    /// <summary>旧坠机过程的独立拖烟，不受载具血量和受损烟时长控制。</summary>
    private void DrawCrashSmoke(float centerX, float topY, int phaseSeed)
    {
        var phase = _elapsed * 0.5f + phaseSeed * 0.37f;

        for (var i = 0; i < 5; i++)
        {
            var progress = (phase + i * 0.2f) % 1f;

            // 烟柱要升得比耐久条更高，否则永远糊在血条上
            var rise = progress * 52f;
            var drift = progress * 11f;
            var size = 11f + progress * 26f;
            var alpha = (1f - progress) * 0.78f;

            // 深色烟团打底，里面再叠一团浅灰，远看才有体积感。
            // 用径向渐隐的圆团而不是菱形，烟团边缘才是柔和的一圈，不是硬角方块。
            Renderer.FillGlow(centerX - drift * 0.6f, topY - rise, size * 1.15f, size * 0.62f,
                0.13f, 0.12f, 0.11f, alpha);
            Renderer.FillGlow(centerX - drift, topY - rise - size * 0.15f, size * 0.72f, size * 0.40f,
                0.42f, 0.40f, 0.38f, alpha * 0.9f);
        }
    }

    private void DrawStructureHealthBar(Structure structure, float centerX, float topY)
    {
        var barWidth = MathF.Max(44f, structure.Width * TileWidth * Zoom * 0.55f);
        const float barHeight = 5f;

        var x = centerX - barWidth / 2f;
        var y = topY - 10f;
        var ratio = MathF.Max(0f, structure.Hp / structure.MaxHp);

        Renderer.Fill(x - 1f, y - 1f, barWidth + 2f, barHeight + 2f, 0.04f, 0.04f, 0.04f, 0.85f);

        // 过半为绿色，残血转红，和单位血条的心智一致
        var healthy = ratio > 0.5f;
        Renderer.Fill(x, y, barWidth * ratio, barHeight,
            healthy ? 0.30f : 0.88f, healthy ? 0.85f : 0.32f, 0.35f, 0.95f);
    }

    /// <summary>
    /// 飞机爬到巡航高度时的绘制倍率：飞在天上的飞机看起来最大。
    /// </summary>
    private const float AircraftFullAltitudeScale = 1.25f;

    /// <summary>
    /// 停在航母甲板上的飞机倍率：甲板空间有限，画小一点三架才排得开。
    /// </summary>
    private const float CarrierDeckScale = 0.6f;

    /// <summary>
    /// 飞机停靠时的影子倍率：影子比本体收得更小，看起来才像贴地的一层薄影。
    /// </summary>
    private const float AircraftDockedShadowScale = 0.6f;

    /// <summary>
    /// 飞机爬到巡航高度时的影子倍率：随高度从停靠 60% 逐渐长到 80%。
    /// </summary>
    private const float AircraftCruiseShadowScale = 0.8f;

    /// <summary>
    /// 直升机的影子倍率：直升机本体不随高度放大，影子固定按 75% 绘制。
    /// </summary>
    private const float AircraftHelicopterShadowScale = 0.75f;

    /// <summary>
    /// 空中飞机在迷雾之后绘制：高空机型的本体在屏幕上离脚点很远，容易落进未探索或压暗的格子，
    /// 被黑雾整架吞掉。这里在迷雾绘制之后重画空中的飞机，敌方仍受可见性过滤。
    /// </summary>
    private void DrawAirborneAircraftOverFog()
    {
        // 复用同一帧的可见性和空中排序，避免补画按出生顺序反转前后关系。
#if NEX_BETA
        bool append=false;
#endif
        foreach (var item in _drawOrder)
        {
            if (!item.Air || item.Unit is not {} unit || (unit.IsDead && !unit.IsCrashing)) continue;

#if NEX_BETA
            if (_windDepthScale>0)
            {
                if (!append) { Renderer.ResumeWindSurfaces(); append=true; }
                Renderer.WindDistance(WeatherOverlay.WindDepth(item, _weatherOverlay.WindSceneDepth, _windDepthScale));
            }
#endif
#if NEX_BETA
            DrawTerrainUnit(unit, item.DrawSlot, false);
#else
            DrawUnit(unit, item.DrawSlot);
#endif
        }
#if NEX_BETA
        if (append) Renderer.EndWindSurfaces();
#endif
    }

    private VoxelSprite UnitSprite(Unit unit, string artKey, VoxelSprite[] sprites, bool wrecked, int frameIndex)
    {
        return wrecked && _wreckSprites.TryGetValue(artKey, out var wreckSprites)
            ? wreckSprites.Get(unit.Facing)
            : PartSprite(_unitArts, _voxelSprites, artKey, frameIndex, unit.Facing) ?? sprites[unit.Facing];
    }

#if NEX_BETA
    private readonly List<(Unit Unit,float X,float Y,bool Selected)> _unitLabels = new();
#else
    private readonly List<(Unit Unit,float X,float Y,float Top,bool Selected)> _unitLabels = new();
#endif
    private readonly List<(Structure Building,float X,float Y,bool Constructing)> _buildingLabels = new();

    private void DrawForeground()
    {
#if NEX_BETA
        _airPass = true;
#endif
        DrawAirborneAircraftOverFog();
#if NEX_BETA
        _airPass = false;
#endif

        DrawSceneLabels();
    }

    private void DrawSceneLabels()
    {
#if NEX_BETA
        if (FlightUI && _avHidden) return;
        DrawRepairWrenches();
#endif
        foreach (var (building,x,y,constructing) in _buildingLabels)
            if (constructing) DrawConstructionBar(building,x,y);
            else
            {
#if NEX_BETA
                if(building.PrimaryExit && building.Owner==PlayerOwner && !_observing)
                {
                    var badge=new OpsCanvas(Input,Width,Height,Renderer,1);
                    Renderer.Fill(x-23,y-35,46,21,.03f,.08f,.1f,.88f);
                    badge.Text("主厂",x,y-34,14,(255,220,110),1,.5f);
                }
                if(building!=_world.SelectedStructure)continue;
#endif
                DrawStructureHealthBar(building,x,y);
            }
#if !NEX_BETA
        foreach (var label in _unitLabels)
        {
            if (label.Unit.Rank > 0) DrawRankInsignia(label.Unit, label.X, label.Y);
            if (label.Selected) DrawSelectedUnitLabels(label.Unit, label.X, label.Top);
        }
#endif
    }

#if !NEX_BETA
    private void DrawSelectedUnitLabels(Unit unit, float feetX, float topY)
    {
        // 只有玩家自己选中时才显示血条：敌方单位无论受伤与否都不露血量，
        // 未选中的己方单位不常驻血条。
        if (unit.Owner == PlayerOwner)
            DrawHealthBar(unit, feetX, topY);

        // 选中的矿车在血条上方再挂一条采矿条，按载矿量填充，一眼看出采了多少、有没有满载
        if (unit.Owner == PlayerOwner && unit.Type == "harv")
            DrawHarvestBar(unit, feetX, topY);

        // 选中的运输船在血条上方铺一片载员格：每格 1 点载员容量，
        // 装进去的单位按各自的 Size 点亮对应格数，一眼看出船舱装了多少
        if (unit.Owner == PlayerOwner && unit.CargoCapacity > 0)
            DrawCargoGrid(unit, feetX, topY);

        // 选中且已存进编队时，在血条右侧标出编队号，一眼能看出哪几个是自己的队伍
        {
            var group = _world.ControlGroupIndexOf(unit);
            if (group > 0)
            {
                var badgeX = feetX + 23f;
                var badgeY = topY - 13f;
                Renderer.Fill(badgeX - 1f, badgeY - 1f, 8f, 12f, 0.06f, 0.06f, 0.06f, 0.80f);
                DrawNumber(group % 10, badgeX, badgeY, 2f, 1f, 0.86f, 0.32f);
            }
        }
    }

#endif

    private void DrawUnitShadow(Unit unit, int slot)
    {
#if NEX_BETA
        float airborneShadow = 0;
        if (unit.ExternallyLifted || unit.RightingAfterVortex)
        {
            var wind=unit.RenderVortexPose(_battleClock.Fraction);
            airborneShadow=unit.ExternallyLifted ? 1 : wind.Contact;
            var ground=SurfaceFeetPosition(unit);
            var shift=WindGroundOffset(unit,wind)*Zoom;
            ground.X+=shift.X;
            ground.Y+=shift.Y;
            float h=unit.RenderWindHeight(_battleClock.Fraction)+wind.Bounce;
            float width=(unit.IsVehicle?21:9)*Zoom*(1+.002f*h);
            Renderer.FillGlow(ground.X+h*.13f*Zoom,ground.Y+h*.08f*Zoom,width,width*.48f,
                .025f,.023f,.018f,.54f*airborneShadow/(1+.009f*h));
            if(airborneShadow>=1)return;
        }
#endif
        if (unit.IsDockedOnCarrier || (unit.DisguiseBlend >= .999f && !unit.IsDead)) return;
#if NEX_BETA
        var artKey = slot == 0 ? FiringArt(unit, ArtKeyOf(unit)) : _unitRows[slot].Key;
#else
        var artKey = ArtKeyOf(unit);
#endif
        float unitAlpha = 1f - unit.DisguiseBlend;
#if NEX_BETA
        if (ShadowArt(slot, artKey, out var solidArt))
        {
            if (unit.HasAirframeFailure || unit.IsSubmarine) return;
            if (unit.IsVehicle && (!unit.IsDead || unit.IsCrashing || _fleet.ContainsKey(unit)))
            {
                DrawContactShadow(unit, solidArt, unitAlpha*(1-airborneShadow), slot);
                return;
            }
        }
#endif
#if NEX_BETA
        var (feetX, feetY) = slot == 0 ? FeetPosition(unit) : _unitRows[slot].Feet;
#else
        var (feetX, feetY) = FeetPosition(unit);
#endif
#if NEX_BETA
        if (SpriteWaterShadow(unit) is { Z: >0 } water)
        {
            var art=GetArt(unit);
            if(art.ContactShadow(SelectFrame(unit,art)) is {} mask)
                DrawNavalContact(mask,(feetX,feetY+water.W*Zoom),unitAlpha*(1-airborneShadow),water.Z);
            return;
        }
#endif
        float scale = Zoom;
        if (_voxelSprites.TryGetValue(artKey, out var sprites))
        {
            float groundX = MathF.Round(feetX), groundY = MathF.Round(feetY);
            bool wrecked = unit.IsVehicle && unit.IsDead && !unit.IsCrashing;
            int frameIndex = wrecked ? 0 : VoxelFrameIndex(unit);
            var sprite = UnitSprite(unit,artKey,sprites,wrecked,frameIndex);
            float bodyScale = scale * AircraftDrawScale(unit);
            // 飞机的影子随高度往右下方拉开并变淡：太阳在左上，飞得越高投影离机身越远，
            // 配合高度线一眼就能分辨低空/中空/高空
            var shadowShiftX = 0f;
            var shadowShiftY = 0f;
            // 影子透明度本身已乘上伪装淡出系数：车体淡出时影子一起淡，不会留下一块突兀的暗影
            var shadowAlpha = unitAlpha;
            // 飞机影子大小与本体分离：停靠时 60%，随高度升到巡航高度逐渐增大到 80%。
            // 坠毁中的飞机也照常投影：影子跟着它一路往地面方向斜过去，直到坠地
            var aircraftShadowScale = 1f;
            if (unit.IsAircraft && (!unit.IsDead || unit.IsCrashing))
            {
                var altitudeFraction = unit.FlightAltitude > 0.01f
                    ? Math.Clamp(unit.Altitude / unit.FlightAltitude, 0f, 1f)
                    : 0f;
                aircraftShadowScale = unit.IsHelicopter
                    ? AircraftHelicopterShadowScale
                    : AircraftDockedShadowScale
                        + (AircraftCruiseShadowScale - AircraftDockedShadowScale) * altitudeFraction;

                if (unit.Altitude > 0.01f)
                {
                    shadowShiftX = AircraftShadowShiftX(unit);
                    shadowShiftY = AircraftShadowShiftY(unit);
                    shadowAlpha = (1f - 0.35f * altitudeFraction) * unitAlpha;
                }
            }

            // 影子按锚点（脚下落点）缩放：缩小时影子仍以地面落点为中心，不会偏向车体一侧
            var shadowScale = unit.IsAircraft && (!unit.IsDead || unit.IsCrashing)
                ? scale * aircraftShadowScale
                : bodyScale;

            // 顶视影子：把整台模型从上往下竖直投到地面，得到的是俯视轮廓（车顶、履带、炮塔底座都压到同一平面），
            // 原版地面上的黑影就是这么来的。侧视剪影无论怎么平移、压扁，都会从车体两侧露出中段最宽的那一圈，
            // 看起来像旁边多贴了一层半透明的车皮，所以载具和直升机统一改用它
            VoxelSprite? topShadow = null;
            if (!wrecked && _unitArts.TryGetValue(artKey, out var groundArt))
                topShadow = groundArt.GetGroundShadow(frameIndex, unit.Facing);
#if NEX_BETA
            else if (!wrecked && unit.IsVehicle && !unit.IsAircraft && !unit.IsNaval && !unit.IsHovering
                && _meshGroundShadows.TryGetValue(artKey, out var meshShadow))
            {
                topShadow = meshShadow[unit.Facing];
                shadowAlpha *= 1f - airborneShadow;
            }
#endif

            var shadowTexture = topShadow?.Shadow ?? sprite.Shadow;
            var shadowAnchorX = topShadow?.AnchorX ?? sprite.AnchorX;
            var shadowAnchorY = topShadow?.AnchorY ?? sprite.AnchorY;

            // 本体影子按原版打法：整块剪影纵向压扁贴地，再朝左下错开几个像素，
            // 只从车体轮廓底下露出一条黑影，而不是把整辆车的立体剪影原样挪下来。
            // 直升机的顶视影子、空中飞机的斜投影本来就是从上方投下来的平面轮廓，
            // 再压扁会变成一摊横向拉长的椭圆，这两类保持原比例
            var bodyShadowSquash = topShadow is not null || (unit.IsAircraft && unit.Altitude > 0.01f)
                ? 1f
                : ShadowSquash;
            var shadowY = groundY;
            var shift = sprite.MeshShift.GetValueOrDefault();
            var shadowLeft = sprite.ProjectOrigin(groundX + (shift.X - shadowAnchorX) * shadowScale + ShadowOffsetX + shadowShiftX);
            var shadowTop = sprite.ProjectOrigin(shadowY + (shift.Y - shadowAnchorY) * shadowScale * bodyShadowSquash + ShadowOffsetY + shadowShiftY);
            Renderer.Draw(shadowTexture, shadowLeft, shadowTop,
                shadowTexture.Width * shadowScale, shadowTexture.Height * shadowScale * bodyShadowSquash,
                shadowAlpha * ObjectShadowAt(groundX + shadowShiftX, groundY + shadowShiftY));
        }
        else if (TryGetSequenceArt(InfantryVisual(unit), out var sequence))
        {
            float originX = MathF.Round(feetX), originY = MathF.Round(feetY);
            var direction = SequenceDirection(unit.Facing, sequence.Directions);
            var (action, frame) = SelectSequenceFrame(unit, sequence);
            var anchorX = action.AnchorX(frame, direction) * scale;
            var anchorY = action.AnchorY(frame, direction) * scale;
            // 影子是半分辨率剪影：放大一倍后纵向压扁一半贴地，和体素载具的影子同一套观感
#if NEX_BETA
            if (action.Shadow is { } shadow && Immersion(unit)<.1f)
#else
            if (action.Shadow is { } shadow)
#endif
            {
                var shadowWidth = action.ShadowCellWidth * 2f * scale * ShadowScale;
                var shadowHeight = action.ShadowCellHeight * 2f * scale * ShadowSquash * ShadowScale;
                Renderer.DrawRegion(shadow,
                    direction * action.ShadowCellWidth, 0, action.ShadowCellWidth, action.ShadowCellHeight,
                    originX - anchorX + ShadowOffsetX
                        - action.ShadowCellWidth * 2f * scale * (ShadowScale - 1f) * 0.5f,
                    originY - anchorY * ShadowSquash + ShadowOffsetY
                        - action.ShadowCellHeight * 2f * scale * ShadowSquash * (ShadowScale - 1f) * 0.5f,
                    shadowWidth, shadowHeight, ObjectShadowAt(feetX, feetY));
            }
        }
    }

#if NEX_BETA
    private AnimSequence? _gatherAnimation;

    private void LoadGatherAnimation(Ra2AssetLibrary library, Palette palette, RuleRow? row)
    {
        if (_gatherAnimation is {} old)
            foreach (var texture in old.Frames) texture.Dispose();
        _gatherAnimation = null;
        if (GatherClip(library, row) is {} clip)
            _gatherAnimation = AnimSequence.Load(library, palette, clip.File, clip.Rate);
    }

    internal static (string File, float Rate)? GatherClip(Ra2AssetLibrary library, RuleRow? row)
    {
        string file = row?["GatherAnim"]?.Trim() ?? "oregath.shp";
        if (file.Length == 0 || library.LoadShp(file) is not {} shp ||
            shp.Frames.Count == 0 || shp.Frames.Count % 8 != 0) return null;
        float fps = row?.Value("GatherFPS", 15, 1, 60) ?? 15;
        return (file, 1f / fps);
    }

    // World +X projects southeast. SHP bands run counterclockwise from screen north.
    internal static int DirectionalFrame(int facing, float age, float rate, int frameCount)
    {
        int band = (5 - SequenceDirection(facing, 8)) & 7;
        int length = frameCount / 8;
        return band * length + (int)(age / rate) % length;
    }

    private void DrawGatherFrame(Texture frame, float x, float y)
    {
        float w = frame.Width * Zoom, h = frame.Height * Zoom;
        Renderer.Draw(frame, MathF.Round(x) - w / 2, MathF.Round(y) - h / 2, w, h, 1f);
    }
#endif

    private void DrawUnit(Unit unit, int slot)
    {
        // 绘制、拾取与占地框架共用同一个脚底锚点，画出来的脚底和逻辑格心才对得上
#if NEX_BETA
        var (feetX, feetY) = slot == 0 ? FeetPosition(unit) : _unitRows[slot].Feet;
#else
        var (feetX, feetY) = FeetPosition(unit);
#endif

#if NEX_BETA
        if (unit.State == UnitState.Moving && !unit.IsAircraft && !unit.ExternallyLifted
            && !unit.IsSubmarine && !unit.IsDead && !unit.IsLoaded && unit.DisguiseBlend < .01f
            && feetX >= 0 && feetX < SidebarLeft && feetY >= 0 && feetY < Height)
        {
            if (unit.Owner == PlayerOwner)
                _weatherOverlay.RegisterEventContact(feetX, feetY, unit.Id);
            if (!unit.IsHovering && !unit.IsNaval)
            {
                bool infantry = !unit.IsVehicle;
                _weatherOverlay.PoolContact(feetX, feetY, unit.Id, infantry);
                if (unit.Owner == PlayerOwner)
                    RecordSnowContact(unit,feetX,feetY,slot);
            }
        }
#endif
        // 幻影坦克伪装成型：整辆车换成选定的伪装形态（树 / 单位 / 建筑），不画车体、炮塔与血条；
        // 过渡期间仍照常画车，最后再把半透明的伪装叠上去，形成伪装与车体互相淡入淡出的效果
        var disguiseBlend = unit.DisguiseBlend;
        if (disguiseBlend >= 0.999f && !unit.IsDead)
        {
            DrawMirageDisguise(unit, feetX, feetY, 1f);
            return;
        }

        bool selected = !_observing && _world.IsSelected(unit);
        float topY;
        (float X,float Y)? smokeOrigin = null;

        // 攻击指令闪烁用：记下这一帧画的精灵与落点，画完血条前统一叠加一次
        Texture? flashTexture = null;
        float flashLeft = 0f;
        float flashWidth = 0f;
        float flashHeight = 0f;

        // 动作图集的闪烁只取一格，不能像整张精灵那样贴整张图
        var flashRegion = false;
        float flashSrcX = 0f;
        float flashSrcY = 0f;
        float flashSrcWidth = 0f;
        float flashSrcHeight = 0f;

#if NEX_BETA
        var artKey = slot == 0 ? FiringArt(unit, ArtKeyOf(unit)) : _unitRows[slot].Key;
#else
        var artKey = ArtKeyOf(unit);
#endif
#if NEX_BETA
        if (unit.HasAirframeFailure && _unitArts.TryGetValue(artKey, out var broken))
        {
            if (_airPass == (unit.Altitude > .01f))
                DrawFailure(unit, broken);
            return;
        }
        Texture? frontGather = null;
        if (unit.Type == ProductCatalog.HarvesterType && !unit.IsDead && !unit.ExternallyLifted &&
            _gatherAnimation is {} gather && _world.MiningAge(unit) is float age)
        {
            int index = DirectionalFrame(unit.Facing, age, gather.Rate, gather.Frames.Length);
            var frame = gather.Frames[index];
            // North-facing suction passes behind the hull. Side and near bands cover the intake.
            if (index / (gather.Frames.Length / 8) is 0 or 1 or 7)
                DrawGatherFrame(frame, feetX, feetY);
            else frontGather = frame;
        }
        var figure = unit.AirFigure(_battleClock.Fraction);
        if (figure.Figure is WindFigure.Covered or WindFigure.Tumbling)
        {
            topY = feetY - 24f * Zoom;
            if (figure.Figure == WindFigure.Tumbling)
                DrawAirborneSoldier(unit, figure, feetX, feetY);
        }
        else if (FramePose(slot, unit, artKey, out var solidArt, out var model, out var projection))
        {
            DrawVehicle(unit, solidArt, model, projection, 1f - disguiseBlend, slot: slot);
            // 受损烟雾和卷起的浮尘共用这一帧的实际模型范围。
            bool dust=_weatherOverlay.ShedDust(unit);
            topY=0;
            if (unit.IsSmoking || unit.IsCrashing || dust || unit.IsAircraft && unit.VortexFire>0)
            {
                var bounds=solidArt.SolidBounds(FrameIndex(unit, slot),model*projection,PartLayout(unit));
                if (dust) _weatherOverlay.RecordHullWake(unit, bounds, 1-disguiseBlend);
                if (unit.IsSmoking || unit.IsAircraft && unit.VortexFire>0) smokeOrigin = VehicleSmokeOrigin(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
                topY=bounds.Top;
            }
        }
        else
#endif
        if (_voxelSprites.TryGetValue(artKey, out var sprites))
        {
            // 伪装过渡期让车体整体淡出：树与车身互相淡入淡出，而不是一层盖一层
            var unitAlpha = 1f - disguiseBlend;

            // 体素精灵用最近邻采样：落在小数像素上时，模型边缘会随位置逐帧跳到相邻像素，
            // 看起来就是载具行走时整体抖动。落点取整后车体、炮塔、炮管都锚在同一个整数点
            var groundY = MathF.Round(feetY);

            // 体素精灵是按 1 倍缩放烘焙的，滚轮缩放时按当前 Zoom 再缩放一次；
            // 最近邻采样保证放大后仍是清晰的像素块
            var scale = Zoom;

            // 载具阵亡后整辆车换成烧黑的那套贴图：车身、炮塔、炮管都压暗，
            // 残骸停在原地，直到世界层把它的寿命计满。
            // 被击落的飞机不算残骸：它还在空中坠毁，要照常画整架飞机（带浓烟与坠机姿态）
            var wrecked = unit.IsVehicle && unit.IsDead && !unit.IsCrashing;

            // 开火抖动：出弹后整车小幅晃动一下，很快平静（影子不动，只抖本体）
            var hullJolt = wrecked ? (X: 0f, Y: 0f) : HullShake(unit, scale);

            // 悬浮单位（机器人坦克、气垫登陆艇）整体抬离地面：本体加一点正弦浮动，影子留在原地，
            // 抬起的本体和脚下的影子分开，才有「浮在空中」的观感
            var hoverLift = 0f;
            if (unit.IsHovering && !unit.IsDead)
            {
                var bob = MathF.Sin(_elapsed * 3.2f + unit.Id * 0.7f) * 2f;
                hoverLift = Unit.HoverHeight * TileHeight * Zoom + bob * Zoom;
            }

            // 飞机按当前高度整体抬离地面：脚下影子留在原地，飞机看起来真的飞在空中；
            // 被击落的残骸落回地面，不再抬升。停在航母甲板上的飞机要再抬高一层，
            // 否则会画在吃水线附近，看起来像插在船体里
            hoverLift += AircraftHoverLift(unit);

            // 被爆炸震歪：整车朝冲击方向歪一点（纵向压扁 + 顺冲击方向位移），
            // 倾斜量由 Unit.Tilt 给，随时间自动回正
            var tilt = unit.Tilt;
            var tiltScale = 1f - 0.22f * tilt;

            // 碾压后仰：压到目标的一瞬间整车纵向拉长，配合下面的抬升一起读作车身顶了一下
            var crushLift = unit.CrushLift;
            tiltScale *= 1f + 0.10f * crushLift;
            var tiltShift = 2.6f * tilt * scale;
            var tiltX = MathF.Cos(unit.TiltAngle) * tiltShift;
            var tiltY = MathF.Sin(unit.TiltAngle) * tiltShift * 0.5f;

            var groundX = MathF.Round(feetX);
            var originX = MathF.Round(feetX + hullJolt.X + tiltX);

            var originY = MathF.Round(groundY - hoverLift + hullJolt.Y + tiltY
                - crushLift * 4f * scale);

            // 多帧模型（MOD 的行走/展开动画）按当前帧取精灵，普通单帧载具恒为第 0 帧；
            // 残骸固定用烧黑的第 0 帧，不再播放动画
            var frameIndex = wrecked ? 0 : VoxelFrameIndex(unit);

            var sprite = UnitSprite(unit,artKey,sprites,wrecked,frameIndex);

            // 飞机转弯压坡度：以前按「当前帧 × 当前朝向 × 坡度档 × 俯仰档」重新烘焙一张
            // 三维姿态图，一张大模型（飞艇级）要十几 MB、单帧卡五十多毫秒，转弯时每秒要烘好几张，
            // 对局进行一会儿就会持续掉帧。这里改成对已经烘好的精灵做一次二维斜切与纵向缩放，
            // 观感仍是机身朝一侧压过去、机头抬起/下压，但不再有运行时烘焙。
            var bankShiftRatio = 0f;
            var pitchScaleRatio = 1f;
            var crashFlip = false;
            if (!wrecked && unit.IsAircraft && unit.Altitude > 0.01f)
            {
                bankShiftRatio = Math.Clamp(unit.BankAngle / Unit.MaxBankAngle, -1f, 1f);

                // 坠机时机头压得更狠：纵向压缩幅度放大，读作整架飞机在往下扎
                var pitchGain = unit.IsCrashing ? 0.26f : 0.06f;
                pitchScaleRatio = 1f + Math.Clamp(unit.PitchAngle / Unit.MaxPitchAngle, -1f, 1f) * pitchGain;

                // 长轴滚转：机身纵向压扁到一条线，越过 90° 后整张精灵上下翻转，
                // 在二维贴图上读作整架飞机绕机身长轴连续翻滚
                if (unit.IsCrashing && (unit.HasAirframeFailure || unit.CrashMode == CrashKind.Roll))
                {
                    var rollCos = MathF.Cos(unit.CrashRoll);
                    pitchScaleRatio *= MathF.Max(0.16f, MathF.Abs(rollCos));
                    crashFlip = rollCos < 0f;
                }
            }

            // 炮管后坐位移：影子与本体共用同一份，炮管退壳时影子跟着一起动
            var recoil = wrecked ? (X: 0f, Y: 0f) : BarrelRecoil(unit);

            // 飞机大小随高度变化：停在地面时按母港取基础倍率（机场 1 倍、航母甲板 0.6 倍，
            // 航母甲板窄，飞机画小一点才放得下三架），爬到巡航高度统一长到 1.25 倍，
            // 返航下降时再顺着同一条曲线收回基础倍率。
            var altitudeScale = AircraftDrawScale(unit);
            var bodyScale = scale * altitudeScale;

            // 倾斜与俯仰同样作用在高度上：锚点钉在地面，模型朝上缩短，读作车体歪向冲击方向、机头上下摆
            // 屏幕落点只舍入一次。偏心座圈跟随车体旋转，车身、炮组和拾取共用同一个落点。
            if (sprite.MeshShift is { } shift)
            {
                originX += shift.X * bodyScale;
                originY += shift.Y * bodyScale * tiltScale * pitchScaleRatio;
            }
            topY = sprite.ProjectOrigin(originY - sprite.AnchorY * bodyScale * tiltScale * pitchScaleRatio);
            flashTexture = sprite.Texture;
            flashLeft = sprite.ProjectOrigin(originX - sprite.AnchorX * bodyScale);
            flashWidth = sprite.Texture.Width * bodyScale;
            flashHeight = sprite.Texture.Height * bodyScale * tiltScale * pitchScaleRatio;

            // 压坡度：顶边横移，底边钉在地面落点上，看起来就是机身朝一侧斜过去
            var bankShift = MathF.Round(bankShiftRatio * sprite.Texture.Width * bodyScale * 0.16f);

            if (wrecked)
            {
                // 被掀翻的那一辆整张贴图上下颠倒，倒扣在地上
                Renderer.Draw(sprite.Texture, flashLeft, topY, flashWidth, flashHeight, 1f, unit.IsFlipped);

                // 残骸：炮塔被炸飞时由 DrawDetachedTurret 单独画在空中，
                // 没炸飞的留在车体上，但同样换成烧黑的贴图
                if (unit.TurretDetached)
                {
                    DrawDetachedTurret(unit);
                }
                else if (!unit.IsFlipped)
                {
                    DrawVoxelPart(_wreckTurrets, PartArtKeyOf(unit, _turretSprites), unit.TurretFacing,
                        originX, originY, scale);
                    DrawVoxelPart(_wreckBarrels, PartArtKeyOf(unit, _barrelSprites), unit.TurretFacing,
                        originX, originY, scale);
                }
            }
            else
            {
                // 共深度炮组只绘制一个合成精灵。其余载具保留既有分件与双管后坐路径。
                var turret = TurretSprite(unit, frameIndex, recoil, out bool combinedMount);

#if NEX_BETA
                _unitPicks.Sprite(unit, sprite.Texture.Coverage, flashLeft, topY, flashWidth, flashHeight,
                    shear: bankShift, flip: bankShift == 0 && crashFlip);
#endif
                if (bankShift != 0f)
                    Renderer.DrawSheared(sprite.DisplayTexture, flashLeft, topY, flashWidth, flashHeight,
                        bankShift, unitAlpha);
                else
                    Renderer.Draw(sprite.DisplayTexture, flashLeft, topY, flashWidth, flashHeight, unitAlpha,
                        crashFlip);
                DrawVoxelSprite(turret, originX, originY, scale, 0f, 0f, tiltScale, unitAlpha, unit);
                if (!combinedMount)
                {
                    if (_barrelHalves.TryGetValue(PartArtKeyOf(unit,_barrelSprites), out var barrelHalves))
                    {
                        // 双管：左右两根炮管各用自己的一套精灵与后坐位移，先开火的那根先退
                        var (lowRecoil, highRecoil) = SalvoRecoils(unit, scale);
                        DrawVoxelSprite(barrelHalves.Low[unit.TurretFacing], originX, originY, scale,
                            lowRecoil.X, lowRecoil.Y, tiltScale, unitAlpha, unit);
                        DrawVoxelSprite(barrelHalves.High[unit.TurretFacing], originX, originY, scale,
                            highRecoil.X, highRecoil.Y, tiltScale, unitAlpha, unit);
                    }
                    else
                    {
                        var barrel = PartSprite(_barrelArts, _barrelSprites, PartArtKeyOf(unit, _barrelSprites),
                            frameIndex, unit.TurretFacing);
                        DrawVoxelSprite(barrel, originX, originY, scale, recoil.X * scale, recoil.Y * scale,
                            tiltScale, unitAlpha, unit);
                    }
                }
            }
        }
        else if (TryGetSequenceArt(InfantryVisual(unit), out var sequence))
        {
            // 动作图集按 8 个朝向烘，32 向的朝向索引按比例折成 8 向
            var originX = MathF.Round(feetX);
            var originY = MathF.Round(feetY);
            var scale = Zoom;
            var direction = SequenceDirection(unit.Facing, sequence.Directions);

            var (action, frame) = SelectSequenceFrame(unit, sequence);
            var anchorX = action.AnchorX(frame, direction) * scale;
            var anchorY = action.AnchorY(frame, direction) * scale;

            topY = originY - anchorY;
            flashTexture = action.Atlas;
            flashRegion = true;
            flashSrcX = direction * action.CellWidth;
            flashSrcY = frame * action.CellHeight;
            flashSrcWidth = action.CellWidth;
            flashSrcHeight = action.CellHeight;
            flashLeft = originX - anchorX;
            flashWidth = action.CellWidth * scale;
            flashHeight = action.CellHeight * scale;

#if NEX_BETA
            DrawFootSoldier(unit,action.Atlas,flashSrcX,flashSrcY,flashSrcWidth,ref flashSrcHeight,
                flashLeft,ref topY,flashWidth,ref flashHeight,feetX,feetY,MathF.Min(30f,anchorY/scale));
#else
            Renderer.DrawRegion(action.Atlas,
                flashSrcX, flashSrcY, flashSrcWidth, flashSrcHeight,
                flashLeft, topY, flashWidth, flashHeight);
#endif
        }
        else
        {
            var art = GetArt(unit);
            var frameIndex = SelectFrame(unit, art);
            var texture = art.GetFrame(frameIndex);
            if (texture is null)
                return;

            var drawWidth = texture.Width * Zoom;
            var drawHeight = texture.Height * Zoom;

            // 画布是按所有动作统一裁的，站立帧底部留着一大截空像素。
            // 脚底基准按「动作段」固定，不跟着当前帧走：走路时抬腿的那几帧最低像素更高，
            // 逐帧对齐会把人整体往上顶一两像素，动作一循环就成了上下抖动。
            var drawX = MathF.Round(feetX - drawWidth / 2f);
            topY = MathF.Round(feetY - (texture.Height - InfantryAnchorInset(unit, art)) * Zoom);

            // 步兵影子直接来自原版素材帧，这里不再额外烘焙剪影。
            // 落点取整是因为纹理用最近邻采样，小数落点会让整张图逐帧在相邻像素间重采样，
            // 走动时轮廓与腿脚的明暗会整体闪动
#if NEX_BETA
            flashRegion=true;
            flashSrcWidth=texture.Width;
            flashSrcHeight=texture.Height;
            var bounds=texture.OpaqueBounds;
            DrawFootSoldier(unit,texture,0,0,texture.Width,ref flashSrcHeight,
                drawX,ref topY,drawWidth,ref drawHeight,feetX,feetY,bounds.Bottom-bounds.Top);
#else
            Renderer.Draw(texture, drawX, topY, drawWidth, drawHeight);
#endif

            flashTexture = texture;
            flashLeft = drawX;
            flashWidth = drawWidth;
            flashHeight = drawHeight;
        }

        // 玩家刚下达攻击指令时，被点中的目标整体加亮闪一下，表示指令已经受理
#if NEX_BETA
        if (frontGather != null) DrawGatherFrame(frontGather, feetX, feetY);
#endif
        var flash = _world.AttackFlashOf(unit);
#if NEX_BETA
        flash=MathF.Max(flash,unit.LoadFlash);
#endif
        if (flash > 0f && flashTexture is not null)
        {
            Renderer.BeginAdditive();
            if (flashRegion)
            {
                Renderer.DrawRegion(flashTexture, flashSrcX, flashSrcY, flashSrcWidth, flashSrcHeight,
                    flashLeft, topY, flashWidth, flashHeight, flash);
            }
            else
            {
                Renderer.Draw(flashTexture, flashLeft, topY, flashWidth, flashHeight, flash);
            }

            Renderer.EndAdditive();
        }

#if NEX_BETA
        if (figure.Dust > 0)
            DrawTumbleVeil(figure, feetX, feetY, unit.VortexSource);
        if (unit.IsVehicle && !unit.IsAircraft && !unit.IsNaval && !unit.IsHovering && !unit.IsDead)
            DrawVehicleWash(unit, feetX, feetY);
#endif
        // 步兵占地框架（G 键开关）：核对精灵脚底与逻辑格心是否对齐
        if (_showInfantryFootprint &&
#if NEX_BETA
            _weatherLab &&
#endif
            UnitCatalog.IsInfantry(unit.Type))
            DrawInfantryFootprint(unit, feetX, feetY);

        if (unit.IsDead)
        {
            // 坠毁中的飞机还在天上：不画血条与军衔，但照样拖一条浓烟往下栽，
            // 让玩家一眼看出这架飞机已经失控
            if (unit.IsCrashing)
                DrawCrashSmoke(feetX, topY + 4f, unit.Id);
            return;
        }


#if NEX_BETA
        if(unit.VortexFire>0)
        {
            var fire=unit.IsAircraft
                ? smokeOrigin ?? (X:feetX,Y:feetY-AircraftHoverLift(unit))
                : (X:feetX,Y:feetY-(unit.IsVehicle?15f:5f)*Zoom);
            DrawWindFire(fire.X,fire.Y,Zoom*(unit.IsVehicle?1.12f:.67f),unit.VortexFire,unit.Id);
        }
#endif
        if (unit.IsSmoking)
        {
            var source = smokeOrigin ?? (flashWidth > 0
                ? VehicleSmokeOrigin(flashLeft, topY, flashLeft + flashWidth, topY + flashHeight)
                : (X: feetX, Y: topY));
            DrawVehicleSmoke(unit, source.X, source.Y);
        }

        if (selected || unit.Rank > 0)
        {
#if NEX_BETA
            _unitLabels.Add((unit, feetX, feetY, selected));
#else
            _unitLabels.Add((unit, feetX, feetY, topY, selected));
#endif
        }

        // 伪装过渡：按当前进度把伪装形态叠在车体上，从透明逐渐盖满车身（显形时反过来渐渐消失），
        // 而不是在某一帧整辆车突然变成伪装形态
        if (disguiseBlend > 0.001f)
            DrawMirageDisguise(unit, feetX, feetY, disguiseBlend);
    }

    /// <summary>
    /// 被炸飞的炮塔：从车体位置沿抛物线飞到落点，落地后停在地面上，直到残骸寿命结束。
    /// 飞行进度直接由残骸的存活时间推出来，不需要额外的动画状态。
    /// </summary>
    private void DrawDetachedTurret(Unit unit)
    {
        var progress = Math.Clamp(unit.DeadTime / Unit.TurretFlightDuration, 0f, 1f);

        var worldX = unit.X + (unit.TurretLandX - unit.X) * progress;
        var worldY = unit.Y + (unit.TurretLandY - unit.Y) * progress;

        // 最高点在中段，落地时回到地面；落地后进度停在一，炮塔就一直留在落点
        var arc = MathF.Sin(progress * MathF.PI) * TurretFlightHeight * Zoom;

        var tile = TileToScreen(worldX, worldY);
        var originX = MathF.Round(tile.X + TileWidth * Zoom / 2f);
        var originY = MathF.Round(tile.Y + TileHeight * Zoom / 2f - arc);

        var facing = InterpolatedFacing(unit.TurretLaunchAngle, unit.TurretLandAngle, progress, Unit.TurretFacings);
        var scale = Zoom;

        DrawVoxelPart(_wreckTurrets, PartArtKeyOf(unit, _turretSprites), facing, originX, originY, scale);
        DrawVoxelPart(_wreckBarrels, PartArtKeyOf(unit, _barrelSprites), facing, originX, originY, scale);
    }

    /// <summary>从某个残骸表里取该类型、该朝向的一帧，锚在指定原点上绘制；缺素材时什么也不画。</summary>
    private void DrawVoxelPart(Dictionary<string, WreckArt> parts, string type, int facing,
        float originX, float originY, float scale)
    {
        if (!parts.TryGetValue(type, out var art))
            return;

        var sprite = art.Get(facing);
        Renderer.Draw(sprite.Texture, sprite.ProjectOrigin(originX - sprite.AnchorX * scale),
            sprite.ProjectOrigin(originY - sprite.AnchorY * scale),
            sprite.Texture.Width * scale, sprite.Texture.Height * scale);
    }

    /// <summary>按精灵自己的锚点绘制；offsetX/offsetY 是屏幕像素位移（炮管后坐用），scaleY 用于倾斜压缩。</summary>
    private void DrawVoxelSprite(VoxelSprite? sprite, float originX, float originY, float scale,
        float offsetX = 0f, float offsetY = 0f, float scaleY = 1f, float alpha = 1f, Unit? unit = null)
    {
        if (sprite is null)
            return;

        var x = sprite.ProjectOrigin(originX - sprite.AnchorX * scale + offsetX);
        var y = sprite.ProjectOrigin(originY - sprite.AnchorY * scale * scaleY + offsetY);
        var width = sprite.Texture.Width * scale;
        var height = sprite.Texture.Height * scale * scaleY;
        Renderer.Draw(sprite.DisplayTexture, x, y, width, height, alpha);
#if NEX_BETA
        if (unit != null) _unitPicks.Sprite(unit, sprite.Texture.Coverage, x, y, width, height);
#endif
    }

    /// <summary>
    /// 炮塔精灵：正在播放开火动画时按当前帧取 sreftur1~3 对应的一套，否则用静态炮塔。
    /// 动画帧没有对应精灵时（素材缺失）自动退回静态炮塔。
    /// </summary>
    private VoxelSprite? TurretSprite(Unit unit, int frameIndex, (float X, float Y) recoil, out bool combinedMount)
    {
        combinedMount = false;
        var key = PartArtKeyOf(unit,_turretSprites);
#if NEX_BETA
        if (_meshMountPoses.TryGetValue(key, out var poses))
        {
            combinedMount = true;
            // 逆变换等距投影，复用实际后坐量。炮塔转向与车身方向相互独立。
            float back = MathF.Sqrt(.5f * recoil.X * recoil.X + 2f * recoil.Y * recoil.Y);
            int last = poses.Length - 1;
            int index = Math.Clamp((int)MathF.Round(back / RecoilDistance * last), 0, last);
            return poses[index][unit.TurretFacing];
        }
#endif
        if (unit.TurretAnimationFrame >= 0
            && _turretAnimSprites.TryGetValue(key, out var stages)
            && unit.TurretAnimationFrame < stages.Length)
        {
            var sprites = stages[unit.TurretAnimationFrame];
            if (sprites.Length > 0)
                return sprites[((unit.TurretFacing % sprites.Length) + sprites.Length) % sprites.Length];
        }

        // IFV 按车内步兵换炮塔：0 号默认导弹炮塔走普通路径，1~3 号用单独装载的原版炮塔
        if (unit.IsIfv && unit.IfvMode > 0
            && _ifvModeTurrets.TryGetValue((key,unit.IfvMode), out var modeSprites) && modeSprites.Length > 0)
            return modeSprites[((unit.TurretFacing % modeSprites.Length) + modeSprites.Length) % modeSprites.Length];

        return PartSprite(_turretArts, _turretSprites, key, frameIndex, unit.TurretFacing);
    }

    /// <summary>
    /// 取某个部件在某帧某朝向的合成精灵。只有美术确实有多帧且帧号大于 0 时才走按需烘焙，
    /// 其余情况直接复用预热好的第 0 帧数组，绘制开销与单帧模型完全相同。
    /// 帧号超过该部件自己的帧数时停在最后一帧；缺素材返回 null。
    /// </summary>
    private static VoxelSprite? PartSprite(Dictionary<string, VoxelUnitArt> arts,
        Dictionary<string, VoxelSprite[]> fallback, string type, int frame, int facing)
    {
        if (frame > 0 && arts.TryGetValue(type, out var art))
            return art.GetSprite(Math.Min(frame, art.FrameCount - 1), facing);

        if (!fallback.TryGetValue(type, out var sprites) || sprites.Length == 0)
            return null;

        return sprites[((facing % sprites.Length) + sprites.Length) % sprites.Length];
    }

    /// <summary>
    /// 体素动画帧：只有模型确实有多帧、且单位正在移动时才按固定帧率循环，
    /// 静止或单帧模型一律停在第 0 帧，和原版载具的默认表现一致。
    /// </summary>
    private int VoxelFrameIndex(Unit unit)
    {
        if (!_unitArts.TryGetValue(BaseAircraftArtType(unit.Type), out var art) || art.FrameCount <= 1)
            return 0;

        // 直升机旋翼按单位自己的转速相位选帧：落地停转时自然停在第 0 帧，
        // 慢速自转、起飞加速、全速巡航都由 RotorPhase 连续推进
        if (unit.IsHelicopter)
            return (int)(unit.RotorPhase * art.FrameCount) % art.FrameCount;

        // 固定翼仍然只在赶路时循环
        if (!unit.HasPath)
            return 0;

        return (int)(_elapsed * 8f) % art.FrameCount;
    }

    /// <summary>
    /// 动作序列按单位状态挑动作：
    /// 站立循环用全局时间、行走/追击用移动时间、开火用攻击时间，
    /// 阵亡则播倒地动作并停在最后一帧（尸体随后由世界层按残骸寿命清理）。
    /// </summary>
    private (SequenceAction Action, int Frame) SelectSequenceFrame(Unit unit, SequenceUnitArt art)
    {
        switch (unit.State)
        {
            case UnitState.Dying:
            case UnitState.Dead:
            {
                var die = art.Get("die1") ?? art.Get("die2") ?? art.Ready;
                return (die, die.ClampFrame(unit.DyingTime));
            }

            case UnitState.Attacking when !unit.IsChasing:
            {
#if NEX_BETA
                if(!unit.IsVehicle)
                {
                    if(art.Get("fire") is {} shot && unit.InfantryFireTime*shot.Fps<shot.Frames)
                        return (shot,shot.ClampFrame(unit.InfantryFireTime));
                    return (art.Ready,art.Ready.LoopFrame(_elapsed));
                }
#endif
                var fire = art.Get("fire") ?? art.Get("walk") ?? art.Ready;
                return (fire, fire.LoopFrame(unit.AttackAnimTime));
            }

            case UnitState.Moving:
            case UnitState.Attacking:
            {
                var walk = art.Get("walk") ?? art.Ready;
                return (walk, walk.LoopFrame(unit.AnimTime));
            }

            default:
                return (art.Ready, art.Ready.LoopFrame(_elapsed));
        }
    }

    /// <summary>
    /// 把引擎的 32 向朝向折成图集的方向数，取最近的那一格。
    /// 直接按比例截断会让每个方向多出半格滞后（32 向里最多差 3 格，约 17°），
    /// 单位的朝向明明正对镜头，画出来却偏向一侧，看起来就像斜着走。
    /// </summary>
    private static int SequenceDirection(int facing, int directions)
    {
        if (directions >= Unit.Facings)
            return ((facing % Unit.Facings) + Unit.Facings) % Unit.Facings;

        var step = Unit.Facings / directions;
        var shifted = (facing + step / 2) % Unit.Facings;
        return shifted / step;
    }

    /// <summary>把两个朝向角按最短方向插值，再折算成精灵索引。</summary>
    private static int InterpolatedFacing(float from, float to, float progress, int directions = Unit.Facings)
    {
        var delta = to - from;
        while (delta > MathF.PI)
            delta -= MathF.PI * 2f;
        while (delta < -MathF.PI)
            delta += MathF.PI * 2f;

        var angle = from + delta * progress;
        var index = (int)MathF.Round(angle / (MathF.PI * 2f) * directions);
        return ((index % directions) + directions) % directions;
    }

    private const float RecoilDistance = 3f;

    /// <summary>
    /// 炮管后坐位移：原版载具打出炮弹后炮管先退再回位。位移方向取炮口方向的反向，
    /// 再按等距投影的比例（横向 1、纵向 0.5）换算成屏幕像素。
    /// delay 用于双管：第二根炮管比第一根晚一点才开始后坐。
    /// </summary>
    private static (float X, float Y) BarrelRecoil(Unit unit, float delay = 0f)
    {
        const float RecoilDuration = 0.15f;

        // 只在真正出弹后才后坐：开火动画在冷却一开始就从 0 计时，那一段并没有炮弹
        var elapsed = unit.TimeSinceShot - delay;
        if (unit.State != UnitState.Attacking || elapsed < 0f || elapsed >= RecoilDuration)
            return (0f, 0f);

        var strength = 1f - elapsed / RecoilDuration;
        var angle = MathF.PI * 2f * unit.TurretFacing / Unit.TurretFacings;
        var cos = MathF.Cos(angle);
        var sin = MathF.Sin(angle);

        // 炮管指向模型 +x 轴，投影到屏幕是 (cos - sin, (cos + sin)·0.5)
        var back = -RecoilDistance * strength;
        return (back * (cos - sin), back * 0.5f * (cos + sin));
    }

    /// <summary>
    /// 开火时的轻微抖动：出弹后十几帧内整车小幅晃动、快速衰减，很快就恢复不动。
    /// 抖动幅度与时长逐单位来自 rules（FireShake / FireShakeTime），0 幅度等于不抖。
    /// 抖动沿炮管方向（等距投影：横向 1、纵向 0.5），影子不动，只抖本体。
    /// </summary>
    private static (float X, float Y) HullShake(Unit unit, float scale)
    {
        var duration = unit.FireShakeTime;
        var amplitude = unit.FireShake;
        var elapsed = unit.TimeSinceShot;
        if (amplitude <= 0f || duration <= 0f
            || unit.State != UnitState.Attacking || elapsed < 0f || elapsed >= duration)
        {
            return (0f, 0f);
        }

        // 高频正弦叠线性衰减：几下很轻的颤动，收尾干净不拖尾
        var fade = 1f - elapsed / duration;
        var offset = MathF.Sin(elapsed * 2f * MathF.PI * 18f) * amplitude * fade * scale;

        var angle = MathF.PI * 2f * unit.TurretFacing / Unit.TurretFacings;
        return (offset * MathF.Cos(angle), offset * 0.5f * MathF.Sin(angle));
    }

    /// <summary>
    /// 双管齐射时两根炮管的屏幕后坐位移：先开火的那根现在后坐，
    /// 另一根延后 SalvoRecoilDelay 才跟着退。哪一根先由 Unit.SalvoFirst 决定，
    /// 它在每次攻击开始时重新随机，所以这次左先右后、下次可能就反过来。
    /// </summary>
    private static ((float X, float Y) Low, (float X, float Y) High) SalvoRecoils(Unit unit, float scale)
    {
        var firstDelay = unit.SalvoFirst == 0 ? 0f : SalvoRecoilDelay;
        var secondDelay = unit.SalvoFirst == 0 ? SalvoRecoilDelay : 0f;

        var low = BarrelRecoil(unit, firstDelay);
        var high = BarrelRecoil(unit, secondDelay);
        return ((low.X * scale, low.Y * scale), (high.X * scale, high.Y * scale));
    }

    private void DrawBuildGhost()
    {
        if (BuildType is null)
            return;

        // 光标移到侧栏界面或视口之外时收起预览
        if ((Input.MouseX >= SidebarLeft && Input.MouseY < SidebarUiBottom)
            || Input.MouseX < 0f || Input.MouseX >= Width
            || Input.MouseY < 0f || Input.MouseY >= Height)
            return;

        var definition = BuildingCatalog.Get(BuildType);

        // 吸附与判定和落子共用同一份逻辑：预览显示绿框的位置，点击一定放得下
#if NEX_BETA
        var tile = DrawerBuildPoint();
#else
        var tile = ScreenToTile(Input.MouseX, Input.MouseY);
#endif
        var result = BuildPlacement.Evaluate(_world, definition, tile.X, tile.Y);
        if (result.Status == PlacementStatus.Outside)
            return;

#if NEX_BETA
        int w = definition.Width, h = definition.Height;
        Span<bool> blocked = stackalloc bool[w * h];
        BuildPlacement.PreviewCells(_world, definition, result, blocked);
        DrawSnapGrid(result.OriginX, result.OriginY, w, h);
        // 先铺地基再画楼体。整栋的限制用琥珀色，拒绝闪烁只加强受阻格。
        bool warning = result.Status is PlacementStatus.NoCredits or PlacementStatus.ConstructionLimit
            or PlacementStatus.OutOfRange;
        var (red, green, blue) = warning ? (1f, .70f, .16f) : (.24f, .96f, .42f);
        DrawPlacementCells(result.OriginX, result.OriginY, w, h, false,
            red, green, blue, .28f, .94f, blocked, warning);
#else
        var (r, g, b) = result.Status switch
        {
            PlacementStatus.Ready => (0.32f, 0.92f, 0.44f),
            PlacementStatus.NoCredits => (0.98f, 0.78f, 0.22f),
            PlacementStatus.ConstructionLimit => (0.98f, 0.62f, 0.22f),
            _ => (0.88f, 0.24f, 0.22f),
        };

        // 占地外扩一格画出吸附网格，能看清建筑会跳到哪些格子上。
        // 底色压得很淡，免得整栋预览楼被染成一片绿
        DrawSnapGrid(result.OriginX, result.OriginY, definition.Width, definition.Height);
        DrawFootprint(result.OriginX, result.OriginY, definition.Width, definition.Height, r, g, b, 0.12f, 0.95f);

        // 落子被拒后红框再压一层并逐渐淡出，提示这一下没放下
        if (_placementDeniedLeft > 0f)
        {
            var emphasis = _placementDeniedLeft / PlacementDeniedSeconds;
            DrawFootprint(result.OriginX, result.OriginY, definition.Width, definition.Height,
                0.98f, 0.16f, 0.12f, 0f, 0.35f + 0.65f * emphasis);
        }

#endif
        DrawBuildPreviewArt(definition,result);
#if NEX_BETA
        // 地格在楼下，只有受阻提示在楼上。后排被完全遮挡时也能认出具体格子。
        float d = Math.Clamp(Zoom * 3.5f, 2f, 9f);
        for (int i = 0; i < blocked.Length; i++)
        {
            if (!blocked[i]) continue;
            var (cx,cy) = GroundPointOf(result.OriginX+i%w+.5f,result.OriginY+i/w+.5f);
            Renderer.DrawLine(cx-d,cy-d,cx+d,cy+d,4f,.66f,.06f,.04f,1f);
            Renderer.DrawLine(cx-d,cy+d,cx+d,cy-d,4f,.66f,.06f,.04f,1f);
            Renderer.DrawLine(cx-d,cy-d,cx+d,cy+d,1.6f,1f,.96f,.88f,1f);
            Renderer.DrawLine(cx-d,cy+d,cx+d,cy-d,1.6f,1f,.96f,.88f,1f);
        }
#endif
    }

#if NEX_BETA
    // 仅供渲染，未加入世界。沿用完工建筑的独立炮塔和超级武器层。
    private Structure? _previewSite;
#endif

    private void DrawBuildPreviewArt(BuildingDefinition definition, PlacementResult result)
    {
        if (!_buildingArt.TryGetValue(definition.Type, out var art))
            return;

        var (bottomX, bottomY) = StructureAnchor(result.OriginX, result.OriginY, definition.Width, definition.Height, art, out float front);

        var drawWidth = art.CanvasWidth * Zoom;
        var drawHeight = art.CanvasHeight * Zoom;
        var left = bottomX - drawWidth / 2f;
        var top = bottomY - drawHeight;
#if NEX_BETA
        // 楼身遮住后排格线，仅在地基前缘渐隐。分界按占地定位，不能按贴图留白猜测。
        float fade = (definition.Width+definition.Height)*TileHeight*Zoom*.25f;
        float alpha = result.CanPlace ? .55f : .45f;
        void PreviewBody(Texture body, float x, float y, float width, float height)
        {
            float split = Math.Clamp(front-fade,y,y+height);
            float v = (split-y)/height;
            if (v > 0)
                Renderer.DrawRegion(body,0,0,body.Width,body.Height*v,x,y,width,split-y);
            if (v >= 1) return;
            Renderer.DrawRegionShaded(body,0,v*body.Height,body.Width,(1-v)*body.Height,
                x,split,width,y+height-split,1f,1f,.24f,.24f);
        }
        if (V1For(definition.Type,PlayerOwner,result.OriginX,result.OriginY) is {} preview)
        {
            float x = left+preview.Left(art)*Zoom, y = top+preview.Top(art)*Zoom;
            DrawV1(preview,x,y,alpha,result.OriginX,result.OriginY,ground:true);
            PreviewBody(preview.Body,x,y,preview.Layout.W*Zoom,preview.Layout.H*Zoom);
            return;
        }
#else
        var alpha = result.CanPlace ? 0.55f : 0.26f;
#endif
        var textures = art.TexturesFor(PlayerOwner, PaletteFor(PlayerOwner));

        if (textures.BibFrames is { Length: > 0 } bibFrames && bibFrames[0] is { } bibBody)
        {
            if (art.BibShadows is { Length: > 0 } bibShadows && bibShadows[0] is { } bibShadow)
                Renderer.Draw(bibShadow, left, top, drawWidth, drawHeight, alpha * 0.55f*ObjectShadow);

            Renderer.Draw(bibBody, left, top, drawWidth, drawHeight, alpha);
        }

        if (art.Shadows is { Length: > 0 } shadows && shadows[0] is { } shadow)
            Renderer.Draw(shadow, left, top, drawWidth, drawHeight, alpha * 0.55f*ObjectShadow);

#if NEX_BETA
        PreviewBody(textures.Frames[0],left,top,drawWidth,drawHeight);
        foreach (var animation in textures.Animations)
            PreviewBody(animation.Frame(_elapsed,false,0),left,top,drawWidth,drawHeight);
        bool superBody = HasSuperBody(definition.Type);
        bool mount = _siteMounts.ContainsKey((definition.Type,PlayerOwner));
        if (superBody || mount)
        {
            if (_previewSite is null || _previewSite.Type != definition.Type ||
                _previewSite.X != result.OriginX || _previewSite.Y != result.OriginY)
                _previewSite = new Structure(-1,definition.Type,PlayerOwner,result.OriginX,result.OriginY,
                    definition.Width,definition.Height,definition.MaxHp);
            if (superBody) DrawSiteParts(_previewSite,art,bottomX,bottomY);
            if (mount) DrawSiteMount(_previewSite);
        }
#else
        Renderer.Draw(textures.Frames[0], left, top, drawWidth, drawHeight, alpha);

        // 常驻的循环动画（钻机、涡轮、吊臂）在预览里也要跟着一起走
        foreach (var animation in textures.Animations)
            Renderer.Draw(animation.Frame(_elapsed, false, 0), left, top, drawWidth, drawHeight, alpha);
#endif
    }

#if NEX_BETA
    // 所有地面标记都使用地表四角投影。楼体锚点只用于精灵，不能用来抬起整块地面。
    private void DrawPlacementCells(int originX, int originY, int width, int height,
        bool ring, float r, float g, float b, float fillAlpha, float lineAlpha,
        ReadOnlySpan<bool> blocked = default, bool warning = false)
    {
        bool foundation = !blocked.IsEmpty;
        float halfW = TileWidth * Zoom / 2f, halfH = TileHeight * Zoom / 2f;
        int pad = ring ? 1 : 0;
        int endX = originX + width, endY = originY + height;
        for (int y = originY - pad; y < endY + pad; y++)
        for (int x = originX - pad; x < endX + pad; x++)
        {
            if (ring && x >= originX && x < endX && y >= originY && y < endY) continue;
            if (!_world.IsInside(x,y)) continue;

            var p = TileToScreen(x,y);
            float left = p.X, mid = left + halfW, right = mid + halfW;
            var surface = _lunarGround == null ? CellSurface(x,y) : default;
            float top = _lunarGround == null ? p.Y : p.Y - GroundLift(x+.5f,y+.5f);
            var v = surface.ProjectY(top,halfH);
            float cr = r, cg = g, cb = b, opacity = fillAlpha;
            bool stop = foundation && blocked[(y-originY)*width+x-originX];
            if (foundation)
            {
                if (stop) (cr,cg,cb,opacity) = (1f,.12f,.10f,.50f);
                if (stop || warning) opacity += .20f * Math.Max(0f,_placementDeniedLeft / PlacementDeniedSeconds);
            }
            if (opacity > 0)
            {
                Renderer.FillTriangle(mid,v.Top, right,v.Right, mid,v.Bottom, cr,cg,cb,opacity);
                Renderer.FillTriangle(mid,v.Top, mid,v.Bottom, left,v.Left, cr,cg,cb,opacity);
            }
            if (ring || foundation || x == originX) Renderer.DrawLine(left,v.Left, mid,v.Top, 1.5f,cr,cg,cb,lineAlpha);
            if (ring || foundation || y == originY) Renderer.DrawLine(mid,v.Top, right,v.Right, 1.5f,cr,cg,cb,lineAlpha);
            if (ring || foundation || x == endX-1) Renderer.DrawLine(right,v.Right, mid,v.Bottom, 1.5f,cr,cg,cb,lineAlpha);
            if (ring || foundation || y == endY-1) Renderer.DrawLine(mid,v.Bottom, left,v.Left, 1.5f,cr,cg,cb,lineAlpha);

        }
    }
#endif

    /// <summary>
    /// 吸附网格：在占地范围外扩一格的环带上铺一层很淡的菱形底色，
    /// 鼠标划过时能看见格子边界，建筑落点跟着格子跳而不是跟着像素漂。
    /// </summary>
    private void DrawSnapGrid(int originX, int originY, int width, int height)
    {
#if NEX_BETA
        DrawPlacementCells(originX, originY, width, height, true, .92f, .96f, .88f, .05f, .14f);
#else
        var tileWidth = TileWidth * Zoom;
        var tileHeight = TileHeight * Zoom;

        for (var ty = originY - 1; ty <= originY + height; ty++)
        {
            for (var tx = originX - 1; tx <= originX + width; tx++)
            {
                // 占地范围本身由 DrawFootprint 高亮，这里只画外圈
                if (tx >= originX && tx < originX + width && ty >= originY && ty < originY + height)
                    continue;

                if (!_world.IsInside(tx, ty))
                    continue;

                var p = TileToScreen(tx, ty);
                var centerX = p.X + tileWidth / 2f;
                var centerY = p.Y + tileHeight / 2f;

                Renderer.FillDiamond(centerX, centerY, tileWidth / 2f, tileHeight / 2f,
                    0.92f, 0.96f, 0.88f, 0.05f);

                // 再淡描一圈格线：光靠填充在亮草地上看不出格子边界
                DrawLine(centerX - tileWidth / 2f, centerY, centerX, centerY - tileHeight / 2f,
                    0.92f, 0.96f, 0.88f, 0.14f);
                DrawLine(centerX, centerY - tileHeight / 2f, centerX + tileWidth / 2f, centerY,
                    0.92f, 0.96f, 0.88f, 0.14f);
                DrawLine(centerX + tileWidth / 2f, centerY, centerX, centerY + tileHeight / 2f,
                    0.92f, 0.96f, 0.88f, 0.14f);
                DrawLine(centerX, centerY + tileHeight / 2f, centerX - tileWidth / 2f, centerY,
                    0.92f, 0.96f, 0.88f, 0.14f);
            }
        }
#endif
    }

    /// <summary>
    /// 步兵占地框架（调试用）：以脚下锚点为中心，按 FootprintWidth/Length 画一个与世界轴对齐的
    /// 菱形——等距投影下正方向上的方格就是菱形——再用十字标出格心；
    /// 外圈黄框是该兵在占格表里真正登记的那一格（Floor(X), Floor(Y)），
    /// 精灵最低的可见像素（脚底）应当正好压在红十字上，黄框应当罩住整个人。
    /// </summary>
    private void DrawInfantryFootprint(Unit unit, float centerX, float centerY)
    {
        var halfWidth = unit.FootprintWidth * TileWidth * Zoom / 2f;
        var halfHeight = unit.FootprintLength * TileHeight * Zoom / 2f;

        // 占格表实际登记的那一格
        DrawFootprint((int)MathF.Floor(unit.X), (int)MathF.Floor(unit.Y), 1, 1,
            0.95f, 0.82f, 0.25f, 0f, 0.75f);

        Renderer.FillDiamond(centerX, centerY, halfWidth, halfHeight, 0.15f, 0.85f, 0.95f, 0.16f);

        // 菱形外框
        DrawLine(centerX, centerY - halfHeight, centerX + halfWidth, centerY, 0.15f, 0.9f, 1f, 0.95f);
        DrawLine(centerX + halfWidth, centerY, centerX, centerY + halfHeight, 0.15f, 0.9f, 1f, 0.95f);
        DrawLine(centerX, centerY + halfHeight, centerX - halfWidth, centerY, 0.15f, 0.9f, 1f, 0.95f);
        DrawLine(centerX - halfWidth, centerY, centerX, centerY - halfHeight, 0.15f, 0.9f, 1f, 0.95f);

        const float cross = 4f;
        DrawLine(centerX - cross, centerY, centerX + cross, centerY, 1f, 0.25f, 0.2f, 0.95f);
        DrawLine(centerX, centerY - cross, centerX, centerY + cross, 1f, 0.25f, 0.2f, 0.95f);
    }

    /// <summary>高亮一块占地矩形：逐格菱形填充 + 外框轮廓。</summary>
    private void DrawFootprint(int originX, int originY, int width, int height,
        float r, float g, float b, float fillAlpha, float lineAlpha)
    {
#if NEX_BETA
        DrawPlacementCells(originX, originY, width, height, false, r, g, b, fillAlpha, lineAlpha);
#else
        var tileWidth = TileWidth * Zoom;
        var tileHeight = TileHeight * Zoom;

        if (fillAlpha > 0f)
        {
            for (var ty = originY; ty < originY + height; ty++)
            {
                for (var tx = originX; tx < originX + width; tx++)
                {
                    var p = TileToScreen(tx, ty);
                    Renderer.FillDiamond(
                        p.X + tileWidth / 2f,
                        p.Y + tileHeight / 2f - GroundLift(tx + 0.5f, ty + 0.5f),
                        tileWidth / 2f,
                        tileHeight / 2f,
                        r, g, b, fillAlpha);
                }
            }
        }

        var leftCell = TileToScreen(originX, originY + height - 1);
        var rightCell = TileToScreen(originX + width - 1, originY);
        var topCell = TileToScreen(originX, originY);
        var bottomCell = TileToScreen(originX + width - 1, originY + height - 1);

        // TileToScreen 给出的是格子包围盒的左上角，菱形的左右顶点还要下移半格高，
        // 上下顶点分别落在包围盒的上沿与下沿，轮廓才和地面上的菱形重合
        var leftX = leftCell.X;
        var leftY = leftCell.Y + tileHeight / 2f - GroundLift(originX + 0.5f, originY + height - 0.5f);
        var rightX = rightCell.X + tileWidth;
        var rightY = rightCell.Y + tileHeight / 2f - GroundLift(originX + width - 0.5f, originY + 0.5f);
        var topX = topCell.X + tileWidth / 2f;
        var topY = topCell.Y - GroundLift(originX + 0.5f, originY + 0.5f);
        var bottomX = bottomCell.X + tileWidth / 2f;
        var bottomY = bottomCell.Y + tileHeight - GroundLift(originX + width - 0.5f, originY + height - 0.5f);

        DrawLine(leftX, leftY, topX, topY, r, g, b, lineAlpha);
        DrawLine(topX, topY, rightX, rightY, r, g, b, lineAlpha);
        DrawLine(rightX, rightY, bottomX, bottomY, r, g, b, lineAlpha);
        DrawLine(bottomX, bottomY, leftX, leftY, r, g, b, lineAlpha);
#endif
    }

    private void DrawLine(float x1, float y1, float x2, float y2, float r, float g, float b, float a)
    {
        var dx = x2 - x1;
        var dy = y2 - y1;
        var steps = (int)(MathF.Max(MathF.Abs(dx), MathF.Abs(dy)) / 2f);
        if (steps < 1)
            steps = 1;

        for (var i = 0; i <= steps; i++)
        {
            var t = i / (float)steps;
            Renderer.Fill(x1 + dx * t, y1 + dy * t, 2f, 2f, r, g, b, a);
        }
    }

    private string InfantryVisual(Unit unit)
    {
#if NEX_BETA
        if (unit.IsInfiltrator && !unit.IsDead && _costumes.TryGetValue(unit, out var copy)) return copy.Type;
#endif
        return unit.Type;
    }

    private UnitArt GetArt(Unit unit)
    {
        var type = InfantryVisual(unit);
        var enemy = unit.Owner != PlayerOwner;
#if NEX_BETA
        if (type != unit.Type && _costumes.TryGetValue(unit, out var copy)) enemy = copy.Owner != PlayerOwner;
#endif
        if (type == "gi")
            return enemy ? _giArtEnemy : _giArt;

        if (type == ProductCatalog.EngineerType)
            return enemy ? _engineerArtEnemy : _engineerArt;

#if NEX_BETA
        if (_extraInfantryArt.TryGetValue(type, out var extraArt))
            return enemy && _otherInfantry.TryGetValue(type,out var other) ? other : extraArt;
#endif

        return enemy ? _consArtEnemy : _consArt;
    }

#if !NEX_BETA
    private void DrawRankInsignia(Unit unit, float feetX, float feetY)
    {
        var count = unit.Rank;
        const float step = 9f;
        var startX = feetX - (count - 1) * step / 2f;

        for (var i = 0; i < count; i++)
        {
            var x = startX + i * step;

            // 深色底衬 + 金色实心，压在地面草地上也清晰
            Renderer.FillDiamond(x, feetY + 7f, 5f, 2.5f, 0.05f, 0.05f, 0.04f, 0.6f);
            Renderer.FillDiamond(x, feetY + 6f, 4f, 2f, 1f, 0.82f, 0.22f, 0.95f);
        }
    }
#endif

#if !NEX_BETA
    private void DrawHealthBar(Unit unit, float feetX, float topY)
    {
        const float barWidth = 40f;
        const float barHeight = 5f;

        var x = feetX - barWidth / 2f;
        var y = topY - 10f;
        var ratio = unit.Hp / unit.MaxHp;

        Renderer.Fill(x - 1f, y - 1f, barWidth + 2f, barHeight + 2f, 0.04f, 0.04f, 0.04f, 0.85f);
        Renderer.Fill(x, y, barWidth * ratio, barHeight, 0.30f, 0.85f, 0.35f, 0.95f);

        // 飞机血条右端的小色块：黄 = 当前挂对地炸弹，白 = 当前挂对空导弹，
        // 方块比血条略宽，缠斗中也能一眼看清手里是什么弹
        if (unit.IsAircraft)
        {
            const float markerSize = barHeight + 2f;
            var (mr, mg, mb) = unit.WeaponKind == AircraftWeaponKind.Ground
                ? (0.96f, 0.82f, 0.28f)
                : (0.92f, 0.93f, 0.90f);

            // 已编队时右边会先画一个编队号牌，色块顺延到号牌之后，避免被数字盖住
            var markerX = x + barWidth + 3f
                + (_world.ControlGroupIndexOf(unit) > 0 ? 10f : 0f);
            var markerY = y + barHeight / 2f - markerSize / 2f;
            Renderer.Fill(markerX - 1f, markerY - 1f, markerSize + 2f, markerSize + 2f,
                0.04f, 0.04f, 0.04f, 0.85f);
            Renderer.Fill(markerX, markerY, markerSize, markerSize, mr, mg, mb, 1f);
        }
    }

    /// <summary>
    /// 矿车的采矿条：横在血条上方，按载矿量占满载的比例填充。
    /// 金色是矿石的颜色，采矿时一格格涨上去、卸货时一格格退下来，
    /// 满载停在原地等矿场时也能一眼看出这车已经装满了。
    /// </summary>
    private void DrawHarvestBar(Unit unit, float feetX, float topY)
    {
        const float barWidth = 40f;
        const float barHeight = 4f;

        var cargo = _world.HarvesterCargoOf(unit);
        var ratio = MathF.Min(1f, cargo / (float)GameWorld.HarvesterCapacity(unit));

        var x = feetX - barWidth / 2f;
        var y = topY - 18f;

        Renderer.Fill(x - 1f, y - 1f, barWidth + 2f, barHeight + 2f, 0.04f, 0.04f, 0.04f, 0.85f);
        Renderer.Fill(x, y, barWidth * ratio, barHeight, 0.92f, 0.78f, 0.24f, 0.95f);
    }

    /// <summary>
    /// 运输船的载员格：血条上方按载员容量铺一排小格，每格 1 点 Size。
    /// 已经装进去的单位按各自的 Size 点亮对应格数（登陆艇 12 点排成 6×2），
    /// 装入 4 辆 Size=3 的坦克就整片点亮，装一半就亮一半。
    /// </summary>
    private void DrawCargoGrid(Unit unit, float feetX, float topY)
    {
        const float cellSize = 4f;
        const float cellGap = 1.5f;
        const int cellsPerRow = 6;

        var capacity = unit.CargoCapacity;
        var used = unit.CargoUsed;
        var perRow = Math.Min(cellsPerRow, capacity);
        var rows = (capacity + perRow - 1) / perRow;

        var gridWidth = perRow * cellSize + (perRow - 1) * cellGap;
        var gridHeight = rows * cellSize + (rows - 1) * cellGap;

        // 血条顶边在 topY - 10，格子压在它上方留 2 像素间隔
        var left = feetX - gridWidth / 2f;
        var top = topY - 12f - gridHeight;

        for (var i = 0; i < capacity; i++)
        {
            var column = i % perRow;
            var row = i / perRow;
            var x = left + column * (cellSize + cellGap);
            var y = top + row * (cellSize + cellGap);

            // 每格先压一层深色底衬，空槽也有轮廓，容量一眼可见
            Renderer.Fill(x - 0.5f, y - 0.5f, cellSize + 1f, cellSize + 1f, 0.04f, 0.04f, 0.04f, 0.85f);

            if (i >= used)
                continue;

            // 已占用的格子用货舱的暗金色点亮
            Renderer.Fill(x, y, cellSize, cellSize, 0.92f, 0.78f, 0.24f, 0.95f);
        }
    }
#endif

    /// <summary>
    /// 右侧侧边栏：先用原版建造槽底图铺出固定的 2 列 10 行，再自上而下拼顶部资金条、
    /// 雷达屏动画、标签条与底边。第 10 行以下留侧栏底色，空槽保持原版那种黑色凹槽。
    /// </summary>
    // ───────────────────────── 航母甲板轮盘 ─────────────────────────

    /// <summary>轮盘圆盘的内圆半径：内圆留空透明，飞机图标只排在外圆与内圆之间的环带上。</summary>
    private const float DeckWheelInnerRadius = 50f;

    /// <summary>轮盘圆盘的外圆半径。</summary>
    private const float DeckWheelOuterRadius = 120f;

    /// <summary>轮盘按钮中心所在圆的半径：取环带中线。</summary>
    private const float DeckWheelRadius = (DeckWheelInnerRadius + DeckWheelOuterRadius) * 0.5f;

    /// <summary>轮盘按钮的边长。</summary>
    private const float DeckWheelSlot = 44f;

    /// <summary>轮盘整体在母舰上方抬起的高度，避免盖住舰体本身。</summary>
    private const float DeckWheelLift = 34f;

    /// <summary>选中航母时按 X：打开甲板轮盘；已打开则收起。</summary>
    private void ToggleCarrierDeckWheel()
    {
        if (_deckWheelOpen)
        {
            CloseCarrierDeckWheel();
            return;
        }

        Unit? carrier = null;
        foreach (var unit in _world.SelectedUnits)
        {
#if NEX_BETA
            if (_skills.CanExecute(unit, PlayerOwner, SkillCommand.Deck) && _world.DockedAircraft(unit).Count > 0)
#else
            if (!unit.IsDead && GameWorld.IsCarrier(unit))
#endif
            {
                carrier = unit;
                break;
            }
        }

        if (carrier is null)
            return;

        var planes = _world.DockedAircraft(carrier);
        if (planes.Count == 0)
            return;

        _deckWheelCarrierId = carrier.Id;
        _deckWheelPlanes.Clear();
        _deckWheelPlanes.AddRange(planes);
        _deckWheelOpen = true;
    }

    private void CloseCarrierDeckWheel()
    {
        _deckWheelOpen = false;
        _wheelBoxSelecting = false;
        _deckWheelPlanes.Clear();
    }

    /// <summary>按编号找轮盘对应的航母；母舰沉了或没了就返回 null。</summary>
    private Unit? FindCarrierForWheel()
    {
        foreach (var unit in _world.Units)
        {
            if (unit.Id == _deckWheelCarrierId && !unit.IsDead && !unit.IsLoaded)
                return unit;
        }

        return null;
    }

    /// <summary>轮盘中心固定在母舰屏幕位置的上方；航母开动时轮盘跟着走。</summary>
    private (float X, float Y) DeckWheelScreenCenter(Unit carrier)
    {
        var feet = FeetPosition(carrier);
        return (feet.X, feet.Y - DeckWheelLift);
    }

    /// <summary>把 n 个按钮均匀排在一圈上，第一个在正上方。</summary>
    private static (float X, float Y) DeckWheelButtonCenter(int index, int count, float centerX, float centerY)
    {
        var angle = -MathF.PI / 2f + MathF.PI * 2f * index / MathF.Max(1, count);
        return (centerX + MathF.Cos(angle) * DeckWheelRadius,
            centerY + MathF.Sin(angle) * DeckWheelRadius);
    }

    /// <summary>按甲板机位顺序刷新轮盘里的飞机列表。</summary>
    private void RefreshDeckWheelPlanes(Unit carrier)
    {
        _deckWheelPlanes.Clear();
        _deckWheelPlanes.AddRange(_world.DockedAircraft(carrier));
    }

    /// <summary>光标命中的轮盘机位下标；没点在图标上返回 -1。</summary>
    private int HitDeckWheelPlane(Unit carrier)
    {
        var (centerX, centerY) = DeckWheelScreenCenter(carrier);
        var half = DeckWheelSlot * 0.5f;

        for (var i = 0; i < _deckWheelPlanes.Count; i++)
        {
            var (bx, by) = DeckWheelButtonCenter(i, _deckWheelPlanes.Count, centerX, centerY);
            if (MathF.Abs(Input.MouseX - bx) <= half && MathF.Abs(Input.MouseY - by) <= half)
                return i;
        }

        return -1;
    }

    /// <summary>
    /// 轮盘打开时的左键：点中飞机图标就选中那架飞机（按住 Shift/Ctrl 是加选/取消），
    /// 点空白处开始拖框。左键不会关闭轮盘，取消轮盘走右键。
    /// </summary>
    private void HandleDeckWheelLeftClick()
    {
        var carrier = FindCarrierForWheel();
        if (carrier is null)
        {
            CloseCarrierDeckWheel();
            return;
        }

        RefreshDeckWheelPlanes(carrier);

        var index = HitDeckWheelPlane(carrier);
        if (index >= 0)
        {
            var plane = _deckWheelPlanes[index];
            if (!plane.IsDead && !plane.IsLoaded)
            {
#if NEX_BETA
                if (!ModifySelection(new[] { plane }, false))
#else
                if (AdditiveSelectionDown)
                    _world.ToggleSelection(plane);
                else
#endif
                {
                    _world.Select(plane);
                    CloseCarrierDeckWheel();
                }
            }

            return;
        }

        // 没点中图标：记下起点，松手时按框选处理；轮盘保持打开
        _wheelBoxSelecting = true;
        _wheelBoxStartX = Input.MouseX;
        _wheelBoxStartY = Input.MouseY;
    }

    /// <summary>
    /// 轮盘框选松手：只圈轮盘里显示的甲板飞机，战场上的其他单位一律不参与；
    /// 拖动幅度不够算点了一下空白，什么都不做。
    /// </summary>
    private void FinishDeckWheelBoxSelection()
    {
        _wheelBoxSelecting = false;

        var dx = Input.MouseX - _wheelBoxStartX;
        var dy = Input.MouseY - _wheelBoxStartY;
        if (MathF.Abs(dx) < DragThreshold && MathF.Abs(dy) < DragThreshold)
            return;

        var carrier = FindCarrierForWheel();
        if (carrier is null)
        {
            CloseCarrierDeckWheel();
            return;
        }

        RefreshDeckWheelPlanes(carrier);

        var left = MathF.Min(_wheelBoxStartX, Input.MouseX);
        var right = MathF.Max(_wheelBoxStartX, Input.MouseX);
        var top = MathF.Min(_wheelBoxStartY, Input.MouseY);
        var bottom = MathF.Max(_wheelBoxStartY, Input.MouseY);

        var (centerX, centerY) = DeckWheelScreenCenter(carrier);
        var half = DeckWheelSlot * 0.5f;
        var picked = new List<Unit>();

        for (var i = 0; i < _deckWheelPlanes.Count; i++)
        {
            var plane = _deckWheelPlanes[i];
            if (plane.IsDead || plane.IsLoaded)
                continue;

            var (bx, by) = DeckWheelButtonCenter(i, _deckWheelPlanes.Count, centerX, centerY);
            if (bx + half < left || bx - half > right || by + half < top || by - half > bottom)
                continue;

            picked.Add(plane);
        }

#if NEX_BETA
        if (ModifySelection(picked, true)) return;
#else
        if (AdditiveSelectionDown)
        {
            foreach (var plane in picked)
                _world.AddToSelection(plane);
            return;
        }
#endif

        if (picked.Count > 0)
        {
            _world.SelectMany(picked);
            CloseCarrierDeckWheel();
        }
    }

    /// <summary>
    /// 打开飞机武器选择：只有停在机场 / 航母甲板上的飞机才允许按 X 打开，
    /// 飞行和交战中不能开这个方框（那种情况用 C 顺序换弹）。
    /// </summary>
    private bool TryOpenWeaponPicker()
    {
        _weaponPickerPlanes.Clear();
        foreach (var unit in _world.SelectedUnits)
#if NEX_BETA
            if (_skills.CanExecute(unit, PlayerOwner, SkillCommand.Loadout))
#else
            if (unit.IsAircraft && !unit.IsDead && !unit.IsLoaded && unit.MaxAmmo > 0
                && !unit.IsAirborne && unit.ParkedPadIndex >= 0)
#endif
                _weaponPickerPlanes.Add(unit);

        if (_weaponPickerPlanes.Count == 0)
            return false;

        CloseCarrierDeckWheel();
        _weaponPickerOpen = true;
        return true;
    }

    private void CloseWeaponPicker()
    {
        _weaponPickerOpen = false;
        _weaponPickerPlanes.Clear();
    }

    /// <summary>武器方框中心：以飞机落点为中心，对地在左、对空在右，略微上移避开机身下沿。</summary>
    private static (float X, float Y) WeaponPickerBoxCenter(
        AircraftWeaponKind kind, (float X, float Y) feet, float lift)
    {
        var side = kind == AircraftWeaponKind.Ground ? -1f : 1f;
        return (feet.X + side * WeaponPickerSideOffset, feet.Y - lift - WeaponPickerVerticalOffset);
    }

    /// <summary>
    /// 武器选择的左键：点中方框就统一切换选中飞机的武器并收起方框；
    /// 点在地板上什么都不做——左键不关闭方框，也不透传给战场。
    /// </summary>
    private void HandleWeaponPickerLeftClick()
    {
#if NEX_BETA
        _weaponPickerPlanes.RemoveAll(unit => !_skills.CanExecute(unit,PlayerOwner,SkillCommand.Loadout));
#else
        _weaponPickerPlanes.RemoveAll(unit => unit.IsDead);
#endif
        if (_weaponPickerPlanes.Count == 0)
        {
            CloseWeaponPicker();
            return;
        }

        var half = WeaponPickerBoxSize * 0.5f;

        foreach (var plane in _weaponPickerPlanes)
        {
            var feet = FeetPosition(plane);
            var lift = AircraftHoverLift(plane);

            foreach (var kind in new[] { AircraftWeaponKind.Ground, AircraftWeaponKind.Air })
            {
                var (cx, cy) = WeaponPickerBoxCenter(kind, feet, lift);
                if (MathF.Abs(Input.MouseX - cx) > half || MathF.Abs(Input.MouseY - cy) > half)
                    continue;

                _world.SelectAircraftWeapon(_weaponPickerPlanes, kind);
                CloseWeaponPicker();
                return;
            }
        }
    }

    /// <summary>画武器选择：每架选中飞机左右各一个方框，左对地（黄）、右对空（白）。</summary>
    private void DrawWeaponPicker()
    {
        if (!_weaponPickerOpen)
            return;

        // 飞机起飞后就离开机场 / 甲板了：方框随之收起，飞行中只能用 C 换弹
        _weaponPickerPlanes.RemoveAll(unit => unit.IsDead || unit.IsAirborne);
        if (_weaponPickerPlanes.Count == 0)
        {
            CloseWeaponPicker();
            return;
        }

        foreach (var plane in _weaponPickerPlanes)
        {
            var feet = FeetPosition(plane);
            var lift = AircraftHoverLift(plane);

            DrawWeaponPickerBox(plane, AircraftWeaponKind.Ground, feet, lift);
            DrawWeaponPickerBox(plane, AircraftWeaponKind.Air, feet, lift);
        }
    }

    private void DrawWeaponPickerBox(Unit plane, AircraftWeaponKind kind,
        (float X, float Y) feet, float lift)
    {
        var (cx, cy) = WeaponPickerBoxCenter(kind, feet, lift);
        var half = WeaponPickerBoxSize * 0.5f;
        var selected = plane.WeaponKind == kind;
        var hovered = MathF.Abs(Input.MouseX - cx) <= half && MathF.Abs(Input.MouseY - cy) <= half;

        Renderer.Fill(cx - half, cy - half, WeaponPickerBoxSize, WeaponPickerBoxSize,
            0.05f, 0.06f, 0.05f, 0.9f);

#if NEX_BETA
        var gauge = AmmoGauge.For(plane, kind, UnitBarStyle.Active.Payload);
        if(FieldArt) DrawFieldPicker(cx,cy,half,kind,gauge.Visible ? gauge.Weapon : UnitBadgeArt.Weapon(kind,false,UnitBarStyle.Active.Payload),selected,hovered);
        else
#endif
        {
            float line = 2f;
            // 选中的武器用金边，未选中灰边，鼠标悬停时提亮
            var (br, bg, bb) = selected ? (0.95f, 0.82f, 0.35f)
                : hovered ? (0.58f, 0.64f, 0.52f)
                : (0.30f, 0.35f, 0.30f);
#if NEX_BETA
            if (UnitBarStyle.Active.Tactical)
            {
                line = 1;
                (br,bg,bb) = selected ? (.90f,.74f,.43f) : hovered ? (.68f,.8f,.78f) : (.34f,.41f,.43f);
                if (selected) Renderer.Fill(cx-5,cy-half+1,10,1,br,bg,bb,1);
            }
#endif
            Renderer.Fill(cx - half, cy - half, WeaponPickerBoxSize, line, br, bg, bb, 1f);
            Renderer.Fill(cx - half, cy + half - line, WeaponPickerBoxSize, line, br, bg, bb, 1f);
            Renderer.Fill(cx - half, cy - half, line, WeaponPickerBoxSize, br, bg, bb, 1f);
            Renderer.Fill(cx + half - line, cy - half, line, WeaponPickerBoxSize, br, bg, bb, 1f);
        }

#if NEX_BETA
        int mid = (int)MathF.Round(cx), y = (int)MathF.Round(cy);
        if (gauge.Visible) DrawAmmoStack(gauge, mid, y - 13, 20, 2);
        else Badge(UnitBadgeArt.Weapon(kind, false, UnitBarStyle.Active.Payload), mid - 9, y - 9, 2, .28f);
#else
        var ammo = kind == AircraftWeaponKind.Ground ? plane.GroundAmmo : plane.AirAmmo;
        var dim = ammo <= 0 ? 0.4f : 1f;
        var (ir, ig, ib) = kind == AircraftWeaponKind.Ground
            ? (0.96f, 0.82f, 0.28f)
            : (0.92f, 0.93f, 0.90f);
        DrawWeaponPickerGlyph(cx, cy - 5f, kind, ir * dim, ig * dim, ib * dim);

        // 弹药数居中压在方框下沿：打空时直接显示红色的 0
        var numberWidth = NumberWidth(ammo, 1.5f);
        var numberY = cy + half - 11f;
        if (ammo <= 0)
            DrawNumber(0, cx - numberWidth * 0.5f, numberY, 1.5f, 0.96f, 0.36f, 0.30f);
        else
            DrawNumber(ammo, cx - numberWidth * 0.5f, numberY, 1.5f, ir, ig, ib);
#endif
    }

#if !NEX_BETA
    /// <summary>方框里的大号武器图标：对地画炸弹，对空画朝上的导弹。</summary>
    private void DrawWeaponPickerGlyph(float cx, float cy, AircraftWeaponKind kind, float r, float g, float b)
    {
        if (kind == AircraftWeaponKind.Air)
        {
            Renderer.Fill(cx - 1.5f, cy - 2f, 3f, 9f, r, g, b, 1f);
            Renderer.Fill(cx - 1.5f, cy - 5f, 3f, 3f, r, g, b, 1f);
            Renderer.Fill(cx - 5f, cy + 3f, 3.5f, 4f, r, g, b, 1f);
            Renderer.Fill(cx + 1.5f, cy + 3f, 3.5f, 4f, r, g, b, 1f);
            return;
        }

        Renderer.Fill(cx - 4f, cy - 5f, 8f, 9f, r, g, b, 1f);
        Renderer.Fill(cx - 1f, cy - 8f, 2f, 3f, r, g, b, 1f);
        Renderer.Fill(cx - 6f, cy + 2f, 3f, 3f, r, g, b, 1f);
        Renderer.Fill(cx + 3f, cy + 2f, 3f, 3f, r, g, b, 1f);
    }

#endif
    /// <summary>画甲板轮盘：圆环上每个机位显示飞机图标与血量。</summary>
    private void DrawCarrierDeckWheel()
    {
        if (!_deckWheelOpen)
            return;

        var carrier = FindCarrierForWheel();
        if (carrier is null)
        {
            CloseCarrierDeckWheel();
            return;
        }

        // 每帧重取：可能有飞机刚起飞让出机位，也可能有新飞机落舰
        RefreshDeckWheelPlanes(carrier);
        if (_deckWheelPlanes.Count == 0)
        {
            CloseCarrierDeckWheel();
            return;
        }

        var (centerX, centerY) = DeckWheelScreenCenter(carrier);
        var count = _deckWheelPlanes.Count;

        // 两个同心圆围成一圈环带：内圆留空（透出战场），飞机图标只放在环带里
        DrawDeckWheelRing(centerX, centerY);

        var half = DeckWheelSlot * 0.5f;

        for (var i = 0; i < count; i++)
        {
            var plane = _deckWheelPlanes[i];
            var (bx, by) = DeckWheelButtonCenter(i, count, centerX, centerY);

            var hovered = MathF.Abs(Input.MouseX - bx) <= half && MathF.Abs(Input.MouseY - by) <= half;
            Renderer.Fill(bx - half, by - half, DeckWheelSlot, DeckWheelSlot,
                hovered ? 0.18f : 0.08f, hovered ? 0.24f : 0.11f, hovered ? 0.15f : 0.08f, 0.95f);

            // 已选中的飞机描一圈金边：Shift 点选 / 框选多架时能看出哪几架进了队列
            if (_world.IsSelected(plane))
            {
                Renderer.Fill(bx - half, by - half, DeckWheelSlot, 2f, 0.92f, 0.84f, 0.42f, 1f);
                Renderer.Fill(bx - half, by + half - 2f, DeckWheelSlot, 2f, 0.92f, 0.84f, 0.42f, 1f);
                Renderer.Fill(bx - half, by - half, 2f, DeckWheelSlot, 0.92f, 0.84f, 0.42f, 1f);
                Renderer.Fill(bx + half - 2f, by - half, 2f, DeckWheelSlot, 0.92f, 0.84f, 0.42f, 1f);
            }

            // 舰载型复用基础机型的 cameo，和选兵面板、建造栏同一套图标
            if (_cameos.TryGetValue(BaseAircraftArtType(plane.Type), out var cameo))
            {
                Renderer.Draw(cameo, bx - half + 3f, by - half + 5f,
                    DeckWheelSlot - 6f, (DeckWheelSlot - 10f) * 0.8f);
            }

            // 血条：航母挨打时甲板上的飞机也会掉血，需要一眼看出还能不能飞
            var ratio = plane.MaxHp > 0f ? Math.Clamp(plane.Hp / plane.MaxHp, 0f, 1f) : 0f;
            Renderer.Fill(bx - half, by + half - 4f, DeckWheelSlot, 4f, 0.06f, 0.06f, 0.06f, 0.9f);
#if NEX_BETA
            var ink = UnitBarStyle.Active.Color(ratio);
            Renderer.Fill(bx - half, by + half - 4f, DeckWheelSlot * ratio, 4f,
                ink.R / 255f, ink.G / 255f, ink.B / 255f, 1f);
#else
            Renderer.Fill(bx - half, by + half - 4f, DeckWheelSlot * ratio, 4f, 0.32f, 0.86f, 0.36f, 1f);
#endif
        }
    }

    /// <summary>
    /// 轮盘底图：内外两个同心圆之间铺一层半透明的环带作为机位区，
    /// 内圆完全不填，直接透出下面的航母与战场。
    /// </summary>
    private void DrawDeckWheelRing(float centerX, float centerY)
    {
        const int segments = 96;
        var step = MathF.PI * 2f / segments;

        // 环带：沿环带中线画一圈粗线，线宽就是内外圆的半径差
        Renderer.BeginLineBatch();
        for (var i = 0; i < segments; i++)
        {
            var a0 = i * step;
            var a1 = (i + 1) * step;
            Renderer.AddLine(
                centerX + MathF.Cos(a0) * DeckWheelRadius, centerY + MathF.Sin(a0) * DeckWheelRadius,
                centerX + MathF.Cos(a1) * DeckWheelRadius, centerY + MathF.Sin(a1) * DeckWheelRadius,
                DeckWheelOuterRadius - DeckWheelInnerRadius, 0.04f, 0.07f, 0.05f, 0.55f);
        }
        Renderer.EndLineBatch();

        // 内外圆各描一道细边，把环带和透明的圆心分开
        Renderer.BeginLineBatch();
        for (var i = 0; i < segments; i++)
        {
            var a0 = i * step;
            var a1 = (i + 1) * step;
            var cos0 = MathF.Cos(a0);
            var sin0 = MathF.Sin(a0);
            var cos1 = MathF.Cos(a1);
            var sin1 = MathF.Sin(a1);

            Renderer.AddLine(
                centerX + cos0 * DeckWheelOuterRadius, centerY + sin0 * DeckWheelOuterRadius,
                centerX + cos1 * DeckWheelOuterRadius, centerY + sin1 * DeckWheelOuterRadius,
                1.5f, 0.72f, 0.84f, 0.58f, 0.9f);
            Renderer.AddLine(
                centerX + cos0 * DeckWheelInnerRadius, centerY + sin0 * DeckWheelInnerRadius,
                centerX + cos1 * DeckWheelInnerRadius, centerY + sin1 * DeckWheelInnerRadius,
                1.2f, 0.62f, 0.74f, 0.50f, 0.75f);
        }
        Renderer.EndLineBatch();
    }

    // ───────────────────────── 幻影坦克伪装轮盘 ─────────────────────────

    /// <summary>选中幻影坦克后按 X：打开伪装轮盘；没有选中幻影返回 false。</summary>
    private bool TryOpenMirageWheel()
    {
        Unit? mirage = null;
        foreach (var unit in _world.SelectedUnits)
        {
#if NEX_BETA
            if (_skills.CanExecute(unit, PlayerOwner, SkillCommand.Disguise))
#else
            if (!unit.IsDead && !unit.IsLoaded && unit.CanDisguiseAsTree)
#endif
            {
                mirage = unit;
                break;
            }
        }

        if (mirage is null)
            return false;

        CloseWeaponPicker();
        CloseCarrierDeckWheel();
        _mirageWheelUnitId = mirage.Id;
        _mirageWheelOpen = true;
        return true;
    }

    private void CloseMirageWheel()
    {
        _mirageWheelOpen = false;
        _mirageWheelUnitId = -1;
    }

    /// <summary>轮盘挂靠的幻影坦克；阵亡或消失后返回 null，轮盘随之收起。</summary>
    private Unit? FindMirageForWheel()
    {
        foreach (var unit in _world.Units)
        {
            if (unit.Id == _mirageWheelUnitId && !unit.IsDead)
                return unit;
        }

        return null;
    }

    /// <summary>轮盘中心固定在幻影坦克屏幕位置的上方。</summary>
    private (float X, float Y) MirageWheelCenter(Unit mirage)
    {
        var feet = FeetPosition(mirage);
        return (feet.X, feet.Y - MirageWheelLift);
    }

    /// <summary>
    /// 光标命中的扇区：0 上（默认树）、1 左（1 号）、2 下（2 号）、3 右（3 号）；
    /// -1 表示没点在圆盘里。方向与绘制分界保持完全一致。
    /// </summary>
    private int HitMirageWheelSector()
    {
        var mirage = FindMirageForWheel();
        if (mirage is null)
            return -1;

        var (centerX, centerY) = MirageWheelCenter(mirage);
        var dx = Input.MouseX - centerX;
        var dy = Input.MouseY - centerY;
        var distance = MathF.Sqrt(dx * dx + dy * dy);
        if (distance < MirageWheelInnerRadius * 0.5f || distance > MirageWheelOuterRadius)
            return -1;

        if (MathF.Abs(dx) > MathF.Abs(dy))
            return dx < 0f ? 1 : 3;

        return dy < 0f ? 0 : 2;
    }

    /// <summary>轮盘打开时的左键：点扇区就应用对应伪装，点空白保持轮盘打开。</summary>
    private void HandleMirageWheelLeftClick()
    {
        if (FindMirageForWheel() is null)
        {
            CloseMirageWheel();
            return;
        }

        var sector = HitMirageWheelSector();
        if (sector < 0)
            return;

        if (sector == 0)
            ApplyMirageDisguiseToSelection(DisguiseForm.Tree, null);
        else
            ApplyMirageDisguiseSlotToSelection(sector - 1);

        CloseMirageWheel();
    }

    /// <summary>把伪装形态应用到所有选中的幻影坦克。</summary>
    private void ApplyMirageDisguiseToSelection(DisguiseForm form, string? type)
    {
        foreach (var unit in _world.SelectedUnits)
        {
#if NEX_BETA
            if (_skills.CanExecute(unit,PlayerOwner,SkillCommand.Disguise))
#else
            if (!unit.IsDead && unit.CanDisguiseAsTree)
#endif
                _world.DisguiseMirage(unit, form, type);
        }
    }

    private void ApplyMirageDisguiseSlotToSelection(int slot)
    {
        foreach (var unit in _world.SelectedUnits)
        {
#if NEX_BETA
            if (_skills.CanExecute(unit,PlayerOwner,SkillCommand.Disguise))
#else
            if (!unit.IsDead && unit.CanDisguiseAsTree)
#endif
                _world.ApplyMirageDisguiseSlot(unit, slot);
        }
    }

    /// <summary>
    /// 按住 Alt 点战场：选中的幻影坦克复制成点到的目标。优先级为单位 → 建筑 → 树木，
    /// 什么都没点中则返回 false，让点击继续走原有流程。
    /// </summary>
    private bool TryHandleMirageDisguiseClick(float tileX, float tileY)
    {
        if (!HasSelectedMirage())
            return false;

#if NEX_BETA
        var targetUnit = PickUnitAtScreen(Input.MouseX, Input.MouseY);
#else
        var targetUnit = PickUnitAtScreen(Input.MouseX, Input.MouseY) ?? PickWorldUnit(tileX, tileY, 0.9f);
#endif
        if (targetUnit is not null && !targetUnit.IsLoaded && !targetUnit.IsDockedOnCarrier)
        {
            ApplyMirageDisguiseToSelection(DisguiseForm.Unit, targetUnit.Type);
            return true;
        }

#if NEX_BETA
        var structure = PickStructureAtScreen(Input.MouseX, Input.MouseY);
#else
        var structure = PickWorldStructure(tileX, tileY);
#endif
        if (structure is not null)
        {
            ApplyMirageDisguiseToSelection(DisguiseForm.Structure, structure.Type);
            return true;
        }

        if (TryPickTreeAt((int)MathF.Floor(tileX), (int)MathF.Floor(tileY)))
        {
            ApplyMirageDisguiseToSelection(DisguiseForm.Tree, null);
            return true;
        }

        return false;
    }

    private bool HasSelectedMirage()
    {
        foreach (var unit in _world.SelectedUnits)
#if NEX_BETA
            if (_skills.CanExecute(unit,PlayerOwner,SkillCommand.Disguise))
#else
            if (!unit.IsDead && !unit.IsLoaded && unit.CanDisguiseAsTree)
#endif
                return true;

        return false;
    }

    /// <summary>这一格上是否还立着树（被重型单位压平后就不算；石头不算树）。</summary>
    private bool TryPickTreeAt(int cellX, int cellY)
    {
        foreach (var decoration in _decorations)
        {
            if (decoration.CellX == cellX && decoration.CellY == cellY
                && IsDecorationAlive(decoration) && IsTreeSprite(decoration.Sprite))
                return true;
        }

        return false;
    }

    /// <summary>这块装饰素材是不是树（而不是石头）：三块地形的树表都查一遍。</summary>
    private bool IsTreeSprite(DecorationSprite sprite)
    {
        foreach (var trees in _zoneTrees)
            if (trees.Contains(sprite))
                return true;

        return false;
    }

    /// <summary>画轮盘：四个 90° 扇区围成一圈，图标分别贴在上下左右四个方向。</summary>
    private void DrawMirageWheel()
    {
        if (!_mirageWheelOpen)
            return;

        var mirage = FindMirageForWheel();
        if (mirage is null)
        {
            CloseMirageWheel();
            return;
        }

        var (centerX, centerY) = MirageWheelCenter(mirage);
        var hovered = HitMirageWheelSector();
        DrawMirageWheelSectors(centerX, centerY, hovered);

        var slotRadius = (MirageWheelInnerRadius + MirageWheelOuterRadius) * 0.5f;
        var slots = _world.MirageDisguiseSlots;

        // 上：默认树木；左 / 下 / 右：1 / 2 / 3 号备选
        DrawMirageWheelIcon(centerX, centerY - slotRadius, null, 0, hovered == 0);
        DrawMirageWheelIcon(centerX - slotRadius, centerY, SlotAt(slots, 0), 1, hovered == 1);
        DrawMirageWheelIcon(centerX, centerY + slotRadius, SlotAt(slots, 1), 2, hovered == 2);
        DrawMirageWheelIcon(centerX + slotRadius, centerY, SlotAt(slots, 2), 3, hovered == 3);
    }

    private static GameWorld.MirageDisguiseChoice? SlotAt(
        IReadOnlyList<GameWorld.MirageDisguiseChoice> slots, int index)
        => index < slots.Count ? slots[index] : null;

    /// <summary>一个扇区图标：有备选就画 cameo，上方的树木槽直接画伪装树贴图。</summary>
    private void DrawMirageWheelIcon(float x, float y,
        GameWorld.MirageDisguiseChoice? choice, int number, bool hovered)
    {
        const float size = 40f;
        var half = size * 0.5f;
        Renderer.Fill(x - half, y - half, size, size,
            hovered ? 0.20f : 0.07f, hovered ? 0.28f : 0.11f, hovered ? 0.16f : 0.08f, 0.92f);

        var iconSize = size - 8f;
        if (choice is { } value && _cameos.TryGetValue(value.Type, out var cameo))
        {
            Renderer.Draw(cameo, x - iconSize * 0.5f, y - iconSize * 0.5f, iconSize, iconSize * 0.8f);
        }
        else if (number == 0)
        {
            _disguiseTree?.EnsureTextures();
            if (_disguiseTree is not null)
                Renderer.Draw(_disguiseTree.BodyTexture, x - iconSize * 0.5f, y - iconSize * 0.5f,
                    iconSize, iconSize);
        }

        if (number > 0)
            DrawNumber(number, x - 2f, y + half - 9f, 1.4f);
    }

    /// <summary>四个扇区：上 / 左 / 下 / 右，悬停时提亮。</summary>
    private void DrawMirageWheelSectors(float centerX, float centerY, int hovered)
    {
        // 屏幕坐标 y 向下：-135°→-45° 是上半区，其余三个按顺时针依次排开
        var starts = new[] { -135f, 135f, 45f, -45f };
        for (var sector = 0; sector < 4; sector++)
        {
            var start = starts[sector] * MathF.PI / 180f;
            var end = start + MathF.PI * 0.5f;
            var active = sector == hovered;
            var r = active ? 0.30f : 0.10f;
            var g = active ? 0.40f : 0.15f;
            var b = active ? 0.24f : 0.10f;
            var a = active ? 0.85f : 0.55f;

            const int segments = 12;
            for (var i = 0; i < segments; i++)
            {
                var a0 = start + (end - start) * i / segments;
                var a1 = start + (end - start) * (i + 1) / segments;
                var x0 = centerX + MathF.Cos(a0) * MirageWheelInnerRadius;
                var y0 = centerY + MathF.Sin(a0) * MirageWheelInnerRadius;
                var x1 = centerX + MathF.Cos(a1) * MirageWheelInnerRadius;
                var y1 = centerY + MathF.Sin(a1) * MirageWheelInnerRadius;
                var x2 = centerX + MathF.Cos(a1) * MirageWheelOuterRadius;
                var y2 = centerY + MathF.Sin(a1) * MirageWheelOuterRadius;
                var x3 = centerX + MathF.Cos(a0) * MirageWheelOuterRadius;
                var y3 = centerY + MathF.Sin(a0) * MirageWheelOuterRadius;
                Renderer.FillTriangle(x0, y0, x1, y1, x2, y2, r, g, b, a);
                Renderer.FillTriangle(x0, y0, x2, y2, x3, y3, r, g, b, a);
            }
        }

        const int ringSegments = 64;
        Renderer.BeginLineBatch();
        for (var i = 0; i < ringSegments; i++)
        {
            var a0 = MathF.PI * 2f * i / ringSegments;
            var a1 = MathF.PI * 2f * (i + 1) / ringSegments;
            Renderer.AddLine(
                centerX + MathF.Cos(a0) * MirageWheelOuterRadius, centerY + MathF.Sin(a0) * MirageWheelOuterRadius,
                centerX + MathF.Cos(a1) * MirageWheelOuterRadius, centerY + MathF.Sin(a1) * MirageWheelOuterRadius,
                1.6f, 0.78f, 0.86f, 0.62f, 0.9f);
        }
        Renderer.EndLineBatch();
    }

    // ───────────────────────── 幻影坦克伪装绘制 ─────────────────────────

    /// <summary>按当前伪装形态画伪装体：树 / 单位 / 建筑三种形态共用同一套淡入淡出。</summary>
    private void DrawMirageDisguise(Unit unit, float feetX, float feetY, float alpha)
    {
        if (alpha <= 0.001f)
            return;

        if (unit.DisguiseKind == DisguiseForm.Unit
            && DrawDisguiseUnitArt(unit, feetX, feetY, alpha))
            return;

        if (unit.DisguiseKind == DisguiseForm.Structure
            && DrawDisguiseStructureArt(unit, feetX, feetY, alpha))
            return;

        DrawDisguiseTree(unit, feetX, feetY, alpha);
    }

    /// <summary>
    /// 把伪装目标单位的模型画在幻影坦克脚下；找不到对应美术时返回 false。
    /// 分别使用车体和炮塔的朝向，避免两套朝向数混用。
    /// </summary>
    private bool DrawDisguiseUnitArt(Unit unit, float feetX, float feetY, float alpha)
    {
        var type = unit.DisguiseType;
        int facing = unit.Facing;
#if !NEX_BETA
        int turretFacing = unit.TurretFacing;
#endif
        if (string.IsNullOrEmpty(type))
            return false;

        var artType = BaseAircraftArtType(type);
        var scale = Zoom;
        var originX = MathF.Round(feetX);
        var originY = MathF.Round(feetY);

#if NEX_BETA
        if (_unitArts.TryGetValue(artType, out var body))
        {
            var projection = VoxelSurface.Projection(originX, originY, originY - Height * .5f, Height * .5f + 2048f);
            var light = LightAtUnit(unit);
            var pick = _unitPicks.For(unit);
            var size = Matrix4x4.CreateScale(scale);
            body.DrawSolid(Renderer, 0, body.FacingRotation(facing) * size, projection, alpha, 0, light, pick);
            var mount = Matrix4x4.CreateRotationZ(unit.TurretFacing * MathF.Tau / Unit.TurretFacings) * size;
            if (_turretArts.TryGetValue(artType, out var turret))
                turret.DrawSolid(Renderer, 0, mount, projection, alpha, 0, light, pick);
            if (_splitModels.TryGetValue(artType, out var split))
            {
                pick.DrawVoxels(Renderer, split.Low, split.Local * mount, projection, alpha, 0, light);
                pick.DrawVoxels(Renderer, split.High, split.Local * mount, projection, alpha, 0, light);
            }
            else if (_barrelArts.TryGetValue(artType, out var barrel))
                barrel.DrawSolid(Renderer, 0, mount, projection, alpha, 0, light, pick);
            return true;
        }
#else
        if (_voxelSprites.TryGetValue(artType, out var sprites))
        {
            var sprite = PartSprite(_unitArts, _voxelSprites, artType, 0, facing)
                ?? sprites[Math.Clamp(facing, 0, sprites.Length - 1)];
            Renderer.Draw(sprite.Texture,
                MathF.Round(originX - sprite.AnchorX * scale),
                MathF.Round(originY - sprite.AnchorY * scale),
                sprite.Texture.Width * scale, sprite.Texture.Height * scale, alpha);

            // 伪装成载具时连炮塔和炮管一起画，才算完整复制了对方的模型。
            // 炮塔 / 炮管图集是 128 向的，必须用 unit.TurretFacing 这一套索引；
            // 用 64 向的车体朝向会把炮塔画成一半角度，看起来就是炮塔没归正
            DrawVoxelSprite(PartSprite(_turretArts, _turretSprites, artType, 0, turretFacing),
                originX, originY, scale, 0f, 0f, 1f, alpha);

            // 双管目标（天启等）和正常渲染一样拆成左右两根，避免两根炮管共用一个轴心画歪
            if (_barrelHalves.TryGetValue(artType, out var barrelHalves))
            {
                var turretIndex = ((turretFacing % barrelHalves.Low.Length) + barrelHalves.Low.Length)
                    % barrelHalves.Low.Length;
                DrawVoxelSprite(barrelHalves.Low[turretIndex],
                    originX, originY, scale, 0f, 0f, 1f, alpha);
                DrawVoxelSprite(barrelHalves.High[turretIndex],
                    originX, originY, scale, 0f, 0f, 1f, alpha);
            }
            else
            {
                DrawVoxelSprite(PartSprite(_barrelArts, _barrelSprites, artType, 0, turretFacing),
                    originX, originY, scale, 0f, 0f, 1f, alpha);
            }

            return true;
        }
#endif

        if (TryGetSequenceArt(artType, out var sequence))
        {
            var action = sequence.Ready;
            var direction = SequenceDirection(facing, sequence.Directions);
            float x = MathF.Round(originX - action.AnchorX(0, direction) * scale);
            float y = MathF.Round(originY - action.AnchorY(0, direction) * scale);
            float w = action.CellWidth * scale, h = action.CellHeight * scale;
            Renderer.DrawRegion(action.Atlas, direction * action.CellWidth, 0, action.CellWidth, action.CellHeight,
                x, y, w, h, alpha);
#if NEX_BETA
            _unitPicks.Sprite(unit, action.Atlas.Coverage, x, y, w, h,
                direction * action.CellWidth, 0, action.CellWidth, action.CellHeight);
#endif
            return true;
        }

        // 步兵：直接用站立帧，静态贴地
        var art = artType switch
        {
            "gi" => _giArt,
            ProductCatalog.EngineerType => _engineerArt,
            _ => _consArt,
        };
        var texture = art.GetFrame(0);
        if (texture is null)
            return false;

        var width = texture.Width * scale;
        var height = texture.Height * scale;
        float left = MathF.Round(originX - width * .5f), top = MathF.Round(originY - height);
        Renderer.Draw(texture, left, top, width, height, alpha);
#if NEX_BETA
        _unitPicks.Sprite(unit, texture.Coverage, left, top, width, height);
#endif
        return true;
    }

    /// <summary>把伪装目标建筑的成品贴图画在幻影坦克位置；找不到建筑美术时返回 false。</summary>
    private bool DrawDisguiseStructureArt(Unit unit, float feetX, float feetY, float alpha)
    {
        var type = unit.DisguiseType;
        int owner = unit.Owner;
        if (string.IsNullOrEmpty(type) || !_buildingArt.TryGetValue(type, out var art))
            return false;

#if NEX_BETA
        var tile = ScreenToTile(feetX,feetY);
        if (V1For(type,owner,(int)tile.X,(int)tile.Y) is {} disguise)
        {
            float w = disguise.Layout.W*Zoom, h = disguise.Layout.H*Zoom;
            Renderer.Draw(disguise.Body,feetX-w*.5f,feetY-h,w,h,alpha);
            _unitPicks.Sprite(unit, disguise.BodyMask, feetX-w*.5f, feetY-h, w, h);
            return true;
        }
#endif
        var textures = art.TexturesFor(owner, PaletteFor(owner));
        if (textures.Frames.Length == 0)
            return false;

        var width = art.CanvasWidth * Zoom;
        var height = art.CanvasHeight * Zoom;
        float left = MathF.Round(feetX - width * .5f), top = MathF.Round(feetY - height);
        Renderer.Draw(textures.Frames[0], left, top, width, height, alpha);
#if NEX_BETA
        _unitPicks.Sprite(unit, art.DisguiseMask(PaletteFor(owner)), left, top, width, height);
#endif
        return true;
    }

#if !NEX_BETA
    private void DrawSidebar()
    {
        var cameoEnd = SidebarCameoTop + CameoCellHeight * SidebarCameoRows;

        // 建造槽底图纵向平铺 10 行；空出来的槽位就是原版侧边栏里待填的凹槽
        for (var y = SidebarCameoTop; y < cameoEnd; y += CameoCellHeight)
            Renderer.Draw(_sidebarCameo, SidebarLeft, y, SidebarWidth, CameoCellHeight);

        // 建造栏左侧贴着原版电量格条，一格格按当前发电量点亮
        DrawPowerRail();

        // 建造栏下面直接用原版结尾图收口，到这里侧栏界面就结束了；
        // 再往下不再铺任何底衬，空白处直接露出地图，主视图一直延伸到窗口底部
        Renderer.Draw(_sidebarBottom, SidebarLeft, SidebarFooterTop, SidebarWidth, SidebarBottomHeight);

        // 资金、雷达和盟军按键按显示顺序排列。
        Renderer.Fill(SidebarLeft, 0f, SidebarWidth, SidebarHudHeight, 0.02f, 0.02f, 0.03f, 1f);
        Renderer.Fill(SidebarLeft, 0f, SidebarWidth, 1f * SidebarScale, 0.55f, 0.60f, 0.72f, 0.9f);
        Renderer.Fill(SidebarLeft, SidebarHudHeight - 1f * SidebarScale, SidebarWidth, 1f * SidebarScale,
            0.32f, 0.36f, 0.44f, 0.9f);

        Renderer.Fill(SidebarLeft,ToolbarTop,SidebarWidth,SidebarCameoTop-ToolbarTop,.055f,.09f,.135f,1);
        if (_sidebarRadarFrames.Length > 0)
        {
            // 开机动画只播一次：播完停在最后一帧，屏幕随后交给满尺寸的小地图；
            // 断电时同一段动画倒放一遍，恢复供电后再从头正放
            var frame = _radarPower.FrameIndex(_sidebarRadarFrames.Length);
            Renderer.Draw(_sidebarRadarFrames[frame], SidebarLeft, SidebarRadarTop,
                SidebarWidth, SidebarRadarHeight);
        }

        DrawAvKeys(new OpsCanvas(Input,Width,Height,Renderer,SidebarScale),SidebarLeft/SidebarScale);
    }

    private void DrawHud()
    {
        // 顶部黑色显示带只显示资金；电力改由侧栏左侧的电量格条呈现
        var numberPixel = 2f * SidebarScale;
        var textTop = (SidebarHudHeight - 5f * numberPixel) / 2f;

        var credits = _world.Credits;
        var creditsWidth = credits.ToString().Length * 5f * numberPixel - 2f * numberPixel;
        DrawNumber(credits,
            SidebarLeft + (SidebarWidth - creditsWidth) / 2f,
            textTop, numberPixel, 0.64f, 0.82f, 1f);

        if (_playerFaction == Faction.Soviet)
            UiText.Draw(Renderer, FactionLabel, SidebarLeft + 5f * SidebarScale, 2f * SidebarScale,
                14f * SidebarScale, (238, 128, 110));
    }

    /// <summary>
    /// 侧栏左侧的电量格条：整条高度就是能量槽位。
    /// 按当前发电量决定绿 / 黄 / 红三段的长度——发电越多绿色越长，
    /// 黄色和红色从脚下相应变短；整条也不会超过槽位高度，满了最多和槽位一样高。
    /// 场上一个电厂都没有时不显示；有建筑用电却发不出电时整条红格闪烁。
    /// </summary>
    private void DrawPowerRail()
    {
        if (_powerCells.Length < 4)
            return;

        var output = _world.PowerOutputFor(PlayerOwner);
        var usage = _world.PowerUsageFor(PlayerOwner);

        // 既没有发电也没有用电（比如刚开局只有基地车）时不显示电量格条
        if (output <= 0 && usage <= 0)
            return;

        var cellHeight = PowerRailCellHeight * SidebarScale;
        var cellWidth = PowerRailCellWidth * SidebarScale;
        var bottom = SidebarFooterTop;
        var cells = (int)MathF.Round((bottom - SidebarCameoTop) / cellHeight);
        var x = SidebarLeft + PowerRailLeft * SidebarScale;

        // 有建筑在用电却一点电都发不出来：整条红格闪烁
        if (output <= 0)
        {
            var redOn = (int)(_elapsed * 2f) % 2 == 0;
            for (var i = 0; i < cells; i++)
                Renderer.Draw(_powerCells[redOn ? 3 : 0], x, bottom - (i + 1) * cellHeight,
                    cellWidth, cellHeight);
            return;
        }

        // 发电比例决定绿色段：发电越足绿色越长，封顶到整条槽位
        var level = Math.Clamp(output / (float)PowerRailFullPower, 0f, 1f);
        var greenCells = (int)MathF.Round(level * cells);
        var restCells = cells - greenCells;
        var yellowCells = (int)MathF.Round(restCells * PowerRailYellowShare);

        for (var i = 0; i < cells; i++)
        {
            // 从下往上：底部红色、中段黄色、顶部绿色
            var frame = i < restCells - yellowCells ? 3
                : i < restCells ? 2
                : 1;
            Renderer.Draw(_powerCells[frame], x, bottom - (i + 1) * cellHeight, cellWidth, cellHeight);
        }
    }

    /// <summary>侧边栏建造槽：按当前页签逐项摆放按钮，槽底色来自 side2.shp。</summary>
    private void DrawBuildPanel()
    {
        var items = SidebarItems;
        var buttonWidth = CameoSlotWidth * SidebarScale;
        var buttonHeight = CameoSlotHeight * SidebarScale;
        var border = 1.5f * SidebarScale;
        var costPixel = 1f * SidebarScale;

        // 同时施工的建筑已经排满时，所有建筑图标压暗，等某座完工再亮回来
        var constructionLimitReached = !_world.CanStartConstruction(PlayerOwner);

        // 停机位不够：鼠标悬停在飞机图标上说明原因，玩家才知道为什么点不动
        var noAirfieldBerth = !_world.HasFreeAirfieldBerth(PlayerOwner);
        var noCarrierBerth = !_world.HasFreeCarrierBerth(PlayerOwner);

#if NEX_BETA
        var start = BuildPageStart(items.Length);
        var count = Math.Min(BuildItemsPerPage, items.Length - start);
#else
        const int start = 0;
        var count = items.Length;
#endif

        for (var local = 0; local < count; local++)
        {
            var item = items[start + local];
            var affordable = _world.Credits >= item.Cost;
            var unlocked = item.StructureType is not null
                ? _world.IsUnlocked(PlayerOwner, item.StructureType)
                : item.ProductType is null || _world.IsProductUnlocked(PlayerOwner, item.ProductType);
            var blockedByLimit = constructionLimitReached && item.StructureType is not null;
            var isDeckVariant = item.ProductType is not null
                && ProductCatalog.IsCarrierDeckVariant(item.ProductType);
            var blockedByBerth = item.ProductType is not null
                && ProductCatalog.NeedsBerth(item.ProductType)
                && (isDeckVariant ? noCarrierBerth : noAirfieldBerth);
            var (bx, by) = BuildButtonOrigin(local);
            var (frameX, frameY, frameWidth, frameHeight) = CameoFrameRect(local);

            // 底色只铺在凹槽内部，给没有 cameo、退回本体贴图的条目当背板
            Renderer.Fill(frameX, frameY, frameWidth, frameHeight, 0.06f, 0.08f, 0.06f, 0.55f);

            DrawBuildIcon(item, local, frameX, frameY, frameWidth, frameHeight, affordable, unlocked,
                blockedByLimit, blockedByBerth);

            // 正在放置的建筑用绿框标出；步兵/载具按钮只是下单，不进入放置模式。
            // 画在图标之后，才不会被 cameo 盖住
            if (item.StructureType is not null && BuildType == item.StructureType)
            {
                Renderer.Fill(bx, by, buttonWidth, border, 0.42f, 0.94f, 0.48f, 1f);
                Renderer.Fill(bx, by + buttonHeight - border, buttonWidth, border, 0.42f, 0.94f, 0.48f, 1f);
                Renderer.Fill(bx, by, border, buttonHeight, 0.42f, 0.94f, 0.48f, 1f);
                Renderer.Fill(bx + buttonWidth - border, by, border, buttonHeight, 0.42f, 0.94f, 0.48f, 1f);
            }

            // 舰载型：左上角画一个甲板角标，和用同一套模型的机场型区分（未解锁时锁标会盖住它）
            if (isDeckVariant)
                DrawCarrierBadge(frameX + 2f * SidebarScale, frameY + 2f * SidebarScale);

            // 前置建筑未满足：图标压暗并在左上角挂一把锁，和「钱不够」区分开
            if (!unlocked)
                DrawLockMark(frameX + 2f * SidebarScale, frameY + 2f * SidebarScale);

            if (item.ProductType is not null)
                DrawProductionState(item, frameX, frameY, frameWidth, frameHeight);

            // 造价压在图标右上角：原版 cameo 底部自带建筑名称，数字落到名称上会糊成一团，
            // 先垫一层深色投影，图标底色再亮也能看清
            var costWidth = item.Cost.ToString().Length * 5f * costPixel - 2f * costPixel;
            var costX = bx + buttonWidth - costWidth - 2f * SidebarScale;
            var costY = by + 2f * SidebarScale;

            DrawNumber(item.Cost, costX + costPixel, costY + costPixel, costPixel, 0.05f, 0.05f, 0.05f);
            DrawNumber(item.Cost, costX, costY, costPixel);
        }

#if NEX_BETA
        // 多页时在面板底部画一排小圆点：当前页高亮，提示滚轮可以翻页
        var pageCount = Math.Max(1, (items.Length + BuildItemsPerPage - 1) / BuildItemsPerPage);
        if (pageCount > 1)
        {
            var dotSize = 4f * SidebarScale;
            var gap = 4f * SidebarScale;
            var totalWidth = pageCount * dotSize + (pageCount - 1) * gap;
            var dotX = SidebarLeft + (SidebarWidth - totalWidth) / 2f;
            // 画在侧边栏底部收口图上，避免压住最后一排 cameo 的造价数字
            var dotY = SidebarFooterTop + SidebarBottomHeight * 0.35f - dotSize * 0.5f;
            for (var p = 0; p < pageCount; p++)
            {
                var active = p == _buildPage;
                Renderer.Fill(dotX + p * (dotSize + gap), dotY, dotSize, dotSize,
                    active ? 0.96f : 0.32f, active ? 0.88f : 0.32f, active ? 0.52f : 0.32f, 0.9f);
            }
        }
#endif

        // 满 3 座还在造时，鼠标悬停在任意建筑图标上给出文字提示
        if (constructionLimitReached)
        {
            for (var local = 0; local < count; local++)
            {
                if (items[start + local].StructureType is null)
                    continue;

                var (bx, by) = BuildButtonOrigin(local);
                if (!IsInButton(bx, by, bx + buttonWidth, by + buttonHeight))
                    continue;

                DrawTooltip("已到达最大建造上限");
                break;
            }
        }

        // 停机位不够：鼠标悬停在飞机图标上说明原因，玩家才知道为什么点不动
        if (noAirfieldBerth || noCarrierBerth)
        {
            for (var local = 0; local < count; local++)
            {
                if (items[start + local].ProductType is not { } productType
                    || !ProductCatalog.NeedsBerth(productType))
                    continue;

                // 舰载型只看航母甲板，陆基型只看机场机位
                var blocked = ProductCatalog.IsCarrierDeckVariant(productType)
                    ? noCarrierBerth
                    : noAirfieldBerth;
                if (!blocked)
                    continue;

                var (bx, by) = BuildButtonOrigin(local);
                if (!IsInButton(bx, by, bx + buttonWidth, by + buttonHeight))
                    continue;

                DrawTooltip("暂无可用停机位");
                break;
            }
        }
    }

    /// <summary>鼠标悬停在建造图标上时显示的提示框。</summary>
    private void DrawTooltip(string message)
    {
        const int glyphSize = 16;
        const float glyphGap = 2f;

        var pixel = 1f * SidebarScale;
        var textWidth = message.Length * glyphSize * pixel + (message.Length - 1) * glyphGap * pixel;
        var textHeight = glyphSize * pixel;
        var padding = 4f * SidebarScale;
        var boxWidth = textWidth + padding * 2f;
        var boxHeight = textHeight + padding * 2f;

        // 侧边栏贴着右边，提示框放到鼠标左侧，纵向夹在窗口内
        var boxX = SidebarLeft - boxWidth - 8f * SidebarScale;
        var boxY = Math.Clamp(Input.MouseY - boxHeight / 2f, 4f, Height - boxHeight - 4f);

        var panelDrawn = false;
#if NEX_BETA
        // 原版对话框面板（bkgdmd.shp）压暗后当提示框底，比纯色块更接近原版
        panelDrawn = ShellArt.DrawDialogPanel(Renderer, boxX, boxY, boxWidth, boxHeight, 0.92f);
        if (panelDrawn)
            Renderer.Fill(boxX, boxY, boxWidth, boxHeight, 0f, 0f, 0f, 0.35f);
#endif

        if (!panelDrawn)
        {
            Renderer.Fill(boxX, boxY, boxWidth, boxHeight, 0.05f, 0.06f, 0.05f, 0.9f);
            Renderer.Fill(boxX, boxY, boxWidth, SidebarScale, 0.96f, 0.88f, 0.52f, 0.85f);
            Renderer.Fill(boxX, boxY + boxHeight - SidebarScale, boxWidth, SidebarScale,
                0.96f, 0.88f, 0.52f, 0.85f);
        }

        var cursor = boxX + padding;
        foreach (var ch in message)
        {
            if (UiGlyphs.TryGetValue(ch, out var glyph))
            {
                for (var row = 0; row < glyphSize; row++)
                {
                    for (var column = 0; column < glyphSize; column++)
                    {
                        if (glyph[row][column] != '#')
                            continue;

                        Renderer.Fill(cursor + column * pixel, boxY + padding + row * pixel,
                            pixel, pixel, 0.96f, 0.92f, 0.78f, 1f);
                    }
                }
            }

            cursor += glyphSize * pixel + glyphGap * pixel;
        }
    }

    /// <summary>
    /// 产品按钮上的生产信息：图标表层压一层黑色扇形表示当前任务的进度（原版样式），
    /// 右上角数字是排队数量，刚出厂时整块图标闪动，作为「单位已就绪」的提示。
    /// </summary>
    private void DrawProductionState(BuildItem item, float bx, float by, float width, float height)
    {
        var queued = _world.QueuedCountFor(PlayerOwner, item.ProductType!);
        var progress = _world.ProductionProgressFor(PlayerOwner, item.ProductType!);

#if NEX_BETA
        if (progress >= 0f)
            DrawProductionMask(bx, by, width, height, progress);
#else
        if (progress >= 0f)
            Renderer.Fill(bx + 1f * SidebarScale, by + 0.5f * SidebarScale,
                (width - 2f * SidebarScale) * Math.Clamp(progress, 0f, 1f), 1.5f * SidebarScale,
                0.36f, 0.82f, 0.40f, 0.95f);
#endif

        // 排队数量放左上角：右上角留给造价，两个数字才不会叠在一起
        if (queued > 0)
            DrawNumber(queued, bx + 2f * SidebarScale, by + 3f * SidebarScale,
                1f * SidebarScale, 0.96f, 0.88f, 0.52f);

        if (_world.ReadyFlashLeft(PlayerOwner, item.ProductType!) > 0f && (int)(_elapsed * 4f) % 2 == 0)
            Renderer.Fill(bx, by, width, height, 0.96f, 0.92f, 0.42f, 0.24f);
    }

#if NEX_BETA
    /// <summary>
    /// 原版建造进度：图标上盖一层黑色扇形，从 12 点方向顺时针随进度收缩，
    /// 建造完成时遮罩完全消失，不再有额外的进度条。
    /// </summary>
    private void DrawProductionMask(float bx, float by, float width, float height, float progress)
    {
        var sweep = (1f - Math.Clamp(progress, 0f, 1f)) * MathF.PI * 2f;
        if (sweep <= 0.001f)
            return;

        var centerX = bx + width / 2f;
        var centerY = by + height / 2f;
        // 半径取对角线的一半，遮罩才能完整盖住矩形按钮的四个角
        var radius = MathF.Sqrt(width * width + height * height) / 2f + 1f;
        const float start = -MathF.PI / 2f;

        // 按 15° 一片拆成三角扇，片数随剩余角度变化
        var segments = Math.Max(1, (int)MathF.Ceiling(sweep / (MathF.PI / 12f)));
        for (var i = 0; i < segments; i++)
        {
            var a0 = start + sweep * i / segments;
            var a1 = start + sweep * (i + 1) / segments;
            Renderer.FillTriangle(centerX, centerY,
                centerX + MathF.Cos(a0) * radius, centerY + MathF.Sin(a0) * radius,
                centerX + MathF.Cos(a1) * radius, centerY + MathF.Sin(a1) * radius,
                0f, 0f, 0f, 0.62f);
        }
    }
#endif

#endif
    /// <summary>
    /// 建造按钮里的缩略图：优先画原版 cameo（60×48 的成品图标，自带背景与名称），
    /// 并且严格贴进 side2.shp 的黑框凹槽里，而不是按按钮区域居中；
    /// 没有 cameo 的条目（机枪塔）退回本体首帧或单位精灵。
    /// </summary>
    private void DrawBuildIcon(BuildItem item, int index, float bx, float by, float width, float height,
        bool affordable, bool unlocked, bool constructionBlocked, bool berthBlocked)
    {
        // 舰载型直接用基础机型的 cameo（入侵者 / 黑鹰），和模型一样是同一种飞机的两套建造权限
        var key = item.StructureType ?? BaseAircraftArtType(item.ProductType!);
        if (_cameos.TryGetValue(key, out var cameo))
        {
            // 买不起、前置未满足、施工排满或没有停机位时把 cameo 压暗，和可用状态区分开
            var cameoUsable = item.StructureType is not null
                ? affordable && unlocked && !constructionBlocked
                : affordable && HasFactoryFor(item.ProductType!) && !berthBlocked;

            // 原版 cameo 是 60×48 的成品图，按 1:1 铺满整个按钮；
            // 缩放到凹槽里会把底部烘焙的汉字压糊，所以这里不做缩放
            var (iconX, iconY, iconWidth, iconHeight) = BuildButtonRect(index);

            Renderer.Draw(cameo, iconX, iconY, iconWidth, iconHeight,
                cameoUsable ? 1f : 0.35f);
            return;
        }

        var maxWidth = width - 7f * SidebarScale;
        var maxHeight = height - 13f * SidebarScale;
        var iconTop = 1.5f * SidebarScale;

        if (item.StructureType is not null)
        {
            if (!_buildingArt.TryGetValue(item.StructureType, out var art))
                return;

#if NEX_BETA
            // The original GAGUN has no cameo. Keep the original SHP thumbnail in the Allied deck.
            if (!DeckOn && V1For(item.StructureType,PlayerOwner,0,0) is {} icon)
            {
                float ratio = MathF.Min(maxWidth/icon.Body.Width,maxHeight/icon.Body.Height);
                float w = icon.Body.Width*ratio, h = icon.Body.Height*ratio;
                Renderer.Draw(icon.Body,bx+(width-w)/2f,by+iconTop+(maxHeight-h)/2f,w,h,
                    affordable && unlocked && !constructionBlocked ? 1f : 0.35f);
                return;
            }
#endif
            var texture = art.TexturesFor(PlayerOwner, PaletteFor(PlayerOwner)).Frames[0];
            var scale = MathF.Min(maxWidth / art.CanvasWidth, maxHeight / art.CanvasHeight);
            var drawWidth = art.CanvasWidth * scale;
            var drawHeight = art.CanvasHeight * scale;

            Renderer.Draw(texture,
                bx + (width - drawWidth) / 2f,
                by + iconTop + (maxHeight - drawHeight) / 2f,
                drawWidth, drawHeight,
                affordable && unlocked && !constructionBlocked ? 1f : 0.35f);
            return;
        }

        var productTexture = ProductTexture(item.ProductType!);
        if (productTexture is null)
            return;

        var unitScale = MathF.Min(maxWidth / productTexture.Width, maxHeight / productTexture.Height);
        var unitWidth = productTexture.Width * unitScale;
        var unitHeight = productTexture.Height * unitScale;

        // 没有能造它的工厂、或者停机位不够时同样压暗，玩家一眼能看出现在点不了
        var usable = affordable && HasFactoryFor(item.ProductType!) && !berthBlocked;
        Renderer.Draw(productTexture,
            bx + (width - unitWidth) / 2f,
            by + iconTop + (maxHeight - unitHeight) / 2f,
            unitWidth, unitHeight,
            usable ? 1f : 0.35f);
    }

    /// <summary>建造按钮左上角的挂锁：科技树前置建筑还没造出来时挂在图标角落。</summary>
    private void DrawLockMark(float x, float y)
    {
        var s = SidebarScale;
        Renderer.Fill(x + 1f * s, y, 1f * s, 2.5f * s, 0.86f, 0.82f, 0.50f, 0.95f);
        Renderer.Fill(x + 3f * s, y, 1f * s, 2.5f * s, 0.86f, 0.82f, 0.50f, 0.95f);
        Renderer.Fill(x, y + 2f * s, 5f * s, 4.5f * s, 0.86f, 0.82f, 0.50f, 0.95f);
        Renderer.Fill(x + 2f * s, y + 3f * s, 1f * s, 2f * s, 0.08f, 0.08f, 0.06f, 0.95f);
    }

    /// <summary>产品按钮的缩略图：载具取体素的正面朝向，步兵取 SHP 的首帧。</summary>
    private Texture? ProductTexture(string productType)
    {
        productType = BaseAircraftArtType(productType);
        if (_voxelSprites.TryGetValue(productType, out var sprites) && sprites.Length > 0)
            return sprites[0].Texture;

        return productType switch
        {
            "gi" => _giArt.GetFrame(0),
            "engineer" => _engineerArt.GetFrame(0),
            _ => null,
        };
    }

    /// <summary>自己是否有一座能造这个产品的工厂，用来把不可用的按钮压暗。舰载型改为看有没有航母。</summary>
    private bool HasFactoryFor(string productType)
    {
        if (ProductCatalog.IsCarrierDeckVariant(productType))
            return _world.HasCompletedCarrier(PlayerOwner);

        foreach (var structure in _world.Structures)
        {
            if (structure.Owner != PlayerOwner || structure.IsDead || structure.IsUnderConstruction)
                continue;

            if (ProductCatalog.CanProduce(structure.Type, productType))
                return true;
        }

        return false;
    }

    /// <summary>
    /// 推进右下角建造面板的弹出 / 缩回动画。选中生产者时滑出来；
    /// 取消选择后不再有生产者，但用最后缓存的内容把缩回动画画完。
    /// </summary>
    private void UpdateProductionPanel(float dt)
    {
        var visible = TryGetProductionProducer(out var structure, out var carrier, out var products);
        if (visible)
        {
            _productionPanelStructure = structure;
            _productionPanelCarrier = carrier;
            _productionPanelProducts = products;
        }

        var target = visible ? 1f : 0f;
        var step = ProductionPanelSlideSpeed * dt;
        if (_productionPanelSlide < target)
            _productionPanelSlide = MathF.Min(target, _productionPanelSlide + step);
        else if (_productionPanelSlide > target)
            _productionPanelSlide = MathF.Max(target, _productionPanelSlide - step);

        // 完全缩回且确实没有选中生产者时，再清掉缓存
        if (_productionPanelSlide <= 0f && !visible)
        {
            _productionPanelStructure = null;
            _productionPanelCarrier = null;
            _productionPanelProducts = Array.Empty<ProductDefinition>();
        }
    }

    /// <summary>
    /// 推进超级武器面板的弹出 / 缩回：选中已完工的超级武器建筑时滑出，
    /// 取消选择后缩回。缩回途中保留最后一次的建筑，避免面板瞬间变空。
    /// </summary>
    private void UpdateSuperWeaponPanel(float dt)
    {
        var selected = _world.SelectedStructure;
        var visible = selected is not null
            && selected.Owner == PlayerOwner
            && GameWorld.IsSuperWeaponStructure(selected.Type)
            && !selected.IsDead && !selected.IsUnderConstruction;

        if (visible)
            _superWeaponPanelStructure = selected;

        var target = visible ? 1f : 0f;
        var step = ProductionPanelSlideSpeed * dt;
        if (_superWeaponPanelSlide < target)
            _superWeaponPanelSlide = MathF.Min(target, _superWeaponPanelSlide + step);
        else if (_superWeaponPanelSlide > target)
            _superWeaponPanelSlide = MathF.Max(target, _superWeaponPanelSlide - step);

        if (_superWeaponPanelSlide <= 0f && !visible)
            _superWeaponPanelStructure = null;

        // 瞄准期间建筑被打掉或仍在施工，自动退出瞄准
        if (_superWeaponTargeting is not null
            && (_superWeaponTargeting.IsDead || _superWeaponTargeting.IsUnderConstruction))
            _superWeaponTargeting = null;

        if (_weatherFlashLeft > 0f)
            _weatherFlashLeft = MathF.Max(0f, _weatherFlashLeft - dt);
    }

    /// <summary>
    /// 右下角独立建造面板：选中生产建筑时列出该建筑的产品，选中航母时列出舰载机。
    /// 每格直接复用主建造栏的 84×50 槽位底图，60×48 的 cameo 镶进槽位凹槽，
    /// 左上角显示队列数、右上角显示造价，底部读条显示生产进度，
    /// 下一行显示总建造秒数与生产中的剩余秒数。面板贴着屏幕右边界滑入 / 缩回。
    /// </summary>
    private void DrawProductionPanel()
    {
        var products = _productionPanelProducts;
        if (products.Length == 0 || _productionPanelSlide <= 0f)
            return;

        var structure = _productionPanelStructure;
        var carrier = _productionPanelCarrier;

        GetProductionPanelRect(products, out var panelLeft, out var panelTop, out var panelRight,
            out var panelBottom, out var columns);

        // 缓动后整块从屏幕下边缘外升上来，收回去时重新沉到下面
        var eased = _productionPanelSlide * _productionPanelSlide * (3f - 2f * _productionPanelSlide);
        var slideOffset = (1f - eased) * (panelBottom - panelTop);
        panelTop += slideOffset;
        panelBottom += slideOffset;

        var panelWidth = panelRight - panelLeft;
        var panelHeight = panelBottom - panelTop;

        // 深色底衬只负责信息行和面板缝隙；槽位金属底板直接铺主建造栏同款 side2 行，
        // 边框、凹槽与阵营配色因此和主建造栏完全一致
        Renderer.Fill(panelLeft, panelTop, panelWidth, panelHeight, 0.02f, 0.02f, 0.03f, 0.9f);

        var rows = (products.Length + columns - 1) / columns;
        for (var row = 0; row < rows; row++)
        {
            var rowTop = panelTop + row * (ProductionPanelCellHeight + ProductionPanelInfoHeight);
            Renderer.DrawRegion(_sidebarCameo, 0f, 0f, panelWidth, ProductionPanelCellHeight,
                panelLeft, rowTop, panelWidth, ProductionPanelCellHeight);
        }

        for (var i = 0; i < products.Length; i++)
        {
            var product = products[i];
            var (bx, by) = ProductionCellOrigin(products, i, columns, panelLeft, panelTop);

            var price = _world.ProductionCostFor(PlayerOwner, product);
            var affordable = _world.Credits >= price;
            var unlocked = _world.IsProductUnlocked(PlayerOwner, product.UnitType);

            // 舰载型只由航母自己造：机场面板只显示陆基型，两边不互相代造
            var berthBlocked = ProductCatalog.NeedsBerth(product.UnitType)
                && (product.CarrierDeck
                    ? !_world.HasFreeCarrierBerth(PlayerOwner)
                    : !_world.HasFreeAirfieldBerth(PlayerOwner));
            var usable = affordable && unlocked && !berthBlocked;

            // bx / by 就是槽位里 cameo 的位置，和主建造栏的 22 / 84 对齐
            var cameoX = bx;
            var cameoY = by + ProductionCameoTop;

            // 舰载型复用基础机型的 cameo，和建造栏、选兵面板同一套图
            if (_cameos.TryGetValue(BaseAircraftArtType(product.UnitType), out var cameo))
            {
                Renderer.Draw(cameo, cameoX, cameoY, ProductionCameoWidth, ProductionCameoHeight,
                    usable ? 1f : 0.35f);
            }
            else if (ProductIcon(product.UnitType) is { } texture)
            {
                var maxWidth = ProductionCameoWidth - 8f;
                var maxHeight = ProductionCameoHeight - 8f;
                var scale = MathF.Min(maxWidth / texture.Width, maxHeight / texture.Height);
                var width = texture.Width * scale;
                var height = texture.Height * scale;

                Renderer.Draw(texture,
                    cameoX + (ProductionCameoWidth - width) / 2f,
                    cameoY + (ProductionCameoHeight - height) / 2f,
                    width, height, usable ? 1f : 0.35f);
            }

            // 状态靠图标明暗表达，和主建造栏一致：不可用时压暗，不再额外描边框

            // 进度读条贴图标底边：电力不足时转琥珀色，和侧栏建造栏一致
            var progress = structure is not null
                ? _world.ProductionProgress(structure, product.UnitType)
                : _world.ProductionProgress(carrier!, product.UnitType);
            if (progress >= 0f)
            {
                var (pr, pg, pb) = _world.HasPower(PlayerOwner)
                    ? (0.36f, 0.82f, 0.40f)
                    : (0.95f, 0.72f, 0.24f);
                Renderer.Fill(cameoX + 2f, cameoY + ProductionCameoHeight - 5f,
                    (ProductionCameoWidth - 4f) * Math.Clamp(progress, 0f, 1f), 3f, pr, pg, pb, 1f);
            }

            // 队列角标在左上角，造价在右上角，与建造栏的摆法一致
            var queued = structure is not null
                ? _world.ProductionQueueCount(structure, product.UnitType)
                : _world.ProductionQueueCount(carrier!, product.UnitType);
            if (queued > 0)
            {
                var badgeWidth = NumberWidth(queued, 1f);
                Renderer.Fill(cameoX + 2f, cameoY + 2f, badgeWidth + 4f, 7f, 0.05f, 0.07f, 0.05f, 0.85f);
                DrawNumber(queued, cameoX + 4f, cameoY + 3f, 1f, 0.96f, 0.88f, 0.52f);
            }

            var costWidth = NumberWidth(price, 1f);
            var costX = cameoX + ProductionCameoWidth - costWidth - 3f;
            var costY = cameoY + 3f;
            DrawNumber(price, costX + 1f, costY + 1f, 1f, 0.05f, 0.05f, 0.05f);
            DrawNumber(price, costX, costY, 1f);

            // 舰载型角标；未解锁时锁标优先盖住它
            if (product.CarrierDeck)
                DrawCarrierBadge(cameoX + 2f, cameoY + 9f);
            if (!unlocked)
                DrawLockMark(cameoX + 2f, cameoY + 9f);

            // 信息行：总建造秒数 + 生产中的剩余秒数
            var infoTop = by + ProductionPanelCellHeight + 2f;
            DrawClockGlyph(bx, infoTop, 0.62f, 0.82f, 1f);
            DrawNumber((int)MathF.Ceiling(product.Time), bx + 6f, infoTop - 0.5f, 1f,
                0.72f, 0.84f, 0.96f);

            if (progress >= 0f)
            {
                var remaining = (int)MathF.Ceiling(MathF.Max(0f, 1f - progress) * product.Time);
                var remainX = cameoX + ProductionCameoWidth - NumberWidth(remaining, 1f) - 6f;
                DrawClockGlyph(remainX, infoTop, 0.98f, 0.78f, 0.24f);
                DrawNumber(remaining, remainX + 6f, infoTop - 0.5f, 1f, 0.98f, 0.78f, 0.24f);
            }
        }
    }

    /// <summary>右下角建造面板对应的生产者：优先选中的生产建筑，其次是选中的航母。</summary>
    private bool TryGetProductionProducer(out Structure? structure, out Unit? carrier,
        out ProductDefinition[] products)
    {
        structure = _world.SelectedStructure;
        carrier = null;

        if (structure is not null)
        {
            if (!structure.IsDead && structure.Owner == PlayerOwner && !structure.IsUnderConstruction)
            {
                // 舰载型不摆在机场面板上：它们由航母自己的生产线负责；
                // 苏军兵营/战车工厂/船坞与盟军同类建筑共用产品表，先折算成工厂类别，
                // 再按本阵营的建造栏过滤，免得盟军工厂里也能点到犀牛、苏军工厂里也能点到灰熊
                products = Array.FindAll(
                    ProductCatalog.ForFactory(BuildingCatalog.FactoryKind(structure.Type)),
                    product => !product.CarrierDeck && IsPlayerFactionProduct(product.UnitType));
                if (products.Length > 0)
                    return true;
            }

            structure = null;
        }

        foreach (var unit in _world.SelectedUnits)
        {
            if (unit.IsDead || unit.Owner != PlayerOwner || !GameWorld.IsCarrier(unit))
                continue;

            carrier = unit;
            products = ProductCatalog.ForCarrier();
            return products.Length > 0;
        }

        products = Array.Empty<ProductDefinition>();
        return false;
    }

    /// <summary>
    /// 这个产品是不是玩家本阵营能造的：两阵营共用同一张工厂产品表，
    /// 右下角生产面板要按本阵营的建造栏再筛一道，不能把对面阵营的单位也列出来。
    /// </summary>
    private bool IsPlayerFactionProduct(string productType)
    {
#if NEX_BETA
        foreach (var item in BuildTabCatalog.Items(BuildTab.Infantry, _world.PlayerFaction))
            if (item.ProductType == productType)
                return true;

        foreach (var item in BuildTabCatalog.Items(BuildTab.Vehicles, _world.PlayerFaction))
            if (item.ProductType == productType)
                return true;

        return false;
#else
        _ = productType;
        return true;
#endif
    }

    /// <summary>建造面板与超级武器面板共用的右下角位置：右边缘贴屏幕右侧。</summary>
    private void GetSuperWeaponPanelRect(out float left, out float top, out float right, out float bottom)
    {
        const float padding = 6f;

        var width = padding * 2f + SuperWeaponPanelCellWidth;
        var height = padding * 2f + SuperWeaponPanelCellHeight + ProductionPanelInfoHeight;

        right = Width;
        bottom = Height - ProductionPanelMargin;
        left = right - width;
        top = bottom - height;
    }

    /// <summary>
    /// 超级武器的充能面板：和建造面板同一套外观，一个 60×48 的 cameo，
    /// 底部读条显示充能进度，信息行显示剩余秒数或就绪状态。点图标进入瞄准。
    /// </summary>
    private void DrawSuperWeaponPanel()
    {
        var structure = _superWeaponPanelStructure;
        if (structure is null || _superWeaponPanelSlide <= 0f)
            return;

        GetSuperWeaponPanelRect(out var left, out var top, out var right, out var bottom);

        var eased = _superWeaponPanelSlide * _superWeaponPanelSlide * (3f - 2f * _superWeaponPanelSlide);
        var slideOffset = (1f - eased) * (right - left);
        left += slideOffset;
        right += slideOffset;

        var ready = structure.IsSuperWeaponReady;
        var charge = Math.Clamp(structure.SuperWeaponCharge, 0f, 1f);
        var powered = _world.HasPower(structure.Owner);

        // 就绪用亮青、充能用暗蓝、断电用琥珀色，一眼能看出为什么停在原地不动
        var (ar, ag, ab) = ready
            ? (0.45f, 0.92f, 1f)
            : powered ? (0.34f, 0.52f, 0.70f) : (0.88f, 0.58f, 0.22f);

        Renderer.Fill(left, top, right - left, bottom - top, 0f, 0f, 0f, 0.5f);
        Renderer.Fill(left, top, right - left, 1f, ar, ag, ab, 0.8f);
        Renderer.Fill(left, bottom - 1f, right - left, 1f, ar, ag, ab, 0.8f);
        Renderer.Fill(left, top, 1f, bottom - top, ar, ag, ab, 0.6f);

        var bx = left + ProductionPanelPadding;
        var by = top + ProductionPanelPadding;

        if (_cameos.TryGetValue(structure.Type, out var cameo))
        {
            Renderer.Draw(cameo, bx, by, SuperWeaponPanelCellWidth, SuperWeaponPanelCellHeight,
                ready ? 1f : 0.85f);
        }
        else if (_buildingArt.TryGetValue(structure.Type, out var art))
        {
            var texture = art.TexturesFor(PlayerOwner, PaletteFor(PlayerOwner)).Frames[0];
            var maxWidth = SuperWeaponPanelCellWidth - 8f;
            var maxHeight = SuperWeaponPanelCellHeight - 8f;
            var scale = MathF.Min(maxWidth / art.CanvasWidth, maxHeight / art.CanvasHeight);
            Renderer.Draw(texture,
                bx + (SuperWeaponPanelCellWidth - art.CanvasWidth * scale) / 2f,
                by + (SuperWeaponPanelCellHeight - art.CanvasHeight * scale) / 2f,
                art.CanvasWidth * scale, art.CanvasHeight * scale,
                ready ? 1f : 0.85f);
        }

        Renderer.Fill(bx, by, SuperWeaponPanelCellWidth, 2f, ar, ag, ab, 1f);
        Renderer.Fill(bx, by + SuperWeaponPanelCellHeight - 2f, SuperWeaponPanelCellWidth, 2f, ar, ag, ab, 1f);
        Renderer.Fill(bx, by, 2f, SuperWeaponPanelCellHeight, ar, ag, ab, 1f);
        Renderer.Fill(bx + SuperWeaponPanelCellWidth - 2f, by, 2f, SuperWeaponPanelCellHeight, ar, ag, ab, 1f);

        // 充能读条贴在 cameo 底边，就绪后整条亮起并轻微呼吸
        var barLeft = bx + 3f;
        var barWidth = SuperWeaponPanelCellWidth - 6f;
        Renderer.Fill(barLeft, by + SuperWeaponPanelCellHeight - 5f, barWidth, 3f, 0f, 0f, 0f, 0.55f);
        if (charge > 0f)
        {
            var pulse = ready ? 0.75f + 0.25f * MathF.Sin(_elapsed * 6f) : 1f;
            var (br, bg, bb) = ready ? (0.62f, 0.96f, 1f) : (0.36f, 0.66f, 0.92f);
            Renderer.Fill(barLeft, by + SuperWeaponPanelCellHeight - 5f, barWidth * charge, 3f,
                br, bg, bb, pulse);
        }

        var infoTop = by + SuperWeaponPanelCellHeight + 2f;
        if (ready)
        {
            DrawNumber(100, bx + 2f, infoTop, 1f, 0.72f, 0.96f, 1f);
        }
        else
        {
            DrawClockGlyph(bx + 1f, infoTop + 1f, ar, ag, ab);
            var remaining = (int)MathF.Ceiling(
                (1f - charge) * GameWorld.SuperWeaponChargeSecondsFor(structure.Type));
            DrawNumber(remaining, bx + 8f, infoTop, 1f, 0.90f, 0.90f, 0.84f);
        }
    }

    /// <summary>按当前选中的生产者计算面板矩形；没有可生产目标时返回 false。</summary>
    private bool TryGetProductionPanel(out Structure? structure, out Unit? carrier,
        out ProductDefinition[] products, out float left, out float top,
        out float right, out float bottom, out int columns)
    {
        left = top = right = bottom = 0f;
        columns = 1;

        if (!TryGetProductionProducer(out structure, out carrier, out products))
            return false;

        GetProductionPanelRect(products, out left, out top, out right, out bottom, out columns);
        return true;
    }

    /// <summary>
    /// 面板右边缘贴住屏幕右边界、底边贴近屏幕底部：产品按两列竖排，
    /// 先填满左列再填右列，面板因此是一块窄高的竖条，从屏幕下方升起。
    /// </summary>
    private void GetProductionPanelRect(ProductDefinition[] products,
        out float left, out float top, out float right, out float bottom, out int columns)
    {
        columns = Math.Max(1, Math.Min(ProductionPanelColumns, products.Length));

        var rows = (products.Length + columns - 1) / columns;
        var width = columns >= 2 ? ProductionPanelDoubleColumnWidth : ProductionPanelSingleColumnWidth;
        width += ProductionPanelPadding * 2f;
        var height = ProductionPanelPadding * 2f
            + rows * (ProductionPanelCellHeight + ProductionPanelInfoHeight)
            + (rows - 1) * ProductionPanelRowGap;

        right = Width;
        bottom = Height - ProductionPanelMargin;
        left = right - width;
        top = bottom - height;
    }

    /// <summary>第 index 个产品格的 cameo 左上角：列位置与主建造栏的 22 / 84 一致，行按 50+20 排布。</summary>
    private static (float X, float Y) ProductionCellOrigin(ProductDefinition[] products, int index,
        int columns, float panelLeft, float panelTop)
    {
        var rows = (products.Length + columns - 1) / columns;
        var column = index / rows;
        var row = index % rows;

        return (panelLeft + ProductionPanelPadding
                + (column == 0 ? ProductionCameoLeft0 : ProductionCameoLeft1),
            panelTop + ProductionPanelPadding
                + row * (ProductionPanelCellHeight + ProductionPanelInfoHeight + ProductionPanelRowGap));
    }

    /// <summary>超级武器面板的左键：充能完毕时点图标进入瞄准；未就绪只吃掉点击。</summary>
    private bool TryClickSuperWeaponPanel()
    {
        if (_superWeaponPanelSlide < 0.999f)
            return false;

        var structure = _world.SelectedStructure;
        if (structure is null || structure.Owner != PlayerOwner
            || !GameWorld.IsSuperWeaponStructure(structure.Type)
            || structure.IsDead || structure.IsUnderConstruction)
            return false;

        GetSuperWeaponPanelRect(out var left, out var top, out var right, out var bottom);
        if (Input.MouseX < left || Input.MouseX > right || Input.MouseY < top || Input.MouseY > bottom)
            return false;

        if (structure.IsSuperWeaponReady)
            _superWeaponTargeting = structure;

        return true;
    }

    /// <summary>超级武器瞄准：点地图落点释放，按建筑类型走对应的释放逻辑。</summary>
    private void HandleSuperWeaponTargetLeftClick()
    {
        if (_superWeaponTargeting is null)
            return;

        // 侧边栏仍然可以正常点，避免在 UI 上误放
        if (Input.MouseX >= SidebarLeft && Input.MouseY < SidebarUiBottom)
            return;

#if NEX_BETA
        if (IsPointerOverInterface()) return;
        var tile = SurfacePointAt(Input.MouseX, Input.MouseY);
#else
        var tile = ScreenToTile(Input.MouseX, Input.MouseY);
#endif
        if (!_world.IsInside(tile.X, tile.Y))
            return;

#if NEX_BETA
        if(_world.RequiresChronoSource(_superWeaponTargeting))
        {
            if(_chronoOrigin is not {} src)
            {
                if(!_world.CanTargetChrono(_superWeaponTargeting,tile.X,tile.Y))
                { Notice("请选择要传送的地面部队");return; }
                _chronoOrigin=(tile.X,tile.Y);
                Notice("选择传送目的地，右键取消");
                return;
            }
            var preview = _world.PreviewAreaLanding(_superWeaponTargeting,src.X,src.Y,tile.X,tile.Y);
            if (!AcceptTransferRisk(tile.X,tile.Y,preview.Hazard)) return;
            if(_world.FireChronoFrom(_superWeaponTargeting,src.X,src.Y,tile.X,tile.Y))
                _superWeaponTargeting=null;
            return;
        }
        if (FlightUI && _superWeaponTargeting.Type == BuildingCatalog.Chronosphere)
        {
            _world.ChronoPreview(_superWeaponTargeting,_teleportGroup);
            if (_teleportGroup.Count == 0)
            {
                var unit=PickUnitAtScreen(Input.MouseX,Input.MouseY);
                if(unit!=null && unit.Owner==PlayerOwner && !unit.IsAircraft && EligibleForKey(unit))
                    _world.SelectMany(new[]{unit});
                else Notice("请先点选己方地面部队");
                return;
            }
            if (FilterTransferSelection()) return;
            if (!_world.LandingClear(_teleportGroup,tile.X,tile.Y))
            { _chronoConsent=null; Notice("落点受阻或处于迷雾中");return; }
            if (!AcceptTransferRisk(tile.X,tile.Y,System.Linq.Enumerable.Count(_teleportGroup,GameWorld.ChronoHazard))) return;
        }
#endif
        if (_world.FireSuperWeapon(_superWeaponTargeting, tile.X, tile.Y))
        {
#if NEX_BETA
            if(DeckOn){DeckReport("超武指令已接收",tile.X,tile.Y);Notice("指令已接收  ·  保险复位");}
#endif
            _superWeaponTargeting = null;
        }
    }

    /// <summary>右下角建造面板的左键：点产品图标下单；点面板空白只吃掉点击，不向世界透传。</summary>
    private bool TryClickProductionPanel()
    {
        // 滑入 / 缩回途中按钮位置在动，等完全展开再接受点击
        if (_productionPanelSlide < 0.999f)
            return false;

        if (!TryGetProductionPanel(out var structure, out var carrier, out var products,
                out var left, out var top, out var right, out var bottom, out var columns))
            return false;

        if (Input.MouseX < left || Input.MouseX > right || Input.MouseY < top || Input.MouseY > bottom)
            return false;

        for (var i = 0; i < products.Length; i++)
        {
            var (bx, by) = ProductionCellOrigin(products, i, columns, left, top);
            if (!IsInButton(bx, by, bx + ProductionCameoWidth, by + ProductionCameoHeight))
                continue;

            if (structure is not null)
                _world.EnqueueProduction(structure, products[i].UnitType);
            else
                _world.EnqueueProduction(carrier!, products[i].UnitType);

            return true;
        }

        return true;
    }

    /// <summary>右键点产品图标取消该产品最新一项并退款；点面板空白只挡右键，不清空选择。</summary>
    private bool TryClickProductionPanelRightClick()
    {
        // 动画途中（或已经缩回屏幕右侧外面）不响应点击
        if (_productionPanelSlide < 0.999f)
            return false;

        if (!TryGetProductionPanel(out var structure, out var carrier, out var products,
                out var left, out var top, out var right, out var bottom, out var columns))
            return false;

        if (Input.MouseX < left || Input.MouseX > right || Input.MouseY < top || Input.MouseY > bottom)
            return false;

        for (var i = 0; i < products.Length; i++)
        {
            var (bx, by) = ProductionCellOrigin(products, i, columns, left, top);
            if (!IsInButton(bx, by, bx + ProductionCameoWidth, by + ProductionCameoHeight))
                continue;

            if (structure is not null)
                _world.CancelProduction(structure, products[i].UnitType);
            else
                _world.CancelProduction(carrier!, products[i].UnitType);

            return true;
        }

        return true;
    }

    /// <summary>信息行左侧的小钟：5×5 点阵，表示后面的数字是秒数。</summary>
    private void DrawClockGlyph(float x, float y, float r, float g, float b)
    {
        Renderer.Fill(x + 1f, y, 3f, 1f, r, g, b, 1f);
        Renderer.Fill(x, y + 1f, 1f, 3f, r, g, b, 1f);
        Renderer.Fill(x + 4f, y + 1f, 1f, 3f, r, g, b, 1f);
        Renderer.Fill(x + 1f, y + 4f, 3f, 1f, r, g, b, 1f);
        Renderer.Fill(x + 2f, y + 1f, 1f, 2f, r, g, b, 1f);
        Renderer.Fill(x + 2f, y + 3f, 2f, 1f, r, g, b, 1f);
    }

    /// <summary>舰载型角标：左上角一小块蓝色甲板加一条起飞跑道，用来区分舰载与机场型。</summary>
    private void DrawCarrierBadge(float left, float top)
    {
        var unit = SidebarScale;
        Renderer.Fill(left, top, 7f * unit, 5f * unit, 0.10f, 0.22f, 0.38f, 0.95f);
        Renderer.Fill(left + 1f * unit, top + 1f * unit, 5f * unit, 1f * unit, 0.62f, 0.86f, 1f, 1f);
        Renderer.Fill(left + 3f * unit, top + 2.2f * unit, 1.5f * unit, 1f * unit, 0.62f, 0.86f, 1f, 1f);
        Renderer.Fill(left + 4.5f * unit, top + 3.4f * unit, 1f * unit, 1f * unit, 0.62f, 0.86f, 1f, 1f);
    }

    /// <summary>建造槽中第 index 个按钮的左上角：两列 60×48 的原版按钮，槽底由 side2.shp 提供。</summary>
    private (float X, float Y) BuildButtonOrigin(int index)
    {
        var (x, y, _, _) = BuildButtonRect(index);
        return (x, y);
    }

    /// <summary>第 index 个建造按钮的矩形：原版 cameo 60×48 就按这个尺寸贴在上面。</summary>
    private (float X, float Y, float Width, float Height) BuildButtonRect(int index)
    {
        var column = index % 2;
        var row = index / 2;
        return (SidebarLeft + (column == 0 ? CameoSlotLeft0 : CameoSlotLeft1) * SidebarScale,
            SidebarCameoTop + row * CameoCellHeight + CameoSlotTop * SidebarScale,
            CameoSlotWidth * SidebarScale,
            CameoSlotHeight * SidebarScale);
    }

    /// <summary>
    /// 第 index 个建造槽里原版黑框凹槽的屏幕矩形。side2.shp 是整行 168×50 的底图，
    /// 被整体拉伸到侧边栏宽度，所以凹槽位置要按它在底图里的原生坐标（而不是槽位均分）换算。
    /// </summary>
    private (float X, float Y, float Width, float Height) CameoFrameRect(int index)
    {
        var column = index % 2;
        var row = index / 2;
        var left = column == 0 ? CameoFrameLeft0 : CameoFrameLeft1;
        return (SidebarLeft + left * SidebarScale,
            SidebarCameoTop + row * CameoCellHeight + CameoFrameTop * SidebarScale,
            CameoFrameWidth * SidebarScale,
            CameoFrameHeight * SidebarScale);
    }

    /// <summary>用 3x5 点阵绘制整数（资金、造价、电力），支持负号。</summary>
    private void DrawNumber(int number, float x, float y, float pixel, float r = 0.92f, float g = 0.90f, float b = 0.72f)
    {
        var cursor = x;

        if (number < 0)
        {
            // 负号：字形中点画一横
            for (var column = 0; column < 3; column++)
                Renderer.Fill(cursor + column * pixel, y + 2f * pixel, pixel, pixel, r, g, b, 1f);

            cursor += 5f * pixel;
            number = -number;
        }

        foreach (var ch in number.ToString())
        {
            var glyph = DigitGlyphs[ch - '0'];
            for (var row = 0; row < 5; row++)
            {
                for (var column = 0; column < 3; column++)
                {
                    if (glyph[row * 3 + column] != '1')
                        continue;

                    Renderer.Fill(cursor + column * pixel, y + row * pixel, pixel, pixel, r, g, b, 1f);
                }
            }

            cursor += 3f * pixel + pixel * 2f;
        }
    }

    /// <summary>倒地序列 15 帧铺满 1.2 秒的死亡动画时长。</summary>
    private const float DeathFramesPerSecond = 12.5f;

    /// <summary>开火序列每朝向 6 帧，按这个速度播完后回到站立帧。</summary>
    private const float FireFramesPerSecond = 12.5f;

    private static int InfantryShotFrame(Unit unit)
    {
#if NEX_BETA
        float age=unit.InfantryFireTime;
        return float.IsFinite(age)?(int)(age*FireFramesPerSecond):int.MaxValue;
#else
        return (int)(unit.AttackAnimTime*FireFramesPerSecond);
#endif
    }

    /// <summary>行走序列每朝向 6 帧的播放速度。</summary>
    private const float WalkFramesPerSecond = 8f;

    /// <summary>
    /// 按状态挑选 SHP 帧。区间全部来自 art(md).ini 的动作段（[GISequence] / [ConSequence] / [EngineerSequence]），
    /// 由 InfantryArtRules 在启动时解析，本方法只管按状态取哪一条序列、播放到第几帧。
    /// </summary>
    private int SelectFrame(Unit unit, UnitArt art)
    {
#if NEX_BETA
        if (unit.WalkingDoor && !unit.IsVehicle)
        {
            var walk=InfantryArtRules.SequencesFor(InfantryVisual(unit)).Walk;
            return Math.Clamp(walk.Index(unit.InfantryWalkFacing,
                (int)(unit.DoorWalkTime*WalkFramesPerSecond)%Math.Max(1,walk.FramesPerDirection)),0,art.FrameCount-1);
        }
        if(!unit.IsVehicle && AlliedPoses.Frame(unit,InfantryVisual(unit),PoseClock,_world.WonAt,
            StableShpFacing(unit),art.FrameCount,false,out int pose))return pose;
        if (_spriteVehicles.TryGetValue(unit.Type,out var action))
        {
            var facing8=StableShpFacing(unit);
            bool firing=unit.State==UnitState.Attacking && !unit.IsChasing && action.Fire>0;
            var layout=SpriteWeaponPose(unit.Type,action.Walk,action.Fire,art.FrameCount);
            return layout.Frame(art.FrameCount,facing8,firing,unit.State==UnitState.Idle,
                firing?unit.AttackAnimTime:unit.AnimTime);
        }
#endif
        var sequences = InfantryArtRules.SequencesFor(InfantryVisual(unit));
        var deploySequences = InfantryArtRules.DeployFor(InfantryVisual(unit));
        var facing = StableShpFacing(unit);
        int index;
#if NEX_BETA
        if (unit.Owner==PlayerOwner && unit.State==UnitState.Idle && !unit.IsDeployed && _cheerAt>=0 &&
            InfantryArtRules.CheerFor(InfantryVisual(unit)) is {} cheer &&
            (int)((_elapsed-_cheerAt)*FireFramesPerSecond) is int tickCheer &&
            tickCheer>=0 && tickCheer<cheer.FramesPerDirection)
            return Math.Clamp(cheer.Index(0,tickCheer),0,art.FrameCount-1);
#endif

        switch (unit.State)
        {
            case UnitState.Deploying when deploySequences is not null:
                // Deploy 是单方向 15 帧序列（不按朝向切分），按 12.5 fps 播满 1.2 秒
                index = deploySequences.Deploy.Index(0,
                    (int)(unit.DeployAnimTime * DeathFramesPerSecond));
                break;

            case UnitState.Undeploying when deploySequences is not null:
                // Undeploy 每个朝向 2 帧，按 12.5 fps 播完回到站立
                index = deploySequences.Undeploy.Index(facing,
                    (int)(unit.DeployAnimTime * DeathFramesPerSecond));
                break;

            case UnitState.Attacking when unit.IsDeployed && deploySequences is not null:
            {
                // 沙包形态的开火序列 DeployedFire，播完停在架枪待发的 Deployed 帧
                var fireFrame = InfantryShotFrame(unit);
                index = fireFrame < deploySequences.DeployedFire.FramesPerDirection
                    ? deploySequences.DeployedFire.Index(facing, fireFrame)
                    : deploySequences.Deployed.Index(facing, 0);
                break;
            }

            case UnitState.Idle when unit.IsDeployed && deploySequences is not null:
                // 架好沙包后静止不动，固定停在 Deployed 帧
                index = deploySequences.Deployed.Index(facing, 0);
                break;

            case UnitState.Dying:
            case UnitState.Dead:
            {
                // 两种倒地动作随机选一段，播完停在最后一帧，尸体会再停留几秒
                var die = unit.DeathVariant == 0 ? sequences.Die1 : sequences.Die2;
                index = die.Index(0, (int)(unit.DyingTime * DeathFramesPerSecond));
                break;
            }

            case UnitState.Attacking when !unit.IsChasing:
            {
                // 开火序列只有 6 帧，播完就回到该朝向的站立帧，
                // 不能一直把最后一帧举枪姿势按冷却时间挂着
                var fireFrame = InfantryShotFrame(unit);
                index = fireFrame < sequences.FireUp.FramesPerDirection
                    ? sequences.FireUp.Index(facing, fireFrame)
                    : sequences.Ready.Index(facing, 0);
#if NEX_BETA
                // 部分 SHP 的开火段延伸到了全透明的影子帧。只回退缺失的帧，使用绘制缓存中的实际透明度。
                if (UnitArtRules.EmptyFireUsesReady && fireFrame < sequences.FireUp.FramesPerDirection &&
                    ((uint)index >= (uint)art.FrameCount || art.BaseInset(index) == art.CanvasHeight))
                    index = sequences.Ready.Index(facing, 0);
#endif
                break;
            }

            case UnitState.Attacking:
            case UnitState.Moving:
                index = sequences.Walk.Index(facing,
                    (int)(unit.AnimTime * WalkFramesPerSecond) % Math.Max(1, sequences.Walk.FramesPerDirection));
                break;

            case UnitState.Idle when unit.IdleVariant != 0:
            {
                // 待机小动作是单方向序列，取段内帧号，朝向由素材本身决定
                var idle = unit.IdleVariant == 1 ? sequences.Idle1 : sequences.Idle2;
                index = idle.Index(facing, (int)(unit.IdleAnimTime * Unit.IdleFramesPerSecond));
                break;
            }

            default:
                index = sequences.Ready.Index(facing, 0);
                break;
        }

        return Math.Clamp(index, 0, art.FrameCount - 1);
    }

    /// <summary>建筑面板的产品图标：载具用体素首帧，步兵回退到 SHP 的站立帧。</summary>
    private Texture? ProductIcon(string productType)
    {
        productType = BaseAircraftArtType(productType);
        if (_voxelSprites.TryGetValue(productType, out var sprites))
            return sprites[0].Texture;

#if NEX_BETA
        if (_extraInfantryArt.TryGetValue(productType, out var extraInfantry))
            return extraInfantry.GetFrame(0);
#endif

        return productType switch
        {
            "gi" => _giArt.GetFrame(0),
            "cons" => _consArt.GetFrame(0),
            "engineer" => _engineerArt.GetFrame(0),
            _ => null,
        };
    }

    /// <summary>SHP 步兵美术只有 8 个朝向，体素载具则是 32 面向。</summary>
    private const int ShpFacings = 8;

    /// <summary>
    /// 引擎朝向换算成 SHP 朝向序号。
    /// SHP 第 0 帧是背视，也就是单位朝屏幕正上方走时看到的画面，之后每帧逆时针转 45°
    /// （实测 2 帧朝左、4 帧正视、6 帧朝右）。引擎的朝向是世界方向（32 档），
    /// 而等距投影把世界方向压成屏幕方向时横纵比例 2:1、角度并不均匀，
    /// 所以这里先把世界方向投到屏幕上，再取屏幕上最接近的那个 45° 档，
    /// 否则斜着走的时候精灵会比实际行进方向偏出大半格。
    /// </summary>
    private static int ShpFacing(int facing)
    {
        var screenAngle = ScreenAngleOf(facing);

        // 屏幕方向角（数学角，y 向上），第 0 帧对应正上方 90°、每档 45°
        var index = (int)MathF.Round((screenAngle - MathF.PI / 2f) / (MathF.PI / 4f));

        return (index % ShpFacings + ShpFacings) % ShpFacings;
    }

    /// <summary>世界朝向投到屏幕上之后的角度（弧度，数学角）。</summary>
    private static float ScreenAngleOf(int facing)
    {
        var angle = MathF.PI * 2f / Unit.Facings * facing;
        var dx = MathF.Cos(angle);
        var dy = MathF.Sin(angle);

        // 等距投影：屏幕横轴正比于 dx-dy，纵轴（向下）正比于 dx+dy
        return MathF.Atan2(-(dx + dy), dx - dy);
    }

    /// <summary>每档精灵朝向覆盖的半个角宽：45° 的一半。</summary>
    private const float HalfFacingBucket = MathF.PI / 8f;

    /// <summary>
    /// 换向迟滞角：超出档位边界这么多才允许换图。
    /// 等距投影下东西南北四个正方向恰好落在两个 45° 档的交界线上，
    /// 浮点抖动会让画面在相邻两档之间逐帧来回跳，看着像原地扭身体。
    /// </summary>
    private const float FacingHysteresis = MathF.PI / 24f;

    /// <summary>
    /// 带迟滞的 SHP 朝向：已经显示的档位只有被明确甩开（越过边界再超出一个迟滞角）
    /// 才切换，卡在交界线上时会稳定停在当前这一档。
    /// </summary>
    private int StableShpFacing(Unit unit)
    {
#if NEX_BETA
        // 行进时方位已经由八向步法确定。拐弯当帧就换面，不让投影迟滞留住上一面。
        if (!unit.IsVehicle && unit.IsTrafficMoving)
            return _infantrySpriteFacing[unit.Id] = unit.InfantryWalkFacing;
#endif
        if (!_infantrySpriteFacing.TryGetValue(unit.Id, out var shown))
        {
            shown = ShpFacing(unit.Facing);
            _infantrySpriteFacing[unit.Id] = shown;
            return shown;
        }

        var centerAngle = MathF.PI / 2f + shown * (MathF.PI / 4f);
        var difference = WrapRadians(ScreenAngleOf(unit.Facing) - centerAngle);

        // 还在本档覆盖范围内（或只擦到边界），保持不换，画面就不会来回扭
        if (MathF.Abs(difference) <= HalfFacingBucket + FacingHysteresis)
            return shown;

        shown = ShpFacing(unit.Facing);
        _infantrySpriteFacing[unit.Id] = shown;
        return shown;
    }

    private static float WrapRadians(float angle)
    {
        while (angle > MathF.PI)
            angle -= MathF.PI * 2f;
        while (angle < -MathF.PI)
            angle += MathF.PI * 2f;
        return angle;
    }

    /// <summary>
    /// 步兵脚底在画布里的固定基准（画布底部到最低可见像素的留白像素数）。
    /// 同一个动作段内所有帧共用这一个基准，精灵之间在画布上的相对位置就保持美工画的原样：
    /// 抬腿的帧自己抬起来，身体不会被整体往下压或往上顶。
    /// 各类动作取各自段的第一帧作为基准——直立动作（站立/行走/开火）取该朝向的站立帧，
    /// 沙包、展开、倒地各取自己的段首帧；换动作时基准才会变，动作内部恒定。
    /// </summary>
    private int InfantryAnchorInset(Unit unit, UnitArt art)
    {
#if NEX_BETA
        if (unit.WalkingDoor && !unit.IsVehicle)
            return art.BaseInset(InfantryArtRules.SequencesFor(InfantryVisual(unit)).Walk.Index(unit.InfantryWalkFacing,0));
        if (_spriteVehicles.ContainsKey(unit.Type)) return art.CanvasHeight/2;
        if(!unit.IsVehicle && AlliedPoses.Frame(unit,InfantryVisual(unit),PoseClock,_world.WonAt,
            StableShpFacing(unit),art.FrameCount,true,out int pose))return art.BaseInset(pose);
#endif
        var sequences = InfantryArtRules.SequencesFor(InfantryVisual(unit));
        var deploySequences = InfantryArtRules.DeployFor(InfantryVisual(unit));
        var facing = StableShpFacing(unit);

        int anchorFrame;
        switch (unit.State)
        {
            case UnitState.Deploying when deploySequences is not null:
                anchorFrame = deploySequences.Deploy.Index(0, 0);
                break;

            case UnitState.Undeploying when deploySequences is not null:
                anchorFrame = deploySequences.Undeploy.Index(facing, 0);
                break;

            case UnitState.Attacking when unit.IsDeployed && deploySequences is not null:
            case UnitState.Idle when unit.IsDeployed && deploySequences is not null:
                anchorFrame = deploySequences.Deployed.Index(facing, 0);
                break;

            case UnitState.Dying:
            case UnitState.Dead:
                anchorFrame = (unit.DeathVariant == 0 ? sequences.Die1 : sequences.Die2).Index(0, 0);
                break;

            case UnitState.Idle when unit.IdleVariant != 0:
                // 待机小动作是单方向序列，段内画面朝向固定，基准也只取段首帧
                anchorFrame = (unit.IdleVariant == 1 ? sequences.Idle1 : sequences.Idle2).Index(facing, 0);
                break;

            default:
                anchorFrame = sequences.Ready.Index(facing, 0);
                break;
        }

        return art.BaseInset(Math.Clamp(anchorFrame, 0, art.FrameCount - 1));
    }

    // 镜头和声音共用同一个下限，小地图即使无法缩至 0.5 倍也能完全静音。
    private float MinimumViewZoom()
    {
        var minimum = MinZoom;
#if NEX_BETA
        if (_mapSize > 0)
            minimum = MathF.Max(minimum, MathF.Max(SidebarLeft / (_mapSize * TileWidth),
                Height / (_mapSize * TileHeight)));
        if (_volcanic is {} rock)
        {
            int span=rock.HalfSpan;
            if(Ember!=null)
            {
                float viewport=_observing?Width:SidebarLeft;
                minimum=MathF.Max(MathF.Min(viewport/(2f*span),Height/(span*1.08f)),
                    MathF.Max(Width/(4f*span-80),Height/(2f*span-140)));
            }
            else minimum=MathF.Max(minimum,MathF.Max(Width/(2f*span-80),Height/(span-140f)));
        }
        else if (_temperateView != null && _coastPreview) minimum = MathF.Max(minimum, 1.4f);
        if (_originalLunarGround != null)
            minimum = MathF.Max(minimum,MathF.Max(Width/3760f,Height/1810f));
#endif
        return minimum;
    }

    /// <summary>
    /// 鼠标滚轮缩放主视图：以光标下的世界点为锚点，缩放后该点仍停在光标下，
    /// 放大时不会把镜头甩到地图另一头。光标停在侧边栏上时不缩放。
    /// </summary>
    private void UpdateZoom()
    {
        var steps = Input.WheelDelta / 120f;
        var overSidebar = Input.MouseX >= SidebarLeft && Input.MouseY < SidebarUiBottom;
#if NEX_BETA
        if(OverSkillPanel || OverTime || _timeDragging || OverUnitDetails) return;
        if(steps!=0 && DeckOn && DeckWheel(steps))return;
        overSidebar &= !TerrainPreview;
#endif
        if (steps == 0f || overSidebar)
            return;

        var minZoom = MinimumViewZoom();
        var maxZoom = MaxZoom;
#if NEX_BETA
        if (_temperateView != null) maxZoom = MathF.Max(4f,minZoom);
        if (_originalLunarGround != null) maxZoom = MathF.Max(4f,minZoom);
#endif
        var target = Math.Clamp(_zoom * MathF.Pow(ZoomStep, steps), minZoom, maxZoom);
        if (MathF.Abs(target - _zoom) < 0.0001f)
            return;

        // 光标下的世界点（缩放前的投影坐标），缩放后要保持在同一屏幕位置
        ZoomAround(target,Input.MouseX,Input.MouseY);
    }

    private void ZoomAround(float target,float px,float py)
    {
        var anchorX = px + _cameraX;
        var anchorY = py + _cameraY;
        var ratio = target / _zoom;

        // 等距投影里两个方向都绕 (viewOriginX, viewOriginY) 成比例缩放，
        // 所以锚点也按同样的比例绕这两个点换算
        _zoom = target;
        _cameraX = _viewOriginX + (anchorX - _viewOriginX) * ratio - px;
        _cameraY = _viewOriginY + (anchorY - _viewOriginY) * ratio - py;
    }

    private (float X, float Y) TileToScreen(float tx, float ty)
    {
        var tileWidth = TileWidth * Zoom;
        var tileHeight = TileHeight * Zoom;

        var sx = _viewOriginX - tileWidth / 2f + (tx - ty) * (tileWidth / 2f);
        var sy = _viewOriginY + (tx + ty) * (tileHeight / 2f);

        return (sx - _cameraX, sy - _cameraY);
    }

    private (float X, float Y) ScreenToTile(float screenX, float screenY)
    {
        var tileWidth = TileWidth * Zoom;
        var tileHeight = TileHeight * Zoom;

        var x = screenX + _cameraX;
        var y = screenY + _cameraY;

        var a = (x - (_viewOriginX - tileWidth / 2f)) / (tileWidth / 2f);
        var b = (y - _viewOriginY) / (tileHeight / 2f);

        return ((a + b) / 2f, (b - a) / 2f);
    }
}



