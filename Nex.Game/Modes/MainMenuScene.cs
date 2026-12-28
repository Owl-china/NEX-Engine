using System;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

/// <summary>外壳当前所在的场景。</summary>
internal enum GameMode
{
    MainMenu,
    SkirmishLobby,
    CampaignSelect,
    Test,
    Conquest,
}

/// <summary>主菜单返回的动作。</summary>
internal enum MenuAction
{
    None,
    OpenSkirmish,
    OpenCampaign,
#if NEX_BETA
    /// <summary>进纯平地的性能测试场，双方各 2000 辆坦克对冲。</summary>
    OpenPerfTest,

    /// <summary>进入综合试验场，测试地形、海洋、天气、单位和性能。</summary>
    OpenProvingGround,
    OpenFrontier,
    OpenFrontierVolcano,
    OpenConquest,
    OpenSuperPowers,
#endif
    Quit,
}

/// <summary>
/// 启动后的主界面，按原版红色警戒 2 的样子排布：
/// 左侧竖排「遭遇战 / 战役 / 局域网 / 选项 / 退出游戏」，右侧是原版 mnscrns.shp 雷达墙画面。
/// 只负责画菜单和收点击，真正进入哪个场景由 Ra2Game 决定。
/// </summary>
#if !NEX_BETA
internal sealed class MainMenuScene
{
    /// <summary>原版主界面一级菜单：单人游戏 / 多人游戏 / 选项 / 退出游戏。</summary>
#if NEX_BETA
    private static readonly string[] MainItems =
    {
        "单人游戏",
        "性能测试",
        WeatherLabMap.DisplayName,
        "多人游戏",
        "选项",
        "退出游戏",
    };
#else
    private static readonly string[] MainItems =
    {
        "单人游戏",
        "多人游戏",
        "选项",
        "退出游戏",
    };
#endif

#if NEX_BETA
    private const int IndexSolo = 0;
    private const int IndexPerf = 1;
    private const int IndexWeather = 2;
    private const int IndexQuit = 5;
#else
    private const int IndexSolo = 0;
    private const int IndexQuit = 3;
#endif

    /// <summary>原版「单人游戏」子菜单：新战役 / 遭遇战 / 读取存档 / 返回。</summary>
    private static readonly string[] SoloItems =
    {
        "新战役",
        "遭遇战",
        "读取存档",
        "返回",
    };

    private const float ItemWidth = 300f;
    private float ItemStep(int height) => CurrentItems.Length==7 && height<790 ? 58f : 68f;
    private const float ItemHeight = 56f;

    // 阵营 / 难度选择条：遭遇战页面底部两组小按钮
    private const float PillHeight = 38f;
    private const float FactionPillWidth = 130f;
    private const float FactionPillGap = 14f;
    private const float DifficultyPillWidth = 104f;
    private const float DifficultyPillGap = 12f;
    private const float GroupGap = 44f;
    private const float GroupLabelWidth = 46f;
    private const float GroupLabelGap = 12f;

    private float _time;
    private int _page;
    private int _selected;
    private int _hover = -1;
    private int _factionHover = -1;
    private int _difficultyHover = -1;
    private bool _escapeHeld;
    private bool _upHeld;
    private bool _downHeld;
    private bool _enterHeld;
    private bool _digit1Held;
    private bool _digit2Held;
#if NEX_BETA
    private bool _digit4Held;
#endif

    /// <summary>测试模式使用的阵营：在主菜单里选择，进入对局后决定建造栏内容、科技树与开局阵容。</summary>
    public Faction SelectedFaction { get; set; } = Faction.Allied;

    /// <summary>电脑对手的难度：影响它的节奏、规模与采矿收益，返回主菜单时同样会写回。</summary>
    public AiDifficulty SelectedDifficulty { get; set; } = AiDifficulty.Normal;

    /// <summary>加载失败等提示，显示在菜单底部。</summary>
    public string? Status { get; set; }

    /// <summary>从游戏内按 Esc 返回时，Esc 仍是按下状态，先吃掉这一帧避免立刻退出。</summary>
    public void SuppressEscape() => _escapeHeld = true;

