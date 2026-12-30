#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using Nex.Core;
using Nex.Engine;
using Ink = (byte R, byte G, byte B);

namespace Nex.App;

internal enum HudArt { Tactical, Classic }

// 高度从逻辑脚点量起，单位为 1× 投影像素。额外间隙和条身使用屏幕像素。
internal sealed record UnitBarStyle(int Width = 40, int Gap = 5, float InfantryHeight = 30,
    float VehicleHeight = 40, float ShipHeight = 54, float AircraftHeight = 40,
    int WarningPercent = 50, int CriticalPercent = 25, float HitHold = .26f, float HitFade = .65f,
    float RepairPreview = 4, bool ColorPatterns = true, LoadStyle CargoStyle = LoadStyle.Readout,
    LoadStyle OreStyle = LoadStyle.Ribbon, PayloadStyle Payload = PayloadStyle.Silhouette,
    HudArt ArtStyle = HudArt.Tactical, bool FieldDetails = true, int TetherOpacity = 64,
    int FinishPercent = 90)
{
    internal bool Tactical => ArtStyle == HudArt.Tactical;
    internal bool Refined => Tactical && FieldDetails;
    internal static UnitBarStyle Active { get; set; } = new();
    private readonly Dictionary<string, float> _heights = new(StringComparer.OrdinalIgnoreCase);

    internal UnitBarStyle Apply(Dictionary<string, Dictionary<string, string>> sections)
    {
        if (!sections.TryGetValue("UnitHealthBar", out var table)) return this;
        int Read(string key, int previous, int min, int max) =>
            table.TryGetValue(key, out var text) && int.TryParse(text, out int n)
                ? Math.Clamp(n, min, max) : previous;
        static float Height(string? text, float previous) =>
            float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
            && float.IsFinite(value) ? Math.Clamp(value, 0, 160) : previous;

        float Seconds(string key, float previous, float limit) =>
            float.TryParse(table.GetValueOrDefault(key), NumberStyles.Float, CultureInfo.InvariantCulture, out float n)
                && float.IsFinite(n) ? Math.Clamp(n, 0, limit) : previous;
        T Mode<T>(string key, T previous) where T : struct, Enum =>
            Enum.TryParse<T>(table.GetValueOrDefault(key), true, out var value) && Enum.IsDefined(value) &&
            value.ToString().Equals(table.GetValueOrDefault(key), StringComparison.OrdinalIgnoreCase) ? value : previous;
        bool Flag(string key,bool previous) => table.GetValueOrDefault(key)?.ToLowerInvariant() switch
        {
            "yes" or "true" or "1" => true,
            "no" or "false" or "0" => false,
            _ => previous
        };
        bool patterns=Flag("ColorPatterns",ColorPatterns);

        int warning = Read("WarningPercent", WarningPercent, 1, 99);
        var next = new UnitBarStyle(Read("Width", Width, 24, 80) & ~1, Read("Gap", Gap, 0, 24),
            Height(table.GetValueOrDefault("InfantryHeight"), InfantryHeight),
            Height(table.GetValueOrDefault("VehicleHeight"), VehicleHeight),
            Height(table.GetValueOrDefault("ShipHeight"), ShipHeight),
            Height(table.GetValueOrDefault("AircraftHeight"), AircraftHeight),
            warning, Math.Min(warning - 1, Read("CriticalPercent", CriticalPercent, 0, 98)),
            Seconds("HitHold", HitHold, 2), Seconds("HitFade", HitFade, 3), Seconds("RepairPreview", RepairPreview, 10),
            patterns, Mode("CargoStyle", CargoStyle), Mode("OreStyle", OreStyle), Mode("PayloadStyle", Payload),
            Mode("ArtStyle", ArtStyle), Flag("FieldDetails",FieldDetails),
            Read("TetherOpacity",TetherOpacity,0,100), Read("FinishPercent",FinishPercent,1,100));
        foreach (var (type, height) in _heights) next._heights.Add(type, height);
        const string prefix = "Height.";
        foreach (var (key, value) in table)
        {
            if (!key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || key.Length == prefix.Length) continue;
            var height = Height(value, -1);
            if (height >= 0) next._heights[key[prefix.Length..]] = height;
        }
        return next;
    }

    internal float HeightFor(Unit unit) => _heights.TryGetValue(unit.Type, out float h) ? h :
        unit.IsAircraft ? AircraftHeight : !unit.IsVehicle ? InfantryHeight :
        unit.IsNaval && !unit.IsHovering ? ShipHeight : VehicleHeight;

    internal UnitBarLayout Place(Unit unit, (float X, float Y) ground, float zoom,
        float flightHeight, float tileHeight)
    {
        // 游泳步兵也会标为 Hover，只有悬浮载具需要固定的离地量。
        float lift = unit.IsDockedOnCarrier ? unit.DeckHeight :
            unit.IsAircraft ? flightHeight : unit.HasJetpack ? unit.Altitude :
            unit.IsVehicle && unit.IsHovering ? Unit.HoverHeight : 0;
        int center = (int)MathF.Round(ground.X);
        int bottom = (int)MathF.Round(ground.Y - (HeightFor(unit) + lift * tileHeight) * zoom) - Gap;
        // 右下角军衔从同一逻辑脚点出发，保留飞行高度，独立于主条高度和间隙。
        int feetY = (int)MathF.Round(ground.Y - lift * tileHeight * zoom);
        return new(center, bottom - UnitBarArt.Height, Width, feetY);
    }

    internal float HitAlpha(float age) => age < HitHold ? 1 :
        HitFade <= 0 ? 0 : Math.Clamp(1 - (age - HitHold) / HitFade, 0, 1);
    internal static float Ratio(Unit unit) => unit.MaxHp > 0 ? Math.Clamp(unit.Hp / unit.MaxHp, 0, 1) : 0;
    internal int Band(float ratio) => ratio > WarningPercent / 100f ? 2 :
        ratio > CriticalPercent / 100f ? 1 : 0;
    internal Ink Color(float ratio) => Tactical ? TacticalBar.Color(Band(ratio)) : UnitBarArt.InkFor(Band(ratio));
}

