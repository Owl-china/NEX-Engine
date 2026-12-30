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
    private static AvionicsRules AvRules => Bindings.Avionics(AvionicsRules.Active);
    private bool FlightUI => DeckOn && CommandSettings.Avionics && AvRules.Enabled;
    private bool DeckMotion => FlightUI ? _avMotion&&!_dxQuiet : CommandSettings.Motion;
    private float AvScale => Math.Clamp(Math.Min(Width/1600f,Height/900f),.66f,2.5f);
    private float AvRailScale => Math.Clamp(_avSize==0 ? CommandSettings.AvionicsSize(AvScale) : .75f+.25f*_avSize,
        Math.Min(1,AvScale), Math.Max(.75f,Math.Min(Width/880f,Height/598f)));
    private const int RadarPage=5, RadioPage=6, MarkPage=7, WeaponPage=8, MenuPage=9, SalePage=10;
    private readonly record struct AvHit(float X,float Y,float W,float H,string Id,int N,object? Data);
    private readonly record struct AvPin(float X,float Y,int Kind,float Until);
    private readonly List<AvHit> _avHits=new(96);
    private readonly List<AvPin> _avPins=new();
    private readonly List<(float Time,string From,string Body)> _avChat=new();
    private readonly List<(Structure? Site,ConsoleOrder Order)> _avWork=new();
    private static readonly string[] PinNames={"进攻","防守","集结"};
    private static readonly string[] QuickRadio={"请求支援","在标记处集结","准备进攻","守住基地"};
    private bool _avHidden,_avPaused,_avMotion,_avPinLabels,_avJammed,_avWeatherFold,_avManual,_avBrief,_avPan,_avMapDrag;
    private int _avSize,_avKind=-1,_avFilter,_avTaskFilter,_avCmdPage,_avTypePage,_avScroll,_avMax,_avTeamPage;
    private float _avPanX,_avPanY,_avToastAt=-20,_avRadioAt=-20;
    private string _avDraft="",_avToast="";
    private Structure? _avSale;
    private bool _saleWasSite;
    private int _saleValue;
    private Unit? _avFirst;
    private Unit? _avPickHost;
    private bool _avStrike;
    private static string FieldName(FieldAbility a)=>a switch
    {
        FieldAbility.Repair=>"应急抢修",FieldAbility.Pulse=>"侦察脉冲",
        FieldAbility.Strike=>"精确打击",FieldAbility.Unload=>"快速卸载",_=>""
    };
    private void UseAbility(Unit leader,IDamageable? target=null)
    {
        int done=0;
        var ability=_world.AbilityFor(leader);
        foreach(var u in OwnSelectedUnits())
            if(u.Type==leader.Type && _world.AbilityFor(u)==ability && _world.UseFieldAbility(u,target))done++;
        if(done>0)DeckReport(FieldName(ability)+" · "+done,leader.X,leader.Y);
        else Notice(ability switch
        {
            FieldAbility.Repair=>"无需维修或技能冷却中",FieldAbility.Unload=>"请检查乘员及卸载状态",
            FieldAbility.Strike=>"请检查目标、挂载和剩余弹药",_=>"技能尚未就绪"
        });
    }

    private Structure? _avBase;
    private HudSlide _commandSlide,_weatherSlide,_productionSlide,_reportSlide,_radioSlide;
    private (float Hp,float Max,int Kills,int Count,bool Transport) _avStats;
    private float MessageReveal(ref HudSlide slide,float at) =>
        slide.Notice(_elapsed,at+AvRules.NoticeMs*.001f,AvRules.NoticeMs,AvRules.NoticeSlideMs,DeckMotion);
    private bool AvTactical=>_avPinLabels || AvRules.TacticalKeys && AvRules.KeyHold>0 && Input.IsKeyDown(AvRules.KeyHold);

    private void ResetAvionics()
    {
        _avHits.Clear();_avPins.Clear();_avChat.Clear();_avWork.Clear();_avAvailable.Clear();_avUnlock.Clear();
        _avHidden=_avPaused=_avPinLabels=_avJammed=_avWeatherFold=_avManual=_avBrief=_avPan=_avMapDrag=false;
        _avFilter=_avTaskFilter=_avCmdPage=_avTypePage=_avScroll=_avMax=_avTeamPage=0;
        _avKind=-1;_avToastAt=_avRadioAt=-20;_avToast=_avDraft="";
        _avPickHost=null;_avGridClick=-1;
        _avSale=_avBase=null;_avFirst=null;
        _commandSlide=_productionSlide=_weatherSlide=_reportSlide=_radioSlide=default;
        _weatherSlide.Update(true,_elapsed,0,false);
        _avActions.Clear();_avTypes.Clear();_avStats=default;
        ResetScope();
        ResetAlliedSignal();
        _powerMeter=new();
        _avMotion=CommandSettings.Motion;
        Input.BattleTextEnabled=FlightUI;
        _avTierLocked=false;
        ResetDrawer();
        if(!FlightUI)return;
        _world.Avionics=AvRules;
        StartDrawer();
        _world.CombatLoss+=AvLoss;
        // A direct volcano launch already frames the mountain beside the
        // controls. Only set the initial state here, never on a camera change.
        if(_weatherLab)_labHidden=!(HasRanges && _climate?.ShowPanel(_launchMode,_mapOrdinal,_rangeIndex)==true);
    }

    private void AvLoss(string type,float x,float y)
    {
        if(HasDrawer&&_dxCatalog.Values.Any(e=>e.Item.FactoryType==type))_dxDim=_elapsed;
        DeckReport("损失 · "+DeckTitle(type),x,y);
    }
    private void AvEvent(string text)
    {
        _avToast=text;_avToastAt=_elapsed;
        if(text.Contains("遭到")||text.Contains("损失")||text.Contains("上线")) Radio("系统",text);
    }

    // Register the drawn rectangles in painter order. The frontmost layer receives the press.
    private void Area(OpsCanvas g,float x,float y,float w,float h,string id="",int n=0,object? data=null)
    {
        if(!g.Passive)_avHits.Add(new(x*g.S,y*g.S,w*g.S,h*g.S,id,n,data));
    }
    private AvHit? AvPick()
    {
        for(int i=_avHits.Count-1;i>=0;i--)
        {
            var a=_avHits[i];
            if(Input.MouseX>=a.X&&Input.MouseX<a.X+a.W&&Input.MouseY>=a.Y&&Input.MouseY<a.Y+a.H)return a;
        }
        return null;
    }

    private float _avGridAt,_avGridClick=-1;
    private void UpdateAvionics()
    {
        if(HasDrawer)UpdateDrawer();
        if(_avGridClick>=0 && _elapsed-_avGridClick>DeckRules.DoubleMs*.001f)
        {
            if(HasDrawer){_avGridClick=-1;DrawerOpen(4);}
            else
            {
                _world.BlackoutDrill=!_world.BlackoutDrill;
                _avGridClick=-1;
                Notice(_world.BlackoutDrill?"停电演练   再次短按电力条恢复":"已结束停电演练");
            }
        }
        for(int i=_avPins.Count-1;i>=0;i--)if(_avPins[i].Until<_world.MatchSeconds)_avPins.RemoveAt(i);
        if(_avPan)
        {
            _cameraX+=_avPanX-Input.MouseX;_cameraY+=_avPanY-Input.MouseY;
            _avPanX=Input.MouseX;_avPanY=Input.MouseY;
        }
        if(Tactical)ScopeMotion();
        if(_avMapDrag && Input.LeftDown && AvPick() is {Id:"map"} a) AvMapFocus(a);
        if(_deckPage==SalePage && (_avSale==null||!Owned(_avSale)))_deckPage=0;
        if(_avPickHost is {} host && (_skillTarget!=null||_superWeaponTargeting!=null||BuildType!=null||CursorModeActive||!EligibleForKey(host) || !_world.IsSelected(host)))_avPickHost=null;
    }

    private bool AvWheel(float steps)
    {
        if(AvPick()==null)return false;
        if(_deckPage==DrawerPage){_dxOffset=Math.Clamp(_dxOffset-Math.Sign(steps),0,_dxMax);return true;}
        if(_deckPage is LogPage or OrderPage or RadioPage)
            _avScroll=Math.Clamp(_avScroll-Math.Sign(steps),0,_avMax);
        return true;
    }
    private bool Owned(Structure s)=>!s.IsDead&&!s.IsPacking&&s.Owner==PlayerOwner&&_world.GetStructure(s.Id)==s;
    private void AvOpen(int page)
    {
        if (page==WeaponPage && !_world.AllowSuperWeapons) { Notice(SuperWeaponsDisabled); return; }
        OpenDeckPage(page);_avScroll=0;_avKind=-1;
        if(_deckPage!=SalePage)_avSale=null;
    }
    private void AvCancel()
    {
        _dxPress=PressKind.None;_dxSite=null;
        AvOpen(0);CancelDeckHold();_repairMode=_sellMode=false;_skillTarget=null;
        _avPickHost=null;
        _superWeaponTargeting=null;BuildType=null;_avMapDrag=_avPan=false;
    }
    private void RequestSale(Structure s)
    {
        if(!Owned(s))return;
        if(!_world.CanSell(s)){Notice(s.IsInvulnerable?"受保护设施无法出售":"当前设施无法出售或撤销");return;}
        if(s.IsUnderConstruction && (!AvRules.AllowWithdraw || s.CommissionCost<0)){Notice("当前工地不可撤销");return;}
        _saleWasSite=s.IsUnderConstruction;
        _saleValue=_world.SellRefund(s);
        _avSale=s;_deckPage=SalePage;
        if(!AvRules.ConfirmSale) ConfirmSale();
    }
    private void ConfirmSale()
    {
        if(_avSale is {} s && Owned(s) && _world.CanSell(s))
        {
            bool work=s.IsUnderConstruction;
            int value=_world.SellRefund(s);
            if(work!=_saleWasSite||value!=_saleValue)
            {
                _saleWasSite=work;_saleValue=value;
                Notice($"报价已变更为 ${value:N0}，请重新确认");
                return;
            }
            if(work?_world.WithdrawSite(s):_world.Sell(s))
            {
                PlayAt("SellBuilding",s.CenterX,s.CenterY,.8f);
                DeckReport(DeckTitle(s.Type)+(work?" · 已撤销施工":" · 已出售"),s.CenterX,s.CenterY);
                RefreshChoices();RefreshConsoleOrders();
            }
        }
        AvCancel();
    }

    private void Radio(string from,string body)
    {
        if(string.IsNullOrWhiteSpace(body))return;
        if(_avChat.Count>=AvRules.MessageRows)_avChat.RemoveAt(_avChat.Count-1);
        _avChat.Insert(0,(_world.MatchSeconds,from,body.Trim()));
        _avRadioAt=_elapsed;_avScroll=0;
    }
    private void AvSend()
    {
        Radio("我方",_avDraft);_avDraft="";AvOpen(0);
    }
    private void FoldWeather()
    {
        _avWeatherFold=!_avWeatherFold;
        if(_weatherLab&&!_labHidden) ToggleLabPanel();
        if(_deckPage==SkyPage)AvOpen(0);
    }
    private void ArmWeapon(string type)
    {
        if (!_world.AllowSuperWeapons) { Notice(SuperWeaponsDisabled); return; }
        var source=WeaponFor(type);
        if(source==null||!source.IsSuperWeaponReady||!_world.HasPower(PlayerOwner))
        { Notice(source==null?"尚未部署超级武器":!_world.HasPower(PlayerOwner)?"供电不足":"超级武器正在充能");return; }
        bool armed=_superWeaponTargeting==source;
        AvCancel();
        if(armed)return;
        _superWeaponTargeting=source;
        Notice(type==BuildingCatalog.WeatherControl?"点选风暴中心  ·  右键取消":"选择地面部队，再指定落点  ·  右键取消");
    }
    private void Jam()
    {
        if(!AvRules.AllowJam)return;
        _avJammed=!_avJammed;_avMapDrag=false;_minimapDragging=false;
        if(!_avJammed)_restartAt=_elapsed;
        if(UseAlliedSignal)SampleAlliedSignal(0);
    }
    private void AvMapFocus(AvHit a)
    {
        if(!_scopeReady)return;
        if(_avJammed)return;
        var q=ScopeWorld(a);
        FocusHotkey(q.X,q.Y);
    }

    private bool AvKey(int key)
    {
        var c=AvRules;
        if(_avHidden)
        {
            if(key==Key.Escape || key==c.KeyHide)_avHidden=false;
            return true;
        }
        if(_deckPage==RadioPage)
        {
            if(key==Key.Escape)AvOpen(0);
            else if(key==13||key==c.KeyComms)AvSend();
            else if((key&255)==8 && _avDraft.Length>0)
                _avDraft=_avDraft[..^(_avDraft.Length>=2 && char.IsSurrogatePair(_avDraft,_avDraft.Length-2)?2:1)];
            return true;
        }
        if(key==Key.Escape&&(_avPickHost!=null||_deckPage!=0||_avKind>=0||_superWeaponTargeting!=null||_skillTarget!=null||BuildType!=null||_sellMode||_repairMode))
        {AvCancel();return true;}
        if(_deckPage==SalePage)return true;
        if(key==Key.Escape && _avPaused){_avPaused=false;return true;}
        if(!c.TacticalKeys||key==0)return false;
        if(key==c.KeyMenu)AvOpen(MenuPage);
        else if(key==c.KeyHide){AvCancel();_avHidden=true;}
        else if(key==c.KeyPause)_avPaused=!_avPaused;
        else if(key==c.KeyRadar)AvOpen(RadarPage);
        else if(key==c.KeyJam)Jam();
        else if(key==c.KeyWeather)FoldWeather();
        else if(key==c.KeyOverlay)_avPinLabels=!_avPinLabels;
        else if(key==c.KeyMark)AvOpen(MarkPage);
        else if(key==c.KeyComms)AvOpen(RadioPage);
        else if(key==c.KeyQueue)AvOpen(OrderPage);
        else if(key==c.KeyWeapon)AvOpen(WeaponPage);
        else if(key==c.KeyStorm)ArmWeapon(BuildingCatalog.WeatherControl);
        else if(key==c.KeyChrono)ArmWeapon(BuildingCatalog.Chronosphere);
        else return false;
        return true;
    }

    private bool AvInput(BattleButton b)
    {
        if(Tactical&&ScopeGesture(b))return true;
        if(HasDrawer&&DrawerInput(b))return true;
        if(b==BattleButton.Cancel){_avMapDrag=_avPan=false;_avPickHost=null;_avKind=-1;return false;}
        if(b==BattleButton.Text)
        {
            if(_deckPage==RadioPage && Input.EventKey is >=32 and <=65535 && _avDraft.Length<AvRules.MessageLimit)
            {
                char ch=(char)Input.EventKey;
                if(!char.IsControl(ch)&&(!char.IsHighSurrogate(ch)||_avDraft.Length+1<AvRules.MessageLimit))_avDraft+=ch;
            }
            return true;
        }
        if(b==BattleButton.MiddleUp){_avPan=false;return true;}
        if(SkillModal)return false;
        if(b==BattleButton.Hotkey)return AvKey(Input.EventChord);
        if(_avHidden)return true;
        if(_deckPage==RadioPage && b==BattleButton.Stop)return true;
        if(b==BattleButton.KeyRelease)return false;
        var hit=AvPick();
        if(b==BattleButton.RightDown)
        {
            if(_avPickHost!=null||_avKind>=0||_deckPage!=0){AvCancel();return true;}
            if(hit is {Id:"pin"} pin && pin.N<_avPins.Count){_avPins.RemoveAt(pin.N);return true;}
            if(hit!=null && !CursorModeActive && BuildType==null && _superWeaponTargeting==null)return true;
        }
        if(b==BattleButton.MiddleDown)
        {
            if(hit?.Data is ConsoleOrder j){FocusOrder(j);return true;}
            if(!IsPointerOverInterface()){_avPan=true;_following=null;_avPanX=Input.MouseX;_avPanY=Input.MouseY;return true;}
        }
        if(b==BattleButton.LeftUp)
        {
            _avMapDrag=false;
            if(_dragBill is {} from)
            {
                _dragBill=null;
                if(hit?.Data is ConsoleOrder to && DeckRules.QueueDrag)
                {
                    if(from==to.Bill)from.Held=!from.Held;
                    else if(!_world.MoveConsoleOrder(PlayerOwner,from,to.Bill))Notice("只能在同一生产线内调整顺序");
                    RefreshConsoleOrders();
                }
                return true;
            }
        }
        if(b!=BattleButton.LeftDown)return false;
        if(_deckPage==SalePage && hit?.Id is not ("confirm" or "close"))return true;
        if(hit is {} a){AvClick(a);return true;}
        if(_deckPage==RadioPage){AvOpen(0);return true;}
        if(_avPickHost is {} host && !IsPointerOverInterface())
        {
            var hitUnit=PickUnitAtScreen(Input.MouseX,Input.MouseY);
            if(_avStrike)
            {
                IDamageable? target=hitUnit;
                target??=PickStructureAtScreen(Input.MouseX,Input.MouseY);
                UseAbility(host,target);
            }
            else if(hitUnit!=null && EligibleForKey(hitUnit)&&host.CanCarry(hitUnit))
            {
                _world.OrderLoad(new[]{hitUnit},host);
                if(hitUnit.BoardingTransport!=host)Notice("当前无法登载");
            }
            else {Notice("请选择可搭乘的己方单位");return true;}
            _avPickHost=null;
            return true;
        }
        if(_avKind>=0&&Input.MouseX<SidebarLeft&&!OnLabControls)
        {
            var q=SurfacePointAt(Input.MouseX,Input.MouseY);
            if(_world.IsInside(q.X,q.Y))
            {
                if(_avPins.Count>=AvRules.MarkerLimit)_avPins.RemoveAt(0);
                _avPins.Add(new(q.X,q.Y,_avKind,_world.MatchSeconds+AvRules.MarkerMs*.001f));
                DeckReport("战术标记 · "+PinNames[_avKind],q.X,q.Y);_avKind=-1;
            }
            return true;
        }
        if(Input.MouseX>=SidebarLeft)_avPickHost=null;
        return false;
    }

    private void AvClick(AvHit a)
    {
        if(a.Data is ConsoleOrder {ForPlacement:true} building){BuildingWorkClick(a.Id,building);return;}
        if(a.Id=="scope"){ScopeAction(a);return;}
        if(a.Id.StartsWith("dx",StringComparison.Ordinal)){DrawerAction(a);return;}
        int n=a.N;
        if(a.Data is Structure s)
        {
            if(!Owned(s))return;
            switch(a.Id)
            {
                case "site":_world.SelectStructure(s);FocusHotkey(s.CenterX,s.CenterY);AvOpen(0);return;
                case "siteHold":_world.ToggleSite(s);return;
                case "line":_world.ToggleLine(s);return;
                case "sale":RequestSale(s);return;
                case "fix":
                    if(!_world.IsRepairing(s)&&(s.IsUnderConstruction||s.Hp>=s.MaxHp))Notice("当前无需维修");
                    _world.ToggleRepair(s);
                    return;
                case "upgrade":
                    if(_world.UpgradeFactory(s))DeckReport("战车工厂 · 开始升级",s.CenterX,s.CenterY);
                    else Notice(!_world.HasPower(PlayerOwner)?"供电不足":"检查资金及工厂状态");
                    return;
            }
        }
        switch(a.Id)
        {
            case "page":AvOpen(n);break;
            case "close":if(_deckPage==SalePage)AvCancel();else AvOpen(0);break;
            case "confirm":ConfirmSale();break;
            case "overlay":_avPinLabels=!_avPinLabels;break;
            case "fold":FoldWeather();break;
            case "more":_avBrief=!_avBrief;break;
            case "radar":Jam();break;
            case "map":
                if(Tactical)
                {
                    if(_scopeReady&&!_avJammed)
                    {
                        _scopeGrab=a;_scopeStart=_scopeView;_scopeMoving=false;
                        _scopePressX=Input.MouseX;_scopePressY=Input.MouseY;
                    }
                    break;
                }
                if(HasDrawer&&Dx.RadarLayers&&!_avJammed&&_scopeReady)
                {
                    var q=_radar.World((Input.MouseX-a.X)*_radar.Width/a.W,(Input.MouseY-a.Y)*_radar.Height/a.H);
                    if(DrawerFactoryAt(q.X,q.Y))break;
                }
                _avMapDrag=true;AvMapFocus(a);break;
            case "pause":_avPaused=!_avPaused;break;
            case "size":_avSize=n;RefreshChoices();break;
            case "motion":_avMotion=!_avMotion;break;
            case "hide":AvCancel();_avHidden=true;break;
            case "options":AvCancel();_optionsOpen=true;break;
            case "marker":AvCancel();_avKind=n;break;
            case "filter":_avFilter=n;_avScroll=0;break;
            case "workFilter":_avTaskFilter=n;_avScroll=0;break;
            case "scroll":_avScroll=Math.Clamp(_avScroll+n,0,_avMax);break;
            case "arrow":Scroll(n);break;
            case "rail":
                _firstRow[Tab]=Math.Clamp((int)Math.Round((Input.MouseY-a.Y)/a.H*(MaxScroll+SidebarCameoRows)-SidebarCameoRows*.5f),0,MaxScroll);
                break;
            case "send":AvSend();break;
            case "quick":Radio("我方",QuickRadio[n]);break;
            case "focus" when a.Data is ValueTuple<float,float> pt:
                FocusHotkey(pt.Item1,pt.Item2);
                if(OnDouble(500+n))AvOpen(0);
                break;
            case "bill" when a.Data is ConsoleOrder order:
                if(DeckRules.QueueDrag)_dragBill=order.Bill;
                else FocusOrder(order);
                break;
            case "remove" when a.Data is ConsoleOrder job:
                _world.WithdrawOrder(job.Bill);RefreshConsoleOrders();break;
            case "locate" when a.Data is ConsoleOrder row:
                FocusOrder(row);
                if(HasDrawer&&Dx.Track&&Input.IsKeyDown(Key.Shift))
                {
                    row.Bill.Watched=!row.Bill.Watched;
                    Notice(row.Bill.Watched?"已预约出厂跟拍":"已取消跟拍");
                }
                break;
            case "weapon":ArmWeapon(n==0?BuildingCatalog.WeatherControl:BuildingCatalog.Chronosphere);break;
            case "sky":
                _avManual=n>=0;
                if(_avManual)
                {
                    var weather=WeatherLabButtons[n];
                    if(!WeatherEvents.Schedule.Permits(ViewedRegion?.Climate??WeatherClimate.Temperate,weather.Type))
                    {
                        _avManual=_world.Climates?.Manual==true;
                        Notice("此地形或当前配置不允许该天气");break;
                    }
                    _world.SetWeather(weather.Type,weather.Intensity);
                    _world.SnapWeather();
                }
                break;
            case "lab":AvOpen(0);ToggleLabPanel();break;
            case "group":
                TeamCommand((Input.IsKeyDown(Key.Control)?"TeamCreate_":Input.IsKeyDown(Key.Shift)?"TeamAddSelect_":"TeamSelect_")+n,n);
                break;
            case "teams":_avTeamPage=1-_avTeamPage;break;
            case "clear":_world.ClearSelection();AvCancel();break;
            case "injured":
                var hurt=OwnSelectedUnits().Where(IsInjured).ToList();
                if(hurt.Count!=0)_world.SelectMany(hurt);else Notice("当前没有重伤单位");
                break;
            case "type" when a.Data is string id:
                var team=OwnSelectedUnits().Where(u=>u.Type==id).ToList();
                if(team.Count!=0)_world.SelectMany(team);
                break;
            case "typeNext":_avTypePage++;break;
            case "next":_avCmdPage++;break;
            case "board" or "ability" when a.Data is Unit leader && EligibleForKey(leader):
                AvCancel();
                _avStrike=a.Id=="ability";
                if(_avStrike && _world.AbilityFor(leader)!=FieldAbility.Strike)UseAbility(leader);
                else
                {
                    _avPickHost=leader;
                    Notice(_avStrike?"选择可见敌军目标   ·   右键取消":"选择登载人员   ·   右键取消");
                }
                break;
            case "guard":foreach(var u in OwnSelectedUnits())_world.OrderGuard(u,null,Bindings.EscortCells);break;
            case "home":
                foreach(var plane in OwnSelectedUnits().Where(u=>u.IsAircraft))
                {
                    if(plane.HomeCarrierId is int k && _world.GetUnit(k) is {} carrier && carrier.Owner==PlayerOwner)
                        _world.OrderAircraftReturn(new[]{plane},carrier);
                    else if(_world.Structures.Where(d=>Owned(d)&&!d.IsUnderConstruction&&d.Type==BuildingCatalog.Airfield)
                        .MinBy(d=>d.Id==plane.HomeAirfieldId?-1:Math.Abs(d.CenterX-plane.X)+Math.Abs(d.CenterY-plane.Y)) is {} air)
                        _world.OrderAircraftReturn(new[]{plane},air);
                    else Notice("无可用的返航基地");
                }
                break;
            case "action" when a.Data is SkillButton button:
                UpdateSkillPanel();
                foreach(var cell in _skillCells) if(cell.Button==button)
                {
                    if(cell.Reason!=null)Notice(cell.Reason);
                    else ActivateSkill(cell);
                    break;
                }
                break;
            case "drill" when AvRules.AllowDrill:_world.BlackoutDrill=!_world.BlackoutDrill;break;
        }
    }

}
#endif
