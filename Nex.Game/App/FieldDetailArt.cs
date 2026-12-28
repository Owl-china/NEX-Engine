#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using static Nex.App.OpsCanvas;
using Ink = (byte R, byte G, byte B);

namespace Nex.App;

public sealed partial class Ra2Game
{
    private static bool FieldArt => UnitBarStyle.Active.Refined;
    private OpsCanvas FieldCanvas => new(Input,Width,Height,Renderer,1);
    private static readonly Ink FieldMint=(163,221,194);

    // Screen-space strokes share the existing world anchors, irrespective of camera scale.
    private void DrawFieldTether(float x,float y,float gx,float gy)
    {
        var g=FieldCanvas;
        float opacity=UnitBarStyle.Active.TetherOpacity/100f;
        if(opacity<=0)return;
        float stem=Math.Max(0,gy-y-4);
        float endX=gy>y?x+(gx-x)*stem/(gy-y):x;
        for(int layer=0;layer<2;layer++)
        {
            Ink c=layer==0?Night:(Ink)(197,224,213);
            float a=layer==0?opacity*.7f:opacity;
            float weight=layer==0?2.5f:1.15f;
            if(stem>0)g.Line(x,y,endX,y+stem,c,a,weight);
            for(int corner=0;corner<4;corner++)
            {
                float sx=(corner&1)==0?1:-1,sy=corner<2?1:-1;
                float u=gx+9*sx,v=gy+sy;
                g.Line(u,v,gx+7*sx,gy+3*sy,c,a,weight);
                g.Line(gx+7*sx,gy+3*sy,gx+3*sx,gy+4*sy,c,a,weight);
            }
            g.Line(gx-12,gy,gx-7,gy,c,a,weight);
            g.Line(gx+7,gy,gx+12,gy,c,a,weight);
            g.Line(gx-1.5f,gy,gx+1.5f,gy,c,a,weight);
            g.Line(gx,gy+3,gx,gy+6,c,a,weight);
        }
    }

    private void DrawFieldPicker(float x,float y,float half,AircraftWeaponKind kind,UnitBadge weapon,bool selected,bool hover)
    {
        var g=FieldCanvas;
        bool ground=kind==AircraftWeaponKind.Ground;
        Ink c=TacticalSymbols.Tint(weapon);
        float r=half-1;
        g.Corners(x-r,y-r,r*2,r*2,selected?c:hover?Snow:Mist,selected?7:5,selected||hover?1:.69f);
        if(!selected)return;
        float edge=x+(ground?1:-1)*r;
        Renderer.FillTriangle(edge,y-3,edge+(ground?4:-4),y,edge,y+3,c.R/255f,c.G/255f,c.B/255f,1);
        if(hover)g.Line(x-3,y-r,x+3,y-r,Snow);
    }

    private static void DrawCrewCue(OpsCanvas g,float x,float y,bool lead,bool critical,Ink gold)
    {
        if(lead)
            g.R.FillTriangle((x+18)*g.S,y*g.S,(x+25)*g.S,y*g.S,(x+18)*g.S,(y+15)*g.S,
                gold.R/255f,gold.G/255f,gold.B/255f,1);
        if(!critical)return;
        float u=x+8,v=y+38;
        g.R.FillTriangle((u-7.5f)*g.S,(v+1)*g.S,u*g.S,(v-13)*g.S,(u+7.5f)*g.S,(v+1)*g.S,.08f,.04f,.02f,.9f);
        g.R.FillTriangle((u-6)*g.S,v*g.S,u*g.S,(v-11)*g.S,(u+6)*g.S,v*g.S,1,.49f,.36f,1);
        g.Box(u-1,v-7,2,3.5f,Night);
        g.Box(u-1,v-2.6f,2,1.6f,Night);
    }

    private static void DrawOreHatching(OpsCanvas g,float x,float y,float metal,float gems)
    {
        // Complete strokes only. Short segments must never spill into the empty track.
        for(float i=1;i+5<metal;i+=6)
            g.Line(x+i,y+7.5f,x+i+5,y+.5f,(93,61,24),.63f);
        x+=metal;
        for(float i=4;i+3<gems;i+=8)
            g.R.StrokeDiamond((x+i)*g.S,(y+4)*g.S,3*g.S,3*g.S,Math.Max(1,.95f*g.S),.32f,.2f,.43f,.62f);
    }

    private static void ProductionGauge(OpsCanvas g,float x,float y,float w,float progress,Ink c,float h)
    {
        Meter(g,x,y,w,progress,c,h);
        if(!FieldArt || progress<=0 || w<36)return;
        for(int i=1;i<4;i++)g.Box(x+MathF.Round(i*w/4),y-1,1,h+1,Night,.8f);
        if(progress>=UnitBarStyle.Active.FinishPercent/100f)g.Box(x+w-2,y-1,2,h+2,(255,219,150));
    }

    private void DrawFieldSelection(float left,float top,float right,float bottom)
    {
        var g=FieldCanvas;
        float w=right-left,h=bottom-top;
        float len=Math.Clamp(Math.Min(w,h)*.21f,1,12);
        g.Box(left,top,w,1,FieldMint,.36f);
        g.Box(left,bottom-1,w,1,FieldMint,.36f);
        g.Box(left,top,1,h,FieldMint,.36f);
        g.Box(right-1,top,1,h,FieldMint,.36f);
        if(Math.Min(w,h)<5)return;
        g.Corners(left+.5f,top+.5f,w-1,h-1,(210,237,221),len,1);
    }

