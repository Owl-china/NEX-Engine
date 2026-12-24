#if NEX_BETA
using System;
using Nex.Engine;

namespace Nex.App;

internal sealed partial class WeatherOverlay
{
    private static float Smooth(float t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    private void DrawLightning(SpriteRenderer r, int height)
    {
        for (int i = 0; i < _boltCount; i++)
        {
            var b = _bolts[i];
            if (b.Age < 0 || b.Age >= b.Travel + b.Tail) continue;
            float sx = ScreenX(b.X[^1]), sy = ScreenY(b.Y[^1]);
            float range = 540 * _zoom;
            if (sx < -range || sx > _viewWidth + range || sy < -range ||
                ScreenY(b.Y[0]) > height + range) continue;
            float t = MathF.Min(1, b.Age / b.Travel);
            float head = t * (.58f + .42f*t) * (BoltPoints-1);
            float after = MathF.Max(0, b.Age-b.Travel);
            float fade = 1-Smooth(after/b.Tail);
            // 先导通道偏暗，接地的回击瞬间变亮，残光逐渐消散。
            float power = b.Brightness * (t < 1 ? .42f + .28f*t : fade * (.41f + .59f*MathF.Exp(-after*17)));
            r.FillGlow(ScreenX(b.X[0]),ScreenY(b.Y[0]),range,300*_zoom,.63f,.73f,1,.23f*power);
            if (t >= 1)
                r.FillGlow(sx, sy, 230*_zoom,140*_zoom,.52f,.71f,1,.52f*power);
            else
            {
                int k = Math.Min((int)head, BoltPoints-2);
                float x = b.X[k] + (b.X[k+1]-b.X[k])*(head-k);
                float y = b.Y[k] + (b.Y[k+1]-b.Y[k])*(head-k);
                r.FillGlow(ScreenX(x),ScreenY(y),27*DetailScale,36*DetailScale,.62f,.78f,1,.52f*b.Brightness);
            }
            r.BeginLineBatch();
            DrawChannel(r,b.X,b.Y,head,power,false);
            if (head > b.Root)
                DrawChannel(r,b.BranchX,b.BranchY,(head-b.Root)*.94f,power*.78f,true);
            r.EndLineBatch();
        }
    }

    // 末段也按帧内进度截取，分叉要等主干经过分岔点才开始生长。
    private void DrawChannel(SpriteRenderer r,float[] x,float[] y,float head,float power,bool fork)
    {
        for (int k=0; k<x.Length-1 && k<head; ++k)
        {
            float f = MathF.Min(1, head-k);
            float ex=x[k]+f*(x[k+1]-x[k]), ey=y[k]+f*(y[k+1]-y[k]);
            float a=power*(fork ? 1-k/(float)x.Length : 1);
            r.AddLine(ScreenX(x[k]),ScreenY(y[k]),ScreenX(ex),ScreenY(ey),fork ? 4 : 10,.34f,.52f,1,.20f*a);
            r.AddLine(ScreenX(x[k]),ScreenY(y[k]),ScreenX(ex),ScreenY(ey),fork ? 1.25f : 2.45f,.87f,.94f,1,a);
        }
    }

    private readonly float[,] _ribbons = new float[MaxAuroraArcs,ArcSegments];
    private float _pulseTime, _pulseWait, _pulseDuration = 1;
    private int _pulseBand;
    private bool _reversePulse;

    private void UpdateCurtainPulse(float dt)
    {
        if (_activeAuroraArcs == 0)
        {
            _pulseTime = _pulseWait = 0;
            return;
        }
        _pulseTime += dt;
        _pulseWait -= dt;
        if (_pulseWait > 0) return;
        _pulseBand = _magneticRandom.Next(_activeAuroraArcs);
        _reversePulse = _magneticRandom.Next(2) == 1;
        _pulseTime = 0;
        _pulseDuration = .72f + .44f*_magneticRandom.NextSingle();
        _pulseWait = _pulseDuration + .54f + 1.6f*_magneticRandom.NextSingle();
        PulseVersion++;
    }

    private float PulseFront(int band)
    {
        int delta = (band - _pulseBand + MaxAuroraArcs) % MaxAuroraArcs;
        float t = (_pulseTime - delta*.115f) / _pulseDuration;
        return _reversePulse ? 1.06f-1.36f*t : -.06f+1.36f*t;
    }

    private void DrawCurtainCurrent(SpriteRenderer r,float width,float sky,float intensity)
    {
        float scale = sky / 300f;
        r.BeginLineBatch();
        for (int i=0;i<_activeAuroraArcs;i++)
        {
            float front = PulseFront(i);
            if (front < -.35f || front > 1.35f) continue;
            float gain = intensity * (i == _pulseBand ? 1 : .58f);
            float lastX=0, lastY=0;
            for (int k=0;k<ArcSegments;k+=3)
            {
                float u=k/(float)ArcSegments, x=width*u;
                float d=(_reversePulse ? u-front : front-u);
                float jitter = MathF.Sin(k*1.73f+k*k*.032f+_pulseTime*29+i*4.6f);
                float y = _ribbons[i,k]+scale*(jitter*4.6f+3*MathF.Sin(k*.19f+_pulseTime*16));
                if(k>0 && d>-.018f && d<.32f)
                {
                    float a=gain*(1-y/sky)*Smooth((d+.018f)/.026f)*(1-Smooth(d/.32f))*Smooth(MathF.Min(u,1-u)*8);
                    r.AddLine(lastX,lastY,x,y,13,.20f,.56f,1,.19f*a);
                    r.AddLine(lastX,lastY,x,y,4,.34f,.75f,1,.52f*a);
                    r.AddLine(lastX,lastY,x,y,1.45f,.85f,1,1,a);
                    if(k%27==0)
                    {
                        float h=scale*(10+13*MathF.Abs(jitter));
                        r.AddLine(x,y,x+6*jitter,y-h,1.2f,.54f,.94f,1,.74f*a);
                        r.AddLine(x+6*jitter,y-h,x-4*jitter,y-h*1.45f,1,.55f,.63f,1,.54f*a);
                    }
                }
                lastX=x;lastY=y;
            }
        }
        r.EndLineBatch();
    }
}
#endif
