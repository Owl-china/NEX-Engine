#if NEX_BETA
using System;
using System.Collections.Frozen;
using System.Collections.Generic;

namespace Nex.Core;

// 风柱的世界交互单独限幅，避免相机、画质或特效数量改变模拟。
public sealed record VortexTuning
{
    public bool Interaction { get; init; } = true;
    public bool LabPlacement { get; init; } = true;
    public bool Vehicles { get; init; } = true;
    // 机体已有升力，空中卷吸与地面起吊分别设限，沿用同一套重量表和惯性。
    public bool Aircraft { get; init; } = true;
    public float AircraftRadius { get; init; } = 3.15f;
    public float AircraftWeightLimit { get; init; } = 11f;
    public bool AircraftCrash { get; init; } = true;
    public float HelicopterRecoveryChance { get; init; } = 25;
    public float AircraftDPS { get; init; }
    public float AircraftBurnFloor { get; init; } = 1;
    public float AircraftEjectSpeed { get; init; } = 6.4f;
    public float AircraftEjectSeconds { get; init; } = 0.44f;
    public float AircraftEyeFraction { get; init; } = 0.39f;
    public float AircraftPullSpeed { get; init; } = 3.8f;
    public float AircraftResponseSeconds { get; init; } = 0.155f;
    public float AircraftClimbFraction { get; init; } = 0.5f;
    public float AircraftEjectAngle { get; init; } = 32f;
    public float AircraftEjectSpin { get; init; } = 2.8f;
    public bool Infantry { get; init; } = true;
    public bool SurfaceShips { get; init; } = false;
    public bool Animals { get; init; } = true;
    public bool UprootTrees { get; init; } = true;
    public float BreakForce { get; init; } = 0.54f;
    public int WoodPieces { get; init; } = 3;
    public float BreakHeight { get; init; } = .35f;
    public float FragmentSeconds { get; init; } = 1.32f;
    public bool LiftVehicles { get; init; } = true;
    public bool MoveDisabled { get; init; }
    public bool AirBurnOnly { get; init; }
    public float BurnHeight { get; init; } = .26f;
    public bool VehicleMomentum { get; init; } = true;
    public bool KeepLandingHeading { get; init; } = true;
    public float AirDragSeconds { get; init; } = 0.185f;
    public float AirSwirl { get; init; } = 1.24f;
    public float AirGust { get; init; } = 0.18f;
    public float AirClimb { get; init; } = 1.8f;
    public float AirTilt { get; init; } = 1;
    public float AirSpeedLimit { get; init; } = 9;
    public float ShedStart { get; init; } = 0.77f;
    public float CoastDrag { get; init; } = 0.42f;
    private static readonly FrozenSet<string> Creatures = Types("adog,dog,josh,all,polarb,caml,cow,dnoa,dnob");
    public bool FatalInfantry { get; init; } = true;
    public FrozenSet<string> FatalExclude { get; init; } = Creatures;
    public float InfantryVanishAt { get; init; } = .82f;
    internal bool FatalCapture(Unit unit) => FatalInfantry && !unit.IsVehicle &&
        !FatalExclude.Contains(unit.ProfileType) && !FatalExclude.Contains(unit.Type);
    public bool TumbleInfantry { get; init; } = true;
    public float TumbleVeil { get; init; } = 0.25f;
    public float TumbleRate { get; init; } = 0.8f;
    public FrozenSet<string> TumbleExclude { get; init; } = Creatures;
    public bool RandomLanding { get; init; }
    public bool NoseCrash { get; init; } = true;
    public bool RoofCrash { get; init; } = true;
    public float LandingNoseWeight { get; init; } = 15;
    public float LandingRoofWeight { get; init; } = 10;
    public float LandingSideWeight { get; init; } = 35;
    public float LandingRearWeight { get; init; } = 10;
    public float LandingTracksWeight { get; init; } = 30;
    public float LandingScatter { get; init; } = 6;
    public float SettleSeconds { get; init; } = 0.85f;
    public float LandingBounce { get; init; } = 3.6f;
    public float CrashWeight { get; init; }
    public float CrashHeight { get; init; } = 24;
    public float CrashSize { get; init; } = 2.25f;
    public float CrashSeconds { get; init; } = 1.6f;
    public FrozenSet<string> CrashTypes { get; init; } = FrozenSet<string>.Empty;
    public bool LooseCover { get; init; } = true;
    public float ForceRadius { get; init; } = 3.85f;
    public float CoreRadius { get; init; } = 2.8f;
    public float OrbitRadius { get; init; } = 1.85f;
    // 扩大接地范围时，保持近地速度场和已卷起对象的轨道不变。
    internal float SwirlRadius => OrbitRadius>0 ? Math.Min(OrbitRadius,CoreRadius) : CoreRadius;
    public float PullSpeed { get; init; } = 3.7f;
    public float SwirlSpeed { get; init; } = 2.3f;
    public float DriftSeconds { get; init; } = 0.23f;
    public float EyeRadius { get; init; } = 0.55f;
    public float LiftShear { get; init; } = 0.32f;
    public int LandingSearch { get; init; } = 6;
    public float MinForce { get; init; } = 0.25f;
    public float LiftWeight { get; init; } = 5.25f;
    public float InfantryWeight { get; init; } = 0.72f;
    public float AnimalWeight { get; init; } = 0.74f;
    public float LiftHeight { get; init; } = 145f;
    public float CarrySeconds { get; init; } = 2.4f;
    public float FallSeconds { get; init; } = 0.76f;
    public float ThrowDistance { get; init; } = 2.85f;
    public float LandingDamage { get; init; } = 96f;
    public float LiftCooldown { get; init; } = 5f;
    public int MaxLifted { get; init; } = 28;
    public bool BurnToAsh { get; init; }
    public float AshSeconds { get; init; } = 1.65f;
    public float AshMarkSeconds { get; init; } = 16;
    public float VehicleContactDPS { get; init; } = -1;
    public float VehicleBurnSeconds { get; init; } = -1;
    public float ContactDPS { get; init; } = 0f;
    public float BurnSeconds { get; init; } = 0f;
    public float BurnDPS { get; init; } = 0f;
    public float PanicRadius { get; init; } = 6.2f;
    public float PanicInterval { get; init; } = 0.9f;
    public float AnimalHealth { get; init; } = 42f;
    public bool StripNearest { get; init; } = true;
    public float StripRadius { get; init; } = 2.8f;
    public float StripInterval { get; init; } = 0.1f;
    public float TrailSeconds { get; init; } = 14f;
    public int StripCount { get; init; } = 8;
    private static FrozenSet<string> Types(string list) =>
        list.Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)
            .ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    internal VortexTuning Apply(Func<string,bool,bool> flag, Func<string,float,float,float,float> read,
        Dictionary<string,string> section)
    {
        var next=this with
        {
            Interaction=flag("Interaction",Interaction),
            LabPlacement=flag("LabPlacement",LabPlacement),
            Vehicles=flag("Vehicles",Vehicles),
            Aircraft=flag("Aircraft",Aircraft),
            AircraftRadius=read("AircraftRadius",AircraftRadius,0,12),
            AircraftWeightLimit=read("AircraftWeightLimit",AircraftWeightLimit,0,128),
            AircraftCrash=flag("AircraftCrash",AircraftCrash),
            HelicopterRecoveryChance=read("HelicopterRecoveryChance",HelicopterRecoveryChance,0,100),
            AircraftDPS=read("AircraftDPS",AircraftDPS,0,5000),
            AircraftBurnFloor=read("AircraftBurnFloor",AircraftBurnFloor,1,100000),
            AircraftEjectSpeed=read("AircraftEjectSpeed",AircraftEjectSpeed,0,30),
            AircraftEjectSeconds=read("AircraftEjectSeconds",AircraftEjectSeconds,0.05f,3),
            AircraftEyeFraction=read("AircraftEyeFraction",AircraftEyeFraction,0.05f,1f),
            AircraftPullSpeed=read("AircraftPullSpeed",AircraftPullSpeed,0f,15f),
            AircraftResponseSeconds=read("AircraftResponseSeconds",AircraftResponseSeconds,0.03f,1.2f),
            AircraftClimbFraction=read("AircraftClimbFraction",AircraftClimbFraction,0,1),
            AircraftEjectAngle=read("AircraftEjectAngle",AircraftEjectAngle,0f,90f),
            AircraftEjectSpin=read("AircraftEjectSpin",AircraftEjectSpin,0f,12f),
            Infantry=flag("Infantry",Infantry),
            SurfaceShips=flag("SurfaceShips",SurfaceShips),
            Animals=flag("Animals",Animals),
            UprootTrees=flag("UprootTrees",UprootTrees),
            BreakForce=read("BreakForce",BreakForce,0,1),
            WoodPieces=(int)read("WoodPieces",WoodPieces,0,6),
            BreakHeight=read("BreakHeight",BreakHeight,.05f,.85f),
            FragmentSeconds=read("FragmentSeconds",FragmentSeconds,.2f,5),
            LiftVehicles=flag("LiftVehicles",LiftVehicles),
            MoveDisabled=flag("MoveDisabled",MoveDisabled),
            AirBurnOnly=flag("AirBurnOnly",AirBurnOnly),
            BurnHeight=read("BurnHeight",BurnHeight,.01f,.95f),
            VehicleMomentum=flag("VehicleMomentum",VehicleMomentum),
            KeepLandingHeading=flag("KeepLandingHeading",KeepLandingHeading),
            AirDragSeconds=read("AirDragSeconds",AirDragSeconds,0.04f,1.2f),
            AirSwirl=read("AirSwirl",AirSwirl,0,3),
            AirGust=read("AirGust",AirGust,0,0.8f),
            AirClimb=read("AirClimb",AirClimb,0.25f,4),
            AirTilt=read("AirTilt",AirTilt,0,2),
            AirSpeedLimit=read("AirSpeedLimit",AirSpeedLimit,0.25f,30),
            ShedStart=read("ShedStart",ShedStart,0.5f,0.98f),
            CoastDrag=read("CoastDrag",CoastDrag,0,4),
            FatalInfantry=flag("FatalInfantry",FatalInfantry),
            FatalExclude=section.TryGetValue("FatalExclude",out string? safe) ? Types(safe) : FatalExclude,
            InfantryVanishAt=read("InfantryVanishAt",InfantryVanishAt,.25f,1f),
            TumbleInfantry=flag("TumbleInfantry",TumbleInfantry),
            TumbleVeil=read("TumbleVeil",TumbleVeil,0.08f,0.6f),
            TumbleRate=read("TumbleRate",TumbleRate,0.1f,2.5f),
            TumbleExclude=section.TryGetValue("TumbleExclude",out string? exempt) ? Types(exempt) : TumbleExclude,
            RandomLanding=flag("RandomLanding",RandomLanding),
            NoseCrash=flag("NoseCrash",NoseCrash),
            RoofCrash=flag("RoofCrash",RoofCrash),
            LandingNoseWeight=read("LandingNoseWeight",LandingNoseWeight,0,100),
            LandingRoofWeight=read("LandingRoofWeight",LandingRoofWeight,0,100),
            LandingSideWeight=read("LandingSideWeight",LandingSideWeight,0,100),
            LandingRearWeight=read("LandingRearWeight",LandingRearWeight,0,100),
            LandingTracksWeight=read("LandingTracksWeight",LandingTracksWeight,0,100),
            LandingScatter=read("LandingScatter",LandingScatter,0,12),
            SettleSeconds=read("SettleSeconds",SettleSeconds,0.1f,3),
            LandingBounce=read("LandingBounce",LandingBounce,0,16),
            CrashWeight=read("CrashWeight",CrashWeight,0,128),
            CrashHeight=read("CrashHeight",CrashHeight,0,420),
            CrashSize=read("CrashSize",CrashSize,.2f,5),
            CrashSeconds=read("CrashSeconds",CrashSeconds,.1f,5),
            CrashTypes=section.TryGetValue("CrashTypes",out string? types) ? Types(types) : CrashTypes,
            LooseCover=flag("LooseCover",LooseCover),
            ForceRadius=read("ForceRadius",ForceRadius,0f,12f),
            CoreRadius=read("CoreRadius",CoreRadius,0f,8f),
            OrbitRadius=read("OrbitRadius",OrbitRadius,0f,8f),
            PullSpeed=read("PullSpeed",PullSpeed,0f,12f),
            SwirlSpeed=read("SwirlSpeed",SwirlSpeed,0f,12f),
            DriftSeconds=read("DriftSeconds",DriftSeconds,0f,3f),
            EyeRadius=read("EyeRadius",EyeRadius,0f,1.5f),
            LiftShear=read("LiftShear",LiftShear,0f,1f),
            LandingSearch=(int)read("LandingSearch",LandingSearch,0f,24f),
            MinForce=read("MinForce",MinForce,0f,1f),
            LiftWeight=read("LiftWeight",LiftWeight,0f,128f),
            InfantryWeight=read("InfantryWeight",InfantryWeight,0.1f,32f),
            AnimalWeight=read("AnimalWeight",AnimalWeight,0.1f,32f),
            LiftHeight=read("LiftHeight",LiftHeight,0f,420f),
            CarrySeconds=read("CarrySeconds",CarrySeconds,0.25f,10f),
            FallSeconds=read("FallSeconds",FallSeconds,0.15f,3f),
            ThrowDistance=read("ThrowDistance",ThrowDistance,0f,7f),
            LandingDamage=read("LandingDamage",LandingDamage,0f,5000f),
            LiftCooldown=read("LiftCooldown",LiftCooldown,0f,60f),
            MaxLifted=(int)read("MaxLifted",MaxLifted,0f,64f),
            BurnToAsh=flag("BurnToAsh",BurnToAsh),
            AshSeconds=read("AshSeconds",AshSeconds,.3f,8),
            AshMarkSeconds=read("AshMarkSeconds",AshMarkSeconds,0,120),
            VehicleContactDPS=read("VehicleContactDPS",VehicleContactDPS,-1,5000),
            VehicleBurnSeconds=read("VehicleBurnSeconds",VehicleBurnSeconds,-1,30),
            ContactDPS=read("ContactDPS",ContactDPS,0f,5000f),
            BurnSeconds=read("BurnSeconds",BurnSeconds,0f,30f),
            BurnDPS=read("BurnDPS",BurnDPS,0f,1500f),
            PanicRadius=read("PanicRadius",PanicRadius,0f,24f),
            PanicInterval=read("PanicInterval",PanicInterval,0.1f,15f),
            AnimalHealth=read("AnimalHealth",AnimalHealth,1f,1500f),
            StripNearest=flag("StripNearest",StripNearest),
            StripRadius=read("StripRadius",StripRadius,0f,6f),
            StripInterval=read("StripInterval",StripInterval,0.05f,15f),
            TrailSeconds=read("TrailSeconds",TrailSeconds,0f,90f),
            StripCount=(int)read("StripCount",StripCount,0f,24f),
        };
        return next with { CoreRadius=Math.Min(next.CoreRadius,next.ForceRadius) };
    }

    internal static VortexTuning For(WeatherType type) => type switch
    {
        WeatherType.Tornado => new()
        {
            MoveDisabled=true,
            RandomLanding=true,
            CrashWeight=128,
            CrashHeight=0,
            CrashTypes=Types("gtnk,mirage,robo,htnk,mtnk,prism,ttnk,tnkd")
        },
        WeatherType.DustDevil => new()
        {
            AircraftRadius=2.2f,
            AircraftWeightLimit=8.5f,
            HelicopterRecoveryChance=60,
            AircraftEjectSpeed=4.2f,
            AircraftEjectSeconds=0.68f,
            AircraftEyeFraction=0.36f,
            AircraftPullSpeed=3.1f,
            AircraftResponseSeconds=0.13f,
            AircraftEjectAngle=38f,
            AircraftEjectSpin=3.7f,
            BreakForce=0.5f,
            WoodPieces=2,
            FragmentSeconds=.86f,
            ForceRadius=2.35f,
            CoreRadius=1.4f,
            OrbitRadius=0.95f,
            PullSpeed=0.89f,
            SwirlSpeed=1.28f,
            DriftSeconds=0.15f,
            EyeRadius=0.39f,
            LiftShear=0.32f,
            LandingSearch=3,
            MinForce=0.24f,
            LiftWeight=0.4f,
            LiftHeight=44f,
            CarrySeconds=1.25f,
            FallSeconds=0.47f,
            ThrowDistance=0.96f,
            LandingDamage=0f,
            LiftCooldown=3.5f,
            MaxLifted=10,
            PanicRadius=4.1f,
            PanicInterval=1.3f,
            StripRadius=1.4f,
            StripInterval=0.15f,
            TrailSeconds=6f,
            StripCount=4,
        },
        WeatherType.FireWhirl => new()
        {
            AircraftRadius=2.55f,
            AircraftWeightLimit=10f,
            HelicopterRecoveryChance=10,
            AircraftDPS=48f,
            AircraftEjectSpeed=5.8f,
            AircraftEjectSeconds=0.46f,
            AircraftEyeFraction=0.4f,
            AircraftPullSpeed=4.25f,
            AircraftResponseSeconds=0.135f,
            AircraftEjectAngle=30f,
            AircraftEjectSpin=3.4f,
            ForceRadius=2.9f,
            CoreRadius=1.72f,
            OrbitRadius=1.42f,
            PullSpeed=2.6f,
            SwirlSpeed=1.8f,
            DriftSeconds=0.21f,
            EyeRadius=0.51f,
            LiftShear=0.38f,
            LandingSearch=5,
            MinForce=0.22f,
            LiftVehicles=false,
            LiftWeight=7.2f,
            LiftHeight=150f,
            CarrySeconds=2.35f,
            FallSeconds=0.63f,
            ThrowDistance=2.15f,
            LandingDamage=0,
            LiftCooldown=4f,
            MaxLifted=12,
            WoodPieces=0,
            BurnToAsh=true,
            AirBurnOnly=true,
            VehicleContactDPS=92,
            VehicleBurnSeconds=3.1f,
            ContactDPS=155f,
            BurnSeconds=3.1f,
            BurnDPS=22f,
            PanicRadius=5.1f,
            PanicInterval=0.78f,
            AnimalHealth=28f,
            StripRadius=1.72f,
            StripInterval=0.12f,
            TrailSeconds=28f,
            StripCount=5,
        },
        WeatherType.Waterspout => new()
        {
            AircraftRadius=3.05f,
            AircraftWeightLimit=9.5f,
            HelicopterRecoveryChance=50,
            AircraftEjectSpeed=5f,
            AircraftEjectSeconds=0.72f,
            AircraftEyeFraction=0.46f,
            AircraftPullSpeed=3.7f,
            AircraftResponseSeconds=0.17f,
            AircraftEjectAngle=36f,
            AircraftEjectSpin=2.45f,
            SurfaceShips=true,
            WoodPieces=0,
            UprootTrees=false,
            ForceRadius=3.6f,
            CoreRadius=2.42f,
            OrbitRadius=1.62f,
            PullSpeed=3.9f,
            SwirlSpeed=2.55f,
            DriftSeconds=0.55f,
            EyeRadius=0.95f,
            LiftShear=0.36f,
            LandingSearch=5,
            MinForce=0.26f,
            LiftWeight=2.25f,
            LiftHeight=98f,
            CarrySeconds=2.25f,
            ThrowDistance=2.35f,
            LandingDamage=64f,
            LiftCooldown=4f,
            MaxLifted=18,
            PanicRadius=5.2f,
            PanicInterval=0.93f,
            AnimalHealth=52f,
            StripRadius=2.42f,
            StripInterval=0.15f,
            TrailSeconds=6.5f,
            StripCount=5,
        },
        _ => new()
    };
}

