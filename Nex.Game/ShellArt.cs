using System;
using System.Collections.Generic;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

#if NEX_BETA
/// <summary>
/// 原版外壳界面素材。主菜单的红色世界地图底图、遭遇战设置界面的照片底板、
/// 对话框面板与菜单按钮全部直接取自原版包（ra2.mix / ra2md.mix / language.mix /
/// langmd.mix / expandmd01.mix），一件都不重画。
/// 缺少某一件素材时对应接口返回 null / false，调用方退回矢量绘制，不影响进游戏。
/// </summary>
internal static class ShellArt
{
    private static bool _attempted;

    private static Texture? _mainMenuBackdrop;
    private static Texture? _skirmishBackdrop;
    private static Texture? _dialogBackdrop;
    private static Texture? _rowBackdrop;
    private static Texture? _sidebarButton;
    private static Texture[] _menuButtons = Array.Empty<Texture>();
    private static Texture[] _rowHighlightFrames = Array.Empty<Texture>();

    /// <summary>主菜单底图（原版 632×568 的红色世界地图）是否就绪。</summary>
    public static bool Ready
    {
        get
        {
            EnsureLoaded();
            return _mainMenuBackdrop is not null;
        }
    }

    public static Texture? MainMenuBackdrop
    {
        get
        {
            EnsureLoaded();
            return _mainMenuBackdrop;
        }
    }

    public static Texture? DialogBackdrop
    {
        get
        {
            EnsureLoaded();
            return _dialogBackdrop;
        }
    }

    /// <summary>遭遇战设置界面的原版照片底板（mpyscrnl.shp）。</summary>
    public static Texture? SkirmishBackdrop
    {
        get
        {
            EnsureLoaded();
            return _skirmishBackdrop;
        }
    }

    /// <summary>游戏内对话框按钮（sidebttn.shp，125×25）。</summary>
    public static Texture? SidebarButton
    {
        get
        {
            EnsureLoaded();
            return _sidebarButton;
        }
    }

    public static Texture? RowBackdrop
    {
        get
        {
            EnsureLoaded();
            return _rowBackdrop;
        }
    }

    /// <summary>原版 126×25 的菜单按钮，三帧：常态 / 高亮 / 按下。</summary>
    public static Texture? MenuButton(int state)
    {
        EnsureLoaded();
        if (_menuButtons.Length == 0)
            return null;

        return _menuButtons[Math.Clamp(state, 0, _menuButtons.Length - 1)];
    }

    /// <summary>遭遇战设置界面那一组按钮动画帧（156×42），按时间循环取帧。</summary>
    public static Texture? RowHighlight(float seconds)
    {
        EnsureLoaded();
        if (_rowHighlightFrames.Length == 0)
            return null;

        var frame = (int)(seconds * 12f) % _rowHighlightFrames.Length;
        return _rowHighlightFrames[frame];
    }

    /// <summary>
    /// 列表行：常态铺 sdbtnbkgd 的原版凹槽底，选中时再叠一层 sdbtnanm 的流光。
    /// 素材缺失返回 false，调用方退回矢量底色。
    /// </summary>
    public static bool DrawListRow(SpriteRenderer renderer, float left, float top, float width,
        float height, bool highlighted, float seconds)
    {
        EnsureLoaded();
        if (_rowBackdrop is null)
            return false;

        renderer.Draw(_rowBackdrop, left, top, width, height);
        if (!highlighted)
            return true;

        var glow = RowHighlight(seconds);
        if (glow is not null)
            renderer.Draw(glow, left, top, width, height, 0.95f);

        return true;
    }

