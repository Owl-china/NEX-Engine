#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed record DrawerRules
{
    public static DrawerRules Active {get;set;}=new();
    public bool Enabled {get;init;}=true;
    public bool Orders {get;init;}=true;
    public bool DragDeploy {get;init;}=true;
    public bool Repeat {get;init;}=true;
    public bool Reinforce {get;init;}=true;
    public bool AutoJoin {get;init;}=true;
    public bool AutoRepair {get;init;}=true;
    public bool Priorities {get;init;}=true;
    public bool Rebuild {get;init;}=true;
    public bool Archive {get;init;}=true;
    public bool Favorites {get;init;}=true;
    public bool Alerts {get;init;}=true;
    public bool RadarLayers {get;init;}=true;
    public bool WeatherGlass {get;init;}=true;
    public bool Startup {get;init;}=true;
    public bool QuietOption {get;init;}=true;
    public bool Track {get;init;}=true;
    public int HoldMs {get;init;}=420;
    public int DragPx {get;init;}=9;
    public int SlideMs {get;init;}=140;
    public int StartMs {get;init;}=780;
    public int FlashMs {get;init;}=500;
    public int RecentMs {get;init;}=90000;
    public int FavoriteSlots {get;init;}=4;
    public int TrailMs {get;init;}=9000;
    public int TraceStepMs {get;init;}=550;
    public int TraceLimit {get;init;}=360;
    public int FollowMs {get;init;}=3200;
    public int Reserve {get;init;}=0;
    public int Warning {get;init;}=500;
    public int CashStep {get;init;}=500;
    public int RepairPercent {get;init;}=0;
    public int RepairStep {get;init;}=10;
    public int PollMs {get;init;}=400;
    public bool RadarKeepUnits {get;init;}=true;
    public bool RadarFactoryLayerOnly {get;init;}=true;
    public bool ShowMiniRadarLayers(bool ready,bool jammed,bool reserve) =>
        RadarLayers && ready && !jammed && !reserve;
    public bool CanPickRadarFactory(bool productionVisible, bool unitsSelected) =>
        RadarLayers && (!RadarKeepUnits || !unitsSelected) && (!RadarFactoryLayerOnly || productionVisible);

    public int RadarPickPx {get;init;}=6;
    public int KeyDrawer {get;init;}=119;
    public int BookmarkSlots {get;init;}=3;
    public int LossSlots {get;init;}=8;
    public int HistorySeconds {get;init;}=60;
    public int RateSampleMs {get;init;}=1000;
    public int RepeatLimit {get;init;}=4;
    public bool TacticalZoom {get;init;}=true;
    public bool ScopeSweep {get;init;}=true;
    public int ZoomLimit {get;init;}=8;
    public int LabelZoom {get;init;}=2;
    public int ZoomStepPct {get;init;}=25;
    public int WheelRows {get;init;}=1;
    public DrawerRules Apply(Dictionary<string,Dictionary<string,string>> ini)
    {
        if(!ini.TryGetValue("AlliedDrawer",out var row))return this;
        int Number(string k,int fallback,int lo,int hi)=>int.TryParse(row.GetValueOrDefault(k),out int v)?Math.Clamp(v,lo,hi):fallback;
        bool Flag(string k,bool old)=>row.GetValueOrDefault(k)?.Trim().ToLowerInvariant() switch
        {"1" or "yes" or "true"=>true,"0" or "no" or "false"=>false,_=>old};
        return this with
        {
            Enabled=Flag(nameof(Enabled),Enabled),
            Orders=Flag(nameof(Orders),Orders),
            DragDeploy=Flag(nameof(DragDeploy),DragDeploy),
            Repeat=Flag(nameof(Repeat),Repeat),
            Reinforce=Flag(nameof(Reinforce),Reinforce),
            AutoJoin=Flag(nameof(AutoJoin),AutoJoin),
            AutoRepair=Flag(nameof(AutoRepair),AutoRepair),
            Priorities=Flag(nameof(Priorities),Priorities),
            Rebuild=Flag(nameof(Rebuild),Rebuild),
            Archive=Flag(nameof(Archive),Archive),
            Favorites=Flag(nameof(Favorites),Favorites),
            Alerts=Flag(nameof(Alerts),Alerts),
            RadarKeepUnits=Flag(nameof(RadarKeepUnits),RadarKeepUnits),
            RadarFactoryLayerOnly=Flag(nameof(RadarFactoryLayerOnly),RadarFactoryLayerOnly),
            RadarLayers=Flag(nameof(RadarLayers),RadarLayers),
            WeatherGlass=Flag(nameof(WeatherGlass),WeatherGlass),
            Startup=Flag(nameof(Startup),Startup),
            QuietOption=Flag(nameof(QuietOption),QuietOption),
            Track=Flag(nameof(Track),Track),
            HoldMs=Number(nameof(HoldMs),HoldMs,120,1600),
            DragPx=Number(nameof(DragPx),DragPx,3,80),
            SlideMs=Number(nameof(SlideMs),SlideMs,0,500),
            StartMs=Number(nameof(StartMs),StartMs,0,3000),
            FlashMs=Number(nameof(FlashMs),FlashMs,100,5000),
            RecentMs=Number(nameof(RecentMs),RecentMs,2000,600000),
            FavoriteSlots=Number(nameof(FavoriteSlots),FavoriteSlots,1,6),
            TrailMs=Number(nameof(TrailMs),TrailMs,500,30000),
            TraceStepMs=Number(nameof(TraceStepMs),TraceStepMs,150,3000),
            TraceLimit=Number(nameof(TraceLimit),TraceLimit,20,1500),
            FollowMs=Number(nameof(FollowMs),FollowMs,500,15000),
            Reserve=Number(nameof(Reserve),Reserve,0,100000),
            Warning=Number(nameof(Warning),Warning,0,100000),
            CashStep=Number(nameof(CashStep),CashStep,1,10000),
            RepairPercent=Number(nameof(RepairPercent),RepairPercent,0,100),
            RepairStep=Number(nameof(RepairStep),RepairStep,1,50),
            PollMs=Number(nameof(PollMs),PollMs,100,3000),
            RadarPickPx=Number(nameof(RadarPickPx),RadarPickPx,2,20),
            KeyDrawer=Number(nameof(KeyDrawer),KeyDrawer,0,255),
            BookmarkSlots=Number(nameof(BookmarkSlots),BookmarkSlots,1,5),
            LossSlots=Number(nameof(LossSlots),LossSlots,1,30),
            HistorySeconds=Number(nameof(HistorySeconds),HistorySeconds,5,240),
            RateSampleMs=Number(nameof(RateSampleMs),RateSampleMs,250,5000),
            RepeatLimit=Number(nameof(RepeatLimit),RepeatLimit,1,12),
            TacticalZoom=Flag(nameof(TacticalZoom),TacticalZoom),
            ScopeSweep=Flag(nameof(ScopeSweep),ScopeSweep),
            ZoomLimit=Number(nameof(ZoomLimit),ZoomLimit,2,12),
            LabelZoom=Number(nameof(LabelZoom),LabelZoom,1,12),
            ZoomStepPct=Number(nameof(ZoomStepPct),ZoomStepPct,5,100),
            WheelRows=Number(nameof(WheelRows),WheelRows,1,5),
        };
    }
}
#endif
