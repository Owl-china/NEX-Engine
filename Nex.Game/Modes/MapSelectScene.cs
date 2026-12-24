using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

/// <summary>地图选择界面的两种用途：遭遇战大厅与战役选择。</summary>
internal enum MapSelectMode
{
    Skirmish,
    Campaign,
}

/// <summary>地图选择界面返回的动作。</summary>
internal enum MapSelectAction
{
    None,
    Start,
    Back,
}

/// <summary>
/// 参考 DTA 客户端排布的地图选择界面：左边是地图列表，右边是缩略图与地图信息，
/// 底部是阵营 / 难度选择与「开始游戏 / 返回」。遭遇战与战役共用同一个界面。
/// </summary>
#if !NEX_BETA
internal sealed class MapSelectScene
{
    private const float RowHeight = 34f;
    private const float ButtonWidth = 240f;
    private const float ButtonHeight = 46f;
    private const float PillHeight = 34f;
    private const float PillWidth = 112f;
    private const float PillGap = 10f;

    private readonly List<MapEntry> _maps;
    private readonly MapSelectMode _mode;
    private bool _upHeld;
    private bool _downHeld;
    private bool _enterHeld;
    private bool _escapeHeld;
    private int _selected;
    private int _scroll;
    private int _rowHover = -1;
    private int _factionHover = -1;
    private int _difficultyHover = -1;
    private bool _startHover;
    private bool _backHover;
    private float _time;

    public MapSelectScene(MapCatalog catalog, MapSelectMode mode,
        Faction faction, AiDifficulty difficulty)
    {
        _mode = mode;
        _maps = new List<MapEntry>(mode == MapSelectMode.Skirmish
            ? catalog.SkirmishMaps
            : catalog.CampaignMaps);
        SelectedFaction = faction;
        SelectedDifficulty = difficulty;
    }

    public Faction SelectedFaction { get; set; }

    public AiDifficulty SelectedDifficulty { get; set; }

    public MapEntry? SelectedMap => _maps.Count == 0 ? null : _maps[Math.Clamp(_selected, 0, _maps.Count - 1)];

    public int MapCount => _maps.Count;

    public MapSelectAction Update(InputState input, float delta, int width, int height)
    {
        _time += delta;

        _rowHover = HitTestRow(input.MouseX, input.MouseY, width, height);
        _factionHover = _mode == MapSelectMode.Skirmish
            ? HitTestFaction(input.MouseX, input.MouseY, width, height)
            : -1;
        _difficultyHover = _mode == MapSelectMode.Skirmish
            ? HitTestDifficulty(input.MouseX, input.MouseY, width, height)
            : -1;
        _startHover = HitTestButton(StartButtonRect(width, height), input.MouseX, input.MouseY);
        _backHover = HitTestButton(BackButtonRect(width, height), input.MouseX, input.MouseY);

        if (input.LeftPressed && _factionHover >= 0)
        {
            SelectedFaction = _factionHover == 0 ? Faction.Allied : Faction.Soviet;
            return MapSelectAction.None;
        }

        if (input.LeftPressed && _difficultyHover >= 0)
        {
            SelectedDifficulty = (AiDifficulty)_difficultyHover;
            return MapSelectAction.None;
        }

        if (input.LeftPressed && _startHover && SelectedMap is not null)
            return MapSelectAction.Start;

        if (input.LeftPressed && _backHover)
            return MapSelectAction.Back;

        if (input.WheelDelta != 0)
            ScrollBy(input.WheelDelta > 0 ? -1 : 1);

        var escape = input.IsKeyDown(Key.Escape);
        if (escape && !_escapeHeld)
        {
            _escapeHeld = true;
            return MapSelectAction.Back;
        }
        _escapeHeld = escape;

        if (_maps.Count > 0)
        {
            var up = input.IsKeyDown(Key.Up);
            if (up && !_upHeld)
                MoveSelection(-1);
            _upHeld = up;

            var down = input.IsKeyDown(Key.Down);
            if (down && !_downHeld)
                MoveSelection(1);
            _downHeld = down;
        }

        var enter = input.IsKeyDown(0x0D);
        if (enter && !_enterHeld)
        {
            _enterHeld = true;
            if (SelectedMap is not null)
                return MapSelectAction.Start;
        }
        _enterHeld = enter;

        if (input.LeftPressed && _rowHover >= 0)
        {
            _selected = _scroll + _rowHover;
            return MapSelectAction.None;
        }

        return MapSelectAction.None;
    }