    /// <summary>
    /// 把面板素材按九宫格拉伸到指定矩形：四角保持原尺寸，四边与中心各自拉伸，
    /// 这样原版对话框面板铺到任意大小的面板上都不会把边框拉变形。
    /// </summary>
    public static void DrawPanel(SpriteRenderer renderer, Texture texture, float left, float top,
        float width, float height, float alpha = 1f, float inset = 12f)
    {
        var border = MathF.Min(inset, MathF.Min(texture.Width, texture.Height) / 3f);
        border = MathF.Min(border, MathF.Min(width, height) / 2f);
        if (border <= 0f)
        {
            renderer.Draw(texture, left, top, width, height, alpha);
            return;
        }

        var tw = texture.Width;
        var th = texture.Height;

        // 四角
        renderer.DrawRegion(texture, 0f, 0f, border, border, left, top, border, border, alpha);
        renderer.DrawRegion(texture, tw - border, 0f, border, border,
            left + width - border, top, border, border, alpha);
        renderer.DrawRegion(texture, 0f, th - border, border, border,
            left, top + height - border, border, border, alpha);
        renderer.DrawRegion(texture, tw - border, th - border, border, border,
            left + width - border, top + height - border, border, border, alpha);

        // 四边
        renderer.DrawRegion(texture, border, 0f, tw - border * 2f, border,
            left + border, top, width - border * 2f, border, alpha);
        renderer.DrawRegion(texture, border, th - border, tw - border * 2f, border,
            left + border, top + height - border, width - border * 2f, border, alpha);
        renderer.DrawRegion(texture, 0f, border, border, th - border * 2f,
            left, top + border, border, height - border * 2f, alpha);
        renderer.DrawRegion(texture, tw - border, border, border, th - border * 2f,
            left + width - border, top + border, border, height - border * 2f, alpha);

        // 中心
        renderer.DrawRegion(texture, border, border, tw - border * 2f, th - border * 2f,
            left + border, top + border, width - border * 2f, height - border * 2f, alpha);
    }

    /// <summary>把原版对话框面板（bkgdmd.shp）按九宫格铺成一块小面板；缺素材返回 false。</summary>
    public static bool DrawDialogPanel(SpriteRenderer renderer, float left, float top, float width,
        float height, float alpha = 1f)
    {
        EnsureLoaded();
        if (_dialogBackdrop is null)
            return false;

        DrawPanel(renderer, _dialogBackdrop, left, top, width, height, alpha, 16f);
        return true;
    }

    /// <summary>把一张底图按「铺满」方式画到整个窗口，保持原图比例并居中裁切。</summary>
    public static void DrawCover(SpriteRenderer renderer, Texture texture, float width, float height,
        float alpha = 1f)
    {
        var scale = MathF.Max(width / texture.Width, height / texture.Height);
        var drawWidth = texture.Width * scale;
        var drawHeight = texture.Height * scale;
        renderer.Draw(texture, (width - drawWidth) / 2f, (height - drawHeight) / 2f, drawWidth, drawHeight, alpha);
    }

    /// <summary>按原图比例在给定矩形里居中画一张素材，返回实际绘制区域。</summary>
    public static bool DrawContain(SpriteRenderer renderer, Texture texture, float left, float top,
        float width, float height, out float drawLeft, out float drawTop, out float drawWidth, out float drawHeight)
    {
        var aspect = texture.Width / (float)texture.Height;
        drawHeight = height;
        drawWidth = drawHeight * aspect;
        if (drawWidth > width)
        {
            drawWidth = width;
            drawHeight = drawWidth / aspect;
        }

        drawLeft = left + (width - drawWidth) / 2f;
        drawTop = top + (height - drawHeight) / 2f;
        renderer.Draw(texture, drawLeft, drawTop, drawWidth, drawHeight);
        return true;
    }

    /// <summary>画一枚原版菜单按钮；素材缺失返回 false，由调用方退回矢量底。</summary>
    public static bool DrawMenuButton(SpriteRenderer renderer, float left, float top, float width,
        float height, int state, out float artLeft, out float artTop, out float artWidth, out float artHeight)
    {
        artLeft = left;
        artTop = top;
        artWidth = 0f;
        artHeight = 0f;

        var texture = MenuButton(state);
        return texture is not null && DrawContain(renderer, texture, left, top, width, height,
            out artLeft, out artTop, out artWidth, out artHeight);
    }

