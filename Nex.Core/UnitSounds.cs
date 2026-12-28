#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

/// <summary>
/// 单位音效表：引擎类型名 → 原版 soundmd.ini 里的事件名。
///
/// 一次查全一个单位的所有声音：选中 / 移动 / 攻击回应、阵亡、移动时的引擎声、部署与展开。
/// 核心层只给「事件名」，真正的采样与播放交给游戏层，保持世界逻辑不依赖音频。
/// 事件名全部取自原版 soundmd.ini，另有工具 `--soundprobe` 可逐个核对是否解得出采样。
/// </summary>
public static class UnitSounds
{
    private readonly record struct VoiceSet(
        string? Select,
        string? Move,
        string? Attack,
        string? Death,
        string? MoveLoop);

    /// <summary>没登记过的步兵 / 载具分别退回到这两种通用音效。</summary>
    public const string FallbackInfantryDie = "GIDie";

    public const string FallbackVehicleDie = "GenVehicleDie";

    public const string BuildingDie = "BuildingGenericDie";

    public const string BuildingDamaged = "BuildingDamaged";

    public const string BuildingMetalDamaged = "BuildingMetalDamaged";

    public const string BuildingPlaced = "PlaceBuilding";

    private static readonly Dictionary<string, VoiceSet> Table = new(StringComparer.OrdinalIgnoreCase)
    {
        // 步兵
        ["gi"] = new("GISelect", "GIMove", "GIAttackCommand", "GIDie", null),
        ["cons"] = new("ConscriptSelect", "ConscriptMove", "ConscriptAttackCommand", "ConscriptDie", null),
        ["engineer"] = new("EngAllSelect", "EngAllMove", "EngAllMove", "EngAllDie", null),
        ["sengineer"] = new("EngSovSelect", "EngSovMove", "EngSovMove", "EngSovDie", null),
        ["flakt"] = new("FlakTroopSelect", "FlakTroopMove", "FlakTroopAttackCommand", "FlakTroopDie", null),
        ["shk"] = new("TeslaTroopSelect", "TeslaTroopMove", "TeslaTroopAttackCommand", "TeslaTroopDie", null),
        ["ivan"] = new("CrazyIvanSelect", "CrazyIvanMove", "CrazyIvanAttackCommand", "CrazyIvanDie", null),
        ["deso"] = new("DesolatorSelect", "DesolatorMove", "DesolatorAttackCommand", "DesolatorDie", null),
        ["terror"] = new("TerroristSelect", "TerroristMove", "TerroristAttackCommand", "TerroristDie", null),
        ["boris"] = new("BorisSelect", "BorisMove", "BorisAttackCommand", "BorisDie", null),
        ["adog"] = new("DogSelect", "DogMove", "DogAttackCommand", "DogDie", null),
        ["ggi"] = new("GuardianGISelect", "GuardianGIMove", "GuardianGIAttackCommand", "GuardianGIDie", null),
        ["jumpjet"] = new("RocketeerSelect", "RocketeerMove", "RocketeerAttackCommand", "RocketeerDie", "RocketeerMoveLoop"),
        ["spy"] = new("SpySelect", "SpyMove", "SpyAttackCommand", "SpyDie", null),
        ["ghost"] = new("SealSelect", "SealMove", "SealAttackCommand", "SealDie", null),
        ["tany"] = new("TanyaPrimeSelect", "TanyaPrimeMove", "TanyaPrimeAttackCommand", "TanyaPrimeDie", null),
        ["cleg"] = new("ChronoLegionSelect", "ChronoLegionMove", "ChronoLegionAttackCommand", "ChronoLegionDie", null),
        ["ccomand"] = new("ChronoCommandoSelect", "ChronoCommandoMove", "ChronoCommandoAttackCommand", "SealDie", null),
        ["ptroop"] = new("YuriSelect", "YuriMove", "YuriAttackCommand", "YuriDie", null),
        ["snipe"] = new("SniperSelect", "SniperMove", "SniperAttackCommand", "SniperDie", null),
        ["lunr"] = new("LaserCosmoSelect", "LaserCosmoMove", "LaserCosmoAttackCommand", "LaserCosmoDie", "RocketeerMoveLoop"),
        // 盟军载具
        ["gtnk"] = new("GenAllVehicleSelect", "GenAllVehicleMove", "GenAllVehicleAttackCommand", "GenVehicleDie", "GrizzlyTankMoveStart"),
        ["fv"] = new("IFVSelect", "IFVMove", "IFVAttackCommand", "GenVehicleDie", "IFVMoveStart"),
        ["mirage"] = new("MirageTankSelect", "MirageTankMove", "MirageTankAttackCommand", "GenVehicleDie", "MirageTankMoveStart"),
        ["prism"] = new("PrismTankSelect", "PrismTankMove", "PrismTankAttackCommand", "GenVehicleDie", "PrismTankMoveStart"),
        ["robo"] = new("RobotTankSelect", "RobotTankMove", "RobotTankAttackCommand", "RobotTankDie", "RobotTankMoveStart"),
        ["bfort"] = new("BattleFortressSelect", "BattleFortressMove", "BattleFortressAttackCommand", "GenVehicleDie", "BattleFortressMoveStart"),
        ["amcv"] = new("MCVAlliedSelect", "MCVAlliedMove", "MCVAlliedMove", "GenVehicleDie", "MCVMoveStart"),
        // 两种矿车共用底盘起步声，按归属分别取语音。
        ["harv"] = new("ChronoMinerSelect", "ChronoMinerMove", "ChronoMinerMove", "GenVehicleDie", "GenCarMoveStart"),
        ["harv_soviet"] = new("WarMinerSelect", "WarMinerMove", "WarMinerAttackCommand", "GenVehicleDie", "GenCarMoveStart"),
        // 苏军载具
        ["htnk"] = new("GenSovVehicleSelect", "GenSovVehicleMove", "GenSovVehicleAttackCommand", "GenVehicleDie", "RhinoTankMoveStart"),
        ["mtnk"] = new("ApocalypseSelect", "ApocalypseMove", "ApocalypseAttackCommand", "GenVehicleDie", "ApocalypseMoveStart"),
        ["ttnk"] = new("TeslaTankSelect", "TeslaTankMove", "TeslaTankAttackCommand", "GenVehicleDie", "TeslaTankMoveStart"),
        ["v3"] = new("V3Select", "V3Move", "V3AttackCommand", "GenVehicleDie", "V3MoveStart"),
        ["dron"] = new("TerrorDroneSelect", "TerrorDroneMove", "TerrorDroneAttackCommand", "TerrorDroneDie", "TerrorDroneMoveLoop"),
        ["htk"] = new("FlakTrackSelect", "FlakTrackMove", "FlakTrackAttackCommand", "GenVehicleDie", "FlakTrackMoveStart"),
        ["dtruck"] = new("DemoTruckSelect", "DemoTruckMove", "DemoTruckAttackCommand", "DemoTruckDie", "DemoTruckMoveStart"),
        ["smcv"] = new("MCVSovietSelect", "MCVSovietMove", "MCVSovietMove", "GenVehicleDie", "MCVMoveStart"),
        // 海军
        ["lcrf"] = new("HoverAlliedSelect", "HoverAlliedMove", "HoverAlliedMove", "GenVehicleDie", "LandingCraftMoveStart"),
        ["dest"] = new("GenAllWaterSelect", "GenAllWaterMove", "GenAllWaterAttackCommand", "GenLargeWaterDie", "DestroyerMoveStart"),
        ["aegis"] = new("AegisSelect", "AegisMove", "AegisAttackCommand", "GenLargeWaterDie", "AegisMoveStart"),
        ["sub"] = new("TyphoonSubSelect", "TyphoonSubMove", "TyphoonSubAttackCommand", "GenSmallWaterDie", "SubMoveStart"),
        ["carrier"] = new("AircraftCarrierSelect", "AircraftCarrierMove", "AircraftCarrierAttackCommand", "GenLargeWaterDie", "ACCMoveStart"),
        ["sapc"] = new("HoverSovietSelect", "HoverSovietMove", "HoverSovietMove", "GenVehicleDie", "LandingCraftMoveStart"),
        ["hyd"] = new("SeaScorpionSelect", "SeaScorpionMove", "SeaScorpionAttackCommand", "GenSmallWaterDie", "SeawolfMoveStart"),
        ["dred"] = new("GenSovWaterSelect", "GenSovWaterMove", "GenSovWaterAttackCommand", "GenLargeWaterDie", "DreadnoughtMoveStart"),
        ["sqd"] = new("SquidSelect", "SquidAttackCommand", "SquidAttackCommand", "SquidDie", "SquidMove"),
        // 空军
        ["orca"] = new("IntruderSelect", "IntruderMove", "IntruderAttackCommand", "IntruderDie", "IntruderMoveLoop"),
        ["orca_cv"] = new("IntruderSelect", "IntruderMove", "IntruderAttackCommand", "IntruderDie", "IntruderMoveLoop"),
        ["beag"] = new("BlackEagleSelect", "BlackEagleMove", "BlackEagleAttackCommand", "BlackEagleDie", "BlackEagleMoveLoop"),
        ["beag_cv"] = new("BlackEagleSelect", "BlackEagleMove", "BlackEagleAttackCommand", "BlackEagleDie", "BlackEagleMoveLoop"),
        ["shad"] = new("BlackOpsSelect", "BlackOpsMove", "BlackOpsAttackCommand", "BlackOpsDie", "BlackOpsMoveLoop"),
        ["hind"] = new("GenSovVehicleSelect", "GenSovVehicleMove", "GenSovVehicleAttackCommand", "BlackOpsDie", "BlackOpsMoveLoop"),
        ["zep"] = new("KirovSelect", "KirovMove", "KirovAttackCommand", "KirovDie", "KirovMoveLoop"),
        ["schp"] = new("SeigeChopperSelect", "SeigeChopperMove", "SeigeChopperAttackAir", "SeigeChopperDie", "SeigeChopperMoveLoop"),
        ["spyp"] = new(null, null, null, "SpyPlaneDie", "SpyPlaneMoveLoop"),
        // 鱼鹰与雌鹿没有专用巡航段，共用夜鹰旋翼声。
        ["asw"] = new(null, null, null, "OspreyDie", "BlackOpsMoveLoop"),
    };