    public MenuAction Update(InputState input, float delta, int width, int height)
    {
        _time += delta;
        _hover = HitTestItem(input.MouseX, input.MouseY, width, height);
        _factionHover = HitTestFaction(input.MouseX, input.MouseY, width, height);
        _difficultyHover = HitTestDifficulty(input.MouseX, input.MouseY, width, height);

        if (_hover >= 0)
            _selected = _hover;

        // 阵营按钮只改选择，不直接开局
        if (input.LeftPressed && _factionHover >= 0)
        {
            SelectedFaction = _factionHover == 0 ? Faction.Allied : Faction.Soviet;
            return MenuAction.None;
        }

        // 难度按钮同样只改选择
        if (input.LeftPressed && _difficultyHover >= 0)
        {
            SelectedDifficulty = (AiDifficulty)_difficultyHover;
            return MenuAction.None;
        }

        var escape = input.IsKeyDown(Key.Escape);
        if (escape && !_escapeHeld)
        {
            _escapeHeld = true;
            // 子菜单里按 Esc 退回一级菜单，一级菜单里按 Esc 才退出游戏
            if (_page > 0)
            {
                _page = 0;
                _selected = 0;
                return MenuAction.None;
            }

            return MenuAction.Quit;
        }
        _escapeHeld = escape;

        // 上下键移动高亮，回车确认
        var up = input.IsKeyDown(Key.Up);
        if (up && !_upHeld)
        {
            _upHeld = true;
            _selected = (_selected + CurrentItems.Length - 1) % CurrentItems.Length;
        }
        _upHeld = up;

        var down = input.IsKeyDown(Key.Down);
        if (down && !_downHeld)
        {
            _downHeld = true;
            _selected = (_selected + 1) % CurrentItems.Length;
        }
        _downHeld = down;

        var enter = input.IsKeyDown(0x0D);
        if (enter && !_enterHeld)
        {
            _enterHeld = true;
            return Activate(_selected);
        }
        _enterHeld = enter;

        var digit1 = input.IsKeyDown(Key.Digit1);
        if (digit1 && !_digit1Held)
        {
            _digit1Held = true;
            return MenuAction.OpenSkirmish;
        }
        _digit1Held = digit1;

        var digit2 = input.IsKeyDown(0x32); // 数字键 2
        if (digit2 && !_digit2Held)
        {
            _digit2Held = true;
            return MenuAction.OpenCampaign;
        }
        _digit2Held = digit2;

#if NEX_BETA
        var digit4 = input.IsKeyDown(0x34); // 数字键 4：综合试验场
        if (digit4 && !_digit4Held)
        {
            _digit4Held = true;
            return MenuAction.OpenProvingGround;
        }
        _digit4Held = digit4;

#endif

        if (input.LeftPressed && _hover >= 0)
            return Activate(_hover);

        return MenuAction.None;
    }

    /// <summary>执行当前页的某个菜单项。</summary>
    private MenuAction Activate(int index)
    {
        if (_page == 0)
        {
            // 一级菜单：单人游戏展开子菜单，
            // 多人游戏与选项暂未开放，最后一项退出
            if (index == IndexSolo)
            {
                _page = 1;
                _selected = 0;
                Status = null;
                return MenuAction.None;
            }

#if NEX_BETA
            if (index == IndexPerf)
                return MenuAction.OpenPerfTest;

            if (index == IndexWeather)
                return MenuAction.OpenProvingGround;
#endif

            return index == IndexQuit ? MenuAction.Quit : NotAvailable(index);
        }

        // 单人游戏子菜单：新战役进战役选择，遭遇战进地图大厅
        return index switch
        {
            0 => MenuAction.OpenCampaign,
            1 => MenuAction.OpenSkirmish,
            2 => NotAvailable(index),
            _ => BackToMainPage(),
        };
    }

    private MenuAction BackToMainPage()
    {
        _page = 0;
        _selected = 0;
        return MenuAction.None;
    }

    private MenuAction NotAvailable(int index)
    {
        Status = $"「{CurrentItems[index]}」尚未开放";
        return MenuAction.None;
    }

    /// <summary>当前页的菜单项列表。</summary>
    private string[] CurrentItems => _page == 0 ? MainItems : SoloItems;

