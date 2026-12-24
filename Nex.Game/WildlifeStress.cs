#if NEX_BETA
using System;
using System.Diagnostics;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // Opt-in only. The normal perf map and skirmish keep their own owners, AI and clock.
    private static readonly bool EcoStressRequested=Environment.GetEnvironmentVariable("NEX_ECO_STRESS")=="1";
    private bool EcoStress=>_flatPerf&&_launchMode=="perf"&&EcoStressRequested;
    private readonly bool _ecoTrace=Environment.GetEnvironmentVariable("NEX_ECO_TRACE")=="1";
    private SkirmishAi[]? _ecoAi;
    private int _ecoFrames;
    private readonly int _ecoSlots=int.TryParse(Environment.GetEnvironmentVariable("NEX_ECO_SLOTS"),out int slots)
        ?Math.Clamp(slots,1,30):1;
    private long _ecoLastFrame,_ecoUpdateTicks,_ecoDrawTicks;
    private void SetupEcoStress()
    {
        var faction=_playerFaction==Faction.Soviet?Faction.Allied:Faction.Soviet;
        _world.Fog.RevealAll();
        _ecoAi=new SkirmishAi[8];
        for(int i=0;i<8;i++)
        {
            _ecoAi[i]=new SkirmishAi(_world,i+1,faction,AiDifficulty.Hard);
            var yard=faction==Faction.Soviet?BuildingCatalog.SovietConstructionYardDef:BuildingCatalog.ConstructionYardDef;
            int x=6+(_mapSize-16)*(i%4)/3,y=i<4?5:_mapSize-10;
            _world.PlaceStructure(yard.Type,i+1,x,y,yard.Width,yard.Height,0);
        }
        var plant=faction==Faction.Soviet?BuildingCatalog.SovietPowerPlantDef:BuildingCatalog.PowerPlantDef;
        for(int j=0;j<_mapSize/2-6&&_world.Structures.Count<300;j+=3)
            for(int x=1;x<_mapSize-4&&_world.Structures.Count<300;x+=4)
                for(int b=0;b<2&&_world.Structures.Count<300;b++)
                {
                    int y=b==0?j+12:_mapSize-j-14;
                    if(Math.Abs(y-_mapSize/2)<Math.Ceiling(Math.Sqrt(StressPerSideRequested()))*1.5+3)continue;
                    int owner=1+Math.Min(3,x*4/_mapSize)+b*4;
                    _world.PlaceStructure(plant.Type,owner,x,y,plant.Width,plant.Height,0);
                }
        _zoom=1;
        FocusPosition(_mapSize/2,_mapSize/2,SidebarLeft*.50f);
        Console.WriteLine($"ECO start: units={_world.Units.Count} structures={_world.Structures.Count} ai={_ecoAi.Length}");
        CreateWildlife();
    }
    private void EcoFrame(ref float delta)
    {
        if(_shotPath==null || _mode!=GameMode.Test)return;
        // A/B renders advance the same 60 Hz battle steps regardless of GPU speed.
        delta=BattleClock.Step;
        if(EcoStress && _ecoSlots>1 && _ecoFrames is 90 or 180)
        {
            _zoom=_ecoFrames==90?1.6f:1f;
            FocusPosition(_mapSize/2,_mapSize/2,SidebarLeft*.50f);
        }
        long now=Stopwatch.GetTimestamp();
        if(_ecoLastFrame!=0)
        {
            var w=_wildlife;
            double ms=1000d/Stopwatch.Frequency;
            Console.WriteLine(FormattableString.Invariant($"ECO,{_ecoFrames},{(now-_ecoLastFrame)*ms:F4},{_ecoUpdateTicks*ms:F4},{_ecoDrawTicks*ms:F4},{w?.Population??0},{w?.Active??0},{w?.Visible??0},{w?.Moving??0},{w?.Fleeing??0},{w?.Decisions??0},{w?.Deferred??0},{w?.Scared??0},{w?.Alerts??0},{w?.Bytes??0},{_world.Units.Count},{_world.Structures.Count},{_world.Effects.Count}"));
        }
        _ecoLastFrame=now;_ecoFrames++;
        _ecoUpdateTicks=_ecoDrawTicks=0;
    }
}
#endif
