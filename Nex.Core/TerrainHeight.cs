namespace Nex.Core;

/// <summary>地图、寻路和投影共用的高度单位。地图中的 Level 是绝对高度。</summary>
public static class TerrainHeight
{
    public const int SlopeRise = 1;
    public const int CliffRise = 4;
    public const int SlopesPerCliff = CliffRise / SlopeRise;

    // 仅用于放置新模板。已写入地图的子格不能再加一次高差。
    public static byte CliffLevel(byte baseLevel, bool upper) =>
        checked((byte)(baseLevel + (upper ? CliffRise : 0)));
}