    public void Draw(SpriteRenderer renderer, InputState input, int width, int height)
    {
        DrawBackdrop(renderer, width, height);

        var titleSize = Math.Clamp(width * 0.042f, 40f, 68f);
        UiText.Draw(renderer, "NEX ENGINE", width * 0.09f, height * 0.16f, titleSize, (235, 224, 172));

        const string subtitle = "红色警戒 2 风格 · 纯 C# 自研引擎";
        var subtitleSize = Math.Clamp(width * 0.011f, 14f, 20f);
        UiText.Draw(renderer, subtitle, width * 0.09f, height * 0.16f + titleSize + 8f, subtitleSize,
            (150, 160, 150));

        // 子菜单页在标题下方标一行面包屑，避免看不出自己在哪一层
        if (_page > 0)
            UiText.Draw(renderer, "单人游戏", width * 0.09f, height * 0.16f + titleSize + 34f, subtitleSize,
                (222, 176, 120));

        for (var i = 0; i < CurrentItems.Length; i++)
            DrawItem(renderer, i, width, height);

        DrawPanel(renderer, width, height);

#if NEX_BETA
        var hint = "↑ ↓ 选择 · 回车确认 · 1 遭遇战 / 2 战役 / 4 综合试验场 · Esc 返回或退出";
#else
        var hint = "↑ ↓ 选择 · 回车确认 · 1 遭遇战 / 2 战役 · Esc 返回或退出";
#endif
        var hintSize = Math.Clamp(width * 0.010f, 13f, 18f);
        UiText.Draw(renderer, hint, width * 0.09f, height - 62f, hintSize, (140, 145, 140));

        var footer = $"{BuildChannel.DisplayName}  v{BuildChannel.Version}";
        UiText.Draw(renderer, footer, 28f, height - 34f, 14f, (105, 112, 105));

        if (!string.IsNullOrEmpty(Status))
        {
            var statusSize = Math.Clamp(width * 0.010f, 13f, 18f);
            var statusWidth = UiText.Measure(Status, statusSize).Width;
            UiText.Draw(renderer, Status, (width - statusWidth) / 2f, height - 92f, statusSize,
                (235, 110, 100));
        }
    }

    /// <summary>一行菜单项：优先用原版 mnbttn.shp 按钮底图，素材缺失时退回矢量底条。</summary>
    private void DrawItem(SpriteRenderer renderer, int index, int width, int height)
    {
        var left = ListLeft(width);
        var top = ListTop(height) + index * ItemStep(height);
        var selected = index == _selected;
        var hovered = index == _hover;
        var available = IsAvailable(index);

        // 按钮实际绘制区域：未开放标记要贴着按钮右沿，不能按整行宽度算
        var artRight = left + ItemWidth;
#if NEX_BETA
        // 原版 mnbttn.shp 按钮：常态 / 高亮两帧
        var textured = ShellArt.DrawMenuButton(renderer, left, top, ItemWidth, ItemHeight,
            selected || hovered ? 1 : 0, out var artLeft, out _, out var artWidth, out _);
        if (textured && artWidth > 0f)
            artRight = artLeft + artWidth;
#else
        var textured = ClientArt.DrawButton(renderer, left, top, ItemWidth, ItemHeight,
            selected || hovered ? 1 : 0);
#endif

        if (!textured)
        {
            if (selected)
            {
                renderer.Fill(left, top, ItemWidth, ItemHeight, 0.16f, 0.04f, 0.035f, 0.85f);
                renderer.Fill(left, top, 4f, ItemHeight, 0.78f, 0.20f, 0.14f, 1f);
                renderer.Fill(left, top + ItemHeight - 1f, ItemWidth, 1f, 0.78f, 0.20f, 0.14f, 0.7f);
                renderer.FillTriangle(left - 22f, top + ItemHeight / 2f - 9f, left - 22f,
                    top + ItemHeight / 2f + 9f, left - 8f, top + ItemHeight / 2f,
                    0.86f, 0.26f, 0.18f, 1f);
            }
            else if (hovered)
            {
                renderer.Fill(left, top, ItemWidth, ItemHeight, 0.09f, 0.035f, 0.03f, 0.55f);
            }
        }
        else
        {
            // 原版按钮自带常态与高亮两帧，选中/悬停直接换帧，不再叠红色；
            // 只有不可用的项才压暗
            if (!available)
                renderer.Fill(left, top, ItemWidth, ItemHeight, 0f, 0f, 0f, 0.45f);
        }

        const float size = 30f;
        var color = selected
            ? ((byte)250, (byte)240, (byte)200)
            : available ? ((byte)225, (byte)218, (byte)188) : ((byte)130, (byte)132, (byte)126);

        if (textured)
        {
            var textWidth = UiText.Measure(CurrentItems[index], size).Width;
            var textX = left + (ItemWidth - textWidth) / 2f;
            var textY = top + (ItemHeight - size) / 2f - 2f;
            // 底图有噪点，文字加一层黑描边，避免和金属纹路糊在一起
            UiText.Draw(renderer, CurrentItems[index], textX + 1.5f, textY + 1.5f, size, (0, 0, 0));
            UiText.Draw(renderer, CurrentItems[index], textX, textY, size, color);
        }
        else
        {
            UiText.Draw(renderer, CurrentItems[index], left + 22f, top + 9f, size, color);
        }

        if (!available)
        {
            var tagSize = 15f;
            var tagWidth = UiText.Measure("未开放", tagSize).Width;
            UiText.Draw(renderer, "未开放", artRight - tagWidth - 10f, top + 18f, tagSize,
                (150, 96, 88));
        }
    }

