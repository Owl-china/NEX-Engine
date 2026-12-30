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
    private readonly List<(string Title,string Action,object? Subject,bool Lit,Ink? Color)> _avActions=new();
    private readonly List<(string Type,int Count)> _avTypes=new();

    // 与选中统计同一遍扫描。只合计实际安装并显示的弹仓，避免把无武装运输机计作空弹。
    internal record struct SelectionReadout
    {
        internal int Returning, Injured, Reloading, Armed;
        internal int Ground, GroundLimit, Air, AirLimit, Torpedoes, TorpedoLimit, Infinite;
        internal void Include(Unit u)
        {
            if (u.IsAircraft && u.IsAirborne) Returning++;
            if (IsInjured(u)) Injured++;
            if (u.ReloadLeft>.05f) Reloading++;
            if (u.AttackDamage>0) Armed++;
            if (!u.IsAircraft || !u.HasAmmoReadout) return;
            if (u.InfiniteAmmo) { Infinite++; return; }
            if (u.AntiSubOnly) { Torpedoes+=u.GroundAmmo; TorpedoLimit+=u.GroundAmmoMax; }
            else { Ground+=u.GroundAmmo; GroundLimit+=u.GroundAmmoMax; }
            Air+=u.AirAmmo; AirLimit+=u.AirAmmoMax;
        }
        internal readonly string Summary()
        {
            string text="";
            if (GroundLimit>0) text+=$"地 {Ground}/{GroundLimit}  ";
            if (AirLimit>0) text+=$"空 {Air}/{AirLimit}  ";
            if (TorpedoLimit>0) text+=$"潜 {Torpedoes}/{TorpedoLimit}  ";
            if (Infinite>0) text+=$"无限 ×{Infinite}  ";
            if (text.Length>0) return text.TrimEnd();
            return Reloading>0 ? $"装填中 {Reloading}" : Armed>0 ? $"武器就绪 {Armed}" : "指令待命";
        }
    }
    private SelectionReadout _avReadout;
    private void AvAbility(OpsCanvas g,float x,float y,float w,Unit u,FieldAbility ability)
    {
        float left=Math.Max(0,u.AbilityReadyAt-_world.MatchSeconds);
        AvButton(g,x,y,w,29,"",left>0?"":"ability",data:u,lit:_avPickHost==u&&_avStrike);
        g.Text(FieldName(ability),x+10,y+6,12,Snow);
        g.Text(left>0?$"冷却   {left:0.0}s":"可用",x+w-10,y+6,12,left>0?Mist:Online,1,1);
    }

    private void AvSelection(OpsCanvas g)
    {
        if (UnitBarStyle.Active.Tactical) g=g with { FineText=true };
        float x=16,b=AvBottom-45;
        var site=_skillBuilding;
        var first=_skillUnits.FirstOrDefault();
        bool selectedNow=first!=null || site!=null;
        if(!selectedNow && ((_avFirst!=null && !SkillCatalog.Eligible(_avFirst,PlayerOwner)) ||
            (_avBase!=null && !Owned(_avBase)))) _commandSlide=default;
        _commandSlide.Update(selectedNow,_elapsed,AvRules.PanelSlideMs,DeckMotion);
        bool exiting=_commandSlide.Retracting;
        if(exiting) { first=_avFirst; site=_avBase; }
        if(first!=_avFirst||site!=_avBase)
        {
            _avTypePage=_avCmdPage=0;_avFirst=first;_avBase=site;
            if(!selectedNow){_avActions.Clear();_avTypes.Clear();_avStats=default;}
        }
        Glass(g,x,b,311,45);
        int other=0;
        for (int i=1+(1-_avTeamPage)*5;i<=5+(1-_avTeamPage)*5;i++)
            if (_world.HasControlGroup(i)) other++;
        AvButton(g,x+3,b+4,46,37,"","teams");
        g.Text(_avTeamPage==0?"1/2  ›":"‹  2/2",x+26,b+5,12,Snow,1,.5f,42);
        g.Text((_avTeamPage==0?"6–0":"1–5")+" · "+other,x+26,b+22,10,other>0?AvBlue:Mist,1,.5f,42);
        for(int i=0;i<5;i++)
        {
            int n=i+1+_avTeamPage*5;
            int count=0,selected=0;
            foreach(var u in _world.ControlGroup(n))
                if(EligibleForKey(u)){count++;if(_skillUnits.Contains(u))selected++;}
            float a=x+51+51*i;
            AvButton(g,a,b+4,48,37,(n%10).ToString()+(count>0?"  "+count:""),"group",n,
                lit:selected>0&&selected==_skillUnits.Count,ink:count==0?AvRim:Snow,font:13);
            if(count>0)Meter(g,a+7,b+34,34,selected/(float)count,Online,1.6f);
        }
        float top=b-10;
        if(first!=null||site!=null)
        {
            // 收起时只读上一帧的汇总和操作列表，不把旧命令注册到命中表。
            var (hp,max,kills,total,transport)=_avStats;
            if(!exiting)
            {
                _avActions.Clear();_avTypes.Clear();
                hp=max=0;kills=0;total=_skillUnits.Count;transport=DetailHost!=null;
                _avReadout=default;
                foreach(var u in _skillUnits)
                {
                    _avReadout.Include(u);
                    hp+=u.Hp;max+=u.MaxHp;kills+=u.Kills;
                    int i=0;
                    while(i<_avTypes.Count&&_avTypes[i].Type!=u.Type)i++;
                    if(i==_avTypes.Count)_avTypes.Add((u.Type,1));
                    else _avTypes[i]=(u.Type,_avTypes[i].Count+1);
                }
                if (_avTypes.Count>1) _avTypes.Sort(static (a,b)=>string.CompareOrdinal(a.Type,b.Type));
                _avStats=(hp,max,kills,total,transport);
            }
            var normal=g;
            if(exiting)g=g with { Passive=true };
            x-=_commandSlide.Offset(x+UnitDetailLayout.CommandWidth+2,g.S);
            bool mixed=_avTypes.Count>1;
            const float w=UnitDetailLayout.CommandWidth;
            var ability=first!=null&&!mixed?_world.AbilityFor(first):FieldAbility.None;
            bool field=ability!=FieldAbility.None;
            float h=transport?44:site!=null?194:mixed?207:field?204:171;
            float y=top-h;top=y;
            Glass(g,x,y,w,h);
            void Action(string title,string id,object? data=null,bool lit=false,Ink? c=null)
                { if(!exiting)_avActions.Add((title,id,data,lit,c)); }
            if(!transport)
            {
                string label=site!=null?DeckTitle(site.Type):mixed?"混编部队":DeckTitle(first!.Type);
                if(site==null)label+="    × "+total;
                if(site?.Upgraded==true)label+="   II";
                g.Text(label,x+14,y+12,16,Snow,max:215);
                AvButton(g,x+225,y+7,90,30,"取消选择","clear",flat:true);
            }
            if(site!=null)
            {
                int power=site.Disconnected?0:BuildingCatalog.Get(site.Type).Power;
                string origin=_world.CaptureOrigin(site) is {} faction?"接管 · "+(faction==Faction.Soviet?"苏军":"盟军"):
                    site.IsUnderConstruction?"施工现场":site.Upgraded?"二级设施":"盟军设施";
                g.Text($"{origin}     电力 {power:+0;-0;0} MW",x+14,y+43,13,site.PreviousOwner>=0?Amber:AvPale);
                g.Text($"{site.Hp:0} / {site.MaxHp:0}",x+w-14,y+43,12,AvPale,1,1);
                Meter(g,x+14,y+66,w-28,site.Hp/site.MaxHp,site.Hp<site.MaxHp*.4f?Amber:Online,4);
                string state=site.IsUnderConstruction?SiteStatus(site):site.IsPacking?"收拢中":
                    site.FactoryHeld?"生产线暂停":_world.IsRepairing(site)?$"正在维修   约 {_world.RepairSecondsLeft(site):0.0}s":
                    site.HasRally?"集结点已设置":"设施在线";
                float progress=site.IsUnderConstruction?site.BuildProgress:0;
                foreach(var j in _deckOrders)
                    if(j.Building==site.Id&&j.AtFront)
                    {state=$"{DeckTitle(j.Type)}    {j.Bill.Progress:0%}    {OrderStatus(j)}";progress=j.Bill.Progress;break;}
                if(site.Disconnected)state=site.Isolated?"已手动断路":"电力不足，等待恢复供电";
                g.Text(state,x+14,y+79,14,site.Disconnected||site.FactoryHeld||site.SiteHeld?Amber:Snow,max:w-28);
                ProductionGauge(g,x+14,y+103,w-28,progress,AvBlue,2);
                if(site.IsUnderConstruction)
                {
                    if(site.CommissionCost>=0)
                    {
                        Action(site.SiteHeld?"恢复":"暂停","siteHold",site,site.SiteHeld);
                        if(AvRules.AllowWithdraw)Action("撤销施工","sale",site);
                    }
                    float online=_world.OnlineSecondsLeft(site);
                    string detail=online>0 ? $"施工剩余 {_world.WorkSecondsLeft(site):0.#}s    设备上线 {online:0.#}s" :
                        site.CommissionCost>=0 && AvRules.AllowWithdraw ? $"撤销返还 ${_world.SellRefund(site):N0}" : "完成后自动上线";
                    g.Text(detail,x+14,y+118,12,Mist,max:w-28);
                }
                else if(!site.IsPacking)
                {
                    if(site.Type==BuildingCatalog.WarFactory&&_world.FactoryUpgradeEnabled)
                    {
                        bool busy=site.UpgradeLeft>0;
                        string text=site.Upgraded?"二级工厂 · 已满足升级要求":
                            busy?(!_hadPower?"升级暂停 · 供电不足":$"升级中    {site.UpgradeLeft:0.0}s"):
                            $"升级 II    ${AvRules.UpgradeCost}   /   {AvRules.UpgradeMs*.001f:0.#}s";
                        AvButton(g,x+12,y+112,w-24,29,text,busy||site.Upgraded?"":"upgrade",data:site,ink:site.Upgraded?Online:AvPale);
                        if(busy)Meter(g,x+14,y+139,w-28,1-site.UpgradeLeft*1000/AvRules.UpgradeMs,AvBlue,2);
                    }
                    else
                    {
                        string hint=!_world.AllowSuperWeapons && GameWorld.IsSuperWeaponStructure(site.Type)?SuperWeaponsDisabled:
                            !_world.AllowMcvRedeploy && BuildingCatalog.IsConstructionYard(site.Type)?"本局禁止基地打包":
                            !_world.AllowNavalCombat && BuildingCatalog.FactoryKind(site.Type)==BuildingCatalog.NavalYard?"本局禁止生产舰船":
                            site.PreviousOwner>=0 && GameWorld.ProductionSite(site.Type)?"接管生产线    "+DeckTitle(BuildingCatalog.FactoryKind(site.Type)):
                            site.Hp<site.MaxHp?$"维修预算   ${_world.RepairCost(site)}":GameWorld.IsSuperWeaponStructure(site.Type)?
                            $"充能 {site.SuperWeaponCharge:0%}     {DeckTime(ChargeTime(site))}":"设备状态    "+(_hadPower?"正常":"备用电源");
                        g.Text(hint,x+14,y+118,12,AvPale,max:w-24);
                    }
                    Action(_world.IsRepairing(site)?"停修":"维修","fix",site,_world.IsRepairing(site));
                    Action("出售","sale",site);
                    if(GameWorld.ProductionSite(site.Type)&&AvRules.FactoryPause)
                        Action(site.FactoryHeld?"恢复":"停产","line",site,site.FactoryHeld);
                }
            }
            else if(!transport&&first!=null)
            {
                g.Text(mixed?$"{_avTypes.Count} 种单位":total==1?GradeProgress(first):CrewGrade(first),x+14,y+44,13,AvPale,max:124);
                g.Text($"击杀   {kills}",x+144,y+44,13,AvPale);
                g.Text($"耐久   {hp/Math.Max(1,max):0%}",x+w-14,y+44,13,AvPale,1,1);
                float health=hp/Math.Max(1,max);
                var color=UnitBarStyle.Active.Tactical ? UnitBarStyle.Active.Color(health) : hp<max*.4f ? Amber : Online;
                Meter(g,x+14,y+67,w-28,health,color,4);
                Area(g,x+8,y+60,w-16,20,"injured");
                if(mixed)
                {
                    int pages=(_avTypes.Count+2)/3;
                    _avTypePage%=pages;
                    for(int i=0;i<3&&i+_avTypePage*3<_avTypes.Count;i++)
                    {
                        var pair=_avTypes[i+_avTypePage*3];
                        AvButton(g,x+12+i*88,y+79,87,31,DeckTitle(pair.Type)+" "+pair.Count,"type",data:pair.Type,font:11);
                    }
                    if(pages>1)AvButton(g,x+279,y+79,32,31,"›","typeNext");
                }
                if(field)AvAbility(g,x+13,y+79,w-26,first,ability);
                float v=y+h-83;
                var gauge=AmmoGauge.For(first,first.WeaponKind,UnitBarStyle.Active.Payload);
                g.Box(x+13,v,w-26,29,AvRim,.13f);
                if (total>1)
                {
                    float room=_avReadout.Returning>0 ? w-165 : w-112;
                    g.Text(_avReadout.Summary(),x+20,v+6,12,AvPale,max:room);
                    if (_avReadout.Returning>0)
                        AvButton(g,x+w-139,v,63,29,"返航 "+_avReadout.Returning,"home",ink:Online,flat:true);
                    AvButton(g,x+w-76,v,63,29,"伤员 "+_avReadout.Injured,"injured",flat:true);
                }
                else if (gauge.Visible)
                {
                    string kind=first.AntiSubOnly ? "反潜" : first.WeaponKind==AircraftWeaponKind.Air ? "对空" : "对地";
                    g.Text(kind,x+21,v+6,12,AvPale);
                    int left=(int)MathF.Round((x+59)*g.S);
                    int scale=UnitBarStyle.Active.Tactical && g.S>=.85f ? 2 : 1;
                    int topLine=(int)MathF.Round((v+14.5f)*g.S)-UnitBadgeArt.Size*scale/2;
                    DrawAmmoLine(gauge,left,topLine,(int)MathF.Round(158*g.S),scale);
                }
                else
                {
                    string state=!mixed && _world.MultiEngineer && first.Type==ProductCatalog.EngineerType ?
                        $"占领需 {_world.CaptureTeamSize} 人同时到位" :
                        !mixed && !_world.AllowStolenTech && first.IsInfiltrator ? "本局禁止窃取科技" :
                        first.ReloadLeft>.05f ? $"武器装填   {first.ReloadLeft:0.0}s" :
                        first.AttackDamage>0 ? "武器就绪" : "指令待命";
                    g.Text(state,x+21,v+6,12,AvPale,max:200);
                }
                if (total==1)
                {
                    if(_avReadout.Returning>0)AvButton(g,x+w-90,v,77,29,"返航","home",ink:Online,flat:true);
                    else AvButton(g,x+w-101,v,88,29,"筛选伤员","injured",flat:true);
                    if(first.ReloadLeft>0)Meter(g,x+14,v+28,w-28,1-first.ReloadLeft/Math.Max(.01f,first.AttackCooldown),AvBlue,2);
                }
            }
            if(transport && first!=null && first.CargoCapacity>0 && AvRules.AllowBoarding)
                Action("登载","board",first,_avPickHost==first&&!_avStrike);
            foreach(var c in _skillCells)
            {
                var cmd=c.Button.Command;
                if(cmd is SkillCommand.Produce or SkillCommand.Nothing or SkillCommand.Repair or SkillCommand.Sell)continue;
                if(site?.IsUnderConstruction==true)continue;
                Action(c.Label,"action",c.Button,c.Lit||_skillTarget==cmd,c.Reason==null?Snow:AvRim);
            }
            if(first!=null)Action("警戒","guard");
            if(transport)Action("取消选择","clear");
            int perPage=_avActions.Count>4?4:Math.Max(1,_avActions.Count);
            int last=(_avActions.Count+perPage-1)/perPage;
            _avCmdPage%=Math.Max(1,last);
            float offset=transport?y+5:y+h-45,step=(w-22-(last>1?32:0))/perPage;
            for(int i=0;i<perPage&&i+_avCmdPage*perPage<_avActions.Count;i++)
            {
                var a=_avActions[i+_avCmdPage*perPage];
                AvButton(g,x+11+i*step,offset,step-2,34,a.Title,a.Action,data:a.Subject,lit:a.Lit,ink:a.Color);
            }
            if(last>1)AvButton(g,x+w-42,offset,31,34,"›","next");
            if(transport && first is {} host)
            {
                var d=DockedDetailLayout(host);
                if(!d.BesideCommands)top=d.Y*d.Scale/g.S;
                if(field&&first!=null)
                {
                    top-=38;
                    Glass(g,x,top,w,36);
                    AvAbility(g,x+9,top+3,304,first,ability);
                }
            }
            x=16;
            g=normal;
        }
        if(_avChat.Count>0 && _deckPage!=RadioPage)
        {
            var msg=_avChat[0];
            float fade=MessageReveal(ref _radioSlide,_avRadioAt);
            x-=_radioSlide.Offset(14,g.S);
            if(fade>0)
            {
                g.Box(x,top-39,310,29,Night,.83f*fade);
                g.Text("通讯   "+msg.From+"   "+msg.Body,x+10,top-33,12,AvPale,fade,max:290);
                if(!_radioSlide.Retracting)Area(g,x,top-39,310,29,"page",RadioPage);
            }
        }
    }
}
#endif
