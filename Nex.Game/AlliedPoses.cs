#if NEX_BETA
using System;
using Nex.Core;
namespace Nex.App;

internal static class AlliedPoses
{
    public static string? Action(Unit u,float now,float wonAt,out float age,out bool loop)
    {
        var cfg=AlliedPresentation.Active;
        age=u.AnimTime;loop=true;
        if(!cfg.Enabled||u.IsVehicle||u.IsLoaded||u.IsDeployed||u.State is UnitState.Deploying or UnitState.Undeploying)return null;
        bool attack=u.State==UnitState.Attacking&&!u.IsChasing;
        bool move=u.State==UnitState.Moving||u.IsChasing;
        float fps=Math.Max(1,cfg.Number("PoseFPS",12.5f,60));
        if(u.Swimming)
        {
            if(u.IsDead||u.State==UnitState.Dying){age=u.DyingTime;loop=false;return u.DeathVariant==0?"WetDie1":"WetDie2";}
            if(move)return "Swim";
            if(attack&&u.InfantryFireTime*fps<6){age=u.InfantryFireTime;loop=false;return "WetAttack";}
            if(u.State==UnitState.Idle&&u.IdleVariant!=0){age=u.IdleAnimTime;return u.IdleVariant==1?"WetIdle1":"WetIdle2";}
            age=now;return "Tread";
        }
        if(u.IsDead||u.State==UnitState.Dying)return null;
        if(u.HasJetpack && cfg.Has("FlightTypes",u.Type))
        {
            if(attack&&u.InfantryFireTime*fps<6){age=u.InfantryFireTime;loop=false;return "FireFly";}
            age=now;return move?"Fly":"Hover";
        }
        if(!cfg.Has("ProneTypes",u.Type))return null;
        if(u.Owner==Scenario.PlayerOwner&&now>=wonAt&&now-wonAt<cfg.Number("CheerSeconds",.64f,10))
        {age=now-wonAt;loop=false;return "Cheer";}
        if(!float.IsFinite(u.HitAt))return null;
        if(now<u.SuppressedUntil)
        {
            if((now-u.HitAt)*fps<2){age=now-u.HitAt;loop=false;return "Down";}
            if(move)return "Crawl";
            if(attack&&u.InfantryFireTime*fps<6){age=u.InfantryFireTime;loop=false;return "FireProne";}
            return "Prone";
        }
        if((now-u.SuppressedUntil)*fps<2){age=now-u.SuppressedUntil;loop=false;return "Up";}
        return null;
    }
    public static bool Frame(Unit u,string visual,float now,float wonAt,int facing,int count,bool anchor,out int index)
    {
        index=0;
        if(Action(u,now,wonAt,out var age,out var loop) is not {} key ||
            !InfantryArtRules.TryAction(visual,key,out var seq))return false;
        float fps=key is "Swim" or "Tread" or "Crawl"?AlliedPresentation.Active.Number("SwimFPS",9,60)
            :AlliedPresentation.Active.Number("PoseFPS",12.5f,60);
        int tick=anchor?0:Math.Max(0,(int)(age*Math.Max(1,fps)));
        index=seq.Index(facing,loop?tick%seq.FramesPerDirection:tick);
        return (uint)index<(uint)count;
    }
}
#endif

