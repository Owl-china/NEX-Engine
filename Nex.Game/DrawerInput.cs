#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using Nex.Core;
using Nex.Engine;
using static Nex.App.OpsCanvas;
using Ink=(byte R,byte G,byte B);

namespace Nex.App;

public sealed partial class Ra2Game
{
    private const int DrawerPage=11;
    private bool HasDrawer=>FlightUI && _world.Drawer!=null;
    private DrawerRules Dx=>_world.Drawer!;
    private enum PressKind { None, Product, Blueprint, Repair, Radar, Peek, Consumed }
    private PressKind _dxPress;
    private float _dxAt,_dxX,_dxY,_dxOpenAt,_dxBorn,_dxPulse,_dxDim,_dxTabAt,_dxNext,_dxUntil;
    private int _dxPage,_dxOffset,_dxMax,_dxWarning,_dxLayer,_dxLastTab;
    private bool _dxQuiet,_dxShift,_dxDrag,_dxPowered,_dxLow;
    private string _dxItem="",_dxPressed="",_dxFlash="";
    private string? _dxCompare;
    private Unit? _dxFollow;
    private GameWorld.Ruin? _dxSite;
    private readonly Dictionary<string,(BuildItem Item,int Tab)> _dxCatalog=new();
    private readonly List<string> _dxStars=new();
    private readonly HashSet<string> _dxAlerts=new();
    private readonly List<string> _dxReady=new();
    private readonly Dictionary<int,(float X,float Y)> _dxPlaces=new();

    private void ResetDrawer()
    {
        _dxPress=PressKind.None;_dxQuiet=false;_dxSite=null;_dxFollow=null;
        _dxPage=_dxOffset=_dxMax=_dxLayer=0;_dxBorn=_elapsed;_dxCompare=null;_dxPowered=true;
        _dxNext=_dxTraceAt=0;_dxTabAt=_dxDim=_dxPulse=-100;
        _dxCatalog.Clear();_dxStars.Clear();_dxPlaces.Clear();_dxHistory.Clear();
        _dxAlerts.Clear();_dxReady.Clear();_dxFlash=_dxItem="";
        if(_sound!=null)_sound.QuietPanel=false;
    }
    private void StartDrawer()
    {
        _world.EnableDrawer(DrawerRules.Active);
        if(!HasDrawer)return;
        _dxWarning=Dx.Warning;_dxLow=_world.Credits<_dxWarning;
        for(int t=0;t<4;t++)foreach(var i in BuildTabCatalog.Items((BuildTab)t,_playerFaction))
        {
            string id=i.StructureType??i.ProductType!;
            _dxCatalog[id]=(i,i.StructureType!=null&&GameWorld.IsSuperWeaponStructure(id)?1:t);
            if(_dxItem==""&&i.ProductType!=null)_dxItem=id;
        }
    }

    private int DxCost(BuildItem item)=>item.ProductType is {} type&&ProductCatalog.Get(type) is {} product
        ?_world.ProductionCostFor(PlayerOwner,product):item.Cost;
    private bool DxAvailable(BuildItem item)=>item.StructureType is {} id?
        (BattleRules.Active?.ConstructionChoice==true||_world.CanStartConstruction(PlayerOwner))&&BuildPlacement.CanSelect(_world,id):
        HasFactoryFor(item.ProductType!)&&_world.IsProductUnlocked(PlayerOwner,item.ProductType!)&&!NoBerth(item.ProductType!);
    private void DrawerOpen(int page,string? id=null)
    {
        if(id!=null&&_dxCatalog.ContainsKey(id))_dxItem=id;
        if(_deckPage!=DrawerPage){AvOpen(DrawerPage);_dxOpenAt=_elapsed;}
        _dxPlantOffset=0;_dxPage=page;_dxOffset=_dxMax=0;
    }

    private void DrawerJump(string id,bool order=false,GameWorld.Ruin? origin=null)
    {
        if(!_dxCatalog.TryGetValue(id,out var info))
        {
            var existing=_world.Structures.FirstOrDefault(s=>s.Type==id&&Owned(s));
            if(existing!=null)FocusHotkey(existing.CenterX,existing.CenterY);
            else Notice("当前建造列表中无此设施");
            return;
        }
        _dxItem=id;_dxReady.Remove(id);
        AvCancel();
        if(Tab!=info.Tab)SelectTab(info.Tab);
        if(info.Tab==3&&SplitBranches)SwitchBranch(BranchFor(info.Item));
        RefreshChoices();
        int i=Choices.FindIndex(s=>s.Weapon==null&&s.Item==info.Item);
        if(i>=0)_firstRow[Tab]=Math.Min(i/2,MaxScroll);
        DrawerPulse(id);
        if(!order)return;
        if(i<0||Choices[i].Locked||!DxAvailable(info.Item)){DrawerOpen(0,id);Notice(Needs(info.Item));return;}
        if(info.Item.StructureType!=null)RequestConstruction(id,origin);
        else if(OrderUnit(id))RefreshConsoleOrders();
        else Notice("生产线暂不可用");
    }
    private void DrawerPulse(string type){_dxFlash=type;_dxPulse=_elapsed;}
    private (float X,float Y) DrawerBuildPoint()
    {
        if(HasDrawer&&_dxSite is {} r&&BuildType==r.Type)
        {
            var d=BuildingCatalog.Get(r.Type);
            return(r.X+(d.Width-1)/2+.5f,r.Y+(d.Height-1)/2+.5f);
        }
        return SurfacePointAt(Input.MouseX,Input.MouseY);
    }
    private void DrawerRebuild(GameWorld.Ruin r)
    {
        if(!_world.Ruins.Contains(r))return;
        DrawerJump(r.Type,true,r);
    }

