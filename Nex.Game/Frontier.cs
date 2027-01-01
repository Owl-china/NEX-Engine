#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

internal sealed record FrontierRules
{
    internal bool StudioLive {get;init;}
    internal int StudioOpponentDistance {get;init;}=19;
    internal bool Base {get;init;}=true;
    internal bool Fleet {get;init;}=true;
    internal bool Gyre {get;init;}=true;
    internal bool NavalTrials {get;init;}=true;
    internal int GyreX {get;init;}=55;
    internal int GyreY {get;init;}=68;
    internal int TrialX {get;init;}=74;
    internal int TrialY {get;init;}=53;
    internal int DeepTrialX {get;init;}=67;
    internal int DeepTrialY {get;init;}=43;
    internal int SmallRadius {get;init;}=52;
    internal int MediumRadius {get;init;}=78;
    internal int LargeRadius {get;init;}=93;
    internal int TrialSpacing {get;init;}=3;
    internal int TrialDelayMs {get;init;}=1400;
    internal bool TrialSurface {get;init;}=true;
    internal string SmallHull {get;init;}="hyd";
    internal string MediumHull {get;init;}="dest";
    internal string LargeHull {get;init;}="dred";
    internal int Tanks {get;init;}=4;
    internal int Credits {get;init;}=50000;
    internal int Opponent {get;init;}
    internal int OpponentSide {get;init;}
    internal int OpponentCredits {get;init;}=-1;
    internal int OpponentDistance {get;init;}=19;
    internal bool ShortGame {get;init;}
    internal int GameSpeed {get;init;}=100;
    internal int BuildSpeed {get;init;}=100;
    internal bool AllowSuperWeapons {get;init;}=true;
    internal bool AllowMcvRedeploy {get;init;}=true;
    internal bool AllowStolenTech {get;init;}=true;
    internal bool AllowNavalCombat {get;init;}=true;
    internal bool MultiEngineer {get;init;}
    internal bool ExploreMap {get;init;}
    internal bool Blackout {get;init;}
    internal int CaptureTeamSize {get;init;}=3;
    internal int TechLevel {get;init;}
    internal int StartView {get;init;}
    internal Faction StartFaction {get;init;}=Faction.Allied;
    internal WeatherType? StartWeather {get;init;}
    internal int Seed {get;init;}=2741;
    internal bool VolcanoSharesDesertWeather {get;init;}=true;
    internal int VolcanoScale {get;init;}=60;
    internal int MountainScale {get;init;}=62;
    internal int LavaRate {get;init;}=15;
    internal int AshDensity {get;init;}=100;
    internal int Trees {get;init;}=100;
    internal bool Reveal {get;init;}=true;

    internal int StressPerSide {get;init;}=2000;
    internal bool PerformanceHud {get;init;}
    internal int LabHour {get;init;}=12;
    internal bool LockHour {get;init;}
    internal bool HideWeatherPanel {get;init;}
    internal int LabAnimalLimit {get;init;}=12000;