    private static void DrawFieldMove(OpsCanvas g,float x,float y,float radius,float t)
    {
        // Two inward wedges. The center is still the original order point.
        float reach=radius*(.80f-.55f*Math.Min(1,t*2));
        float wing=Math.Clamp(radius*.32f,3.5f,8);
        float a=1-t*t;
        for(int layer=0;layer<2;layer++)
        {
            float weight=layer==0?3.8f:1.9f;
            var c=layer==0?Night:FieldMint;
            for(int side=-1;side<=1;side+=2)
            {
                float u=x+side*reach;
                g.Line(u,y,u+side*wing,y-wing*.7f,c,a,weight);
                g.Line(u,y,u+side*wing,y+wing*.7f,c,a,weight);
            }
        }
        g.Box(x-1,y-1,2,2,Snow,a);
    }

    private static void DrawLockCorners(OpsCanvas g,float x,float y,float radius,Ink c,float a)
    {
        g.Corners(x-radius,y-radius,2*radius,2*radius,Night,6,.86f*a);
        g.Corners(x-radius,y-radius-1,2*radius,2*radius,c,5,a);
        g.Box(x-1,y-1,2,2,c,a);
    }

    private bool DrawFieldCursor(BattlePointer pointer,float x,float y)
    {
        var g=FieldCanvas;
        float t=DeckMotion?Math.Clamp((_elapsed-_pointerSince)*1000/DeckRules.FeedbackMs,0,1):1;
        switch(pointer)
        {
            case BattlePointer.Move:
                DrawFieldMove(g,x,y,13,.45f);
                return true;
            case BattlePointer.Attack:
            case BattlePointer.Approach:
                DrawLockCorners(g,x,y,9+5*(1-t),pointer==BattlePointer.Attack?Red:Amber,1);
                return true;
            case BattlePointer.Unload:
                g.Box(x-8,y-10,16,5,Night);
                g.Box(x-7,y-9,14,2,FieldMint);
                for(int i=-1;i<=1;i+=2)
                {
                    g.Line(x,y+5,x+6*i,y-1,Night,1,4);
                    g.Line(x,y+5,x+6*i,y-1,FieldMint,1,2);
                }
                g.Line(x,y-5,x,y+4,FieldMint,1,2);
                return true;
            default:return false;
        }
    }

    // Only observe passengers already selected for actual unloading. Never search for a free cell in UI code.
    private readonly List<(Unit Transport,Unit Passenger)> _fieldExiting=new();
    private readonly List<(Unit Host,float StartX,float StartY,float X,float Y,float At)> _fieldDrops=new();

    private void TrackFieldExits()
    {
        _fieldExiting.Clear();
        if(!FieldArt || _observing || _world.SelectedUnits.Count==0)
        {
            _fieldDrops.Clear();
            return;
        }
        for(int i=_fieldDrops.Count-1;i>=0;i--)
        {
            var d=_fieldDrops[i];
            if(d.Host.IsDead || !_world.IsSelected(d.Host) || _elapsed<d.At ||
                (_elapsed-d.At)*1000>=DeckRules.FeedbackMs)_fieldDrops.RemoveAt(i);
        }
        foreach(var u in _world.SelectedUnits)
            if(u.Owner==PlayerOwner && u.IsUnloading && !u.IsDead)
                foreach(var p in u.Cargo)_fieldExiting.Add((u,p));
    }

    private void RecordFieldExits()
    {
        foreach(var (u,p) in _fieldExiting)
            if(!u.IsDead && !p.IsDead && !p.IsLoaded && !u.Cargo.Contains(p))
                _fieldDrops.Add((u,u.X,u.Y,p.X,p.Y,_elapsed));
        _fieldExiting.Clear();
    }

    private void DrawFieldExits()
    {
        var g=FieldCanvas;
        foreach(var d in _fieldDrops)
        {
            if(d.Host.Owner!=PlayerOwner || d.Host.IsDead || !_world.IsSelected(d.Host))continue;
            float t=(_elapsed-d.At)*1000/DeckRules.FeedbackMs;
            if(t<0||t>=1)continue;
            var a=GroundPointOf(d.StartX,d.StartY);
            var b=GroundPointOf(d.X,d.Y);
            float dx=b.X-a.X,dy=b.Y-a.Y,n=MathF.Sqrt(dx*dx+dy*dy);
            if(n<1)continue;
            dx/=n;dy/=n;
            float distance=Math.Min(n,DeckMotion?12+6*(1-t):14);
            float x=b.X-distance*dx,y=b.Y-distance*dy;
            g.Line(x,y,b.X,b.Y,FieldMint,1-t,1.5f);
            g.Line(b.X,b.Y,b.X-5*dx-3*dy,b.Y-5*dy+3*dx,FieldMint,1-t,1.5f);
            g.Line(b.X,b.Y,b.X-5*dx+3*dy,b.Y-5*dy-3*dx,FieldMint,1-t,1.5f);
        }
    }
}
#endif
