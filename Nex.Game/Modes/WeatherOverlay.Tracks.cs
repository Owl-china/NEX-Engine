#if NEX_BETA
using System;
using Nex.Engine;

namespace Nex.App;

internal sealed partial class WeatherOverlay
{
    // 保存未缩放的投影坐标。纵向展开后再算步距和左右间隔，纵向移动也能留下等距脚印。
    private struct Step
    {
        public int Id;
        public float X, Y, Seen, Side;
    }

    private readonly record struct Track(float X, float Y, float Dx, float Dy, float Side, float Born);
    private readonly Step[] _steps = new Step[32];
    private readonly Track[] _tracks = new Track[640];
    private int _stepCount, _trackCount, _nextTrack;
    private float _trackClock;
    private const float TrackLife = 10f;

    private void ResetTracks()
    {
        _stepCount = _trackCount = _nextTrack = 0;
        _trackClock = 0;
    }

    // 只记录积雪上的接地印记，沿用每帧的采样上限。水坑与涉水由各自的地表检测处理。
    public void RecordSnowTrack(float x, float y, int id, bool infantry)
    {
        if (_cover < .04f || _feetCount >= _steps.Length) return;
        ++_feetCount;
        if (WaterProbe?.Invoke(x, y) != true) RecordTrack(x, y, id, infantry);
    }

    private void RecordTrack(float screenX, float screenY, int id, bool infantry)
    {
        float x = (screenX - _originX) / _zoom;
        float y = (screenY - _originY) / (_zoom * GroundSquash);
        int index = 0, oldest = 0;
        for (; index < _stepCount; ++index)
        {
            if (_steps[index].Id == id) break;
            if (_steps[index].Seen < _steps[oldest].Seen) oldest = index;
        }
        if (index == _stepCount)
        {
            if (_stepCount == _steps.Length) index = oldest;
            else _stepCount++;
            _steps[index] = new Step { Id = id, X = x, Y = y, Seen = _time, Side = 1 };
            return;
        }

        ref Step step = ref _steps[index];
        float dx = x - step.X, dy = y - step.Y;
        float distance = MathF.Sqrt(dx * dx + dy * dy);
        // 断开离开视野、传送、跨越断崖的轨迹，防止连出一条长线。
        bool gap = _time - step.Seen > .25f || distance > 26;
        step.Seen = _time;
        if (!gap)
        {
            if (distance < (infantry ? 6 : 4)) return;
            _tracks[_nextTrack] = new Track(step.X, step.Y, dx, dy, infantry ? step.Side : 0, _trackClock);
            _nextTrack = (_nextTrack + 1) % _tracks.Length;
            _trackCount = Math.Min(_trackCount + 1, _tracks.Length);
            step.Side = -step.Side;
        }
        step.X = x;
        step.Y = y;
    }

    private void DrawTracks(SpriteRenderer r, int width, int height)
    {
        if (_trackCount == 0) return;
        r.BeginLineBatch();
        for (int i = 0; i < _trackCount; ++i)
        {
            ref readonly var mark = ref _tracks[(_nextTrack + _tracks.Length - i - 1) % _tracks.Length];
            float life = 1 - (_trackClock - mark.Born) / TrackLife;
            if (life <= 0)
            {
                _trackCount = i;
                break;
            }
            float x = _originX + _zoom * mark.X, y = _originY + _zoom * mark.Y * GroundSquash;
            float margin = 36 * _zoom;
            if (x < -margin || x > width + margin || y < -margin || y > height + margin) continue;
            float length = MathF.Sqrt(mark.Dx * mark.Dx + mark.Dy * mark.Dy);
            float ux = mark.Dx / length, uy = mark.Dy / length;
            bool foot = mark.Side != 0;
            float run = (foot ? 3 : length + .3f) * _zoom;
            float alpha = _cover * MathF.Min(1, life * 1.6f) * (foot ? .55f : .38f);
            for (int side = -1; side <= 1; side += 2)
            {
                if (foot && side != mark.Side) continue;
                float offset = side * (foot ? 1.7f : 6.5f) * _zoom;
                float sx = x - uy * offset, sy = y + ux * offset * GroundSquash;
                float ex = sx + ux * run, ey = sy + uy * run * GroundSquash;
                float thickness = (foot ? 1.9f : 3.3f) * _zoom;
                r.AddLine(sx, sy + _zoom, ex, ey + _zoom, thickness, .96f, .99f, 1, alpha * .7f);
                r.AddLine(sx, sy, ex, ey, thickness, .19f, .28f, .36f, alpha);
            }
        }
        r.EndLineBatch();
    }
}
#endif