    internal FrontierRules Apply(Dictionary<string,Dictionary<string,string>> sections,
        string section="Frontier",int lastView=8)
    {
        if(!sections.TryGetValue(section,out var v))return this;
        int Read(string key,int value,int min,int max) =>
            int.TryParse(v.GetValueOrDefault(key),out int n)?Math.Clamp(n,min,max):value;
        bool Flag(string key,bool value) => v.GetValueOrDefault(key)?.ToLowerInvariant() switch
        {
            "yes" or "1" or "true"=>true, "no" or "0" or "false"=>false, _=>value
        };
        string Hull(string key,string old) => v.TryGetValue(key,out var name) && !string.IsNullOrWhiteSpace(name)
            ? name.Trim().ToLowerInvariant() : old;
        return this with
        {
            Opponent=Read(nameof(Opponent),Opponent,0,4),
            OpponentSide=Read(nameof(OpponentSide),OpponentSide,0,2),
            OpponentCredits=Read(nameof(OpponentCredits),OpponentCredits,-1,999999),
            OpponentDistance=Read(nameof(OpponentDistance),OpponentDistance,12,28),
            ShortGame=Flag(nameof(ShortGame),ShortGame),
            GameSpeed=Read(nameof(GameSpeed),GameSpeed,25,200),
            BuildSpeed=Read(nameof(BuildSpeed),BuildSpeed,25,500),
            AllowSuperWeapons=Flag(nameof(AllowSuperWeapons),AllowSuperWeapons),
            AllowMcvRedeploy=Flag(nameof(AllowMcvRedeploy),AllowMcvRedeploy),
            AllowStolenTech=Flag(nameof(AllowStolenTech),AllowStolenTech),
            AllowNavalCombat=Flag(nameof(AllowNavalCombat),AllowNavalCombat),
            MultiEngineer=Flag(nameof(MultiEngineer),MultiEngineer),
            ExploreMap=Flag(nameof(ExploreMap),ExploreMap),
            Blackout=Flag(nameof(Blackout),Blackout),
            CaptureTeamSize=Read(nameof(CaptureTeamSize),CaptureTeamSize,2,10),
            TechLevel=Read(nameof(TechLevel),TechLevel,0,10),
            StartView=Read(nameof(StartView),StartView,0,lastView),
            StressPerSide=Read(nameof(StressPerSide),StressPerSide,0,20000),
            PerformanceHud=Flag(nameof(PerformanceHud),PerformanceHud),
            LabHour=Read(nameof(LabHour),LabHour,0,23),
            LockHour=Flag(nameof(LockHour),LockHour),
            HideWeatherPanel=Flag(nameof(HideWeatherPanel),HideWeatherPanel),
            LabAnimalLimit=Read(nameof(LabAnimalLimit),LabAnimalLimit,0,12000),
            StartFaction=Enum.TryParse<Faction>(v.GetValueOrDefault(nameof(StartFaction)),true,out var side) &&
                Enum.IsDefined(side) ? side : StartFaction,
            StartWeather=string.Equals(v.GetValueOrDefault(nameof(StartWeather)),"Auto",StringComparison.OrdinalIgnoreCase)
                ? null : Enum.TryParse<WeatherType>(v.GetValueOrDefault(nameof(StartWeather)),true,out var sky) &&
                    Enum.IsDefined(sky) ? sky : StartWeather,
            StudioLive=Flag(nameof(StudioLive),StudioLive),
            StudioOpponentDistance=Read(nameof(StudioOpponentDistance),StudioOpponentDistance,12,28),
            Gyre=Flag(nameof(Gyre),Gyre), NavalTrials=Flag(nameof(NavalTrials),NavalTrials),
            GyreX=Read(nameof(GyreX),GyreX,1,FrontierMap.Width-2),
            GyreY=Read(nameof(GyreY),GyreY,1,FrontierMap.Width-2),
            TrialX=Read(nameof(TrialX),TrialX,1,FrontierMap.Width-2),
            TrialY=Read(nameof(TrialY),TrialY,1,FrontierMap.Width-2),
            DeepTrialX=Read(nameof(DeepTrialX),DeepTrialX,1,FrontierMap.Width-2),
            DeepTrialY=Read(nameof(DeepTrialY),DeepTrialY,1,FrontierMap.Width-2),
            SmallRadius=Read(nameof(SmallRadius),SmallRadius,20,95),
            MediumRadius=Read(nameof(MediumRadius),MediumRadius,20,95),
            LargeRadius=Read(nameof(LargeRadius),LargeRadius,20,95),
            TrialSpacing=Read(nameof(TrialSpacing),TrialSpacing,2,5),
            TrialDelayMs=Read(nameof(TrialDelayMs),TrialDelayMs,100,10000),
            TrialSurface=Flag(nameof(TrialSurface),TrialSurface),
            SmallHull=Hull(nameof(SmallHull),SmallHull), MediumHull=Hull(nameof(MediumHull),MediumHull),
            LargeHull=Hull(nameof(LargeHull),LargeHull),
            Base=Flag(nameof(Base),Base), Fleet=Flag(nameof(Fleet),Fleet), Reveal=Flag(nameof(Reveal),Reveal),
            Tanks=Read(nameof(Tanks),Tanks,0,10), Credits=Read(nameof(Credits),Credits,0,999999),
            Seed=Read(nameof(Seed),Seed,0,1000000), Trees=Read(nameof(Trees),Trees,0,200),
            VolcanoSharesDesertWeather=Flag(nameof(VolcanoSharesDesertWeather),VolcanoSharesDesertWeather),
            VolcanoScale=Read(nameof(VolcanoScale),VolcanoScale,35,70),
            MountainScale=Read(nameof(MountainScale),MountainScale,35,70),
            LavaRate=Read(nameof(LavaRate),LavaRate,0,30), AshDensity=Read(nameof(AshDensity),AshDensity,0,150)
        };
    }
}

