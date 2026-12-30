#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Engine;

namespace Nex.App;

public static partial class RainPools
{
    // 用平面距离采样脚步，摄像机平移、缩放、低帧率不会额外触发水花。
    public struct Stride
    {
        private float _x, _y, _seen, _last;
        private int _side;
        public readonly float Seen => _seen;
        public bool Advance(float x, float y, float now, bool foot, out float ux, out float uy,
            out int side, out float strength, float step=0, float fullSpeed=0,
            float maxGap=.25f, float maxJump=26)
        {
            float dx = x-_x, dy = y-_y;
            float distance = MathF.Sqrt(dx*dx+dy*dy);
            ux = uy = strength = side = 0;
            if (_side == 0 || now-_seen > maxGap || distance > maxJump)
            {
                _side = 1;
                _seen = _last = now;
                _x = x; _y = y;
                return false;
            }
            _seen = now;
            if (distance < (step > 0 ? step : foot ? 7f : 5f)) return false;
            ux = dx/distance; uy = dy/distance;
            strength = Math.Clamp(distance / Math.Max(.025f,now-_last) / (fullSpeed > 0 ? fullSpeed : foot ? 65 : 135), .32f,1);
            side = foot ? _side : 0;
            _side = -_side;
            _last = now;
            _x = x; _y = y;
            return true;
        }
    }

    // 水面和泥边共用图集。只有越过水线的像素才参与碰撞。
    public static bool InWater(ReadOnlySpan<byte> mask, int width, int height, int columns,
        int shape, float u, float v)
    {
        if (u < 0 || u >= 1 || v < 0 || v >= 1) return false;
        int x = shape%columns*width + (int)(u*width);
        int y = shape/columns*height + (int)(v*height);
        return mask[y*width*columns+x] >= 128;
    }
}

internal sealed partial class WeatherOverlay
{
    private enum Touch { Drop, Boot, Wheel }
    private readonly record struct Patch(PoolSite Site, float Radius, float Opacity) : IHitRegion
    {
        public (float Left, float Top, float Right, float Bottom) Bounds =>
            (Site.X - Radius, Site.Y - Radius * GroundSquash, Site.X + Radius, Site.Y + Radius * GroundSquash);
        public bool Hit(float x, float y) => !(Opacity < .14f) && Contains(x,y);

        public bool Contains(float x, float y)
        {
            float dx = x-Site.X, dy = (y-Site.Y)/GroundSquash;
            return MathF.Abs(dx) < Radius && MathF.Abs(dy) < Radius &&
                RainPools.InWater(PoolPixels.Value.Result.Mask,PoolW,PoolH,PoolCols,Site.Shape,
                    .5f+.5f*dx/Radius, .5f+.5f*dy/Radius);
        }
    }

    private readonly record struct Disturbance(PoolSite Site, Touch Kind, float X, float Y,
        float Born, float Ux, float Uy, float Side, float Power, float Seed);
    private readonly OrderedRegions<Patch> _visiblePools = new();
    private readonly Dictionary<int,RainPools.Stride> _strides = new();
    private readonly List<Disturbance> _waves = new(384);
    private readonly Random _poolRandom = new(1781);
    private float _lastPoolClock, _nextStrideCleanup;
    private int _dropCount;

    private void ResetPoolContacts()
    {
        _visiblePools.Clear();
        _waves.Clear();
        _strides.Clear();
        _dropCount = 0;
        _lastPoolClock = _poolClock;
    }

    private Patch CurrentPatch(PoolSite site)
    {
        float f = Math.Max(0,(_poolLevel-site.Threshold)/(1-site.Threshold));
        return new(site,site.Size*MathF.Sqrt(f),Smooth(f*8)*(1-_cover));
    }

    private bool FindPatch(float x, float y, out Patch patch) =>
        _visiblePools.TryFind(x, y, out patch);

    private void Disturb(Patch p, Touch kind, float x, float y, float power,
        float ux = 0, float uy = 0, float side = 0)
    {
        // 雨滴不能挤占步兵与载具的水花预算。
        if (_waves.Count >= 384) return;
        if (kind == Touch.Drop)
        {
            if (_dropCount >= 200) return;
            _dropCount++;
        }
        _waves.Add(new(p.Site,kind,x,y,_time,ux,uy,side,power,_poolRandom.NextSingle()));
    }