    /// <summary>右侧信息栏：遭遇战显示阵营与难度，其余菜单项显示说明。</summary>
    private void DrawPanel(SpriteRenderer renderer, int width, int height)
    {
        var left = width * 0.46f;
        var top = height * 0.895f;
        var textSize = Math.Clamp(width * 0.011f, 14f, 20f);

        // 只有「遭遇战」这一项需要选阵营与难度，其余项显示一行说明
        if (_page == 1 && _selected == 1)
        {
#if NEX_BETA
            DrawFactionPicker(renderer, width, height);
            DrawDifficultyPicker(renderer, width, height);
#else
            var factionName = SelectedFaction == Faction.Soviet ? "苏军" : "盟军";
            UiText.Draw(renderer, $"阵营：{factionName}", left, top, textSize, (200, 198, 172));
#endif
            return;
        }

        var line = _page == 0
            ? CurrentItems[_selected] switch
            {
                "单人游戏" => "单人游戏：新战役与遭遇战都在这一层下面。",
#if NEX_BETA
                "性能测试" => "性能测试：纯平地，双方各 2000 辆坦克对冲，专门用来看大规模单位下的帧率。",
                WeatherLabMap.DisplayName => "500×500  ·  地形、海洋、天气与单位测试，F9 查看性能。",
#endif
                "多人游戏" => "多人游戏：联机对战，尚未开放。",
                "选项" => "选项：画面、音频与操作设置，尚未开放。",
                _ => "退出游戏：关闭 NEX ENGINE。",
            }
            : _selected switch
            {
                0 => "新战役：六边形战棋式的回合制征服，抢城市、招部队。",
                1 => "遭遇战：与电脑对手单挑，可选阵营与难度。",
                2 => "读取存档：存档系统尚未实现。",
                _ => "返回：回到主菜单。",
            };
        UiText.Draw(renderer, line, left, top, textSize, (200, 198, 172));
    }

    /// <summary>某项是否真正可用：未实现的功能仍然列出来，但灰显并标「未开放」。</summary>
    private bool IsAvailable(int index)
    {
        if (_page != 0)
            return index != 2;

#if NEX_BETA
        return index == IndexSolo || index == IndexPerf
            || index == IndexWeather || index == IndexQuit;
#else
        return index == IndexSolo || index == IndexQuit;
#endif
    }

#if NEX_BETA
    /// <summary>阵营选择条：两枚小按钮，选中的一枚高亮。</summary>
    private void DrawFactionPicker(SpriteRenderer renderer, int width, int height)
    {
        var left = FactionLeft(width);
        var top = FactionTop(height);

        const string label = "阵营";
        const float labelSize = 18f;
        var labelWidth = UiText.Measure(label, labelSize).Width;
        UiText.Draw(renderer, label, left - labelWidth - GroupLabelGap, top + 9f, labelSize, (200, 198, 172));

        DrawPill(renderer, left, top, FactionPillWidth, "盟军",
            SelectedFaction == Faction.Allied, _factionHover == 0, (140, 200, 235));
        DrawPill(renderer, left + FactionPillWidth + FactionPillGap, top, FactionPillWidth, "苏军",
            SelectedFaction == Faction.Soviet, _factionHover == 1, (232, 160, 130));
    }

    /// <summary>难度选择条：简单 / 普通 / 困难，影响电脑对手的节奏、规模与采矿收益。</summary>
    private void DrawDifficultyPicker(SpriteRenderer renderer, int width, int height)
    {
        var left = DifficultyLeft(width);
        var top = FactionTop(height);

        const string label = "难度";
        const float labelSize = 18f;
        var labelWidth = UiText.Measure(label, labelSize).Width;
        UiText.Draw(renderer, label, left - labelWidth - GroupLabelGap, top + 9f, labelSize, (200, 198, 172));

        DrawPill(renderer, left, top, DifficultyPillWidth, "简单",
            SelectedDifficulty == AiDifficulty.Easy, _difficultyHover == 0, (128, 202, 146));
        DrawPill(renderer, left + DifficultyPillWidth + DifficultyPillGap, top, DifficultyPillWidth, "普通",
            SelectedDifficulty == AiDifficulty.Normal, _difficultyHover == 1, (222, 202, 140));
        DrawPill(renderer, left + (DifficultyPillWidth + DifficultyPillGap) * 2, top, DifficultyPillWidth, "困难",
            SelectedDifficulty == AiDifficulty.Hard, _difficultyHover == 2, (232, 150, 120));
    }