internal readonly record struct UnitBarLayout(int Center, int Top, int Width, int FeetY)
{
    internal int Left => Center - Width / 2;
    internal int FrameLeft => Left - UnitBarArt.Cap;
    internal int RightSlot => Left + Width + UnitBarArt.Cap + 1;
    internal int Middle => Top + UnitBarArt.Height / 2;
    internal int Below => Top + UnitBarArt.Height;
    internal int CenteredLeft(int width) => Center - width / 2;
    internal int Filled(float ratio) => ratio <= 0 ? 0 : ratio >= 1 ? Width :
        Math.Clamp((int)MathF.Round(Width * ratio), 1, Width - 1);
}

// 1:1 透明图集。两种底槽和三色填充共享刻度位置，裁切时不拉伸刻度。
internal static class UnitBarArt
{
    internal const int Cap = 3, Height = 9, Rows = 9;
    internal const int CriticalPattern = 5, WarningPattern = 6, Repair = 7, Hit = 8;
    internal const int AlarmTrack = 4;
    internal static Ink InkFor(int band) => band switch
    {
        2 => (76, 231, 148),
        1 => (255, 191, 54),
        _ => (255, 85, 76)
    };

    internal static byte[] Rasterize(int width)
    {
        if (UnitBarStyle.Active.Tactical) return TacticalBar.Rasterize(width);
        int stride = width + Cap * 2;
        var rgba = new byte[stride * Height * Rows * 4];
        void Pixel(int x, int y, Ink rgb)
        {
            int i = (y * stride + x) * 4;
            (rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]) = (rgb.R, rgb.G, rgb.B, (byte)255);
        }
        static Ink Shade(Ink c, float amount, int add = 0) =>
            ((byte)(c.R * amount + add), (byte)(c.G * amount + add), (byte)(c.B * amount + add));

