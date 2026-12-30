#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.App;

internal readonly record struct EffectRange(float Min,float Max)
{
    internal float Pick(float sample)=>float.Lerp(Min,Max,sample);
}

// Repeating triggers on a caller-supplied clock. Each source has an independent
// seed. A missed frame still delivers the original times, including ties.
internal sealed class EffectSchedule<T>(float leadIn,Func<int,float> sample)
{
    internal readonly record struct Tick(T Source,double Due,int Seed);
    sealed class Entry(T source,EffectRange interval,int seed)
    {
        internal readonly T Source=source;
        internal readonly EffectRange Interval=interval;
        internal readonly int Seed=seed;
        internal int Sequence;
    }
    readonly List<Entry> entries=new();
    readonly PriorityQueue<Entry,(double Due,int Order)> queue=new();

    internal void Add(T source,EffectRange interval,int seed)
    {
        if(!(interval.Min>0 && interval.Max>=interval.Min && float.IsFinite(interval.Max)))return;
        entries.Add(new(source,interval,seed));
        Start(entries.Count-1);
    }

    void Start(int i)
    {
        var e=entries[i];
        e.Sequence=0;
        double first=leadIn+sample(unchecked(e.Seed+7))*e.Interval.Pick(sample(unchecked(e.Seed+13)));
        queue.Enqueue(e,(first,i));
    }

    internal void Reset(Action<T> reset)
    {
        queue.Clear();
        for(int i=0;i<entries.Count;i++)
        {
            reset(entries[i].Source);
            Start(i);
        }
    }

    internal bool TryTake(double now,out Tick tick)
    {
        if(!queue.TryPeek(out var e,out var next) || !(next.Due<=now))
        {
            tick=default;
            return false;
        }
        int seed=unchecked(e.Seed+ ++e.Sequence*104729);
        tick=new(e.Source,next.Due,seed);
        double delay=e.Interval.Pick(sample(unchecked(seed+5)));
        queue.DequeueEnqueue(e,(next.Due+delay,next.Order));
        return true;
    }
}

// Build once from the available alternatives. Missing assets carry no weight.
internal sealed class EffectChoices<T>
{
    readonly List<(T Value,int End)> items=new();
    internal int Total { get; private set; }
    internal void Add(T value,int weight)
    {
        if(weight<=0)return;
        Total=checked(Total+weight);
        items.Add((value,Total));
    }
    internal T Pick(float sample)
    {
        float ticket=Total*sample;
        foreach(var item in items)if(ticket<item.End)return item.Value;
        return items[^1].Value;
    }
}

// A stride coprime to the site count visits every index once, without
// shuffling the shared candidates or allocating a temporary list.
internal readonly struct SiteOrder
{
    readonly int count,first,stride;
    internal SiteOrder(int count,float start,float spacing)
    {
        this.count=count;
        first=(int)(start*count);
        stride=1+(int)(spacing*count);
        while(Gcd(stride,count)!=1)stride--;
        static int Gcd(int a,int b)
        {
            while(b!=0)(a,b)=(b,a%b);
            return a;
        }
    }
    internal int this[int i]=>(first+stride*i)%count;
}
#endif
