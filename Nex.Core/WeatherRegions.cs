#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

/// <summary>A region has a persistent sky and forecast even when nobody is looking at it.</summary>
public sealed class RegionalWeather
{
    internal RegionalWeather(WeatherClimate climate,WeatherState state,int? seed)
    {
        Climate=climate;
        Sky=state;
        Schedule=new(seed);
    }
    public WeatherClimate Climate {get;}
    public WeatherState Sky {get;}
    public WeatherScheduler Schedule {get;}
    public bool HasLand {get;internal set;}
    internal int LargestWaterPatch;
    public bool HasOpenWater=>LargestWaterPatch>=WeatherEvents.Schedule.Settings.OpenWaterCells;
}

/// <summary>Topology is fixed for the map lifetime. Land/water is evaluated from the simulation grid.</summary>
public sealed class WeatherRegions
{
    readonly GameWorld world;
    readonly bool[]? playable;
    readonly WeatherClimate[]? cells;
    readonly RegionalWeather?[] regions=new RegionalWeather?[Enum.GetValues<WeatherClimate>().Length];
    readonly RegionalWeather[] present;
    RegionalWeather? column;
    public RegionalWeather Default {get;}
    public bool Mixed=>present.Length>1;
    public IReadOnlyList<RegionalWeather> All {get;}
    public bool Manual {get;private set;}
    public WeatherState ColumnSky=>column?.Sky??Default.Sky;
    public WeatherClimate? ColumnClimate=>column?.Climate;
    public bool Damaging {get;private set;}
    internal WeatherRegions(GameWorld w,WeatherClimate main,bool[]? mask,Func<int,int,WeatherClimate>? terrain,int? seed)
    {
        world=w;
        playable=mask;
        if(mask!=null && mask.Length!=w.Width*w.Height)throw new ArgumentException("Weather map size mismatch");
        if(terrain!=null)cells=new WeatherClimate[w.Width*w.Height];
        var active=new List<RegionalWeather>();
        RegionalWeather Add(WeatherClimate region)
        {
            var zone=new RegionalWeather(region,region==main?w.Weather:new WeatherState(),
                seed.HasValue?unchecked(seed.Value+(int)region*7919):null);
            regions[(int)region]=zone;
            active.Add(zone);
            return zone;
        }
        Default=Add(main);
        for(int y=0;y<w.Height;y++)
        for(int x=0;x<w.Width;x++)
        {
            int i=x+y*w.Width;
            var site=terrain?.Invoke(x,y)??main;
            if(cells!=null)cells[i]=site;
            if(playable!=null && !playable[i])continue;
            var z=regions[(int)site]??Add(site);
            if(w.TerrainAt(x,y)!=TerrainType.Water)z.HasLand=true;
            else if(z.LargestWaterPatch<9)z.LargestWaterPatch=Math.Max(z.LargestWaterPatch,WaterPatch(x,y));
        }
        present=active.ToArray();
        All=Array.AsReadOnly(present);
    }

    int WaterPatch(int x,int y)
    {
        int count=0;
        for(int j=Math.Max(0,y-1);j<=Math.Min(y+1,world.Height-1);j++)
        for(int i=Math.Max(0,x-1);i<=Math.Min(x+1,world.Width-1);i++)
            if((playable==null || playable[i+j*world.Width]) && world.TerrainAt(i,j)==TerrainType.Water)count++;
        return count;
    }
    public RegionalWeather? For(WeatherClimate site)=>regions[(int)site];
    public RegionalWeather At(int x,int y)
    {
        if(cells==null || (uint)x>=world.Width || (uint)y>=world.Height)return Default;
        return regions[(int)cells[x+y*world.Width]]??Default;
    }
    internal bool CanPlace(int x,int y,bool water)
    {
        if(Manual && column==null)return true; // single-effect preview may target any valid surface
        if(column!=null && column!=At(x,y))return false;
        return !water || WaterPatch(x,y)>=WeatherEvents.Schedule.Settings.OpenWaterCells;
    }
    bool ColumnsFree(RegionalWeather owner)
    {
        if(!Mixed)return true;
        // Reserve both fields for a single storm system, including its warning period.
        foreach(var z in present)
            if(z!=owner && (z.Schedule.ColumnReserved || z.Sky.ColumnType!=WeatherType.Clear))return false;
        return true;
    }
    public void Advance(float dt,float hour,float hoursPerSecond)
    {
        if(Manual)
        {
            Manual=false;
            foreach(var z in present)
            {
                z.Schedule.Reset();
                z.Sky.Set(WeatherType.Clear);
            }
        }
        column=null;
        foreach(var z in present)
        {
            var change=z.Schedule.Update(dt,z.Climate,z.HasLand,z.HasOpenWater,hour,hoursPerSecond,ColumnsFree(z));
            if(change is {} request)z.Sky.Set(request);
            if(z.Sky.ColumnType!=WeatherType.Clear)column=z;
        }
    }
    internal void ManualWeather(WeatherRequest change)
    {
        Manual=true;
        column=null;
        foreach(var z in present)
        {
            z.Schedule.Reset();
            var table=WeatherEvents.Schedule;
            if(!table.Permits(z.Climate,change.Type))
            {
                z.Sky.Set(WeatherType.Clear);z.Sky.SnapToTarget();
            }
            else
            {
                var extras=change.Members;
                var group=table.GroupFor(change.Type,z.Climate);
                for(int i=0;i<WeatherMembers.Capacity;i++)
                {
                    var t=extras[i];
                    if(t==WeatherType.Clear)continue;
                    if(group==null || !group.Value.Members.Contains(t) || !table.Permits(z.Climate,t) ||
                       table[t].Tickets(z.Climate)==0 || (table[t].Column && !(table[t].Water?z.HasOpenWater:z.HasLand)))
                        extras=extras.With(i,WeatherType.Clear);
                }
                z.Sky.Set(change with {Members=extras});
                if(extras!=default && z.Sky.ColumnType!=WeatherType.Clear)column=z;
            }
        }
        CheckDamage();
    }
    internal void Snap()
    {
        foreach(var z in present)z.Sky.SnapToTarget();
        CheckDamage();
    }
    internal void Update(float dt)
    {
        foreach(var z in present)
        {
            if(!ReferenceEquals(z,Default))z.Sky.WindDirection=Default.Sky.WindDirection;
            z.Sky.Update(dt);
        }
        CheckDamage();
    }
    void CheckDamage()
    {
        Damaging=false;
        foreach(var z in present)
            if(z.Sky.Type is WeatherType.Hail or WeatherType.AcidRain && z.Sky.Intensity>.01f){Damaging=true;break;}
    }
}

public sealed partial class GameWorld
{
    public WeatherRegions? Climates {get;private set;}
    public void ConfigureClimates(WeatherClimate main,bool[]? playable=null,
        Func<int,int,WeatherClimate>? terrain=null,int? seed=null)
    {
        Climates=new(this,main,playable,terrain,seed);
        Vortex.LimitTo(playable);
    }
    public WeatherState WeatherAt(float x,float y)=>Climates?.At((int)x,(int)y).Sky??_weather;
    public WeatherState ColumnWeather=>Climates?.ColumnSky??_weather;
    public void SetWeather(WeatherRequest request)
    {
        if(Climates is {} map)map.ManualWeather(request);
        else _weather.Set(request);
    }
    public void SnapWeather()
    {
        if(Climates is {} map)map.Snap();else _weather.SnapToTarget();
    }
    public float WindStrengthAt(float x,float y)
    {
        var sky=WeatherAt(x,y);
        return WindForces.Strength(sky.Type,sky.Intensity);
    }
}
#endif
