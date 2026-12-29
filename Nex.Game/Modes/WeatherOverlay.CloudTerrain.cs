#if NEX_BETA
using System;
using Nex.Core;

namespace Nex.App;

internal sealed partial class WeatherOverlay
{
    // 和地砖使用同一投影原点。缓存按半格高对齐，镜头往返、缩放和高清块换入都不会改变地形。
    private const int ReliefPitch = 15;
    private float[] _reliefPatch = [], _reliefView = [];
    private int _reliefX, _reliefY, _reliefWidth, _reliefHeight;
    private (GameWorld World, bool[]? Cells, byte[]? Levels, WeatherLabSurface? Lab,
             RangeFlightTerrain? Ranges, int Count)? _reliefSource;
    private (float Left, float Top, float Step, int Width, int Height)? _reliefViewKey;

    internal void ClearCloudTerrain()
    {
        _reliefSource = null;
        _reliefViewKey = null;
        _reliefPatch = [];
        _reliefView = [];
    }

    // 在主线程采样。后台仅访问当前云图自有的 output，不持有地形、世界或贴图引用。
    internal void SampleCloudTerrain(float left, float top, float step, int width, int height, float[] output)
    {
        // 调用处按 CloudRelief 分档。高度来自同一个世界的完整山体，无须另行传入地图坐标表。
        var ranges = _surfaceWorld?.FlightTerrain as RangeFlightTerrain;
        if (_surfaceWorld is not { } world || (_maxLevel == 0 && ranges == null && LabSurface == null))
        {
            Array.Clear(output, 0, width*height);
            return;
        }
        var source = (world, _cells, WaterLevels ?? world.TileLevels, LabSurface, ranges, ranges?.Count ?? 0);
        var view = (left, top, step, width, height);
        int count = width*height;
        // 静止时只复制高程快照，不逐像素重复插值。线程池持有独立数组，移动时不会覆写旧任务。
        if (_reliefSource == source && _reliefViewKey == view)
        {
            Array.Copy(_reliefView,output,count);
            return;
        }
        int x0 = (int)MathF.Floor(left/ReliefPitch), y0 = (int)MathF.Floor(top/ReliefPitch);
        int x1 = (int)MathF.Ceiling((left+width*step)/ReliefPitch)+1;
        int y1 = (int)MathF.Ceiling((top+height*step)/ReliefPitch)+1;
        if (_reliefSource != source || x0 < _reliefX || y0 < _reliefY ||
            x1 > _reliefX+_reliefWidth || y1 > _reliefY+_reliefHeight)
        {
            const int margin = 16;
            _reliefX = x0-margin;
            _reliefY = y0-margin;
            _reliefWidth = x1-x0+2*margin;
            _reliefHeight = y1-y0+2*margin;
            FillCloudRelief(world, ranges);
            _reliefSource = source;
        }

        float inv = 1f/ReliefPitch;
        float startX = left - _reliefX*ReliefPitch + .5f*step;
        float startY = top - _reliefY*ReliefPitch + .5f*step;
        var grid = _reliefPatch;
        for (int y=0; y<height; y++)
        {
            float v = (startY+y*step)*inv;
            int row = (int)v*_reliefWidth;
            float fy = v-(int)v;
            for (int x=0; x<width; x++)
            {
                float u = (startX+x*step)*inv;
                int a = row+(int)u, b = a+_reliefWidth;
                float fx = u-(int)u;
                output[y*width+x] = float.Lerp(float.Lerp(grid[a],grid[a+1],fx),
                    float.Lerp(grid[b],grid[b+1],fx),fy);
            }
        }
        if (_reliefView.Length < count) _reliefView = new float[count];
        Array.Copy(output,_reliefView,count);
        _reliefViewKey = view;
    }

    private void FillCloudRelief(GameWorld world, RangeFlightTerrain? ranges)
    {
        int count = _reliefWidth*_reliefHeight;
        if (_reliefPatch.Length < count) _reliefPatch = new float[count];
        var lab = LabSurface;
        var levels = WaterLevels ?? world.TileLevels;
        for (int y=0; y<_reliefHeight; y++)
        for (int x=0; x<_reliefWidth; x++)
        {
            int px = (_reliefX+x)*ReliefPitch-30, py = (_reliefY+y)*ReliefPitch;
            float lift = 0;
            if (lab != null) lift = lab.Profile(px,py-15).X;
            else if (levels != null)
            {
                // 自前向后反投影，跨越高度跳变时取射线首次碰到的崖面。
                for (int z=_maxLevel; z>0; z--)
                {
                    float row = py/30f+.5f*z;
                    int tx = (int)MathF.Floor(row+px/60f), ty = (int)MathF.Floor(row-px/60f);
                    if ((uint)tx >= world.Width || (uint)ty >= world.Height) continue;
                    int k = ty*world.Width+tx;
                    if ((_cells == null || _cells[k]) && levels[k] >= z) { lift = z*ReliefPitch; break; }
                }
            }
            _reliefPatch[y*_reliefWidth+x] = lift;
        }
        if (ranges == null) return;
        for (int i = 0; i < ranges.Count; i++) ProjectCloudRange(ranges[i]);
    }

    // 沿投影列从前向后填充，保留遮住后坡的轮廓。地形和各座山取最高点，不重复叠加。
    private void ProjectCloudRange(MountainPlacement site)
    {
        const int size = MountainAsset.Size;
        const float center = MountainAsset.Center;
        float cx = (site.ProjectedX + 30) / ReliefPitch - _reliefX;
        float cy = (site.ProjectedY + 15) / ReliefPitch - _reliefY;
        float dx = MountainAsset.Spacing * site.ScaleX;
        float dy = MountainAsset.Spacing * .5f * site.ScaleY;
        float radius = center * dx / ReliefPitch;
        float bottom = (size - 1 - center) * dy / ReliefPitch;
        float peak = ushort.MaxValue * MountainAsset.Projection * site.ScaleY / MountainAsset.Units;
        if (cx + radius < 0 || cx - radius >= _reliefWidth || cy + bottom < 0 ||
            cy - (center * dy + peak) / ReliefPitch >= _reliefHeight) return;
        int first = Math.Max((int)MathF.Ceiling(cx - radius), 0);
        int end = Math.Min((int)MathF.Floor(cx + radius), _reliefWidth - 1);
        for (int x = first; x <= end; x++)
        {
            float u = center + (x - cx) * ReliefPitch / dx;
            if (u < 0 || u >= size - 1) continue;
            float fx = u - (int)u, lastZ = 0, lastY = (size - center) * dy;
            int row = Math.Min((int)MathF.Floor(cy + bottom), _reliefHeight - 1);
            for (int v = size - 1; v >= 0 && row >= 0; v--)
            {
                int k = v * size + (int)u;
                float z = float.Lerp(site.Asset.Projected(k), site.Asset.Projected(k+1), fx) * site.ScaleY;
                float y = (v - center) * dy - z;
                while (row >= 0 && (row - cy) * ReliefPitch >= y)
                {
                    float h = float.Lerp(z, lastZ, ((row - cy) * ReliefPitch - y) / (lastY - y));
                    int index = row * _reliefWidth + x;
                    if (h > 0) _reliefPatch[index] = MathF.Max(_reliefPatch[index], site.BaseLevel * ReliefPitch + h);
                    row--;
                }
                lastZ = z;
                lastY = y;
            }
        }
    }
}
#endif