        for (int row = 0; row < Rows; row++)
        {
            int start = row * Height;
            bool track = row is 0 or AlarmTrack;
            Ink color = row switch
            {
                0 => (34, 46, 57),
                AlarmTrack => (59, 35, 42),
                CriticalPattern => InkFor(0),
                WarningPattern => InkFor(1),
                Repair => (59, 226, 248),
                Hit => (246, 249, 240),
                _ => InkFor(row - 1)
            };
            for (int x = 0; x < stride; x++)
            {
                int edge = Math.Min(x, stride - 1 - x);
                int inset = Math.Max(0, 2 - edge);
                for (int y = inset; y < Height - inset; y++)
                {
                    Ink ink = (7, 13, 20);
                    if (edge == 1 && y is >= 2 and <= 6)
                        ink = y < 4 ? (Ink)(210, 226, 228) : (Ink)(93, 119, 135);
                    if (edge >= 2 && y == 1) ink = (94, 122, 138);
                    if (edge >= 2 && y == 7) ink = (45, 63, 76);
                    // 两侧常亮红角不占用槽内宽度，最后一点耐久仍可辨认。
                    if (row == AlarmTrack && (edge == 1 && y is >= 2 and <= 6 ||
                        edge is >= 2 and <= 5 && y is 1 or 7))
                        ink = (255, 94, 76);
                    if (edge >= Cap && y is >= 2 and <= 6)
                    {
                        int col = x - Cap;
                        bool tick = col == width / 4 || col == width / 2 || col == 3 * width / 4;
                        ink = y switch
                        {
                            2 => Shade(color, .68f, track ? 6 : 80),
                            5 => Shade(color, .87f),
                            6 => Shade(color, .61f),
                            _ => color
                        };
                        if (row == CriticalPattern && col % 3 == 2 ||
                            row == WarningPattern && (col + y) % 4 == 0 ||
                            row == Repair && (col + 6 - y) % 4 == 0)
                            ink = Shade(ink, .48f);
                        if (tick && row != Repair) ink = Shade(ink, y <= 3 ? .25f : .68f);
                    }
                    Pixel(x, start + y, ink);
                }
            }
        }
        return rgba;
    }
}

public sealed partial class Ra2Game
{
    private Texture? _unitBarAtlas;

    private UnitBarLayout LayoutUnitBar(Unit unit) => UnitBarStyle.Active.Place(unit,
        unit.ExternallyLifted || unit.IsSubmarine ? FeetPosition(unit) : RawFeetPosition(unit), Zoom, FlightHeight(unit), TileHeight);

    private void DrawUnitBars()
    {
        // 试验车保留常显。已选中的试验车走下方正常标签路径，只画一次。
        if (HasRanges)
            foreach (var unit in _trialUnits)
                if (!unit.IsDead && !unit.IsLoaded && unit.Owner == PlayerOwner &&
                    (_observing || !_world.IsSelected(unit)))
                    DrawUnitBar(unit, LayoutUnitBar(unit));

        foreach (var label in _unitLabels)
        {
            var unit = label.Unit;
            bool showHealth = label.Selected && (unit.Owner == PlayerOwner || unit.IsWildlife);
            if (!showHealth && unit.Rank == 0) continue;
            var bar = unit.IsWildlife
                ? UnitBarStyle.Active.Place(unit, (label.X,label.Y), Zoom, 0, TileHeight)
                : LayoutUnitBar(unit);
            if (showHealth) DrawSelectedUnitLabels(unit, bar);
            if (unit.Rank > 0)
            {
                var (x, y) = RankPosition(unit, bar);
                DrawRankBadge(unit, x, y);
                if(FieldArt && DeckOn && unit.Owner==PlayerOwner)DrawDeckRank(unit,x,y);
            }
        }
    }

    private void DrawUnitBar(Unit unit, UnitBarLayout bar)
    {
        int stride = bar.Width + 2 * UnitBarArt.Cap;
        const int height = UnitBarArt.Height;
        if (_unitBarAtlas?.Width != stride)
        {
            _unitBarAtlas?.Dispose();
            _unitBarAtlas = Texture.FromPixels(stride, height * UnitBarArt.Rows, UnitBarArt.Rasterize(bar.Width));
        }
        float hp = UnitBarStyle.Ratio(unit);
        int fill = bar.Filled(hp);
        var style = UnitBarStyle.Active;
        int band = style.Band(hp);
        int row = style.ColorPatterns && band < 2 ? UnitBarArt.CriticalPattern + band : 1 + band;
        int trackY = band == 0 ? UnitBarArt.AlarmTrack * height : 0;
        Renderer.DrawRegion(_unitBarAtlas, 0, trackY, stride, height, bar.FrameLeft, bar.Top, stride, height);
        if (fill > 0)
            Renderer.DrawRegion(_unitBarAtlas, UnitBarArt.Cap, row * height + 2, fill, height - 4,
                bar.Left, bar.Top + 2, fill, height - 4);
        if (fill >= bar.Width || unit.MaxHp <= 0) return;

        // 留痕和预估仅占空槽。重叠时上两行记录损失、下三行预告维修。
        float alpha = style.HitAlpha(unit.SecondsSinceHit);
        int hitEnd = alpha > 0 ? bar.Filled(unit.HpBeforeLastHit / unit.MaxHp) : 0;
        float repair = unit.ProjectedRepair(style.RepairPreview);
        int repairEnd = repair > 0 ? Math.Max(fill + 1, bar.Filled((unit.Hp + repair) / unit.MaxHp)) : 0;
        void Strip(int index, int start, int end, int offset, int size, float opacity)
        {
            if (end <= start) return;
            Renderer.DrawRegion(_unitBarAtlas, UnitBarArt.Cap + start, index * height + 2 + offset,
                end - start, size, bar.Left + start, bar.Top + 2 + offset, end - start, size, opacity);
        }
        Strip(UnitBarArt.Repair, fill, repairEnd, 0, 5, 1);
        if(style.Refined && repairEnd>fill && DeckMotion)
        {
            int scan=fill+(int)(_elapsed*1000/DeckRules.FeedbackMs%1*(repairEnd-fill));
            Renderer.Fill(bar.Left+scan,bar.Top+2,1,5,.62f,1,.8f,.9f);
        }
        Strip(UnitBarArt.Hit, fill, Math.Min(repairEnd, hitEnd), 0, 2, alpha);
        Strip(UnitBarArt.Hit, Math.Max(fill, repairEnd), hitEnd, 0, 5, alpha);
    }

