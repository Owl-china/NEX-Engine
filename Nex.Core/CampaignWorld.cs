#if NEX_BETA
namespace Nex.Core;

public sealed partial class GameWorld
{
    public bool CampaignActive { get;set; }

    public void TransferCampaignUnit(Unit unit,int owner)
    {
        if(unit.Owner==owner)return;
        unit.SetOwner(owner);
        unit.Stop();
        _selection.Remove(unit);
        foreach(var group in _controlGroups.Values)group.Remove(unit);
    }

    public void CampaignStrike(int x,int y,bool lightning,float damage)
    {
        if(!IsInside(x,y))return;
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