// 雷声和地面脉冲有各自的时钟和音量。
public sealed record ThunderTuning
{
    public bool Lightning { get; init; } = true;
    public float FirstLightning { get; init; } = 3.15f;
    public float LightningMin { get; init; } = 4.5f;
    public float LightningMax { get; init; } = 8f;
    public int LightningBolts { get; init; } = 3;
    public float LightningViewChance { get; init; } = 1f;
    public float ThunderGain { get; init; } = 0.76f;
    public float ThunderDelay { get; init; } = 0.16f;
    public float ThunderDistance { get; init; } = 950f;
    public float ThunderMaxDelay { get; init; } = 1.65f;
    internal ThunderTuning Apply(Func<string,bool,bool> flag, Func<string,float,float,float,float> read)
    {
        var next=this with
        {
            Lightning=flag("Lightning",Lightning),
            FirstLightning=read("FirstLightning",FirstLightning,0.1f,60f),
            LightningMin=read("LightningMin",LightningMin,2f,90f),
            LightningMax=read("LightningMax",LightningMax,2f,90f),
            LightningBolts=(int)read("LightningBolts",LightningBolts,1f,16f),
            LightningViewChance=read("LightningViewChance",LightningViewChance,0f,1f),
            ThunderGain=read("ThunderGain",ThunderGain,0f,1.5f),
            ThunderDelay=read("ThunderDelay",ThunderDelay,0f,2f),
            ThunderDistance=read("ThunderDistance",ThunderDistance,80f,5000f),
            ThunderMaxDelay=read("ThunderMaxDelay",ThunderMaxDelay,0f,5f),
        };
        return next with { LightningMax=Math.Max(next.LightningMin,next.LightningMax) };
    }
}
#endif
