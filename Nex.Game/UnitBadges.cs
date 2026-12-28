#if NEX_BETA
using System;
using Nex.Core;
using Nex.Engine;
using Ink = (byte R, byte G, byte B);

namespace Nex.App;

internal enum LoadStyle { Readout, Ribbon }
internal enum PayloadStyle { Silhouette, Vector }
internal enum UnitBadge { Crew, Ore, Bomb, Missile, Down, Up, Torpedo, Infinite, Percent,
    Slash, Zero, One, Two, Three, Four, Five, Six, Seven, Eight, Nine, Empty, Gem }

// 头顶、选兵竖槽、运输机详情和挂载选择均按指定弹仓判定。
// 未安装的武器不算耗尽。没有弹药栏的夜莺也不会占位。
internal readonly record struct AmmoGauge(UnitBadge Weapon, int Ammo, int Limit, bool Infinite)
{
    internal bool Visible => Limit > 0;
    internal UnitBadge? Symbol => !Visible ? null : Infinite ? UnitBadge.Infinite :
        Ammo <= 0 ? UnitBadge.Empty : null;

    internal static AmmoGauge For(Unit plane, AircraftWeaponKind kind, PayloadStyle style)
    {
        if (!plane.IsAircraft || !plane.HasAmmoReadout) return default;
        bool air = kind == AircraftWeaponKind.Air;
        return new(UnitBadgeArt.Weapon(kind, plane.AntiSubOnly, style),
            air ? plane.AirAmmo : plane.GroundAmmo,
            air ? plane.AirAmmoMax : plane.GroundAmmoMax, plane.InfiniteAmmo);
    }
}

// 9×9 透明单元。普通图标留一像素边距，耗尽图标使用整格。
internal static class UnitBadgeArt
{
    internal const int Size = 9, Count = (int)UnitBadge.Gem + 1;
    internal const int Columns = 7, Width = Columns * Size, Height = (Count + Columns - 1) / Columns * Size;
    internal static Ink Tint(UnitBadge badge) => badge switch
    {
        UnitBadge.Slash => (134, 161, 181),
        UnitBadge.Empty => (255, 94, 76),
        UnitBadge.Crew => (104, 228, 234),
        UnitBadge.Ore or UnitBadge.Bomb or UnitBadge.Down => (255, 193, 67),
        UnitBadge.Torpedo => (132, 246, 186),
        UnitBadge.Missile or UnitBadge.Up => (107, 204, 255),
        _ => (227, 241, 249)
    };

    internal static UnitBadge Weapon(AircraftWeaponKind kind, bool antiSub, PayloadStyle style) =>
        antiSub ? UnitBadge.Torpedo :
        kind == AircraftWeaponKind.Air ? (style == PayloadStyle.Vector ? UnitBadge.Up : UnitBadge.Missile) :
        style == PayloadStyle.Vector ? UnitBadge.Down : UnitBadge.Bomb;

    // 仅在满仓时填满。非空时即便余量极少也保留一像素。
    internal static int MeterFill(int amount, int capacity, int span) =>
        amount <= 0 || capacity <= 0 || span <= 0 ? 0 :
        amount >= capacity || span == 1 ? span :
        Math.Clamp((int)MathF.Round(span * (amount / (float)capacity)), 1, span - 1);

