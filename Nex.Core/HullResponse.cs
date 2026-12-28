#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
namespace Nex.Core;

public sealed partial class Unit
{
    // 只记录最后一次入射方位，供表现层在中弹、沉没时使用。
    public float? ImpactBearing { get; private set; }
    internal void NoteImpact(float fromX, float fromY)
    {
        if (IsVehicle && !IsAircraft && (X != fromX || Y != fromY))
            ImpactBearing = MathF.Atan2(fromY - Y, fromX - X);
    }
}

/// <summary>半长、半宽来自实际水线，质量系数由规则重量与水线面积估算。</summary>
public readonly record struct HullProfile(float Length, float Beam, float Mass)
{
    // 摇摆取样有上下限。沉没保留原始水线面积和规则重量，避免大型舰船被截成相同尺寸。
    public float WaterlineArea { get; init; }
    public float RuleWeight { get; init; }

    public static HullProfile FromDimensions(float length, float width, float weight)
    {
        var l = Math.Clamp(length * .45f, .38f, 4f);
        var b = Math.Clamp(width * .41f, .16f, 1.3f);
        return new(l, b, Math.Clamp(MathF.Sqrt(l * b * 2f + MathF.Max(0, weight) * .045f), .65f, 2.25f))
        {
            WaterlineArea=MathF.Max(0,length)*MathF.Max(0,width),
            RuleWeight=MathF.Max(0,weight)
        };
    }
}

public sealed record ShipSinking
{
    public float BaseSeconds { get; init; }=1.35f;
    public float SizeSeconds { get; init; }=1.55f;
    public float WeightSeconds { get; init; }=.45f;
    public float MinSeconds { get; init; }=2.5f;
    public float MaxSeconds { get; init; }=14f;
    public float UnderwaterOpacity { get; init; }=.86f;
    public float BedDepthScale { get; init; }=.29f;
    public bool DeepFade { get; init; }=true;
    public float DeepFadeStart { get; init; }=.44f;
    public float DeepDrop { get; init; }=5.2f;
    public float Bubbles { get; init; }=1;
    public float Ripples { get; init; }=1;
    public float Surge { get; init; }=1;

    // 水深图的数值包含岸距和海沟。换算为与舰体升沉一致的投影格高。
    public float BedDepth(float sounding) => Math.Clamp(1.48f+BedDepthScale*sounding,1.48f,4.8f);

    public ShipSinking Read(Dictionary<string,Dictionary<string,string>> sections)
    {
        if(!sections.TryGetValue("ShipSinking",out var row))return this;
        float ReadValue(string name,float fallback,float min,float max) =>
            UnitRules.TryParseFloat(row,name,out var value) && float.IsFinite(value)
                ? Math.Clamp(value,min,max) : fallback;
        float floor=ReadValue(nameof(MinSeconds),MinSeconds,.5f,60);
        return this with
        {
            BaseSeconds=ReadValue(nameof(BaseSeconds),BaseSeconds,0,30),
            SizeSeconds=ReadValue(nameof(SizeSeconds),SizeSeconds,0,10),
            WeightSeconds=ReadValue(nameof(WeightSeconds),WeightSeconds,0,10),
            MinSeconds=floor,
            MaxSeconds=MathF.Max(floor,ReadValue(nameof(MaxSeconds),MaxSeconds,.5f,60)),
            UnderwaterOpacity=ReadValue(nameof(UnderwaterOpacity),UnderwaterOpacity,0,1),
            BedDepthScale=ReadValue(nameof(BedDepthScale),BedDepthScale,0,1),
            DeepFade=row.GetValueOrDefault(nameof(DeepFade))?.Trim().ToLowerInvariant() switch
            {
                "yes" or "true" or "1"=>true, "no" or "false" or "0"=>false, _=>DeepFade
            },
            DeepFadeStart=ReadValue(nameof(DeepFadeStart),DeepFadeStart,0,.9f),
            DeepDrop=ReadValue(nameof(DeepDrop),DeepDrop,3,12),
            Bubbles=ReadValue(nameof(Bubbles),Bubbles,0,2),
            Ripples=ReadValue(nameof(Ripples),Ripples,0,2),
            Surge=ReadValue(nameof(Surge),Surge,0,2)
        };
    }

    public float Duration(HullProfile shape)
    {
        float area=shape.WaterlineArea>0 ? shape.WaterlineArea : 4*shape.Length*shape.Beam;
        float weight=shape.RuleWeight>0 ? shape.RuleWeight : shape.Mass;
        float seconds=BaseSeconds+SizeSeconds*MathF.Sqrt(area)+WeightSeconds*MathF.Sqrt(weight);
        return Math.Clamp(seconds,MinSeconds,MaxSeconds);
    }
}

