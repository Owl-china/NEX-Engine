#if NEX_BETA
using System;
using System.Collections.Generic;
namespace Nex.Core;

public sealed partial class Unit
{
    public void ApplyCampaignBonus(float armor,float speed,float firepower)
    {
        RankArmor*=armor;
        RankSpeed*=speed;
        _rankDamageBonus*=firepower;
        ApplyWeaponForStance();
    }
    public void CampaignIdle(int sequence)
    {
        if(IsDead || IsLoaded || State!=UnitState.Idle)return;
        IdleVariant=sequence>0?2:1;
        IdleAnimTime=0;
    }
    public void CampaignVeteran()
    {
        if(Rank==0){GrantVeterancy();return;}
        if(!CanPromote || Rank>=CombatRankLimit)return;
        int next=Rank+1;
        if(UsesExperience)Experience=next;
        else RankCounter=RankSteps.Active[next].Count;
        ApplyTraining(next,BattleRules.Active);
    }
}
public sealed partial class GameWorld
{
    public bool CampaignActive { get;set; }
    public bool CampaignNeutralCeaseFire {get;set;}
    public void CampaignShield(Unit u,float seconds)=>ApplyInvulnerability(u,seconds,false);
    private readonly Dictionary<string,int> campaignLevels=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Structure,float> campaignChargeTimes=new();
    public void SetCampaignLevel(string type,int level)=>campaignLevels[type]=level;
    public void SetCampaignChargeTime(Structure site,float seconds)=>campaignChargeTimes[site]=seconds;
    public void DisableCampaignSite(Structure site)
    {
        site.Isolated=true;
        DistributePower();
    }
    public void ShowCampaignEffect(int x,int y,string id,float seconds)
    {
        _effects.Add(new Effect(EffectKind.Impact,x+.5f,y+.5f,1,seconds,id){VisualOnly=true});
    }

    public void StartCampaignStorm(int x,int y,float seconds)
    {
        if(!CampaignActive || _weatherStorms.Count!=0 || !IsInside(x,y) || seconds<=0)return;
        _weatherStorms.Add(new WeatherStormState
        {
            Owner=NeutralOwner,X=x+.5f,Y=y+.5f,Duration=Math.Min(seconds+StormWarning,StormLength),
            NextStrike=StormWarning,ScatterAt=StormWarning,
            Scatter=new Random(unchecked(x*Width+y))
        });
    }

    public void TransferCampaignUnit(Unit unit,int owner)
    {
        if(unit.Owner==owner)return;
        unit.SetOwner(owner);
        unit.Stop();
        _selection.Remove(unit);
        foreach(var group in _controlGroups.Values)group.Remove(unit);
    }

    public Action<int,int,float>? CampaignImpact {get;set;}
    public Action<IDamageable,IDamageable>? CampaignAttacked {get;set;}
    public void CampaignStrike(int x,int y,bool lightning,float damage)
    {
        if(!IsInside(x,y))return;
        if(BridgeVersion!=0 && BridgeRules.Has("DamageFromCampaign",true))DamageBridge(x,y,damage);
        if(damage>0)CampaignImpact?.Invoke(x,y,damage);
        float tx=x+.5f,ty=y+.5f;
        _effects.Add(new Effect(lightning?EffectKind.Lightning:EffectKind.Explosion,tx,ty,1f,.4f));
        if(lightning)
        {
            PresentLightning(tx,ty,.8f);
            DamageWeatherStrike(NeutralOwner,tx,ty,1.7f,damage);
            WeatherStrikeVersion++;
            return;
        }
        foreach(var unit in AllUnits)
            if(!unit.IsDead&&!unit.IsLoaded&&(int)unit.X==x&&(int)unit.Y==y)unit.TakeDamage(damage);
        foreach(var site in _structures)
            if(!site.IsDead&&site.Contains(x,y))site.TakeDamage(damage);
    }

    public void TransferCampaignSite(Structure site,int owner)
    {
        if(!site.IsDead && site.Owner!=owner && _structures.Contains(site))CaptureStructure(site,owner);
    }

    public void WithdrawCampaignUnit(Unit unit)
    {
        if(_units.Contains(unit))RemoveUnit(unit);
    }

    public void FinishMission(bool won)
    {
        if(TrackOutcome || Outcome!=SkirmishOutcome.Ongoing)return;
        Outcome=won?SkirmishOutcome.Victory:SkirmishOutcome.Defeat;
        if(won)WonAt=MatchSeconds;
    }
}
#endif
