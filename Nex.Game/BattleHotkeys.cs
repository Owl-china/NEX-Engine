#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Nex.Core;
using Nex.Engine;
using static Nex.App.OpsCanvas;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private static KeyBindings Bindings => KeyBindings.Current;
    private static readonly string[] TabCommands={"StructureTab","DefenseTab","InfantryTab","UnitTab"};
    private readonly Dictionary<int,(float X,float Y,float Zoom)> _views=new();
    private GameWorld? _keyWorld;
    private bool _optionsOpen,_planning;
    private KeyboardEditor? _battleEditor;
    private Unit? _following;
    private (float X,float Y)? _radarEvent;
    private float _cheerAt=-1,_selectAt=-1;
    private string _selectKind="";
    private readonly List<(float X,float Y)> _route=new();
    private readonly Dictionary<int,float> _radarHp=new();

    private void CheckKeyboardWorld()
    {
        if(ReferenceEquals(_world,_keyWorld))return;
        if (_keyWorld != null) _keyWorld.CombatLoss -= AvLoss;
        _keyWorld=_world;
        ResetAvionics();
        _views.Clear();
        _radarEvent=null;
        ResetBattleGuidance();
        _radarHp.Clear();
        _structureHealth.Clear();
        _following=null;
        _cheerAt=_selectAt=-1;
        _selectKind="";
        _lastGroupKey=0;
        _planning=false;
        _route.Clear();
    }

    private bool SidebarPageFocus => !_observing && !TerrainPreview && !SkillModal &&
        Input.MouseX>=SidebarLeft && Input.MouseX<Width && Input.MouseY>=TabsY && Input.MouseY<SidebarFooterTop && MaxScroll>0;

    private bool PanKey(int key)
    {
        if(!Input.IsKeyDown(key))return false;
        int code=key|(Input.IsKeyDown(Key.Shift)?256:0)|(Input.IsKeyDown(Key.Control)?512:0)|(Input.IsKeyDown(Key.Alt)?1024:0);
        bool overBar=SidebarPageFocus;
        if (Bindings.BlocksPan(code|2048,overBar) || Bindings.BlocksPan(code,overBar)) return false;
        _following=null;
        return true;
    }

    private void DispatchCommand(int chord)
    {
        if(Bindings.Resolve(chord) is not {} entry)return;
        string id=entry.Id;
        if(id=="Options")
        {
            HandleBattleButton(BattleButton.Cancel);
            _optionsOpen=true;
            return;
        }
        if(SkillModal) { SkillKey(chord); return; }
        if (id=="NexFootprint")
        {
            if (_weatherLab) _showInfantryFootprint=!_showInfantryFootprint;
            return;
        }
        if(id.StartsWith("Nex") && entry.Category=="NEX 工具")return;
        if(entry.Reserved) { Notice(entry.Name+"  ·  "+entry.Category); return; }
        if(id.StartsWith("Team",StringComparison.Ordinal)) { TeamCommand(id,entry.Number);return; }
        int tab=Array.IndexOf(TabCommands,id);
        if(tab>=0) { SelectTab(tab); return; }
        if(id.StartsWith("SetView",StringComparison.Ordinal))
        {
            _views[entry.Number]=(_cameraX,_cameraY,_zoom);
            Notice("已保存视图 "+entry.Number);
            return;
        }
        if(id.StartsWith("View",StringComparison.Ordinal))
        {
            _following=null;
            if(_views.TryGetValue(entry.Number,out var v)) (_cameraX,_cameraY,_zoom)=v;
            else Notice("尚未保存视图 "+entry.Number);
            return;
        }
        switch(id)
        {
            case "ToggleRepair": ToggleTool(0); break;
            case "ToggleSell": ToggleTool(1); break;
            case "SidebarUp": case "RightSidebarUp": case "LeftSidebarUp": Scroll(-1); break;
            case "SidebarDown": case "RightSidebarDown": case "LeftSidebarDown": Scroll(1); break;
            case "SidebarPageUp": case "SidebarPageDown":
                if (Bindings.PageKeyEnabled(chord,SidebarPageFocus))
                    Scroll(id=="SidebarPageUp"?-SidebarCameoRows:SidebarCameoRows);
                break;
            case "CenterView":
                _following=null;
                if(_world.SelectedUnits.Count>0) CenterCameraOn(_world.SelectedUnits);
                else if(_world.SelectedStructure is {} s) FocusHotkey(s.CenterX,s.CenterY);
                break;
            case "CenterBase":
                var yard=_world.Structures.FirstOrDefault(s=>!s.IsDead && s.Owner==PlayerOwner && BuildingCatalog.IsConstructionYard(s.Type));
                if(yard!=null) FocusHotkey(yard.CenterX,yard.CenterY);
                else if(_world.Units.FirstOrDefault(u=>EligibleForKey(u) && u.DeployInto!=null) is {} mcv) FocusHotkey(mcv.X,mcv.Y);
                break;
            case "CenterOnRadarEvent":
                FocusRecentAttack();
                break;
            case "Follow":
                var subject=_world.SelectedUnits.FirstOrDefault();
                _following=_following==subject?null:subject;
                break;
            case "PreviousObject": case "NextObject": case "CombatantSelect": case "TypeSelect":
            case "VeterancyNav": case "HealthNav": SelectByCommand(id); break;
            case "AllToCheer": _cheerAt=_elapsed;_sound?.PlayUi();Notice("全军欢呼");break;
            case "StopObject":
                _planning=false;
                _route.Clear();
                _skillTarget=null;
                foreach(var u in OwnSelectedUnits())_world.OrderPlayerStop(u);
                break;
            case "DeployObject":
                if(_world.SelectedStructure is {} site && site.Owner==PlayerOwner && _world.Evacuate(site))break;
                UpdateSkillPanel();
                if(_skillBuilding!=null) SkillKey(chord);
                else foreach(var u in _skillUnits)
                {
                    if(_skills.CanExecute(u,PlayerOwner,SkillCommand.Unload))
                        _world.OrderUnloadAll(u);
                    else if(_skills.CanExecute(u,PlayerOwner,SkillCommand.Deploy))
                    {
                        if(u.IsHelicopter)u.ToggleHelicopterLanding();
                        else u.ToggleDeploy();
                    }
                }
                break;
            case "ScatterObject":
                var units=OwnSelectedUnits();
                for(int j=0;j<units.Count;j++)
                {
                    float angle=MathF.Tau*j/units.Count;
                    var u=units[j];
                    float dx=Bindings.ScatterCells*MathF.Cos(angle),dy=Bindings.ScatterCells*MathF.Sin(angle);
                    if(!_world.IsInside(u.X+dx,u.Y+dy)){dx=-dx;dy=-dy;}
                    _world.OrderMove(u,u.X+dx,u.Y+dy);
                }
                break;
            case "GuardObject":
                foreach(var u in OwnSelectedUnits()) _world.OrderGuard(u,null,Bindings.EscortCells);
                break;
            case "PlanningMode":
                if(HasOwnSelectedUnits()){_route.Clear();_planning=true;Notice("路径规划  ·  左键添加路点，松开按键出发");}
                break;
            case "ScreenCapture": SaveBattleShot(); break;
            default: SkillKey(chord); break;
        }
    }

    private void TeamCommand(string id,int number)
    {
        if(id.StartsWith("TeamClear_",StringComparison.Ordinal))
        {
            // 复用空选存队的清空路径，一并解除自动补员和排队补员的归属。
            if (_world.SelectedUnits.Count!=0 || _world.SelectedStructure!=null)
            {
                Notice("先取消选择，再清除编队 "+number%10);
                return;
            }
            _world.AssignControlGroup(number);
            Notice("已清除编队 "+number%10);
            return;
        }
        if(id.StartsWith("TeamCreate_",StringComparison.Ordinal))
        {
            if (!Bindings.CanStoreTeam(_world.SelectedUnits.Count) || !_world.SelectedUnits.All(EligibleForKey))
            {
                Notice("请先选择己方部队，编队 "+number%10+" 未改变");
                return;
            }
            _world.AssignControlGroup(number);
            return;
        }
        var group=_world.ControlGroup(number).Where(EligibleForKey).ToList();
        if(group.Count==0)return;
        bool add=id.StartsWith("TeamAddSelect_"), center=id.StartsWith("TeamCenter_");
        if(!center)
        {
            _world.SelectMany(add?OwnSelectedUnits().Concat(group).Distinct().ToList():group);
            PlayUnit(_world.SelectionVoice(group[0]),group[0],.85f);
        }
        if(center || !add && number==_lastGroupKey && _elapsed-_lastGroupSeconds<=Bindings.TapTime)
        { _following=null; CenterCameraOn(group); }
        _lastGroupKey=center||add?0:number;
        _lastGroupSeconds=_elapsed;
    }

    private bool EligibleForKey(Unit u)=>SkillCatalog.Eligible(u,PlayerOwner)&&!u.IsDockedOnCarrier;
    private void SelectByCommand(string id)
    {
        bool all=_selectKind==id && _elapsed-_selectAt<=Bindings.TapTime;
        _selectKind=id; _selectAt=_elapsed;
        var selected=OwnSelectedUnits();
        var pool=_world.Units.Where(EligibleForKey).ToList();
        if(pool.Count==0)return;
        if(id is "PreviousObject" or "NextObject")
        {
            int i=selected.Count==0?-1:pool.IndexOf(selected[0]);
            var u=pool[id=="NextObject"?(i+1)%pool.Count:((i<0?0:i)+pool.Count-1)%pool.Count];
            _world.Select(u);
            FocusHotkey(u.X,u.Y);
            return;
        }
        if(id is "HealthNav" or "VeterancyNav")
        {
            if(selected.Count==0)return;
            int Level(Unit u)=>id=="VeterancyNav"?u.Rank:u.Hp*2>u.MaxHp?2:u.Hp*4>u.MaxHp?1:0;
            int level=selected.Max(Level);
            pool=selected.Where(u=>Level(u)==level).ToList();
        }
        else
        {
            var types=selected.Select(u=>u.Type).ToHashSet();
            var visible = all ? null : UnitsOnTacticalScreen(PlayerOwner);
            pool.RemoveAll(u=>visible != null && !visible.Contains(u) || (id=="TypeSelect"?!types.Contains(u.Type):
                !u.IsSelectableCombatant(SkillCatalog.Supports(u,SkillCommand.Attack))));
        }
        if(pool.Count>0)_world.SelectMany(pool);
    }

    private void FocusHotkey(float x,float y)
    {
        _following=null;
        var pt=TileToScreen(x,y);
        _cameraX+=pt.X+TileWidth*Zoom/2-SidebarLeft/2;
        _cameraY+=pt.Y-GroundLift(x,y)-Height/2;
    }
    private void FollowSubject()
    {
        if(_following is not {} u)return;
        if(u.IsDead||u.IsLoaded||IsHiddenFromPlayer(u)||_rightPanDragging||_minimapDragging){_following=null;return;}
        FocusHotkey(u.X,u.Y);
        _following=u;
    }
    private RouteIntent RouteAtPointer() => PointerRules.Route(_planning,Input.IsKeyDown(Key.Control),
        Input.IsKeyDown(Key.Shift),Input.IsKeyDown(Key.Alt));
    private bool TryRouteClick()
    {
        var intent=RouteAtPointer();
        if (intent==RouteIntent.None) return false;
        var units=OwnSelectedUnits();
        if (units.Count == 0) return false;
        if (intent==RouteIntent.Escort)
        {
            var target=PickUnitAtScreen(Input.MouseX,Input.MouseY);
            if (!PointerRules.CanEscort(units,target,PlayerOwner)) Notice("请选择能被所选部队护卫的己方单位");
            else foreach (var u in units) _world.OrderGuard(u,target,Bindings.EscortCells);
            return true;
        }
        var (x,y)=SurfacePointAt(Input.MouseX,Input.MouseY);
        // 无效的组合指令也要消费，避免退回 Ctrl 强攻。
        if (!_world.IsInside(x,y)) return true;
        if(intent==RouteIntent.Plan)
        {
            if(_route.Count<Bindings.RouteLimit)_route.Add((x,y));
            Notice("路径规划  ·  "+_route.Count+" / "+Bindings.RouteLimit);
        }
        else if(intent==RouteIntent.AttackMove) _world.OrderRoute(units,new[]{(x,y)},true);
        else _world.OrderMoveGroup(units,x,y);
        return true;
    }
    private void DrawPlannedRoute()
    {
        if(_route.Count==0 || _world.SelectedUnits.Count==0)return;
        var unit=_world.SelectedUnits[0];
        var prev=OrderAnchor(unit);
        var g=new OpsCanvas(Input,Width,Height,Renderer,1);
        int n=0;
        foreach(var point in _route)
        {
            var p=GroundPointOf(point.X,point.Y);
            g.Line(prev.X,prev.Y,p.X,p.Y,Ice,.92f,2);
            g.Dot(p.X,p.Y,12,Night,.93f);
            g.Ring(p.X,p.Y,12,12,Ice,1);
            g.Text((++n).ToString(),p.X,p.Y-9,13,Snow,1,.5f);
            prev=p;
        }
    }

    private void FinishRoute()
    {
        _planning=false;
        if(_route.Count>0){_world.OrderRoute(OwnSelectedUnits(),_route.ToArray(),false);_lastOrderSeconds=_elapsed;}
        _route.Clear();
        _noticeTime=0;
    }

    protected override void OnCaptureResult(string path,bool saved) =>
        Notice(saved?"截图已保存  "+path:"截图写入失败，请检查图片目录及磁盘空间");

    private void SaveBattleShot()
    {
        try
        {
            string dir=Path.Combine(Bindings.Battle.ReadString("CaptureRoot")!,DateTime.Now.ToString("yyyy-MM-dd"),"NEX战场");
            Directory.CreateDirectory(dir);
            string name=DateTime.Now.ToString("HHmmss-fffffff")+".bmp";
            CaptureFrame(Path.Combine(dir,name));
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException)
        { Notice("无法保存截图，请检查图片目录及写入权限"); }
    }

    private void UpdateBattleOptions()
    {
        var g=new OpsCanvas(Input,Width,Height);
        if(_battleEditor!=null)
        {
            if(_battleEditor.Update(g,Input))_battleEditor=null;
            return;
        }
        float x=g.W/2-169,y=g.H/2-67;
        if(_confirmLeave)
        {
            if(Input.PressedChord==Key.Escape || Bindings.Pressed(Input,"Options") || Input.LeftPressed&&g.Hit(x,y,338,54))
                _confirmLeave=false;
            else if(Input.LeftPressed&&g.Hit(x,y+68,338,54))
            {
                _confirmLeave=_optionsOpen=false;
                ReturnToMenu(escapeHeld:false);
            }
            return;
        }
        if(Input.PressedChord==Key.Escape || Bindings.Pressed(Input,"Options") || Input.LeftPressed&&g.Hit(x,y,338,54))
            _optionsOpen=false;
        else if(Input.LeftPressed&&g.Hit(x,y+68,338,54))_battleEditor=new KeyboardEditor(Bindings);
        else if(Input.LeftPressed&&g.Hit(x,y+136,338,54))
        {
            if(_world.Experience.ConfirmExit) { _confirmLeave=true; return; }
            _optionsOpen=false;
            ReturnToMenu(escapeHeld:false);
        }
    }
    private void DrawBattleOptions()
    {

        var g=new OpsCanvas(Input,Width,Height,Renderer);
        if(_battleEditor!=null){_battleEditor.Draw(g);return;}
        float x=g.W/2-169,y=g.H/2-67;
        g.Box(0,0,g.W,g.H,Night,.76f);
        g.Box(x-36,y-96,410,324,Night,.97f);
        g.Corners(x-36,y-96,410,324,Ice,16);
        if(_confirmLeave)
        {
            g.Text("退出当前对局？",x+169,y-73,27,Snow,1,.5f);
            g.Primary("取消退出",x,y,338,Ice);
            g.Option("放弃对局并返回主菜单",x,y+68,338,54,false,Amber,18);
            g.Text("当前进度将丢失，无法继续本局",x+169,y+158,16,Mist,1,.5f);
            return;
        }
        g.Text("游戏暂停",x+169,y-73,29,Snow,1,.5f);
        g.Primary("继续游戏",x,y,338,Ice);
        g.Option("自定义快捷键",x,y+68,338,54,false,Ice,18);
        g.Option("返回主菜单",x,y+136,338,54,false,Amber,18);
    }
}
#endif
