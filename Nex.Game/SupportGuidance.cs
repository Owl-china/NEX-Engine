#if NEX_BETA
using System;
using Nex.Core;
using Nex.Engine;
using static Nex.App.OpsCanvas;
using Ink = (byte R,byte G,byte B);

namespace Nex.App;

public sealed partial class Ra2Game
{
    private (int X,int Y,int Hazard)? _chronoConsent;
    private static bool CanFilterTransfer => BattleRules.Active?.Support.Has("ChronoFilterShift",true) != false;

    // Adjust selection first, then let the player review the new formation before committing charge.
    private bool FilterTransferSelection()
    {
        if (!CanFilterTransfer || !Input.IsKeyDown(Key.Shift)) return false;
        int excluded = _teleportGroup.RemoveAll(GameWorld.ChronoHazard);
        if (excluded == 0) return false;
        _chronoConsent = null;
        if (_teleportGroup.Count == 0) Notice("没有可安全传送的成员，未消耗充能");
        else
        {
            _world.SelectMany(_teleportGroup);
            Notice($"已排除 {excluded} 名高危成员，请重新确认落点");
        }
        return true;
    }

    private bool AcceptTransferRisk(float x,float y,int hazard)
    {
        if (hazard == 0 || BattleRules.Active?.Support.Has("ConfirmRiskyChrono",true)==false)
        {
            _chronoConsent = null;
            return true;
        }
        var proposed = ((int)x,(int)y,hazard);
        if (_chronoConsent == proposed)
        {
            _chronoConsent = null;
            return true;
        }
        _chronoConsent = proposed;
        Notice($"己方 {hazard} 个单位有致命风险，再点该格确认，右键取消");
        return false;
    }

    // Sample a true world-space circle. Each point uses the same terrain projection as unit feet.
    private void DrawGroundCircle(float x,float y,float radius,float r,float g,float b,float opacity,bool dashed=false)
    {
        if (radius <= 0) return;
        const int segments = 80;
        var last = GroundPointOf(x+radius,y);
        bool inside = _world.IsInside(x+radius,y);
        Renderer.BeginLineBatch();
        for (int i=1; i<=segments; i++)
        {
            float a = MathF.Tau*i/segments;
            float dx=x+MathF.Cos(a)*radius, dy=y+MathF.Sin(a)*radius;
            bool valid = _world.IsInside(dx,dy);
            if (valid)
            {
                var point = GroundPointOf(dx,dy);
                if (inside && (!dashed || i%2!=0))
                    Renderer.AddLine(last.X,last.Y,point.X,point.Y,dashed?1.5f:2f,r,g,b,opacity);
                last = point;
            }
            inside = valid;
        }
        Renderer.EndLineBatch();
    }

    private void DrawSupportArea(Structure source,float x,float y)
    {
        var action = GameWorld.SupportFor(source.Type)?["Type"];
        var (r,g,b) = SuperWeaponColor(source.Type);
        if (action=="IronCurtain" || _world.RequiresChronoSource(source))
        {
            int cells = GameWorld.SupportCellWidth(source.Type);
            DrawFootprint((int)x-cells/2,(int)y-cells/2,cells,cells,r,g,b,.12f,.72f);
            return;
        }
        if (action=="MultiMissile")
        {
            var guide = GameWorld.NuclearGuide();
            DrawGroundCircle(x,y,guide.Radius,r,g,b,.94f);
            DrawGroundCircle(x,y,guide.InnerRadius,1,.32f,.22f,.9f,true);
        }
        else if (action!="ChronoSphere")
            DrawGroundCircle(x,y,GameWorld.SupportImpactRadius(source.Type),r,g,b,.8f);
        var p = GroundPointOf(x,y);
        Renderer.BeginLineBatch();
        Renderer.AddLine(p.X-10,p.Y,p.X+10,p.Y,1.5f,r,g,b,.95f);
        Renderer.AddLine(p.X,p.Y-6,p.X,p.Y+6,1.5f,r,g,b,.95f);
        Renderer.EndLineBatch();
    }

    private void GuidanceLabel(string message,Ink color,bool anchored=false)
    {
        float size=Math.Clamp(13*DeckScale,12,17);
        float width=Math.Min(SidebarLeft-12,UiText.Measure(message,size).Width+26);
        if (width < 46) return;
        float x=anchored ? SidebarLeft-width-6 : Math.Clamp(Input.MouseX-width/2,5,Math.Max(5,SidebarLeft-width-5));
        float y=anchored ? Math.Max(68,72*DeckScale) :
            (Input.MouseY<95 ? Input.MouseY+32 : Input.MouseY-62);
        var g = new OpsCanvas(Input,Width,Height,Renderer,1);
        g.Box(x,y,width,size+16,Night,.96f);
        g.Box(x,y,3,size+16,color);
        g.Text(message,x+12,y+6,size,color,max:width-18);
    }