public sealed partial class Ra2Game
{
    private bool InFrontier {get;set;}
    private FrontierRules _frontierRules=new();
    private FrontierCity? _frontierCity;
    private (string Label,int X,int Y)[] _frontierViews=[];
    private int _frontierView;
    private bool _frontierFolded;
    private float _frontierOldZoom;

    private MapFile GenerateFrontier()
    {
        var catalogs=Array.ConvertAll(_zoneCatalogs,t=>t??throw new InvalidDataException("五境前哨缺少剧场瓦片"));
        _frontierCity=new FrontierCity(catalogs[ZoneTemperate]);
        return FrontierMap.Generate(catalogs,_frontierCity,_frontierRules,out _labCorners,_plateaus);
    }

    private void PopulateFrontier()
    {
        _frontierCity?.Block(_world);
        PrepareFrontierRanges();
        _world.Fog.FullVisibility=_frontierRules.Reveal;
        FrontierMap.Deploy(_world,_playerFaction,_frontierRules,_volcanoPatrol,Ember?.Camp,_frontierSession!=null);
    }

    private void ConfigureFrontierGround()
    {
        for(int zone=0;zone<ZoneCount;zone++)
        {
            if(_groundViews[zone] is not {} view)continue;
            view.MapRamps=_mapRamps;
            view.GeneratedCorners=_labCorners;
            view.Geography=_matchLandscape;
            if(!RemasterSkirmish)continue;
            view.Landscape=_matchLandscape;
            if(MatchArt.Mountains)
                view.UseSkirmishMountains(zone switch {0=>"des",2=>"sno",_=>"tem"},
                    MatchArt.MountainStrength,MountainTerrain,_map!,0,MatchArt.PeakWidth);
        }
    }

    private bool? FrontierTree(int x,int y)
    {
        if(_inlet?.Reserved(x,y)==true || FrontierMap.KeepClear(x,y) || FrontierMap.DistanceFromVent(x,y)<20 || InVolcanoApron(x,y))return null;
        float chance=TerrainZoneAt(x,y) switch
        {
            ZoneDesert => FrontierMap.Shore(x-y,x+y-2*FrontierMap.Center)<9 ? .32f : .064f,
            ZoneSnow => .29f,
            _ => .41f
        };
        return ClusterNoise(x,y)>.49f &&
            Hash01(x*3+11+_frontierRules.Seed,y*5+17)<chance*(_frontierRules.Trees*.01f);
    }