    // 雨丝在独立的气象坐标系中运动，先转为地表投影，再按落点检测水面。
    private bool HitPool(float fieldX, float fieldY)
    {
        if (_visiblePools.Count == 0) return false;
        float x = _fieldLeft + fieldX*_fieldUnit, y = _fieldTop + fieldY*_fieldUnit;
        if (ScreenX(x) < 0 || ScreenX(x) >= _viewWidth || ScreenY(y) < 0 || ScreenY(y) >= _viewHeight ||
            !FindPatch(x,y,out var patch)) return false;
        Disturb(patch,Touch.Drop,x,y,.48f+.52f*_rainPower);
        return true;
    }

    // 补足比屏幕雨丝更细的雨点。水面越大、雨势越强，单位时间落点越密。
    private void FineRain(Patch p)
    {
        if (_rainPower < .02f || p.Radius < 9 || p.Opacity < .14f) return;
        float rate = Math.Clamp(p.Radius*p.Radius/1600f,.22f,3.6f);
        float seed = p.Site.Phase * 19;
        if (MathF.Floor(_poolClock*rate+seed) == MathF.Floor(_lastPoolClock*rate+seed)) return;
        for (int i = 0; i < 5; i++)
        {
            float x = p.Site.X + (_poolRandom.NextSingle()-.5f)*1.44f*p.Radius;
            float y = p.Site.Y + (_poolRandom.NextSingle()-.5f)*.72f*p.Radius;
            if (!p.Contains(x,y)) continue;
            Disturb(p,Touch.Drop,x,y,.22f+.45f*_rainPower);
            break;
        }
    }

    public void PoolContact(float screenX, float screenY, int id, bool foot)
    {
        if (_visiblePools.Count == 0) return;
        float x = (screenX-_originX)/_zoom, y = (screenY-_originY)/(_zoom*GroundSquash);
        _strides.TryGetValue(id,out var stride);
        bool moved = stride.Advance(x,y,_time,foot,out float ux,out float uy,out int side,out float power);
        _strides[id] = stride;
        if (!moved) return;

        // 两侧履带分别判断，只有一侧压到积水时，只向那一侧溅水。
        for (int s = -1; s <= 1; s+=2)
        {
            if (foot && s != side) continue;
            float offset = s*(foot ? 1.7f : 10.5f);
            float px = x-uy*offset, py = (y+ux*offset)*GroundSquash;
            if (FindPatch(px,py,out var p))
                Disturb(p,foot ? Touch.Boot : Touch.Wheel,px,py,power,ux,uy,s);
        }
    }

    private void DrawPoolWaves(SpriteRenderer r)
    {
        _lastPoolClock = _poolClock;
        if (_time >= _nextStrideCleanup)
        {
            _nextStrideCleanup = _time+1;
            foreach (var entry in _strides)
                if (_time-entry.Value.Seen > .25f) _strides.Remove(entry.Key);
        }
        if (_waves.Count == 0) return;
        r.BeginLineBatch();
        for (int i = _waves.Count-1; i >= 0; i--)
        {
            var w = _waves[i];
            float age = _time-w.Born;
            float t = age/(w.Kind == Touch.Drop ? .52f : w.Kind == Touch.Boot ? .58f : .72f);
            var p = CurrentPatch(w.Site);
            if (t >= 1 || p.Opacity < .05f || !p.Contains(w.X,w.Y))
            {
                if (w.Kind == Touch.Drop) _dropCount--;
                _waves[i] = _waves[^1];
                _waves.RemoveAt(_waves.Count-1);
                continue;
            }
            float reach = w.Kind switch { Touch.Drop => 5+5*w.Power, Touch.Boot => 10+5*w.Power, _ => 14+10*w.Power };
            float radius = Math.Min(p.Radius*.52f,reach);
            float alpha = p.Opacity*(.46f+.54f*w.Power)*(w.Kind == Touch.Drop ? .47f : .69f);
            WaveRing(r,p,w,radius,t,alpha);
            if (t > .24f && w.Kind != Touch.Wheel)
                WaveRing(r,p,w,radius*.78f,(t-.24f)/.76f,alpha*.55f);
            if (w.Kind == Touch.Drop && age < .14f)
                Spray(r,w,age/.14f,alpha);
            if (w.Kind == Touch.Wheel && w.Side*w.Ux < -.18f && age < .36f)
                Spray(r,w,age/.36f,alpha);
        }
        r.EndLineBatch();
    }

