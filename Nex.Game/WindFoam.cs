#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;

namespace Nex.App;

internal sealed partial class OceanMesh
{
    // 海面压力与余沫在同一周期格上合成。所有线程只读上一帧的有效顶点。
    internal readonly struct FoamTransport
    {
        private readonly int _step, _offsetX, _offsetY;
        private readonly float _u, _v, _inverse, _survival;

        internal FoamTransport(int previousResolution, float dt, Vector2 velocity, float rough)
        {
            // 长时间离开水面后，历史泡沫已低于一个透明度量级。
            if (previousResolution <= 0 || !(dt >= 0 && dt < 6)) return;
            _step = Steps / previousResolution;
            _inverse = 1f / _step;
            var back = -dt * velocity;
            _offsetX = (int)MathF.Floor(back.X);
            _offsetY = (int)MathF.Floor(back.Y);
            _u = back.X - _offsetX;
            _v = back.Y - _offsetY;
            _survival = MathF.Exp(-dt * float.Lerp(1.6f, 1.04f, rough));
        }

        internal float Sample(float[] previous, int x, int y)
        {
            if (_survival == 0) return 0;
            // 4/8/16 细分的步长均为二的幂。先对齐上帧格点，再处理负坐标与跨周期回绕。
            x += _offsetX;
            y += _offsetY;
            int i = x & -_step, j = y & -_step;
            float u = (x - i + _u) * _inverse, v = (y - j + _v) * _inverse;
            float a = float.Lerp(previous[SeaWaves.Index(i,j)], previous[SeaWaves.Index(i+_step,j)], u);
            float b = float.Lerp(previous[SeaWaves.Index(i,j+_step)], previous[SeaWaves.Index(i+_step,j+_step)], u);
            return float.Lerp(a,b,v) * _survival;
        }
    }
}
#endif
