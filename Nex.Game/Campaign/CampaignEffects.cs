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
    private readonly Dictionary<string,MapWaypoint> objectives=new(Names);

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
        MapWaypoint? Point()=>map.Waypoints.GetValueOrDefault(CampaignTeams.Waypoint(a.Waypoint));
        switch(op)
        {
            case "Win":case "Lose":
                if(target.Length>0 && Matches(target,Opening.PlayerHouse))world.FinishMission(op=="Win");
                return;
            case "StartAuto":if(target.Length>0)teams!.StartAutomatic(target);return;
            case "StopAuto":if(target.Length>0)teams!.StopAutomatic(target);return;
            case "Team":
                if(!teams!.Execute(a.Kind,a.Value,a.Waypoint))FailedTeams++;
                return;
            case "Hunt":Hunt(target);return;
            case "Media":Present?.Invoke(a);return;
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
                case "Uncover":case "Zone":case "Hide":
                    int radius=op=="Zone"?Option("ZoneRadius",20,1,100):Option("SightRadius",10,1,100);
                    world.Fog.SetExploredArea(p.X,p.Y,radius,op!="Hide");return;
                case "Radar":Radar?.Invoke(p.X,p.Y);return;
                case "Camera":Center?.Invoke(p.X,p.Y);return;
                case "Explosion":case "Damage":case "Lightning":
                    world.CampaignStrike(p.X,p.Y,op=="Lightning",op=="Lightning"?GameWorld.WeatherStormStrikeDamage:
                        op=="Damage"?Option("CellDamage",100,0,10000):Option("ExplosionDamage",100,0,10000));
                    return;
                case "Build":
                    if(Opening.Place(a.Value,source,p.X,p.Y)==null)unsupported.Add("Site:"+a.Value);
                    return;
                case "Teleport":Transport(source,p);return;
                case "Target":objectives[source]=p;return;
            }
        }
        unsupported.Add("A"+a.Kind);
    }
}
#endif