    private static readonly Dictionary<string,VoiceSet> Original = new(StringComparer.OrdinalIgnoreCase);

    internal static void BindVoices(IEnumerable<OriginalUnit> units)
    {
        Original.Clear();
        foreach (var item in units)
        {
            // 空白音效沿用本地值，显式 none 表示禁用。常用音效在载入时解析一次。
            var old = Table.GetValueOrDefault(item.Type);
            string? Cue(string key,string? fallback)
            {
                if (!item.Effective.TryGetValue(key,out var value) || string.IsNullOrWhiteSpace(value)) return fallback;
                return value.Equals("none",StringComparison.OrdinalIgnoreCase) ||
                    value.Equals("<none>",StringComparison.OrdinalIgnoreCase) ? null : value;
            }
            Original[item.Type] = new(Cue("VoiceSelect",old.Select),Cue("VoiceMove",old.Move),
                Cue("VoiceAttack",old.Attack),Cue("DieSound",old.Death),Cue("MoveSound",old.MoveLoop));
        }
    }

    public static void RegisterMedia(string type,string? select,string? move,string? attack,string? death,string? loop)
    {
        if (Original.ContainsKey(type)) return;
        var prior=Find(type);
        Table[type]=new VoiceSet(prior?.Select ?? select,prior?.Move ?? move,prior?.Attack ?? attack,
            prior?.Death ?? death,prior?.MoveLoop ?? loop);
    }

