#if NEX_BETA
using System;

namespace Nex.App;

// 每帧只在绘制面板前推进一次。下一次输入沿用刚刚显示的位置。
internal struct HudSlide
{
    private float _since, _from, _progress;
    private bool _opening;
    internal readonly bool Retracting => !_opening && _progress>0;

    internal void Update(bool visible,float now,int durationMs,bool motion)
    {
        // 折返以刚显示的帧为起点，沿同一条曲线反向走完剩余行程。
        if (visible!=_opening)
        {
            _opening=visible;
            _since=now;
            _from=_progress;
        }
        float target=visible ? 1 : 0;
        if (_progress==target) return;
        if (!motion || durationMs<=0 || now>=_since+MathF.Abs(target-_from)*durationMs/1000f)
        {
            _progress=target;
            return;
        }
        float travel=Math.Max(0,now-_since)*1000/durationMs;
        _progress=Math.Clamp(_from+(visible ? travel : -travel),0,1);
    }

    internal readonly float Reveal => 1-(1-_progress)*(1-_progress);

    // 仅按整像素平移，保持图标、线条和文字的像素相位。
    internal readonly float Offset(float distance,float scale)
        => (_progress==0 ? MathF.Ceiling(distance*scale) : MathF.Round(distance*scale*(1-Reveal)))/scale;

    internal float Notice(float now,float deadline,int lifetimeMs,int durationMs,bool motion)
    {
        if (now>=deadline) { this=default; return 0; }
        int edge=Math.Min(durationMs,lifetimeMs/2);
        float exit=deadline-edge*.001f;
        // 连续传来的消息只替换内容。按到期时间反推退场起点，保留原有提示时限。
        bool entering=!motion || edge==0 || now<exit;
        if (!entering && _opening) Update(false,exit,edge,motion);
        Update(entering,now,edge,motion);
        return Reveal;
    }
}
#endif
