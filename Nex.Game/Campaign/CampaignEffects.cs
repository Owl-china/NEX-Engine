#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using Nex.Core;
using Nex.Engine.Formats;
using static Nex.App.MediaRules;

namespace Nex.App;

internal sealed partial class CampaignSession
{
    internal Action<int,int>? Radar;
    internal Action<int>? Sidebar;
    internal Action<string,float>? HighlightItem;
    private readonly List<(IDamageable Target,float Until)> highlights=new();
    internal void DrawHighlights(Action<float,float> draw)
    {
        foreach(var (target,_) in highlights)
            if(!target.IsDead && world.Fog.IsVisible(target.CenterX,target.CenterY))draw(target.CenterX,target.CenterY);
    }
    private void Charge(string source,int index,int value,bool duration)
    {
        if((uint)index>=(uint)types["SuperWeaponTypes"].Length)
        {unsupported.Add(duration?"A132":"A129");return;}
        var key=types["SuperWeaponTypes"][index];
        bool changed=false;
        foreach(var obj in Group(source))
        {
            if(obj.Structure is not {} site)continue;
            string? ability=Field(data.GetSection(obj.Code),"SuperWeapon")??
                Field(Mission.Edition.Rules.Value.GetSection(obj.Code),"SuperWeapon");
            if(ability==null || !Matches(key,ability) || !world.GrantsSupport(site))continue;
            if(duration)world.SetCampaignChargeTime(site,Math.Max(0,value)/(float)Option("LogicFps",15,1,120));
            else {site.ResetSuperWeapon();site.AdvanceSuperWeapon(Math.Clamp(value*.01f,0,1));}
            changed=true;
        }
        if(!changed)unsupported.Add(duration?"A132":"A129");
    }
    private readonly Dictionary<string,MapWaypoint> objectives=new(Names);
    private sealed class BasePlan
    {
        internal readonly List<(string Code,int X,int Y)> Nodes=new();
        internal float At;
    }
    private readonly Dictionary<string,BasePlan> plans=new(Names);
    private void StartBasePlan(string house)
    {
        if(house.Length==0 || Opening.Owner(house)!=Scenario.EnemyOwner ||
            plans.ContainsKey(house) || data.GetSection(house) is not {} row)return;
        var plan=new BasePlan{At=world.MatchSeconds+Option("BuildNodeSeconds",12,1,600)};
        int count=Math.Min(row.ReadInt("NodeCount",0),Option("NodeLimit",512,0,4096));
        for(int i=0;i<count;i++)
            if(Field(row,i.ToString("D3"))?.Split(',',StringSplitOptions.TrimEntries) is [var code,var sx,var sy,..] &&
                int.TryParse(sx,out int x) && int.TryParse(sy,out int y) && world.IsInside(x,y))
                plan.Nodes.Add((code,x,y));
        plans[house]=plan;
    }
    private void UpdateBasePlans()
    {
        foreach(var (house,plan) in plans)
        {
            if(plan.Nodes.Count==0 || world.MatchSeconds<plan.At || Opening.Owner(house)!=Scenario.EnemyOwner)continue;
            plan.At=world.MatchSeconds+Option("BuildNodeSeconds",12,1,600);
            for(int i=0;i<plan.Nodes.Count;i++)
            {
                var (code,x,y)=plan.Nodes[i];
                if(Opening.Objects.Any(o=>Matches(o.Code,code) && o.Structure is {} s &&
                    s.X==x && s.Y==y && Matches(o.OriginalHouse,house)))
                {plan.Nodes.RemoveAt(i--);continue;}
                if(world.Structures.Any(s=>!s.IsDead && s.Contains(x,y)) || world.HasUnitAt(x,y))continue;
                if(Opening.Place(code,house,x,y,planned:true)==null)continue;
                plan.Nodes.RemoveAt(i);
                IndexNew();
                break;
            }
        }
    }