    private void UpdateDrawer()
    {
        if(_dxSite?.Type!=BuildType)_dxSite=null;
        int tab=Tab*4+(Tab==3?_branch:0);
        if(tab!=_dxLastTab){_dxLastTab=tab;_dxTabAt=_elapsed;}
        float now=_world.MatchSeconds;
        if(_dxPress!=PressKind.None)
        {
            _dxDrag|=DxMoved();
            if(_elapsed-_dxAt>=Dx.HoldMs*.001f&&!_dxDrag)
            {
                if(_dxPress is PressKind.Product or PressKind.Blueprint && Dx.Archive)
                {
                    BuildType=null;_dxSite=null;
                    DrawerOpen(0,_dxPressed);_dxPress=PressKind.Consumed;
                }
                if(_dxPress==PressKind.Repair){DrawerOpen(6);_dxPress=PressKind.Consumed;}
                if(_dxPress==PressKind.Radar&&_scopeReady&&!_avJammed)
                {AvOpen(RadarPage);_dxPress=PressKind.Peek;}
            }
            if(_dxPress==PressKind.Radar&&_dxDrag&&_scopeReady&&!_avJammed&&DeckRadarWorld(out var x,out var y))
                FocusHotkey(x,y);
        }
        if(_dxFollow!=null&&now>=_dxUntil)
        {
            if(_following==_dxFollow)_following=null;
            _dxFollow=null;
        }
        while(_world.Releases.TryDequeue(out var birth))
        {
            if(birth.Unit.IsDead||birth.Unit.Owner!=PlayerOwner)continue;
            _following=_dxFollow=birth.Unit;_dxUntil=now+Dx.FollowMs*.001f;
            Notice(DeckTitle(birth.Unit.Type)+"   已出厂");
        }
        if(Dx.RadarLayers&&now>=_dxTraceAt)SampleDrawerRadar(now);
        if(now<_dxNext)return;
        _dxNext=now+Dx.PollMs*.001f;
        bool low=_world.Credits<_dxWarning;
        if(low&&!_dxLow&&Dx.Alerts)Notice($"资金警戒   余额 ${_world.Credits:N0}");
        _dxLow=low;
        bool power=_world.HasPower(PlayerOwner);
        if(power&&!_dxPowered)Notice("电力恢复   电网已重新同步");
        _dxPowered=power;
        if(_world.AssignedFactory.Count>0)
        {
            foreach(var (type,key) in _world.AssignedFactory)
                if(_world.GetStructure(key) is not {} plant||!Owned(plant))_world.AssignedFactory.Remove(type);
        }
        if(_dxAlerts.Count>0)foreach(string id in _dxAlerts.ToArray())
        {
            var info=_dxCatalog[id];
            if(!DxAvailable(info.Item)||_world.Credits<(info.Item.ProductType!=null?_world.ProductionReserve:0)+DxCost(info.Item))continue;
            _dxAlerts.Remove(id);_dxReady.Add(id);DrawerPulse(id);
            _flashUntil[info.Tab]=_elapsed+Dx.FlashMs*.001f;Notice(DeckTitle(id)+"   已满足生产条件");
        }
    }
    private bool DxMoved()=>Math.Abs(Input.MouseX-_dxX)+Math.Abs(Input.MouseY-_dxY)>=Dx.DragPx*SidebarScale;
    private void DxPress(PressKind kind,string id="")
    {
        _dxPress=kind;_dxPressed=id;_dxAt=_elapsed;_dxX=Input.MouseX;_dxY=Input.MouseY;
        _dxShift=Input.IsKeyDown(Key.Shift);_dxDrag=false;
    }
    private bool DropTarget(out (float X,float Y) p)
    {
        p=default;
        if(_scopeReady&&!_avJammed&&DeckRadarWorld(out float x,out float y)){p=(x,y);return true;}
        if(AvPick() is {Id:"map"} m&&_scopeReady&&!_avJammed)
            p=ScopeWorld(m);
        else if(Input.MouseX>=0&&Input.MouseX<SidebarLeft&&Input.MouseY>=0&&Input.MouseY<Height&&!IsPointerOverInterface())
            p=SurfacePointAt(Input.MouseX,Input.MouseY);
        else return false;
        return _world.IsInside(p.X,p.Y);
    }
    private bool DrawerInput(BattleButton b)
    {
        if(b==BattleButton.Cancel||b==BattleButton.RightDown||b==BattleButton.Hotkey&&Input.EventChord==Key.Escape)
        {
            bool held=_dxPress!=PressKind.None;
            _dxPress=PressKind.None;_dxSite=null;
            if(held&&b==BattleButton.RightDown){AvCancel();return true;}
            return false;
        }
        if(SkillModal||_avHidden||_deckPage is SalePage or RadioPage)return false;
        if(b==BattleButton.Hotkey&&Bindings["NexAvDrawer"]!=0&&Input.EventChord==Bindings["NexAvDrawer"])
        {
            if(_deckPage==DrawerPage)AvOpen(0);else DrawerOpen(_dxPage);
            return true;
        }
        if(b==BattleButton.LeftUp&&_dxPress!=PressKind.None)
        {
            var kind=_dxPress;_dxPress=PressKind.None;bool moved=_dxDrag||DxMoved();
            if(kind==PressKind.Repair&&ToolAt()==0)ToggleTool(0);
            if(kind==PressKind.Peek&&_deckPage==RadarPage)AvOpen(0);
            if(kind==PressKind.Radar&&_scopeReady&&!_avJammed&&DeckRadarWorld(out var x,out var y))
            {
                if(moved||!MiniRadarLayersVisible||!DrawerFactoryAt(x,y))FocusHotkey(x,y);
            }
            if(kind==PressKind.Blueprint)
            {
                int target=SlotAt();
                if(!moved && target>=0 && Choices[target].Weapon==null && Choices[target].Item.StructureType==_dxPressed)
                    TryClickBuildPanel();
                return true;
            }
            if(kind!=PressKind.Product)return true;
            if(SlotAt() is int slot && slot>=0&&Choices[slot].Item.ProductType==_dxPressed)
            {
                bool resuming=_world.ActiveBill(PlayerOwner,_dxPressed)?.Held==true;
                int oldCount=_world.QueuedCountFor(PlayerOwner,_dxPressed);
                if(TryClickBuildPanel())
                {
                    if(resuming||_world.QueuedCountFor(PlayerOwner,_dxPressed)>oldCount)DrawerPulse(_dxPressed);
                    else Notice(LineMessage(_world.PreviewProduct(_dxPressed)));
                    RefreshConsoleOrders();
                }
            }
            else if(moved&&Dx.DragDeploy&&DropTarget(out var p))
            {
                int n=0,limit=_dxShift?DeckRules.Batch:1;
                while(n<limit&&_world.DispatchProduct(_dxPressed,p)!=null)n++;
                RefreshConsoleOrders();
                if(n>0){BuildType=null;_repairMode=_sellMode=false;_skillTarget=null;_superWeaponTargeting=null;DrawerPulse(_dxPressed);}
                Notice(n==0?"生产线暂不可用":$"{DeckTitle(_dxPressed)} × {n}    出厂前往  {p.X:0}, {p.Y:0}");
            }
            return true;
        }
        if(b!=BattleButton.LeftDown||AvPick()!=null)return false;
        if(ToolAt()==0&&Dx.AutoRepair){DxPress(PressKind.Repair);return true;}
        if(Dx.RadarLayers&&_scopeReady&&!_avJammed&&!_lens&&_deckPage!=RadarPage&&
            !Input.IsKeyDown(Key.Shift)&&!CursorModeActive&&BuildType==null&&_skillTarget==null&&
            _superWeaponTargeting==null&&DeckRadarWorld(out _,out _))
        {DxPress(PressKind.Radar);return true;}
        int index=SlotAt();
        if(index<0||Choices[index].Weapon!=null)return false;
        var choice=Choices[index];var item=choice.Item;string id=item.StructureType??item.ProductType!;
        _dxSite=null;_dxItem=id;
        if(Dx.Archive&&Input.IsKeyDown(Key.Control)&&item.ProductType!=null)
        {
            if(_dxCompare==null||_dxCompare==id){_dxCompare=id;Notice("再按 Ctrl 点击第二种单位");}
            else Notice("对比   "+DeckTitle(_dxCompare)+"  /  "+DeckTitle(id));
            DrawerOpen(0,id);return true;
        }
        if(choice.Locked||Input.IsKeyDown(Key.Alt)){BuildType=null;DrawerOpen(0,id);return true;}
        if(_deckPage==DrawerPage)AvOpen(0);
        if(item.StructureType!=null){DxPress(PressKind.Blueprint,id);return true;}
        DxPress(PressKind.Product,id);return true;
    }

