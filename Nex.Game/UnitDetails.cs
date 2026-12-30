#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using static Nex.App.OpsCanvas;
using Ink = (byte R,byte G,byte B);

namespace Nex.App;

internal sealed record UnitDetailStyle(bool Enabled=true, int PageSize=5, bool AllowOrdering=true, bool ShowOreMix=true, int ScalePercent=100, bool BottomCenter=true, int SlideMs=200, bool ShowMinerHelp=true)
{
    internal static UnitDetailStyle Active { get; set; } = new();
    internal UnitDetailStyle Apply(Dictionary<string,Dictionary<string,string>> sections)
    {
        if (!sections.TryGetValue("UnitDetails",out var row)) return this;
        bool Flag(string key,bool old) => row.GetValueOrDefault(key)?.ToLowerInvariant() switch
        {
            "yes" or "true" or "1" => true,
            "no" or "false" or "0" => false,
            _ => old
        };
        return new(Flag("Enabled",Enabled),int.TryParse(row.GetValueOrDefault("PageSize"),out var n) ?
            Math.Clamp(n,1,8) : PageSize, Flag("AllowOrdering",AllowOrdering),Flag("ShowOreMix",ShowOreMix),
            int.TryParse(row.GetValueOrDefault("ScalePercent"),out var percent) ? Math.Clamp(percent,75,100) : ScalePercent,
            Flag("BottomCenter",BottomCenter),
            int.TryParse(row.GetValueOrDefault("SlideMs"),out var ms) ? Math.Clamp(ms,0,500) : SlideMs, Flag("ShowMinerHelp",ShowMinerHelp));
    }

    internal Unit? Host(IReadOnlyList<Unit> selection,int owner)
    {
        if (!Enabled || selection.Count!=1) return null;
        var u=selection[0];
        return SkillCatalog.Eligible(u,owner) && (u.CargoCapacity>0 || u.Type==ProductCatalog.HarvesterType) ? u : null;
    }
}

// 画面和命中共用尺寸。列数只取决于设置、视口和载具类型，不随当前载量变化。
internal readonly record struct UnitDetailLayout(float X,float Y,float W,float H,float Scale,int Columns,bool BesideCommands=false)
{
    internal const int Pitch=84, Body=138;
    internal const float CommandWidth=322, SummaryWidth=250, Gap=10;
    internal static UnitDetailLayout Place(Unit u,float sidebar,float height,float scale,float margin,int pageSize,bool order=true,int scalePercent=100,
        bool bottomCenter=false,bool flight=false)
    {
        float left=margin,right=sidebar-margin;
        bool beside=false;
        if (flight)
        {
            // 固定预留指令、编队和生产区。队列出现、消失时不挪动详情。
            right-= (SummaryWidth+Gap)*scale;
            float start=margin+(CommandWidth+Gap)*scale;
            beside=bottomCenter && right-start>=400*scale;
            if (beside) left=start;
            else height-=118*scale;
        }
        float available=Math.Max(1,right-left);
        float h=order && u.Type!=ProductCatalog.HarvesterType ? 200 : 166;
        float s=Math.Min(scale,Math.Min(available/400,Math.Max(1,height-2*margin)/h));
        int columns=Math.Min(pageSize,Math.Max(1,(int)((available/s-148)/Pitch)));
        int visible=Math.Clamp(columns,3,8);
        float w=u.Type==ProductCatalog.HarvesterType ? 430 : 148+visible*Pitch;
        s=Math.Min(s,available/w);
        // 先按原视口分页，缩小后保留页数和底边。小视口不再压缩已接近可读下限的文字。
        if (scalePercent<100 && s>.8f) s=Math.Max(.8f,s*scalePercent/100f);
        float x=bottomCenter && (!flight || beside)
            ? Math.Clamp((sidebar-w*s)/2,left,Math.Max(left,right-w*s)) : left;
        return new(x/s,(height-margin)/s-h,w,h,s,columns,beside);
    }
    internal int Pages(int count) => Math.Max(1,(count+Columns-1)/Columns);
    internal int Page(int page,int count) => Math.Clamp(page,0,Pages(count)-1);
    internal int PageButton(float x,float y)
    {
        if (y<Y+4 || y>=Y+29) return 0;
        float right=X+W-x;
        return right is >=8 and <36 ? 1 : right is >=74 and <102 ? -1 : 0;
    }
    internal bool Contains(float x,float y) => x>=X*Scale && x<(X+W)*Scale && y>=Y*Scale && y<(Y+H)*Scale;
    internal static Unit AtExit(Unit host,int index) => host.PassengerAtExit(index);
}

