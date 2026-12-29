using System;
using System.Collections.Generic;
namespace Nex.App;

internal sealed record AlliedConsoleRules
{
    internal static AlliedConsoleRules Active {get;set;} = new();
    internal bool Enabled {get;init;} = true;
    internal bool OriginalLabels {get;init;} = true;
    internal bool VehicleTabs {get;init;} = true;
    internal bool LockedChoices {get;init;} = true;
    internal bool ForecastPower {get;init;} = true;
    internal bool HoldProducer {get;init;} = true;
    internal bool QueueDrag {get;init;} = true;
    internal bool ShiftBuild {get;init;} = true;
    internal bool RepairSweep {get;init;} = true;
    internal bool PassengerExit {get;init;} = true;
    internal bool TacticalKeys {get;init;} = true;
    internal bool ZoomRadar {get;init;} = true;
    internal bool RadarHistory {get;init;} = true;
    internal bool ShowStrip {get;init;} = true;
    internal bool WeatherTint {get;init;} = true;
    internal bool RankFlash {get;init;} = true;
    internal bool DeviceEffects {get;init;} = true;
    internal bool WeaponTelemetry {get;init;} = true;
    internal int HoldMs {get;init;} = 290;
    internal int HoverMs {get;init;} = 320;
    internal int DoubleMs {get;init;} = 360;
    internal int HistorySec {get;init;} = 9;
    internal int Contacts {get;init;} = 48;
    internal int SweepMs {get;init;} = 4100;
    internal int AlarmMs {get;init;} = 4600;
    internal int FeedbackMs {get;init;} = 1050;
    internal int SelfTestMs {get;init;} = 1900;
    internal int SampleMs {get;init;} = 1000;
    internal int LogSize {get;init;} = 16;
    internal int LensZoom {get;init;} = 3;
    internal int LensKey {get;init;} = 16;
    internal int PassengerKey {get;init;} = 18;
    internal int Batch {get;init;} = Nex.Core.GameWorld.MaxProductionQueue;
    internal int StandbySec {get;init;} = 30;
    internal int SafetySec {get;init;} = 10;
    internal int HeavyLoad {get;init;} = 75;
    internal int DamagePercent {get;init;} = 100;
    internal int RepairKey {get;init;} = 75;
    internal int SellKey {get;init;} = 76;
    internal int TravelPx {get;init;} = 2;
    internal int ArmyDefault {get;init;} = 1;
    internal int TrailCount {get;init;} = 6;
    internal int RoutePoints {get;init;} = 72;
    internal int PulseMs {get;init;} = 600;
    internal int FadeMs {get;init;} = 125;
    internal int BuildStep1 {get;init;} = 18;
    internal int BuildStep2 {get;init;} = 62;
    internal int BuildStep3 {get;init;} = 88;

    internal string ConstructionStage(float percent) =>
        percent<BuildStep1?"基础施工":percent<BuildStep2?"主体装配":percent<BuildStep3?"设备接入":
        percent<100?"系统自检":"已上线";

    internal AlliedConsoleRules Apply(Dictionary<string,Dictionary<string,string>> sections)
    {
        if(!sections.TryGetValue("AlliedConsole",out var row))return this;
        bool Flag(string key,bool fallback)=>row.GetValueOrDefault(key)?.Trim().ToLowerInvariant() switch
        {
            "yes" or "true" or "1"=>true,
            "no" or "false" or "0"=>false,
            _=>fallback
        };
        int Number(string key,int fallback,int min,int max)=>int.TryParse(row.GetValueOrDefault(key),out int v)
            ?Math.Clamp(v,min,max):fallback;
        return this with
        {
            Enabled=Flag(nameof(Enabled),Enabled),
            OriginalLabels=Flag(nameof(OriginalLabels),OriginalLabels),
            VehicleTabs=Flag(nameof(VehicleTabs),VehicleTabs),
            LockedChoices=Flag(nameof(LockedChoices),LockedChoices),
            ForecastPower=Flag(nameof(ForecastPower),ForecastPower),
            HoldProducer=Flag(nameof(HoldProducer),HoldProducer),
            QueueDrag=Flag(nameof(QueueDrag),QueueDrag),
            ShiftBuild=Flag(nameof(ShiftBuild),ShiftBuild),
            RepairSweep=Flag(nameof(RepairSweep),RepairSweep),
            PassengerExit=Flag(nameof(PassengerExit),PassengerExit),
            TacticalKeys=Flag(nameof(TacticalKeys),TacticalKeys),
            ZoomRadar=Flag(nameof(ZoomRadar),ZoomRadar),
            RadarHistory=Flag(nameof(RadarHistory),RadarHistory),
            ShowStrip=Flag(nameof(ShowStrip),ShowStrip),
            WeatherTint=Flag(nameof(WeatherTint),WeatherTint),
            RankFlash=Flag(nameof(RankFlash),RankFlash),
            DeviceEffects=Flag(nameof(DeviceEffects),DeviceEffects),
            WeaponTelemetry=Flag(nameof(WeaponTelemetry),WeaponTelemetry),
            HoldMs=Number(nameof(HoldMs),HoldMs,100,1200),
            HoverMs=Number(nameof(HoverMs),HoverMs,0,1800),
            DoubleMs=Number(nameof(DoubleMs),DoubleMs,140,1000),
            HistorySec=Number(nameof(HistorySec),HistorySec,1,60),
            Contacts=Number(nameof(Contacts),Contacts,1,256),
            SweepMs=Number(nameof(SweepMs),SweepMs,1000,20000),
            AlarmMs=Number(nameof(AlarmMs),AlarmMs,300,20000),
            FeedbackMs=Number(nameof(FeedbackMs),FeedbackMs,300,3500),
            SelfTestMs=Number(nameof(SelfTestMs),SelfTestMs,500,6000),
            SampleMs=Number(nameof(SampleMs),SampleMs,200,5000),
            LogSize=Number(nameof(LogSize),LogSize,4,64),
            LensZoom=Number(nameof(LensZoom),LensZoom,2,6),
            LensKey=Number(nameof(LensKey),LensKey,8,255),
            PassengerKey=Number(nameof(PassengerKey),PassengerKey,8,255),
            Batch=Number(nameof(Batch),Batch,1,Nex.Core.GameWorld.MaxProductionQueue),
            StandbySec=Number(nameof(StandbySec),StandbySec,1,600),
            SafetySec=Number(nameof(SafetySec),SafetySec,1,60),
            HeavyLoad=Number(nameof(HeavyLoad),HeavyLoad,10,100),
            DamagePercent=Number(nameof(DamagePercent),DamagePercent,1,100),
            RepairKey=Number(nameof(RepairKey),RepairKey,0,255),
            SellKey=Number(nameof(SellKey),SellKey,0,255),
            TravelPx=Number(nameof(TravelPx),TravelPx,0,3),
            ArmyDefault=Number(nameof(ArmyDefault),ArmyDefault,0,2),
            TrailCount=Number(nameof(TrailCount),TrailCount,1,32),
            RoutePoints=Number(nameof(RoutePoints),RoutePoints,4,300),
            PulseMs=Number(nameof(PulseMs),PulseMs,200,3000),
            FadeMs=Number(nameof(FadeMs),FadeMs,20,1000),
            BuildStep1=Number(nameof(BuildStep1),BuildStep1,1,98),
            BuildStep2=Number(nameof(BuildStep2),BuildStep2,2,99),
            BuildStep3=Number(nameof(BuildStep3),BuildStep3,3,100),
        };
    }
}