    private void MoveSelection(int step)
    {
        _selected = Math.Clamp(_selected + step, 0, _maps.Count - 1);
        EnsureVisible();
    }

    private void ScrollBy(int step)
    {
        _scroll = Math.Clamp(_scroll + step, 0, Math.Max(0, _maps.Count - VisibleRows));
        _selected = Math.Clamp(_selected, _scroll, _scroll + VisibleRows - 1);
    }

    private void EnsureVisible()
    {
        if (_selected < _scroll)
            _scroll = _selected;
        else if (_selected >= _scroll + VisibleRows)
            _scroll = _selected - VisibleRows + 1;

        _scroll = Math.Clamp(_scroll, 0, Math.Max(0, _maps.Count - VisibleRows));
    }

    public void Draw(SpriteRenderer renderer, InputState input, int width, int height)
    {
        DrawBackdrop(renderer, width, height);

        var title = _mode == MapSelectMode.Skirmish ? "遭遇战" : "战役";
        const float titleSize = 44f;
        UiText.Draw(renderer, title, width * 0.035f, 26f, titleSize, (238, 226, 176));
        var titleWidth = UiText.Measure(title, titleSize).Width;
        UiText.Draw(renderer, _mode == MapSelectMode.Skirmish
                ? "选择原版遭遇战地图，再选阵营与难度开始对局"
                : "选择原版战役地图开始作战",
            width * 0.035f + titleWidth + 20f, 44f, 17f, (150, 158, 148));

        DrawMapList(renderer, width, height);
        DrawPreview(renderer, width, height);
        DrawBottomBar(renderer, width, height);

        UiText.Draw(renderer, "↑ ↓ 选择 · 滚轮翻页 · 回车开始 · Esc 返回",
            40f, height - 32f, 14f, (110, 118, 110));
    }

    private void DrawBackdrop(SpriteRenderer renderer, int width, int height)
    {
#if NEX_BETA
        // 原版遭遇战设置界面的照片底板（mpyscrnl.shp）：铺满窗口后压暗，列表与文字才读得清
        var backdrop = ShellArt.SkirmishBackdrop;
        if (backdrop is not null)
        {
            ShellArt.DrawCover(renderer, backdrop, width, height);
            renderer.Fill(0f, 0f, width, height, 0f, 0f, 0f, 0.45f);
            return;
        }
#endif

        for (var i = 0; i < 24; i++)
        {
            var t = i / 23f;
            renderer.Fill(0f, height * i / 24f, width, height / 24f + 1f,
                0.028f * (1f - t) + 0.010f * t,
                0.052f * (1f - t) + 0.015f * t,
                0.062f * (1f - t) + 0.020f * t, 1f);
        }
    }

    private void DrawMapList(SpriteRenderer renderer, int width, int height)
    {
        var (left, top, listWidth, listHeight) = ListRect(width, height);

        renderer.Fill(left, top, listWidth, listHeight, 0.03f, 0.05f, 0.04f, 0.92f);
        renderer.Fill(left, top, listWidth, 2f, 0.55f, 0.42f, 0.18f, 1f);

        if (_maps.Count == 0)
        {
            UiText.Draw(renderer, "没有找到地图包（multimd.mix / mapsmd03.mix）",
                left + 18f, top + 20f, 18f, (200, 140, 120));
            return;
        }

        var rowHeight = Math.Min(RowHeight, listHeight / VisibleRows);
        for (var i = 0; i < VisibleRows; i++)
        {
            var index = _scroll + i;
            if (index >= _maps.Count)
                break;

            var rowTop = top + i * rowHeight;
            var selected = index == _selected;
            var hovered = i == _rowHover;

            var textured = false;
#if NEX_BETA
            // 原版遭遇战设置界面那一套列表行：凹槽底 sdbtnbkgd + 选中行的 sdbtnanm 流光
            textured = ShellArt.DrawListRow(renderer, left, rowTop, listWidth, rowHeight, selected, _time);
#endif

            if (!textured)
            {
                if (selected)
                    renderer.Fill(left, rowTop, listWidth, rowHeight, 0.36f, 0.12f, 0.07f, 0.95f);
                else if (hovered)
                    renderer.Fill(left, rowTop, listWidth, rowHeight, 0.14f, 0.08f, 0.05f, 0.85f);
            }
            else if (hovered && !selected)
            {
                // 有原版底图时，悬停只叠一层淡光，不去覆盖原版凹槽的明暗
                renderer.Fill(left, rowTop, listWidth, rowHeight, 0.55f, 0.45f, 0.22f, 0.16f);
            }

            var textColor = selected ? ((byte)250, (byte)236, (byte)196)
                : hovered ? ((byte)214, (byte)208, (byte)178)
                : ((byte)176, (byte)178, (byte)160);
            UiText.Draw(renderer, _maps[index].Label, left + 14f, rowTop + (rowHeight - 20f) / 2f,
                20f, textColor);
        }

        DrawScrollBar(renderer, left + listWidth - 8f, top, listHeight);
    }

