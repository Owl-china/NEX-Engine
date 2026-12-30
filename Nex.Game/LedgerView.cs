#if NEX_BETA
using System;
using Nex.Core;
using static Nex.App.OpsCanvas;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private WeakReference<GameWorld>? _ledgerWorld;
    private float _ledgerAt, _ledgerNext;
    private GameWorld.LedgerSnapshot _ledgerSample;
    private string _miningRate="", _spendingRate="", _ledgerTotals="", _ledgerAdjustments="";
    private string _ledgerSpan="", _ledgerOpening="", _ledgerBalance="", _ledgerOther="";

    // Only presentation is sampled. The world already has the whole transaction history
    // for the rolling window when a player first hovers over the balance.
    private void RefreshLedgerText()
    {
        float now=_world.MatchSeconds;
        // A newly loaded match can start at exactly the previous timestamp. A weak key
        // prevents an unopened HUD from retaining the old world after a map switch.
        if(_ledgerWorld!=null && _ledgerWorld.TryGetTarget(out var previous) && previous==_world)
        {
            if(now>=_ledgerAt && now<_ledgerNext)return;
        }
        else _ledgerWorld=new(_world);
        _ledgerAt=now;
        var cfg=_world.Drawer??DrawerRules.Active;
        _ledgerNext=now+cfg.RateSampleMs*.001f;
        var b=_ledgerSample=_world.Ledger;
        _miningRate=$"采矿  ${b.MiningPerMinute:N0}/分";
        _spendingRate=$"支出  ${b.SpendingPerMinute:N0}/分";
        _ledgerSpan=b.WindowSeconds<cfg.HistorySeconds
            ? $"开局 {b.WindowSeconds:0.#} 秒折算" : $"近 {cfg.HistorySeconds} 秒";
        _ledgerTotals=$"累计采矿  ${b.Mining:N0}     累计支出  ${b.Spending:N0}";
        _ledgerAdjustments=$"退款  ${b.Refunds:N0}    窃取  ${b.Stolen:N0}    失窃  ${b.Raided:N0}";
        _ledgerOpening=$"初始  ${b.Opening:N0}";
        _ledgerBalance=$"余额  ${_world.Credits:N0}";
        _ledgerOther=b.Other==0?"":$"其他入账  ${b.Other:N0}";
    }

    // Uses the existing sidebar funding hit target and hover delay on both factions.
    private bool TryDrawLedgerTip()
    {
        if(_observing || _matchOver || TerrainPreview ||
            BattleRules.Active?.Row("NexLedger").Has("FundsTip",true)==false) return false;
        if(DeckOn && (_deckPage==CashPage || _gridHeld))return true;
        RefreshLedgerText();
        float s=Math.Min(Math.Clamp(SidebarScale,1f,1.5f),Math.Min((SidebarLeft-12)/372f,(Height-12)/220f));
        if(s<=0)return false;
        var g=new OpsCanvas(Input,Width,Height,Renderer,s);
        const float w=372;
        float x=(SidebarLeft-8)/s-w,y=6/s;
        string hint=FlightUI?"单击资金查看账目":DeckOn?"双击资金查看走势":"";
        float bottom=162+(_ledgerOther.Length>0?20:0);
        float h=bottom+(hint.Length>0?29:7);
        g.Box(x,y,w,h,Night,.97f);
        g.Box(x,y,w,33,Steel);
        g.Box(x,y,3,33,Ice);
        g.Text("资金明细",x+14,y+6,15,Snow);
        g.Text(_ledgerSpan,x+w-14,y+8,12,Ice,1,1,230);
        g.Text(_miningRate,x+14,y+40,15,Online,max:w/2-17);
        g.Text(_spendingRate,x+w-14,y+40,15,Amber,1,1,w/2-17);
        g.Line(x+14,y+67,x+w-14,y+67,Mist,.4f);
        g.Text(_ledgerOpening,x+14,y+74,13,Mist,max:w/2-17);
        g.Text(_ledgerBalance,x+w-14,y+74,13,Snow,1,1,w/2-17);
        g.Text(_ledgerTotals,x+14,y+98,13,Snow,max:w-28);
        g.Text(_ledgerAdjustments,x+14,y+121,13,Mist,max:w-28);
        long due=_world.OutstandingProduction(PlayerOwner);
        g.Text($"生产待付  ${due:N0}    预留  ${(_world.Drawer?.Orders==true?_world.ProductionReserve:0):N0}",
            x+14,y+141,13,due>_world.Credits?Amber:Ice,max:w-28);
        g.Text(_ledgerOther,x+14,y+161,13,Mist,max:w-28);
        g.Text(hint,x+14,y+bottom+2,12,Ice,max:w-28);
        return true;
    }
}
#endif
