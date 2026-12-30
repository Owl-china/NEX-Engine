#if NEX_BETA
using System;
using System.Numerics;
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
        _world.ConfigureClimates(primary,_mapCells,frontier?FrontierMap.WeatherZones(_frontierRules):null);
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
    static string SkyLabel(WeatherType main,WeatherMembers members,bool compact=false)
    {
        string text=DeckWeather(main);
        int count=0;
        for(int i=0;i<WeatherMembers.Capacity;i++)
        {
            var t=members[i];
            if(t==WeatherType.Clear)continue;
            count++;
            if(!compact)text+="＋"+DeckWeather(t);
        }
        return compact && count>0?text+"＋"+count+"种":text;
    }
    static string SkyLabel(WeatherState sky)=>SkyLabel(sky.Type,sky.Members);
    static string SkyLabel(WeatherWarning forecast)=>SkyLabel(forecast.Type,forecast.Members);

    internal static WeatherRequest PreviewWeather(string? name)
    {
        var keys=(name??"").Split('+',StringSplitOptions.TrimEntries);
        var (type,intensity)=ParseWeather(keys[0]);
        var table=WeatherEvents.Schedule;
        if(!table[type].Enabled)return new(WeatherType.Clear,0);
        if(WeatherEvents.Find(type) is {} main)intensity=main.Preview;
        WeatherMembers members=default;
        Vector3 powers=default;
        // Explicit previews ignore the percentage but can only combine compatible effects.
        foreach(var group in table.Groups)
        {
            if(group.Main!=type)continue;
            for(int k=1;k<keys.Length;k++)
            {
                var (child,amount)=ParseWeather(keys[k]);
                if(child==WeatherType.Clear || !table[child].Enabled)continue;
                for(int i=0;i<WeatherMembers.Capacity;i++)
                    if(group.Members[i]==child)
                    {
                        members=members.With(i,child);
                        powers[i]=WeatherEvents.Find(child)?.Preview??amount;
                    }
            }
        }
        return new(type,intensity,members,powers);
    }

    void UpdateWeatherSchedule(float dt)
    {
        if(_weatherOption!=null || _weatherLab || FlightUI && _avManual)return;
        float hour=WeatherTimetable.Wrap(12+LightingPhase*24);
        _world.Climates?.Advance(dt,hour,_fixedHour.HasValue?0:24f/DayNightCycle.DayLengthSeconds);
    }
}
#endif
