#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.App;

internal sealed record PowerMeterRules
{
    public static PowerMeterRules Active { get; set; } = new();
    public int RangeMW { get; init; } = 500;
    public int HeadroomMW { get; init; } = 100;
    public int TravelMs { get; init; } = 520;
    public int WarningMs { get; init; } = 1050;
    public int TrailMs { get; init; } = 680;

    public PowerMeterRules Apply(Dictionary<string,Dictionary<string,string>> sections)
    {
        if(!sections.TryGetValue("AlliedPowerMeter",out var row))return this;
        int Read(string key,int fallback,int lo,int hi)=>
            int.TryParse(row.GetValueOrDefault(key),out int n)?Math.Clamp(n,lo,hi):fallback;
        return this with
        {
            RangeMW=Read(nameof(RangeMW),RangeMW,50,100000),
            HeadroomMW=Read(nameof(HeadroomMW),HeadroomMW,0,10000),
            TravelMs=Read(nameof(TravelMs),TravelMs,0,3000),
            WarningMs=Read(nameof(WarningMs),WarningMs,0,5000),
            TrailMs=Read(nameof(TrailMs),TrailMs,0,3000)
        };
    }
}

internal readonly record struct GridReading(int Production,int Load,bool Powered,bool Blackout)
{
    public int Supply=>Blackout?0:Production;
    public int Balance=>Supply-Load;
}

// Values are in MW. The scale follows the same transition as both pointers,
// so resizing the rail or crossing a scale boundary never restarts the animation.
internal sealed class AlliedPowerMeter
{
    public GridReading Grid {get;private set;}
    public float Output {get;private set;}
    public float Demand {get;private set;}
    public float Range {get;private set;}=1;
    public float PreviousOutput {get;private set;}
    public float PreviousDemand {get;private set;}
    public float Trail {get;private set;}
    public bool Moving {get;private set;}
    private float _fromOutput,_fromDemand,_fromRange,_targetRange,_ageMs;
    private bool _started;

    public void Step(GridReading grid,float dt,PowerMeterRules rules,bool motion)
    {
        float range=Math.Max(rules.RangeMW,Math.Max(grid.Supply,grid.Load)+(float)rules.HeadroomMW);
        if(!_started||grid!=Grid||range!=_targetRange)
        {
            if(!_started)Range=range;
            _fromOutput=Output;
            _fromDemand=Demand;
            PreviousOutput=Output/Range;
            PreviousDemand=Demand/Range;
            _fromRange=Range;
            _targetRange=range;
            _ageMs=0;
            _started=true;
            Grid=grid;
        }
        _ageMs=motion?Math.Min(10000,_ageMs+Math.Max(0,dt)*1000):10000;
        Moving=_ageMs<rules.TravelMs;
        float u=Moving?_ageMs/rules.TravelMs:1;
        float eased=u*u*(3-2*u);
        Output=_fromOutput+(grid.Supply-_fromOutput)*eased;
        Demand=_fromDemand+(grid.Load-_fromDemand)*eased;
        Range=_fromRange+(range-_fromRange)*eased;
        Trail=rules.TrailMs==0?0:Math.Max(0,1-_ageMs/rules.TrailMs);
    }

    // powerp.shp frames: empty, spare, buffer, consumed, silver.
    internal static int Cell(int i,int output,int demand,int bufferEnd)
        =>i>=output?0:i<demand?3:i<bufferEnd?2:1;

    internal static float Pulse(float seconds,int periodMs,int layers)
        =>layers==0||periodMs==0?0:.5f-.5f*MathF.Cos(seconds*(MathF.Tau*1000/periodMs));
}
#endif
