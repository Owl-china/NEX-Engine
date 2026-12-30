#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Nex.Core;
using Nex.Engine.Formats;
using static Nex.App.MediaRules;

namespace Nex.App;

internal sealed partial class CampaignSession
{
    private readonly record struct Supply(int X,int Y,string Effect,string? Sound);
    private readonly List<Supply> supplies=new();
    private IniSection? SupplyOptions=>settings.GetSection("CampaignSupplies");
    private string? SupplyRule(string section,string key)=>Field(data.GetSection(section),key)
        ??Field(Mission.Edition.Rules.Value.GetSection(section),key);
    private static float SupplyNumber(string? raw,float fallback,float min,float max)=>
        float.TryParse(raw,NumberStyles.Float,CultureInfo.InvariantCulture,out float n) && float.IsFinite(n)
            ? Math.Clamp(n,min,max) : fallback;
    private string[]? SupplySpec(int kind)=>Field(SupplyOptions,kind.ToString(CultureInfo.InvariantCulture))
        ?.Split(',',StringSplitOptions.TrimEntries);

    private void DropSupply(int x,int y,int kind)
    {
        if(!world.IsInside(x,y) || supplies.Any(s=>s.X==x && s.Y==y))return;
        if(SupplySpec(kind) is not {Length:>0} spec){unsupported.Add("A108:"+kind);return;}
        supplies.Add(new(x,y,spec[0],spec.Length>1?Clean(spec[1]):null));
    }

    internal void DrawSupplies(Action<int,int> mark)
    {
        foreach(var s in supplies)
            if(world.Fog.IsExplored(s.X,s.Y))mark(s.X,s.Y);
    }

    private string? SupplyVehicle()
    {
        var code=SupplyRule("CrateRules","UnitCrateType");
        return code==null || Matches(code,"none") ? Field(SupplyOptions,"FallbackVehicle") : code;
    }
    private void CollectSupplyArt(HashSet<string> wanted)
    {
        if(CampaignTriggers.ReadActions(data).Any(a=>a.Kind==108 && SupplySpec(a.Number)?[0]=="Unit")
            && SupplyVehicle() is {} code && Opening.UnitType(code) is {} type)wanted.Add(type);
    }
    private bool GiveVehicle(Unit picker,Supply s)
    {
        if(SupplyVehicle() is not {} code || Opening.UnitType(code) is not {} type)
        {unsupported.Add("A108:Unit");return false;}
        var teamOptions=settings.GetSection("CampaignTeams");
        int radius=Math.Clamp(teamOptions?.ReadInt("PlacementRadius",12)??12,1,48);
        float speed=SupplyNumber(Field(teamOptions,"FallbackSpeed"),1.6f,.1f,30);
        bool naval=UnitRules.Get(type)?.Naval==true;
        bool hover=UnitRules.Get(type)?.Hover==true;
        bool crush=UnitCatalog.CrushesDecorations(type);
        for(int r=1;r<=radius;r++)
        for(int y=s.Y-r;y<=s.Y+r;y++)
        for(int x=s.X-r;x<=s.X+r;x++)
        {
            if(Math.Max(Math.Abs(y-s.Y),Math.Abs(x-s.X))!=r || !world.IsInside(x,y)
                || !world.IsPassable(x,y,crush,hover,naval) || world.HasUnitAt(x,y))continue;
            string house=units.GetValueOrDefault(picker)?.House ??
                (picker.Owner==Scenario.PlayerOwner ? Opening.PlayerHouse : Opening.Opponent);
            var unit=world.SpawnProfile(type,picker.Owner,x+.5f,y+.5f,speed);
            unit.CanRetreat=false;
            Opening.Register(unit,house,"",code);
            IndexNew();
            return true;
        }
        return false;
    }

