#if NEX_BETA
using System;

namespace Nex.Core;

public sealed partial class SeaWaves
{
    private static float TideAt(double seconds) =>
        (float)(.68 * Math.Sin(seconds * .062) + .32 * Math.Sin(seconds * .021 + 1.7));

    public float TideRate { get; private set; } = RateAt(0);
    private float _recentTide = TideAt(0);
    // Sample at fixed world seconds, including one future endpoint. One new
    // sample per second replaces two trigonometric calls per mark per vertex.
    private readonly float[] _pastTides=new float[64];
    private int _lastTideSecond=int.MinValue;

    internal float TideBefore(float age)
    {
        double t=_elapsed-age;
        if(_lastTideSecond==int.MinValue || age<0 || age>36)return TideAt(t);
        int k=(int)Math.Floor(t);
        return float.Lerp(_pastTides[k&63],_pastTides[(k+1)&63],(float)(t-k));
    }

    private static float RateAt(double seconds) =>
        (float)(.68 * .062 * Math.Cos(seconds * .062) + .32 * .021 * Math.Cos(seconds * .021 + 1.7));

    private void UpdateTide()
    {
        Tide = TideAt(_elapsed);
        TideRate = RateAt(_elapsed);
        int next=(int)_elapsed+1;
        if(next!=_lastTideSecond)
        {
            for(int i=Math.Max(next-37,_lastTideSecond+1);i<=next;i++)
                _pastTides[i&63]=TideAt(i);
            _lastTideSecond=next;
        }
        // 用过去十几秒的水位估算湿痕，镜头移开再回来仍是同一段退潮。
        _recentTide = Math.Max(Tide, Math.Max(TideAt(_elapsed - 6) - .045f,
            Math.Max(TideAt(_elapsed - 12) - .14f, TideAt(_elapsed - 18) - .30f)));
    }

    public readonly record struct Swash(float Reach, float Pulse, float Wetness, float Coverage,
        float Distance=0, float TideRange=0)
    {
        public float Immersion => Math.Clamp((Reach + .04f) * 2.35f, 0f, 1f);
    }

    // 岸距向海为正。缓滩向陆一侧留出缓冲，向海一侧退得更远。
    private static float Runup(float level) => level * (.99f - .23f * level);

    // 拍岸浪单独计时，不改变潮汐、外海波速和舰船运动。
    public const float SwashPeriod = 5.6f;
    public SurfProfile Surf
    {
        get;
        set => field=value.Period is >=3 and <=12 ? value : SurfProfile.Default;
    } = SurfProfile.Default;

    public Swash ShoreAt(float x, float y, float distance, float weight, float exposure, float wave)
    {
        float pulse = MathF.Sin((MathF.Tau / Surf.Period) * Time + 1.024f * x + .688f * y);
        // 潮滩起伏固定在世界坐标，沙嘴、凹滩错开出水。低潮处差异更明显。
        float slope = 1f + .16f * MathF.Sin(1.26f*x - .85f*y)
            + .08f * MathF.Sin(.79f*x + 2.25f*y);
        float range = exposure * slope;
        float tide = Runup(Tide) * range;
        float reach = distance + tide + (.05f + Strength * .07f) * pulse + .15f * wave;
        float damp = distance + Runup(_recentTide) * range + .09f + .06f * Strength;
        float wet = Math.Clamp((damp + .34f) * 2.55f, 0f, 1f);
        // 相邻地块共用端点。接近固定陆地或开阔水域时，平滑交还给原来的表面。
        float cover = Math.Clamp(weight * (1f + 2.2f * MathF.Abs(tide)), 0f, 1f);
        return new Swash(reach, pulse, wet, cover, distance, range);
    }
}
#endif
