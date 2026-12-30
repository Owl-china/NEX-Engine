#if NEX_BETA
using System;
using Nex.Core;
using static Nex.App.OpsCanvas;
using static Nex.App.SkillCommand;
using Ink = (byte R,byte G,byte B);

namespace Nex.App;

public sealed partial class Ra2Game
{
    private int SkillGap => _panel.Base?.Spacing ?? 4;
    private int SkillPitch => 72 + SkillGap;
    private int SkillRow => 64 + SkillGap;
    private int SkillExtent => _skillCells.Count == 0 ? 0 :
        Math.Max(_panel.Extent,_skillCells[^1].Slot);
    private float SkillScale => Math.Clamp(Math.Min(Width/1440f,Height/810f),.8f,1.75f);
    private int SkillCols
    {
        get
        {
            int max = Math.Max(1,(int)((SidebarLeft/SkillScale-28+SkillGap)/SkillPitch));
            int rows = Math.Max(1,(int)((Height/SkillScale-65+SkillGap)/SkillRow));
            int cols = _panel.Base?.Columns ?? 0;
            if (cols == 0) cols = SkillExtent switch { 5 or 9 or 10 or > 12 => 5, 6 => 3, _ => 4 };
            return Math.Clamp(Math.Max((SkillExtent+rows-1)/rows,Math.Min(SkillExtent,cols)),Math.Min(2,max),max);
        }
    }
    private float SkillWidth => SkillCols * SkillPitch + 20 - SkillGap;
    private float SkillHeight => ((SkillExtent+SkillCols-1)/SkillCols)*SkillRow + 48 - SkillGap;
    private (float X,float Y) PanelPosition => _panel.Base?.Position(SidebarLeft/SkillScale,
        (Height-_skillLift)/SkillScale,SkillWidth,SkillHeight) ?? (0f,0f);
    private float SkillX => PanelPosition.X;
    private float _skillLift;
    private float SkillY => PanelPosition.Y;
    private bool OverSkillPanel => !FlightUI && _skillCells.Count > 0 && !_observing && !_matchOver && !SkillModal &&
        IsInButton(SkillX*SkillScale,SkillY*SkillScale,(SkillX+SkillWidth)*SkillScale,(SkillY+SkillHeight)*SkillScale);
    private (float X,float Y) SkillOrigin(int i)
    {
        int slot = _skillCells[i].Slot-1;
        return (SkillX+10+(slot%SkillCols)*SkillPitch,SkillY+36+(slot/SkillCols)*SkillRow);
    }

    private int SkillHover()
    {
        if (!OverSkillPanel) return -1;
        float x = Input.MouseX/SkillScale, y = Input.MouseY/SkillScale;
        for (int i=0; i<_skillCells.Count; i++)
        {
            var (u,v) = SkillOrigin(i);
            if (x>=u && y>=v && x<u+72 && y<v+64) return i;
        }
        return -1;
    }

    private bool DrawSkillCursor()
    {
        if (_skillTarget is not {} cmd || _matchOver || SkillModal || IsPointerOverInterface() ||
            (_weatherLab && OverLabToggle)) return false;
        var g = new OpsCanvas(Input,Width,Height,Renderer,SkillScale);
        Ink color = cmd is Attack or Capture or Infiltrate ? Red : Ice;
        g.Ring(g.X,g.Y,12,12,Night,.95f,24);
        g.Ring(g.X,g.Y,11,11,color,1,24);
        g.Dot(g.X,g.Y,2,color);
        for (int i=-1; i<=1; i+=2)
        {
            g.Line(g.X+6*i,g.Y,g.X+16*i,g.Y,color,1,2);
            g.Line(g.X,g.Y+6*i,g.X,g.Y+16*i,color,1,2);
        }
        return true;
    }

