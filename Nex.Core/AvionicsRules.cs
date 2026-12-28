#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed record AvionicsRules
{
    public static AvionicsRules Active {get;set;}=new();
    public bool Enabled {get;init;}=true;
    public bool UnitAbilities {get;init;}=true;
    public bool AllowDrill {get;init;}=true;
    public bool AllowBoarding {get;init;}=true;
    public int RepairCooldown {get;init;}=22;
    public int ScanCooldown {get;init;}=18;
    public int StrikeCooldown {get;init;}=26;
    public int UnloadCooldown {get;init;}=14;
    public int RepairPercent {get;init;}=8;
    public int ScanSeconds {get;init;}=4;
    public int ScanRadius {get;init;}=14;
    public int UnloadMs {get;init;}=120;
    public bool ConfirmSale {get;init;}=true;
    public bool FactoryPause {get;init;}=true;
    public bool Upgrade {get;init;}=true;
    public bool AllowWithdraw {get;init;}=true;
    public bool VisibilityCheck {get;init;}=true;
    public bool EnemyWarning {get;init;}=true;
    public bool AllowWeatherControl {get;init;}=true;
    public bool AllowJam {get;init;}=true;
    public bool TacticalKeys {get;init;}=true;
    public bool RailShortcuts {get;init;}=true;
    public bool RequireGroundSelection {get;init;}=true;
    public bool CheckLanding {get;init;}=true;
    public string UpgradeUnit {get;init;}="bfort";
    public int OnlineMs {get;init;}=2000;
    public int UpgradeCost {get;init;}=600;
    public int UpgradeMs {get;init;}=7000;
    public int CancelRefund {get;init;}=100;
    public int MarkerLimit {get;init;}=12;
    public int MarkerMs {get;init;}=60000;
    public int NoticeMs {get;init;}=5500;
    public int PanelSlideMs {get;init;}=200;
    public int NoticeSlideMs {get;init;}=140;
    public int MessageLimit {get;init;}=80;
    public int MessageRows {get;init;}=24;
    public int LogCapacity {get;init;}=80;
    public int UnlockMs {get;init;}=3800;
    public int EdgeMs {get;init;}=8000;
    public int KeyMenu {get;init;}=112;
    public int KeyRadar {get;init;}=77;
    public int KeyJam {get;init;}=73;
    public int KeyHide {get;init;}=72;
    public int KeyPause {get;init;}=80;
    public int KeyOverlay {get;init;}=86;
    public int KeyMark {get;init;}=71;
    public int KeyComms {get;init;}=13;
    public int KeyQueue {get;init;}=88;
    public int KeyWeather {get;init;}=118;
    public int KeyWeapon {get;init;}=85;
    public int KeyStorm {get;init;}=90;
    public int KeyChrono {get;init;}=67;
    public int KeyHold {get;init;}=18;

    public AvionicsRules Apply(Dictionary<string,Dictionary<string,string>> ini)
    {
        if(!ini.TryGetValue("AlliedAvionics",out var row))return this;
        int Number(string key,int fallback,int lo,int hi)=>int.TryParse(row.GetValueOrDefault(key),out int v)?Math.Clamp(v,lo,hi):fallback;
        bool Flag(string key,bool fallback)=>row.GetValueOrDefault(key)?.Trim().ToLowerInvariant() switch
        {"1" or "yes" or "true"=>true,"0" or "no" or "false"=>false,_=>fallback};
        return this with
        {
            Enabled=Flag(nameof(Enabled),Enabled),
            UnitAbilities=Flag(nameof(UnitAbilities),UnitAbilities),
            AllowDrill=Flag(nameof(AllowDrill),AllowDrill),
            AllowBoarding=Flag(nameof(AllowBoarding),AllowBoarding),
            RepairCooldown=Number(nameof(RepairCooldown),RepairCooldown,0,600),
            ScanCooldown=Number(nameof(ScanCooldown),ScanCooldown,0,600),
            StrikeCooldown=Number(nameof(StrikeCooldown),StrikeCooldown,0,600),
            UnloadCooldown=Number(nameof(UnloadCooldown),UnloadCooldown,0,600),
            RepairPercent=Number(nameof(RepairPercent),RepairPercent,1,100),
            ScanSeconds=Number(nameof(ScanSeconds),ScanSeconds,1,60),
            ScanRadius=Number(nameof(ScanRadius),ScanRadius,2,40),
            UnloadMs=Number(nameof(UnloadMs),UnloadMs,20,350),
            ConfirmSale=Flag(nameof(ConfirmSale),ConfirmSale),
            FactoryPause=Flag(nameof(FactoryPause),FactoryPause),
            Upgrade=Flag(nameof(Upgrade),Upgrade),
            AllowWithdraw=Flag(nameof(AllowWithdraw),AllowWithdraw),
            VisibilityCheck=Flag(nameof(VisibilityCheck),VisibilityCheck),
            EnemyWarning=Flag(nameof(EnemyWarning),EnemyWarning),
            AllowWeatherControl=Flag(nameof(AllowWeatherControl),AllowWeatherControl),
            AllowJam=Flag(nameof(AllowJam),AllowJam),
            TacticalKeys=Flag(nameof(TacticalKeys),TacticalKeys),
            RailShortcuts=Flag(nameof(RailShortcuts),RailShortcuts),
            RequireGroundSelection=Flag(nameof(RequireGroundSelection),RequireGroundSelection),
            CheckLanding=Flag(nameof(CheckLanding),CheckLanding),
            UpgradeUnit=row.GetValueOrDefault(nameof(UpgradeUnit))?.Trim().ToLowerInvariant() is {Length:>0} id?id:UpgradeUnit,
            OnlineMs=Number(nameof(OnlineMs),OnlineMs,0,30000),
            UpgradeCost=Number(nameof(UpgradeCost),UpgradeCost,0,50000),
            UpgradeMs=Number(nameof(UpgradeMs),UpgradeMs,100,300000),
            CancelRefund=Number(nameof(CancelRefund),CancelRefund,0,100),
            MarkerLimit=Number(nameof(MarkerLimit),MarkerLimit,1,64),
            MarkerMs=Number(nameof(MarkerMs),MarkerMs,1000,600000),
            NoticeMs=Number(nameof(NoticeMs),NoticeMs,500,60000),
            PanelSlideMs=Number(nameof(PanelSlideMs),PanelSlideMs,0,500),
            NoticeSlideMs=Number(nameof(NoticeSlideMs),NoticeSlideMs,0,500),
            MessageLimit=Number(nameof(MessageLimit),MessageLimit,8,160),
            MessageRows=Number(nameof(MessageRows),MessageRows,3,100),
            LogCapacity=Number(nameof(LogCapacity),LogCapacity,8,300),
            UnlockMs=Number(nameof(UnlockMs),UnlockMs,300,30000),
            EdgeMs=Number(nameof(EdgeMs),EdgeMs,1000,60000),
            KeyMenu=Number(nameof(KeyMenu),KeyMenu,0,255),
            KeyRadar=Number(nameof(KeyRadar),KeyRadar,0,255),
            KeyJam=Number(nameof(KeyJam),KeyJam,0,255),
            KeyHide=Number(nameof(KeyHide),KeyHide,0,255),
            KeyPause=Number(nameof(KeyPause),KeyPause,0,255),
            KeyOverlay=Number(nameof(KeyOverlay),KeyOverlay,0,255),
            KeyMark=Number(nameof(KeyMark),KeyMark,0,255),
            KeyComms=Number(nameof(KeyComms),KeyComms,0,255),
            KeyQueue=Number(nameof(KeyQueue),KeyQueue,0,255),
            KeyWeather=Number(nameof(KeyWeather),KeyWeather,0,255),
            KeyWeapon=Number(nameof(KeyWeapon),KeyWeapon,0,255),
            KeyStorm=Number(nameof(KeyStorm),KeyStorm,0,255),
            KeyChrono=Number(nameof(KeyChrono),KeyChrono,0,255),
            KeyHold=Number(nameof(KeyHold),KeyHold,0,255),
        };
    }
}
#endif
