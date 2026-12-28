#if NEX_BETA
using System;

namespace Nex.Core;

// All Spawns parents share the same initial delay, polling cadence and launch spacing.
// Returning aircraft own their slot timers. A stock missile wave releases its entire
// pool together after the last launch plus PauseFrames + TiltFrames, then regenerates.
internal sealed class SpawnSchedule
{
    private readonly int _period,_spacing,_prepare,_regen;
    private readonly bool _stop;
    private long _next,_reload;
    private bool _waiting;
    private long _visited=-1;
    private int _released;
    private IDamageable? _pending;
    internal bool Missile {get;}
    internal string? Child {get;}
    internal string? Family {get;}
    internal int Slots {get;}
    internal bool ShowRack {get;}
    internal bool Empty => Slots==0 || _released>=Slots || _reload>0;
    internal bool CanOrder(Unit unit) => _pending==null && !Empty && (!_stop || !unit.IsTrafficMoving);

    internal SpawnSchedule(BattleRules rules,RuleRow row,RuleRow settings,string? family,long now)
    {
        Family=family;
        Missile=family!=null;
        Child=row["SpawnBody"]??row["Spawns"];
        _period=settings.Int("UpdatePeriod",10,1,9000);
        _next=now+settings.Int("FirstUpdate",20,0,9000);
        _spacing=row.Has("MissileSpawn") ? settings.Int("MissileParentDelay",9,1,9000) :
            settings.Int("LaunchDelay",20,1,9000);
        _stop=Missile && settings.Has("StopForMissiles",true);
        Slots=row.Int("SpawnsNumber",1,0,32);
        ShowRack=Missile && settings.Has("ShowEmptyRack",true) && row.Has("NoSpawnAlt");
        _prepare=rules.General.Int(family+"PauseFrames",0,0,900000)+rules.General.Int(family+"TiltFrames",0,0,900000);
        _regen=row.Int("SpawnRegenRate",0,0,900000);
    }

    internal bool TryDispatch(long now)
    {
        if(Slots==0)return false;
        // A newly assigned target waits for the next poll, never a past one.
        if(!_waiting && now>_next)_next+=((now-_next+_period-1)/_period)*_period;
        _waiting=now<_next;
        if(_waiting)return false;
        _next=now+Rounded(_spacing);
        return true;
    }
    private long Rounded(int delay)=>((delay+_period-1)/_period)*(long)_period;

    private void Finish(long now)
    {
        if(_released!=0)_reload=now+Rounded(_prepare)+Rounded(_regen);
        _released=0;
        _pending=null;
        _waiting=false;
    }

    internal bool MissileStep(Unit unit,IDamageable? order,long now,out IDamageable? target,out int index)
    {
        index=0;
        target=null;
        if(_reload>0 && now>=_reload)_reload=0;
        if(order!=null && CanOrder(unit)) _pending=order;
        // A 30/60 Hz step can enter the same 15 Hz manager frame more than once.
        if(_visited==now)return false;
        _visited=now;
        if(_pending==null)return false;
        if(unit.IsDead || unit.IsLoaded || unit.Suspended || _pending.IsDead ||
            _pending!=unit.Target || _stop && unit.IsTrafficMoving)
        {
            Finish(now);
            return false;
        }
        float reach=unit.ContactDistance(_pending);
        if(reach>unit.RangeAgainst(_pending) || reach<unit.MinimumAgainst(_pending))
        {
            Finish(now);
            return false;
        }
        if(!TryDispatch(now))return false;
        target=_pending;
        index=_released++;
        if(_released>=Slots)Finish(now);
        return true;
    }
}

public sealed partial class Unit
{
    internal SpawnSchedule? SpawnPool {get;private set;}
    public bool? SpawnRackEmpty => SpawnPool is {ShowRack:true} pool ? pool.Empty : null;
    internal void PrepareSpawns(long frame)
    {
        if(BattleRules.Active is not {} rules)return;
        var data=rules.Actor(ProfileType);
        if(data["Spawns"]==null && data["SpawnBody"]==null)return;
        var settings=rules.Row("NexSpawn");
        if(!settings.Has("Enabled",true))return;
        SpawnPool=new(rules,data,settings,rules.Row(data["Primary"])["NexMissile"],frame);
    }
}

public sealed partial class GameWorld
{
    private double _spawnTime;
    private long SpawnFrame => (long)(_spawnTime+.00001d);
}
#endif
