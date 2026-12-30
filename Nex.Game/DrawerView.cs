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
    private static readonly string[] DxTabs={"项目","生产","编队","雷达","电力","资金","维修"};
    private static readonly string[] DxTitles={"技术档案","生产调度","编队补给","雷达图层","配电管理","后勤账目","维修控制"};
    private static readonly string[] DxHints={
        "长按查档案    Ctrl 对比    拖图标指定出厂位置","插队保留进度    跟拍仅追踪本次出厂",
        "Ctrl + 数字重存编制    已排产的补员计入现有数","按住小地图放大    点击己方工厂切换分类",
        "优先保障高优先级设施    手动断路需自行合闸","按近期净收入估算    生产预留不限制建造和维修",
        "自动维修将持续扣费    全停同时关闭自动维修"};
    private void DrawDrawer(OpsCanvas g)
    {
        if(_deckPage==0)
        {
            float y=Math.Min(g.H*.38f,AvBottom-241);
            float edge=AvRight+15;
            Glass(g,edge-27,y,27,92);
            AvButton(g,edge-27,y,27,92,"","dxTab",_dxPage,flat:true);
            g.Text(CompactAvKey(Bindings["NexAvDrawer"]),edge-13,y+8,11,AvBlue,1,.5f,24);
            g.Text("副",edge-13,y+29,14,Snow,1,.5f);g.Text("屏",edge-13,y+49,14,Snow,1,.5f);
            g.Line(edge-10,y+74,edge-16,y+79,AvBlue);g.Line(edge-16,y+79,edge-10,y+84,AvBlue);
            if(_dxReady.Count>0)AvButton(g,edge-182,y+27,150,33,DeckTitle(_dxReady[0])+"  可用","dxGo",0,_dxReady[0],ink:Online);
        }
        if(_dxPress==PressKind.Product&&_dxDrag&&Dx.DragDeploy)
        {
            bool ok=DropTarget(out var p);var c=ok?Online:Amber;
            float px=Math.Clamp(g.X-30,0,g.W-60),py=Math.Clamp(g.Y-62,0,g.H-85);
            if(_cameos.TryGetValue(BaseAircraftArtType(_dxPressed),out var tex))
                Renderer.Draw(tex,px*g.S,py*g.S,60*g.S,48*g.S,.84f);
            g.Corners(px,py,60,48,c,7);
            float l=Math.Clamp(px-54,0,g.W-168);
            g.Box(l,py-25,168,23,Night,.96f);
            g.Text(ok?$"出厂 × {(_dxShift?DeckRules.Batch:1)}   {p.X:0}, {p.Y:0}":"拖至地图或雷达",l+84,py-22,12,c,1,.5f);
            g.Ring(g.X,g.Y,7,7,c,1,18);
        }
        if(_deckPage!=DrawerPage)return;
        float slide=DeckMotion?Math.Clamp(1-(_elapsed-_dxOpenAt)*1000/Math.Max(1,Dx.SlideMs),0,1):0;
        float x=AvRight-424+12*slide*slide,t=Math.Max(12,(g.H-516)*.46f);
        Glass(g,x,t,424,516,true);
        g.Box(x+1,t+1,422,41,Lens,.69f);g.Box(x+14,t+13,3,16,AvBlue);
        g.Text(DxTitles[_dxPage],x+26,t+9,17,Snow);
        g.Text($"ALLIED   /   0{_dxPage+1}",x+125,t+14,11,AvBlue);
        if(Dx.QuietOption)AvButton(g,x+294,t+7,78,28,_dxQuiet?"静默中":"静默","dxQuiet",lit:_dxQuiet);
        AvButton(g,x+378,t+7,34,28,"×","close",font:16);
        for(int i=0;i<DxTabs.Length;i++)
            AvButton(g,x+10+i*58,t+46,56,31,DxTabs[i],"dxTab",i,lit:_dxPage==i,font:13,flat:true);
        g.Line(x+12,t+81,x+412,t+81,AvRim,.56f);
        float a=x+16,b=t+94;
        _dxMax=0;
        switch(_dxPage)
        {
            case 0:DrawerFile(g,a,b);break;
            case 1:DrawerOrders(g,a,b);break;
            case 2:DrawerTeams(g,a,b);break;
            case 3:DrawerLayers(g,a,b);break;
            case 4:DrawerPower(g,a,b);break;
            case 5:DrawerCash(g,a,b);break;
            case 6:DrawerRepairs(g,a,b);break;
        }
        g.Line(a,t+474,a+392,t+474,AvRim,.45f);
        g.Text(DxHints[_dxPage],a,t+487,11,AvPale,max:_dxMax>0?284:392);
        if(_dxMax>0)
        {
            AvButton(g,a+290,t+481,28,26,"∧","dxPage",-1);
            g.Text($"{_dxOffset+1}/{_dxMax+1}",a+341,t+486,11,AvPale,1,.5f,42);
            AvButton(g,a+364,t+481,28,26,"∨","dxPage",1);
        }
    }
    private IEnumerable<T> DrawerRows<T>(IEnumerable<T> list,int rows)
    {
        var data=list.ToArray();
        _dxMax=Math.Max(0,data.Length-rows);_dxOffset=Math.Clamp(_dxOffset,0,_dxMax);
        return data.Skip(_dxOffset).Take(rows);
    }
    private void DxSection(OpsCanvas g,float x,float y,string title,string value="")
    {
        g.Box(x,y,392,26,Lens,.86f);g.Box(x,y+6,2,14,AvBlue);
        g.Text(title,x+10,y+4,12,AvBlue,max:185);
        g.Text(value,x+383,y+4,12,AvPale,1,1,200);
    }
    private void DrawerFile(OpsCanvas g,float x,float y)
    {
        if(!_dxCatalog.TryGetValue(_dxItem,out var entry))return;
        var i=entry.Item;string id=_dxItem;
        string? restriction=MatchRestriction(i);
        string art=i.ProductType==null?id:BaseAircraftArtType(id);
        if(_cameos.TryGetValue(art,out var tex))Renderer.Draw(tex,x*g.S,y*g.S,80*g.S,64*g.S);
        else g.Text(DeckTitle(id),x+40,y+22,12,AvPale,1,.5f,76);
        g.Corners(x,y,80,64,AvRim,6);
        g.Text(DeckTitle(id),x+94,y+2,18,Snow,max:177);
        g.Text($"$ {DxCost(i):N0}   /   "+(DxAvailable(i)?"可用":Needs(i)),x+94,y+27,12,AvPale,max:180);
        if(ShowProductionTimes)
        {
            string time=i.ProductType is {} product?_world.PreviewProduct(product) is var line?
                $"{line.Work:0.#}s  "+LineMessage(line):"":
                $"施工 {_world.NewSiteSeconds(BuildingCatalog.Get(id)):0.#}s + 上线 {_world.SiteOnlineSeconds:0.#}s";
            g.Text(time,x+94,y+47,11,Ice,max:180);
        }
        if(Dx.Favorites)AvButton(g,x+280,y,112,29,_dxStars.Contains(id)?"取消常用":"加入常用","dxStar",data:id,lit:_dxStars.Contains(id));
        if(Dx.Alerts && restriction==null)AvButton(g,x+280,y+34,112,30,_dxReady.Contains(id)?"已就绪 · 清除":_dxAlerts.Contains(id)?"取消提醒":"解锁及资金提醒","dxAlert",data:id,lit:_dxAlerts.Contains(id));
        bool unit=i.ProductType!=null;
        int own=0,kills=_world.RetiredKills.GetValueOrDefault(id);
        if(unit)
        {
            foreach(var u in _world.Units)if(!u.IsDead&&u.Owner==PlayerOwner&&(u.ProfileType==id||u.Type==id)){own++;kills+=u.Kills;}
        }
        else own=_world.Structures.Count(s=>s.Type==id&&Owned(s)&&!s.IsUnderConstruction);
        DxSection(g,x,y+78,$"现役  {own}     累计建成  {_world.Built.GetValueOrDefault(id)}",$"损失  {_world.Lost.GetValueOrDefault(id)}"+(unit?$"     击毁  {kills}":""));
        if(unit&&Dx.Archive)
        {
            void Stats(string type,float l)
            {
                var v=UnitRules.Get(type);var f=InfantryRules.Get(type);
                float speed=v?.Speed??f?.Speed??0,damage=v?.Damage??f?.Damage??0,range=v?.Range??f?.Range??0;
                var weapon=WeaponRules.Get(v?.PrimaryWeapon??f?.PrimaryWeapon);
                var wh=WarheadRules.Get(weapon?.Warhead);
                string reach=range<=0?"—":weapon is {MinimumRange:>0} ? $"{weapon.MinimumRange:0.#}–{range:0.#}" : $"{range:0.#}";
                g.Text($"{DeckTitle(type)}   ${DxCost(_dxCatalog[type].Item)}",l,y+114,14,Snow,max:188);
                g.Text($"耐久 {v?.MaxHp??f?.MaxHp??0:0}    装甲 {v?.ArmorTier??1}",l,y+142,12,AvPale);
                g.Text($"射程 {reach}   火力 {damage:0.#}   速度 {speed:0.#}",l,y+165,12,AvPale,max:188);
                g.Text(wh==null?"特殊武器 / 无常规弹头":$"弹头倍率  甲1 {wh.ModifierFor(1):0%}    甲3 {wh.ModifierFor(3):0%}",l,y+188,11,AvBlue,max:188);
            }
            Stats(id,x);
            if(_dxCompare is {} other&&other!=id)Stats(other,x+202);
            else g.Text(_dxCompare==null?"按 Ctrl 点击图标开始对比":"再按 Ctrl 选择另一种单位",x+202,y+149,12,Mist);
            AvButton(g,x,y+218,115,30,_dxCompare==null?"设为对比":"清除对比","dxCompare");
            AvButton(g,x+120,y+218,130,30,"指定生产线","dxTab",1);
            if(Dx.Repeat && restriction==null)AvButton(g,x+255,y+218,137,30,_world.Loops.Contains(id)?"关闭循环":"循环生产","dxLoop",data:id,lit:_world.Loops.Contains(id));
        }
        else
        {
            if(!unit)
            {
                var d=BuildingCatalog.Get(id);int balance=_world.PreviewGrid(d).Reserve;
                g.Text($"占地 {d.Width} × {d.Height}    电力 {d.Power:+0;-0;0} MW    含在建余量 {balance} MW",x,y+118,14,balance<0?Amber:Snow,max:392);
                g.Text("战损记录   /   点击预览原址",x,y+153,12,AvBlue);
                int n=0;
                foreach(var loss in _world.Ruins.AsEnumerable().Reverse().Take(6))
                {
                    AvButton(g,x+n%3*132,y+178+n/3*34,128,31,$"{DeckTitle(loss.Type)}  {loss.X},{loss.Y}","dxRuin",data:loss,ink:Amber);n++;
                }
                if(n==0)g.Text("暂无可恢复的战损建筑",x,y+188,13,Mist);
            }
            else AvButton(g,x,y+146,160,32,"生产调度","dxTab",1);
        }
        DxSection(g,x,y+260,"科技前置   /   点击跳转",_world.NeedsUpgrade(PlayerOwner,id)?"还需升级战车工厂":"");
        int k=0;
        foreach(var req in DrawerRows(TechChain(i).Distinct().OrderBy(a=>_world.HasCompletedStructure(PlayerOwner,a)),4))
        {
            bool ok=_world.HasCompletedStructure(PlayerOwner,req);
            AvButton(g,x+k++*99,y+292,96,30,DeckTitle(req),"dxGo",0,req,ink:ok?Online:Amber);
        }
        if(k==0)g.Text("无额外前置",x,y+298,12,Mist);
        AvButton(g,x,y+335,190,35,"定位图标","dxGo",0,id);
        if (restriction!=null) g.Text(restriction,x+294,y+343,13,Amber,1,.5f,196);
        else AvButton(g,x+196,y+335,196,35,unit?"加入生产队列":"选择放置位置","dxGo",1,id,lit:true);
    }
    private void DrawerOrders(OpsCanvas g,float x,float y)
    {
        string? type=_dxCatalog.GetValueOrDefault(_dxItem).Item.ProductType??_deckOrders.FirstOrDefault().Type;
        if(type!=null&&_dxCatalog.ContainsKey(type))_dxItem=type;
        DxSection(g,x,y,"生产线   /   "+(type==null?"选择单位":DeckTitle(type)),_world.AssignedFactory.TryGetValue(_dxItem,out int pin)?$"固定  #{pin}":"自动分配");
        int n=0;
        if(type!=null&&Dx.Orders)
        {
            foreach(var s in _world.Structures.Where(s=>Owned(s)&&!s.IsUnderConstruction&&ProductCatalog.CanProduce(s.Type,type)).Skip(_dxPlantOffset).Take(3))
            {
                bool selected=_world.AssignedFactory.GetValueOrDefault(type,-1)==s.Id;
                float l=x+n++*115;
                AvButton(g,l,y+33,82,30,$"#{s.Id}   "+(s.Disconnected?"断电":$"{_world.ProductionQueueCount(s)} 单"),"dxPlant",data:s,lit:selected);
                AvButton(g,l+83,y+33,30,30,s.FactoryHeld?"启":"停","dxLine",data:s,ink:s.FactoryHeld?Amber:AvPale);
            }
            if(_dxPlantOffset>0||_world.Structures.Count(s=>Owned(s)&&!s.IsUnderConstruction&&ProductCatalog.CanProduce(s.Type,type))>3)
                AvButton(g,x+347,y+33,45,30,"换页","dxMore");
        }
        if(n==0)g.Text("长按单位图标后进入调度，可指定出厂工厂",x,y+40,12,Mist);
        DxSection(g,x,y+74,$"在列   {_deckOrders.Count}    /    点击定位",$"待付  ${_deckOrders.Sum(o=>o.Bill.Outstanding):N0}");
        int row=0;
        foreach(var j in DrawerRows(_deckOrders,5))
        {
            float v=y+105+row++*41;
            AvButton(g,x,v,195,35,"","dxOrder",data:j,flat:true);
            g.Text($"#{(j.Carrier>=0?j.Carrier:j.Building)}   "+DeckTitle(j.Type)+(j.Bill.Team>0?$"  G{j.Bill.Team}":j.Bill.Destination!=null?"  →":""),x+3,v,12,Snow,max:115);
            g.Text(OrderStatus(j),x+188,v+6,12,j.Bill.Waiting?Amber:AvBlue,1,1,70);
            g.Text($"已付 ${j.Bill.Paid:N0}   待付 ${j.Bill.Outstanding:N0}",x+3,v+15,10,Mist,max:184);
            Meter(g,x+3,v+31,184,j.Bill.Progress,j.Bill.Held?Amber:AvBlue);
            if(Dx.Orders)AvButton(g,x+200,v,59,33,"插队","dxFirst",data:j);
            AvButton(g,x+263,v,60,33,j.Bill.Held?"继续":"暂停","dxHold",data:j);
            if(Dx.Track)AvButton(g,x+327,v,65,33,"跟拍","dxWatch",data:j,lit:j.Bill.Watched);
        }
        if(row==0)g.Text("生产线空闲   /   拖动图标指定本批集合位置",x,y+131,13,Mist);
        if(Dx.Repeat)
        {
            g.Text("循环生产    点击关闭已启用的项目",x,y+312,11,AvPale);
            int j=0;float width=392f/Math.Max(3,_world.Loops.Count);
            foreach(string id in _world.Loops)AvButton(g,x+j++*width,y+335,width-3,34,DeckTitle(id),"dxLoop",data:id,lit:true);
            if(j==0 && type!=null && _dxCatalog.TryGetValue(type,out var order) && MatchRestriction(order.Item)==null)
                AvButton(g,x,y+335,194,34,"循环生产   "+DeckTitle(type),"dxLoop",data:type);
        }
    }
    private int _dxPlantOffset;
    private void DrawerTeams(OpsCanvas g,float x,float y)
    {
        DxSection(g,x,y,"编队   /   缺员",Dx.AutoJoin?"出厂后前往队友位置":"出厂后加入编队");
        int k=0;
        foreach(int group in DrawerRows(_world.SavedTeams.Order(),6))
        {
            float v=y+34+k++*55;
            string need=string.Join("  ",_world.MissingMembers(group).Select(m=>DeckTitle(m.Type)+" ×"+m.Count));
            AvButton(g,x,v,230,49,"","dxTeam",group,flat:true);
            g.Text($"编队   {group:00}",x+4,v+2,13,Snow);
            g.Text(need==""?"编制已满或已排产":need,x+4,v+25,12,need==""?AvPale:Amber,max:222);
            AvButton(g,x+234,v+5,75,35,"补齐","dxRefill",group);
            AvButton(g,x+313,v+5,79,35,"自动补员","dxAuto",group,lit:_world.AutoTeams.Contains(group));
        }
        if(k==0)g.Text(Dx.Reinforce?"选中可生产的单位，按 Ctrl + 数字保存编制":"编队补给已禁用",x,y+51,14,AvPale);
    }
    private void DrawerPower(OpsCanvas g,float x,float y)
    {
        int supply=_powerMeter.Grid.Supply,load=_powerMeter.Grid.Load;
        DxSection(g,x,y,$"负载   {load}  /  {supply} MW",_powerMeter.Grid.Blackout?"电网中断":$"余量   {supply-load:+0;-0;0} MW");
        Meter(g,x,y+33,392,load/(float)Math.Max(1,supply),load>supply?Amber:AvBlue,5);
        if(Dx.Priorities)AvButton(g,x,y+51,173,33,_world.ShedLoads?"自动分配中":"启用按优先级供电","dxShed",lit:_world.ShedLoads);
        g.Text("负载降序    /    点击建筑定位",x+388,y+59,12,AvPale,1,1);
        int row=0;
        foreach(var s in DrawerRows(_world.Structures.Where(s=>Owned(s)&&!s.IsUnderConstruction&&BuildingCatalog.Get(s.Type).Power<0)
            .OrderBy(s=>BuildingCatalog.Get(s.Type).Power),7))
        {
            int power=-BuildingCatalog.Get(s.Type).Power;
            float v=y+95+row++*40;
            AvButton(g,x,v,210,35,"","dxSite",data:s,flat:true);
            g.Text($"{DeckTitle(s.Type)}  #{s.Id}",x+4,v+7,13,Snow,max:139);
            g.Text($"{power} MW",x+206,v+8,12,s.Disconnected?Mist:AvBlue,1,1);
            if(!Dx.Priorities)continue;
            AvButton(g,x+217,v,86,34,s.CircuitPriority switch{2=>"优先 · 高",1=>"优先 · 中",_=>"优先 · 低"},"dxPriority",data:s,lit:s.CircuitPriority==2);
            AvButton(g,x+307,v,85,34,s.Isolated?"断开 · 合闸":s.Shed?"限电 · 断开":"供电 · 断开","dxCircuit",data:s,ink:s.Disconnected?Amber:Online);
        }
    }
    private void DrawerAdjust(OpsCanvas g,float x,float y,string title,string val,string command)
    {
        g.Text(title,x,y+7,13,AvPale,max:160);
        AvButton(g,x+205,y,38,32,"−",command,-1,font:15);
        g.Text(val,x+299,y+6,14,Snow,1,.5f,105);
        AvButton(g,x+354,y,38,32,"+",command,1,font:15);
    }
    private void DrawerCash(OpsCanvas g,float x,float y)
    {
        DxSection(g,x,y,$"结余   ${_world.Credits:N0}",$"生产待付   ${_deckOrders.Sum(j=>j.Bill.Outstanding):N0}");
        RefreshLedgerText();
        g.Text(_miningRate,x,y+40,14,Online,max:143);
        g.Text(_spendingRate,x+146,y+40,14,Amber,max:143);
        AvButton(g,x+297,y+33,95,34,"资金曲线","page",CashPage);
        if(Dx.Orders)DrawerAdjust(g,x,y+78,"生产预留","$ "+_world.ProductionReserve.ToString("N0"),"dxReserve");
        DrawerAdjust(g,x,y+116,"低资金警戒",_dxWarning>0?$"$ {_dxWarning:N0}":"关闭","dxWarning");
        int cost=_dxCatalog.TryGetValue(_dxItem,out var e)?DxCost(e.Item)+(e.Item.ProductType==null?0:_world.ProductionReserve):0;
        int gap=cost-_world.Credits;
        double net=_ledgerSample.MiningPerMinute-_ledgerSample.SpendingPerMinute;
        string eta=gap<=0?"资金充足":net<=0?"净收入不足":$"约 {60d*gap/net:0} 秒后可负担";
        g.Text(DeckTitle(_dxItem)+"    /    "+eta,x,y+162,13,gap<=0?Online:Amber,max:392);
        DxSection(g,x,y+195,"矿车   /   点击定位","载货估值   ·   返厂状态");
        int k=0;
        foreach(var u in DrawerRows(_world.Units.Where(u=>u.Type==ProductCatalog.HarvesterType&&!u.IsDead&&u.Owner==PlayerOwner),4))
        {
            int ore=_world.HarvesterCargoOf(u),cash=_world.CargoValue(u);
            var state=_world.HarvestStatusOf(u);
            string phase=MinerStateText(u);
            float v=y+225+k++*37;
            string arrival=_world.AssignedMineOf(u)!=null ? "指定矿区" : "自动";
            if (!state.Interrupted && state.Phase==GameWorld.HarvestPhase.Hauling &&
                _world.DeliveryTargetOf(u) is {} site && _world.DockQueuePosition(u)==0)
            {
                float dx=site.CenterX-u.X,dy=site.CenterY-u.Y;
                arrival=!_world.ReturnsByRoad(u) ? "超时空" :
                    u.Speed>0 ? $"约 {MathF.Sqrt(dx*dx+dy*dy)/u.Speed:0} s" : "地面返厂";
            }
            AvButton(g,x,v,392,34,"","dxMiner",data:u,flat:true);
            g.Text($"#{u.Id}    {phase}",x+3,v+7,13,state.Interrupted||state.Phase==null?Amber:Snow,max:150);
            g.Text($"{ore} 份    ${cash:N0}",x+157,v+7,13,AvPale,max:138);
            g.Text(arrival,x+386,v+7,13,AvBlue,1,1,85);
        }
        if(k==0)g.Text("未发现己方矿车",x,y+241,13,Mist);
    }
    private void DrawerRepairs(OpsCanvas g,float x,float y)
    {
        if(Dx.AutoRepair)
        {
            AvButton(g,x,y,191,36,"全部维修","dxAll",1);
            AvButton(g,x+198,y,194,36,"全部停止","dxAll",0,ink:Amber);
            DrawerAdjust(g,x,y+48,"低于阈值自动维修",_world.RepairAt==0?"关闭":_world.RepairAt+"%","dxPercent");
        }
        DxSection(g,x,y+95,"受损设施   /   耐久升序","点击名称定位");
        int k=0;
        foreach(var s in DrawerRows(_world.Structures.Where(s=>Owned(s)&&!s.IsUnderConstruction&&s.Hp<s.MaxHp).OrderBy(s=>s.Hp/s.MaxHp),5))
        {
            float v=y+130+k++*48,hp=s.Hp/s.MaxHp;
            bool on=_world.IsRepairing(s);
            AvButton(g,x,v,277,43,"","dxSite",data:s,flat:true);
            g.Text($"{DeckTitle(s.Type)}    #{s.Id}",x+4,v+4,13,Snow,max:200);
            g.Text($"{hp:0%}",x+265,v+4,13,AvPale,1,1);
            Meter(g,x+4,v+30,261,hp,hp<.4f?Amber:Online);
            AvButton(g,x+286,v,106,35,on?"停止维修":"开始维修","dxFix",data:s,lit:on);
        }
        if(k==0)g.Text("基地设施完好",x,y+152,15,Online);
    }
    private void DrawSaleRisk(OpsCanvas g,float x,float y,Structure s)
    {
        int power=_world.PowerFor(PlayerOwner)-(s.IsUnderConstruction||s.Disconnected?0:BuildingCatalog.Get(s.Type).Power);
        int jobs=_deckOrders.Count(j=>j.Building==s.Id);
        bool last=!s.IsUnderConstruction&&!_world.Structures.Any(other=>other!=s&&other.Type==s.Type&&Owned(other)&&!other.IsUnderConstruction);
        var lost=last?_dxCatalog.Values.Where(e=>TechChain(e.Item).Contains(s.Type)&&
            (e.Item.ProductType is {} item?_world.IsProductUnlocked(PlayerOwner,item):
                _world.IsUnlocked(PlayerOwner,e.Item.StructureType!)))
            .Select(e=>DeckTitle(e.Item.StructureType??e.Item.ProductType!)).Distinct().ToArray():Array.Empty<string>();
        g.Text($"拆除后电力 {power:+0;-0;0} MW   受影响订单 {jobs}",x+16,y+113,13,power<0||jobs>0?Amber:AvPale);
        g.Text(lost.Length>0?$"可能锁定 {lost.Length} 项   "+string.Join("、",lost.Take(3)):"未发现新增科技限制",x+16,y+140,12,lost.Length>0?Amber:AvPale,max:367);
    }
}
#endif