internal static class UnitDetailMotion
{
    internal static UnitDetailLayout Position(this HudSlide slide,UnitDetailLayout dock,float screenHeight)
    {
        float distance=Math.Max(0,screenHeight-dock.Y*dock.Scale);
        return dock with { Y=dock.Y+slide.Offset(distance,1)/dock.Scale };
    }
}

public sealed partial class Ra2Game
{
    private HudSlide _detailSlide;
    private Unit? _detailHost;
    private int _cargoPage;

    private bool DetailSuppressed => _observing || _matchOver || TerrainPreview || !UnitDetailStyle.Active.Enabled;
    private Unit? DetailHost => DetailSuppressed || _world.SelectedStructure!=null
        ? null : UnitDetailStyle.Active.Host(_world.SelectedUnits,PlayerOwner);

    private UnitDetailLayout DetailLayout(Unit host) => _detailSlide.Position(DockedDetailLayout(host),Height);

    private UnitDetailLayout DockedDetailLayout(Unit host) => UnitDetailLayout.Place(host,
        SidebarLeft,Height,FlightUI?AvScale:SkillScale,FlightUI?16*AvScale:UnitPanelMargin,
        UnitDetailStyle.Active.PageSize,UnitDetailStyle.Active.AllowOrdering,UnitDetailStyle.Active.ScalePercent,
        UnitDetailStyle.Active.BottomCenter,FlightUI);

    private bool OverUnitDetails => DetailHost is {} host && DetailLayout(host).Contains(Input.MouseX,Input.MouseY);

    private static string CrewGrade(Unit p) => p.CanPromote || p.Rank>0 ? p.RankName : "无军衔";

    private static string GradeProgress(Unit p)
    {
        var name=CrewGrade(p);
        if(!p.CanPromote || p.UsesExperience)return name;
        return p.NextRankCount==0?$"{name}  满级":$"{name}  {p.RankCounter}/{p.NextRankCount}";
    }

    private void DrawDetailPortrait(OpsCanvas g,Unit u,float x,float y,float w,float h)
    {
        g.Box(x,y,w,h,Steel);
        // 原图下沿印有名称，取上方肖像，文字按实际显示宽度另排。
        if (_cameos.TryGetValue(BaseAircraftArtType(u.Type),out var art))
            Renderer.DrawRegion(art,0,0,art.Width,RankInsignia.CameoPortraitHeight(art.Height),x*g.S,y*g.S,w*g.S,h*g.S);
        else DrawUnitIcon(u,x*g.S,y*g.S,w*g.S,h*g.S);
        var mark=RankInsignia.Portrait(u,x,y,w,h,1);
        DrawRankBadge(u,mark.X*g.S,mark.Y*g.S,g.S);
    }

    private static void DetailHealth(OpsCanvas g,Unit u,float x,float y,float w)
    {
        float hp=UnitBarStyle.Ratio(u);
        Ink ink=UnitBarStyle.Active.Color(hp);
        int height=g.FineText ? 3 : 4;
        g.Box(x,y,w,height,g.FineText ? (Ink)(49,61,63) : (Ink)(46,67,80));
        if (hp>0) g.Box(x,y,Math.Max(1,hp*w),height,ink);
        g.Text($"{MathF.Ceiling(u.Hp):0} / {MathF.Ceiling(u.MaxHp):0}",x+w/2,y+6,12,
            hp<1 ? ink : Snow,1,.5f,w);
    }

