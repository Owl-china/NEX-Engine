#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;
using static Nex.App.OpsCanvas;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private bool _boardingView;
    private Unit? _markedPassenger, _pressedPassenger;
    private int _pressedIndex=-1;
    private float _downX,_downY;
    private static readonly string[] OrderButtons=["置顶","置底","倒序","还原"];

    private void CancelPassengerGesture()
    {
        _markedPassenger=_pressedPassenger=null;
        _pressedIndex=-1;
    }

    private void SyncCargoPage(Unit? host)
    {
        if (_detailHost==host) return;
        _cargoPage=0;
        _boardingView=false;
        _detailHost=host;
        CancelPassengerGesture();
    }

    private readonly record struct Manifest(Unit Host,IReadOnlyList<Unit> Waiting,bool Boarding)
    {
        internal int Count => Boarding ? Waiting.Count : Host.Cargo.Count;
        internal Unit At(int index) => Boarding ? Waiting[index] : Host.PassengerAtExit(index);
        internal int IndexOf(Unit? unit)
        {
            if (unit!=null)
                for (int i=0;i<Count;i++)
                    if (At(i)==unit) return i;
            return -1;
        }
    }

    private Manifest ActiveManifest(Unit host,UnitDetailLayout d)
    {
        var waiting=UnitDetailStyle.Active.AllowOrdering ? _world.BoardingQueueOf(host) : Array.Empty<Unit>();
        if (_boardingView && waiting.Count==0)
        {
            _boardingView=false;
            _cargoPage=0;
            CancelPassengerGesture();
        }
        var view=new Manifest(host,waiting,_boardingView);
        if (_markedPassenger!=null && view.IndexOf(_markedPassenger)<0) _markedPassenger=null;
        if (_pressedPassenger!=null && view.IndexOf(_pressedPassenger)!=_pressedIndex) CancelPassengerGesture();
        _cargoPage=d.Page(_cargoPage,view.Count);
        return view;
    }

    private int PassengerUnderMouse(UnitDetailLayout d,int count)
    {
        float dx=Input.MouseX/d.Scale-d.X-UnitDetailLayout.Body,dy=Input.MouseY/d.Scale-d.Y;
        if (dx<0 || dx>=d.Columns*UnitDetailLayout.Pitch || dy<34 || dy>=134) return -1;
        int index=_cargoPage*d.Columns+(int)(dx/UnitDetailLayout.Pitch);
        return index<count ? index : -1;
    }

    private static float QueueButtonX(UnitDetailLayout d) => d.X+Math.Min(392,d.W-145);
    private bool DraggingPassenger => _pressedPassenger!=null &&
        Math.Max(Math.Abs(Input.MouseX-_downX),Math.Abs(Input.MouseY-_downY))>=4;

    private void MoveInManifest(Manifest view,Unit p,int index,UnitDetailLayout d)
    {
        if (_world.MovePassenger(view.Host,p,index,view.Boarding)) _cargoPage=index/d.Columns;
        CancelPassengerGesture();
    }

    private bool ClickUnitDetails()
    {
        if (DetailHost is not {} host) return false;
        var d=DetailLayout(host);
        if (!d.Contains(Input.MouseX,Input.MouseY)) return false;
        SyncCargoPage(host);
        _lastPanelClickUnit=null;
        if (SkillModal || host.Type==ProductCatalog.HarvesterType) return true;
        var m=ActiveManifest(host,d);
        float x=Input.MouseX/d.Scale,y=Input.MouseY/d.Scale;
        if (m.Waiting.Count>0 && Math.Abs(x-QueueButtonX(d))<36 && y>=d.Y+3 && y<d.Y+30)
        {
            _boardingView=!_boardingView;
            _cargoPage=0;
            CancelPassengerGesture();
            return true;
        }
        int step=d.PageButton(x,y);
        if (step!=0 && d.Pages(m.Count)>1)
        {
            _cargoPage=d.Page(_cargoPage+step,m.Count);
            return true;
        }
        if(DeckOn && DeckRules.PassengerExit && !m.Boarding && Input.IsKeyDown(DeckRules.PassengerKey)
            && PassengerUnderMouse(d,m.Count) is int rider && rider>=0)
        {
            CancelPassengerGesture();
            if(_skills.CanExecute(host,PlayerOwner,SkillCommand.Unload) && _world.OrderSingleExit(PlayerOwner,host,m.At(rider)))
                Notice("已指定单人卸载");
            else Notice("当前位置无法卸载");
            return true;
        }
        if (!UnitDetailStyle.Active.AllowOrdering || m.Count<2) return true;
        if (y>=d.Y+166 && y<d.Y+194 && x>=d.X+8 && x<d.X+8+48*OrderButtons.Length)
        {
            int button=(int)((x-d.X-8)/48);
            if (button<2)
            {
                if (_markedPassenger is {} target)
                    MoveInManifest(m,target,button==0 ? 0 : m.Count-1,d);
                return true;
            }
            if (button==2) _world.ReversePassengerOrder(host,m.Boarding);
            else _world.ResetPassengerOrder(host,m.Boarding);
            _cargoPage=0;
            CancelPassengerGesture();
            return true;
        }
        int index=PassengerUnderMouse(d,m.Count);
        if (index<0) { CancelPassengerGesture(); return true; }
        var p=m.At(index);
        if (Input.IsKeyDown(Key.Shift)) MoveInManifest(m,p,0,d);
        else if (Input.IsKeyDown(Key.Control)) MoveInManifest(m,p,m.Count-1,d);
        else
        {
            _pressedPassenger=p;
            _pressedIndex=index;
            _downX=Input.MouseX;
            _downY=Input.MouseY;
        }
        return true;
    }

    // 左键抬起才提交，鼠标离开名单、换选、途中有人上下车都不能误移动另一人。
    private void FinishPassengerGesture()
    {
        if (_pressedPassenger==null) return;
        if (DetailHost is not {} host || host!=_detailHost || SkillModal || !UnitDetailStyle.Active.AllowOrdering)
        {
            CancelPassengerGesture();
            return;
        }
        var d=DetailLayout(host);
        var m=ActiveManifest(host,d);
        if (_pressedPassenger is not {} source) return;
        int target=PassengerUnderMouse(d,m.Count);
        bool drag=DraggingPassenger;
        _pressedPassenger=null;
        _pressedIndex=-1;
        if (target<0) { CancelPassengerGesture(); return; }
        if (drag) MoveInManifest(m,source,target,d);
        else if (_markedPassenger is {} previous) MoveInManifest(m,previous,target,d);
        else _markedPassenger=source;
    }

    private void DrawOrderTools(OpsCanvas g,UnitDetailLayout d,Manifest m)
    {
        if (!UnitDetailStyle.Active.AllowOrdering) return;
        float x=d.X,y=d.Y+166;
        int selected=m.IndexOf(_markedPassenger);
        for (int i=0;i<OrderButtons.Length;i++)
        {
            float left=x+8+48*i;
            bool active=m.Count>1 && (i>=2 || selected>=0);
            bool hot=active && !_detailSlide.Retracting && g.Hit(left,y,46,27);
            if (g.FineText)
            {
                g.Box(left,y,45,26,hot ? TacticalSymbols.Tint(UnitBadge.Crew) : (byte.MaxValue,byte.MaxValue,byte.MaxValue),
                    hot ? 1 : active ? .105f : .04f);
                if (active && !hot) g.Box(left,y+25,45,1,(100,119,119));
            }
            else g.Box(left,y,45,26,hot ? Ice : Steel,hot ? .9f : .98f);
            g.Text(OrderButtons[i],left+22.5f,y+4,12,hot ? Night : active ? Snow : Mist,active ? 1 : .5f,.5f);
        }
        int target=_detailSlide.Retracting ? -1 : PassengerUnderMouse(d,m.Count);
        string help=m.Count<2 ? "至少两名乘员可调整顺序" :
            selected>=0 ? $"已选 {selected+1:00} · 点目标位置，可翻页" :
            d.W>=480 ? "拖放或先后点两人   Shift 置顶   Ctrl 置底" : "拖放或先后点两人";
        if(DeckOn && DeckRules.PassengerExit && !m.Boarding && target>=0 && !DraggingPassenger)
            help=(DeckRules.PassengerKey==18?"Alt":KeyBindings.Format(DeckRules.PassengerKey))+" + 点击乘员  ·  单独卸载";
        if (DraggingPassenger && _pressedPassenger is {} held)
        {
            help=target<0 ? "松开取消" : $"松开移到第 {target+1} 位";
            if (target>=0)
            {
                float left=d.X+UnitDetailLayout.Body+target%d.Columns*UnitDetailLayout.Pitch;
                g.Box(left,d.Y+34,3,100,Amber);
            }
            float gx=Math.Clamp(g.X-24,0,g.W-48),gy=Math.Clamp(g.Y-36,0,g.H-30);
            g.Box(gx-2,gy-2,52,32,Amber);
            DrawDetailPortrait(g,held,gx,gy,48,28);
        }
        g.Text(help,x+208,y+5,12,selected>=0 || DraggingPassenger ? Amber : Mist,max:d.W-215);
    }
}
#endif
