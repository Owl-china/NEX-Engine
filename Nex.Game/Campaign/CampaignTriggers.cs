#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using Nex.Engine.Formats;

namespace Nex.App;

internal readonly record struct CampaignEvent(int Kind,int Type,string Value,int Number,string Extra);
internal readonly record struct CampaignAction(int Kind,int Type,string Value,int Number,
    int P3,int P4,int P5,int P6,string Waypoint);

internal sealed class CampaignTrigger(string id,string house,string name,CampaignEvent[] events,CampaignAction[] actions)
{
    internal string Id {get;}=id;
    internal string Name {get;}=name;
    internal string House {get;}=house;
    internal string Tag {get;set;}="";
    internal int Mode {get;set;}
    internal CampaignEvent[] Events {get;}=events;
    internal CampaignAction[] Actions {get;}=actions;
    internal bool Enabled,Allowed,Removed,Latched;
    internal float ArmedAt,Delay;
    internal int LastTick;
}

/// <summary>One instance per mission. No object or render state is shared between runs.</summary>
internal sealed class CampaignTriggers
{
    private readonly Dictionary<string,CampaignTrigger> byId=new(StringComparer.OrdinalIgnoreCase);
    private readonly List<CampaignTrigger> sequence=new();
    private readonly HashSet<int> locals=new(),globals=new();
    private readonly Queue<CampaignTrigger> forced=new();
    private readonly HashSet<CampaignTrigger> pending=new();
    private readonly Random random;
    private readonly float unit,jitter;
    private readonly Dictionary<(bool Global,int Index),List<CampaignTrigger>> linked=new();
    private readonly bool resetLinked;
    private int tick;
    private float now;
    private bool expired,started;
    internal int Count=>sequence.Count;
    internal int Fired {get;private set;}
    internal int InvalidRows {get;private set;}
    internal float TimerSeconds {get;private set;}
    internal bool TimerRunning {get;private set;}
    internal IReadOnlyList<CampaignTrigger> Items=>sequence;

