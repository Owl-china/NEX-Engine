#if NEX_BETA
using System;

namespace Nex.Core;

/// <summary>每个气候区独立抽取，不消耗战斗随机数。时钟取自游戏昼夜相位。</summary>
public sealed class WeatherScheduler
{
    readonly Random random;
    WeatherTimetable? rules;
    WeatherClimate site;
    bool hasLand,hasWater,running;
    WeatherType main,companion;
    float intensity,eventLeft,companionLeft;
    double gapLeft;
    public static int WarningSeconds=>WeatherEvents.Schedule.Settings.WarningSeconds;
    public WeatherWarning? Warning {get;private set;}
    public WeatherWarning? Forecast=>rules==null?null:
        running?new(WeatherType.Clear,(int)Math.Ceiling(eventLeft)):
        main==WeatherType.Clear?null:new(main,(int)Math.Ceiling(gapLeft),companion);

    internal bool ColumnReserved=>WeatherEvents.Find(main)?.Vortex==true || WeatherEvents.Find(companion)?.Vortex==true;
    public WeatherScheduler(int? seed=null)=>random=seed is int n?new Random(n):new Random();

    public void Reset()
    {
        rules=null;
        main=companion=WeatherType.Clear;
        running=false;
        gapLeft=eventLeft=companionLeft=0;
        Warning=null;
    }

    float Sample(float min,float max)=>min+(float)random.NextDouble()*(max-min);
    void Plan(float gap,float hour,float rate,bool columns)
    {
        var timetable=rules!;
        Warning=null;
        running=false;
        gapLeft=Math.Max(gap,timetable.Settings.WarningSeconds);
        float start=WeatherTimetable.Wrap(hour+(float)gapLeft*rate);
        main=timetable.Pick(random,site,hasLand,hasWater,start,columns,rate);
        companion=main==WeatherType.Clear ? WeatherType.Clear :
            timetable.Accompany(main,site,hasLand,hasWater,start,random.Next(100),columns,rate);
    }

    // The four-argument API remains available to reference tools; callers with a clock
    // pass both values. A locked hour has rate zero and still permits events to expire.
    public WeatherRequest? Update(float dt,string? theaterExtension,bool land=true,bool water=true,
        float hour=12,float hoursPerSecond=0)=>Update(dt,WeatherClimates.From(theaterExtension),
            land,water,hour,hoursPerSecond,true);

    public WeatherRequest? Update(float dt,WeatherClimate climate,bool land,bool water,
        float hour,float hoursPerSecond,bool columns=true)
    {
        dt=MathF.Max(0,dt);
        var active=WeatherEvents.Schedule;
        var config=active.Settings;
        // Reloading unrelated art, unit or audio settings should not restart the weather.
        if(rules!=null && rules!=active && rules.SameSchedule(active))rules=active;
        if(rules!=active || climate!=site || hasLand!=land || hasWater!=water)
        {
            bool stop=running;
            Reset();
            rules=active;
            site=climate;hasLand=land;hasWater=water;
            if(climate!=WeatherClimate.Lunar && config.Enabled)
                Plan(Sample(config.FirstGapMin,config.FirstGapMax),hour,hoursPerSecond,columns);
            if(stop)return new(WeatherType.Clear,0);
        }
        if(site==WeatherClimate.Lunar || !config.Enabled)return null;
        if(running)
        {
            eventLeft-=dt;
            if(eventLeft<=0 || !active[main].InWindow(site,hour))
            {
                Plan(Sample(config.GapMin,config.GapMax),hour,hoursPerSecond,columns);
                return new(WeatherType.Clear,0);
            }
            if(companion!=WeatherType.Clear)
            {
                companionLeft-=dt;
                if(companionLeft<=0 || !active[companion].InWindow(site,hour))
                {
                    companion=WeatherType.Clear;
                    return new(main,intensity);
                }
            }
            return null;
        }
        gapLeft-=dt;
        int warning=config.WarningSeconds;
        if(warning>0 && gapLeft<=warning && (active[main].Warn || active[companion].Warn))
        {
            if(Warning==null)gapLeft=warning;
            Warning=new(main,(int)Math.Ceiling(gapLeft),companion);
        }
        if(gapLeft>0)return null;
        Warning=null;
        if(main==WeatherType.Clear || active.Weight(main,site,land,water,hour,columns)==0)
        {
            // A clear draw extends the calm interval once. It never disables future draws.
            var clear=active[WeatherType.Clear];
            Plan(Sample(clear.MinSeconds,clear.MaxSeconds),hour,hoursPerSecond,columns);
            return null;
        }
        float Duration(WeatherTiming t,float strength)
        {
            float untilClose=t.Remaining(site,hour,hoursPerSecond)-WeatherState.FadeSeconds(strength);
            return Math.Min(Sample(t.MinSeconds,t.MaxSeconds),untilClose);
        }
        var pattern=active[main];
        intensity=Sample(pattern.MinIntensity,pattern.MaxIntensity);
        eventLeft=Duration(pattern,intensity);
        if(eventLeft<=0)
        {
            Plan(Sample(config.GapMin,config.GapMax),hour,hoursPerSecond,columns);
            return null;
        }
        float second=0;
        if(companion!=WeatherType.Clear && active.Weight(companion,site,land,water,hour,columns)>0)
        {
            var pattern2=active[companion];
            second=Sample(pattern2.MinIntensity,pattern2.MaxIntensity);
            companionLeft=Math.Min(eventLeft,Duration(pattern2,second));
            if(companionLeft<=0)companion=WeatherType.Clear;
        }
        else companion=WeatherType.Clear;
        running=true;
        return new(main,intensity,companion,companion==WeatherType.Clear?0:second);
    }
}
#endif
