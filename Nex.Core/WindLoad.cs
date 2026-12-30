#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using static System.MathF;

namespace Nex.Core;

// 只对风柱生效，避免改动爆炸冲量、船体浮力和舱位。
// 按实际型号取值。共享操作入口的两种矿车等单位仍可各自配置。
public static partial class WeatherEvents
{
    private static readonly Dictionary<string,float> UnitLoads = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string,float> AnimalLoads = new(StringComparer.OrdinalIgnoreCase);
    public static WindLoadTuning WindLoad { get; private set; } = new();
    public static TreeFallTuning TreeFall { get; private set; } = new();

    public static float UnitWeight(Unit u,VortexTuning rule) =>
        UnitLoads.TryGetValue(u.ProfileType,out float x) ? x :
        u.IsWildlife ? rule.AnimalWeight : u.IsVehicle || u.IsAircraft ? u.Weight : rule.InfantryWeight;

    // Old maps may still supply explicit weights by atlas. The stock roster uses infantry profiles.
    public static float AnimalWeight(string atlas,VortexTuning rule,string? profile=null) =>
        AnimalLoads.TryGetValue(atlas,out float legacy) ? legacy :
        profile!=null && UnitLoads.TryGetValue(profile,out float value) ? value : rule.AnimalWeight;

    private static void ResetWind()
    {
        UnitLoads.Clear();
        AnimalLoads.Clear();
        WindLoad=new();
        TreeFall=new();
    }

    private static void ApplyWind(Dictionary<string,Dictionary<string,string>> sections)
    {
        void ReadWeights(string group,Dictionary<string,float> table)
        {
            if (!sections.TryGetValue("Weather.Weight."+group,out var section))return;
            foreach(var (id,value) in section)
            {
                if(value.Equals("default",StringComparison.OrdinalIgnoreCase))
                    table.Remove(id);
                else if(float.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out float f) && float.IsFinite(f))
                    table[id]=Math.Clamp(f,.01f,128);
            }
        }
        ReadWeights("Infantry",UnitLoads);
        ReadWeights("Vehicle",UnitLoads);
        ReadWeights("Animal",AnimalLoads);
        if(sections.TryGetValue("Weather.WindLoad",out var w))
            WindLoad=WindLoad with
            {
                Bias=ReadNumber(w,"Bias",WindLoad.Bias,.1f,4),
                AnimalDrift=ReadNumber(w,"AnimalDrift",WindLoad.AnimalDrift,0,2),
                HeightLoss=ReadNumber(w,"HeightLoss",WindLoad.HeightLoss,0,.95f),
                ThrowLoss=ReadNumber(w,"ThrowLoss",WindLoad.ThrowLoss,0,1),
                SpinLoss=ReadNumber(w,"SpinLoss",WindLoad.SpinLoss,0,.95f)
            };
        if(sections.TryGetValue("Weather.TreeFall",out var t))
            TreeFall=TreeFall with
            {
                Gravity=ReadNumber(t,"Gravity",TreeFall.Gravity,15,1200),
                Gust=ReadNumber(t,"Gust",TreeFall.Gust,5,600),
                Bounce=ReadNumber(t,"Bounce",TreeFall.Bounce,0,.25f),
                PullAngle=ReadNumber(t,"PullAngle",TreeFall.PullAngle,0,85),
                ShrubHeight=ReadNumber(t,"ShrubHeight",TreeFall.ShrubHeight,0,96),
                TreeLoad=ReadNumber(t,"TreeLoad",TreeFall.TreeLoad,0,1),
                BrushLoad=ReadNumber(t,"BrushLoad",TreeFall.BrushLoad,0,1),
                RestSeconds=ReadNumber(t,"RestSeconds",TreeFall.RestSeconds,0,180),
                FadeSeconds=ReadNumber(t,"FadeSeconds",TreeFall.FadeSeconds,.1f,10)
            };
    }
}

public sealed record TreeFallTuning
{
    // 加速度用 1 倍视角下的像素/秒²。只影响树倒下的表现，碰撞清障仍由 StepVortexPlants 处理。
    public float Gravity { get; init; } = 206;
    public float Gust { get; init; } = 79;
    public float Bounce { get; init; } = .075f;
    public float PullAngle { get; init; } = 21;
    public float ShrubHeight { get; init; } = 38;
    public float TreeLoad { get; init; } = .26f;
    public float BrushLoad { get; init; } = .07f;
    public float RestSeconds { get; init; } = 24;
    public float FadeSeconds { get; init; } = 2;
}

public sealed record WindLoadTuning
{
    public float Bias { get; init; } = .45f;
    public float AnimalDrift { get; init; } = .68f;
    public float HeightLoss { get; init; } = .58f;
    public float ThrowLoss { get; init; } = .43f;
    public float SpinLoss { get; init; } = .39f;

    // 以重量 1 为基准。软化极轻目标的响应，同时保留 1 以下的差异。
    public float Inertia(float weight) => MotionKinematics.Inertia(weight,Bias);
}

// 地面速度累积和离开风区后的滑行共用同一积分。通行检查仍由各自的移动系统完成。
public struct VortexSlip
{
    private float _response;
    private Vector2 _speed;
    public bool Moving => _speed!=default;
    internal Vector2 Velocity => _speed;

    public Vector2 Step(VortexField field,Vector2 at,float dt,float weight,bool contact,float scale=1)
    {
        Vector2 target=default;
        if(contact && field.Profile is {} p)
        {
            _response=p.Impact.DriftSeconds*WeatherEvents.WindLoad.Inertia(weight);
            target=field.GroundFlow(at,weight)*scale;
        }
        float blend=MotionKinematics.Response(dt,_response);
        _speed=Vector2.Lerp(_speed,target,blend);
        if(_speed.LengthSquared()<.000001f)_speed=default;
        return _speed*dt;
    }
}
#endif
