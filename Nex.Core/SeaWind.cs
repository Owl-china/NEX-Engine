#if NEX_BETA
using System.Numerics;

namespace Nex.Core;

public sealed partial class SeaWaves
{
    /// <summary>与风浪网格共用八向权重的世界坐标风矢量。两股相反的风在换向时相互抵消。</summary>
    public Vector2 SurfaceWind
    {
        get
        {
            Vector2 sum = default;
            float total = 0;
            for (int i = 0; i < _windWeights.Length; i++)
            {
                float weight = _windWeights[i];
                if (weight == 0) continue;
                var (x, y) = WindAxes[i];
                sum += Vector2.Normalize(new Vector2(x, y)) * weight;
                total += weight;
            }
            return total > 0 ? sum * (WindActivity / total) : Vector2.Zero;
        }
    }
}
#endif
