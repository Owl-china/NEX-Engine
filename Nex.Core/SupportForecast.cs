#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public enum LandingRisk { Clear, Blocked, Unknown, Hazard }

// Queries used by the command overlay. They must not advance clocks, consume charge or change selection.
public sealed partial class GameWorld
{
    private static WarheadRule? PayloadHead(string? name, out float damage)
    {
        damage = 0;
        if (name == null || WeaponRules.Get(name) is not { Damage: { } amount } gun) return null;
        damage = amount;
        return WarheadRules.Get(gun.Warhead);
    }

    public readonly record struct BlastGuide(float Radius, float InnerRadius, float InnerFraction,
        bool FriendlyFire, int RadiationRadius);

    public static BlastGuide NuclearGuide()
    {
        if (BattleRules.Active is not { SuperWeapons: true } rules ||
            PayloadHead(rules.Support["NuclearPayload"],out _) is not { } head)
            return new(NuclearMissileRadius,0,0,false,-1);
        float radius = head.CellSpread;
        float edge = BlastFactor(rules,head,radius);
        float fraction = rules.Support.Value("BlastGuideFactor",.5f,0,1);
        float inner = edge < fraction && edge < 1 ? radius * (1-fraction)/(1-edge) : 0;
        bool radiation = rules.Special.Has("Radiation",true) &&
            rules.Row(rules.Support["NuclearPayload"]).Int("RadLevel",0,0) > 0;
        return new(radius,inner,fraction,rules.Support.Has("BlastAllSides",true),
            radiation ? Math.Clamp((int)radius,0,128) : -1);
    }

    // Keep the original SuperWeapon.Range for catalog/AI operations. Effective footprints may differ.
    public static float SupportImpactRadius(string type) => SupportFor(type)?["Type"] switch
    {
        "MultiMissile" => NuclearGuide().Radius,
        "ForceShield" => ShieldRadius(BattleRules.Active!),
        _ => SuperWeaponRadiusFor(type)
    };

    private static float ShieldRadius(BattleRules rules) => rules.General.Value("ForceShieldRadius",4,0);
    private static float ProtectionSeconds(bool shield, BattleRules rules) =>
        shield ? rules.General.Frames("ForceShieldDuration") : rules.Combat.Frames("IronCurtainDuration");
    private static bool ProtectsBothSides(bool shield, BattleRules rules) =>
        !shield && rules.Support.Has("CurtainAllSides",true);
    private static bool InGroundArea(Unit u, float x, float y, int radius) =>
        !u.IsDead && !u.IsLoaded && !AirborneTarget(u) && InSquare(x,y,u.X,u.Y,radius);
    private static bool InProtectionArea(Structure b, float x, float y, int radius, bool shield, BattleRules rules) =>
        shield ? DistanceToStructure(x,y,b) <= ShieldRadius(rules) : InSquare(b,x,y,radius);
    private static bool CurtainHarms(Unit u, BattleRules rules) =>
        rules.Support.Has("CurtainKillsOrganic",true) && Organic(u,rules);

    public (float Protection,float Blackout) ProtectionLeft(int owner)
    {
        float left = 0;
        foreach (var state in _invulnerabilities)
            if (!state.Target.IsDead && state.Target.Owner == owner)
                left = Math.Max(left,state.ShieldRemaining);
        return (left,Math.Max(0,_blackoutUntil.GetValueOrDefault(owner)-MatchSeconds));
    }

    public readonly record struct CoverGuide(int Friendly, int Exposed, int Other, float Seconds,
        float Blackout, bool AllSides, bool HurtsOrganic);

    public CoverGuide PreviewCover(Structure source, float x, float y)
    {
        if (BattleRules.Active is not { SuperWeapons: true } rules) return default;
        bool shield = SupportFor(source.Type)?["Type"] == "ForceShield";
        bool both = ProtectsBothSides(shield,rules);
        int radius = SupportCellRadius(source.Type), friendly = 0, exposed = 0, other = 0;
        if (!shield)
        {
            foreach (var u in _units)
            {
                if (!InGroundArea(u,x,y,radius)) continue;
                if (source.Owner != u.Owner)
                {
                    if (both && Fog.IsVisible(u) && !Concealed(u,source.Owner) && !CurtainHarms(u,rules)) other++;
                }
                else if (CurtainHarms(u,rules)) { if (!u.IsInvulnerable) exposed++; }
                else friendly++;
            }
        }
        foreach (var s in _structures)
        {
            if (s.IsDead || !InProtectionArea(s,x,y,radius,shield,rules)) continue;
            if (s.Owner == source.Owner) friendly++;
            else if (both && Fog.IsVisible(s)) other++;
        }
        return new(friendly,exposed,other,ProtectionSeconds(shield,rules),
            shield ? rules.General.Frames("ForceShieldBlackoutDuration") : 0,both,
            !shield && rules.Support.Has("CurtainKillsOrganic",true));
    }

    private static bool ChronoHarms(Unit u, BattleRules rules) =>
        rules.Support.Has("ChronoKillsOrganic",true) && Organic(u,rules) && !rules.Actor(u.ProfileType).Has("Teleporter");

    public static bool ChronoHazard(Unit u) =>
        BattleRules.Active is { SuperWeapons: true } rules && ChronoHarms(u,rules);

    private LandingRisk SelectedLanding(Unit u,float x,float y,bool requireSight)
    {
        if (requireSight && !Fog.IsVisible(x,y)) return LandingRisk.Unknown;
        if (!IsPassable((int)x,(int)y,u.CanCrushDecorations,u.IsHovering,u.IsNaval) ||
            HasUnitAt((int)x,(int)y)) return LandingRisk.Blocked;
        return LandingRisk.Clear;
    }

    public LandingRisk PreviewSelectedLanding(Unit u, int index, float x, float y)
    {
        if (ChronoHazard(u)) return LandingRisk.Hazard;
        var point = ChronoPoint(index,x,y);
        if (!Fog.IsVisible(point.X,point.Y)) return LandingRisk.Unknown;
        return Avionics is { CheckLanding: true }
            ? SelectedLanding(u,point.X,point.Y,false) : LandingRisk.Clear;
    }

    private LandingRisk AreaLanding(Unit u,float x,float y)
    {
        if (!IsInside(x,y)) return LandingRisk.Blocked;
        if (CanStandAt(u,x,y)) return LandingRisk.Clear;
        return (TerrainAt((int)x,(int)y)==TerrainType.Water)!=u.IsNaval
            ? LandingRisk.Hazard : LandingRisk.Blocked;
    }

    // For source-area transfers only disclose the outcomes of the player's own units.
    public (int Clear,int Hazard,int Blocked,int Unknown) PreviewAreaLanding(
        Structure source,float sx,float sy,float x,float y)
    {
        int clear=0, hazard=0, blocked=0, unknown=0;
        int radius=SupportCellRadius(source.Type);
        int dx=(int)x-(int)sx,dy=(int)y-(int)sy;
        foreach (var u in _units)
        {
            if (u.Owner != source.Owner || !InGroundArea(u,sx,sy,radius)) continue;
            float tx=u.X+dx, ty=u.Y+dy;
            if (ChronoHazard(u)) { hazard++; continue; }
            if (IsInside(tx,ty) && !Fog.IsVisible(tx,ty)) { unknown++; continue; }
            switch (AreaLanding(u,tx,ty))
            {
                case LandingRisk.Clear: clear++; break;
                case LandingRisk.Hazard: hazard++; break;
                default: blocked++; break;
            }
        }
        return (clear,hazard,blocked,unknown);
    }
}
#endif