    private void DrawSkillPanel()
    {
        UpdateSkillPanel();
        if (_skillCells.Count == 0 || SkillModal) return;
        var g = new OpsCanvas(Input,Width,Height,Renderer,SkillScale);
        Ink accent = _playerFaction == Faction.Soviet ? (Ink)(255,148,88) : Ice;
        float x=SkillX, y=SkillY, w=SkillWidth, h=SkillHeight;
        g.Box(x+3,y+4,w,h,Night,.62f);
        g.Box(x,y,w,h,(59,83,99));
        g.Box(x+1,y+1,w-2,h-2,(7,17,26),.99f);
        g.Box(x+3,y+3,w-6,26,(29,49,63));
        g.Corners(x,y,w,h,accent,9);
        g.Box(x+10,y+10,3,12,accent);
        var s=_skillBuilding;
        var unit=_skillUnits.Count == 1 ? _skillUnits[0] : null;
        string title=s!=null ? Title(new(s.Type,null,null)) : unit!=null ? Title(new(null,null,unit.Type)) :
            $"选中部队  ×{_skillUnits.Count}";
        g.Text(title,x+20,y+6,14,Snow,max:w-90);
        var state = s is { IsPacking:true } ? "打包中" : s is { IsUnderConstruction:true } ? "建造中" :
            _skillTarget != null || _superWeaponTargeting != null ? "选择目标" :
            _repairMode ? "维修模式" : _sellMode ? "出售模式" : s!=null ? "建筑指令" : "单位指令";
        if (_panel.Groups>1) state=Bindings.Label("NexFocus")+" 切换  "+state;
        g.Text(state,x+w-12,y+7,12,accent,1,1);
        if (s!=null || unit!=null)
        {
            float hp = s!=null ? Math.Clamp(s.Hp/s.MaxHp,0,1) : UnitBarStyle.Ratio(unit!);
            Ink color = s==null ? UnitBarStyle.Active.Color(hp) : hp<.3f ? Red : hp<.6f ? Amber : (Ink)(95,219,166);
            g.Box(x+4,y+29,(w-8)*hp,2,color);
        }
        int hover=SkillHover();
        for (int i=0; i<_skillCells.Count; i++)
        {
            var cell=_skillCells[i];
            var b=cell.Button;
            var (u,v)=SkillOrigin(i);
            bool hot=i==hover, active=cell.Lit || _skillTarget==b.Command, dim=cell.Reason!=null;
            Ink ink=dim ? (Ink)(106,124,136) : active ? Amber : hot ? Snow : accent;
            g.Box(u,v,72,64,hot || active ? ink : (Ink)(54,76,91));
            g.Box(u+1,v+1,70,62,hot && !dim ? (Ink)(32,65,84) : (Ink)(15,31,44));
            g.Box(u+2,v+2,68,21,ink,dim?.025f:.065f);
            if (b.Product is string type && _cameos.TryGetValue(BaseAircraftArtType(type),out var cameo))
                Renderer.DrawRegion(cameo,0,0,cameo.Width,cameo.Height*.72f,
                    (u+2)*g.S,(v+2)*g.S,68*g.S,42*g.S,dim?.38f:1);
            else
                DrawSkillIcon(g,b.Icon,u+36,v+24,ink);
            g.Box(u+1,v+44,70,19,Night,.93f);
            g.Text(cell.Label,u+36,v+45,cell.Label.Length>=5 ? 10 : 12,dim ? Mist : Snow,1,.5f,68);
            int chord=Bindings[SkillId(b)];
            if (KeyIndex(chord)==i)
            {
                string label=KeyBindings.Format(chord);
                float space=cell.Count>0?49:66;
                if(UiText.Measure(label,11*g.S).Width>(space-3)*g.S)
                    label=label.Replace("Ctrl+","C+").Replace("Shift+","S+").Replace("Alt+","A+")
                        .Replace("Num ","N").Replace("Backspace","Bk").Replace("Page ","Pg").Replace("Delete","Del");
                float keyWidth=Math.Min(space,4+UiText.Measure(label,11*g.S).Width/g.S);
                g.Box(u+2,v+2,keyWidth,15,Night,.95f);
                g.Text(label,u+2+keyWidth*.5f,v+2,11,dim ? Mist : Amber,1,.5f,keyWidth);
            }
            if (cell.Count>0)
            {
                g.Box(u+53,v+2,17,16,Night);
                g.Text(cell.Count.ToString(),u+61,v+2,12,Snow,1,.5f);
            }
            if (cell.Progress>=0) g.Box(u+1,v+41,70*cell.Progress,3,Amber);
            if (hot || active) g.Corners(u,v,72,64,ink,6,1);
        }
        if (hover>=0)
        {
            var cell=_skillCells[hover];
            string head=cell.Label, tip=cell.Button.Tip;
            if (cell.Button.Product is {} product && ProductCatalog.Get(product) is {} def)
            {
                head=cell.Button.Name+"   $"+_world.ProductionCostFor(PlayerOwner,def);
                if(ShowProductionTimes&&cell.Reason==null&&s!=null)
                {
                    var order=_world.PreviewProduct(product,s);
                    head+=$"  {order.Work:0.#}s · "+LineMessage(order);
                    if(cell.Count>0)tip=CancellationHint(product,s);
                }
            }
            if (cell.Button.Command==Launch && _world.AllowSuperWeapons && s!=null && !s.IsSuperWeaponReady)
                head+="   "+Math.Ceiling((1-s.SuperWeaponCharge)*GameWorld.SuperWeaponChargeSecondsFor(s.Type))+" 秒";
            if (cell.Button.Command==Deploy && unit?.IsHelicopter==true) tip="切换直升机的着陆与起飞状态";
            else if (cell.Button.Command==Deploy && unit?.DeployInto!=null) tip="原地展开基地车，四周需要留出空地";
            else if (cell.Button.Command==Capture && _world.MultiEngineer)
                tip=$"占领需 {_world.CaptureTeamSize} 名工程师同时到位，维修只需 1 名";
            else if (cell.Button.Command==Infiltrate && !_world.AllowStolenTech)
                tip="可渗透电厂等设施，本局禁止窃取科技";
            int hotkey=Bindings[SkillId(cell.Button)];
            if(hotkey!=0 && KeyIndex(hotkey)==hover) tip=KeyBindings.Format(hotkey)+"   "+tip;
            float tw=Math.Min(382,SidebarLeft/g.S-24), left=Math.Max(4,x+w-tw);
            float ty=y>=66 ? y-65 : Math.Min(g.H-60,y+h+5);
            g.Box(left,ty,tw,59,Night,.98f);
            g.Box(left,ty,3,59,accent);
            g.Text(head,left+12,ty+6,14,Snow,max:tw-(cell.Reason==null?22:165));
            if (cell.Reason!=null) g.Text(cell.Reason,left+tw-10,ty+7,12,Amber,1,1);
            g.Text(tip,left+12,ty+30,13,Mist,max:tw-20);
        }
        else if (_skillTarget!=null || _superWeaponTargeting!=null)
        {
            float ty=y>=30 ? y-30 : y+h+4;
            g.Box(x,ty,w,26,Night,.95f);
            g.Text("左键指定目标   /   右键取消",x+w/2,ty+3,13,Amber,1,.5f,w-8);
        }
    }