    private static void EnsureLoaded()
    {
        if (_attempted)
            return;

        _attempted = true;
        try
        {
            var gameDirectory = Ra2AssetLibrary.FindGameDirectory();
            if (gameDirectory is null)
                return;

            using var library = Ra2AssetLibrary.Open(gameDirectory);

            // 主菜单底图：800×600 用 mnscrnl，640×480 用 mnscrns，配 shell.pal
            var shellPalette = library.LoadPalette("shell.pal") ?? library.LoadPalette("mainbttn.pal");
            if (shellPalette is not null)
            {
                _mainMenuBackdrop = FirstFrame(library, shellPalette, "mnscrnl.shp")
                    ?? FirstFrame(library, shellPalette, "mnscrns.shp");
                _dialogBackdrop = FirstFrame(library, library.LoadPalette("uibkgd.pal") ?? shellPalette, "bkgdmd.shp")
                    ?? FirstFrame(library, library.LoadPalette("uibkgd.pal") ?? shellPalette, "bkgdsm.shp");
            }

            // 主菜单按钮：mnbttn.shp 三帧，配 mainbttn.pal
            var buttonPalette = library.LoadPalette("mainbttn.pal") ?? shellPalette;
            if (buttonPalette is not null)
                _menuButtons = Frames(library, buttonPalette, "mnbttn.shp", 3);

            // 遭遇战设置界面：expandmd01.mix 里的 mpyscrnl.shp，配 mpyscrn.pal
            var skirmishPalette = library.LoadPalette("mpyscrn.pal");
            if (skirmishPalette is not null)
                _skirmishBackdrop = FirstFrame(library, skirmishPalette, "mpyscrnl.shp")
                    ?? FirstFrame(library, skirmishPalette, "mpyscrns.shp");

            // 对话框与列表底板：uibkgd.pal 上色的一组 sd*.shp
            var uiPalette = library.LoadPalette("uibkgd.pal") ?? shellPalette;
            if (uiPalette is not null)
            {
                _rowBackdrop = FirstFrame(library, uiPalette, "sdbtnbkgd.shp");
                var animated = library.LoadPalette("sdbtnanm.pal") ?? uiPalette;
                _rowHighlightFrames = Frames(library, animated, "sdbtnanm.shp", 0);
            }

            // 游戏内对话框按钮直接用侧栏那一套 sidebttn.shp
            var sidebarPalette = library.LoadPalette("sidebar.pal");
            if (sidebarPalette is not null)
                _sidebarButton = FirstFrame(library, sidebarPalette, "sidebttn.shp");
        }
        catch
        {
            // 任何一件素材读不出来都整体退回矢量界面，不能拖垮启动
            _menuButtons = Array.Empty<Texture>();
            _rowHighlightFrames = Array.Empty<Texture>();
            _sidebarButton = null;
        }
    }

    /// <summary>读一张 SHP 的首帧并上色；缺文件时返回 null。</summary>
    private static Texture? FirstFrame(Ra2AssetLibrary library, Palette palette, string name)
    {
        var shp = library.LoadShp(name);
        if (shp is null || shp.Frames.Count == 0)
            return null;

        return FrameTexture(shp, 0, palette);
    }

    /// <summary>读一张 SHP 的全部帧（limit 大于 0 时只取前 limit 帧）。</summary>
    private static Texture[] Frames(Ra2AssetLibrary library, Palette palette, string name, int limit)
    {
        var shp = library.LoadShp(name);
        if (shp is null || shp.Frames.Count == 0)
            return Array.Empty<Texture>();

        var count = limit > 0 ? Math.Min(limit, shp.Frames.Count) : shp.Frames.Count;
        var frames = new List<Texture>(count);
        for (var i = 0; i < count; i++)
            frames.Add(FrameTexture(shp, i, palette));

        return frames.ToArray();
    }

    /// <summary>把 SHP 的某一帧按调色板上色，合成整张画布大小的纹理。</summary>
    private static Texture FrameTexture(ShpFile shp, int index, Palette palette)
    {
        var frame = shp.Frames[Math.Clamp(index, 0, shp.Frames.Count - 1)];
        var rgba = palette.Blit(frame.Pixels, frame.Width, frame.Height,
            shp.CanvasWidth, shp.CanvasHeight, frame.X, frame.Y);
        return Texture.FromPixels(shp.CanvasWidth, shp.CanvasHeight, rgba);
    }
}
#endif
