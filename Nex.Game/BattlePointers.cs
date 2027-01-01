#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

// 值是本地 MOUSE.SHA 的起始帧，MOUSE.SHP 共用前段。缺帧时不取越界的末帧。
internal enum BattlePointer
{
    Arrow=0, Select=18, Move=31, NoMove=41, Attack=53, Approach=58,
    Enter=89, NoEnter=99, Unload=110, NoUnload=119, Sell=129, NoSell=149,
    Repair=150, NoRepair=190, Disguise=199, Mind=209, Spy=224, SpyPower=229,
    Rally=269, Storm=279, Demolish=309, Nuke=319, Iron=346, Chrono=357,
    Denied=384, NoRally=431,
    // 与下车共用原版部署帧，但不套用指挥台的载客箭头。
    PrimaryExit=-1
}

internal enum RouteIntent { None, Plan, Escort, AttackMove, ForceMove }

internal static class PointerRules
{
    internal static RouteIntent Route(bool planning,bool ctrl,bool shift,bool alt) =>
        planning ? RouteIntent.Plan : ctrl && alt ? RouteIntent.Escort :
        ctrl && shift ? RouteIntent.AttackMove : alt ? RouteIntent.ForceMove : RouteIntent.None;

    internal static bool CanEscort(IReadOnlyList<Unit> units,Unit? target,int owner)
    {
        if (target==null || target.Owner!=owner || target.IsDead || target.IsLoaded) return false;
        foreach(var u in units)
            if (u.Owner==owner && GameWorld.CanGuard(u,target)) return true;
        return false;
    }
    public static BattlePointer? Factory(SkillCatalog rules,GameWorld world,Structure? site) =>
        rules.PrimaryExitCursor && site!=null && site==world.SelectedStructure &&
        world.CanSetPrimaryExit(site) ? BattlePointer.PrimaryExit : null;

    public static int Frame(BattlePointer pointer, float seconds)
    {
        if(pointer==BattlePointer.PrimaryExit)pointer=BattlePointer.Unload;
        int count = pointer switch
        {
            BattlePointer.Select => 13,
            BattlePointer.Move or BattlePointer.Enter or BattlePointer.Sell or BattlePointer.Nuke => 10,
            BattlePointer.Unload => 9,
            BattlePointer.Attack or BattlePointer.Approach => 5,
            BattlePointer.Repair or BattlePointer.Storm => 20,
            // 这些光标的原版帧间隔为 0，保持首帧。
            _ => 1
        };
        return (int)pointer + (int)(Math.Max(0, seconds) * 15) % count;
    }

    public static BattlePointer ResolveFrame(BattlePointer wanted, float seconds, int frameCount, out int frame)
    {
        frame = Frame(wanted, seconds);
        if ((uint)frame < (uint)frameCount) return wanted;
        frame = (int)BattlePointer.Arrow;
        return BattlePointer.Arrow;
    }

    public static bool CanBoard(Unit actor, Unit vehicle) =>
        actor.Owner == vehicle.Owner && !actor.IsDead && !actor.IsNaval &&
        !vehicle.IsLoaded && !vehicle.IsDead && vehicle.CanCarry(actor) &&
        !(vehicle.IsHelicopter && (vehicle.IsAirborne || vehicle.IsLanding));

    public static BattlePointer? Special(SkillCatalog rules, IReadOnlyList<Unit> selected,
        Unit target, int owner, bool disguised)
    {
        if (selected.Count == 0 || target.IsDead || target.IsLoaded) return null;
        if (rules.ClickUnload && selected.Count == 1 && selected[0] == target &&
            target.Owner == owner && target.Cargo.Count > 0)
            return rules.CanExecute(target,owner,SkillCommand.Unload)
                ? BattlePointer.Unload : BattlePointer.NoUnload;

        if (!rules.SpyAppearance || !UnitCatalog.IsInfantry(target.Type)) return null;
        bool self = selected.Count == 1 && selected[0] == target;
        if (self ? !disguised : target.Owner == owner && !rules.CopyFriendly) return null;
        foreach (var actor in selected)
            if (!SkillCatalog.Eligible(actor,owner) || !actor.IsInfiltrator ||
                (!self && actor == target)) return null;
        return BattlePointer.Disguise;
    }

