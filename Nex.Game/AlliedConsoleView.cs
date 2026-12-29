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
    private static readonly string[] WindNames={"北","东北","东","东南","南","西南","西","西北"};
    private static readonly Ink Online=(132,225,182);
    private static string DeckTime(float seconds)=>$"{(int)seconds/60:00}:{(int)seconds%60:00}";
    internal static string DeckWeather(WeatherType type)
    {
        foreach(var item in WeatherLabButtons)if(item.Type==type)return item.Label;
        return type==WeatherType.Clear?"晴":type.ToString();
    }
    private int DeckLayers=>DeckRules.DeviceEffects&&DeckMotion?GraphicsQuality.Active.ConsoleLightLayers:0;

    private string? PreviewType
    {
        get
        {
            int i=SlotAt();
            if(i<0)return BuildType;
            var slot=Choices[i];
            return slot.Weapon==null?slot.Item.StructureType:null;
        }
    }

    private void DrawProjectedLoad(OpsCanvas g,float x,float top,float span,float cap,int supply,int load)
    {
        if(!DeckRules.ForecastPower||PreviewType is not {} type)return;
        int change=BuildingCatalog.Get(type).Power;
        if(change==0)return;
        float before=change>0?supply:load,after=before+Math.Abs(change);
        float y0=top+span-Math.Min(span,before/cap*span);
        float y1=top+span-Math.Min(span,after/cap*span);
        var c=load>supply+change?Red:change>0?Online:Amber;
        g.Box(x+5,y1,12,Math.Max(1,y0-y1),c,.5f);
        g.Line(x+2,y1,x+20,y1,c,1,1.75f);
    }

    private IEnumerable<string> TechChain(BuildItem item)
    {
        if(BattleRules.Active is {CheckTech:true} rules &&
            (item.StructureType is {} site && rules.Site(site)!=null ||
             item.ProductType is {} code && _world.ProductionProfile(PlayerOwner,code) is {Variant:false}))
        {
            var emitted=new System.Collections.Generic.HashSet<string>();
            foreach(string req in _world.ProductionRequirements(PlayerOwner,item.StructureType??item.ProductType!,item.StructureType!=null))
                if(emitted.Add(req)) yield return req;
            if(item.FactoryType is {} producer && emitted.Add(producer))yield return producer;
            yield break;
        }
        if(item.StructureType is {} building)
        {
            yield return BuildingCatalog.ConstructionYard;
            foreach(string req in BuildingCatalog.RequiresList(BuildingCatalog.Get(building).Requires))
                if(req!=BuildingCatalog.ConstructionYard)yield return req;
        }
        else if(item.ProductType is {} unit && ProductCatalog.Get(unit) is {} product)
        {
            if(!product.CarrierDeck)yield return product.FactoryType;
            foreach(string req in BuildingCatalog.RequiresList(product.Requires))
                if(req!=product.FactoryType)yield return req;
        }
    }

    private const string SuperWeaponsDisabled = "本局禁用超级武器";

    private string? MatchRestriction(BuildItem item)
    {
        if (item.StructureType is {} site)
        {
            if (!_world.AllowSuperWeapons && GameWorld.IsSuperWeaponStructure(site)) return SuperWeaponsDisabled;
            if (!_world.AllowNavalCombat && BuildingCatalog.FactoryKind(site)==BuildingCatalog.NavalYard)
                return "本局禁止建造船厂";
        }
        if (item.ProductType is {} unit)
        {
            if (!_world.AllowNavalCombat && ProductCatalog.Get(unit)?.FactoryType==BuildingCatalog.NavalYard)
                return "本局禁止生产舰船";
            if (!_world.AllowStolenTech && _world.NeedsStolenTech(PlayerOwner,unit))
                return "本局禁止窃取科技";
        }
        return null;
    }

    private string Needs(BuildItem item)
    {
        if (MatchRestriction(item) is {} reason) return reason;
        if(_world.PlayerTechLevel>0 && (item.StructureType??item.ProductType) is {} type)
        {
            int level=_world.RequiredTechLevel(PlayerOwner,type,item.StructureType!=null);
            if(level>_world.PlayerTechLevel)return $"需要科技 {level} 级，当前上限 {_world.PlayerTechLevel} 级";
        }
        var list=TechChain(item).Where(id=>!_world.HasCompletedStructure(PlayerOwner,id)).Select(DeckTitle).ToList();
        if(item.ProductType is {} tech && _world.NeedsStolenTech(PlayerOwner,tech))
            list.Add("间谍渗透相应阵营的作战实验室");
        if(item.StructureType is {} limited && _world.SiteLimitReached(PlayerOwner,limited))
            return "已达建造上限";
        if (FlightUI && item.ProductType is {} id && _world.NeedsUpgrade(PlayerOwner,id)) list.Add("二级战车工厂");
        if(item.ProductType is {} u&&ProductCatalog.IsCarrierDeckVariant(u)&&!_world.HasCompletedCarrier(PlayerOwner))
            list.Add("航空母舰");
        return list.Count==0?"检查生产上限及上游科技":"需要 "+string.Join("、",list);
    }

    private void DrawSlotSignals(Slot slot,float x,float y,float w,float h)
    {
        var g=new OpsCanvas(Input,Width,Height,Renderer,1);
        if(slot.Locked)g.Corners(x+1,y+1,w-2,h-2,Mist,6,.65f);
        int hovered=SlotAt();
        if(hovered>=0 && Choices[hovered].Locked && slot.Item.StructureType is {} required && TechChain(Choices[hovered].Item).Contains(required))
            g.Corners(x+1,y+1,w-2,h-2,Amber,12,1);
        if(slot.Item.ProductType is {} unit && _world.ReadyFlashLeft(PlayerOwner,unit) is var left && left>0)
        {
            float phase=(GameWorld.ReadyIndicatorSeconds-left)*1000/DeckRules.FeedbackMs;
            if(DeckMotion&&phase<1)g.Line(x,y+phase*(h-2),x+w,y+phase*(h-2),Snow,.9f,2);
            g.Corners(x,y,w,h,Online,9,1);
        }
        if(DeckRules.WeaponTelemetry&&slot.Weapon is {} source)
        {
            float remaining=(1-source.SuperWeaponCharge)*GameWorld.SuperWeaponChargeSecondsFor(source.Type);
            var c=source.IsSuperWeaponReady?Online:remaining<=DeckRules.StandbySec?Amber:Mist;
            float gap=DeckMotion?1-Math.Clamp(remaining/DeckRules.SafetySec,0,1):source.IsSuperWeaponReady?1:0;
            g.Box(x+2,y+2,w-4,5,Night,.84f);
            g.Box(x+3,y+3,Math.Max(1,(w-6)*source.SuperWeaponCharge),3,c);
            float span=(w*.5f-2)*(1-gap*.83f);
            g.Box(x+1,y+h-5,span,3,c);g.Box(x+w-span-1,y+h-5,span,3,c);
            if(remaining>0 && remaining<=DeckRules.StandbySec && _hadPower)
            {
                g.Box(x+2,y+8,36*SidebarScale,15*SidebarScale,Night,.92f);
                g.Text($"{Math.Ceiling(remaining)}s",x+5,y+8,11*SidebarScale,remaining<=DeckRules.SafetySec?Amber:Snow);
            }
        }
    }

    private void DrawDeckOverlay()
    {
        DrawDeckRadar();
        DrawInstruments();
        if(_matchOver||SkillModal)return;
        var g=new OpsCanvas(Input,Width,Height,Renderer,DeckScale);
        int hit=DeckHit();
        int slot=SlotAt();
        if(slot>=0 && Choices[slot].Locked)
        {
            var item=Choices[slot].Item;
            for(int tab=0;tab<2;tab++)
                if(tab!=Tab && TechChain(item).Any(req=>!_world.HasCompletedStructure(PlayerOwner,req) &&
                   _choices[tab].Any(s=>s.Item.StructureType==req)))
                    g.Corners(TabX(tab)/g.S,TabsY/g.S,28*SidebarScale/g.S,27*SidebarScale/g.S,Amber,8);
        }
        if(DeckRules.ShowStrip)
        {
            float x=DeckX;
            void Button(int id,float dx,float width,string caption,Ink text)
            {
                float y=12+(hit==id&&Input.LeftDown?KeyTravel:0);
                bool on=hit==id||_deckPage==id;
                g.Box(x+dx,y,width-1,32,on?BlueSteel:Night,.92f);
                g.Line(x+dx,y,x+dx+width-1,y,on?Ice:Mist,on?.95f:.53f);
                g.Text(caption,x+dx+width/2,y+6,13,on?Snow:text,1,.5f,width-5);
            }
            Button(8,0,32,_stripFolded?"＋":"－",Ice);
            if(!_stripFolded)
            {
                Button(1,32,87,"战报 "+DeckTime(_world.MatchSeconds),AlarmLive?Amber:Snow);
                Button(2,119,85,"调度   "+_deckOrders.Count,Snow);
                Button(3,204,92,SkyLabel(LocalWeather)+"  "+WindNames[_world.WindDirection],Frost);
                if(_deckPage==0)for(int i=1;i<=10;i++)
                {
                    if(!_world.HasControlGroup(i))continue;
                    float a=x+29*(i-1);
                    g.Box(a,51,27,27,hit==20+i?BlueSteel:Night,.92f);
                    g.Text((i%10).ToString(),a+13,54,14,Snow,1,.5f);
                    g.Line(a+5,76,a+22,76,Ice,.85f);
                }
            }
        }
        if(TryHealthBar(out var lx,out var ly,out var span))
        {
            float x=lx/g.S,y=ly/g.S,w=span/g.S;
            int count=0;float hp=0,max=0;
            foreach(var u in _world.SelectedUnits)if(u.Owner==PlayerOwner&&!u.IsDead)
            {if(IsInjured(u))count++;hp+=u.Hp;max+=u.MaxHp;}
            if(max>0)
            {
                g.Box(x,y,w,26,hit==7?BlueSteel:Night,.96f);
                g.Box(x,y+24,w*hp/max,2,count>0?Amber:Online);
                g.Text($"编队耐久 {100*hp/max:0}%    受损 {count}",x+8,y+4,12,Snow,max:w-12);
            }
        }
        if(_deckPage!=0)DrawDeckPage(g,hit);
        if(hit==SkyPage && _deckPage==0)DeckTip("双击查看气象趋势");
        else if(_sweepRepair)
        {
            int cost=0;
            foreach(var d in _repairSet)if(!_world.IsRepairing(d))cost+=_world.RepairCost(d);
            DeckTip($"维修 {_repairSet.Count} 处   预计 ${cost:N0}   松开确认");
        }
        else if(_gridHeld)DeckTip($"电网   负载 {_world.PowerUsageFor(PlayerOwner)} / {_world.PowerOutputFor(PlayerOwner)} MW");
    }

    private void DrawDeckPage(OpsCanvas g,int hover)
    {
        float x=DeckPanelX,y=DeckPanelY,h=DeckPanelHeight,w=DetailWidth;
        g.Box(x,y,w,h,Night,.96f);
        g.Corners(x,y,w,h,Frost,12,.78f);
        g.Line(x+12,y+36,x+w-12,y+36,Mist,.45f);
        string caption=_deckPage switch {1=>"战场记录",2=>"生产调度",3=>"气象趋势",_=>"本局资金流动"};
        g.Text(caption,x+14,y+8,15,Snow);
        g.Text("关闭",x+w-13,y+9,12,hover==14?Snow:Mist,1,1);
        if(_deckPage is 1 or 2)
        {
            if(DeckCount==0)g.Text(_deckPage==2?"尚无生产订单":"暂无战报",x+16,y+54,14,Mist);
            for(int k=0;k<DeckRows && k+_deckOffset<DeckCount;k++)
            {
                int i=k+_deckOffset;
                float v=y+43+k*43;
                g.Box(x+9,v,w-18,40,hover==100+i?BlueSteel:Steel,.8f);
                if(_deckPage==1)
                {
                    var e=_deckLog[i];
                    g.Text(DeckTime(e.Time),x+18,v+11,13,Frost);
                    g.Text(e.Label,x+78,v+10,14,Snow,max:w-96);
                }
                else
                {
                    var j=_deckOrders[i];var b=j.Bill;
                    if(_cameos.TryGetValue(BaseAircraftArtType(j.Type),out var art))
                        Renderer.Draw(art,(x+12)*g.S,(v+2)*g.S,45*g.S,36*g.S);
                    var state=b.Held?"暂停":!j.AtFront?"排队":b.Waiting?"等待资金":b.Ready?"等待出口":$"{j.Seconds:0.0}s";
                    var name=j.Carrier>=0?"航母 "+j.Carrier:(_world.GetStructure(j.Building) is {} site?DeckTitle(site.Type)+" "+site.Id:"生产线");
                    g.Text(DeckTitle(j.Type),x+66,v+1,14,Snow);
                    g.Text(name+"    已付 $"+b.Paid,x+66,v+20,11,Mist,max:w-153);
                    g.Text(state,x+w-19,v+10,13,b.Held||b.Waiting?Amber:Frost,1,1);
                    if(FieldArt)ProductionGauge(g,x+65,v+38,w-82,b.Progress,Ice,2);
                    else g.Box(x+65,v+38,(w-82)*b.Progress,2,Ice);
                    if(_dragBill==j.Bill)g.Corners(x+9,v,w-18,40,Amber);
                    else if(_dragBill!=null&&hover==100+i)
                    {
                        int start=_deckOrders.FindIndex(o=>o.Bill==_dragBill);
                        if(start>=0)
                        {
                            var from=_deckOrders[start];
                            bool allowed=from.Building==j.Building&&from.Carrier==j.Carrier;
                            float edge=start<i?v+40:v;
                            g.Line(x+9,edge,x+w-9,edge,allowed?Online:Red,1,2);
                        }
                    }
                }
            }
            float f=y+h-28;
            var hint=_deckPage==1?"点击定位   双击时间查看详情":DeckRules.QueueDrag?
                "同厂拖动换序  点击暂停  中键定位":"点击定位生产设施";
            g.Text(hint,x+13,f,11,Mist,max:230);
            if(_deckOffset>0)g.Text("上一页",x+276,f,11,hover==13?Snow:Frost,1,.5f);
            if(_deckOffset+DeckRows<DeckCount)g.Text("下一页",x+320,f,11,hover==9?Snow:Frost,1,.5f);
        }
        else if(_deckPage==3)
        {
            var weather=LocalWeather;
            g.Text(SkyLabel(weather)+"    "+WindNames[_world.WindDirection]+"风",x+16,y+46,17,Snow);
            g.Text($"当前强度 {weather.Intensity:0%}     目标强度 {weather.TargetIntensity:0%}",x+16,y+76,13,Mist);
            string forecast=_weatherLab||_weatherOption!=null?"手动天气 · 无自动排程":
                _weatherSchedule.Forecast is {} fc?$"预计 {fc.SecondsRemaining} 秒后转为{SkyLabel(fc)}":"暂无后续预报";
            g.Text(forecast,x+16,y+109,14,Frost);
        }
        else
        {
            RefreshLedgerText();
            g.Text(_miningRate,x+14,y+41,13,Online,max:w/2-16);
            g.Text(_spendingRate,x+w-14,y+41,13,Amber,1,1,w/2-16);
            g.Text(_ledgerTotals,x+14,y+62,12,Snow,max:w-28);
            g.Text(_ledgerAdjustments,x+14,y+82,12,Mist,max:w-28);
            if(_balances.Count>0)
            {
                int min=_balances.Min(),max=_balances.Max();
                float Scale(int n)=>y+152-44f*(n-min)/Math.Max(1,max-min);
                for(int i=0;i<3;i++)g.Line(x+15,y+108+i*22,x+w-15,y+108+i*22,Mist,.18f);
                float step=(w-30)/Math.Max(1,_balances.Count-1);
                for(int i=1;i<_balances.Count;i++)
                    g.Line(x+15+step*(i-1),Scale(_balances[i-1]),x+15+step*i,Scale(_balances[i]),Ice,1,1.5f);
                g.Text($"余额 ${_world.Credits:N0}     区间 ${min:N0} – ${max:N0}",x+14,y+161,12,Frost,max:w-28);
            }
        }
    }

    private void DeckTip(string label)
    {
        var g=new OpsCanvas(Input,Width,Height,Renderer,DeckScale);
        float w=Math.Min(DeckRight-10,UiText.Measure(label,13*g.S).Width/g.S+26);
        float x=Math.Clamp(g.X+17,6,Math.Max(6,DeckRight-w)),y=g.Y+38>g.H-25?g.Y-48:g.Y+24;
        g.Box(x,y,w,30,Night,.94f);g.Box(x,y,2,30,Ice);
        g.Text(label,x+11,y+5,13,Snow,max:w-18);
    }
}
#endif