/// <summary>五个船体自由度各自有速度和阻尼，游戏逻辑坐标不参与积分。</summary>
public sealed class HullResponse
{
    private readonly ShipSinking _sinking;
    public HullResponse(ShipSinking? sinking=null) => _sinking=sinking??new();
    private struct Spring
    {
        public float Value, Velocity;
        public void Follow(float target, float frequency, float dt)
        {
            Velocity += ((target - Value) * frequency * frequency - 1.48f * frequency * Velocity) * dt;
            Value += Velocity * dt;
        }
    }
    private Spring _heave, _pitch, _roll, _surge, _sway;
    private bool _ready;
    private float _heading, _damageFore, _damageSide;
    public ShipMotion Current { get; private set; }
    public ShipLoss Loss { get; private set; }
    public float Visibility => Loss.Deep ? 1-ShipLoss.Ease(_sinking.DeepFadeStart,1,Flooding) : 1;
    public float SinkingTime { get; private set; }
    public float SinkDuration { get; private set; }
    public float Flooding => SinkDuration>0 ? Math.Clamp(SinkingTime/SinkDuration,0,1) : 0;

    public ShipMotion Step(ShipMotion target, HullProfile shape, float dt, float hp, float damage,
        float bearing, bool sinking, float speed, ShipLoss loss=default)
    {
        dt = Math.Clamp(dt, 0, .1f);
        var heading = MathF.Atan2(target.Sin, target.Cos);
        if (!_ready)
        {
            _heading = heading;
            _heave.Value = target.Heave;
            _pitch.Value = target.Pitch;
            _roll.Value = target.Roll;
            _ready = true;
        }
        float yawRate = Math.Clamp(MathF.IEEERemainder(heading - _heading, MathF.Tau) / MathF.Max(dt, .001f), -2, 2);
        _heading = heading;
        if (damage > 0)
        {
            (_damageSide, _damageFore) = MathF.SinCos(bearing - heading);
            var impulse = Math.Clamp(damage * 8f, 0f, 2.4f) / shape.Mass;
            _pitch.Velocity -= _damageFore * impulse;
            _roll.Velocity -= _damageSide * impulse;
            _heave.Velocity -= .32f * impulse;
        }
        if (sinking)
        {
            if (SinkDuration==0)
            {
                SinkDuration=_sinking.Duration(shape);
                Loss=loss;
            }
            SinkingTime=MathF.Min(SinkDuration,SinkingTime+dt);
        }
        var list = Math.Clamp((.6f - hp) / .6f, 0, 1);
        var w = 11f / MathF.Sqrt(shape.Mass);
        int steps = Math.Max(1, (int)MathF.Ceiling(dt * 120));
        for (int i = 0; i < steps; i++)
        {
            var h = dt / steps;
            _heave.Follow(target.Heave - .065f * list, w, h);
            _pitch.Follow(target.Pitch - .092f * list * _damageFore, w * .87f, h);
            _roll.Follow(target.Roll - .16f * list * _damageSide + .04f * yawRate * Math.Clamp(speed, 0, 2), w * .78f, h);
            _surge.Follow(target.Surge, w * .69f, h);
            _sway.Follow(target.Sway, w * .69f, h);
        }
        float t = Flooding, smooth = t * t * (3 - 2 * t);
        // 入水后逐渐脱离浪面，接近海床时放平龙骨并保持受击侧倾。
        float follow=1-smooth;
        if (Loss.Class!=ShipClass.None)
            return Current=Loss.Apply(new(_heave.Value,_surge.Value*follow,_sway.Value*follow,
                _pitch.Value*follow,_roll.Value*follow,target.Cos,target.Sin),shape,t,_damageSide,_sinking.DeepDrop);
        float trim=Math.Clamp((t-.56f)/.44f,0,1);
        trim=trim*trim*(3-2*trim);
        Current = new(Descent(3.6f),_surge.Value*follow,_sway.Value*follow,
            _pitch.Value*follow-smooth*.88f*(1-trim)*_damageFore,
            _roll.Value*follow-smooth*1.32f*_damageSide,target.Cos,target.Sin);
        return Current;
    }

    private float Descent(float distance)
    {
        float t=Flooding;
        return float.Lerp(_heave.Value,-distance,t*t*t*(4-3*t));
    }

    // 模型原点不一定在龙骨上。用当前姿态最低点支承，触底时垂向速度归零。
    public void RestOnBed(float bedDepth,float lowest)
    {
        if (Loss.Deep) return;
        float distance=bedDepth+(float.IsFinite(lowest)?lowest:0);
        // Classified hulls already carry their own entry curve. Only change the depth of its end point.
        float z=Loss.Class==ShipClass.None ? Descent(distance)
            : Current.Heave+(ShipLoss.FreeDepth-distance)*ShipLoss.Dive(Flooding);
        Current=Current with {Heave=Flooding>=1 ? -distance : MathF.Max(-distance,z)};
    }
}
#endif