    private void DrawerAction(AvHit a)
    {
        string id=a.Data as string??_dxItem;
        int n=a.N;
        if(a.Data is Structure s)
        {
            if(!Owned(s))return;
            switch(a.Id)
            {
                case "dxSite":FocusHotkey(s.CenterX,s.CenterY);_world.SelectStructure(s);break;
                case "dxCircuit":_world.SetCircuit(s,!s.Isolated);break;
                case "dxPriority":_world.PrioritizeCircuit(s);break;
                case "dxFix":_world.ToggleRepair(s);break;
                case "dxPlant":
                    if(!_world.AssignedFactory.Remove(_dxItem,out int old)||old!=s.Id)_world.AssignedFactory[_dxItem]=s.Id;
                    break;
                case "dxLine":_world.ToggleLine(s);break;
            }
            return;
        }
        if(a.Data is ConsoleOrder j)
        {
            switch(a.Id)
            {
                case "dxOrder":FocusOrder(j);break;
                case "dxFirst":
                    var previous=_deckOrders.FirstOrDefault(k=>k.AtFront&&k.Building==j.Building&&k.Carrier==j.Carrier);
                    if(_world.Expedite(j.Bill))
                    {
                        string next=previous.Bill==null||previous.Bill==j.Bill?"":" · 下一单 "+DeckTitle(previous.Type);
                        var first=j with {AtFront=true};
                        Notice($"{DeckTitle(j.Type)} · 已付 ${j.Bill.Paid:N0} · {OrderStatus(first)}"+next);
                    }
                    break;
                case "dxWatch":j.Bill.Watched=!j.Bill.Watched;break;
                case "dxHold":j.Bill.Held=!j.Bill.Held;break;
            }
            RefreshConsoleOrders();return;
        }
        switch(a.Id)
        {
            case "dxTab":DrawerOpen(n,id);break;
            case "dxMore":
                _dxPlantOffset+=3;
                if(_dxPlantOffset>=_world.Structures.Count(p=>Owned(p)&&!p.IsUnderConstruction&&ProductCatalog.CanProduce(p.Type,_dxItem)))_dxPlantOffset=0;
                break;
            case "dxPage":_dxOffset=Math.Clamp(_dxOffset+n,0,_dxMax);break;
            case "dxQuiet":_dxQuiet=!_dxQuiet;if(_sound!=null)_sound.QuietPanel=_dxQuiet;break;
            case "dxGo":DrawerJump(id,n==1);break;
            case "dxRuin":if(a.Data is GameWorld.Ruin r)DrawerRebuild(r);break;
            case "dxCompare":_dxCompare=_dxCompare==null?id:null;break;
            case "dxStar":
                if(!_dxStars.Remove(id))
                {
                    if(_dxStars.Count<Dx.FavoriteSlots)_dxStars.Add(id);
                    else Notice("常用栏已满   先取消一个收藏");
                }
                break;
            case "dxAlert":if(!_dxReady.Remove(id)&&!_dxAlerts.Remove(id))_dxAlerts.Add(id);break;
            case "dxLoop":
                if(!_world.Loops.Remove(id))
                {
                    if(_world.Loops.Count<Dx.RepeatLimit)_world.Loops.Add(id);else Notice("循环生产已达上限");
                }
                break;
            case "dxRefill":Notice($"编队 {n}   新增 {_world.RefillTeam(n)} 项补员订单");RefreshConsoleOrders();break;
            case "dxAuto":if(!_world.AutoTeams.Remove(n))_world.AutoTeams.Add(n);break;
            case "dxTeam":TeamCommand("TeamSelect_"+n,n);break;
            case "dxLayer":_dxLayer^=n;break;
            case "dxSave":_dxPlaces[n]=ScreenToTile(SidebarLeft/2,Height/2);break;
            case "dxRecall":if(_dxPlaces.TryGetValue(n,out var p))FocusHotkey(p.X,p.Y);break;
            case "dxShed":_world.SetLoadShedding(!_world.ShedLoads);break;
            case "dxReserve":_world.ProductionReserve=Math.Clamp(_world.ProductionReserve+n*Dx.CashStep,0,100000);break;
            case "dxWarning":_dxWarning=Math.Clamp(_dxWarning+n*Dx.CashStep,0,100000);break;
            case "dxMiner":if(a.Data is Unit u&&!u.IsDead&&u.Owner==PlayerOwner)FocusHotkey(u.X,u.Y);break;
            case "dxAll":Notice($"维修指令   涉及 {_world.RepairAll(n==0)} 座建筑");break;
            case "dxPercent":_world.RepairAt=Math.Clamp(_world.RepairAt+n*Dx.RepairStep,0,100);break;
        }
    }
}
#endif