    private void DrawUnitDetails(Unit host)
    {
        var d=DetailLayout(host);
        if (d.Y*d.Scale>=Height) return;
        var g=new OpsCanvas(Input,Width,Height,Renderer,d.Scale) { FineText=UnitBarStyle.Active.Tactical };
        bool ore=host.Type==ProductCatalog.HarvesterType;
        Ink accent=g.FineText ? TacticalSymbols.Tint(ore ? UnitBadge.Ore : UnitBadge.Crew) : ore ? Amber : Ice;
        float x=d.X,y=d.Y,w=d.W,h=d.H;
        g.Box(x+3,y+4,w,h,Night,.55f);
        if (g.FineText)
        {
            g.Box(x,y,w,h,(67,79,81));
            g.Box(x+1,y+1,w-2,h-2,(14,21,24),.985f);
            g.Box(x+1,y+1,w-2,29,(35,46,49));
            g.Box(x+1,y+30,w-2,1,(66,77,78));
            g.Box(x+1,y+1,3,29,accent);
            g.Box(x+129,y+37,1,93,(61,73,75));
            g.Box(x+1,y+136,w-2,28,(28,38,41));
            g.Box(x+1,y+136,w-2,1,(53,65,66));
            int size=Math.Max(9,(int)MathF.Round(13*g.S));
            DrawMark(ore ? UnitBadge.Ore : UnitBadge.Crew,
                (int)MathF.Round((x+10)*g.S),(int)MathF.Round((y+9)*g.S),size);
        }
        else
        {
            g.Box(x,y,w,h,(58,83,100));
            g.Box(x+1,y+1,w-2,h-2,(7,17,26),.99f);
            g.Box(x+3,y+3,w-6,27,(29,49,63));
            g.Corners(x,y,w,h,accent,9);
            g.Box(x+11,y+10,3,13,accent);
            g.Box(x+129,y+38,1,91,(46,68,83));
            g.Box(x+4,y+136,w-8,26,(15,31,44));
        }
        g.Text(Title(new(null,null,host.Type)),x+(g.FineText ? 27 : 21),y+6,14,Snow,max:g.FineText?101:109);
        DrawDetailPortrait(g,host,x+15,y+40,100,58);
        DetailHealth(g,host,x+15,y+103,100);
        if (host.IsAircraft) DrawUnitRearmBars(host,(x+15)*g.S,(y+90)*g.S,100*g.S);
        if (ore) DrawOreDetails(g,host,d);
        else DrawCrewDetails(g,host,d);
    }

    private void DrawCrewPages(OpsCanvas g,UnitDetailLayout d,int pages)
    {
        float right=d.X+d.W,y=d.Y;
        int hot=_detailSlide.Retracting ? 0 : d.PageButton(g.X,g.Y);
        for (int step=-1;step<=1;step+=2)
        {
            bool enabled=_cargoPage+step>=0 && _cargoPage+step<pages;
            float cx=right-(step>0 ? 22 : 88);
            g.Box(cx-14,y+4,28,25,enabled && hot==step ? (Ink)(50,91,112) : Steel);
            Ink c=enabled ? Ice : (Ink)(77,96,107);
            g.Line(cx-3*step,y+11,cx+3*step,y+16,c,1,2);
            g.Line(cx+3*step,y+16,cx-3*step,y+21,c,1,2);
        }
        g.Text($"{_cargoPage+1}/{pages}",right-55,y+7,12,Snow,1,.5f,36);
    }

