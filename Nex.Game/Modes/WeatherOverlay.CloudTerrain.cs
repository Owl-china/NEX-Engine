#if NEX_BETA
using System;
using Nex.Core;

namespace Nex.App;

internal sealed partial class WeatherOverlay
{
    // 和地砖使用同一投影原点。缓存按半格高对齐，镜头往返、缩放和高清块换入都不会改变地形。
    private const int ReliefPitch = 15;
    private Func<int, byte[]>? _cloudRanges;
    private float[] _reliefPatch = [], _reliefView = [];
    private int _reliefX, _reliefY, _reliefWidth, _reliefHeight;
    private (GameWorld World, bool[]? Cells, byte[]? Levels, WeatherLabSurface? Lab)? _reliefSource;
    private (float Left, float Top, float Step, int Width, int Height)? _reliefViewKey;

    internal void SetCloudRanges(Func<int, byte[]>? source)
    {
        _cloudRanges = source;
        _reliefSource = null;
        _reliefViewKey = null;
        _reliefPatch = [];
        _reliefView = [];
    }

    // 在主线程采样。后台仅访问当前云图自有的 output，不持有地形、世界或贴图引用。
    internal void SampleCloudTerrain(float left, float top, float step, int width, int height, float[] output)
    {
        if (_surfaceWorld is not { } world || (_maxLevel == 0 && _cloudRanges == null && LabSurface == null))
        {
            Array.Clear(output, 0, width*height);
            return;
        }
        var source = (world, _cells, WaterLevels ?? world.TileLevels, LabSurface);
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
            FillCloudRelief(world);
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

    private void FillCloudRelief(GameWorld world)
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
        if (_cloudRanges == null) return;
        for (int i=0; i<LabRanges.Count; i++)
        {
            var (x,y) = LabRanges.Center(i);
            int cx = 2*(x-y+1)-_reliefX, cy = x+y+1-world.LevelAt(x,y)-_reliefY;
            ProjectCloudRange(i,cx,cy);
        }
    }

    // 山体与火山的原始 DEM 和 RangeFlightTerrain 共用。沿投影列从前向后填充，
    // 陡峭山脊挡住的背坡不会再覆盖前坡。所有距离都以未缩放的投影像素计。
    private void ProjectCloudRange(int site, int cx, int cy)
    {
        const int size = 256;
        const float spacing = 8.125f, center = size*.5f-.4f, scale = .8660254f/64;
        int radius = (int)MathF.Ceiling(size*spacing/(2*ReliefPitch));
        int bottom = (int)MathF.Floor((size-1-center)*spacing/(2*ReliefPitch));
        if (cx+radius < 0 || cx-radius >= _reliefWidth || cy+bottom < 0 ||
            cy-bottom-1-ushort.MaxValue*scale/ReliefPitch >= _reliefHeight) return;
        var dem = _cloudRanges!(site);
        if (dem.Length < size*size*2) return;
        for (int x=Math.Max(cx-radius,0); x<=Math.Min(cx+radius,_reliefWidth-1); x++)
        {
            float u = center+(x-cx)*ReliefPitch/spacing;
            if (u < 0 || u >= size-1) continue;
            float fx = u-(int)u, lastZ = 0, lastY = (bottom+1)*ReliefPitch;
            int row = Math.Min(bottom,_reliefHeight-1-cy);
            for (int v=size-1; v>=0 && cy+row>=0; v--)
            {
                int k = 2*(v*size+(int)u);
                float z = scale*float.Lerp(dem[k]+256*dem[k+1],dem[k+2]+256*dem[k+3],fx);
                float y = (v-center)*spacing*.5f-z;
                while (cy+row >= 0 && row*ReliefPitch >= y)
                {
                    float h = float.Lerp(z,lastZ,(row*ReliefPitch-y)/(lastY-y));
                    _reliefPatch[(cy+row)*_reliefWidth+x] += h;
                    row--;
                }
                lastZ = z;
                lastY = y;
            }
        }
    }
}
#endif