    private IEnumerable<CampaignObject> Group(string name)=>
        Opening.Objects.Where(o=>name.Length!=0 && Matches(o.House,name) && Live(o));
    private IEnumerable<CampaignObject> AttachedTo(CampaignTrigger t)=>
        tags.TryGetValue(t.Tag,out var group)?group.Where(Live):Array.Empty<CampaignObject>();
    private void Hunt(string house)
    {
        int side=Opening.Owner(house);
        if(side<0)return;
        var targets=Opening.Objects.Where(o=>o.Spawned && Live(o) && o.Owner>=0 && o.Owner!=side &&
            o.Unit is not {IsLoaded:true}).ToArray();
        objectives.TryGetValue(house,out var preferred);
        if(quarries.TryGetValue(house,out int category) && teams!=null)
        {
            var subset=targets.Where(o=>teams.InCategory((IDamageable?)o.Unit??o.Structure!,category)).ToArray();
            if(subset.Length>0)targets=subset;
        }
        foreach(var o in Group(house))
        {
            if(o.Unit is not {IsLoaded:false} u)continue;
            float x=preferred?.X??u.X,y=preferred?.Y??u.Y;
            var target=targets.MinBy(t=>(t.X-x)*(t.X-x)+(t.Y-y)*(t.Y-y));
            if(target!=null && ((IDamageable?)target.Unit??target.Structure) is {} victim)
                world.OrderAttack([u],victim);
        }
    }
    private void RestoreSites(string house)
    {
        foreach(var o in openingObjects)
        {
            if(o.Structure is not {} site || !Matches(o.OriginalHouse,house))continue;
            if(Live(o)) {Opening.Transfer(o,house);continue;}
            if(!world.Structures.Any(s=>!s.IsDead&&s.Contains(site.X,site.Y)))
                Opening.Place(o.Code,house,site.X,site.Y,o.Tag);
        }
    }
    private void Transport(string house,MapWaypoint point)
    {
        int limit=Option("TeleportRadius",12,1,40);
        var reserved=new HashSet<(int,int)>();
        foreach(var o in Group(house))
        {
            if(o.Unit is not {IsLoaded:false} u)continue;
            for(int r=0;r<=limit;r++)
            for(int y=point.Y-r;y<=point.Y+r;y++)
            for(int x=point.X-r;x<=point.X+r;x++)
            {
                if(Math.Max(Math.Abs(x-point.X),Math.Abs(y-point.Y))!=r ||
                    !world.IsInside(x,y) || (!u.IsAircraft && !world.IsPassable(x,y,false,u.IsNaval,u.IsNaval))
                    || !reserved.Add((x,y)))continue;
                u.Stop();
                u.TeleportTo(x+.5f,y+.5f);
                goto placed;
            }
            placed:;
        }
    }
    private void Apply(CampaignTrigger t,CampaignAction a)
    {
        string source=Opening.Canonical(t.House),target=Opening.House(a.Number);
        string? op=Field(settings.GetSection("CampaignEffects"),a.Kind.ToString());
        int Operand()=>int.TryParse(a.Waypoint,out int amount)?amount:0;
        float Duration()=>Math.Max(1,Operand())/(float)Option("LogicFps",15,1,120);
        MapWaypoint? Point()=>map.Waypoints.GetValueOrDefault(CampaignTeams.Waypoint(a.Waypoint));
        switch(op)
        {
            case "Win":case "Lose":
                if(target.Length>0 && Matches(target,Opening.PlayerHouse))world.FinishMission(op=="Win");
                return;
            case "View":SetView(a.P3,a.P4,a.P5,a.P6);return;
            case "Blackout":
                if(Matches(source,Opening.PlayerHouse))radarUntil=world.MatchSeconds+Frames(a.Number);
                return;
            case "Quarry":quarries[source]=a.Number;return;
            case "AircraftRatio":case "InfantryRatio":
                teams!.SetRatio(source,op=="AircraftRatio",a.Number);return;
            case "ChronoTint":tintUntil=world.MatchSeconds+Frames(a.Number);return;
            case "ClearMarks":ClearMarks?.Invoke();return;
            case "Storm":
                var focus=Point()??map.Waypoints.GetValueOrDefault(98);
                if(focus!=null)world.StartCampaignStorm(focus.X,focus.Y,Frames(a.Number));
                else unsupported.Add("A44:no waypoint");
                return;
            case "Production":StartBasePlan(target);return;
            case "StartAuto":if(target.Length>0)teams!.StartAutomatic(target);return;
            case "StopAuto":if(target.Length>0)teams!.StopAutomatic(target);return;
            case "Team":
                if(!teams!.Execute(a.Kind,a.Value,a.Waypoint))FailedTeams++;
                return;
            case "Hunt":Hunt(target);return;
            case "Media":Present?.Invoke(a);return;
            case "Charge":case "Recharge":Charge(source,a.Number,Operand(),op=="Recharge");return;
            case "Tab":if(a.Number is >=0 and <=3)Sidebar?.Invoke(a.Number);return;
            case "Item":HighlightItem?.Invoke(a.Value,Duration());return;
            case "FlashTeam":
                foreach(var unit in teams!.Members(a.Value))highlights.Add((unit,world.MatchSeconds+Duration()));
                return;
            case "FlashSite":
                foreach(var o in Opening.Objects)
                    if(Live(o) && o.Structure is {} site && Matches(o.Code,a.Value))
                        highlights.Add((site,world.MatchSeconds+Duration()));
                return;
            case "Tech":
                var code=BattleRules.Active?.FindCode(a.Value)?.Type??Opening.UnitType(a.Value);
                if(code!=null)world.SetCampaignLevel(code,Operand());
                return;
            case "Evict":case "DisableSite":
                foreach(var o in AttachedTo(t))
                    if(o.Structure is {} building)
                    {
                        if(op=="Evict")world.Evacuate(building);
                        else world.DisableCampaignSite(building);
                    }
                return;
            case "Transfer":case "TransferAll":
                if(target.Length>0)
                    foreach(var o in (op=="Transfer"?AttachedTo(t):Group(source)).ToArray())Opening.Transfer(o,target);
                return;
            case "Ally":case "Enemy":Opening.Alliance(source,target,op=="Ally");return;
            case "Sell":case "SellAll":
                foreach(var o in (op=="Sell"?AttachedTo(t):Group(target)).ToArray())
                    if(o.Structure is {} site && site.Owner>=0)world.Sell(site);
                return;
            case "Remove":foreach(var o in AttachedTo(t))o.Destroy();return;
            case "Destroy":case "DestroyLand":case "DestroyNaval":case "DestroySites":
                foreach(var o in Group(target))
                    if(op=="Destroy" || op=="DestroySites" && o.IsBuilding ||
                        op=="DestroyLand" && o.Unit is {IsAircraft:false,IsNaval:false} ||
                        op=="DestroyNaval" && o.Unit is {IsNaval:true})o.Destroy();
                return;
            case "Explore":world.Fog.RevealAll();return;
            case "Forget":world.Fog.ForgetExploration();return;
            case "Lock":lockedUntil=world.MatchSeconds+Option("LockLimitSeconds",45,1,300);return;
            case "Unlock":lockedUntil=0;return;
            case "Wake":
                foreach(var o in AttachedTo(t))o.Unit?.Stop();
                return;
            case "Restore":RestoreSites(target);return;
            case "ClearTarget":objectives.Remove(source);return;
            case "Pause":PausedFor=Math.Clamp(a.Number,0,Option("PauseLimitSeconds",15,0,120));return;
        }
        if(Point() is {} p && world.IsInside(p.X,p.Y))
        {
            switch(op)
            {
                case "BaseCenter":bases[source]=p;return;
                case "Particle":
                    if(Field(settings.GetSection("CampaignParticles"),a.Number.ToString()) is {} fx)
                        particles[(p.X,p.Y)]=(fx,world.MatchSeconds+Option("ParticleSeconds",90,1,3600),world.MatchSeconds);
                    else unsupported.Add("Particle:"+a.Number);
                    return;
                case "StopParticle":particles.Remove((p.X,p.Y));return;
                case "Anim":
                    if((uint)a.Number>=(uint)types["Animations"].Length)break;
                    world.ShowCampaignEffect(p.X,p.Y,types["Animations"][a.Number],Option("EffectMilliseconds",750,50,60000)*.001f);
                    return;
                case "Uncover":case "Zone":case "Hide":
                    int radius=op=="Zone"?Option("ZoneRadius",20,1,100):Option("SightRadius",10,1,100);
                    world.Fog.SetExploredArea(p.X,p.Y,radius,op!="Hide");return;
                case "Radar":Radar?.Invoke(p.X,p.Y);return;
                case "Supply":DropSupply(p.X,p.Y,a.Number);return;
                case "Camera":Center?.Invoke(p.X,p.Y);return;
                case "Explosion":case "Damage":case "Lightning":
                    world.CampaignStrike(p.X,p.Y,op=="Lightning",op=="Lightning"?GameWorld.WeatherStormStrikeDamage:
                        op=="Damage"?Option("CellDamage",100,0,10000)*Option("CellDamageHits",5,1,10):Option("ExplosionDamage",100,0,10000));
                    return;
                case "Build":
                    if(Opening.Place(a.Value,source,p.X,p.Y,planned:true)==null)unsupported.Add("Site:"+a.Value);
                    return;
                case "Teleport":Transport(source,p);return;
                case "Target":objectives[source]=p;return;
            }
        }
        unsupported.Add("A"+a.Kind);
    }
}
#endif