    public static BattlePointer Infiltrate(Structure? building, int owner, GameWorld? world = null)
    {
        if (building == null || building.Owner == owner ||
            !(world?.CanOrderInfiltration(building) ?? GameWorld.CanInfiltrate(building)))
            return BattlePointer.NoEnter;
        return building.Type is BuildingCatalog.PowerPlant or BuildingCatalog.SovietPowerPlant
            or BuildingCatalog.SovietNuclearReactor ? BattlePointer.SpyPower : BattlePointer.Spy;
    }

    public static bool ShowLine(Unit unit, float age, int frames) =>
        age >= 0 && age < frames / UnitCatalog.LogicFramesPerSecond &&
        !unit.IsDead && !unit.IsLoaded && unit.State == UnitState.Moving && unit.Target == null;
}

public sealed partial class Ra2Game
{
    private sealed record Costume(string Type, int Owner);
    private readonly ConditionalWeakTable<Unit,Costume> _costumes = new();
    private Texture? _pointerAtlas;
    private const int PointerColumns = 16;
    private int _pointerWidth, _pointerHeight, _pointerFrames;
    private BattlePointer _lastPointer;
    private float _pointerSince;

    private void LoadBattlePointers(Ra2AssetLibrary library, ShpFile basic, Palette fallback)
    {
        if (_pointerAtlas != null) return;
        var shp = library.LoadShp("mouse.sha") ?? basic;
        var palette = library.LoadPalette("mousepal.pal") ?? fallback;
        _pointerWidth = shp.CanvasWidth;
        _pointerHeight = shp.CanvasHeight;
        _pointerFrames = shp.Frames.Count;
        int width = PointerColumns * _pointerWidth;
        int height = ((_pointerFrames + PointerColumns - 1) / PointerColumns) * _pointerHeight;
        var pixels = new byte[checked(width * height * 4)];
        for (int i=0; i<_pointerFrames; ++i)
        {
            var f = shp.Frames[i];
            var rgba = palette.Blit(f.Pixels,f.Width,f.Height,_pointerWidth,_pointerHeight,f.X,f.Y);
            int offset = i / PointerColumns * _pointerHeight * width + i % PointerColumns * _pointerWidth;
            for (int y=0; y<_pointerHeight; ++y)
                Buffer.BlockCopy(rgba,y*_pointerWidth*4,pixels,(offset+y*width)*4,_pointerWidth*4);
        }
        _pointerAtlas = Texture.FromPixels(width,height,pixels);
    }

    private void DrawGamePointer()
    {
        if (!Window.TryGameCursor(out int x, out int y)) return;
        bool battle = _mode == GameMode.Test && _mediaBrowser == null && !_observing &&
            !(_overview && _earth != null) && !TerrainPreview && !_matchOver && !_optionsOpen;
        if (battle && (_crashShotDirectory != null || (FlightUI && _avHidden))) return;

        var pointer = !battle || SkillModal || IsPointerOverInterface() || (_weatherLab && OverLabToggle)
            ? BattlePointer.Arrow : PointerAt(x,y);
        if(battle && !SkillModal)DrawBridgeHint(x,y);
        if (pointer != _lastPointer)
        {
            _lastPointer = pointer;
            _pointerSince = _elapsed;
        }

        if (FieldArt && DrawFieldCursor(pointer,x,y)) return;
        if (_pointerAtlas == null || _pointerFrames <= 0)
        {
            // 进图前菜单不依赖原版资源。缺少素材也保留一个清晰、左上角为热点的箭头。
            if (battle && DrawSkillCursor()) return;
            for (int i=0; i<13; ++i)
            {
                int span = 1 + i * 3 / 4;
                Renderer.Fill(x, y+i, span, 1, .03f,.06f,.08f,1);
                if (span > 2 && i<12) Renderer.Fill(x+1, y+i, span-2, 1, .93f,.98f,1,1);
            }
            Renderer.DrawLine(x+4,y+11,x+7,y+17,4,.03f,.06f,.08f,1);
            Renderer.DrawLine(x+4,y+10,x+7,y+16,2,.93f,.98f,1,1);
            return;
        }

        pointer = PointerRules.ResolveFrame(pointer,_elapsed-_pointerSince,_pointerFrames,out int frame);
        if (pointer != BattlePointer.Arrow) { x -= _pointerWidth/2; y -= _pointerHeight/2; }
        DrawPointerFrame(frame,x,y);
    }