    // 图标用界面几何直接绘制，按与面板相同的比例缩放。
    private static void DrawSkillIcon(OpsCanvas g,SkillCommand cmd,float x,float y,Ink c)
    {
        void L(float a,float b,float d,float e,float t=2.4f) => g.Line(x+a,y+b,x+d,y+e,c,1,t);
        void Ring(float r) => g.Ring(x,y,r,r,c,1,24);
        void Box(float a,float b,float w,float h) => g.Box(x+a,y+b,w,h,c);
        void Arrow(float dx,float dy)
        {
            L(dx-8,dy+8,dx,dy,3); L(dx-9,dy,dx,dy,3); L(dx,dy,dx,dy+9,3);
        }
        switch (cmd)
        {
            case Move:
                L(-12,12,11,-11,4); Arrow(12,-12); L(-13,3,-6,-4); break;
            case Stop:
                Ring(15); Box(-8,-8,16,16); break;
            case Attack:
                Ring(12); L(0,-16,0,-6); L(0,16,0,6); L(-16,0,-6,0); L(16,0,6,0); g.Dot(x,y,2,c); break;
            case Deploy: case Pack:
                Box(-9,-5,18,10); L(-7,6,-14,13); L(7,6,14,13); L(-3,-6,8,-14,4);
                L(-17,13,-10,13); L(10,13,17,13); break;
            case Unload: case Dive:
                L(0,-13,0,6,3); L(-8,-2,0,6,3); L(8,-2,0,6,3); L(-14,13,14,13);
                if (cmd==Unload) { L(-14,12,-14,-3); L(14,12,14,-3); }
                else L(-13,-12,13,-12); break;
            case Disguise:
                for(int j=0;j<3;j++) { L(-8-j*3,-3+j*7,0,-14+j*6); L(8+j*3,-3+j*7,0,-14+j*6); }
                L(0,-10,0,15,3); break;
            case Loadout:
                for (int j=-1;j<=1;j+=2)
                {
                    int d=j*8;
                    Box(d-3,-8,6,16); L(d-3,-8,d,-13); L(d+3,-8,d,-13);
                    L(d-5,12,d,7); L(d+5,12,d,7);
                }
                break;
            case SkillCommand.Cycle:
                L(-13,-7,12,-7); L(6,-13,12,-7); L(6,-1,12,-7);
                L(13,7,-12,7); L(-6,1,-12,7); L(-6,13,-12,7); break;
            case Deck:
                L(0,-15,0,12,4); L(-15,5,0,-5,3); L(15,5,0,-5,3); L(-6,12,6,12); break;
            case Harvest:
                L(-10,-9,10,-9); L(-10,-9,-15,0); L(10,-9,15,0); L(-15,0,15,0);
                L(-15,0,0,14); L(15,0,0,14); L(0,14,-4,0); L(0,14,4,0); break;
            case Capture: case Rally:
                L(-8,-14,-8,13); L(-14,13,-2,13); Box(-6,-13,16,11); Box(10,-10,5,11); break;
            case Infiltrate:
                for(int j=-1;j<=1;j+=2) { L(-16,0,0,j*10); L(16,0,0,j*10); }
                g.Dot(x,y,5,c); break;
            case Repair:
                L(-12,13,5,-4,6); L(4,-4,1,-10,4); L(1,-10,6,-15,4); L(5,-4,11,-2,4); L(11,-2,16,-7,4); break;
            case Sell:
                Ring(15); g.Text("$",x,y-15,23,c,1,.5f); break;
            case Defense:
                L(-12,-10,0,-14); L(12,-10,0,-14); L(-12,-10,-10,5); L(12,-10,10,5);
                L(-10,5,0,14); L(10,5,0,14); L(0,-8,0,7,3); break;
            case Launch:
                Ring(14); L(-7,1,4,-11,4); L(-7,1,6,0,3); L(6,0,-4,12,4); break;
            default:
                Box(-14,-4,7,17); Box(-4,-13,8,26); Box(7,-8,7,21); L(-17,14,17,14); break;
        }
    }
}
#endif
