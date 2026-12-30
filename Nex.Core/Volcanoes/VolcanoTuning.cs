#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Nex.Core;

// Per-match, immutable numeric settings. NEX Studio compiles this same file to bind its inputs.
public sealed class VolcanoTuning
{
    public const string FileName = "eruption-physics.ini";
    public readonly record struct Setting(string Section, string Key, string Label, double Default,
        double Min, double Max, bool Whole)
    {
        public string Initial => Default.ToString(CultureInfo.InvariantCulture);
    }
    public static IReadOnlyList<Setting> Settings { get; }
    public static VolcanoTuning Default { get; }

    static VolcanoTuning()
    {
        // Build metadata exactly once while reading the fallback values.
        var schema = new List<Setting>();
        Default = new(null, schema);
        Settings = schema.AsReadOnly();
    }

    internal sealed class Section(string name, Dictionary<string,string>? values, List<Setting>? schema)
    {
        internal float Number(string key, string label, double fallback, double min, double max)
        {
            schema?.Add(new(name, key, label, fallback, min, max, false));
            return values != null && values.TryGetValue(key, out string? raw) &&
                double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && double.IsFinite(n)
                ? (float)Math.Clamp(n, min, max) : (float)fallback;
        }

        internal int Integer(string key, string label, int fallback, int min, int max)
        {
            schema?.Add(new(name, key, label, fallback, min, max, true));
            return values != null && values.TryGetValue(key, out string? raw) &&
                int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n)
                ? Math.Clamp(n, min, max) : fallback;
        }
    }

    public DamageRules Damage { get; }
    public TracksRules Tracks { get; }
    public FlowRules Flow { get; }
    public RocksRules Rocks { get; }
    public SnowRules Snow { get; }
    public ShakeRules Shake { get; }

    public VolcanoTuning(Dictionary<string,Dictionary<string,string>> sections) : this(sections, null) { }

    private VolcanoTuning(Dictionary<string,Dictionary<string,string>>? sections, List<Setting>? schema)
    {
        Section Read(string name) => new(name, sections?.GetValueOrDefault(name), schema);
        Damage = new(Read("LavaDamage"));
        Tracks = new(Read("LavaTracks"));
        Flow = new(Read("LavaFlow"));
        Rocks = new(Read("VolcanicRocks"));
        Snow = new(Read("SummitSnow"));
        Shake = new(Read("ImpactShake"));
    }

    public sealed class DamageRules
    {
        public float UnitDps { get; }
        public float BuildingDps { get; }

        internal DamageRules(Section s)
        {
            UnitDps = s.Number(nameof(UnitDps), "地面单位伤害（点/秒）", 60, 0, 10000);
            BuildingDps = s.Number(nameof(BuildingDps), "建筑伤害（点/秒）", 199, 0, 10000);
        }
    }

    public sealed class TracksRules
    {
        public int PickupThreshold { get; }
        public int PickupAmount { get; }
        public int CarryLimit { get; }
        public int ReleaseThreshold { get; }
        public int ReleaseAmount { get; }
        public float DropRadius { get; }
        public float DropSeconds { get; }

        internal TracksRules(Section s)
        {
            PickupThreshold = s.Integer(nameof(PickupThreshold), "拾取深度阈值", 120, 0, 255);
            PickupAmount = s.Integer(nameof(PickupAmount), "单次拾取上限", 52, 0, 255);
            CarryLimit = s.Integer(nameof(CarryLimit), "单车携带上限", 1600, 0, 65535);
            ReleaseThreshold = s.Integer(nameof(ReleaseThreshold), "释放所需最小携带量", 16, 1, 65535);
            ReleaseAmount = s.Integer(nameof(ReleaseAmount), "单次释放上限", 70, 0, 255);
            DropRadius = s.Number(nameof(DropRadius), "滴落半径（格）", 0.125, 0.1, 1);
            DropSeconds = s.Number(nameof(DropSeconds), "拖浆灼热时间（秒）", 1.6, 0, 60);
        }
    }

    public sealed class FlowRules
    {
        public int SamplesPerTile { get; }
        public int Margin { get; }
        public float WallCost { get; }
        public float LateralCost { get; }
        public float OppositeCost { get; }
        public float WallClearance { get; }
        public float ReconnectStep { get; }
        public float ReconnectRadius { get; }
        public float ReconnectBackoff { get; }
        public float ReconnectGap { get; }
        public float PioneerSpeed { get; }
        public float PioneerMaxStep { get; }
        public float PioneerLifetime { get; }

        internal FlowRules(Section s)
        {
            SamplesPerTile = s.Integer(nameof(SamplesPerTile), "每格单轴采样数", 4, 1, 8);
            Margin = s.Integer(nameof(Margin), "绕障搜索外扩（格）", 6, 1, 12);
            WallCost = s.Number(nameof(WallCost), "贴墙附加代价", 0.65, 0, 20);
            LateralCost = s.Number(nameof(LateralCost), "偏离主轴代价（每格）", 0.12, 0, 10);
            OppositeCost = s.Number(nameof(OppositeCost), "跨向另一侧的代价", 1.75, 0, 20);
            WallClearance = s.Number(nameof(WallClearance), "绕障探测半径（格）", 0.22, 0, 0.9);
            ReconnectStep = s.Number(nameof(ReconnectStep), "重连采样间距（格）", 0.1, 0.025, 0.25);
            ReconnectRadius = s.Number(nameof(ReconnectRadius), "重连热流探测半径（格）", 0.045, 0, 0.4);
            ReconnectBackoff = s.Number(nameof(ReconnectBackoff), "重连接缝回退距离（格）", 0.08, 0, 2);
            ReconnectGap = s.Number(nameof(ReconnectGap), "重连所需剩余距离（格）", 0.15, 0, 2);
            PioneerSpeed = s.Number(nameof(PioneerSpeed), "先锋基础速度（格/秒）", 3.6, 0.1, 16);
            PioneerMaxStep = s.Number(nameof(PioneerMaxStep), "先锋单步上限（格）", 0.071, 0.02, 0.125);
            PioneerLifetime = s.Number(nameof(PioneerLifetime), "先锋时间上限（秒）", 11.5, 0.5, 120);
        }
    }

    public sealed class RocksRules
    {
        public float Gravity { get; }
        public float DragFactor { get; }
        public float FragmentDrag { get; }
        public int MaxBounces { get; }
        public float MinBounceSpeed { get; }
        public float HorizontalRetention { get; }
        public float VerticalRetention { get; }
        public float DamageBase { get; }
        public float DamagePerRadius { get; }
        public float BlastRadius { get; }
        public float BlastRadiusScale { get; }
        public int FragmentsPerImpact { get; }

        internal RocksRules(Section s)
        {
            Gravity = s.Number(nameof(Gravity), "飞石重力（像素/秒²）", 660, 100, 2400);
            DragFactor = s.Number(nameof(DragFactor), "主飞石阻力系数", 1.8, 0, 50);
            FragmentDrag = s.Number(nameof(FragmentDrag), "撞击碎片水平阻力（每秒）", 0.45, 0, 10);
            MaxBounces = s.Integer(nameof(MaxBounces), "碎片反弹次数上限", 1, 0, 8);
            MinBounceSpeed = s.Number(nameof(MinBounceSpeed), "反弹所需竖直速度（像素/秒）", 55, 0, 2000);
            HorizontalRetention = s.Number(nameof(HorizontalRetention), "反弹水平速度保留比例", 0.54, 0, 1);
            VerticalRetention = s.Number(nameof(VerticalRetention), "反弹竖直速度保留比例", 0.31, 0, 1);
            DamageBase = s.Number(nameof(DamageBase), "中心基础伤害（点）", 86, 0, 10000);
            DamagePerRadius = s.Number(nameof(DamagePerRadius), "半径附加伤害（点/像素）", 3, 0, 500);
            BlastRadius = s.Number(nameof(BlastRadius), "撞击基础范围（像素）", 64, 1, 512);
            BlastRadiusScale = s.Number(nameof(BlastRadiusScale), "撞击范围半径系数", 2.6, 0, 20);
            FragmentsPerImpact = s.Integer(nameof(FragmentsPerImpact), "单次撞击碎片数", 9, 0, 48);
        }

        // As resistance approaches zero the exponential loses precision. Use its series near zero.
        public static float HorizontalTravel(float drag, float time)
        {
            float x = drag * time;
            return x < .0001f ? time * (1 - .5f * x) : (1 - MathF.Exp(-x)) / drag;
        }

        public (float Span, float Drag, float Scale, float Vertical) Launch(float radius, float height, float span, float margin)
        {
            float half = Gravity * .5f;
            span = MathF.Max(span, MathF.Sqrt(MathF.Max(0, height) / half) + margin);
            float drag = DragFactor / radius;
            float scale = drag * span < .0001f ? 1 / HorizontalTravel(drag, span) : drag / (1 - MathF.Exp(-drag * span));
            return (span, drag, scale, half * span - height / span);
        }

        public float Blast(float radius) => BlastRadius + BlastRadiusScale * radius;
        public float Damage(float radius, float falloff) => (DamageBase + DamagePerRadius * radius) * falloff;
    }

    public sealed class SnowRules
    {
        public float InitialDesert { get; }
        public float InitialTemperate { get; }
        public float InitialSnow { get; }
        public float LightSnowRate { get; }
        public float SnowRate { get; }
        public float HeavySnowRate { get; }
        public float BlizzardRate { get; }
        public float LightSnowLimit { get; }
        public float SnowLimit { get; }
        public float HeavySnowLimit { get; }
        public float BlizzardLimit { get; }
        public float DesertRateScale { get; }
        public float DesertMelt { get; }
        public float TemperateMelt { get; }
        public float SnowMelt { get; }
        public float HeatMelt { get; }

        internal SnowRules(Section s)
        {
            InitialDesert = s.Number(nameof(InitialDesert), "沙漠初始积雪（档）", 0, 0, 3);
            InitialTemperate = s.Number(nameof(InitialTemperate), "常温初始积雪（档）", 0, 0, 3);
            InitialSnow = s.Number(nameof(InitialSnow), "雪地初始积雪（档）", 2, 0, 3);
            LightSnowRate = s.Number(nameof(LightSnowRate), "小雪积累速度（档/秒）", 0.029, 0, 1);
            SnowRate = s.Number(nameof(SnowRate), "中雪积累速度（档/秒）", 0.063, 0, 1);
            HeavySnowRate = s.Number(nameof(HeavySnowRate), "大雪积累速度（档/秒）", 0.118, 0, 1);
            BlizzardRate = s.Number(nameof(BlizzardRate), "暴雪积累速度（档/秒）", 0.19, 0, 1);
            LightSnowLimit = s.Number(nameof(LightSnowLimit), "小雪积雪上限（档）", 1.05, 0, 3);
            SnowLimit = s.Number(nameof(SnowLimit), "中雪积雪上限（档）", 2.05, 0, 3);
            HeavySnowLimit = s.Number(nameof(HeavySnowLimit), "大雪积雪上限（档）", 2.85, 0, 3);
            BlizzardLimit = s.Number(nameof(BlizzardLimit), "暴雪积雪上限（档）", 3, 0, 3);
            DesertRateScale = s.Number(nameof(DesertRateScale), "沙漠积雪速度倍率", 0.72, 0, 4);
            DesertMelt = s.Number(nameof(DesertMelt), "沙漠融雪速度（档/秒）", 0.018, 0, 1);
            TemperateMelt = s.Number(nameof(TemperateMelt), "常温融雪速度（档/秒）", 0.018, 0, 1);
            SnowMelt = s.Number(nameof(SnowMelt), "雪地融雪速度（档/秒）", 0.007, 0, 1);
            HeatMelt = s.Number(nameof(HeatMelt), "高温融雪速度（档/秒）", 0.085, 0, 1);
        }

        public float Initial(int zone) => zone switch { 0 => InitialDesert, 1 => InitialTemperate, _ => InitialSnow };
        public float Melt(int zone) => zone switch { 0 => DesertMelt, 1 => TemperateMelt, _ => SnowMelt };
    }

    public sealed class ShakeRules
    {
        public int MaxPulses { get; }
        public float RockStrength { get; }
        public float RockSeconds { get; }
        public float RockHz { get; }
        public float RockRange { get; }
        public float FragmentStrength { get; }
        public float FragmentSeconds { get; }
        public float FragmentHz { get; }
        public float FragmentRange { get; }

        internal ShakeRules(Section s)
        {
            MaxPulses = s.Integer(nameof(MaxPulses), "同时震动上限", 64, 0, 256);
            RockStrength = s.Number(nameof(RockStrength), "飞石震动强度系数", 0.24, 0, 4);
            RockSeconds = s.Number(nameof(RockSeconds), "飞石震动时长（秒）", 0.34, 0, 10);
            RockHz = s.Number(nameof(RockHz), "飞石震动频率（Hz）", 10, 0.1, 60);
            RockRange = s.Number(nameof(RockRange), "飞石震动范围（像素）", 1230, 0, 10000);
            FragmentStrength = s.Number(nameof(FragmentStrength), "碎片震动强度系数", 0.23, 0, 4);
            FragmentSeconds = s.Number(nameof(FragmentSeconds), "碎片震动时长（秒）", 0.16, 0, 10);
            FragmentHz = s.Number(nameof(FragmentHz), "碎片震动频率（Hz）", 11, 0.1, 60);
            FragmentRange = s.Number(nameof(FragmentRange), "碎片震动范围（像素）", 930, 0, 10000);
        }
    }
}
#endif