    private void DrawCombatGuidance()
    {
        if (_matchOver || _observing || _optionsOpen || (FlightUI && _avHidden)) return;
        var cfg=BattleRules.Active?.Support;
        if (cfg?.Has("ShowProtectionTimers",true)!=false)
        {
            var left=_world.ProtectionLeft(PlayerOwner);
            if (left.Protection>0 || left.Blackout>0)
            {
                var status=left.Protection>0 ? $"护盾 {MathF.Ceiling(left.Protection)} 秒" : "";
                if (left.Blackout>0)
                    status+=(status.Length>0 ? "   " : "")+$"强制停电剩余 {MathF.Ceiling(left.Blackout)} 秒";
                GuidanceLabel(status,Amber,true);
            }
        }
        if (IsPointerOverInterface() || SkillModal) return;
        if (_superWeaponTargeting is not {} source)
        {
            DrawMinimumRangeGuide();
            return;
        }
        if (cfg?.Has("ShowPowerRisk",true)==false) return;
        var (x,y)=SurfacePointAt(Input.MouseX,Input.MouseY);
        if (!_world.IsInside(x,y)) return;
        var action=GameWorld.SupportFor(source.Type)?["Type"];
        if (action=="MultiMissile")
        {
            var n=GameWorld.NuclearGuide();
            string inner=n.InnerRadius>0 ? $"内圈 ≥{n.InnerFraction:0%}   " : "";
            string rad=n.RadiationRadius>=0 ? $"   辐射 {n.RadiationRadius} 格" : "";
            GuidanceLabel(inner+$"爆炸半径 {n.Radius:0.#} 格"+rad+(n.FriendlyFire?"   伤及友军":""),Amber);
        }
        else if (action is "ForceShield" or "IronCurtain")
        {
            var p=_world.PreviewCover(source,x,y);
            if (action=="ForceShield")
                GuidanceLabel($"保护 {p.Friendly} 座建筑 {p.Seconds:0.#} 秒   全基地停电 {p.Blackout:0.#} 秒",Amber);
            else
            {
                string other=p.AllSides?$"   可见对方受益 {p.Other}":"";
                string risk=p.HurtsOrganic?$"   己方致命风险 {p.Exposed}":"";
                GuidanceLabel($"铁幕 {p.Seconds:0.#} 秒   己方受益 {p.Friendly}"+other+risk,p.Exposed>0?Red:Amber);
            }
        }
        else if (action=="ChronoSphere") DrawTransferSummary(source,x,y);
    }

    private void DrawTransferSummary(Structure source,float x,float y)
    {
        int clear=0,hazard=0,blocked=0,unknown=0;
        bool area=_world.RequiresChronoSource(source);
        if (area)
        {
            if (_chronoOrigin is not {} origin)
            {
                int cells=GameWorld.SupportCellWidth(source.Type);
                string warning=BattleRules.Active?.Support.Has("ChronoKillsOrganic",true)!=false ? "   普通步兵有致命风险" : "";
                GuidanceLabel($"选择源区 {cells}×{cells} 格   包含敌我"+warning,Amber);
                return;
            }
            (clear,hazard,blocked,unknown)=_world.PreviewAreaLanding(source,origin.X,origin.Y,x,y);
        }
        else
        {
            _world.ChronoPreview(source,_teleportGroup);
            if (_teleportGroup.Count==0) { GuidanceLabel("请先选择地面部队",Ice); return; }
            for (int i=0;i<_teleportGroup.Count;i++)
                switch (_world.PreviewSelectedLanding(_teleportGroup[i],i,x,y))
                {
                    case LandingRisk.Hazard: hazard++; break;
                    case LandingRisk.Unknown: unknown++; break;
                    case LandingRisk.Blocked: blocked++; break;
                    default: clear++; break;
                }
        }
        string filter=hazard>0 && !area && FlightUI && CanFilterTransfer ? "   Shift 点击排除高危成员" : "";
        GuidanceLabel($"己方可传送 {clear}   致命风险 {hazard}   受阻 {blocked}   未知 {unknown}"+filter,
            hazard>0 ? Red : blocked+unknown>0 ? Amber : Ice);
    }
}
#endif
