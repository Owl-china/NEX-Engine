#if NEX_BETA
using System;
using Nex.Core;
using Nex.Engine;
using static Nex.App.OpsCanvas;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private static bool ShowProductionTimes=>BattleRules.Active?.Options.Has("ShowProductionTimes",true)!=false;
    private static bool PauseSingleProduct=>BattleRules.Active?.Options.Has("RightClickPause",true)!=false;
    private int ProductionBatch=>DeckOn?DeckRules.Batch:GameWorld.MaxProductionQueue;

    private string ProductionClock(float seconds)=>DeckTime(MathF.Ceiling(_world.MatchSeconds+seconds));

    private string LineMessage(ProductionEstimate line)
    {
        string status=line.Delay switch
        {
            LineDelay.Full=>"同型队列已满",
            LineDelay.NoProducer=>"暂无可用工厂",
            LineDelay.Held=>"生产暂停",
            LineDelay.Offline=>"产线离线",
            LineDelay.Exit=>"前单等待出口",
            LineDelay.Funds=>"待补资金",
            LineDelay.Berth=>"暂无停机位",
            LineDelay.Locked=>"尚未解锁",
            _=>$"约 {ProductionClock(line.Wait+line.Work)} 可用"
        };
        return line.Producer<0?status:$"#{line.Producer}  {status}";
    }

    private string BuildEstimate(BuildItem item,bool locked)
    {
        if(item.StructureType is {} id)
        {
            float work=_world.NewSiteSeconds(BuildingCatalog.Get(id)), delay=_world.SiteOnlineSeconds;
            if (_world.BuildingBill(PlayerOwner,id) is {} bill)
            {
                string stage=locked?"待恢复":bill.Ready?"待放置":bill.Held?"已暂停":bill.Waiting?"等待资金":$"剩余约 {ProductionClock(work*(1-bill.Progress))}";
                return $"{stage}  ·  已付 ${bill.Paid:N0} / ${item.Cost:N0}";
            }
            if (!locked && BattleRules.Active?.ConstructionChoice==true)
                return $"工期 {work:0.#} 秒  ·  点击选择现场施工或侧栏建造";
            string state=locked?"未解锁":!BuildPlacement.CanSelect(_world,id)?"建造中":
                !_world.CanStartConstruction(PlayerOwner)?"同时施工已满":
                item.Cost>_world.Credits?"待补资金":$"约 {ProductionClock(work+delay)} 可用";
            return $"施工 {work:0.#}s"+(delay>0?$" + 上线 {delay:0.#}s":"")+"  ·  "+state;
        }
        var line=_world.PreviewProduct(item.ProductType!);
        return $"工期 {line.Work:0.#}s  ·  前方 {line.Ahead} 单  ·  "+LineMessage(line);
    }

    private string CancellationHint(string unit,Structure? factory=null)
    {
        int queued=factory==null?_world.QueuedCountFor(PlayerOwner,unit):_world.ProductionQueueCount(factory,unit);
        if(queued==0)return $"Shift + 左键批量下单，最多 {ProductionBatch} 单";
        var bill=factory==null?_world.ActiveBill(PlayerOwner,unit):_world.ActiveBill(factory,unit);
        bool batch=Input.IsKeyDown(Key.Shift);
        if(!batch&&PauseSingleProduct&&queued==1&&bill is {Held:false})
            return $"右键暂停，再按撤销 · 已付 ${bill.Paid:N0}";
        var quote=_world.CancellationQuote(unit,batch?ProductionBatch:1,factory);
        return (bill?.Held==true?"左键继续 · ":"")+(batch?"Shift + ":"")+
            $"右键撤销 {quote.Count} 单 · 返还 ${quote.Refund:N0}";
    }

    private bool CancelProductGesture(string unit,Structure? factory=null)
    {
        int queued=factory==null?_world.QueuedCountFor(PlayerOwner,unit):_world.ProductionQueueCount(factory,unit);
        if(queued==0)return false;
        var bill=factory==null?_world.ActiveBill(PlayerOwner,unit):_world.ActiveBill(factory,unit);
        bool batch=Input.IsKeyDown(Key.Shift);
        if(!batch&&PauseSingleProduct&&queued==1&&bill is {Held:false})
        {
            bill.Held=true;
            Notice($"{DeckTitle(unit)} 暂停 · 左键继续，右键撤销返还 ${bill.Paid:N0}");
            _sound?.Play("EVA_OnHold",.85f);
            return true;
        }
        int limit=batch?ProductionBatch:1,count=0,before=_world.Credits;
        while(count<limit&&(factory==null?_world.CancelProduction(PlayerOwner,unit):_world.CancelProduction(factory,unit)))count++;
        if(count==0)return false;
        Notice($"撤销 {DeckTitle(unit)} × {count} · 返还 ${_world.Credits-before:N0}");
        _sound?.Play("EVA_Canceled",.85f);
        return true;
    }

    private void DrawProductionTip(BuildItem item,bool locked)
    {
        if(DeckOn&&(_gridHeld||_holdProduct!=null&&_elapsed-_holdAt>=DeckRules.HoldMs*.001f))return;
        float scale=Math.Min(Math.Clamp(SidebarScale,1f,1.5f),Math.Min((SidebarLeft-16)/390f,(Height-12)/118f));
        if(scale<=0)return;
        var g=new OpsCanvas(Input,Width,Height,Renderer,scale);
        const float width=390,height=118;
        float x=(SidebarLeft-8)/scale-width,y=Math.Clamp(Input.MouseY/scale-height*.5f,4,g.H-height-4);
        bool unit=item.ProductType!=null;
        int price=DxCost(item);
        var accent=AlliedEnhanced?Ice:Amber;
        g.Box(x,y,width,height,Night,.97f);
        g.Box(x,y,width,32,Steel);
        g.Box(x,y,3,32,accent);
        g.Text(Title(item),x+13,y+5,15,Snow,max:192);
        var order=item.StructureType is {} id?_world.BuildingBill(PlayerOwner,id):null;
        string mode=unit?"按进度扣款":order!=null?"侧栏建造":BattleRules.Active?.ConstructionChoice==true?"选择方式":"开工全付";
        g.Text($"${price:N0}   "+mode,x+width-12,y+6,13,accent,1,1,170);
        g.Text(BuildEstimate(item,locked),x+13,y+39,14,Snow,max:width-25);
        long pending=_world.OutstandingProduction(PlayerOwner);
        string detail;
        bool alert=locked;
        if(order!=null)
        {
            string right=order.Ready||order.Held||!PauseSingleProduct?$"右键撤销返还 ${order.Paid:N0}":"右键暂停";
            detail=(locked?Needs(item):order.Ready?"左键放置":order.Held?"左键继续":"按进度扣款")+"  ·  "+right;
        }
        else if(locked)detail=Needs(item);
        else if(item.StructureType is {} type)
        {
            var grid=_world.PreviewGrid(BuildingCatalog.Get(type));
            detail=$"含在建项目，全部上线后余电 {grid.Reserve:+0;-0;0} MW";
            if(grid.FirstDeficit is float at)
            {
                alert=true;
                detail+=at<=0?" · 当前缺电":$" · 约 {ProductionClock(at)} 缺电";
            }
        }
        else detail=CancellationHint(item.ProductType!);
        g.Text(detail,x+13,y+65,13,alert?Amber:accent,max:width-25);
        g.Text($"现金 ${_world.Credits:N0}    已有订单待付 ${pending:N0}"+(!_world.HasPower(PlayerOwner)?"    供电不足":""),
            x+13,y+90,13,Mist,max:width-25);
    }
}
#endif
