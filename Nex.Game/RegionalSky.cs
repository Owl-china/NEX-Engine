#if NEX_BETA
using System;
using Nex.Core;
using Nex.Engine;
namespace Nex.App;

public sealed partial class Ra2Game
{
    private void InitializeRegionalWeather()
    {
        // VolcanicTerrain deliberately borrows the TEMPERATE art package. A free-standing
        // volcano elsewhere must never switch the whole map to this climate.
        bool frontier=InFrontier && _volcanic==null;
        WeatherClimate primary=_volcanic!=null?WeatherClimate.Volcanic:
            frontier?WeatherClimate.Temperate:WeatherClimates.From(_theater.Extension);
        _world.VortexWall=_volcanic is {} terrain ? (x,y)=>terrain.At(x,y)==VolcanicTile.Cliff : null;
        _world.ConfigureClimates(primary,_mapCells,frontier?FrontierMap.Climate:null);
        if(_weatherOption!=null)ApplyRequestedWeather();
    }

    RegionalWeather? ViewedRegion
    {
        get
        {
            var areas=_world.Climates;
            if(areas?.Mixed!=true || Zoom<=0)return areas?.Default;
            var (x,y)=ScreenToTile(SidebarLeft*.5f-TileWidth*Zoom*.5f,Height*.5f);
            return areas.At((int)x,(int)y);
        }
    }
    WeatherState LocalWeather=>ViewedRegion?.Sky??_world.Weather;
    readonly WeatherScheduler _uninitializedForecast=new();
    WeatherScheduler _weatherSchedule=>ViewedRegion?.Schedule??_uninitializedForecast;
    static string SkyLabel(WeatherType main,WeatherType companion)=>companion==WeatherType.Clear?
        DeckWeather(main):DeckWeather(main)+"＋"+DeckWeather(companion);
    static string SkyLabel(WeatherState sky)=>SkyLabel(sky.Type,sky.Companion);
    static string SkyLabel(WeatherWarning forecast)=>SkyLabel(forecast.Type,forecast.Companion);

    internal static WeatherRequest PreviewWeather(string? name)
    {
        var keys=(name??"").Split('+',2,StringSplitOptions.TrimEntries);
        var (type,intensity)=ParseWeather(keys[0]);
        var table=WeatherEvents.Schedule;
        if(!table[type].Enabled)return new(WeatherType.Clear,0);
        if(WeatherEvents.Find(type) is {} main)intensity=main.Preview;
        if(keys.Length==2)
        {
            var (child,amount)=ParseWeather(keys[1]);
            foreach(var pair in table.Pairs)
                if(pair.Main==type && pair.Companion==child && table[child].Enabled)
                    return new(type,intensity,child,WeatherEvents.Find(child)?.Preview??amount);
        }
        return new(type,intensity);
    }

    void UpdateWeatherSchedule(float dt)
    {
        if(_weatherOption!=null || _weatherLab || FlightUI && _avManual)return;
        float hour=WeatherTimetable.Wrap(12+LightingPhase*24);
        _world.Climates?.Advance(dt,hour,_fixedHour.HasValue?0:24f/DayNightCycle.DayLengthSeconds);
    }
}
#endif