    private void FocusFrontier(int index)
    {
        _lavaView=0;
        _navalView=-1;
        _frontierView=(uint)index<_frontierViews.Length?index:0;
        if(Ember is {} layout)
        {
            PositionEmber(layout.Looks[_frontierView]);
            return;
        }
        var (_,x,y)=_frontierViews[_frontierView];
        // 看全十字街区和屋顶轮廓，山体上方保留烟柱空间。
        float span=_frontierView switch { 3=>1880, 4=>_frontierCaldera==null?1500:Math.Max(1580,1550*_frontierCaldera.Anchor.Scale), 2=>1430, 8=>890, 9=>1300, >=6=>1050, _=>1250 };
        _zoom=Math.Clamp(Math.Min(SidebarLeft/span,Height/(span*.6f)),.55f,_frontierView==8?2f:1.7f);
        FocusPosition(x,y,SidebarLeft*.50f);
        if(_frontierView==4 && _frontierCaldera is {} land)
        {
            _cameraY+=80*land.Anchor.Scale*Zoom;
            ClampCamera();
        }
        if(_frontierView>=FrontierMap.LandViews.Length)
            Console.WriteLine($"Frontier {_frontierViews[_frontierView].Label} {x},{y} {_waterDepth[x,y].Kind} depth={_waterDepth.DepthAt(x+.5f,y+.5f):F2} bed={_waterDepth[x,y].Bed}");
    }

    private bool ShowFrontierBar=>InFrontier && !_observing && !_optionsOpen && !(FlightUI && _avHidden);
    private float FrontierStep=>Math.Clamp((SidebarLeft-42)/(_frontierViews.Length+1),46,62);
    private float FrontierLeft=>(SidebarLeft-FrontierStep*(_frontierViews.Length+1))/2;
    private float FrontierTop=>FrontierLeft<510?67:16;
    private const int FrontierBarHeight=35;
    private float FrontierHudBottom=>!ShowFrontierBar || _frontierFolded ? 0 :
        NavalButtons ? NavalReadoutTop+26 : FrontierTop+FrontierBarHeight;
    private int FrontierHit()
    {
        if (!ShowFrontierBar) return -1;
        if (NavalButtons && Input.MouseY>=NavalBarTop && Input.MouseY<NavalBarTop+33)
        {
            int index2=(int)MathF.Floor((Input.MouseX-NavalLeft)/NavalStep);
            if ((uint)index2<NavalLabels.Length) return _frontierViews.Length+1+index2;
        }
        if(Input.MouseY<FrontierTop || Input.MouseY>=FrontierTop+FrontierBarHeight)return -1;
        int index=(int)MathF.Floor((Input.MouseX-FrontierLeft)/FrontierStep);
        return index==_frontierViews.Length || !_frontierFolded && (uint)index<_frontierViews.Length ? index:-1;
    }
    private bool ClickFrontier()
    {
        int i=FrontierHit();
        if(i<0)return false;
        if(i>_frontierViews.Length) BeginNavalTrial(i-_frontierViews.Length-1);
        else if(i==_frontierViews.Length)_frontierFolded=!_frontierFolded;
        else if(i==4 && i==_frontierView && _frontierCaldera?.Settings.Cycle==true)NextLavaView();
        else FocusFrontier(i);
        return true;
    }
    private void DrawFrontierBar()
    {
        int hit=FrontierHit(),count=_frontierViews.Length;
        if (NavalButtons) DrawNavalButtons(hit-count-1);
        float step=FrontierStep,top=FrontierTop;
        for(int i=_frontierFolded?count:0;i<=count;i++)
        {
            var text=i==count?(_frontierFolded?"定位":"收起"):_frontierViews[i].Label;
            float x=FrontierLeft+i*step;
            bool hot=hit==i,active=i==_frontierView;
            bool fire=Ember!=null;
            if(fire) Renderer.Fill(x,top,step-1,FrontierBarHeight,hot?.34f:.115f,hot?.145f:.072f,.067f,.93f);
            else Renderer.Fill(x,top,step-1,FrontierBarHeight,.025f,hot?.25f:.105f,hot?.29f:.15f,.89f);
            if(active||hot) Renderer.Fill(x,top+32,step-1,3,fire?1:.4f,fire?.56f:.89f,fire?.17f:.8f,1f);
            UiText.Draw(Renderer,text,x+(step-UiText.Measure(text,16).Width)*.5f,top+7,16,
                active?(fire?((byte)255,(byte)199,(byte)119):((byte)131,(byte)255,(byte)218)):((byte)218,(byte)235,(byte)241));
        }
    }
}
#endif
