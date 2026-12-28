#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

/// <summary>
/// 开火音效表：把引擎的武器段名 / 防御建筑类型映射到原版 soundmd.ini 的事件名。
///
/// 核心层只负责给「该播哪个事件」，事件名再交给游戏层的音效库去 audio.bag 里找真正的采样；
/// 这里不解析音频格式、也不碰播放，保持核心层与渲染/声音解耦。
/// 表里的名字都取自原版规则（如 [Minigun] 的 Report=GIAttack、[105mm] 的 Report=GrizzlyTankAttack），
/// 引擎自己的武器段沿用了同样的名字，所以能直接对上。
/// </summary>
public static class WeaponSounds
{
    private static readonly Dictionary<string, string> Events = new(StringComparer.OrdinalIgnoreCase)
    {
        // ── 步兵轻武器 ──────────────────────────────
        ["M60"] = "GIAttack",
        ["Para"] = "GIAttackDeployed",
        ["M1Carbine"] = "ConscriptAttack",
        ["MP5"] = "SealAttack",
        ["ChronoMP5"] = "SealAttack",
        ["DoublePistols"] = "TanyaAttack",
        ["AWP"] = "SniperAttack",
        ["NeutronRifle"] = "ChronoLegionAttack",
        ["GoodTeeth"] = "DogAttack",
        ["MakeupKit"] = "SpyAttack",
        ["20mm"] = "RocketeerAttack",
        ["FlakGun"] = "FlakTrackAttackGround",
        ["TeslaZap"] = "TeslaTroopAttack",
        ["IvanBomb"] = "CrazyIvanAttack",
        ["RadBeam"] = "DesolatorAttack",
        ["BorisGun"] = "BorisAttack",
        ["LunarGun"] = "LaserCosmoAttack",
        ["MindControl"] = "YuriMindControl",

        // ── 载具与舰船 ──────────────────────────────
        ["MissileLauncher"] = "GuardianGIDeployedAttack",
        ["GTNKWeapon"] = "GrizzlyTankAttack",
        ["HTNKWeapon"] = "RhinoTankAttack",
        ["MTNKWeapon"] = "ApocalypseAttackGround",
        ["TTNKWeapon"] = "TeslaTankAttack",
        ["120mmx"] = "ApocalypseAttackGround",
        ["MammothTusk"] = "ApocalypseAttackAir",
        ["FVWeapon"] = "SeawolfAttack",
        ["MirageGun"] = "MirageTankAttack",
        ["Comet"] = "PrismTankAttack",
        ["Robogun"] = "RobotTankAttack",
        ["20mmRapid"] = "WarMinerAttack",
        ["FlakTrackAAGun"] = "FlakTrackAttackAir",
        ["FlakWeapon"] = "FlakCannonAttack",
        ["SeaScorpionGun"] = "FlakTrackAttackGround",
        ["DreadMissile"] = "DreadnoughtAttack",
        ["SquidGrab"] = "SquidAttack",
        ["105mm"] = "GrizzlyTankAttack",
        ["120mm"] = "RhinoTankAttack",
        ["155mm"] = "DestroyerAttack",
        ["CannonShell"] = "GrizzlyTankAttack",
        ["FlakTrackGun"] = "FlakTrackAttackGround",
        ["V3Launcher"] = "V3Attack",
        ["DroneJaw"] = "TerrorDroneAttack",
        ["SiegeCannon"] = "SeigeChopperAttackDeployed",
        ["Medusa"] = "AegisAttack",
        ["SubTorpedo"] = "SubAttack",
        ["HindGun"] = "BlackOpsAttack",

        // ── 空军 ────────────────────────────────────
        ["ASWBomb"] = "OspreyAttack",
        ["HornetLauncher"] = "HornetAttack",
        ["OrcaBomb"] = "IntruderAttack",
        ["OrcaMissile"] = "IntruderAttack",
        ["BlackEagleBomb"] = "BlackEagleAttack",
        ["BlackEagleMissile"] = "BlackEagleAttack",
        ["BlackHawkCannon"] = "BlackOpsAttack",
        ["KirovBomb"] = "KirovAttack",
    };

    public static string ForUnit(Unit unit, IDamageable target)
    {
        return AlliedPresentation.Active.Report(unit.PendingWeapon??unit.WeaponName,Legacy(unit,target))??string.Empty;
    }
    private static string Legacy(Unit unit,IDamageable target)
    {
        if (unit.UsesAntiAirWeapon(target) && UnitRules.Get(unit.Type)?.SecondaryWeapon is { } secondary)
            return ForWeapon(secondary, false);
        if (unit.IsDeployed && unit.Type is "gi" or "ggi")
            return unit.Type == "gi" ? "GIAttackDeployed" : "GuardianGIDeployedAttack";
        if (unit.IsIfv && unit.IfvMode != 0)
            return unit.IfvMode switch { 1 => "GIAttack", 2 => "IFVRepair", _ => "TeslaTankAttack" };
        return ForWeapon(unit.WeaponName, !unit.IsVehicle);
    }

    /// <summary>
    /// 按武器段名取开火音效事件；没登记过的武器退回按兵种大类给一个通用枪炮声，
    /// 保证任何单位开火都有声音，不会突然安静。
    /// </summary>
    public static string ForWeapon(string? weaponName, bool isInfantry)
    {
        if (!string.IsNullOrWhiteSpace(weaponName) && Events.TryGetValue(weaponName.Trim(), out var known))
            return known;

        return isInfantry ? "GIAttack" : "GrizzlyTankAttack";
    }

    /// <summary>防御建筑开火音效：按建筑类型取对应炮声，没登记的返回 null（不播）。</summary>
    public static string? ForStructure(string type)
    {
        return type switch
        {
            BuildingCatalog.Pillbox => "PillboxAttack",
            BuildingCatalog.GunTurret => "GrandCannonAttack",
            BuildingCatalog.SovietSentryGun => "SentryGunAttack",
            BuildingCatalog.SovietFlakCannon => "FlakCannonAttack",
            BuildingCatalog.SovietTeslaCoil => "TeslaCoilAttack",
            _ => null,
        };
    }
}
#endif
