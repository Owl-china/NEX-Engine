#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;

namespace Nex.App;

internal enum RadarFeed { Standby, Online, Rain, Storm, Sand, Jammed, Reserve, Blackout, Destroyed, Boot }

internal sealed record AlliedRadarRules
{
    public static AlliedRadarRules Active { get; set; } = new();
    public bool Enabled { get; init; } = true;
    public int ReservePct { get; init; } = 15;
    public int RefreshMs { get; init; } = 715;
    public int CollapseMs { get; init; } = 1130;
    public int BootMs { get; init; } = 3410;
    public int JamMs { get; init; } = 830;
    public int StormMs { get; init; } = 4400;
    public int DropPct { get; init; } = 45;
    public int FirstAtMs { get; init; } = 1500;
    public int FirstForMs { get; init; } = 950;
    public int SecondAtMs { get; init; } = 3660;
    public int SecondForMs { get; init; } = 390;
    private Dictionary<WeatherType,RadarFeed> Effects { get; init; } = new()
    {
        [WeatherType.HeavyRain]=RadarFeed.Rain, [WeatherType.Rainstorm]=RadarFeed.Rain,
        [WeatherType.Storm]=RadarFeed.Storm, [WeatherType.Sandstorm]=RadarFeed.Sand,
        [WeatherType.ElectromagneticStorm]=RadarFeed.Jammed
    };

    public AlliedRadarRules Apply(Dictionary<string,Dictionary<string,string>> sections)
    {
        if(!sections.TryGetValue("AlliedRadar",out var row))return this;
        int Number(string name,int old,int min,int max)=>int.TryParse(row.GetValueOrDefault(name),out int v)?Math.Clamp(v,min,max):old;
        var effects=new Dictionary<WeatherType,RadarFeed>(Effects);
        foreach(var type in Enum.GetValues<WeatherType>())
            if(Enum.TryParse<RadarFeed>(row.GetValueOrDefault(type.ToString()),true,out var effect)
                && effect is RadarFeed.Online or RadarFeed.Rain or RadarFeed.Sand or RadarFeed.Storm or RadarFeed.Jammed)
                effects[type]=effect;
        return this with
        {
            Enabled=row.GetValueOrDefault(nameof(Enabled))?.Trim().ToLowerInvariant() switch
            { "yes" or "true" or "1"=>true,"no" or "false" or "0"=>false,_=>Enabled },
            ReservePct=Number(nameof(ReservePct),ReservePct,0,100),
            RefreshMs=Number(nameof(RefreshMs),RefreshMs,100,5000),
            CollapseMs=Number(nameof(CollapseMs),CollapseMs,100,5000),
            BootMs=Number(nameof(BootMs),BootMs,0,15000),
            JamMs=Number(nameof(JamMs),JamMs,0,5000),
            DropPct=Number(nameof(DropPct),DropPct,0,100),
            StormMs=Number(nameof(StormMs),StormMs,500,60000),
            FirstAtMs=Number(nameof(FirstAtMs),FirstAtMs,0,60000),
            FirstForMs=Number(nameof(FirstForMs),FirstForMs,0,60000),
            SecondAtMs=Number(nameof(SecondAtMs),SecondAtMs,0,60000),
            SecondForMs=Number(nameof(SecondForMs),SecondForMs,0,60000),
            Effects=effects
        };
    }

    public bool InReserve(int supply,int load)=>ReservePct>0 && load>0 && supply>0 &&
        (supply-load)*100L<=supply*(long)ReservePct;

    public RadarFeed Weather(WeatherType type)=>Effects.GetValueOrDefault(type,RadarFeed.Online);
}

// One sample drives both the display and the input handlers. No gameplay or weather RNG.
internal sealed class AlliedRadarSignal
{
    public RadarFeed Feed { get; private set; }
    public float Ms { get; private set; }
    public bool Online { get; private set; }
    public bool WasLive { get; private set; }
    public bool HadStation { get; private set; }
    public float StormPhase { get; private set; }
    public float Intensity { get; private set; }
    public void Update(AlliedRadarRules rules,float dt,RadarPower power,int frames,bool grid,int supply,int load,
        WeatherState weather,bool manualJam)
    {
        bool hardwareReady=power.IsMapReady(frames);
        var weatherFeed=weather.IsActive?rules.Weather(weather.Type):RadarFeed.Online;
        Intensity=manualJam?1:weather.Intensity;
        if(!manualJam && weather.ElectricIntensity>0 && weather.Type!=WeatherType.ElectromagneticStorm)
        {
            var interference=rules.Weather(WeatherType.ElectromagneticStorm);
            if(interference==RadarFeed.Jammed || weatherFeed==RadarFeed.Online && interference!=RadarFeed.Online)
            {
                weatherFeed=interference;
                Intensity=weather.ElectricIntensity;
            }
        }
        RadarFeed next;
        if(!grid)next=RadarFeed.Blackout;
        else if(!power.IsPowered)next=HadStation?RadarFeed.Destroyed:RadarFeed.Standby;
        else if(!hardwareReady||power.BootElapsed*1000<rules.BootMs)next=RadarFeed.Boot;
        else if(manualJam||weatherFeed==RadarFeed.Jammed&&Intensity*100>=rules.DropPct)next=RadarFeed.Jammed;
        else if(weatherFeed==RadarFeed.Storm)next=RadarFeed.Storm;
        else if(rules.InReserve(supply,load))next=RadarFeed.Reserve;
        else next=weatherFeed==RadarFeed.Jammed?RadarFeed.Storm:weatherFeed;

        if(Feed!=next)
        {
            WasLive=Online;
            Feed=next;
            Ms=0;
        }
        else Ms+=dt*1000;
        if(Feed==RadarFeed.Boot)Ms=power.BootElapsed*1000;
        HadStation|=power.IsPowered;
        StormPhase=Ms%rules.StormMs;
        bool pulse=Feed==RadarFeed.Storm && Intensity*100>=rules.DropPct &&
            (StormPhase>=rules.FirstAtMs && StormPhase<rules.FirstAtMs+rules.FirstForMs ||
             StormPhase>=rules.SecondAtMs && StormPhase<rules.SecondAtMs+rules.SecondForMs);
        Online=Feed is RadarFeed.Online or RadarFeed.Rain or RadarFeed.Sand or RadarFeed.Reserve ||
            Feed==RadarFeed.Storm&&!pulse;
    }
}
#endif