    private void DrawSelectedUnitLabels(Unit unit, UnitBarLayout bar)
    {
        DrawUnitBar(unit, bar);

        // 只向外排附属信息。编队、弹种、载量和潜深都不能改变主条的位置。
        var style = UnitBarStyle.Active;
        // 矿量和弹药共用第一行。没有弹药读数的运输机直接在此显示载员。
        bool ore = unit.Type == ProductCatalog.HarvesterType;
        var payload = !ore && unit.AttackDamage > 0
            ? AmmoGauge.For(unit, unit.WeaponKind, style.Payload) : default;
        if (ore)
            DrawLoad(bar, bar.Below, UnitBadge.Ore, _world.HarvesterCargoOf(unit), GameWorld.HarvesterCapacity(unit), style.OreStyle);
        else if (payload.Visible)
            DrawAmmoLine(payload, bar.CenteredLeft(bar.Width), bar.Below, bar.Width);
        if (unit.CargoCapacity > 0)
            DrawLoad(bar, bar.Below + (ore || payload.Visible ? UnitBadgeArt.Size : 0),
                UnitBadge.Crew, unit.CargoUsed, unit.CargoCapacity, style.CargoStyle);
        int above = bar.Top - 1;
        if (unit.IsSubmarine)
        {
            DrawUnitGauge(bar, above, unit.DiveDepth, (63, 215, 255));
            if (_world.SelectedUnits.Count == 1)
            {
                string caption = unit.DiveRequested
                    ? (unit.DiveProgress >= 1 ? "潜航   X 上浮" : "下潜中   X 上浮")
                    : (unit.DiveProgress <= 0 ? "半潜   X 下潜" : "上浮中   X 下潜");
                var (w, h) = UiText.Measure(caption, 14);
                Renderer.Fill(bar.Center - w / 2 - 5, above - h - 11, w + 10, h + 4, .02f, .08f, .12f, .84f);
                UiText.Draw(Renderer, caption, bar.Center - w / 2, above - h - 9, 14, (178, 235, 255));
            }
        }

        int group = _world.ControlGroupIndexOf(unit);
        if (group > 0)
        {
            if (style.Tactical)
            {
                Renderer.Fill(bar.RightSlot, bar.Top, 9, 9, .045f, .071f, .078f, .94f);
                Badge(UnitBadge.Zero + group % 10, bar.RightSlot, bar.Top);
            }
            else
            {
                Renderer.Fill(bar.RightSlot, bar.Middle - 6, 8, 12, .03f, .06f, .09f, .96f);
                DrawNumber(group % 10, bar.RightSlot + 1, bar.Middle - 5, 2, 1, .86f, .32f);
            }
        }
    }

    private void DrawUnitGauge(UnitBarLayout bar, int bottom, float ratio, Ink ink)
    {
        Renderer.Fill(bar.Left - 1, bottom - 5, bar.Width + 2, 5, .03f, .06f, .09f, .96f);
        Renderer.Fill(bar.Left, bottom - 4, bar.Filled(ratio), 3, ink.R / 255f, ink.G / 255f, ink.B / 255f, 1);
    }
}
#endif