    internal CampaignTriggers(IniFile map,int difficulty,IniSection? settings=null)
    {
        unit=float.TryParse(settings?.ReadString("TimeUnitSeconds"),NumberStyles.Float,
            CultureInfo.InvariantCulture,out float scale) && float.IsFinite(scale)
            ? Math.Clamp(scale,.01f,60f):1;
        jitter=Math.Clamp(settings?.ReadInt("RandomDelayPercent",50)??50,0,100)*.01f;
        random=new Random(settings?.ReadInt("RandomSeed",0)??0);
        resetLinked=settings?.ReadBool("ResetLinkedTimers",true)??true;
        if(map.GetSection("VariableNames") is {} vars)
            foreach(var (key,line) in vars.Values)
                if(int.TryParse(key,out int index) && Fields(line) is [.., "1"])locals.Add(index);
        if(map.GetSection("Triggers") is not {} definitions)return;
        var tags=map.GetSection("Tags");
        var links=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var (id,line) in definitions.Values)
        {
            var t=Fields(line);
            if(t.Length<7 || !Events(map.ReadString("Events",id),out var events) ||
                !Actions(map.ReadString("Actions",id),out var actions))
            {
                // Reject an incomplete condition list as a whole: losing an AND clause
                // could otherwise spring a win, defeat or reinforcement prematurely.
                InvalidRows++;
                continue;
            }
            var trigger=new CampaignTrigger(id,t[0],t[2],events,actions)
            {
                Allowed=t[4+Math.Clamp(difficulty,0,2)]=="1",
                Enabled=t[3]=="0"
            };
            links.Add(id,t[1]);
            byId.Add(id,trigger);
            sequence.Add(trigger);
        }
        if(tags!=null)
        {
            foreach(var (tag,line) in tags.Values)
            {
                var t=Fields(line);
                if(t.Length<3 || !int.TryParse(t[0],out int mode) || mode is <0 or >2)
                {InvalidRows++;continue;}
                // The tag points to the head. Link siblings share object bindings,
                // but have separate conditions, difficulty flags and one-shot state.
                string id=t[^1];
                while(byId.TryGetValue(id,out var next) && next.Tag.Length==0)
                {
                    next.Tag=tag;
                    next.Mode=mode;
                    id=links[id];
                }
            }
        }
        foreach(var trigger in sequence)
        {
            if(tags!=null && trigger.Tag.Length==0)trigger.Allowed=false;
            trigger.Enabled &= trigger.Allowed;
            if(trigger.Enabled)Arm(trigger);
            if(!resetLinked || !trigger.Allowed || !Array.Exists(trigger.Events,e=>e.Kind is 13 or 51))continue;
            foreach(var e in trigger.Events)
            {
                if(e.Kind is not (27 or 28 or 36 or 37))continue;
                var key=(e.Kind is 27 or 28,e.Number);
                if(!linked.TryGetValue(key,out var list))linked[key]=list=new();
                if(!list.Contains(trigger))list.Add(trigger);
            }
        }
    }

    private static string[] Fields(string line)=>line.Split(';',2)[0].Split(',',StringSplitOptions.TrimEntries);
    private static bool Events(string? line,out CampaignEvent[] parsed)
    {
        parsed=[];
        if(line==null)return false;
        var p=Fields(line);
        if(!int.TryParse(p[0],out int n) || n<0 || n>(p.Length-1)/3)return false;
        parsed=new CampaignEvent[n];
        int j=1;
        for(int i=0;i<n;i++)
        {
            if(j+2>=p.Length || !int.TryParse(p[j++],out int kind) || !int.TryParse(p[j++],out int type))
                return false;
            string value=p[j++];
            if(!int.TryParse(value,out int number) && type!=1)return false;
            // Techno predicates have both a count and the object type's textual ID.
            bool extra=kind is 60 or 61;
            if(extra && j>=p.Length)return false;
            parsed[i]=new(kind,type,value,number,extra?p[j++]:"");
        }
        return j==p.Length;
    }

    private static bool Actions(string? line,out CampaignAction[] parsed)
    {
        parsed=[];
        if(line==null)return false;
        var p=Fields(line);
        if(!int.TryParse(p[0],out int n) || n<0 || n*8L!=p.Length-1)return false;
        parsed=new CampaignAction[n];
        for(int i=0;i<n;i++)
        {
            int j=1+i*8;
            if(!int.TryParse(p[j],out int kind) || !int.TryParse(p[j+1],out int type) ||
               !int.TryParse(p[j+3],out int p3) || !int.TryParse(p[j+4],out int p4) ||
               !int.TryParse(p[j+5],out int p5) || !int.TryParse(p[j+6],out int p6))return false;
            string value=p[j+2];
            if(!int.TryParse(value,out int number) && type==0)return false;
            parsed[i]=new(kind,type,value,number,p3,p4,p5,p6,p[j+7]);
        }
        return true;
    }

    internal static IEnumerable<CampaignAction> ReadActions(IniFile map)
    {
        if(map.GetSection("Actions") is not {} section)yield break;
        foreach(var line in section.Values.Values)
            if(Actions(line,out var actions))
                foreach(var a in actions)yield return a;
    }

    internal bool Local(int index)=>locals.Contains(index);
    internal bool Global(int index)=>globals.Contains(index);
    internal void SetLocal(int index,bool value)=>SetFlag(false,index,value);
    internal void SetGlobal(int index,bool value)=>SetFlag(true,index,value);
    private void SetFlag(bool global,int index,bool value)
    {
        var flags=global?globals:locals;
        if(!(value?flags.Add(index):flags.Remove(index)))return;
        if(linked.TryGetValue((global,index),out var affected))
            foreach(var trigger in affected)
                if(trigger.Enabled && trigger.LastTick!=tick)Arm(trigger);
    }
    internal void Enable(string id,bool enabled=true)
    {
        if(!byId.TryGetValue(id,out var t) || t.Removed || !t.Allowed || t.Enabled==enabled)return;
        t.Enabled=enabled;
        t.Latched=false;
        if(enabled)Arm(t);
    }
    internal void Force(string id)
    {
        if(byId.TryGetValue(id,out var t) && t.Allowed && !t.Removed && pending.Add(t))forced.Enqueue(t);
    }
    private void Arm(CampaignTrigger t)
    {
        t.ArmedAt=now;
        t.Delay=0;
        foreach(var e in t.Events)
        {
            if(e.Kind is not (13 or 51))continue;
            float delay=unit*e.Number;
            if(e.Kind==51)delay*=1+jitter*(2*random.NextSingle()-1);
            t.Delay=Math.Max(t.Delay,delay);
        }
    }

    private bool Ready(CampaignTrigger t,Func<CampaignTrigger,CampaignEvent,bool> test)
    {
        if(t.Events.Length==0 || now-t.ArmedAt<t.Delay)return false;
        foreach(var e in t.Events)
        {
            bool match=e.Kind switch
            {
                0=>false,
                8 or 13 or 51=>true,
                14=>expired,
                27=>Global(e.Number),
                28=>!Global(e.Number),
                36=>Local(e.Number),
                37=>!Local(e.Number),
                47=>now>=e.Number*unit,
                _=>test(t,e)
            };
            if(!match)return false;
        }
        return true;
    }

    private void ChangeTimer(float next)
    {
        TimerSeconds=Math.Max(0,next);
        expired=TimerRunning && TimerSeconds==0;
        if(expired)TimerRunning=false;
    }
    private static void Remove(CampaignTrigger t){t.Enabled=false;t.Removed=true;}
    private void Fire(CampaignTrigger t,Action<CampaignTrigger,CampaignAction> apply)
    {
        if(t.Removed || t.LastTick==tick)return;
        t.LastTick=tick;
        Fired++;
        if(t.Mode!=2)Remove(t);
        else
        {
            Arm(t);
            // Positive elapsed timers rearm. A persistent level predicate (e.g.
            // building absent) must go false before it can create another edge.
            t.Latched=t.Delay<=0;
        }
        foreach(var a in t.Actions)
        {
            switch(a.Kind)
            {
                case 0:break;
                case 12:if(byId.TryGetValue(a.Value,out var victim))Remove(victim);break;
                case 22:Force(a.Value);break;
                case 23:TimerRunning=true;ChangeTimer(TimerSeconds);break;
                case 24:TimerRunning=expired=false;break;
                case 25:ChangeTimer(TimerSeconds+a.Number*unit);break;
                case 26:ChangeTimer(TimerSeconds-a.Number*unit);break;
                case 27:ChangeTimer(a.Number*unit);break;
                case 28:case 29:SetGlobal(a.Number,a.Kind==28);break;
                case 53:case 54:Enable(a.Value,a.Kind==53);break;
                case 56:case 57:SetLocal(a.Number,a.Kind==56);break;
                case 70:
                    foreach(var other in sequence)
                        if(other.Tag.Equals(a.Value,StringComparison.OrdinalIgnoreCase))Remove(other);
                    break;
                default:apply(t,a);break;
            }
        }
    }

    /// <summary>Absolute simulation time in seconds. Pausing does not advance any timers.</summary>
    internal void Tick(float elapsedSeconds,Func<CampaignTrigger,CampaignEvent,bool> test,
        Action<CampaignTrigger,CampaignAction> apply)
    {
        if(!float.IsFinite(elapsedSeconds) || elapsedSeconds<0 || started && elapsedSeconds<=now)return;
        started=true;
        tick++;
        if(TimerRunning)ChangeTimer(TimerSeconds-(elapsedSeconds-now));
        now=elapsedSeconds;
        // Forced chains are drained iteratively. A trigger can fire at most once
        // per simulation tick, even if an action forces itself or a mutual cycle.
        Drain(apply);
        foreach(var t in sequence)
        {
            if(!t.Enabled || t.LastTick==tick)continue;
            if(!Ready(t,test)){t.Latched=false;continue;}
            if(t.Latched)continue;
            Fire(t,apply);
            Drain(apply);
        }
    }
    private void Drain(Action<CampaignTrigger,CampaignAction> apply)
    {
        while(forced.TryDequeue(out var t))
        {
            pending.Remove(t);
            Fire(t,apply);
        }
    }
}
#endif
