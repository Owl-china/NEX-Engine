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
    private int _avSites;
    private float AvRight=>SidebarLeft/AvScale-16;
    private float AvBottom=>Height/AvScale-16;
    private string SiteStatus(Structure s)=>s.SiteHeld?"施工暂停":s.CommissionLeft>0?
        $"等待上线   {s.CommissionLeft:0.0}s":
        $"{DeckRules.ConstructionStage(s.BuildProgress*100)}   {s.BuildProgress:0%}   {_world.WorkSecondsLeft(s):0.0}s";
    private static float ChargeTime(Structure s)=>(1-s.SuperWeaponCharge)*GameWorld.SuperWeaponChargeSecondsFor(s.Type);

    // 临时提示避开乘员卡和调序按钮，保留原点击位置与绘制位置的一致性。
    private float AvNoticeBottom(float x,float width)
    {
        if(DetailHost is not {} host)return AvBottom;
        var d=DockedDetailLayout(host);
        if(!d.BesideCommands || x*AvScale>=(d.X+d.W)*d.Scale || (x+width)*AvScale<=d.X*d.Scale)return AvBottom;
        return d.Y*d.Scale/AvScale-UnitDetailLayout.Gap;
    }

    // Frontier controls use physical pixels. Convert once at the boundary with the scaled HUD.
    private const int PauseButtonHeight=34;
    private float AvPauseY=>Math.Max(16,(FrontierHudBottom+4)/AvScale);
    private float AvPromptY=>Math.Max(65,_avPaused ? AvPauseY+PauseButtonHeight+4 : (FrontierHudBottom+4)/AvScale);
    private float BattleNoticeY=>FlightUI
        ? Math.Max(82,Math.Max(86,AvPromptY+(_avKind>=0 || _avPickHost!=null ? 30 : 0))*AvScale)
        : Math.Max(62,FrontierHudBottom+4);

    private void DrawAvHud()
    {
        DrawAvScope();
        if(_matchOver||SkillModal)return;
        UpdateSkillPanel();
        var g=new OpsCanvas(Input,Width,Height,Renderer,AvScale);
        AvField(g);
        if(!_weatherLab || _labHidden)AvTop(g);
        if(!AvRules.RailShortcuts)AvSky(g);
        AvSelection(g);
        if(_deckPage!=DrawerPage)AvSummary(g);
        if(HasDrawer)DrawDrawer(g);
        if(_deckPage!=0&&_deckPage!=DrawerPage)AvPanel(g);
        if(_avPaused)AvButton(g,AvRight*.5f-75,AvPauseY,150,PauseButtonHeight,"已暂停   "+AvKeyName(AvRules.KeyPause)+"  继续","pause",ink:Amber);
        if(_avKind>=0)g.Text("指定"+PinNames[_avKind]+"位置    右键取消",AvRight/2,AvPromptY,15,Snow,1,.5f);
        if(_superWeaponTargeting is {} target)
        {
            float bottom=AvNoticeBottom(AvRight*.5f-157,314);
            Glass(g,AvRight*.5f-157,bottom-46,314,46);
            g.Text((target.Type==BuildingCatalog.Chronosphere?"超时空传送":"超级武器")+"   /   保险解除    右键取消",
                AvRight*.5f,bottom-34,14,Amber,1,.5f);
        }
        if(_avPickHost!=null)
            g.Text(_avStrike?"指定精确打击目标   /   右键取消":"点选己方乘员登载   /   右键取消",AvRight/2,Math.Max(74,AvPromptY),14,Frost,1,.5f);
        if(_deckPage!=DrawerPage&&(_gridHeld||DeckHit()==5))DrawPowerReadout(g);
    }

    private void AvField(OpsCanvas g)
    {
        if(AvTactical)
        {
            var layer=new OpsCanvas(Input,Width,Height,Renderer,1);
            foreach(var s in _world.Structures)
                if(s.Owner==PlayerOwner&&!s.IsDead&&!s.IsUnderConstruction)
                    TraceSite(layer,s,$"{DeckTitle(s.Type)}   {s.Hp/s.MaxHp:0%}   {BuildingCatalog.Get(s.Type).Power:+0;-0;0} MW",AvPale);
            foreach(var u in _world.Units)
            {
                if(u.Owner!=PlayerOwner||!EligibleForKey(u))continue;
                var p=OrderAnchor(u);
                if(p.X<0||p.X>SidebarLeft||p.Y<0||p.Y>Height)continue;
                DeckLabel(layer,p.X,p.Y-25*Zoom,$"{DeckTitle(u.Type)}   {u.Hp/u.MaxHp:0%}  {GradeProgress(u)}",IsInjured(u)?Amber:Frost);
            }
        }
        for(int i=0;i<_avPins.Count;i++)
        {
            var pin=_avPins[i];var pt=GroundPointOf(pin.X,pin.Y);
            float x=pt.X/g.S,y=pt.Y/g.S;
            if(x<33||x>AvRight-20||y<55||y>g.H)continue;
            Ink c=pin.Kind==0?Amber:pin.Kind==1?Frost:Online;
            g.Line(x,y-22,x,y,c);g.Dot(x,y,3,c);
            if(DeckLayers>0)g.Ring(x,y,11+MathF.Sin(_elapsed*4)*3,6,c,.6f);
            g.Box(x-25,y-46,50,24,Night,.86f);g.Corners(x-25,y-46,50,24,c,6);
            g.Text(PinNames[pin.Kind],x,y-43,12,c,1,.5f);
            Area(g,x-26,y-48,52,55,"pin",i);
        }
        if((_elapsed-_alarmAt)*1000<AvRules.EdgeMs)
        {
            var p=GroundPointOf(_alarmX,_alarmY);float x=p.X/g.S,y=p.Y/g.S;
            if(x<0||x>SidebarLeft/g.S||y<0||y>g.H)
            {
                bool horizontal=x<0||x>SidebarLeft/g.S;
                string dir=horizontal?(x<0?"西侧":"东侧"):y<0?"北侧":"南侧";
                float u=horizontal?(x<0?6:AvRight-84):Math.Clamp(x-42,420,Math.Max(420,AvRight-340));
                float v=horizontal?Math.Clamp(y,155,AvBottom-270):y<0?72:AvNoticeBottom(u,92)-34;
                AvButton(g,u,v,92,32,dir+"遇袭","focus",400,(_alarmX,_alarmY),ink:Amber);
            }
        }
        if(BuildType is not {} type || IsPointerOverInterface())return;
        var d=BuildingCatalog.Get(type);var q=DrawerBuildPoint();
        var site=BuildPlacement.Evaluate(_world,d,q.X,q.Y);
        if(site.Status==PlacementStatus.Outside)return;
        var center=GroundPointOf(site.OriginX+d.Width*.5f,site.OriginY+d.Height*.5f);
        float radius=GameWorld.DefenseRadius(type);
        var tint=site.CanPlace?Online:Amber;
        if(radius>0)
        {
            var edge=GroundPointOf(site.OriginX+d.Width*.5f+radius,site.OriginY+d.Height*.5f);
            g.Ring(center.X/g.S,center.Y/g.S,Math.Abs(edge.X-center.X)*1.414f/g.S,Math.Abs(edge.Y-center.Y)*1.414f/g.S,tint,.82f,72,true);
        }
        string why=site.Status switch
        {
            PlacementStatus.Terrain=>d.NeedsWater?"需要水面":"地形不平或不可建造",
            PlacementStatus.Blocked=>"单位阻挡",PlacementStatus.Occupied=>"建筑占用",
            PlacementStatus.OutOfRange=>"超出基地范围",PlacementStatus.NoCredits=>"资金不足",
            PlacementStatus.ConstructionLimit=>"施工已满",_=>"可开工"
        };
        if(_dxSite!=null)why="原址确认 · "+why;
        if(HasDrawer&&site.CanPlace&&_world.PowerFor(PlayerOwner)+d.Power<0){why+="   将缺电";tint=Amber;}
        float l=Math.Clamp(g.X-116,8,AvRight-260),t=Math.Clamp(g.Y+44,8,g.H-40);
        g.Box(l,t,260,29,Night,.91f);
        g.Text($"{why}  {d.Width}×{d.Height}  ${d.Cost}  电力 {d.Power:+0;-0;0} MW",l+130,t+5,12,tint,1,.5f,248);
    }

    private void AvTop(OpsCanvas g)
    {
        float x=16,y=16;
        Glass(g,x,y,416,45);
        // Slim wing-and-star mark with the same fold as the insignia on the rail.
        for(int side=-1;side<=1;side+=2)
            for(int i=0;i<3;i++)g.Line(46+side*6,36+i*3,46+side*(21-i*4),34+i*3,AvPale,.95f,1.4f);
        g.Ring(46,39,5,5,AvPale,1);g.Dot(46,39,2,AvPale);
        AvButton(g,70,22,54,33,"战报","page",LogPage,lit:_deckPage==LogPage,ink:AlarmLive?Amber:Snow,font:14,flat:true);
        Area(g,17,18,50,41,"page",LogPage);
        g.Text(DeckTime(_world.MatchSeconds),164,29,14,AvPale,1,.5f);
        foreach(int a in new[]{127,201,269,350})g.Line(a,29,a,49,AvRim,.5f);
        AvButton(g,205,22,60,33,"菜单","page",MenuPage,flat:true);
        AvButton(g,272,22,74,33,"态势  "+AvKeyName(AvRules.KeyHold),"overlay",lit:AvTactical,flat:true);
        AvButton(g,353,22,74,33,"通讯  "+AvKeyName(AvRules.KeyComms),"page",RadioPage,lit:_deckPage==RadioPage,flat:true);
        float v=71;
        if(AvRules.EnemyWarning)
        {
            var incoming=_world.MissileFlights.FirstOrDefault(f=>f.Owner!=PlayerOwner);
            var silo=_world.Structures.Where(s=>s.Owner!=PlayerOwner&&!s.IsDead&&!s.IsUnderConstruction&&
                s.Type==BuildingCatalog.SovietMissileSilo&&(!AvRules.VisibilityCheck||!IsHiddenFromPlayer(s))).MaxBy(s=>s.SuperWeaponCharge);
            if(incoming!=null && _world.GetStructure(incoming.LaunchSite) is {} launcher &&
                (!AvRules.VisibilityCheck||!IsHiddenFromPlayer(launcher)))silo=launcher;
            if(incoming!=null || silo!=null)
            {
                float seconds=incoming?.Remaining??ChargeTime(silo!);
                string title=incoming!=null?"核弹来袭":silo!.IsSuperWeaponReady?"敌弹就绪":"敌方核弹";
                g.Box(16,v,224,35,(39,30,29),.93f);g.Box(16,v,2,35,Amber);
                g.Text("◆  "+title,26,v+8,13,Amber);
                g.Text(DeckTime(MathF.Ceiling(seconds)),121,v+6,16,Amber);
                g.Text(incoming==null?"来源":"落点",198,v+9,12,Snow);
                Area(g,16,v,224,35,"focus",1,incoming!=null?(incoming.X,incoming.Y):(silo!.CenterX,silo.CenterY));
                if (incoming!=null && silo!=null && incoming.LaunchSite==silo.Id &&
                    !IsHiddenFromPlayer(silo) && BattleRules.Active?.Support.Has("ShowLaunchSource",true)!=false)
                {
                    g.Box(244,v,54,35,Night,.93f);
                    g.Text("来源",257,v+9,12,Snow);
                    Area(g,244,v,54,35,"focus",2,(silo.CenterX,silo.CenterY));
                }
                v+=43;
            }
        }
        float fade=MessageReveal(ref _reportSlide,_avToastAt);
        if(fade>0&&_deckLog.Count>0)
        {
            var e=_deckLog[0];
            float width=Math.Min(340,80+UiText.Measure(_avToast,13*g.S).Width/g.S);
            float left=16-_reportSlide.Offset(14,g.S);
            g.Box(left,v,width,29,Night,.78f*fade);g.Box(left,v,2,29,Frost,fade);
            g.Text(DeckTime(e.Time),left+10,v+6,12,Mist,fade);
            g.Text(_avToast,left+62,v+5,13,Snow,fade,max:width-66);
            if(!_reportSlide.Retracting)Area(g,left,v,width,29,"focus",2,(e.X,e.Y));
        }
    }
    private void AvSky(OpsCanvas g)
    {
        float r=AvRight;
        _weatherSlide.Update(!_avWeatherFold,_elapsed,AvRules.PanelSlideMs,DeckMotion);
        if(_weatherSlide.Reveal>0)
        {
            var sky=g with { Passive=_avWeatherFold };
            float y=16-_weatherSlide.Offset(64,g.S);
            Glass(sky,r-231,y,231,45);
            var weather=LocalWeather;
            sky.Dot(r-212,y+23,3,AvBlue);
            sky.Text(SkyLabel(weather.Type,weather.Members,weather.Members.B!=WeatherType.Clear || weather.Members.C!=WeatherType.Clear),
                r-201,y+13,weather.Companion==WeatherType.Clear?14:10,Snow,max:65);
            sky.Text($"{WindNames[_world.WindDirection]}风  {WindForces.Strength(weather.Type,weather.Intensity):0%}",r-134,y+14,13,AvPale,max:92);
            Area(sky,r-231,y,187,45,"page",SkyPage);
        }
        AvButton(g,r-38,26,30,25,AvKeyName(AvRules.KeyWeather) is {Length:>0} f?f:"±","fold",lit:_avWeatherFold,font:11);
        AvButton(g,r-78,71,78,30,AvKeyName(AvRules.KeyMark)+"   标记","page",MarkPage,lit:_avKind>=0||_deckPage==MarkPage);
        if(_weatherSchedule.Warning is {} warning&&!_avManual&&!_avWeatherFold)
            g.Text($"{SkyLabel(warning)}将在 {warning.SecondsRemaining} 秒后抵达",r-85,77,
                warning.Members.C==WeatherType.Clear?12:10,Amber,1,1,280);
    }

    private string OrderStatus(ConsoleOrder j)=>j.ForPlacement?
        !BuildPlacement.CanSelect(_world,j.Type)?"待恢复":j.Bill.Ready?"待放置":j.Bill.Held?"暂停":
        j.Bill.Waiting?"等资金":$"{j.Seconds:0.0}s":
        _world.GetStructure(j.Building)?.Disconnected==true?"断电":_world.GetStructure(j.Building)?.FactoryHeld==true?"停线":
        j.Bill.Held?"暂停":!j.AtFront?"排队":j.Bill.Waiting?"等资金":j.Bill.Ready?"等出口":$"{j.Seconds:0.0}s";
    private string OrderSource(ConsoleOrder j)=>j.ForPlacement?"侧栏":j.Carrier>=0?"航母甲板":_world.GetStructure(j.Building) is {} s?DeckTitle(s.Type):"生产线";
    private void AvSummary(OpsCanvas g)
    {
        _avWork.Clear();
        for(int t=0;t<2;++t)
            if(_world.BuildingWork(PlayerOwner,t==1) is {} building)_avWork.Add((null,building));
        foreach(var s in _world.Structures)
            if(s.Owner==PlayerOwner&&s.IsUnderConstruction&&!s.IsPacking&&!s.IsDead)_avWork.Add((s,default));
        _avSites=_avWork.Count;
        foreach(var order in _deckOrders)if(order.AtFront)_avWork.Add((null,order));
        int front=_avWork.Count;
        foreach(var order in _deckOrders)if(!order.AtFront)_avWork.Add((null,order));
        float x=AvRight-UnitDetailLayout.SummaryWidth,y=AvBottom;
        var storm=WeaponFor(BuildingCatalog.WeatherControl);var chrono=WeaponFor(BuildingCatalog.Chronosphere);
        if(storm!=null||chrono!=null)
        {
            y-=84;Glass(g,x,y,250,84);
            AvButton(g,x+5,y+6,49,72,"超武","page",WeaponPage,flat:true);
            g.Text(AvKeyName(AvRules.KeyWeapon),x+29,y+53,11,AvBlue,1,.5f);g.Line(x+56,y+8,x+56,y+76,AvRim,.55f);
            for(int i=0;i<2;i++)
            {
                var sw=i==0?storm:chrono;
                float v=y+4+38*i;
                bool ready=sw!=null&&sw.IsSuperWeaponReady&&_hadPower&&!sw.Disconnected,arm=sw!=null&&sw==_superWeaponTargeting;
                var c=arm?Amber:ready?Online:AvBlue;
                float travel=arm?1:ready?.78f:sw!=null&&DeckMotion?.78f*(1-Math.Clamp(ChargeTime(sw)/Math.Max(.01f,DeckRules.SafetySec),0,1)):0;
                g.Box(x+61,v+3,3,29,Night);g.Box(x+61,v+3+19*travel,3,10,c);
                g.Text(AvKeyName(i==0?AvRules.KeyStorm:AvRules.KeyChrono)+(i==0?"    闪电风暴":"    超时空传送"),x+73,v+8,13,sw==null?Mist:Snow);
                g.Text(sw==null?"未部署":arm?"瞄准":(!_hadPower||sw.Disconnected)?"缺电":ready?"就绪":DeckTime(MathF.Ceiling(ChargeTime(sw))),x+238,v+8,13,c,1,1);
                Meter(g,x+72,v+34,166,sw?.SuperWeaponCharge??0,c,1.5f);
                Area(g,x+58,v,190,38,"weapon",i);
            }
            y-=12;
        }
        if(_avWork.Count==0){_productionSlide=default;return;}
        _productionSlide.Update(!_avBrief,_elapsed,AvRules.PanelSlideMs,DeckMotion);
        int rows=Math.Min(3,front);
        float depth=Math.Max(0,rows*33-_productionSlide.Offset(rows*33,g.S));
        y-=37+depth;Glass(g,x,y,250,37+depth);
        g.Text("生产总览    "+_avWork.Count+"    "+AvKeyName(AvRules.KeyQueue),x+13,y+9,13,Snow);
        Area(g,x,y,180,35,"page",OrderPage);
        AvButton(g,x+181,y+3,62,30,_avBrief?"展开":"收起","more",flat:true);
        for(int i=0;i<rows;i++)
        {
            float room=depth-i*33;
            if(room<23)break;
            float opacity=Math.Clamp((room-23)/10,0,1);
            var (s,j)=_avWork[i];float v=y+35+i*33;
            var progress=s?.BuildProgress??j.Bill.Progress;
            string state=s!=null?s.SiteHeld?"暂停":s.CommissionLeft>0?"待上线":$"{progress:0%}":OrderStatus(j);
            g.Line(x+12,v,x+238,v,AvRim,.26f*opacity);
            g.Text(s!=null?"工地":OrderSource(j),x+12,v+7,12,Mist,opacity,max:73);
            g.Text(DeckTitle(s?.Type??j.Type),x+88,v+7,12,Snow,opacity,max:95);
            g.Text(state,x+238,v+7,12,AvBlue,opacity,1);
            if(room<33)break;
            ProductionGauge(g,x+12,v+30,226,progress,AvBlue,1.3f);
            if(_avBrief)continue;
            if(s!=null)Area(g,x,v,250,33,"site",data:s);
            else Area(g,x,v,250,33,"locate",data:j);
        }
    }
}
#endif