    private static VoiceSet? Find(string? type)
        => type is not null && (Original.TryGetValue(type, out var set) || Table.TryGetValue(type,out set)) ? set : null;

    /// <summary>选中回应语音；没登记类型返回 null（安静）。</summary>
    public static string? Select(string? type) => Find(type)?.Select;

    /// <summary>移动指令的回应语音。</summary>
    public static string? Move(string? type) => Find(type)?.Move;

    /// <summary>攻击指令的回应语音。</summary>
    public static string? Attack(string? type) => Find(type)?.Attack;

    /// <summary>阵亡音效：步兵是惨叫 / 倒地声，载具与舰船是爆炸。</summary>
    public static string Death(string? type)
    {
        var registered = Find(type)?.Death;
        if (registered is not null)
            return registered;

        return type is not null && UnitCatalog.IsInfantry(type) ? FallbackInfantryDie : FallbackVehicleDie;
    }

    /// <summary>移动事件：地面与舰船只取起步段，飞机取巡航循环。</summary>
    public static string? MoveLoop(string? type) => Find(type)?.MoveLoop;

    /// <summary>部署（展开）与解除部署的语音。载具展开成建筑用通用的建造声。</summary>
    public static string? Deploy(string? type, bool deploy)
    {
        if (type != null && AlliedPresentation.Active.Cue(type, deploy ? "DeploySound" : "UndeploySound") is {} cue)
            return cue;
        return type switch
        {
            "gi" => deploy ? "GIDeploy" : "GIUndeploy",
            "ggi" => deploy ? "GuardianGIDeploy" : "GuardianGiUnDeploy",
            "deso" => deploy ? "DesolatorDeploy" : null,
            "ivan" => deploy ? "CrazyIvanDeploy" : null,
            "amcv" or "smcv" => deploy ? BuildingPlaced : null,
            _ => null,
        };
    }
}
#endif