    private void DrawPointerFrame(int frame, int x, int y) =>
        Renderer.DrawRegion(_pointerAtlas!,frame%PointerColumns*_pointerWidth,
            frame/PointerColumns*_pointerHeight,_pointerWidth,_pointerHeight,x,y,_pointerWidth,_pointerHeight);

    private BattlePointer? SpecialPointer(Unit target) =>
        PointerRules.Special(_skills,_world.SelectedUnits,target,PlayerOwner,_costumes.TryGetValue(target,out _));

    // 只在普通单击松开时执行，框选、Shift 加选、Ctrl 强攻仍由原有入口处理。
    private bool TryPointerAction(Unit target)
    {
        switch (SpecialPointer(target))
        {
            case BattlePointer.Unload:
                _world.OrderUnloadAll(target);
                ClearClickChain();
                return true;
            case BattlePointer.NoUnload:
                return true;
            case BattlePointer.Disguise:
                foreach (var spy in _world.SelectedUnits)
                {
                    spy.SpyDisguised = spy!=target;
                    _costumes.Remove(spy);
                    if (spy != target) _costumes.Add(spy,new(target.Type,target.Owner));
                }
                ClearClickChain();
                return true;
            default: return false;
        }
    }

    private BattlePointer PointerAt(int mx, int my)
    {
        var tile = SurfacePointAt(mx,my);
        if (_superWeaponTargeting is {} source)
            return !_world.IsInside(tile.X,tile.Y) ? BattlePointer.Denied : source.Type switch
            {
                BuildingCatalog.SovietIronCurtain => BattlePointer.Iron,
                BuildingCatalog.Chronosphere => BattlePointer.Chrono,
                BuildingCatalog.SovietMissileSilo => BattlePointer.Nuke,
                _ => BattlePointer.Storm
            };
        if (CursorModeActive)
        {
            var b = PickStructureAtScreen(mx,my);
            bool own = b != null && b.Owner == PlayerOwner;
            if (_sellMode) return own && _world.CanSell(b!) ? BattlePointer.Sell : BattlePointer.NoSell;
            return own && GameWorld.CanRepairSite(b!) && (_world.IsRepairing(b!) || b!.Hp < b.MaxHp)
                ? BattlePointer.Repair : BattlePointer.NoRepair;
        }
        if (BuildType != null) return BattlePointer.Arrow;
        var (x,y) = SurfacePointAt(mx,my);
        bool inside = _world.IsInside(x,y);
        var actor = PickUnitAtScreen(mx,my);
        var building = actor != null ? null : PickStructureAtScreen(mx,my);
        bool selectable = actor != null || building != null;
        bool enemy = selectable && (actor?.Owner ?? building!.Owner) != PlayerOwner;
        bool force = Input.IsKeyDown(Key.Control);
        var select = selectable ? BattlePointer.Select : BattlePointer.Arrow;
        var selected = _world.SelectedUnits;
        if (_skillTarget==null && HasOwnSelectedUnits())
        {
            var intent=RouteAtPointer();
            if (intent==RouteIntent.Escort)
                return PointerRules.CanEscort(selected,actor,PlayerOwner) ? BattlePointer.Rally : BattlePointer.Denied;
            if (intent==RouteIntent.ForceMove && MirageDisguiseCursorActive() &&
                (selectable || TryPickTreeAt((int)MathF.Floor(tile.X),(int)MathF.Floor(tile.Y))))
                return BattlePointer.Disguise;
            if (intent!=RouteIntent.None)
            {
                var move=MovePointer(x,y,inside,route:true);
                if (move==BattlePointer.NoMove) return move;
                return intent==RouteIntent.AttackMove ? BattlePointer.Approach :
                    intent==RouteIntent.Plan ? BattlePointer.Rally : move;
            }
        }
        if(!force && !selectable && _skillTarget is null or SkillCommand.Capture && _world.Bridges.Count>0 &&
            RepairPoint(x,y,mx,my)!=null)
            foreach(var u in selected)
                if(u.Owner==PlayerOwner && _world.BridgeEngineer(u))return BattlePointer.Repair;
        switch (_skillTarget)
        {
            case SkillCommand.Capture when building is {IsUnderConstruction:false} && building.Owner==PlayerOwner:
                return building.Hp<building.MaxHp || _world.HasCharge(building) ? BattlePointer.Repair : BattlePointer.NoEnter;
            case SkillCommand.Infiltrate: return PointerRules.Infiltrate(building,PlayerOwner,_world);
            case SkillCommand.Capture: return enemy && building != null && GameWorld.CanCapture(building)
                ? BattlePointer.Enter : BattlePointer.NoEnter;
            case SkillCommand.Rally: return inside ? BattlePointer.Rally : BattlePointer.NoRally;
            case SkillCommand.Pack: return _world.AllowMcvRedeploy && inside && !selectable ? BattlePointer.Move : BattlePointer.NoMove;
            case SkillCommand.MotionSkill:
                foreach (var u in selected)
                    if (_skills.CanExecute(u,PlayerOwner,SkillCommand.MotionSkill,_panel.Overlay) && _world.CanUseMotionSkill(u,x,y))
                        return BattlePointer.Move;
                return BattlePointer.NoMove;
            case SkillCommand.Move: return MovePointer(x,y,inside);
            case SkillCommand.Attack when !force && !enemy: return BattlePointer.Denied;
        }
        if (building!=null && building==_world.SelectedStructure && building.Owner==PlayerOwner &&
            _world.GarrisonSize(building)>0) return BattlePointer.Unload;
        if (_skillTarget == null && !force && Input.IsKeyDown(Key.Shift)) return select;
        if (!HasOwnSelectedUnits())
        {
            if (!force && _skillTarget==null && !enemy &&
                PointerRules.Factory(_skills,_world,building) is {} primary) return primary;
            if (!selectable && _world.SelectedStructure is {} factory && factory.Owner == PlayerOwner)
            {
                if (BuildingCatalog.IsConstructionYard(factory.Type))
                    return _world.AllowMcvRedeploy && inside ? BattlePointer.Move : BattlePointer.NoMove;
                if (ProductCatalog.ForFactory(factory.Type).Length > 0) return inside ? BattlePointer.Rally : BattlePointer.NoRally;
            }
            return select;
        }
        if (!force && _skillTarget == null && actor != null && SpecialPointer(actor) is {} action) return action;
        if (!force && ((IDamageable?)actor??building) is {} special)
            foreach(var u in selected)
            {
                if (_world.BombCommand(u,special)) return u.CanDisarm ? BattlePointer.Repair : BattlePointer.Demolish;
                if (special is Structure tower && u.IsCharging(tower)) return BattlePointer.Attack;
            }
        if (!force && actor!=null && actor.Owner==PlayerOwner)
            foreach (var repairer in selected)
                if (repairer.CanRepair(actor)) return BattlePointer.Repair;
        if (!force && building is {IsDead:false,IsUnderConstruction:false} && building.Owner==PlayerOwner)
            foreach (var actorUnit in selected)
            {
                if (actorUnit.CanRepairBuilding && (building.Hp<building.MaxHp || _world.HasCharge(building))) return BattlePointer.Repair;
                if (_world.CanService(actorUnit,building)) return BattlePointer.Repair;
                if (_world.CanGarrison(actorUnit,building)) return BattlePointer.Enter;
            }
        if (force || enemy || _skillTarget == SkillCommand.Attack)
        {
            bool approach = false;
            foreach (var u in selected)
            {
                if (!SkillCatalog.Eligible(u,PlayerOwner)) continue;
                if (!force && _skillTarget == null && building != null)
                {
                    if (u.IsInfiltrator) return PointerRules.Infiltrate(building,PlayerOwner,_world);
                    if (u.Type == ProductCatalog.EngineerType)
                        return GameWorld.CanCapture(building) ? BattlePointer.Enter : BattlePointer.NoEnter;
                    if (u.HasC4) return BattlePointer.Demolish;
                }
                if (actor!=null && !u.CanTargetUnit(actor))
                {
                    if (actor.IsSubmerged && u.CanLaunchAsw) return BattlePointer.Attack;
                    continue;
                }
                if (actor!=null && u.CanDemolish(actor)) return BattlePointer.Demolish;
                if (u.IsMindController && actor != null) return BattlePointer.Mind;
                if (!SkillCatalog.Supports(u,SkillCommand.Attack) ||
                    (actor == null && !(building!=null ? u.CanTargetStructure(building) : _world.CanTargetCell(u,x,y)))) continue;
                if (u.RejectWeaponOrder((IDamageable?)actor ?? building,x,y)) continue;
                float dx = (actor?.X ?? building?.CenterX ?? x)-u.X;
                float dy = (actor?.Y ?? building?.CenterY ?? y)-u.Y;
                float range = u.RangeAgainst((IDamageable?)actor ?? building);
                if (dx*dx+dy*dy <= range*range) return BattlePointer.Attack;
                approach = true;
            }
            return approach ? BattlePointer.Approach : BattlePointer.Denied;
        }
        if (selectable)
        {
            bool rejected = false;
            foreach (var u in selected)
            {
                if (!SkillCatalog.Eligible(u,PlayerOwner) || u == actor) continue;
                if (actor is { CargoCapacity: > 0 } && !u.IsNaval)
                {
                    if (PointerRules.CanBoard(u,actor)) return BattlePointer.Enter;
                    rejected = true;
                }
                if (u.IsAircraft && u.IsAirborne && ((actor != null && GameWorld.IsCarrier(actor)) ||
                    building is {Type:BuildingCatalog.Airfield, IsUnderConstruction:false})) return BattlePointer.Enter;
                if (u.Type == ProductCatalog.HarvesterType && building is {IsUnderConstruction:false}
                    && BuildingCatalog.IsRefinery(building.Type))
                    return BattlePointer.Enter;
            }
            return rejected ? BattlePointer.NoEnter : select;
        }
        return MovePointer(x,y,inside);
    }

