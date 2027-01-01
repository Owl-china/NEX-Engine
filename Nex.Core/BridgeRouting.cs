#if NEX_BETA
using System;

namespace Nex.Core;

public sealed partial class GameWorld
{
    // These profiles always follow the terrain below a crossing.
    internal static bool UsesUnderpass(MarineAccess access) =>
        access is MarineAccess.Hover or MarineAccess.Amphibious or MarineAccess.Ship or MarineAccess.LargeShip;

    public static bool UsesUnderpass(Unit u) => UsesUnderpass(AccessOf(u));

    public bool OnBridge(Unit unit) => OnBridge(unit, unit.X, unit.Y);

    public bool OnBridge(Unit unit, float x, float y) =>
        BridgeVersion != 0 && !unit.IsLoaded && !unit.IsAircraft && !unit.FreeOfGroundCells &&
        BridgeAt((int)MathF.Floor(x), (int)MathF.Floor(y)) is { Intact: true } span && !OnLowerSurface(unit,span);

    // Both ends are portals. Requiring the other endpoint to be within
    // the road width also rejects diagonals entering through a corner.
    private static bool AtEnd(BridgeSpan span, int x, int y) =>
        span.AlongX
            ? (uint)(y - span.Y) < span.Width && (x == span.X - 1 || x == span.X + span.Cells)
            : (uint)(x - span.X) < span.Width && (y == span.Y - 1 || y == span.Y + span.Cells);

    private bool DeckStep(int x, int y, int nx, int ny)
    {
        var a = BridgeAt(x, y);
        var b = BridgeAt(nx, ny);
        if (a != null && (!a.Intact || a != b && !AtEnd(a, nx, ny))) return false;
        if (b != null && (!b.Intact || a != b && !AtEnd(b, x, y))) return false;
        return TileLevels == null || Math.Abs((a?.Level ?? LevelAt(x, y)) -
            (b?.Level ?? LevelAt(nx, ny))) <= TerrainHeight.SlopeRise;
    }

    // Used by A*, line-of-sight shortcuts, final parking and displacement.
    // A dry deck bypasses only seabed restrictions, never a live structure.
    internal bool SurfaceCell(int x, int y, bool crush, bool hover, bool naval, MarineAccess access)
    {
        if (Sea == null || Sea.KindAt(x, y) == WaterKind.None)
            return IsPassable(x, y, crush, hover, naval);
        if (!IsPassable(x, y, crush, hover || access == MarineAccess.Amphibious, naval)) return false;
        if (BridgeVersion != 0 && !UsesUnderpass(access) && BridgeAt(x, y) is { Intact: true }) return true;
        return Sea.Speed(x, y, access) > 0;
    }

}
#endif
