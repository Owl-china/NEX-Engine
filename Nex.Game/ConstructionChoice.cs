#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;
using static Nex.App.OpsCanvas;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private sealed record ConstructionRequest(string Type, bool Defense, GameWorld.Ruin? Origin);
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
        _rightPanArmed=_rightPanDragging=false;
        _constructionPress=0;
        _constructionChoice=new(type,Tab==(int)BuildTab.Defenses,origin);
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
        if (option==0) { _constructionChoice=null; return; }
        if (ConstructionBlock(request,option==2)!=null) { _sound?.Play("EVA_CannotDeployHere",.8f); return; }
        _constructionChoice=null;
        if (option==1) { BeginSitePreview(request.Type,request.Origin); return; }
        if (!_world.OrderBuilding(PlayerOwner,request.Type,request.Defense)) { Notice("暂时无法开始建造"); return; }
        if (request.Origin is {} old) _buildingOrigins[request.Type]=old;
        _sound?.Play("EVA_Building",.8f);
        Notice(DeckTitle(request.Type)+" 开始建造，完成后点击图标放置");
    }

    private void HandleConstructionChoice(BattleButton b)
    {
        if (b is BattleButton.Cancel or BattleButton.RightDown ||
            b==BattleButton.Hotkey && Input.EventChord==Key.Escape) ChooseConstruction(0);
        else if (b==BattleButton.Hotkey && Input.EventChord is '1' or '2') ChooseConstruction(Input.EventChord-'0');
        else if (b==BattleButton.LeftDown) _constructionPress=ConstructionPanel(false);
        else if (b==BattleButton.LeftUp)
        {
            int hit=ConstructionPanel(false);
            if (hit>=0 && hit==_constructionPress) ChooseConstruction(hit);
            _constructionPress=-1;
        }
    }

    // Rendering and pointer hit testing share the same scaled rectangles.
    private int ConstructionPanel(bool draw)
    {
        if (_constructionChoice is not {} request) return -1;
        var g=new OpsCanvas(Input,Width,Height,draw?Renderer:null);
        const float w=582,h=246,cw=266,ch=128;
        float x=(g.W-w)*.5f,y=(g.H-h)*.5f;
        bool close=g.Hit(x+w-91,y+h-43,78,34);
        int hit=close ? 0 : -1;
        if (draw)
        {
            var d=BuildingCatalog.Get(request.Type);
            g.Box(0,0,g.W,g.H,Night,.38f);
            g.Box(x-4,y+3,w+8,h+5,(0,0,0),.32f);
            g.Box(x,y,w,h,Night,.99f);
            g.Corners(x,y,w,h,Ice,15);
            g.Text(DeckTitle(request.Type)+"  ·  选择建造方式",x+22,y+14,20,Snow,max:360);
            g.Text($"${d.Cost:N0}    {_world.NewSiteSeconds(d):0.#} 秒",x+w-22,y+19,15,Amber,1,1);
            g.Text("点击或按 1 / 2 选择      右键或 Esc 取消",x+22,y+h-34,13,Mist);
            g.Box(x+w-91,y+h-43,78,34,Steel,close?1:.65f);
            g.Text("取消",x+w-52,y+h-36,15,close?Ice:Snow,1,.5f);
        }
        for (int option=1;option<=2;++option)
        {
            bool side=option==2;
            float l=x+18+(side?cw+14:0),t=y+60;
            bool hover=g.Hit(l,t,cw,ch);
            if (hover) hit=option;
            if (!draw) continue;
            var reason=ConstructionBlock(request,side);
            var accent=reason!=null ? Mist : side?Ice:Amber;
            g.Box(l,t,cw,ch,Steel);
            if (hover && reason==null) g.Box(l,t,cw,ch,accent,.13f);
            g.Box(l,t,cw,2,accent,hover?1:.65f);
            g.Box(l+15,t+17,23,23,accent);
            g.Text(option.ToString(),l+26.5f,t+17,15,Night,1,.5f);
            g.Text(side?"先建造，后放置":"先放置，后建造",l+49,t+13,19,Snow);
            float radius=FogOfWar.SightRadiusForStructure(request.Type);
            string sight=radius<=0?"该设施不提供视野":BattleRules.Active?.ConstructionSight==true ?
                $"开工即获得 {radius:0.#} 格视野":"完工后才提供视野";
            g.Text(side?"在侧栏建造，地图上没有工地":sight,l+15,t+54,14,Snow);
            g.Text(side?"就绪后点击图标，放置即可使用":"敌军侦察到工地就能识别并攻击",l+15,t+76,14,Snow);
            g.Text(reason??(side?"按进度扣款":"放置时一次付清"),l+15,t+100,13,reason==null?accent:Red,max:cw-28);
        }
        return hit;
    }
}
#endif