    private void DrawCrewDetails(OpsCanvas g,Unit host,UnitDetailLayout d)
    {
        var manifest=ActiveManifest(host,d);
        int count=manifest.Count,used=host.CargoUsed;
        int pages=d.Pages(count);
        _cargoPage=d.Page(_cargoPage,count);
        int first=_cargoPage*d.Columns;
        float x=d.X+UnitDetailLayout.Body,y=d.Y,right=d.X+d.W;
        bool hasWaiting=manifest.Waiting.Count>0;
        Ink active=g.FineText ? TacticalSymbols.Tint(UnitBadge.Crew) : Ice;
        Ink amber=g.FineText ? TacticalSymbols.Tint(UnitBadge.Ore) : Amber;
        g.Text((manifest.Boarding ? "候乘  " : "乘员  ")+count,x+4,y+6,14,Snow);
        if (!hasWaiting || d.W>=484)
            g.Text($"舱容  {used} / {host.CargoCapacity}",x+72,y+6,14,used>=host.CargoCapacity ? amber : active);
        if (hasWaiting)
        {
            float button=QueueButtonX(d);
            g.Box(button-36,y+4,72,25,Steel);
            g.Text(manifest.Boarding ? $"舱内 {host.Cargo.Count}" : $"候乘 {manifest.Waiting.Count}",
                button,y+7,13,Ice,1,.5f,70);
            g.Box(button-36,y+28,72,1,Ice);
        }
        if (pages>1) DrawCrewPages(g,d,pages);
        else if (d.W>=484 && !hasWaiting) g.Text("按卸载顺序",right-13,y+8,12,Mist,1,1);

        string tip;
        if (count==0)
        {
            float center=(x+right)/2;
            g.Text("乘员舱为空",center,y+58,16,Snow,1,.5f);
            g.Text($"可用舱容  {host.CargoCapacity}",center,y+86,13,Ice,1,.5f);
            tip=host.IsHelicopter && (host.IsAirborne || host.IsLanding) ? "着陆后可装载" : "装载后显示乘员的兵种、生命和军衔";
        }
        else
        {
            var next=manifest.At(0);
            string nextName=Title(new(null,null,next.Type));
            string action=host.IsUnloading ? "正在卸载" :
                SkillCatalog.Blocked(host,SkillCommand.Unload) ?? "下一位卸载";
            tip=manifest.Boarding ? "已到达的单位优先按此顺序上车" :
                $"{action}  ·  {nextName}     悬停查看乘员详情";
            for (int i=0;i<d.Columns && i+first<count;i++)
            {
                int order=first+i;
                var p=manifest.At(order);
                string name=Title(new(null,null,p.Type));
                float left=x+i*UnitDetailLayout.Pitch;
                if (!_detailSlide.Retracting && g.Hit(left,y+34,UnitDetailLayout.Pitch,100))
                {
                    g.Box(left,y+34,UnitDetailLayout.Pitch,100,g.FineText ? (Ink)(39,57,60) : (Ink)(27,54,69));
                    g.Corners(left,y+34,UnitDetailLayout.Pitch,100,active,6);
                    tip=$"{order+1:00}   {name}   ·   {CrewGrade(p)}   ·   击杀 {p.Kills}   ·   占用 {host.PassengerCargoCost(p)}";
                }
                if (_markedPassenger==p || _pressedPassenger==p)
                {
                    var selection=FieldArt ? active : Amber;
                    g.Box(left+1,y+35,82,98,selection,.12f);
                    g.Corners(left+1,y+35,82,98,selection,11,1);
                }
                DrawDetailPortrait(g,p,left+6,y+40,72,41);
                bool lead=g.FineText && order==0;
                g.Box(left+6,y+40,19,15,lead ? amber : Night,lead ? 1 : .9f);
                if(FieldArt)
                    DrawCrewCue(g,left+6,y+40,lead,UnitBarStyle.Active.Band(UnitBarStyle.Ratio(p))==0,amber);
                g.Text($"{order+1:00}",left+15.5f,y+40,10,lead ? Night : order==0 ? active : Snow,1,.5f,19);
                g.Text(name,left+42,y+83,g.FineText && name.Length>5 ? 11 : 12,Snow,1,.5f,80);
                DetailHealth(g,p,left+6,y+103,72);
                if (count==1)
                {
                    g.Text(CrewGrade(p),left+104,y+51,14,Amber);
                    g.Text($"击杀 {p.Kills}    占用 {host.PassengerCargoCost(p)}",left+104,y+82,13,Mist);
                }
            }
        }
        bool hover = !_detailSlide.Retracting && g.Hit(d.X+4,y+34,124,100);
        if (hover) tip = $"{CrewGrade(host)}   ·   击杀 {host.Kills}";
        var payload = host.AttackDamage>0 ? AmmoGauge.For(host,host.WeaponKind,UnitBarStyle.Active.Payload) : default;
        if (payload.Visible)
        {
            int middle=(int)MathF.Round((d.X+65)*g.S), top=(int)MathF.Round((y+149)*g.S)-4;
            int width=Math.Max(24,(int)MathF.Round(48*g.S));
            if (hover && host.GroundAmmoMax>0 && host.AirAmmoMax>0)
            {
                var style=UnitBarStyle.Active.Payload;
                DrawAmmoLine(AmmoGauge.For(host,AircraftWeaponKind.Ground,style),middle-width-2,top,width);
                DrawAmmoLine(AmmoGauge.For(host,AircraftWeaponKind.Air,style),middle+2,top,width);
            }
            else DrawAmmoLine(payload,middle-width,top,width*2);
        }
        else
        {
            string status=host.IsUnloading ? "卸载中" : $"空余  {Math.Max(0,host.CargoCapacity-used)}";
            g.Text(status,d.X+65,y+140,13,active,1,.5f,113);
        }
        g.Text(tip,x+4,y+140,12,Snow,max:d.W-152);
        DrawOrderTools(g,d,manifest);
    }