    private void WaveRing(SpriteRenderer r, Patch p, Disturbance w, float reach, float t, float alpha)
    {
        float radius = reach*t*(1.65f-.65f*t);
        float a = alpha*(1-t);
        float thickness = Math.Clamp(_zoom*.86f,.7f,2);
        float x = w.X+radius, y = w.Y;
        bool inside = p.Contains(x,y);
        for (int i = 1; i <= RingSegments; i++)
        {
            var (dx,dy) = Ring[i];
            float nx = w.X+dx*radius, ny = w.Y+dy*radius*GroundSquash;
            bool next = p.Contains(nx,ny);
            // 履带向外排水，保留两侧向后张开的弧段。波纹到泥岸即止。
            float outward = w.Side*(dy*w.Ux-dx*w.Uy);
            if (inside && next && (w.Kind != Touch.Wheel || outward > .18f))
            {
                float sx = ScreenX(x), sy = ScreenY(y), ex = ScreenX(nx), ey = ScreenY(ny);
                r.AddLine(sx,sy+thickness,ex,ey+thickness,thickness,.07f,.12f,.15f,a*.72f);
                r.AddLine(sx,sy,ex,ey,thickness,.69f,.79f,.84f,a);
            }
            x = nx; y = ny; inside = next;
        }
    }

    // 水环留在地表，飞散水珠在单位绘制之后、战争迷雾之前叠加。
    public void DrawUnitSpray(SpriteRenderer r)
    {
        if (_waves.Count == 0) return;
        r.BeginLineBatch();
        foreach (var w in _waves)
        {
            if (w.Kind == Touch.Drop || (w.Kind == Touch.Wheel && w.Side*w.Ux < -.18f)) continue;
            float t = (_time-w.Born)/(w.Kind == Touch.Boot ? .25f : .36f);
            if (t < 1) Spray(r,w,t,CurrentPatch(w.Site).Opacity*(.64f+.26f*w.Power));
        }
        r.EndLineBatch();
    }

    private void Spray(SpriteRenderer r, Disturbance w, float t, float opacity)
    {
        bool wheel = w.Kind == Touch.Wheel, rain = w.Kind == Touch.Drop;
        float scale = (.54f+.46f*w.Power)*_zoom;
        float x = ScreenX(w.X), y = ScreenY(w.Y);
        int count = rain ? 2 : wheel ? 8 : 5;
        for (int i = 0; i < count; i++)
        {
            float f = Frac(i*.618034f+w.Seed);
            float h = (rain ? 3 : wheel ? 9 : 6)*(.54f+.66f*f)*scale;
            float angle = (i+1)*2.4f+w.Seed*6.28f;
            float dx = MathF.Cos(angle), dy = MathF.Sin(angle);
            if (wheel)
            {
                float back = .45f+.55f*dx;
                dx = -w.Uy*w.Side*(1+.45f*dy)-w.Ux*back;
                dy = w.Ux*w.Side*(1+.45f*dy)-w.Uy*back;
            }
            float travel = (rain ? 4 : wheel ? 21 : 9)*(.65f+.55f*f)*scale;
            float vx = dx*travel, vy = dy*travel*GroundSquash;
            float px = x+vx*t, py = y+vy*t-4*h*t*(1-t);
            float tail = .045f;
            r.AddLine(px,py,px-vx*tail,py-(vy-4*h*(1-2*t))*tail,
                Math.Clamp(.98f*scale,.75f,2.1f),.72f,.83f,.86f,opacity*(1-t*t));
        }
    }
}
#endif
