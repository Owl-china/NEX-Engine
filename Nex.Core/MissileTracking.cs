#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class Unit
{
    // The projectile is the only owner of the trajectory and its rendering.
    // This ordinary spawned air target gives existing sensors and anti-air fire
    // the correct health, armour, sight and allegiance, with no extra locomotor.
    public bool IsMissileBody {get;private set;}
    internal void FollowProjectile(Shell shell)
    {
        if(!IsMissileBody)
        {
            IsMissileBody=true;
            ConfigureSpawned(true);
        }
        SetPosition(shell.X,shell.Y);
        Altitude=shell.Altitude;
    }
    internal void EndFlight()
    {
        Hp=0;
        State=UnitState.Dead;
    }
}

public sealed partial class GameWorld
{
    private readonly List<Shell> _launchedMissiles=new();
    private readonly HashSet<Shell> _stillFlying=new();

    private static float MissileDuration(Unit shooter,float distance,float fallback)
    {
        if(shooter.SpawnPool is not {Missile:true,Child:{} name} || BattleRules.Active is not {} rules ||
            !rules.Row("NexSpawn").Has("BodySpeed",true) || OriginalUnits.Active?.FindCode(name) is not {} child ||
            UnitRules.Get(child.Type) is not {Speed:>0} flight)return fallback;
        return distance/flight.Speed;
    }

    private void RegisterMissile(Shell shot,Unit shooter)
    {
        if(shooter.SpawnPool is not {Missile:true,Child:{} id} rack || BattleRules.Active is not {} rules ||
            OriginalUnits.Active?.FindCode(id) is not {} child || !rules.Actor(child.Type).Has("MissileSpawn"))return;
        var config=rules.Row("NexSpawn");
        shot.MissilePeak=rules.General.Value(rack.Family+"Altitude",0,0) / config.Value("LeptonsPerCell",256,1,65536);
        if(!config.Has("TargetableMissiles",true))return;
        shot.MissileProfile=child.Type;
        _launchedMissiles.Add(shot);
    }

    // Spawn after iterating shooters. Retire after impacts, regardless of whether
    // the flight was intercepted, completed, expired, or ended at a missed point.
    private void SyncMissiles()
    {
        if(_launchedMissiles.Count==0)return;
        _stillFlying.Clear();
        foreach(var shot in _shells)
            if(shot.MissileProfile!=null)_stillFlying.Add(shot);
        int keep=0;
        bool intercepted=false;
        for(int i=0;i<_launchedMissiles.Count;i++)
        {
            var shot=_launchedMissiles[i];
            if(shot.MissileBody is {IsDead:true} killed)
            {
                intercepted=true;
                _effects.Add(new Effect(EffectKind.Impact,killed.X,killed.Y,.5f,.25f)
                    {VisualOnly=true,Altitude=killed.Altitude,Anchor=new(killed.X,killed.Y,killed.Altitude*Media.CellPixels)});
                continue;
            }
            if(!_stillFlying.Contains(shot))
            {
                shot.MissileBody?.EndFlight();
                continue;
            }
            var body=shot.MissileBody??=SpawnProfile(shot.MissileProfile!,shot.Shooter!.Owner,shot.X,shot.Y,0);
            body.FollowProjectile(shot);
            _launchedMissiles[keep++]=shot;
        }
        if(intercepted)_shells.RemoveAll(s=>s.MissileBody is {IsDead:true});
        if(keep<_launchedMissiles.Count)_launchedMissiles.RemoveRange(keep,_launchedMissiles.Count-keep);
        _stillFlying.Clear();
    }
}
#endif