    // 同一任务在单车详情和资金页显示一致。等待时区分命令、危险、厂门和库存。
    private string MinerStateText(Unit truck)
    {
        var state=_world.HarvestStatusOf(truck);
        if (_world.MiningPaused(truck)) return "已停止";
        if (state.Interrupted) return _world.HasTacticalOrder(truck) || truck.State!=UnitState.Idle
            ? "执行指令" : "等待复工";
        if (_world.WaitingForRefineryExit(truck)) return "等待出厂";
        if (_world.LeavingRefinery(truck)) return "正在离厂";
        if (_world.MinerWaitingForSafety(truck)) return "等待安全";
        if (state.Phase==GameWorld.HarvestPhase.Hauling)
        {
            int rank=_world.DockQueuePosition(truck);
            if (rank>0) return $"排队第 {rank} 辆";
            return _world.DeliveryTargetOf(truck)==null ? "等待矿厂" : "返厂交矿";
        }
        if (state.Phase==GameWorld.HarvestPhase.Unloading)
            return _world.DeliveryTargetOf(truck) is {} site && _world.RefineryFull(site)
                ? "矿仓已满" : "正在卸矿";
        if (state.Phase==GameWorld.HarvestPhase.Mining) return "正在采矿";
        if (state.Phase!=GameWorld.HarvestPhase.Approach) return "未分配任务";
        if (state.HasTarget) return "前往矿区";
        return _world.AssignedMineOf(truck)!=null ? "区内待矿" : "寻找矿区";
    }

    internal static string? MinerHelp(GameWorld world,Unit truck,KeyBindings keys)
    {
        string Resume()=>CommandHint("NexHarvest","自动采矿",keys);
        if(world.MiningPaused(truck)) return "移动不会复工  ·  "+Resume();
        var state=world.HarvestStatusOf(truck);
        if(state.Interrupted)
            return world.MiningResumeSeconds(truck) is >0 and var left
                ? $"约 {MathF.Ceiling(left)} 秒后自动复工  ·  也可指定矿格" : null;
        if(world.WaitingForRefineryExit(truck)) return "请移开厂门附近的部队，留出通道";
        if(world.LeavingRefinery(truck)) return null;
        if(world.MinerWaitingForSafety(truck)) return "等待安全路线   ·   也可指定其他矿区";
        if(state.Phase==GameWorld.HarvestPhase.Hauling && world.DeliveryTargetOf(truck)==null)
            return "请检查精炼厂、厂门和返厂路线";
        if(state.Phase==GameWorld.HarvestPhase.Unloading && world.DeliveryTargetOf(truck) is {} site && world.RefineryFull(site))
            return "矿仓已满，腾出容量后继续卸矿";
        if(state.Phase==GameWorld.HarvestPhase.Approach && !state.HasTarget && world.AssignedMineOf(truck)!=null)
            return "限定矿区内等待  ·  "+Resume();
        if(state.Phase==null) return "点击矿格作业  ·  "+Resume();
        return null;
    }

