#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public enum SplashTier { Bullet, Autocannon, Shell, Heavy, Bomb }

/// <summary>落水的视觉参数与伤害解耦。弹药用发射时的属性，水陆判断用最后一次修正的落点。</summary>
public readonly record struct WaterImpact(SplashTier Tier, int Variant)
{
    public const string DepthBlast="NexDepthBlast", ShellBlast="NexShellSplash",
        HeavyBlast="NexHeavySplash", BombBlast="NexBombSplash";

    private static bool DepthCharge(string weapon,string projectile) =>
        projectile.Equals("DepthCharge",StringComparison.OrdinalIgnoreCase) ||
        weapon.Equals("ASWBomb",StringComparison.OrdinalIgnoreCase);

    private static bool Torpedo(string weapon,string projectile) =>
        projectile.Contains("torpedo",StringComparison.OrdinalIgnoreCase) ||
        weapon.Contains("torpedo",StringComparison.OrdinalIgnoreCase);

    // The hull sprite can replace the plume. A torpedo still detonates below it.
    public static string? Blast(Shell shot,SplashTier tier,bool hull=false)
    {
        if(tier<SplashTier.Shell || shot.Visual is {Air:true} or {Style.Beam:not WeaponBeam.None}
            or {Style.SilentHit:true}) return null;
        var weapon=shot.FiredWeapon??"";
        var projectile=shot.Projectile?.Name??"";
        if(DepthCharge(weapon,projectile) || Torpedo(weapon,projectile) ||
            shot.Target is Unit {IsSubmerged:true})return DepthBlast;
        if(hull)return null;
        return tier switch { SplashTier.Bomb=>BombBlast, SplashTier.Heavy=>HeavyBlast, _=>ShellBlast };
    }

    // 部分电击、光束和近战武器也会借用 Shell 传递命中。
    private static readonly HashSet<string> NonBallistic = new(StringComparer.OrdinalIgnoreCase)
    {
        "Tesla", "TeslaBolt", "TeslaZap", "TTNKWeapon", "Electric", "ElectricBolt",
        "Prism", "Comet", "Laser", "RadBeam", "Radiation", "RadEruption",
        "NeutronRifle", "ChronoBeam", "MindControl", "PsychicControl", "MakeupKit",
        "GoodTeeth", "BadTeeth", "SquidGrab", "DroneJump", "DroneJaw", "Sonic", "MagBeam"
    };
    private static readonly HashSet<string> LightWeapons = new(StringComparer.OrdinalIgnoreCase)
        { "M60", "Para", "M1Carbine", "MP5", "ChronoMP5", "DoublePistols", "AWP" };
    private static readonly HashSet<string> AutomaticGuns = new(StringComparer.OrdinalIgnoreCase)
        { "20mm", "20mmRapid", "FlakGun", "FlakTrackGun", "HindGun", "BlackHawkCannon", "SeaScorpionGun" };

    public static SplashTier? Classify(Shell shot)
    {
        var kind = shot.Projectile?.Kind;
        var weapon = shot.FiredWeapon ?? "";
        var projectile = shot.Projectile?.Name ?? "";
        var warhead = shot.Warhead?.Name ?? "";
        if (shot.Target is Unit { IsAirborne:true } ||
            NonBallistic.Contains(weapon) || NonBallistic.Contains(projectile) ||
            NonBallistic.Contains(warhead)) return null;
        // 固定翼投完最后一枚炸弹会立即换到对空弹仓。水面表现仍取此次对地挂载。
        if (shot.Shooter is { IsAircraft: true } && shot.Target is not Unit { IsAircraft: true }
            && ProjectileRules.Get(WeaponRules.Get(weapon)?.Projectile)?.Kind == ProjectileKind.Bomb)
            return SplashTier.Bomb;
        float damage = shot.Damage;
        if (kind == ProjectileKind.Bomb || DepthCharge(weapon,projectile)) return SplashTier.Bomb;
        if (kind == ProjectileKind.Missile || Torpedo(weapon,projectile))
            return damage >= 180f ? SplashTier.Bomb : SplashTier.Heavy;
        if (LightWeapons.Contains(weapon)) return SplashTier.Bullet;
        if (AutomaticGuns.Contains(weapon)) return SplashTier.Autocannon;
        if (weapon.Equals("120mmx",StringComparison.OrdinalIgnoreCase) ||
            weapon.Equals("155mm",StringComparison.OrdinalIgnoreCase)) return SplashTier.Heavy;
        if (kind == ProjectileKind.Bullet || shot.Warhead?.SmallArms == true ||
            warhead.Equals("SA",StringComparison.OrdinalIgnoreCase) ||
            (kind == null && shot.SmallArms && shot.Warhead == null && damage < 55f))
            return damage < 30f ? SplashTier.Bullet : SplashTier.Autocannon;
        if (damage >= 180f) return SplashTier.Bomb;
        if (damage >= 110f || shot.Warhead is { CellSpread: >= 1.6f }) return SplashTier.Heavy;
        return damage <= 40f && kind != ProjectileKind.Arcing ? SplashTier.Autocannon : SplashTier.Shell;
    }

    public float Duration => Tier switch
    {
        SplashTier.Bullet => .48f, SplashTier.Autocannon => .68f, SplashTier.Shell => .98f,
        SplashTier.Heavy => 1.34f, _ => 1.78f
    };
}

public sealed partial class GameWorld
{
    private readonly int[] _splashSequence = new int[5];

    private SplashTier? WaterTier(Shell shell) =>
        TerrainAt((int)MathF.Floor(shell.TargetX),(int)MathF.Floor(shell.TargetY))==TerrainType.Water
            ? WaterImpact.Classify(shell) : null;

    private void EmitWaterImpact(float x,float y,SplashTier tier,string? sound=null)
    {
        int variant = _splashSequence[(int)tier];
        _splashSequence[(int)tier] = (variant + 1) % 3;
        var splash = new WaterImpact(tier,variant);
        _effects.Add(new Effect(EffectKind.WaterSplash,x,y,1f,splash.Duration,sound:sound)
            { Splash = splash });
    }
}
#endif