    private void DrawScrollBar(SpriteRenderer renderer, float left, float top, float height)
    {
        if (_maps.Count <= VisibleRows)
            return;

        renderer.Fill(left, top, 6f, height, 0.10f, 0.12f, 0.10f, 0.9f);
        var thumbHeight = Math.Max(24f, height * VisibleRows / _maps.Count);
        var maxScroll = Math.Max(1, _maps.Count - VisibleRows);
        var thumbTop = top + (height - thumbHeight) * (_scroll / (float)maxScroll);
        renderer.Fill(left, thumbTop, 6f, thumbHeight, 0.62f, 0.42f, 0.18f, 1f);
    }

    private void DrawPreview(SpriteRenderer renderer, int width, int height)
    {
        var (left, top, right, bottom) = PreviewRect(width, height);
        var panelWidth = right - left;
        var panelHeight = bottom - top;

        renderer.Fill(left, top, panelWidth, panelHeight, 0.025f, 0.045f, 0.035f, 0.92f);
        renderer.Fill(left, top, panelWidth, 2f, 0.55f, 0.42f, 0.18f, 1f);

        var map = SelectedMap;
        if (map is null)
            return;

        UiText.Draw(renderer, map.Label, left + 18f, top + 14f, 22f, (238, 230, 196));

        var thumbnail = _catalog?.Thumbnail(map);
        var imageTop = top + 52f;
        var imageHeight = panelHeight * 0.55f;
        var imageWidth = imageHeight * 2f;
        if (imageWidth > panelWidth - 36f)
        {
            imageWidth = panelWidth - 36f;
            imageHeight = imageWidth / 2f;
        }

        var imageLeft = left + (panelWidth - imageWidth) / 2f;
        if (thumbnail is not null)
            renderer.Draw(thumbnail, imageLeft, imageTop, imageWidth, imageHeight);
        else
        {
            renderer.Fill(imageLeft, imageTop, imageWidth, imageHeight, 0.05f, 0.07f, 0.05f, 1f);
            UiText.Draw(renderer, "缩略图不可用", imageLeft + 16f, imageTop + 16f, 18f, (150, 150, 140));
        }

        var infoTop = imageTop + imageHeight + 18f;
        var size = map.WorldSize;
        UiText.Draw(renderer, $"原版尺寸 {map.Map.Width}×{map.Map.Height}    世界格网 {size}×{size}",
            left + 18f, infoTop, 18f, (196, 196, 178));
        UiText.Draw(renderer, $"剧场 {map.Map.Theater}    瓦片 {map.Map.Tiles.Count}",
            left + 18f, infoTop + 26f, 18f, (196, 196, 178));

        var waypoints = map.Map.Waypoints.Count;
        UiText.Draw(renderer, waypoints > 0
                ? $"出生点 {waypoints} 个"
                : "地图没有出生点，开局会在地图中心附近寻找空地",
            left + 18f, infoTop + 52f, 18f, (196, 196, 178));

        UiText.Draw(renderer, $"来源 {map.Source}    序号 {map.Ordinal:D3}",
            left + 18f, infoTop + 78f, 16f, (140, 148, 136));
    }

