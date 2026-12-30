#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;
using static Nex.App.OpsCanvas;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private sealed record ConstructionRequest(string Type, bool Defense, GameWorld.Ruin? Origin,
        int Slot, int FirstSlot);
    private ConstructionRequest? _constructionChoice;
    private int _constructionPress;
    private readonly Dictionary<string,GameWorld.Ruin> _buildingOrigins = new();
    private readonly ProductionBill?[] _readyBuildings = new ProductionBill?[2];

    private void ResetBuildingChoice()
    {
        _constructionChoice=null;
        _constructionPress=0;
        _buildingOrigins.Clear();
        Array.Clear(_readyBuildings);
    }

    private void UpdateBuildingAlerts()
    {
        for (int t=0; t<2; ++t)
        {
            if (_world.BuildingWork(PlayerOwner,t==1) is not { Bill.Ready:true } job ||
                _readyBuildings[t]==job.Bill || !BuildPlacement.CanSelect(_world,job.Type)) continue;
            _readyBuildings[t]=job.Bill;
            if (Tab!=t && HasDrawer) _flashUntil[t]=_elapsed+Dx.FlashMs*.001f;
            Notice(DeckTitle(job.Type)+" 已就绪，点击图标放置");
        }
    }

    private void BeginSitePreview(string type,GameWorld.Ruin? origin)
    {
        BuildType=type;
        if (_notice==DeckTitle(type)+" 已就绪，点击图标放置") _noticeTime=0;
        _dxSite=null;
        if (origin is {} old && old.Type==type && _world.Ruins.Contains(old))
        {
            _dxSite=old;
            var d=BuildingCatalog.Get(type);
            FocusHotkey(old.X+d.Width*.5f,old.Y+d.Height*.5f);
            Notice("原址预览   左键确认放置   右键退出");
        }
        _sound?.PlayUi();
    }

    private void RequestConstruction(string type,GameWorld.Ruin? origin=null)
    {
        if (!BuildPlacement.CanSelect(_world,type)) { Notice("需要可用的建造场和前置建筑"); return; }
        BuildType=null;
        _superWeaponTargeting=null;
        _repairMode=_sellMode=false;
        _skillTarget=null;
        _placementDeniedLeft=0;
        if (_world.BuildingBill(PlayerOwner,type) is {} bill)
        {
            if (bill.Ready)
            {
                // Only the first preview is locked to the requested ruin. After Esc the player can relocate.
                if (_buildingOrigins.Remove(type,out var old)) origin??=old;
                BeginSitePreview(type,origin);
            }
            else if (bill.Held) { bill.Held=false; Notice(DeckTitle(type)+" 继续建造"); }
            else Notice(bill.Waiting?"资金不足，补足后自动继续":$"{DeckTitle(type)}  {bill.Progress:P0}   "+(PauseSingleProduct?"右键暂停":"右键撤销"));
            return;
        }
        if (BattleRules.Active?.ConstructionChoice != true)
        {
            if (_world.CanStartConstruction(PlayerOwner)) BeginSitePreview(type,origin);
            return;
        }
        // Drawer shortcuts first select the tab and scroll to the matching blueprint.
        int slot=Choices.FindIndex(s=>s.Weapon==null && s.Item.StructureType==type);
        if (slot<First || slot>=First+SidebarCameoRows*2) return;
        _rightPanArmed=_rightPanDragging=false;
        _constructionPress=0;
        _lastHover=-1;
        _constructionChoice=new(type,Tab==(int)BuildTab.Defenses,origin,slot,First);
        _sound?.PlayUi();
    }

    private bool CancelBuildingGesture(string type,bool withdraw=false)
    {
        if (_world.BuildingBill(PlayerOwner,type) is not {} bill) return false;
        if (BuildType==type) { BuildType=null; _dxSite=null; if (!withdraw) return true; }
        if (!withdraw && !bill.Ready && !bill.Held && PauseSingleProduct)
        {
            bill.Held=true;
            Notice($"{DeckTitle(type)} 暂停 · 左键继续，右键撤销返还 ${bill.Paid:N0}");
            _sound?.Play("EVA_OnHold",.85f);
        }
        else if (_world.CancelBuilding(PlayerOwner,type))
        {
            _buildingOrigins.Remove(type);
            _refreshAt=0;
            Notice($"撤销 {DeckTitle(type)} · 返还 ${bill.Paid:N0}");
            _sound?.Play("EVA_Canceled",.85f);
        }
        return true;
    }

    private void BuildingWorkClick(string action,ConsoleOrder job)
    {
        if (_world.BuildingBill(PlayerOwner,job.Type)!=job.Bill) return;
        if (action=="remove") { CancelBuildingGesture(job.Type,true); return; }
        if (action=="buildingHold" && !job.Bill.Ready) { job.Bill.Held=!job.Bill.Held; return; }
        AvCancel();
        if (job.Bill.Ready) { RequestConstruction(job.Type); return; }
        if (HasDrawer) DrawerJump(job.Type);
        else Notice(DeckTitle(job.Type)+"  "+OrderStatus(job));
    }

    private string? ConstructionBlock(ConstructionRequest request,bool sidebar)
    {
        if (!BuildPlacement.CanSelect(_world,request.Type)) return "缺少建造场或前置建筑";
        if (sidebar)
            return _world.BuildingLine(PlayerOwner,request.Defense) is {} busy ? DeckTitle(busy)+" 占用生产栏" : null;
        if (!_world.CanStartConstruction(PlayerOwner)) return "同时施工已满";
        return _world.Credits < BuildingCatalog.Get(request.Type).Cost ? "现场施工资金不足" : null;
    }

    private void ChooseConstruction(int option)
    {
        if (_constructionChoice is not {} request) return;
        _constructionPress=0;
        if (option!=0 && ConstructionBlock(request,option==2)!=null)
        {
            _tipAt=_elapsed;
            _sound?.Play("EVA_CannotDeployHere",.8f);
            return;
        }
        _constructionChoice=null;
        _lastHover=-1;
        if (option==0) return;
        if (option==1) { BeginSitePreview(request.Type,request.Origin); return; }
        if (!_world.OrderBuilding(PlayerOwner,request.Type,request.Defense)) { Notice("暂时无法开始建造"); return; }
        if (request.Origin is {} old) _buildingOrigins[request.Type]=old;
        _sound?.Play("EVA_Building",.8f);
        Notice(DeckTitle(request.Type)+" 开始建造，完成后点击图标放置");
    }

    private bool ConstructionIconVisible(ConstructionRequest request) =>
        Tab==(request.Defense ? (int)BuildTab.Defenses : (int)BuildTab.Structures) &&
        request.FirstSlot==First && request.Slot<First+SidebarCameoRows*2 &&
        request.Slot<Choices.Count && Choices[request.Slot] is { Weapon:null, Locked:false } slot &&
        slot.Item.StructureType==request.Type && !SkillModal && !(FlightUI && _avHidden);

    // Coordinates come from the same scaled cameo as the normal sidebar. The centre rule is inert.
    private int ConstructionOptionAt(ConstructionRequest request)
    {
        if (SlotAt()!=request.Slot) return -1;
        var (_,y,_,h)=BuildButtonRect(request.Slot-First);
        float dy=Input.MouseY-y-h*.5f;
        return Math.Abs(dy)<SidebarScale ? 0 : dy<0 ? 1 : 2;
    }

    private bool HandleConstructionChoice(ConstructionRequest request,BattleButton b)
    {
        if (b==BattleButton.RightDown || b==BattleButton.Hotkey && Input.EventChord==Key.Escape)
        {
            ChooseConstruction(0);
            return true;
        }
        if (b==BattleButton.Hotkey && Input.EventChord is '1' or '2')
        {
            ChooseConstruction(Input.EventChord-'0');
            return true;
        }
        if (b==BattleButton.LeftDown)
        {
            _constructionPress=ConstructionOptionAt(request);
            if (_constructionPress>=0) return true;
            // Another icon or tab can be clicked immediately. A field click only dismisses the buttons.
            ChooseConstruction(0);
            return !IsPointerOverInterface() && !(FlightUI && AvPick()!=null);
        }
        if (b==BattleButton.LeftUp)
        {
            int pressed=_constructionPress;
            _constructionPress=0;
            if (pressed>0 && pressed==ConstructionOptionAt(request)) ChooseConstruction(pressed);
            return true;
        }
        if (b is BattleButton.Cancel or BattleButton.Hotkey or BattleButton.Stop or BattleButton.MiddleDown)
            ChooseConstruction(0);
        return false;
    }

    private string ConstructionHint(ConstructionRequest request)
    {
        int option=ConstructionOptionAt(request);
        string title=DeckTitle(request.Type);
        if (option<=0) return title+"   上方先放置，下方先建造   右键取消";
        if (ConstructionBlock(request,option==2) is {} reason) return title+"   "+reason;
        var d=BuildingCatalog.Get(request.Type);
        string cost=$"{title}   ${d.Cost:N0}  {_world.NewSiteSeconds(d):0.#} 秒   ";
        if (option==2) return cost+"按进度扣款，放置前无工地、无视野";
        float radius=FogOfWar.SightRadiusForStructure(request.Type);
        string sight=radius<=0 ? "无视野" : BattleRules.Active?.ConstructionSight==true ?
            $"开工即有 {radius:0.#} 格视野" : "完工后提供视野";
        return cost+"放置付清，"+sight+"，敌军可侦察工地";
    }

    private void DrawConstructionButtons(ConstructionRequest request,float x,float y,float w,float h)
    {
        var g=new OpsCanvas(Input,Width,Height,Renderer,SidebarScale);
        float left=x/g.S,top=y/g.S,width=w/g.S,half=h/(2*g.S);
        int hover=ConstructionOptionAt(request);
        g.Box(left,top,width,half*2,Night,.78f);
        for (int option=1;option<=2;option++)
        {
            bool side=option==2,enabled=ConstructionBlock(request,side)==null;
            bool hot=enabled && hover==option;
            var accent=!enabled?Mist:side?Ice:Amber;
            float row=top+(option-1)*half;
            float press=hot && _constructionPress==option ? 1 : 0;
            g.Box(left,row+1,width,half-2,hot?accent:Steel,hot?.98f:.78f);
            g.Box(left,row+1,2,half-2,accent);
            g.Box(left+4,row+4+press,12,half-8,hot?Night:accent,enabled?1:.4f);
            g.Text(side?"2":"1",left+10,row+4+press,11,hot?accent:Night,1,.5f);
            g.Text(side?"先建造":"先放置",left+width*.5f+8,row+4+press,11.5f,
                hot?Night:enabled?Snow:Mist,1,.5f,width-17);
        }
    }
}
#endif

