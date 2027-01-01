#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;
using static Nex.App.SkillCommand;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private readonly SkillCatalog _skills = SkillCatalog.Load();
    private readonly List<Unit> _skillUnits = new();
    private readonly List<PanelCell> _skillCells = new();
    private readonly Dictionary<string, SkillButton> _productButtons = new();
    private Structure? _skillBuilding;
    private SkillCommand? _skillTarget;
    private bool SkillModal => _mirageWheelOpen || _weaponPickerOpen || _deckWheelOpen;
    private readonly LocalCommandPanel _panel = new();
    private const string ProductKeys = "ZXCVBNMHDFTY";

    private void UpdateSkillPanel()
    {
        _skillCells.Clear();
        var building = _world.SelectedStructure;
        if (building?.Owner != PlayerOwner || building.IsDead) building = null;
        bool changed = building != _skillBuilding;
        _skillBuilding = building;
        int count = 0;
        foreach (var u in _world.SelectedUnits)
        {
            if (!SkillCatalog.Eligible(u, PlayerOwner)) continue;
            if (count >= _skillUnits.Count) { _skillUnits.Add(u); changed = true; }
            else if (_skillUnits[count] != u) { _skillUnits[count] = u; changed = true; }
            count++;
        }
        if (count < _skillUnits.Count)
        {
            _skillUnits.RemoveRange(count, _skillUnits.Count - count);
            changed = true;
        }
        if (changed || _observing) { _skillTarget = null; _panel.Reset(); }
        if (_observing || _matchOver || TerrainPreview) return;
        do
        {
            _skillCells.Clear();
            if (building != null) BuildingCommands(building);
            else foreach (var u in _skillUnits) UnitCommands(u);
            _panel.Arrange(_skillCells);
            if (_skillCells.Count != 0 || _panel.Overlay == null) break;
            _panel.Reset(); // Empty or invalid subpage must never trap the player.
        } while (true);
        if (building != null && _panel.Base?.Products == true && SkillCatalog.Factory(building) &&
            _skills.ShowProducts(building.Type)) ProductCommands(building);
        _skillLift = 0;
        // 指令栏只为最终停靠区域让位，不跟着详情的入场动画移动。
        if (DetailHost is {} host)
        {
            var dock=DockedDetailLayout(host);
            if ((dock.X+dock.W)*dock.Scale>=SkillX*SkillScale) LiftAbove(dock.Y*dock.Scale);
        }
        else if (count>=4 && TryGetUnitPanelRect(out _,out var top,out var right,out _) && right>=SkillX*SkillScale)
            LiftAbove(top);
        void LiftAbove(float y) => _skillLift=Math.Clamp(Height-y,0,Math.Max(0,Height-(SkillHeight+84)*SkillScale));
        if (_skillTarget is {} target && !_skillCells.Exists(c => c.Button.Command == target && c.Reason == null))
            _skillTarget = null;
    }

    private void UnitCommands(Unit u)
    {
        var buttons = _skills.For(u.Type, false, _panel.Overlay);
        for (int i = 0; i < buttons.Count; i++)
        {
            var b = buttons[i];
            if (!b.Navigation && !SkillCatalog.Supports(u,b.Command)) continue;
            int index = 0;
            while (index < _skillCells.Count && _skillCells[index].Button != b) index++;
            if (index < _skillCells.Count && _skillCells[index].Reason == null) continue;
            var reason = b.Navigation ? null : SkillCatalog.Blocked(u,b.Command);
            if (b.Command == MotionSkill && _world.MotionCooldown(u) > 0)
                reason ??= $"冷却剩余 {MathF.Ceiling(_world.MotionCooldown(u))} 秒";
            if (b.Command == Deck && _world.DockedAircraft(u).Count == 0) reason = "甲板没有停靠的飞机";
            string name = b.Command switch
            {
                Deploy when u.IsHelicopter => u.IsAirborne ? "降落" : "起飞",
                Deploy when u.IsDeployed => "收起",
                Deploy when u.DeployInto != null => "展开基地",
                Dive when u.DiveRequested => "上浮",
                SkillCommand.Cycle => u.WeaponKind == AircraftWeaponKind.Air ? "切对地" : "切对空",
                _ => b.Name
            };
            var cell = new PanelCell(b,name,reason,b.Command switch
            {
                Deploy => u.IsDeployed || u.IsManualLanded,
                Dive => u.DiveRequested,
                Disguise => u.IsDisguised,
                Unload => u.IsUnloading,
                _ => false
            }, Count:b.Command == Unload ? u.Cargo.Count : 0);
            if (index == _skillCells.Count) _skillCells.Add(cell);
            else if (reason == null) _skillCells[index] = cell;
        }
    }

    private void BuildingCommands(Structure s)
    {
        string? busy = s.IsPacking ? "正在打包" : s.IsUnderConstruction ? "建筑尚未完工" : null;
        foreach (var b in _skills.For(s.Type,true,_panel.Overlay))
        {
            if (!b.Navigation && !SkillCatalog.Supports(s,b.Command)) continue;
            string? reason = b.Navigation ? null : busy;
            string label = b.Name;
            bool lit = false;
            float progress = -1;
            switch (b.Command)
            {
                case Repair: lit = _repairMode || _world.IsRepairing(s); break;
                case Sell: lit = _sellMode; break;
                case Rally: lit = s.HasRally; break;
                case Pack when !_world.AllowMcvRedeploy: reason = "本局禁止基地打包"; break;
                case Launch:
                    if (!_world.AllowSuperWeapons) { reason = SuperWeaponsDisabled; break; }
                    label = s.Type switch
                    {
                        BuildingCatalog.WeatherControl => "闪电风暴",
                        BuildingCatalog.SovietMissileSilo => "核弹打击",
                        BuildingCatalog.SovietIronCurtain => "铁幕",
                        _ => "超时空"
                    };
                    progress = s.SuperWeaponCharge;
                    if (!s.IsSuperWeaponReady) reason ??= "超级武器正在充能";
                    lit = _superWeaponTargeting == s;
                    break;
            }
            _skillCells.Add(new(b,label,reason,lit,progress));
        }
    }

    private void ProductCommands(Structure s)
    {
        string? busy = s.IsPacking ? "正在打包" : s.IsUnderConstruction ? "建筑尚未完工" : null;
        int i = 0;
        var tab = BuildingCatalog.FactoryKind(s.Type) == BuildingCatalog.Barracks ? BuildTab.Infantry : BuildTab.Vehicles;
        foreach (var item in BuildTabCatalog.Items(tab, _playerFaction))
        {
            if (item.ProductType is not string type || ProductCatalog.IsCarrierDeckVariant(type) ||
                !ProductCatalog.CanProduce(s.Type,type)) continue;
            if (!_productButtons.TryGetValue(type, out var button))
            {
                button = new(Produce, Title(item), PauseSingleProduct?"左键生产或继续，右键暂停最后一单，再按撤销":"左键生产，Shift 批量，右键撤销尾单",
                    i < ProductKeys.Length ? ProductKeys[i] : 0, Produce, type);
                _productButtons[type] = button;
            }
            i++;
            int n = _world.ProductionQueueCount(s,type);
            var bill = _world.ActiveBill(s,type);
            var reason = busy ?? (bill?.Held == true ? null :
                !_world.IsProductUnlocked(PlayerOwner,type) ? MatchRestriction(item) ?? "科技条件未满足" :
                n >= GameWorld.MaxProductionQueue ? "该产品队列已满" :
                ProductCatalog.NeedsBerth(type) && !_world.HasFreeAirfieldBerth(PlayerOwner) ? "没有空闲机位" : null);
            _skillCells.Add(new(button, bill?.Held == true ? "继续生产" : bill?.Waiting == true ? "等待资金" : button.Name,
                reason, bill != null, bill?.Progress ?? -1, n, _panel.Extent+i));
        }
    }

    // 混编冲突优先响应可用的按钮。扩展指令保留潜艇、伪装、挂载、甲板的原有优先级。
    private static string SkillId(SkillButton b) => b.Command switch
    {
        Stop=>"StopObject",Deploy or Pack=>"DeployObject",Repair=>"ToggleRepair",Sell=>"ToggleSell",
        Build=>"StructureTab",Defense=>"DefenseTab",Move=>"NexMove",Attack=>"NexAttack",Unload=>"NexUnload",
        Dive or Disguise or Loadout or Deck=>"NexSpecial",SkillCommand.Cycle=>"NexCycle",Harvest=>"NexHarvest",
        Infiltrate or Capture or Launch=>"NexInteract",Rally=>"NexRally",
        Produce when b.Key!=0=>"NexProduct"+(ProductKeys.IndexOf((char)b.Key)+1),
        _=>""
    };

    private int KeyIndex(int key)
    {
        if (key == 0) return -1;
        int best = -1, priority = int.MaxValue;
        for (int i = 0; i < _skillCells.Count; i++)
        {
            var cell = _skillCells[i];
            if (Bindings[SkillId(cell.Button)] != key) continue;
            int p = cell.Button.Command switch { Dive => 0, Disguise => 1, Loadout => 2, Deck => 3, _ => 4 };
            if (cell.Reason != null) p += 10;
            if (p < priority) { best = i; priority = p; }
        }
        return best;
    }

    private void SkillKey(int key)
    {
        if (SkillModal)
        {
            var menu = _mirageWheelOpen ? Disguise : _weaponPickerOpen ? Loadout : Deck;
            if (_skillCells.Exists(c => c.Button.Command == menu && Bindings[SkillId(c.Button)] == key))
            {
                CloseMirageWheel();
                CloseWeaponPicker();
                CloseCarrierDeckWheel();
            }
            return;
        }
        UpdateSkillPanel();
        if (key == Bindings["NexFocus"] && _panel.Groups > 1)
        {
            _panel.Cycle();
            _skillTarget = null;
            UpdateSkillPanel();
            return;
        }
        int i = KeyIndex(key);
        if (i >= 0) { ActivateSkill(_skillCells[i]); return; }
    }

    private bool ClickSkillPanel()
    {
        if (SkillModal) return false;
        UpdateSkillPanel();
        if (!OverSkillPanel) return false;
        int i = SkillHover();
        if (i >= 0) ActivateSkill(_skillCells[i]);
        return true;
    }

    private void CancelSkillProduction()
    {
        int i = SkillHover();
        if (i >= 0 && _skillCells[i].Button.Product is string type &&
            _skillBuilding is { IsDead:false } s && s == _world.SelectedStructure && s.Owner == PlayerOwner)
            CancelProductGesture(type,s);
    }

    private void ActivateSkill(PanelCell cell)
    {
        if (cell.Reason != null || cell.Button.Command == Nothing) return;
        var cmd = cell.Button.Command;
        var previous = _skillTarget;
        _skillTarget = null;
        if (cmd is Repair or Sell) { ToggleTool(cmd == Repair ? 0 : 1); return; }
        BuildType = null;
        _repairMode = _sellMode = false;
        var oldWeapon = _superWeaponTargeting;
        _superWeaponTargeting = null;
        if (_panel.Navigate(cell.Button))
        {
            UpdateSkillPanel();
            _sound?.PlayUi();
            return;
        }
        switch (cmd)
        {
            case Build: SelectTab(0); return;
            case Defense: SelectTab(1); return;
            case Launch: _superWeaponTargeting = oldWeapon == _skillBuilding ? null : _skillBuilding; break;
            case Produce when _skillBuilding is {} s && cell.Button.Product is string type:
                if (_world.ActiveBill(s,type) is { Held:true } bill) bill.Held = false;
                else for (int i = 0; i < (Input.LeftPressed && Input.IsKeyDown(Key.Shift) ? ProductionBatch : 1); i++)
                    if (!_world.QueueSidebarUnit(s,type)) break;
                break;
            case MotionSkill: case Move: case Attack: case Rally: case Pack: case Capture: case Infiltrate:
                if (previous != cmd) _skillTarget = cmd;
                break;
            case Disguise: TryOpenMirageWheel(); break;
            case Deck: ToggleCarrierDeckWheel(); break;
            case Loadout: TryOpenWeaponPicker(); break;
            case SkillCommand.Cycle: _world.CycleAircraftWeapon(SkillActors(cmd)); break;
            default:
                foreach (var u in SkillActors(cmd))
                    switch (cmd)
                    {
                        case Deploy:
                            if (u.IsHelicopter) u.ToggleHelicopterLanding();
                            else u.ToggleDeploy();
                            break;
                        case Stop: _world.OrderPlayerStop(u); break;
                        case Harvest: _world.OrderHarvest(u); break;
                        case Unload: _world.OrderUnloadAll(u); break;
                        case Dive: u.ToggleDive(); break;
                    }
                break;
        }
        _sound?.PlayUi();
    }

    private List<Unit> SkillActors(SkillCommand cmd) =>
        _skillUnits.FindAll(u => _skills.CanExecute(u,PlayerOwner,cmd,_panel.Overlay));

    private void CommitSkillTarget()
    {
        if (_skillTarget is not {} cmd) return;
        var (x,y) = SurfacePointAt(Input.MouseX,Input.MouseY);
        IDamageable? target = null;
        if (_skillBuilding == null && cmd is not (Move or MotionSkill))
        {
            target = PickUnitAtScreen(Input.MouseX,Input.MouseY);
            target ??= PickStructureAtScreen(Input.MouseX,Input.MouseY);
        }
        if (target == null && !_world.IsInside(x,y)) return;
        if (_skillBuilding is {} s)
        {
            if (cmd == Rally) _world.SetRallyPoint(s,x,y);
            else if (cmd != Pack || PickWorldUnit(x,y,.9f) != null || PickWorldStructure(x,y) != null ||
                PickStructureAtScreen(Input.MouseX,Input.MouseY) != null ||
                !_world.BeginPackStructure(s,x,y)) return;
        }
        else
        {
            var units = SkillActors(cmd);
            if (units.Count == 0) return;
            if(cmd==Capture && target==null && TryBridgeOrder(units,x,y)){_skillTarget=null;return;}
            if (cmd == MotionSkill)
            {
                bool cast = false;
                foreach (var unit in units) cast |= _world.UseMotionSkill(unit,x,y);
                if (!cast) return;
            }
            else if (cmd == Move)
            {
                _world.OrderMoveGroup(units,x,y);
            }
            else
            {
                bool force = cmd == Attack && Input.IsKeyDown(Key.Control);
                if (cmd is Capture or Infiltrate && target is not Structure { IsUnderConstruction:false }) return;
                if (target is Structure site && (cmd == Infiltrate && !_world.CanOrderInfiltration(site) ||
                    cmd == Capture && site.Owner != PlayerOwner && !GameWorld.CanCapture(site))) return;
                if (target == null)
                {
                    if (!force || RejectAttackInput(units,null,x,y)) return;
                    _world.OrderAttackGround(units,x,y);
                }
                else
                {
                    if (target.IsDead || (!force && target.Owner == PlayerOwner && cmd!=Capture) ||
                        target is Unit tu && IsHiddenFromPlayer(tu) ||
                        target is Structure ts && IsHiddenFromPlayer(ts)) return;
                    if (cmd == Attack && RejectAttackInput(units,target,x,y)) return;
                    _world.OrderAttack(units,target);
                }
            }
        }
        _skillTarget = null;
        FlashMoveTarget(x,y);
    }
}
#endif