    private void DrawOreDetails(OpsCanvas g,Unit host,UnitDetailLayout d)
    {
        int amount=_world.HarvesterCargoOf(host),capacity=GameWorld.HarvesterCapacity(host);
        int value=_world.CargoValue(host);
        float x=d.X+145,y=d.Y,r=d.X+d.W-16,w=r-x;
        string phase=MinerStateText(host);
        Ink metal=g.FineText ? TacticalSymbols.Tint(UnitBadge.Ore) : Amber;
        g.Text(_world.AssignedMineOf(host)!=null ? "矿仓 · 指定矿区" : "矿仓",x,y+6,14,Snow,max:120);
        g.Text(phase,r,y+6,14,metal,1,1,w-125);
        bool mix=UnitDetailStyle.Active.ShowOreMix;
        int gems=mix ? Math.Clamp(_world.HarvesterGemsOf(host),0,amount) : 0;
        int ore=amount-gems;
        Ink violet=g.FineText ? TacticalSymbols.Tint(UnitBadge.Gem) : (Ink)(210,148,255);
        g.Text($"{amount} / {capacity}",x,y+32,18,Snow);
        g.Text($"{100L*amount/capacity}%",r,y+33,17,metal,1,1);
        g.Box(x,y+61,w,8,(49,60,67));
        float boundary=w*ore/capacity;
        if (ore>0) g.Box(x,y+61,boundary,8,metal);
        if (gems>0) g.Box(x+boundary,y+61,w*gems/capacity,8,violet);
        if (mix && FieldArt && UnitBarStyle.Active.ColorPatterns)
            DrawOreHatching(g,x,y+61,boundary,w*gems/capacity);
        if (mix)
        {
            if (g.FineText)
            {
                int size=Math.Max(9,(int)MathF.Round(13*g.S));
                int top=(int)MathF.Round((y+77)*g.S);
                DrawMark(UnitBadge.Ore,(int)MathF.Round(x*g.S),top,size);
                DrawMark(UnitBadge.Gem,(int)MathF.Round((x+w/2)*g.S),top,size);
            }
            else
            {
                g.Box(x,y+80,8,8,Amber);
                g.Line(x+w/2,y+79,x+w/2+5,y+84,violet,1,2);
                g.Line(x+w/2+5,y+84,x+w/2,y+89,violet,1,2);
                g.Line(x+w/2,y+89,x+w/2-5,y+84,violet,1,2);
                g.Line(x+w/2-5,y+84,x+w/2,y+79,violet,1,2);
            }
            g.Text($"矿石  {ore}",x+(g.FineText?17:14),y+74,13,Snow);
            g.Text($"宝石  {gems}",x+w/2+(g.FineText?17:11),y+74,13,Snow);
        }
        g.Text("预计卸矿收入",x,y+104,14,Mist);
        g.Text($"$ {value:N0}",r,y+99,20,metal,1,1,154);
        g.Text($"剩余容量  {Math.Max(0,capacity-amount)}",d.X+65,y+140,12,Snow,1,.5f,115);
        if(UnitDetailStyle.Active.ShowMinerHelp && MinerHelp(_world,host,Bindings) is {} hint)
        {
            g.Text(hint,x,y+140,12,Amber,max:w);
            return;
        }
        g.Text($"满仓矿石  ${_world.CargoValue(host.Owner,capacity,0):N0}",x,y+140,12,Snow,max:w/2-2);
        g.Text($"满仓宝石  ${_world.CargoValue(host.Owner,0,capacity):N0}",r,y+140,12,violet,1,1,w/2-2);
    }
}
#endif
