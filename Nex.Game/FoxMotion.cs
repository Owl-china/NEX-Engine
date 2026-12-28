#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using Nex.Core;

namespace Nex.App;

// Action names are independent of atlas order. Art supplies frame ranges, the NXA manifest supplies duration and stride.
internal enum WildAct
{
    Idle, Forage, Walk, Run, Scan, Trot, Alert, Glance, Rest, Rise, Drink, Sleep, Startle,
    Swim, Fall, Pounce, Ears, Groom, Feed, Shake, Strike, Listen, Nod, Paw, Toss, Scent,
    Brush, Howl, Swish, Sniff, Rub, Stretch, Fan, Claw, Guard, Probe, Throat, Tuck, Bask,
    Dabble, Preen, Flutter, Drift, Dive, Turn, Gather, Rinse
}

internal sealed record WildClip(string Tag,int Count,float Seconds,float Stride);
internal sealed class WildMotion
{
    private readonly record struct Track(int Start,int Count,float Seconds,float Stride);
    private readonly Track[] _tracks=new Track[Enum.GetValues<WildAct>().Length];
    internal readonly WildAct[] Ambient;
    internal readonly int Frames;
    internal WildMotion(string type,WildClip[] clips)
    {
        if(clips is null || clips.Length<3) throw new InvalidDataException("Missing wildlife clips");
        var ambient=new List<WildAct>();
        foreach(var c in clips)
        {
            if(c==null || !Enum.TryParse<WildAct>(c.Tag,out var act) || !Enum.IsDefined(act) || Has(act) ||
                c.Count is <1 or >96 || !(c.Seconds is >0 and <=60) || !(c.Stride is >=0 and <=20))
                throw new InvalidDataException("Invalid wildlife clip");
            _tracks[(int)act]=new(0,c.Count,c.Seconds,c.Stride);
            Frames+=c.Count;
            if(act is not (WildAct.Idle or WildAct.Walk or WildAct.Run or WildAct.Trot or WildAct.Swim or
                WildAct.Alert or WildAct.Startle or WildAct.Glance or WildAct.Sleep or WildAct.Rest or WildAct.Rise or
                WildAct.Drink or WildAct.Fall))ambient.Add(act);
        }
        if(Frames>512||!Has(WildAct.Idle)||!Has(WildAct.Alert)||
            !Has(WildAct.Fall)||!(Has(WildAct.Walk)||Has(WildAct.Swim))||ambient.Count==0)
            throw new InvalidDataException("Incomplete wildlife motion set");
        foreach(var c in clips)
        {
            if(!InfantryArtRules.TryAction(type,c.Tag,out var seq) ||
                seq.Start<0 || seq.FramesPerDirection>96 || seq.StepPerDirection!=Frames ||
                seq.Start>Frames-seq.FramesPerDirection)
                throw new InvalidDataException($"Invalid art sequence {type}.{c.Tag} for {Frames} frames");
            _tracks[(int)Enum.Parse<WildAct>(c.Tag)]=new(seq.Start,seq.FramesPerDirection,c.Seconds,c.Stride);
        }
        Ambient=ambient.ToArray();
    }
    internal bool Has(WildAct act)=>_tracks[(int)act].Count>0;
    internal static bool Gait(WildAct act)=>act is WildAct.Walk or WildAct.Trot or WildAct.Run or WildAct.Swim;
    internal WildAct Resolve(WildAct act)
    {
        if(Has(act))return act;
        return act switch {
            WildAct.Walk=>WildAct.Swim,
            WildAct.Trot when Has(WildAct.Run)=>WildAct.Run,
            WildAct.Trot or WildAct.Run=>Has(WildAct.Walk)?WildAct.Walk:WildAct.Swim,
            WildAct.Startle=>WildAct.Alert,
            WildAct.Sleep when Has(WildAct.Rest)=>WildAct.Rest,
            WildAct.Glance when Has(WildAct.Scan)=>WildAct.Scan,
            _=>WildAct.Idle
        };
    }
    internal float Seconds(WildAct act)=>_tracks[(int)act].Seconds;
    internal float Stride(WildAct act)=>MathF.Max(.025f,_tracks[(int)act].Stride);
    internal int Index(int facing,WildAct act,float phase)
    {
        var c=_tracks[(int)act];
        return facing*Frames+c.Start+Math.Clamp((int)(phase*c.Count),0,c.Count-1);
    }
}
#endif
