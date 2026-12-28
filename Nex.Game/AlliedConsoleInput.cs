#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private static AlliedConsoleRules DeckRules => AlliedConsoleRules.Active;
    private bool DeckOn => AlliedEnhanced && DeckRules.Enabled && !_observing && !TerrainPreview;
    private bool SplitBranches => DeckOn && DeckRules.VehicleTabs;
    private float KeyTravel => DeckMotion ? DeckRules.TravelPx : 0;
    private float DeckScale => Math.Min(SkillScale,Math.Min(SidebarLeft/680f,Height/410f));
    private float DeckRight => SidebarLeft/DeckScale-12;
    private float DeckX => _weatherLab ? DeckRight-296 : 12;
    private const float DetailWidth=348;
    private float DeckPanelX => _weatherLab || _deckPage==3 ? DeckRight-DetailWidth : DeckX;
    private float DeckPanelY => 54;
    private int DeckRows => Math.Min(Math.Max(1,DeckCount),Math.Clamp((int)((Height/DeckScale-220)/43),3,8));
    private float DeckPanelHeight => _deckPage switch { 1 or 2=>98+43*DeckRows,4=>196, _=>146 };
    private int _branch=1,_deckPage,_deckOffset,_deckClick;
    private bool _branchChanged,_stripFolded;
    private float _clickAt=-10,_testAt=-20,_alarmAt=-20,_voltageAt=-20,_restartAt=-20;
    private float _deckSample,_creditRoll,_alarmX,_alarmY,_baseHit=-20;
    private int _displayCredits;
    private bool _hadPower,_scopeReady;
    private GameWorld? _deckWorld;
    private readonly List<int> _balances=new();
    private readonly List<ConsoleOrder> _deckOrders=new();
    private readonly List<(float Time,string Label,float X,float Y)> _deckLog=new();
    private readonly Dictionary<int,(int Rank,float Since)> _grades=new();
    private readonly List<int> _removedGrades=new();
    private readonly HashSet<Structure> _repairSet=new();
    private readonly List<Unit> _teleportGroup=new();
    private ProductionBill? _dragBill;
    private bool _sweepRepair,_gridHeld;
    private string? _holdProduct;
    private float _holdAt,_peekAt;
    private int _pressedTab,_peekKey,_peekCommand;
    private string? _keyAction;
    private bool _previewing;
    private (float X,float Y,float Zoom,Unit? Follow)? _oldCamera;
    private Unit? _hoverUnit;
    private Structure? _hoverSite;
    private float _hoverAt;
    private readonly Dictionary<(bool IsSite,int Id),float> _alertSources=new();
    private readonly HashSet<int> _constructionWatch=new();
    private readonly Dictionary<int,float> _newlyOnline=new();
    private bool OnLabControls => _weatherLab && (OverLabToggle || !_labHidden &&
        Input.MouseX>=LabPanelLeft && Input.MouseX<LabPanelLeft+LabPanelWidth &&
        Input.MouseY>=LabPanelTop && Input.MouseY<LabDirPanelTop+LabDirPanelHeight);
    private const int LogPage=1,OrderPage=2,SkyPage=3,CashPage=4;

    private int AvailableSlots(int tab)
    {
        int result=0;
        foreach(var s in _choices[tab])if(!s.Locked)result++;
        return result;
    }

    private static int BranchFor(BuildItem item) => item.FactoryType switch
    { BuildingCatalog.NavalYard=>0,BuildingCatalog.Airfield=>2,_=>1 };

    private void SwitchBranch(int next)
    {
        _branch=next;_firstRow[3]=0;_branchChanged=true;
        _lastHover=-1;RefreshChoices();
    }

    private void ResetFlightDeck()
    {
        _deckWorld=null;_branch=DeckRules.ArmyDefault;_deckPage=_deckOffset=_deckClick=0;
        _branchChanged=_stripFolded=_scopeReady=false;
        _deckOrders.Clear();_deckLog.Clear();_balances.Clear();_grades.Clear();_traces.Clear();
        _oldCamera=null;CancelDeckHold();
        _testAt=_alarmAt=_baseHit=_voltageAt=_restartAt=_clickAt=-20;
        _alertSources.Clear();_constructionWatch.Clear();_newlyOnline.Clear();
        _lens=false;_lensX=_lensY=0;_hoverSite=null;_hoverUnit=null;_doorOwner=null;
    }

    private string DeckTitle(string type)=>Title(new BuildItem(type,null,null));
    private void DeckReport(string name,float x,float y)
    {
        _deckLog.Insert(0,(_world.MatchSeconds,name,x,y));
        if (FlightUI) AvEvent(name);
        if(_deckLog.Count>(FlightUI?AvRules.LogCapacity:DeckRules.LogSize))_deckLog.RemoveAt(_deckLog.Count-1);
    }

    private void DeckAlarm(float x,float y,string type,bool site,int id)
    {
        var key=(site,id);
        if(!_alertSources.TryGetValue(key,out float previous) || _elapsed-previous>DeckRules.AlarmMs*.001f)
        {
            DeckReport(DeckTitle(type)+"  遭到攻击",x,y);
            if(_alertSources.Count>=DeckRules.LogSize)_alertSources.Remove(_alertSources.MinBy(k=>k.Value).Key);
            _alertSources[key]=_elapsed;
        }
        _alarmAt=_elapsed;_alarmX=x;_alarmY=y;
        if(site && BuildingCatalog.IsConstructionYard(type))_baseHit=_elapsed;
    }

    private void ObserveConstruction(Structure site)
    {
        if(site.Owner!=PlayerOwner||site.IsDead)
        {
            _constructionWatch.Remove(site.Id);_newlyOnline.Remove(site.Id);
            return;
        }
        if(site.IsUnderConstruction)_constructionWatch.Add(site.Id);
        else if(_constructionWatch.Remove(site.Id))
        {
            _newlyOnline[site.Id]=_elapsed+DeckRules.FeedbackMs*.001f;
            DeckReport(DeckTitle(site.Type)+" · 已上线",site.CenterX,site.CenterY);
        }
        else if(_newlyOnline.TryGetValue(site.Id,out float through)&&through<=_elapsed)_newlyOnline.Remove(site.Id);
    }

    // Read orders after production settles, so hit testing on the next press sees exactly the rows drawn.
    private void RefreshConsoleOrders()
    {
        _world.ReadConsoleOrders(PlayerOwner,_deckOrders);
        _deckOffset=Math.Clamp(_deckOffset,0,Math.Max(0,DeckCount-DeckRows));
        if(_dragBill!=null && !_deckOrders.Any(j=>j.Bill==_dragBill))_dragBill=null;
    }

    private void UpdateFlightDeck(float dt)
    {
        if(_deckWorld!=_world)
        {
            ResetFlightDeck();_deckWorld=_world;
            _displayCredits=_world.Credits;_creditRoll=_displayCredits;
            _deckSample=_elapsed;_hadPower=_world.HasPower(PlayerOwner);
            var baseSite=_world.Structures.FirstOrDefault(d=>d.Owner==PlayerOwner&&!d.IsDead);
            if(baseSite!=null)DeckReport("指挥链路已连接",baseSite.CenterX,baseSite.CenterY);
        }
        var c=DeckRules;
        if(_elapsed>=_deckSample)
        {
            if(_balances.Count>=90)_balances.RemoveAt(0);
            _balances.Add(_world.Credits);_deckSample=_elapsed+c.SampleMs*.001f;
        }
        _creditRoll+=(_world.Credits-_creditRoll)*Math.Min(1,dt*5000/c.FadeMs);
        if(Math.Abs(_world.Credits-_creditRoll)<1)_creditRoll=_world.Credits;
        _displayCredits=DeckMotion?(int)Math.Round(_creditRoll):_world.Credits;
        bool power=_world.HasPower(PlayerOwner);
        if(power!=_hadPower){_voltageAt=_elapsed;_hadPower=power;}
        bool ready=UseAlliedSignal?_signal.Online:_radarPower.IsMapReady(_sidebarRadarFrames.Length);
        if(ready&&!_scopeReady)_restartAt=_elapsed;
        _scopeReady=ready;
        UpdateLens();
        if(c.RadarHistory && ready && !ReserveRadar)UpdateTraces();
        else _traces.Clear();

        if(_peekKey!=0&&!_previewing&&_elapsed-_peekAt>=c.HoldMs*.001f)
        {
            _previewing=true;
            if(_keyAction=="CenterOnRadarEvent"&&_radarEvent is {} p)
            { SaveCamera();FocusHotkey(p.X,p.Y); }
            if(_peekCommand>0)
            {
                var list=_world.ControlGroup(_peekCommand).Where(EligibleForKey).ToList();
                if(list.Count>0){SaveCamera();_following=null;CenterCameraOn(list);}
            }
        }
        if(_sweepRepair && Input.LeftDown) CollectRepair();
        bool world=Input.MouseX<SidebarLeft&&!IsPointerOverInterface()&&!SkillModal&&!_boxSelecting&&!_sweepRepair;
        Unit? u=world&&!CursorModeActive&&BuildType==null?PickUnitAtScreen(Input.MouseX,Input.MouseY):null;
        Structure? site=world && u==null && BuildType==null?PickStructureAtScreen(Input.MouseX,Input.MouseY):null;
        if(u!=_hoverUnit||site!=_hoverSite)_hoverAt=_elapsed;
        _hoverUnit=u;_hoverSite=site;
        if(c.RankFlash)
        {
            foreach(var member in _world.Units)
            {
                if(member.IsDead||member.Owner!=PlayerOwner||!member.CanPromote)continue;
                if(!_grades.TryGetValue(member.Id,out var prev))_grades[member.Id]=(member.Rank,-10);
                else if(prev.Rank!=member.Rank)
                {
                    _grades[member.Id]=(member.Rank,_elapsed);
                    DeckReport(DeckTitle(member.Type)+" · "+CrewGrade(member),member.X,member.Y);
                }
            }
            if(_grades.Count>_world.Units.Count+32)
            {
                _removedGrades.Clear();
                foreach(int id in _grades.Keys)if(_world.GetUnit(id)==null)_removedGrades.Add(id);
                foreach(int id in _removedGrades)_grades.Remove(id);
            }
        }
    }

    private int DeckCount=>_deckPage==OrderPage?_deckOrders.Count:_deckPage==LogPage?_deckLog.Count:0;
    private bool DeckWheel(float steps)
    {
        if(FlightUI&&ScopeWheel(steps))return true;
        if(Input.MouseX>=SidebarLeft)return false;
        if(FlightUI && AvWheel(steps))return true;
        int hit=DeckHit();
        if(hit==0)return false;
        if((_deckPage==OrderPage||_deckPage==LogPage)&&(hit>=100||hit==-1||hit==9||hit==13))
            _deckOffset=Math.Clamp(_deckOffset-Math.Sign(steps),0,Math.Max(0,DeckCount-DeckRows));
        return true;
    }

    private int DeckHit()
    {
        float s=SidebarScale,x=(Input.MouseX-SidebarLeft)/s,y=Input.MouseY/s;
        if(x>=0)
        {
            if (FlightUI && y<46)
            {
                if(!AvRules.RailShortcuts)return CashPage;
                return AvPick() switch
                {
                    {Id:"dxTab",N:5} or {Id:"page",N:CashPage}=>CashPage,
                    {Id:"page",N:SkyPage}=>SkyPage,
                    _=>-1
                };
            }
            if(y<20)return CashPage;
            if(y<46)return 6;
            if(SplitBranches&&Tab==3&&y>=227&&y<254&&x>=21&&x<147)return 10+(int)((x-21)/42);
            if(x<21&&Input.MouseY>=SidebarCameoTop&&Input.MouseY<SidebarFooterTop)return 5;
            return 0;
        }
        if(FlightUI)return AvPick()!=null?-1:0;
        x=Input.MouseX/DeckScale;y=Input.MouseY/DeckScale;
        if(_deckPage!=0&&x>=DeckPanelX&&x<DeckPanelX+DetailWidth&&y>=DeckPanelY&&y<DeckPanelY+DeckPanelHeight)
        {
            int row=(int)((y-DeckPanelY-43)/43)+_deckOffset;
            if(y<DeckPanelY+37&&x>DeckPanelX+302)return 14;
            if(_deckPage is LogPage or OrderPage)
            {
                if(y>=DeckPanelY+43 && y<DeckPanelY+43+DeckRows*43&&row<DeckCount)return 100+row;
                if(y>=DeckPanelY+DeckPanelHeight-35&&x>=DeckPanelX+254)return x<DeckPanelX+300?13:9;
            }
            return -1;
        }
        if(DeckRules.ShowStrip&&y>=12&&y<44)
        {
            float local=x-DeckX;
            if(local>=0&&local<32)return 8;
            if(!_stripFolded && local>=32&&local<296)
                return local<119?LogPage:local<204?OrderPage:SkyPage;
        }
        if(DeckRules.ShowStrip&&!_stripFolded&&_deckPage==0&&y>=51&&y<79)
        {
            float dx=x-DeckX;
            if(dx>=0&&dx<290)
            {
                int n=(int)(dx/29)+1;
                if(_world.HasControlGroup(n))return 20+n;
            }
        }
        if(_world.SelectedUnits.Count>=2 && TryHealthBar(out var hx,out var hy,out var hw)&&Input.MouseX>=hx&&Input.MouseX<hx+hw&&
            Input.MouseY>=hy&&Input.MouseY<hy+26*DeckScale)return 7;
        return 0;
    }

    private bool TryHealthBar(out float x,out float y,out float w)
    {
        x=y=w=0;
        if(_world.SelectedUnits.Count<2||_world.SelectedUnits[0].Owner!=PlayerOwner||DetailHost!=null||
           !TryGetUnitPanelRect(out x,out var top,out var end,out _))return false;
        y=top-32*DeckScale;w=Math.Min(220*DeckScale,Math.Max(140*DeckScale,end-x));
        return y>86*DeckScale;
    }

    private void SaveCamera()=>_oldCamera=(_cameraX,_cameraY,_zoom,_following);
    private void EndPeek(bool tap)
    {
        if(_oldCamera is {} cam)(_cameraX,_cameraY,_zoom,_following)=cam;
        var action=_keyAction;
        int group=_peekCommand;
        bool quick=tap&&!_previewing;
        _oldCamera=null;_peekKey=_peekCommand=0;_previewing=false;_keyAction=null;
        if(!quick||action==null)return;
        if(group>0)TeamCommand(action,group);
        else if(action=="CenterOnRadarEvent")
        {
            if(_radarEvent is {} ev)FocusHotkey(ev.X,ev.Y);
            else Notice("暂无雷达事件");
        }
        else ToggleTool(action=="ToggleRepair"?0:1);
    }

    private void CancelDeckHold()
    {
        EndPeek(false);
        _holdProduct=null;_gridHeld=_sweepRepair=false;_dragBill=null;_repairSet.Clear();
    }

    private void CollectRepair()
    {
        if(Input.MouseX>=SidebarLeft||IsPointerOverInterface())return;
        if(PickStructureAtScreen(Input.MouseX,Input.MouseY) is {} d && d.Owner==PlayerOwner &&
            !d.IsDead&&!d.IsUnderConstruction && (d.Hp<d.MaxHp||_world.IsRepairing(d))) _repairSet.Add(d);
    }

    private bool OnDouble(int code)
    {
        bool hit=_deckClick==code&&_elapsed-_clickAt<=DeckRules.DoubleMs*.001f;
        _deckClick=hit?0:code;_clickAt=_elapsed;
        return hit;
    }

    private void OpenDeckPage(int page)
    {
        _deckPage=_deckPage==page?0:page;_deckOffset=0;
        _stripFolded=false;_dragBill=null;
    }

    private bool DeckInput(BattleButton b)
    {
        if(b==BattleButton.Cancel){CancelDeckHold();_deckPage=0;return false;}
        if(b==BattleButton.KeyRelease && _peekKey!=0 && _peekKey==(Input.EventKey&255))
        { EndPeek(true);return true; }
        if(SkillModal)return false;
        if(b==BattleButton.Hotkey && DeckRules.TacticalKeys && Bindings.Resolve(Input.EventChord) is {} entry &&
            (entry.Id is "CenterOnRadarEvent" or "ToggleRepair" or "ToggleSell" || entry.Id.StartsWith("TeamSelect_",StringComparison.Ordinal)))
        {
            if(_peekKey!=0)EndPeek(true);
            _peekKey=Input.EventKey&255;_peekAt=_elapsed;_keyAction=entry.Id;
            _peekCommand=entry.Id.StartsWith("TeamSelect_",StringComparison.Ordinal)?entry.Number:0;
            return true;
        }
        if(b is BattleButton.Hotkey or BattleButton.Stop)return false;
        if(b==BattleButton.RightDown)
        {
            bool consume=_deckPage!=0||_sweepRepair||_holdProduct!=null||_gridHeld;
            CancelDeckHold();_deckPage=0;
            if(consume){_rightPanArmed=_rightPanDragging=false;return true;}
            return false;
        }
        if(b==BattleButton.RightUp)return false;
        int hit=DeckHit(),slot=SlotAt();
        if(b==BattleButton.MiddleDown)
        {
            if(slot>=0)LocateProducer(Choices[slot].Item);
            else if(hit>=100&&_deckPage==OrderPage)FocusOrder(_deckOrders[hit-100]);
            return true;
        }
        if(b==BattleButton.LeftUp)
        {
            if(_dragBill is {} from)
            {
                _dragBill=null;
                if(hit>=100&&_deckPage==OrderPage)
                {
                    var to=_deckOrders[hit-100].Bill;
                    if(from==to){if(DeckRules.QueueDrag)from.Held=!from.Held;}
                    else if(DeckRules.QueueDrag&&!_world.MoveConsoleOrder(PlayerOwner,from,to))Notice("请拖到同一条生产线");
                    RefreshConsoleOrders();
                }
                return true;
            }
            if(_gridHeld)
            {
                _gridHeld=false;
                if(FlightUI && (HasDrawer||AvRules.AllowDrill) && hit==5 && _elapsed-_avGridAt<DeckRules.HoldMs*.001f) _avGridClick=_elapsed;
                return true;
            }
            if(_sweepRepair)
            {
                CollectRepair();
                if(_repairSet.Count==0 && Input.MouseX<SidebarLeft && !IsPointerOverInterface() &&
                    PickStructureAtScreen(Input.MouseX,Input.MouseY) is {} full && full.Owner==PlayerOwner &&
                    full.Hp>=full.MaxHp) _world.ToggleRepair(full);
                foreach(var d in _repairSet)
                    if(!d.IsDead&&d.Owner==PlayerOwner&&(_repairSet.Count==1||!_world.IsRepairing(d)))
                        _world.ToggleRepair(d);
                _repairSet.Clear();_sweepRepair=false;return true;
            }
            if(_holdProduct is {} product)
            {
                _holdProduct=null;
                if(slot>=0&&Choices[slot].Item.ProductType==product&&Tab==_pressedTab&&
                   _elapsed-_holdAt<DeckRules.HoldMs*.001f)TryClickBuildPanel();
                return true;
            }
            return false;
        }
        if(b!=BattleButton.LeftDown)return false;
        if(_peekKey!=0&&!_previewing)EndPeek(true);
        if(hit is >=10 and <=12) { SwitchBranch(hit-10);return true; }
        if(hit==8){_stripFolded=!_stripFolded;_deckPage=0;return true;}
        if(hit==14){_deckPage=0;return true;}
        if(hit is 9 or 13)
        {
            _deckOffset=Math.Clamp(_deckOffset+(hit==13?-1:1)*DeckRows,0,Math.Max(0,DeckCount-DeckRows));
            return true;
        }
        if(hit==6){_testAt=_elapsed;_sound?.PlayUi();return true;}
        if(hit==7)
        {
            var hurt=OwnSelectedUnits().Where(IsInjured).ToList();
            if(hurt.Count>0)_world.SelectMany(hurt);else Notice("所选单位耐久完好");
            return true;
        }
        if(hit==5)
        {
            if(FlightUI){_avGridAt=_elapsed;_avGridClick=-1;}
            if(OnDouble(5))
            {
                var site=_world.Structures.Where(d=>!d.IsDead&&d.Owner==PlayerOwner&&!d.IsUnderConstruction&&BuildingCatalog.Get(d.Type).Power<0)
                    .MinBy(d=>BuildingCatalog.Get(d.Type).Power);
                if(site!=null){FocusHotkey(site.CenterX,site.CenterY);Notice(DeckTitle(site.Type)+" · 最大用电负载");}
            }
            else _gridHeld=true;
            return true;
        }
        if(hit is CashPage or SkyPage)
        {
            if(OnDouble(hit))OpenDeckPage(hit);
            return true;
        }
        if(hit is LogPage or OrderPage){OpenDeckPage(hit);return true;}
        if(hit>=100)
        {
            int i=hit-100;
            if(_deckPage==OrderPage)
            {
                if(DeckRules.QueueDrag)_dragBill=_deckOrders[i].Bill;
                else FocusOrder(_deckOrders[i]);
            }
            else if(_deckPage==LogPage)
            {
                var e=_deckLog[i];FocusHotkey(e.X,e.Y);
                if(OnDouble(100+i))Notice(DeckTime(e.Time)+"   "+e.Label+$"   坐标 {e.X:0}, {e.Y:0}");
            }
            return true;
        }
        if(hit>=21&&hit<=30){TeamCommand("TeamSelect_"+(hit-20),hit-20);return true;}
        if(hit!=0)return true;
        _deckPage=0;
        if(_superWeaponTargeting!=null||_skillTarget!=null)return false;
        if(DeckRules.HoldProducer&&slot>=0 && !Choices[slot].Locked&&Choices[slot].Item.ProductType is {} id &&
           _world.QueuedCountFor(PlayerOwner,id)>0 && !Input.IsKeyDown(Key.Shift))
        {
            _holdAt=_elapsed;_holdProduct=id;_pressedTab=Tab;
            return true;
        }
        if(_repairMode&&DeckRules.RepairSweep&&Input.MouseX<SidebarLeft&&!IsPointerOverInterface())
        { _sweepRepair=true;_repairSet.Clear();CollectRepair();return true; }
        return false;
    }

    private static bool IsInjured(Unit u)=>u.Hp<u.MaxHp*DeckRules.DamagePercent*.01f;
    private void FocusOrder(ConsoleOrder j)
    {
        if(j.Carrier>=0&&_world.GetUnit(j.Carrier) is {} ship && ship.Owner==PlayerOwner)FocusHotkey(ship.X,ship.Y);
        else if(_world.GetStructure(j.Building) is {} d&&d.Owner==PlayerOwner)FocusHotkey(d.CenterX,d.CenterY);
    }

    private void LocateProducer(BuildItem item)
    {
        if(item.ProductType is {} type)
        {
            foreach(var j in _deckOrders)if(j.Type==type){FocusOrder(j);return;}
            if(ProductCatalog.IsCarrierDeckVariant(type))
                foreach(var ship in _world.Units)
                    if(!ship.IsDead&&ship.Owner==PlayerOwner&&GameWorld.IsCarrier(ship)){FocusHotkey(ship.X,ship.Y);return;}
        }
        foreach(var d in _world.Structures)
            if(!d.IsDead&&d.Owner==PlayerOwner&&!d.IsUnderConstruction&&
                (item.ProductType is {} u?ProductCatalog.CanProduce(d.Type,u):BuildingCatalog.IsConstructionYard(d.Type)))
            {FocusHotkey(d.CenterX,d.CenterY);return;}
        Notice("暂无可用生产设施");
    }
}
#endif