    private sealed class SupplyBonus(int rank)
    {
        internal int Rank=rank;
        internal float Armor=1,Speed=1,Firepower=1;
        internal void Refresh(Unit unit)
        {
            if(unit.Rank==Rank)return;
            unit.ApplyCampaignBonus(Armor,Speed,Firepower);
            Rank=unit.Rank;
        }
    }
    private readonly Dictionary<Unit,SupplyBonus> supplyBonuses=new();
    private void Boost(Unit unit,string effect,float factor)
    {
        if(!supplyBonuses.TryGetValue(unit,out var b))supplyBonuses[unit]=b=new(unit.Rank);
        b.Refresh(unit);
        float armor=b.Armor,speed=b.Speed,power=b.Firepower;
        if(effect=="Armor")b.Armor=Math.Max(armor,factor);
        if(effect=="Speed")b.Speed=Math.Max(speed,factor);
        if(effect=="Firepower")b.Firepower=Math.Max(power,factor);
        if(b.Armor!=armor || b.Speed!=speed || b.Firepower!=power)
            unit.ApplyCampaignBonus(b.Armor/armor,b.Speed/speed,b.Firepower/power);
    }

    private static bool SupplyEligible(Unit u)=>u.Owner>=0 && !u.IsDead && !u.IsLoaded && !u.IsAirborne
        && !u.IsAircraft && !u.IsSpawned && !u.IsWildlife;

    private bool GiveSupply(Unit picker,Supply s)
    {
        int side=picker.Owner;
        switch(s.Effect)
        {
            case "Money":
                int cash=(int)SupplyNumber(SupplyRule("CrateRules","SoloCrateMoney"),5000,0,100000000);
                world.AddCredits(side,Math.Min(cash,int.MaxValue-Math.Max(0,world.CreditsFor(side))));
                return true;
            case "Unit":return GiveVehicle(picker,s);
            case "HealBase":
                foreach(var site in world.Structures)
                    if(site.Owner==side && !site.IsDead && !site.IsUnderConstruction)site.Heal(site.MaxHp);
                if(SupplyOptions?.ReadBool("HealUnits",true)??true)
                    foreach(var unit in world.Units)if(unit.Owner==side && !unit.IsDead)unit.Heal(unit.MaxHp);
                return true;
            case "Reveal":
                if(side==Scenario.PlayerOwner)world.Fog.RevealAll();
                return true;
            case "Armor":case "Speed":case "Firepower":case "Veteran":case "Invulnerability":
                float radius=SupplyNumber(SupplyRule("CrateRules","CrateRadius"),3,0,64);
                var fields=SupplyRule("Powerups",s.Effect)?.Split(',',StringSplitOptions.TrimEntries);
                float value=SupplyNumber(fields is {Length:>3}?fields[3]:null,1,.01f,100);
                foreach(var unit in world.Units)
                {
                    if(unit.Owner!=side || !SupplyEligible(unit))continue;
                    float dx=unit.X-s.X-.5f,dy=unit.Y-s.Y-.5f;
                    if(unit!=picker && dx*dx+dy*dy>radius*radius)continue;
                    if(s.Effect=="Veteran")
                    {
                        for(int i=0;i<(int)value && unit.Rank<unit.CombatRankLimit;i++)unit.CampaignVeteran();
                    }
                    else if(s.Effect=="Invulnerability")world.CampaignShield(unit,value*60);
                    else Boost(unit,s.Effect,value);
                }
                return true;
            default:unsupported.Add("A108:"+s.Effect);return false;
        }
    }

    private void UpdateSupplies()
    {
        for(int i=supplies.Count-1;i>=0;i--)
        {
            var s=supplies[i];
            Unit? picker=null;
            foreach(var u in world.Units)
                if((int)u.X==s.X && (int)u.Y==s.Y && SupplyEligible(u)){picker=u;break;}
            if(picker==null || !GiveSupply(picker,s))continue;
            supplies.RemoveAt(i);
            if(picker.Owner==Scenario.PlayerOwner && s.Sound is {} sound)
                Present?.Invoke(new CampaignAction(19,7,sound,0,0,0,0,0,"A"));
        }
        // Promotion recalculates combat multipliers. Restore a collected bonus
        // once per new rank without compounding pickups of the same kind.
        foreach(var (unit,b) in supplyBonuses)
        {
            if(unit.IsDead){supplyBonuses.Remove(unit);continue;}
            b.Refresh(unit);
        }
    }
}
#endif