    private void DrawBottomBar(SpriteRenderer renderer, int width, int height)
    {
        var y = BottomBarTop(height);

        if (_mode == MapSelectMode.Skirmish)
        {
            var factionLeft = width * 0.035f;
            UiText.Draw(renderer, "阵营", factionLeft, y + 8f, 18f, (190, 190, 168));
            ClientUi.DrawPill(renderer, factionLeft + 46f, y, PillWidth, PillHeight, "盟军",
                SelectedFaction == Faction.Allied, _factionHover == 0, (140, 200, 235));
            ClientUi.DrawPill(renderer, factionLeft + 46f + PillWidth + PillGap, y, PillWidth, PillHeight,
                "苏军", SelectedFaction == Faction.Soviet, _factionHover == 1, (232, 160, 130));

            var difficultyLeft = factionLeft + 46f + (PillWidth + PillGap) * 2 + 28f;
            UiText.Draw(renderer, "难度", difficultyLeft, y + 8f, 18f, (190, 190, 168));
            DifficultyLabel(out var easy, out var normal, out var hard);
            ClientUi.DrawPill(renderer, difficultyLeft + 46f, y, PillWidth, PillHeight, easy,
                SelectedDifficulty == AiDifficulty.Easy, _difficultyHover == 0, (128, 202, 146));
            ClientUi.DrawPill(renderer, difficultyLeft + 46f + PillWidth + PillGap, y, PillWidth, PillHeight,
                normal, SelectedDifficulty == AiDifficulty.Normal, _difficultyHover == 1, (222, 202, 140));
            ClientUi.DrawPill(renderer, difficultyLeft + 46f + (PillWidth + PillGap) * 2, y, PillWidth,
                PillHeight, hard, SelectedDifficulty == AiDifficulty.Hard, _difficultyHover == 2,
                (232, 150, 120));
        }

        var start = StartButtonRect(width, height);
        var back = BackButtonRect(width, height);
        ClientUi.DrawButton(renderer, start.X, start.Y, start.Width, start.Height, "开始游戏",
            _startHover, SelectedMap is not null, 22f);
        ClientUi.DrawButton(renderer, back.X, back.Y, back.Width, back.Height, "返回",
            _backHover, true, 22f);
    }

    private static void DifficultyLabel(out string easy, out string normal, out string hard)
    {
        easy = "简单";
        normal = "普通";
        hard = "困难";
    }

    private int HitTestRow(float mouseX, float mouseY, int width, int height)
    {
        var (left, top, listWidth, listHeight) = ListRect(width, height);
        if (mouseX < left || mouseX > left + listWidth || mouseY < top || mouseY > top + listHeight)
            return -1;

        var rowHeight = Math.Min(RowHeight, listHeight / VisibleRows);
        var row = (int)((mouseY - top) / rowHeight);
        if (row < 0 || row >= VisibleRows)
            return -1;

        return _scroll + row < _maps.Count ? row : -1;
    }

    private int HitTestFaction(float mouseX, float mouseY, int width, int height)
    {
        var left = width * 0.035f + 46f;
        var top = BottomBarTop(height);
        if (mouseY < top || mouseY > top + PillHeight)
            return -1;

        for (var i = 0; i < 2; i++)
        {
            var pillLeft = left + i * (PillWidth + PillGap);
            if (mouseX >= pillLeft && mouseX <= pillLeft + PillWidth)
                return i;
        }

        return -1;
    }

    private int HitTestDifficulty(float mouseX, float mouseY, int width, int height)
    {
        var left = width * 0.035f + 46f + (PillWidth + PillGap) * 2 + 28f + 46f;
        var top = BottomBarTop(height);
        if (mouseY < top || mouseY > top + PillHeight)
            return -1;

        for (var i = 0; i < 3; i++)
        {
            var pillLeft = left + i * (PillWidth + PillGap);
            if (mouseX >= pillLeft && mouseX <= pillLeft + PillWidth)
                return i;
        }

        return -1;
    }

    private static bool HitTestButton((float X, float Y, float Width, float Height) rect,
        float mouseX, float mouseY)
        => mouseX >= rect.X && mouseX <= rect.X + rect.Width
           && mouseY >= rect.Y && mouseY <= rect.Y + rect.Height;

    private static (float X, float Y, float Width, float Height) StartButtonRect(int width, int height)
        => (width - 40f - ButtonWidth * 2f - 18f, BottomBarTop(height) - 2f, ButtonWidth, ButtonHeight);

    private static (float X, float Y, float Width, float Height) BackButtonRect(int width, int height)
        => (width - 40f - ButtonWidth, BottomBarTop(height) - 2f, ButtonWidth, ButtonHeight);

    private static int VisibleRows => 11;

    private static (float Left, float Top, float Width, float Height) ListRect(int width, int height)
    {
        var margin = width * 0.035f;
        var top = 100f;
        var listWidth = width * 0.36f;
        var listHeight = Math.Min(height * 0.62f, RowHeight * VisibleRows);
        return (margin, top, listWidth, listHeight);
    }