    internal static byte[] Rasterize()
    {
        if (UnitBarStyle.Active.Tactical) return TacticalSymbols.Atlas(1);
        byte[] atlas = new byte[Width * Height * 4];
        void Stamp(UnitBadge badge, params string[] lines)
        {
            var tint = Tint(badge);
            int inset = (Size - lines.Length) / 2;
            for (int y = 0; y < lines.Length; y++)
            for (int x = 0; x < lines[y].Length; x++)
            {
                char c = lines[y][x];
                if (c == '.') continue;
                Ink pixel = c == '+' ? (Ink)(251, 255, 247) : c == '-' ?
                    (Ink)((byte)(tint.R / 2), (byte)(tint.G / 2), (byte)(tint.B / 2)) : tint;
                int i = (((int)badge / Columns * Size + y + inset) * Width +
                    (int)badge % Columns * Size + x + inset) * 4;
                (atlas[i], atlas[i + 1], atlas[i + 2], atlas[i + 3]) = (pixel.R, pixel.G, pixel.B, (byte)255);
            }
        }
        Stamp(UnitBadge.Crew,    "..++#..", "..###..", "..-##..", "...#...", ".#####.", "#######", "#-###-#");
        Stamp(UnitBadge.Ore,     "..+++..", ".++###.", "+######", "##-##-#", ".##-##.", "..###..", "...-...");
        Stamp(UnitBadge.Bomb,    ".#...#.", ".#####.", "..###..", ".#+###.", ".#+###.", ".####-.", "..-#-..");
        Stamp(UnitBadge.Missile, ".....++", "....+##", ".##+##.", "..###..", "..###..", ".#..#..", "#......");
        Stamp(UnitBadge.Down,    ".#...#.", ".##.##.", "..###..", "...+...", ".......", "#######", ".-----.");
        Stamp(UnitBadge.Up,      "...+...", "..###..", ".##.##.", "#..#..#", "..###..", ".##.##.", "#.....#");
        Stamp(UnitBadge.Torpedo, ".......", "#.####.", ".##+++#", "#.####.", ".......", ".##..##", "#..##..");
        Stamp(UnitBadge.Infinite,".......", ".......", ".##.##.", "#..#..#", ".##.##.", ".......", ".......");
        Stamp(UnitBadge.Percent, ".......", ".##..#.", ".##.#..", "...#...", "..#.##.", ".#..##.", ".......");
        Stamp(UnitBadge.Slash,   ".....#.", "....#..", "....#..", "...#...", "..#....", "..#....", ".#.....");
        // 白色弹头和弹壳上压一条红斜杠，缩小后也能和数字、弹种明确区分。
        Stamp(UnitBadge.Empty,   "....+..##", "...+++##-", "...++##-.", "..++##-..", "..+##-+..", "..##-++..",
                                 ".##-+++..", "##-......", "#-+++++..");
        Stamp(UnitBadge.Zero,    "..###..", ".##.##.", ".#...#.", ".#...#.", ".#...#.", ".##.##.", "..###..");
        Stamp(UnitBadge.One,     "...#...", "..##...", ".###...", "...#...", "...#...", "...#...", ".#####.");
        Stamp(UnitBadge.Two,     ".####..", ".....#.", ".....#.", "..###..", ".#.....", ".#.....", ".#####.");
        Stamp(UnitBadge.Three,   ".####..", ".....#.", ".....#.", "..###..", ".....#.", ".....#.", ".####..");
        Stamp(UnitBadge.Four,    "....#..", "...##..", "..#.#..", ".#..#..", ".#####.", "....#..", "....#..");
        Stamp(UnitBadge.Five,    ".#####.", ".#.....", ".#.....", ".####..", ".....#.", ".....#.", ".####..");
        Stamp(UnitBadge.Six,     "..###..", ".#.....", ".#.....", ".####..", ".#...#.", ".#...#.", "..###..");
        Stamp(UnitBadge.Seven,   ".#####.", ".....#.", "....#..", "...#...", "..#....", "..#....", "..#....");
        Stamp(UnitBadge.Eight,   "..###..", ".#...#.", ".#...#.", "..###..", ".#...#.", ".#...#.", "..###..");
        Stamp(UnitBadge.Gem,     "..+++..", ".++###.", "+######", ".#####.", "..###..", "...#...", ".......");
        Stamp(UnitBadge.Nine,    "..###..", ".#...#.", ".#...#.", "..####.", ".....#.", ".....#.", "..###..");
        return atlas;
    }
}

public sealed partial class Ra2Game
{
    private Texture? _unitBadgeAtlas, _largeBadgeAtlas;

    private void Badge(UnitBadge badge, int x, int y, int scale = 1, float alpha = 1)
    {
        const int s = UnitBadgeArt.Size;
        DrawMark(badge, x, y, s*scale, alpha);
    }

    private void DrawMark(UnitBadge badge, int x, int y, int size, float alpha=1)
    {
        bool large = size > UnitBadgeArt.Size && UnitBarStyle.Active.Tactical;
        int dim = UnitBadgeArt.Size * (large ? 2 : 1);
        var atlas = large
            ? _largeBadgeAtlas ??= Texture.FromPixels(UnitBadgeArt.Width*2, UnitBadgeArt.Height*2, TacticalSymbols.Atlas(2))
            : _unitBadgeAtlas ??= Texture.FromPixels(UnitBadgeArt.Width, UnitBadgeArt.Height, UnitBadgeArt.Rasterize());
        int col = (int)badge % UnitBadgeArt.Columns, row = (int)badge / UnitBadgeArt.Columns;
        Renderer.DrawRegion(atlas, col * dim, row * dim, dim, dim, x, y, size, size, alpha);
    }

    private void DrawLabelGround(int left,int top,int width,float alpha,int scale=1)
    {
        if (UnitBarStyle.Active.Tactical)
            Renderer.Fill(left,top,width,UnitBadgeArt.Size*scale,.045f,.071f,.078f,.94f);
        else Renderer.Fill(left,top,width,UnitBadgeArt.Size,.026f,.056f,.087f,alpha);
    }

    private static int ReadoutWidth(int value)
    {
        int width = 5;
        while ((value /= 10) > 0) width += 6;
        return width;
    }

    private void Readout(int value, int right, int top)
    {
        do
        {
            Badge(UnitBadge.Zero + (value % 10), right - 7, top);
            right -= 6;
        } while ((value /= 10) > 0);
    }

