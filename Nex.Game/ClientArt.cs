using System;
using System.IO;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

/// <summary>
/// 客户端界面的原版按钮素材：mnbttn.shp 的三帧（常态 / 悬停 / 按下）。
/// 按钮 SHP 要用原版界面调色板（主菜单调色板），用错了会把金属渐变解成彩色噪点。
/// 素材在游戏目录的 extracted 子目录里（原版 ra2.mix 不含这三帧），
/// 找不到时界面退回矢量绘制的按钮，不影响使用。
/// </summary>
internal static class ClientArt
{
    private const string ButtonShpName = "mnbttn.shp";

    private static bool _attempted;
    private static Texture[] _buttons = Array.Empty<Texture>();

    public static bool ButtonsReady
    {
        get
        {
            EnsureLoaded();
            return _buttons.Length >= 3;
        }
    }

    /// <summary>用原版按钮底图铺一个按钮；state：0 常态、1 悬停、2 按下。</summary>
    public static bool DrawButton(SpriteRenderer renderer, float left, float top, float width, float height,
        int state)
    {
        if (!TryGetButtonRect(left, top, width, height, out var x, out var y, out var drawWidth, out var drawHeight))
            return false;

        var texture = _buttons[Math.Clamp(state, 0, _buttons.Length - 1)];
        renderer.Draw(texture, x, y, drawWidth, drawHeight);
        return true;
    }

    /// <summary>按钮底图等比缩放后在给定区域里的实际位置，供上层压暗或裁切。</summary>
    public static bool TryGetButtonRect(float left, float top, float width, float height,
        out float x, out float y, out float drawWidth, out float drawHeight)
    {
        EnsureLoaded();
        x = left;
        y = top;
        drawWidth = 0f;
        drawHeight = 0f;
        if (_buttons.Length == 0)
            return false;

        var texture = _buttons[0];

        // 原版按钮是 126×25 的窄条，直接拉满会变形：按原始比例缩放后在给定区域内居中
        var aspect = texture.Width / (float)texture.Height;
        drawHeight = height;
        drawWidth = drawHeight * aspect;
        if (drawWidth > width)
        {
            drawWidth = width;
            drawHeight = drawWidth / aspect;
        }

        x = left + (width - drawWidth) / 2f;
        y = top + (height - drawHeight) / 2f;
        return true;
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

            // 按钮 SHP 必须配原版界面调色板；地形/单位调色板会把金属渐变解成噪点
            var palette = LoadChromePalette(gameDirectory);
            if (palette is null)
                return;

            var extracted = Path.Combine(gameDirectory, "extracted");
            var shpPath = FirstExisting(
                Path.Combine(extracted, "mnbttn_md.shp"),
                Path.Combine(extracted, ButtonShpName),
                Path.Combine(gameDirectory, "mnbttn_md.shp"),
                Path.Combine(gameDirectory, ButtonShpName));

            if (shpPath is null)
                return;

            var shp = ShpFile.Parse(File.ReadAllBytes(shpPath));
            if (shp.Frames.Count == 0)
                return;

            var count = Math.Min(3, shp.Frames.Count);
            var frames = new Texture[count];

            for (var i = 0; i < count; i++)
            {
                var frame = shp.Frames[i];
                var rgba = palette.Blit(frame.Pixels, frame.Width, frame.Height,
                    shp.CanvasWidth, shp.CanvasHeight, frame.X, frame.Y);

                // 原版界面配套的那支调色板不在这份游戏里，用其它调色板解出来的金属渐变会带上
                // 品红/青绿的彩斑；保留明暗、去掉偏色，按钮才是原版的深灰金属
                Neutralize(rgba);
                frames[i] = Texture.FromPixels(shp.CanvasWidth, shp.CanvasHeight, rgba);
            }

            _buttons = frames;
        }
        catch
        {
            _buttons = Array.Empty<Texture>();
        }
    }

    /// <summary>把按钮贴图压成中性灰（保留明暗、去掉彩斑），并按原版界面偏冷一点。</summary>
    private static void Neutralize(Span<byte> rgba)
    {
        for (var i = 0; i + 3 < rgba.Length; i += 4)
        {
            if (rgba[i + 3] == 0)
                continue;

            var luma = (int)(0.299 * rgba[i] + 0.587 * rgba[i + 1] + 0.114 * rgba[i + 2]);
            rgba[i] = (byte)Math.Clamp(luma * 96 / 100, 0, 255);
            rgba[i + 1] = (byte)Math.Clamp(luma * 98 / 100, 0, 255);
            rgba[i + 2] = (byte)Math.Clamp(luma * 106 / 100, 0, 255);
        }
    }

    /// <summary>按钮用的界面调色板：先找原版界面调色板，再退回等距剧场调色板。</summary>
    private static readonly string[] PaletteNames =
    {
        "mmpal.pal", "mpbttn.pal", "mnbttn.pal", "isotem.pal", "cameo.pal",
    };

    /// <summary>
    /// 取按钮用的界面调色板：原版主菜单的调色板放在 language.mix / langmd.mix 里，
    /// ra2.mix 的查找链上没有，所以先翻语言包，再退回 ra2.mix 里的等距剧场调色板。
    /// </summary>
    private static Palette? LoadChromePalette(string gameDirectory)
    {
        foreach (var (rootName, nestedName) in new[]
                 {
                     ("language.mix", "cameo.mix"), ("langmd.mix", "cameomd.mix"),
                 })
        {
            var path = Path.Combine(gameDirectory, rootName);
            if (!File.Exists(path))
                continue;

            MixArchive? root = null;
            MixArchive? nested = null;
            try
            {
                root = MixArchive.OpenFile(path);
                nested = root.OpenNested(nestedName);
                foreach (var name in PaletteNames)
                {
                    var data = nested?.ReadFile(name) ?? root.ReadFile(name);
                    if (data is not null)
                        return Palette.Load(data);
                }
            }
            catch
            {
                // 损坏的语言包直接跳过
            }
            finally
            {
                nested?.Dispose();
                root?.Dispose();
            }
        }

        try
        {
            using var library = Ra2AssetLibrary.Open(gameDirectory);
            foreach (var name in PaletteNames)
                if (library.LoadPalette(name) is { } palette)
                    return palette;
        }
        catch
        {
            // ra2.mix 打不开就没有调色板可用
        }

        return null;
    }

    private static string? FirstExisting(params string[] paths)
    {
        foreach (var path in paths)
            if (File.Exists(path))
                return path;

        return null;
    }
}