    /// <summary>一块选择按钮：选中时底色更亮、边框全不透明，未选中时压暗。</summary>
    private void DrawPill(SpriteRenderer renderer, float left, float top, float width,
        string label, bool selected, bool hovered, (int R, int G, int B) accent)
    {
        var r = accent.R / 255f;
        var g = accent.G / 255f;
        var b = accent.B / 255f;

        renderer.Fill(left, top, width, PillHeight,
            selected ? 0.12f : 0.06f, selected ? 0.16f : 0.09f, selected ? 0.15f : 0.08f, 0.97f);

        var borderAlpha = selected ? 1f : hovered ? 0.8f : 0.4f;
        renderer.Fill(left, top, width, 1.5f, r, g, b, borderAlpha);
        renderer.Fill(left, top + PillHeight - 1.5f, width, 1.5f, r, g, b, borderAlpha);
        renderer.Fill(left, top, 1.5f, PillHeight, r, g, b, borderAlpha);
        renderer.Fill(left + width - 1.5f, top, 1.5f, PillHeight, r, g, b, borderAlpha);

        const float size = 20f;
        var labelWidth = UiText.Measure(label, size).Width;
        var labelLeft = left + (width - labelWidth) / 2f;
        UiText.Draw(renderer, label, labelLeft, top + 9f, size,
            selected ? ((byte)245, (byte)243, (byte)232) : ((byte)170, (byte)176, (byte)170));
    }

    /// <summary>一行两组按钮的总宽度：阵营组 + 难度组，两组中间留一段间距。</summary>
    private static float PickerRowWidth()
        => GroupLabelWidth * 2 + GroupLabelGap * 2
           + FactionPillWidth * 2 + FactionPillGap
           + GroupGap
           + DifficultyPillWidth * 3 + DifficultyPillGap * 2;

    private static float FactionLeft(int width) => (width - PickerRowWidth()) / 2f;

    private static float DifficultyLeft(int width)
        => FactionLeft(width) + GroupLabelWidth + GroupLabelGap
           + FactionPillWidth * 2 + FactionPillGap + GroupGap;

    private static float FactionTop(int height) => height * 0.885f;

    /// <summary>阵营按钮命中：0 盟军、1 苏军，未命中返回 -1；α 版不显示阵营条。</summary>
    private static int HitTestFaction(float mouseX, float mouseY, int width, int height)
    {
        var top = FactionTop(height);
        if (mouseY < top || mouseY > top + PillHeight)
            return -1;

        var left = FactionLeft(width);
        if (mouseX >= left && mouseX <= left + FactionPillWidth)
            return 0;

        var secondLeft = left + FactionPillWidth + FactionPillGap;
        if (mouseX >= secondLeft && mouseX <= secondLeft + FactionPillWidth)
            return 1;

        return -1;
    }

    /// <summary>难度按钮命中：0 简单、1 普通、2 困难，未命中返回 -1。</summary>
    private static int HitTestDifficulty(float mouseX, float mouseY, int width, int height)
    {
        var top = FactionTop(height);
        if (mouseY < top || mouseY > top + PillHeight)
            return -1;

        var left = DifficultyLeft(width);
        for (var i = 0; i < 3; i++)
        {
            var pillLeft = left + i * (DifficultyPillWidth + DifficultyPillGap);
            if (mouseX >= pillLeft && mouseX <= pillLeft + DifficultyPillWidth)
                return i;
        }

        return -1;
    }

    internal static string DifficultyName(AiDifficulty difficulty)
        => difficulty switch
        {
            AiDifficulty.Easy => "简单",
            AiDifficulty.Hard => "困难",
            _ => "普通",
        };
#else
    private static int HitTestFaction(float mouseX, float mouseY, int width, int height) => -1;

    private static int HitTestDifficulty(float mouseX, float mouseY, int width, int height) => -1;

    internal static string DifficultyName(AiDifficulty difficulty) => difficulty switch
    {
        AiDifficulty.Easy => "简单",
        AiDifficulty.Hard => "困难",
        _ => "普通",
    };
#endif