    private void DrawLoad(UnitBarLayout bar, int top, UnitBadge badge, int amount, int max, LoadStyle style)
    {
        if (max <= 0) return;
        amount = Math.Clamp(amount, 0, max);
        bool ore = badge == UnitBadge.Ore;
        int number = ore ? (int)(100L * amount / max) : amount;
        // 读数按满载预留宽度，9 → 10、99% → 100% 时左右边缘都不动。
        int digits = ReadoutWidth(ore ? 100 : max);
        int width = style == LoadStyle.Ribbon ? bar.Width : 10 + digits + (ore ? 9 : 7 + digits) + 2;
        width = (width + 1) & ~1;
        int left = bar.CenteredLeft(width);
        DrawLabelGround(left,top,width,.96f);
        Badge(badge, left, top);
        if (style == LoadStyle.Ribbon)
        {
            DrawBadgeMeter(badge, amount, max, left + 10, top, width - 12);
            return;
        }
        int split = left + 10 + digits;
        Readout(number, split, top);
        if (ore) Badge(UnitBadge.Percent, split, top);
        else
        {
            Badge(UnitBadge.Slash, split - 1, top);
            Readout(max, split + 7 + digits, top);
        }
    }

    // 与矿量、舱容共用一条连续槽。空弹或无限弹时只在原槽内替换图形。
    private void DrawBadgeMeter(UnitBadge badge, int amount, int max, int x, int top, int span,
        UnitBadge? symbol = null, int scale = 1)
    {
        int size=UnitBadgeArt.Size*scale;
        if (symbol is { } mark)
        {
            int center = x + (span - size) / 2;
            if (mark == UnitBadge.Empty && span >= size+8)
            {
                int wing = (span - size) / 2 - 2;
                if (scale>1) wing=Math.Min(wing,12);
                Renderer.Fill(center-wing-2, top + size/2, wing, 1, .78f, .22f, .16f, 1);
                Renderer.Fill(x+span-(span-size)/2+2, top + size/2, wing, 1, .78f, .22f, .16f, 1);
            }
            Badge(mark, center, top, scale);
            return;
        }
        int fill = UnitBadgeArt.MeterFill(amount,max,span);
        if (UnitBarStyle.Active.Tactical)
        {
            var ink = TacticalSymbols.Tint(badge);
            int h=2+scale, y=top+(size-h)/2;
            Renderer.Fill(x,y,span,h,.21f,.26f,.27f,1);
            if (fill>0)
            {
                Renderer.Fill(x,y,fill,h,ink.R/255f,ink.G/255f,ink.B/255f,1);
                Renderer.Fill(x,y+h-1,fill,1,.02f,.04f,.04f,.22f);
            }
            if (fill>1) Renderer.Fill(x+fill-1,y,1,h,.96f,.95f,.84f,.8f);
            if (fill==span) Renderer.Fill(x+span+1,y-1,1,h+2,.85f,.88f,.81f,.92f);
            return;
        }
        var (r,g,b) = UnitBadgeArt.Tint(badge);
        Renderer.Fill(x, top + 2, span, 4, .15f, .21f, .26f, 1);
        if (fill == 0) return;
        Renderer.Fill(x, top + 2, fill, 4, r / 255f, g / 255f, b / 255f, 1);
        Renderer.Fill(x, top + 5, fill, 1, 0, .03f, .07f, .36f);
        if (fill > 1) Renderer.Fill(x + fill - 1, top + 2, 1, 4, 1, 1, .94f, .96f);
        if (fill == span) Renderer.Fill(x + span + 1, top + 1, 1, 6, 1, 1, .94f, 1);
    }

    private void DrawAmmoLine(AmmoGauge gauge, int left, int top, int width, int scale=1)
    {
        if (!gauge.Visible) return;
        DrawLabelGround(left,top,width,.98f,scale);
        Badge(gauge.Weapon, left, top, scale, gauge.Symbol == UnitBadge.Empty ? .58f : 1);
        int inset = (UnitBadgeArt.Size+1)*scale;
        DrawBadgeMeter(gauge.Weapon, gauge.Ammo, gauge.Limit, left+inset, top, width-inset-2, gauge.Symbol,scale);
    }

    // 面板窄槽和挂载选择框把弹种放在余量上方，沿用原命中区。
    private void DrawAmmoStack(AmmoGauge gauge, int center, int top, int width, int scale)
    {
        if (!gauge.Visible) return;
        int size = UnitBadgeArt.Size * scale;
        Badge(gauge.Weapon, center - size/2, top, scale, gauge.Symbol == UnitBadge.Empty ? .58f : 1);
        DrawBadgeMeter(gauge.Weapon, gauge.Ammo, gauge.Limit, center-width/2, top+size-1, width, gauge.Symbol);
    }
}
#endif
