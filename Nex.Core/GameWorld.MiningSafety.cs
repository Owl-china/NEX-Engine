#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class SkirmishAi
{
    // Observe() refreshes this side's sight. Never borrow the human player's fog for another owner.
    internal FogOfWar? MinerVision => _vision;
}

public sealed partial class GameWorld
{
    public bool MinerWaitingForSafety(Unit truck) =>
        _jobs.TryGetValue(truck.Id,out var job) && !job.Interrupted && job.Dispatch.WaitingForSafety;

    private readonly record struct MineDanger(float X,float Y,float RadiusSquared);

    private void SurveyMineSafety(Unit truck,MinerDispatch d,MiningSettings p)
    {
        d.Danger.Clear();
        d.SafetyAt = MatchSeconds+p.SafetyInterval;
        int owner = truck.Owner;
        var vision = owner == Scenario.PlayerOwner ? Fog :
            EnemyAi is {} ai && ai.Owner == owner ? ai.MinerVision : null;
        float sight = FogOfWar.SightRadiusForUnit(truck.ProfileType);
        void Add(float x,float y,float radius)
        {
            if (radius>0) d.Danger.Add(new(x,y,radius*radius));
        }
        foreach (var enemy in _units)
        {
            if (enemy.Owner==owner || enemy.Owner<0 || enemy.IsDead || enemy.IsLoaded || enemy.Suspended ||
                enemy.IsCrashing || enemy.IsWildlife || enemy.IsDisguised) continue;
            // For unassigned sides (e.g. a test world), restrict observation to this truck's own sight.
            if (vision!=null ? !vision.IsVisible(enemy) :
                (enemy.X-truck.X)*(enemy.X-truck.X)+(enemy.Y-truck.Y)*(enemy.Y-truck.Y)>sight*sight ||
                HiddenInWater(enemy,owner)) continue;
            if (!CanDesignate(owner,enemy) || !enemy.CanTargetUnit(truck) || enemy.DamageAgainst(truck)<=0) continue;
            Add(enemy.X,enemy.Y,enemy.RangeAgainst(truck)+p.ThreatBuffer);
        }
        foreach (var site in _structures)
        {
            if (site.Owner==owner || site.Owner<0 || site.IsDead || site.IsPacking ||
                (vision!=null ? !vision.IsVisible(site) : DistanceToStructure(truck.X,truck.Y,site)>sight)) continue;
            if (p.BaseBuffer>0 && (p.EnemyBaseTypes.Contains(site.Type) ||
                p.Source?.Site(site.Type) is {} def && p.EnemyBaseTypes.Contains(def.Id)))
                Add(site.CenterX,site.CenterY,p.BaseBuffer+Math.Max(site.Width,site.Height)*.5f);
            if (!IsOperational(site) || _erasing.ContainsKey(site)) continue;
            float range = DefenseRadius(site.Type);
            if (range<=0) continue;
            if (p.Source is {WeaponDefenses:true} rules && rules.Site(site.Type) is {} profile)
            {
                if (WeaponRules.Get(profile.Primary) is not {Damage:>0} gun ||
                    !rules.Row(gun.Projectile).Has("AG",true) ||
                    ArmorModifier(truck,WarheadRules.Get(gun.Warhead))<=0) continue;
            }
            else if (site.Type is BuildingCatalog.Patriot or BuildingCatalog.SovietFlakCannon) continue;
            Add(site.CenterX,site.CenterY,range+p.ThreatBuffer);
        }
    }

    private static bool UnsafeMine(MinerDispatch d,float x,float y)
    {
        foreach (var area in d.Danger)
        {
            float dx=x-area.X,dy=y-area.Y;
            if (dx*dx+dy*dy<=area.RadiusSquared) return true;
        }
        return false;
    }

    private static bool HazardOnSegment(MinerDispatch d,float x,float y,float endX,float endY)
    {
        float dx=endX-x,dy=endY-y,length=dx*dx+dy*dy;
        if (length<=0) return false;
        foreach (var area in d.Danger)
        {
            float ax=area.X-x,ay=area.Y-y;
            float projection=ax*dx+ay*dy;
            // When ambushed, permit a route straight out of the threatened area.
            if (projection<=0) continue;
            float t=Math.Min(1,projection/length);
            ax-=t*dx;
            ay-=t*dy;
            if (ax*ax+ay*ay<=area.RadiusSquared) return true;
        }
        return false;
    }

    private bool UnsafeMineRoute(Unit truck,MinerDispatch d,List<(int X,int Y)> path)
    {
        // Check the actual smoothed legs: a shortcut may cross fire even if its endpoints are safe.
        var legs=PathfinderFor(truck).SmoothPath(truck.X,truck.Y,path,
            canCrushDecorations:truck.CanCrushDecorations,canCrossWater:truck.IsHovering,
            waterOnly:truck.IsNaval,clearance:truck.PathClearance);
        float x=truck.X,y=truck.Y;
        foreach (var (cx,cy) in legs)
        {
            if (HazardOnSegment(d,x,y,cx+.5f,cy+.5f)) return true;
            x=cx+.5f;
            y=cy+.5f;
        }
        return false;
    }

    private static bool UnsafeMinerOrder(Unit truck,MinerDispatch d,MiningSettings p,int cx,int cy)
    {
        if (d.Danger.Count==0) return false;
        if (UnsafeMine(d,cx+.5f,cy+.5f)) return true;
        if (!p.CheckRoutes) return false;
        float x=truck.X,y=truck.Y;
        if (!d.Driving || !truck.HasRemainingPath) return UnsafeMine(d,x,y);
        for (int i=truck.WaypointIndex;i<truck.Waypoints.Count;i++)
        {
            var next=truck.Waypoints[i];
            if (HazardOnSegment(d,x,y,next.X,next.Y)) return true;
            (x,y)=next;
        }
        return false;
    }
}
#endif