    private static float ListLeft(int width) => width * 0.09f;

    private float ListTop(int height) => Math.Min(height * 0.42f,
        height - 84f - (CurrentItems.Length - 1) * ItemStep(height) - ItemHeight);

    private int HitTestItem(float mouseX, float mouseY, int width, int height)
    {
        var left = ListLeft(width);
        var top = ListTop(height);

        if (mouseX < left || mouseX > left + ItemWidth)
            return -1;

        for (var i = 0; i < CurrentItems.Length; i++)
        {
            var itemTop = top + i * ItemStep(height);
            if (mouseY >= itemTop && mouseY <= itemTop + ItemHeight)
                return i;
        }

        return -1;
    }

    /// <summary>菜单文字统一走内置矢量字；原版 game.fnt 缺字太多，不再使用。</summary>
    private void DrawText(SpriteRenderer renderer, string text, float x, float y, float pixelHeight,
        (int R, int G, int B) color)
        => UiText.Draw(renderer, text, x, y, pixelHeight,
            ((byte)color.R, (byte)color.G, (byte)color.B));

    private float MeasureText(string text, float pixelHeight)
        => UiText.Measure(text, pixelHeight).Width;

    private void DrawBackdrop(SpriteRenderer renderer, int width, int height)
    {
#if NEX_BETA
        // 原版主菜单底图：632×568 的红色世界地图，铺满窗口后压一层暗色，菜单文字才看得清
        var backdrop = ShellArt.MainMenuBackdrop;
        if (backdrop is not null)
        {
            ShellArt.DrawCover(renderer, backdrop, width, height);
            renderer.Fill(0f, 0f, width * 0.46f, height, 0f, 0f, 0f, 0.34f);
            renderer.Fill(0f, height * 0.62f, width, height * 0.38f, 0f, 0f, 0f, 0.42f);
            return;
        }
#endif

        const int bands = 28;
        for (var i = 0; i < bands; i++)
        {
            var t = i / (float)(bands - 1);
            var r = 0.030f * (1f - t) + 0.010f * t;
            var g = 0.060f * (1f - t) + 0.016f * t;
            var b = 0.075f * (1f - t) + 0.022f * t;
            renderer.Fill(0f, height * i / (float)bands, width, height / (float)bands + 1f, r, g, b, 1f);
        }

        // 缓慢漂移的六边形底纹，暗示战场的网格
        var radius = 74f;
        var hexWidth = MathF.Sqrt(3f) * radius;
        var rowStep = radius * 1.5f;
        var offset = (_time * 6f) % rowStep;

        renderer.BeginLineBatch();
        for (var row = -1; row * rowStep < height + offset; row++)
        {
            var cy = row * rowStep + offset;
            for (var col = -1; col * hexWidth < width + hexWidth; col++)
            {
                var cx = col * hexWidth + ((row & 1) == 0 ? 0f : hexWidth / 2f);
                AddHexOutline(renderer, cx, cy, radius, 0.045f, 0.55f, 0.70f, 0.60f, 1.6f);
            }
        }
        renderer.EndLineBatch();
    }

    /// <summary>把六个顶点用线段连成一圈，调用方负责 Begin/EndLineBatch。</summary>
    internal static void AddHexOutline(SpriteRenderer renderer, float cx, float cy, float radius,
        float alpha, float r, float g, float b, float thickness)
    {
        var halfWidth = MathF.Sqrt(3f) * radius / 2f;
        var halfHeight = radius / 2f;

        var x0 = cx;
        var y0 = cy - radius;
        var x1 = cx + halfWidth;
        var y1 = cy - halfHeight;
        var x2 = cx + halfWidth;
        var y2 = cy + halfHeight;
        var x3 = cx;
        var y3 = cy + radius;
        var x4 = cx - halfWidth;
        var y4 = cy + halfHeight;
        var x5 = cx - halfWidth;
        var y5 = cy - halfHeight;

        renderer.AddLine(x0, y0, x1, y1, thickness, r, g, b, alpha);
        renderer.AddLine(x1, y1, x2, y2, thickness, r, g, b, alpha);
        renderer.AddLine(x2, y2, x3, y3, thickness, r, g, b, alpha);
        renderer.AddLine(x3, y3, x4, y4, thickness, r, g, b, alpha);
        renderer.AddLine(x4, y4, x5, y5, thickness, r, g, b, alpha);
        renderer.AddLine(x5, y5, x0, y0, thickness, r, g, b, alpha);
    }
}

#endif