    private BattlePointer MovePointer(float x, float y, bool inside,bool route=false)
    {
        if (!inside) return BattlePointer.NoMove;
        bool mine = !route && _skillTarget == null && _world.OreAt((int)x,(int)y)>0, canMove = false;
        foreach (var u in _world.SelectedUnits)
        {
            if (!SkillCatalog.Eligible(u,PlayerOwner)) continue;
            mine &= u.Type == ProductCatalog.HarvesterType;
            if (!u.IsDeployed && !u.IsDeployTransactional && (u.IsAirTarget ||
                _world.IsPassable((int)x,(int)y,u.CanCrushDecorations,u.IsHovering,u.IsNaval))) canMove=true;
        }
        return mine ? BattlePointer.Attack : canMove ? BattlePointer.Move : BattlePointer.NoMove;
    }

    private (float X,float Y) OrderAnchor(Unit unit)
    {
        if (_unitPicks.TryAnchor(unit,out var point)) return point;
        // 视口外没有拾取几何。沿用插值脚点、舰体升沉和飞行高度。
        var feet=FeetPosition(unit);
        if (unit.IsAircraft) feet.Y-=AircraftHoverLift(unit);
        return feet;
    }

    private void DrawOrderLines()
    {
        float age = _elapsed - _lastOrderSeconds;
        bool batch = false;
        foreach (var unit in _world.SelectedUnits)
        {
            if (unit.Owner != PlayerOwner || !PointerRules.ShowLine(unit,age,_skills.ActionLineFrames)) continue;
            var a = OrderAnchor(unit);
            var b = UnitSurfacePoint(unit,unit.GoalX,unit.GoalY);
            if (!batch) { Renderer.BeginLineBatch(); batch = true; }
            Renderer.AddLine(a.X,a.Y,b.X,b.Y,1,0,1,0,1);
            Renderer.AddLine(a.X-1.5f,a.Y,a.X+1.5f,a.Y,3,0,1,0,1);
            Renderer.AddLine(b.X-1.5f,b.Y,b.X+1.5f,b.Y,3,0,1,0,1);
        }
        if (batch) Renderer.EndLineBatch();
    }
}
#endif
