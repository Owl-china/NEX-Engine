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
    private void DrawDeckRank(Unit unit,float x,float y)
    {
        if(!DeckRules.RankFlash||!_grades.TryGetValue(unit.Id,out var recent))return;
        float t=(_elapsed-recent.Since)*1000/DeckRules.FeedbackMs;
        if(t<0||t>=1)return;
        var g=new OpsCanvas(Input,Width,Height,Renderer,1);
        if(FieldArt)
        {
            if(DeckMotion)
            {
                float u=x+2+t*(RankInsignia.Width-3);
                g.Line(u,y+1,u-2,y+RankInsignia.Height-1,(255,232,169),MathF.Sin(t*MathF.PI)*.89f,1.6f);
            }
            else g.Corners(x,y,RankInsignia.Width,RankInsignia.Height,Amber,4,1-t);
            return;
        }
        g.Corners(x,y,RankInsignia.Width,RankInsignia.Height,Amber,5);
        if(DeckLayers>0)g.Line(x+t*RankInsignia.Width,y+1,x+t*RankInsignia.Width-4,y+RankInsignia.Height-1,Snow,.88f,2);
    }

    private void DeckLabel(OpsCanvas g,float x,float y,string label,Ink tint,float opacity=1)
    {
        float s=DeckScale;
        if(x<2||y<3||x>SidebarLeft||y>Height+8)return;
        float width=Math.Min(306*s,UiText.Measure(label,12*s).Width+17*s);
        x=Math.Clamp(x-width/2,3,Math.Max(3,SidebarLeft-width-4));
        y=Math.Clamp(y-23*s,2,Math.Max(2,Height-24*s));
        g.Box(x,y,width,23*s,Night,.9f*opacity);
        g.Box(x,y,2*s,23*s,tint,opacity);
        g.Text(label,x+8*s,y+3*s,12*s,tint,opacity,max:width-10*s);
    }

    private void DrawDeckWorld()
    {
        if(_matchOver||SkillModal)return;
        var g=new OpsCanvas(Input,Width,Height,Renderer,1);
        int hit=DeckHit(),index=SlotAt();
        var c=DeckRules;
        int group=hit is >=21 and <=30?hit-20:_previewing?_peekCommand:0;
        if(group>0)
            foreach(var u in _world.ControlGroup(group))if(EligibleForKey(u))TraceUnit(g,u,Frost);
        bool sale=_sellMode||_previewing&&_keyAction=="ToggleSell";
        bool repair=_repairMode||_previewing&&_keyAction=="ToggleRepair";
        bool all=_previewing||_gridHeld;
        string? product=_holdProduct!=null&&(_elapsed-_holdAt)*1000>=c.HoldMs?_holdProduct:null;
        if(product!=null)
        {
            foreach(var j in _deckOrders)
                if(j.Type==product&&j.Carrier>=0&&_world.GetUnit(j.Carrier) is {} ship&&ship.Owner==PlayerOwner)
                    TraceUnit(g,ship,Ice);
        }
        if(index>=0&&Choices[index].Locked)
        {
            var selected=Choices[index].Item;
            foreach(string req in TechChain(selected))
            {
                foreach(var d in _world.Structures)
                    if(d.Owner==PlayerOwner&&!d.IsDead&&d.Type==req)
                        TraceSite(g,d,d.IsUnderConstruction?"前置设施 · 施工中":"前置设施 · 已接入",Amber);
            }
        }

        bool delayed=(_elapsed-_hoverAt)*1000>=c.HoverMs;
        int largest=0;
        if(_gridHeld)foreach(var d in _world.Structures)
            if(!d.IsDead&&d.Owner==PlayerOwner&&!d.IsUnderConstruction)
                largest=Math.Max(largest,-BuildingCatalog.Get(d.Type).Power);
        foreach(var d in _world.Structures)
        {
            if(d.IsDead||d.Owner!=PlayerOwner)continue;
            bool hover=d==_hoverSite,selected=_world.SelectedStructure==d;
            if(_gridHeld)
            {
                int power=BuildingCatalog.Get(d.Type).Power;
                if(power==0)continue;
                bool dark=power<0 && !_hadPower;
                bool heavy=power<0&&-power*100>=largest*c.HeavyLoad;
                string status=d.IsUnderConstruction?"施工":power>0?"发电":dark?"缺电":"负载";
                TraceSite(g,d,$"{status}   {power:+0;-0;0} MW",d.IsUnderConstruction?Mist:dark?Red:power>0?Online:heavy?Amber:Frost);continue;
            }
            if(sale&&(hover||all||HasDrawer)){ TraceSite(g,d,$"返还 +${_world.SellRefund(d):N0}",Amber);continue; }
            if(repair&&!d.IsUnderConstruction&&(d.Hp<d.MaxHp||_world.IsRepairing(d))&&(hover||all||_repairSet.Contains(d)))
            {
                string label=_world.IsRepairing(d)?"维修中":_repairSet.Contains(d)?"已标记":"维修";
                TraceSite(g,d,$"{label}   ${_world.RepairCost(d)}   约 {_world.RepairSecondsLeft(d):0.0}s",_repairSet.Contains(d)?Online:Amber);
                continue;
            }
            if(d.IsUnderConstruction&&(selected||hover))
            {
                if(FlightUI){ TraceSite(g,d,SiteStatus(d),d.SiteHeld?Amber:Frost); continue; }
                float p=d.BuildProgress*100;
                var stage=c.ConstructionStage(p);
                TraceSite(g,d,$"{stage}   {p:0}%   {(1-d.BuildProgress)*d.BuildSeconds/_world.SpeedFactorFor(d.Owner):0.0}s",Frost);
                continue;
            }
            if(_newlyOnline.ContainsKey(d.Id))
            { TraceSite(g,d,DeckTitle(d.Type)+" · 已上线",Online);continue; }
            if ((selected || (hover && delayed)) && !d.IsUnderConstruction && BuildingCatalog.IsRefinery(d.Type)
                && !repair && !sale && _skillTarget==null && _superWeaponTargeting==null)
            {
                int capacity=GameWorld.MineralCapacity(d);
                string stock=capacity>0 ? $"暂存  {_world.StoredMinerals(d)} / {capacity}" : "即时结算";
                bool waiting=_world.AwaitingFreeUnit(d);
                TraceSite(g,d,waiting ? "出车口堵塞 · 等待赠车" : $"{DeckTitle(d.Type)}   {stock}",waiting?Amber:Frost);
                continue;
            }
            if(product!=null&&_deckOrders.Any(j=>j.Carrier<0&&j.Building==d.Id&&j.Type==product))
            { TraceSite(g,d,"生产线 · "+DeckTitle(product),Ice);continue; }
            if(selected&&!d.IsUnderConstruction&&_superWeaponTargeting==null)DrawFactoryExit(g,d);
            if(hover&&delayed&&!selected&&!repair&&!sale&&_skillTarget==null)
                TraceSite(g,d,$"{DeckTitle(d.Type)}   {d.Hp/d.MaxHp:0%}   {BuildingCatalog.Get(d.Type).Power:+0;-0;0} MW",Frost);
        }
        if(delayed && _hoverUnit is {} unit && !unit.IsDead && !IsHiddenFromPlayer(unit)&&!unit.IsLoaded&&
            !CursorModeActive && _superWeaponTargeting==null && _skillTarget==null)
        {
            var p=OrderAnchor(unit);
            string task=unit.State switch {UnitState.Moving=>"机动",UnitState.Attacking=>"交战",
                UnitState.Deploying=>"展开",UnitState.Undeploying=>"收起",_=>unit.IsUnloading?"卸载":"待命"};
            DeckLabel(g,p.X,p.Y-29*Zoom,$"{DeckTitle(unit.Type)}  {unit.Hp/unit.MaxHp:0%}  {GradeProgress(unit)}  {task}",Frost,
                Math.Clamp(((_elapsed-_hoverAt)*1000-c.HoverMs)/c.FadeMs,0,1));
        }
        if(Input.IsKeyDown(Key.Shift)&&BuildType==null&&!CursorModeActive)DrawDeckRoutes(g);
        if(!FieldArt&&_moveFlashLeft>0&&CommandSettings.Motion)
        {
            var p=GroundPointOf(_moveFlashX,_moveFlashY);
            float t=Math.Clamp(1-_moveFlashLeft/MoveFlashSeconds,0,1);
            g.Ring(p.X,p.Y,11+23*t,6+12*t,Ice,1-t,24);
        }
        if(c.WeaponTelemetry && _superWeaponTargeting is {} source && Input.MouseX<SidebarLeft&&!IsPointerOverInterface())
            DrawWeaponTelemetry(g,source);
    }

    private void TraceUnit(OpsCanvas g,Unit u,Ink tint)
    {
        var p=OrderAnchor(u);
        float w=Math.Clamp(28*Zoom,22,62);
        if(p.X>0&&p.X<SidebarLeft&&p.Y>0&&p.Y<Height)g.Corners(p.X-w,p.Y-w,w*2,w*1.6f,tint,8,1);
    }

    private void TraceSite(OpsCanvas g,Structure d,string title,Ink color)
    {
        var p=GroundPointOf(d.CenterX,d.CenterY);
        float w=TileWidth*Zoom*(d.Width+d.Height)*.25f,h=w*.68f;
        if(p.X<0||p.X>SidebarLeft||p.Y<0||p.Y>Height)return;
        g.Corners(p.X-w,p.Y-h,w*2,h*1.65f,color,11,.92f);
        DeckLabel(g,p.X,p.Y-h-5,title,color);
    }

    private Structure? _doorOwner;
    private string? _doorProduct;
    private float _doorRefresh;
    private (int X,int Y)? _exitCell;
    private void DrawFactoryExit(OpsCanvas g,Structure d)
    {
        var p=GroundPointOf(d.CenterX,d.CenterY);
        foreach(var j in _deckOrders)
        {
            if(j.Carrier>=0||j.Building!=d.Id||!j.AtFront)continue;
            bool air=UnitRules.Get(j.Type)?.Aircraft==true;
            if(!air&&(_doorOwner!=d||_doorProduct!=j.Type||_elapsed>=_doorRefresh))
            {
                _doorOwner=d;_doorProduct=j.Type;_doorRefresh=_elapsed+DeckRules.FadeMs*.001f;
                _exitCell=_world.ProductionExit(d,j.Type);
            }
            var door=air?null:_exitCell;
            if(door is {} cell)
            {
                var a=GroundPointOf(cell.X+.5f,cell.Y+.5f);
                g.Line(p.X,p.Y,a.X,a.Y,Frost,.85f,2);
                g.Ring(a.X,a.Y,17,9,Ice,1);
                if(_cameos.TryGetValue(BaseAircraftArtType(j.Type),out var art))
                    Renderer.Draw(art,a.X-24*DeckScale,a.Y-46*DeckScale,48*DeckScale,38*DeckScale,.7f);
                p=a;
            }
            bool blocked=!air&&door==null;
            string status=blocked?"出口堵塞":j.Bill.Held?"暂停":j.Bill.Waiting?"等待资金":$"{j.Seconds:0.0}s";
            TraceSite(g,d,DeckTitle(j.Type)+"  ·  "+status,blocked?Amber:Ice);break;
        }
        if(d.HasRally)
        {
            var end=GroundPointOf(d.RallyX,d.RallyY);
            g.Line(p.X,p.Y,end.X,end.Y,Online,.8f,1.5f);
            g.Ring(end.X,end.Y,16,8,Online,1);DeckLabel(g,end.X,end.Y-12,"集结点",Online);
        }
    }

    private void DrawDeckRoutes(OpsCanvas g)
    {
        int count=0;
        foreach(var u in _world.SelectedUnits)
        {
            if(u.Owner!=PlayerOwner||u.IsDead||u.IsLoaded||u.Speed<=0)continue;
            bool planned=_planning&&_route.Count>0;
            IReadOnlyList<(float X,float Y)> waypoints=planned?_route:u.Waypoints;
            int first=planned?0:u.WaypointIndex;
            if(first>=waypoints.Count)continue;
            (float X,float Y) from=(u.X,u.Y);var a=OrderAnchor(u);
            float length=0;int step=0;
            for(int i=first;i<waypoints.Count;i++)
            {
                var q=waypoints[i];float dx=from.X-q.X,dy=from.Y-q.Y;
                length+=MathF.Sqrt(dx*dx+dy*dy);from=q;
                if(i<waypoints.Count-1 && ++step*DeckRules.RoutePoints<waypoints.Count-first)continue;
                var b=GroundPointOf(q.X,q.Y);
                g.Line(a.X,a.Y,b.X,b.Y,Frost,.85f,1.4f);g.Dot(b.X,b.Y,2.6f,Ice);a=b;step=0;
            }
            if(count==0)DeckLabel(g,a.X,a.Y-14,$"预计 {length/u.Speed:0.0} s",Ice);
            if(++count>=DeckRules.TrailCount)break;
        }
    }

    private void DrawWeaponTelemetry(OpsCanvas g,Structure source)
    {
        var tile=ScreenToTile(Input.MouseX,Input.MouseY);
        if(!_world.IsInside(tile.X,tile.Y))return;
        if(source.Type==BuildingCatalog.WeatherControl)
        {
            float radius=GameWorld.SuperWeaponRadiusFor(source.Type);
            float w=radius*TileWidth*Zoom*.5f,h=radius*TileHeight*Zoom*.5f;
            var p=TileToScreen(tile.X,tile.Y);
            float x=p.X+TileWidth*Zoom*.5f,y=p.Y+TileHeight*Zoom*.5f;
            if(DeckLayers>1)for(int i=-2;i<=2;i++)
                g.Glow(x+w*.25f*i,y-h*.24f,w*.39f,Frost,.08f);
            g.Ring(x,y,w*.87f,h*.87f,Frost,.56f,56,true);
            DeckLabel(g,x,y-h-9,$"风暴   {radius:0.#} 格   {WindNames[_world.WindDirection]}风   {SkyLabel(LocalWeather)}",Frost);
            return;
        }
        if(source.Type!=BuildingCatalog.Chronosphere)return;
        if(_world.RequiresChronoSource(source))
        {
            var origin=GroundPointOf(tile.X,tile.Y);
            int cells=GameWorld.SupportCellWidth(source.Type);
            DeckLabel(g,origin.X,origin.Y-28,_chronoOrigin==null?$"选择传送源区  {cells}×{cells} 格":"选择传送目的地",Ice);
            return;
        }
        _world.ChronoPreview(source,_teleportGroup);
        int conflict=0,unknown=0;
        var end=GroundPointOf(tile.X,tile.Y);
        for(int i=0;i<_teleportGroup.Count;i++)
        {
            var u=_teleportGroup[i];var q=_world.ChronoLanding(i,tile.X,tile.Y);
            bool fog=!_world.Fog.IsVisible(q.X,q.Y);
            bool blocked=!fog&&(!_world.IsPassable((int)q.X,(int)q.Y,u.CanCrushDecorations,u.IsHovering,u.IsNaval)
                ||_world.HasUnitAt((int)q.X,(int)q.Y));
            if(fog)unknown++;else if(blocked)conflict++;
            if(i>=DeckRules.RoutePoints)continue;
            var a=OrderAnchor(u);var b=GroundPointOf(q.X,q.Y);
            g.Ring(a.X,a.Y,16,9,Frost,.92f);g.Line(a.X,a.Y,b.X,b.Y,Frost,.42f);
            g.Ring(b.X,b.Y,12,6,blocked?Red:fog?Amber:Online,1);
        }
        var label=_teleportGroup.Count==0?"请先选择地面部队":$"传送 {_teleportGroup.Count}   落点受阻 {conflict}   未知 {unknown}";
        DeckLabel(g,end.X,end.Y-52,label,conflict>0||unknown>0?Amber:Frost);
    }

}
#endif
