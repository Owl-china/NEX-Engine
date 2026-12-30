#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.Core;

/// <summary>每个气候区独立抽取，不消耗战斗随机数。时钟取自游戏昼夜相位。</summary>
public sealed class WeatherScheduler
{
    readonly Random random;
    WeatherTimetable? rules;
    WeatherClimate site;
    bool hasLand,hasWater,running;
    WeatherType main;
    WeatherMembers members;
    float intensity,eventLeft;
    Vector3 powers,remaining;
    readonly double[] ready=new double[Enum.GetValues<WeatherType>().Length];
    double clock,gapLeft;

    public static int WarningSeconds=>WeatherEvents.Schedule.Settings.WarningSeconds;
    public WeatherWarning? Warning {get;private set;}
    public WeatherWarning? Forecast=>rules==null?null:
        running?new(WeatherType.Clear,(int)Math.Ceiling(eventLeft)):
        main==WeatherType.Clear?null:new(main,(int)Math.Ceiling(gapLeft),members);
    internal bool ColumnReserved=>WeatherEvents.Find(main)?.Vortex==true ||
        WeatherEvents.Find(members.A)?.Vortex==true || WeatherEvents.Find(members.B)?.Vortex==true ||
        WeatherEvents.Find(members.C)?.Vortex==true;
    bool Warn(WeatherTimetable table)=>table[main].Warn || table[members.A].Warn ||
        table[members.B].Warn || table[members.C].Warn;

    public WeatherScheduler(int? seed=null)=>random=seed is int n?new Random(n):new Random();

    // Deadlines are region-local simulation seconds. Moving the camera, locking the sun
    // or reloading an INI cannot remove the cooldown or let the pre-warning start early.
    void Finish(WeatherType type,float power)
    {
        if(type==WeatherType.Clear || rules==null || rules[type].CooldownSeconds<=0)return;
        ready[(int)type]=clock+rules[type].CooldownSeconds+WeatherState.FadeSeconds(power);
    }
    void EndEvent()
    {
        if(!running)return;
        Finish(main,intensity);
        for(int i=0;i<WeatherMembers.Capacity;i++)Finish(members[i],powers[i]);
        running=false;
    }
    public void Reset()
    {
        EndEvent();
        rules=null;
        main=WeatherType.Clear;
        members=default;
        powers=remaining=default;
        gapLeft=eventLeft=0;
        Warning=null;
    }

    float Sample(float min,float max)=>min+(float)random.NextDouble()*(max-min);
    void Plan(float gap,float hour,float rate,bool columns)
    {
        var timetable=rules!;
        Warning=null;
        gapLeft=Math.Max(gap,timetable.Settings.WarningSeconds);
        float start=WeatherTimetable.Wrap(hour+(float)gapLeft*rate);
        var future=clock+gapLeft;
        main=timetable.Pick(random,site,hasLand,hasWater,start,columns,rate,ready,future);
        members=main==WeatherType.Clear ? default :
            timetable.Accompany(main,site,hasLand,hasWater,start,random.Next(100),columns,rate,ready,future);
    }

    public WeatherRequest? Update(float dt,string? theaterExtension,bool land=true,bool water=true,
        float hour=12,float hoursPerSecond=0)=>Update(dt,WeatherClimates.From(theaterExtension),
            land,water,hour,hoursPerSecond,true);

    public WeatherRequest? Update(float dt,WeatherClimate climate,bool land,bool water,
        float hour,float hoursPerSecond,bool columns=true)
    {
        dt=MathF.Max(0,dt);
        clock+=dt;
        var active=WeatherEvents.Schedule;
        var config=active.Settings;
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
                EndEvent();
                Plan(Sample(config.GapMin,config.GapMax),hour,hoursPerSecond,columns);
                return new(WeatherType.Clear,0);
            }
            bool changed=false;
            for(int i=0;i<WeatherMembers.Capacity;i++)
            {
                var t=members[i];
                if(t==WeatherType.Clear)continue;
                remaining[i]-=dt;
                if(remaining[i]>0 && active[t].InWindow(site,hour))continue;
                Finish(t,powers[i]);
                powers[i]=0;
                members=members.With(i,WeatherType.Clear);
                changed=true;
            }
            return changed?new WeatherRequest(main,intensity,members,powers):null;
        }
        gapLeft-=dt;
        int warning=config.WarningSeconds;
        if(warning>0 && gapLeft<=warning && Warn(active))
        {
            if(Warning==null)gapLeft=warning;
            Warning=new(main,(int)Math.Ceiling(gapLeft),members);
        }
        if(gapLeft>0)return null;
        Warning=null;
        if(main==WeatherType.Clear || clock<ready[(int)main] || active.Weight(main,site,land,water,hour,columns)==0)
        {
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
        powers=remaining=default;
        for(int i=0;i<WeatherMembers.Capacity;i++)
        {
            var child=members[i];
            if(child==WeatherType.Clear)continue;
            if(clock>=ready[(int)child] && active.Weight(child,site,land,water,hour,columns)>0)
            {
                var t=active[child];
                powers[i]=Sample(t.MinIntensity,t.MaxIntensity);
                remaining[i]=Math.Min(eventLeft,Duration(t,powers[i]));
                if(remaining[i]>0)continue;
            }
            powers[i]=0;
            members=members.With(i,WeatherType.Clear);
        }
        running=true;
        return new(main,intensity,members,powers);
    }
}
#endif