    private static (float Left, float Top, float Right, float Bottom) PreviewRect(int width, int height)
    {
        var margin = width * 0.035f;
        var (_, top, listWidth, listHeight) = ListRect(width, height);
        return (margin + listWidth + 22f, top, width - margin, top + listHeight);
    }

    private static float BottomBarTop(int height) => 100f + RowHeight * VisibleRows + 26f;

    /// <summary>地图目录由外部注入，用于取缩略图；界面本身不负责打开素材包。</summary>
    public MapCatalog? Catalog
    {
        get => _catalog;
        set => _catalog = value;
    }

    private MapCatalog? _catalog;
}

/// <summary>客户端界面共用的小部件：原版按钮底图 + 文字，以及阵营/难度小按钮。</summary>
#endif
internal static class ClientUi
{
    /// <summary>画一枚按钮：有原版素材就铺素材，否则退回矢量底与描边。</summary>
    public static void DrawButton(SpriteRenderer renderer, float left, float top, float width, float height,
        string label, bool hovered, bool enabled, float textSize)
    {
        var state = enabled && hovered ? 1 : 0;
        var textured = false;
        float artX = left, artY = top, artWidth = 0f, artHeight = 0f;

#if NEX_BETA
        // 优先用原版 mnbttn.shp（126×25 三帧），它就在 ra2.mix 的 local.mix 里
        textured = ShellArt.DrawMenuButton(renderer, left, top, width, height, state,
            out artX, out artY, out artWidth, out artHeight);
#endif

        if (!textured)
            textured = ClientArt.DrawButton(renderer, left, top, width, height, state);

        if (textured)
        {
            // 原版按钮自带常态与高亮两帧，悬停直接换帧；只有不可用时才压暗
            if (!enabled && artWidth > 0f)
                renderer.Fill(artX, artY, artWidth, artHeight, 0f, 0f, 0f, 0.5f);
        }
        else
        {
            renderer.Fill(left, top, width, height,
                hovered ? 0.16f : 0.07f, hovered ? 0.09f : 0.09f, hovered ? 0.06f : 0.08f, 0.96f);
            renderer.Fill(left, top, width, 1.5f, 0.72f, 0.28f, 0.18f, hovered ? 1f : 0.62f);
            renderer.Fill(left, top + height - 1.5f, width, 1.5f, 0.72f, 0.28f, 0.18f, hovered ? 1f : 0.62f);
        }

        var color = enabled
            ? hovered ? ((byte)252, (byte)240, (byte)198) : ((byte)226, (byte)218, (byte)184)
            : ((byte)120, (byte)122, (byte)116);
        var labelWidth = UiText.Measure(label, textSize).Width;
        var textX = left + (width - labelWidth) / 2f;
        var textY = top + (height - textSize) / 2f - 2f;
        UiText.Draw(renderer, label, textX + 1.5f, textY + 1.5f, textSize, (0, 0, 0));
        UiText.Draw(renderer, label, textX, textY, textSize, color);
    }

    /// <summary>阵营 / 难度那种小按钮：选中时高亮，未选中压暗。</summary>
    public static void DrawPill(SpriteRenderer renderer, float left, float top, float width, float height,
        string label, bool selected, bool hovered, (int R, int G, int B) accent)
    {
        var r = accent.R / 255f;
        var g = accent.G / 255f;
        var b = accent.B / 255f;

        renderer.Fill(left, top, width, height,
            selected ? 0.12f : 0.06f, selected ? 0.16f : 0.09f, selected ? 0.15f : 0.08f, 0.97f);

        var alpha = selected ? 1f : hovered ? 0.8f : 0.4f;
        renderer.Fill(left, top, width, 1.5f, r, g, b, alpha);
        renderer.Fill(left, top + height - 1.5f, width, 1.5f, r, g, b, alpha);
        renderer.Fill(left, top, 1.5f, height, r, g, b, alpha);
        renderer.Fill(left + width - 1.5f, top, 1.5f, height, r, g, b, alpha);

        const float size = 18f;
        var labelWidth = UiText.Measure(label, size).Width;
        UiText.Draw(renderer, label, left + (width - labelWidth) / 2f, top + (height - size) / 2f - 1f,
            size, selected ? ((byte)245, (byte)243, (byte)232) : ((byte)170, (byte)176, (byte)170));
    }
}
