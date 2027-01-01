#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // Clicking the roof of a hut must work as well as clicking its ground cell.
    private (int X,int Y)? RepairPoint(float x,float y,int mx,int my)
    {
        if(_world.Bridges.Count==0)return null;
        int tx=(int)MathF.Floor(x),ty=(int)MathF.Floor(y);
        if(_world.Fog.IsVisible(tx,ty) && _world.BridgeRepairTarget(tx,ty)!=null)return (tx,ty);
        foreach(var b in _world.Bridges)
        {
            if(b.Hp>=b.MaxHp)continue;
            foreach(var hut in b.Huts)
            {
                if(!_world.Fog.IsVisible(hut.X,hut.Y))continue;
                var p=GroundPointOf(hut.X+.5f,hut.Y+.5f);
                if(Math.Abs(mx-p.X)<=24*Zoom && my>=p.Y-38*Zoom && my<=p.Y+12*Zoom)return hut;
            }
        }
        return null;
    }

    private bool TryBridgeOrder(IReadOnlyList<Unit> units,float x,float y)
    {
        if(_world.Bridges.Count==0 || RepairPoint(x,y,Input.MouseX,Input.MouseY) is not {} pt)return false;
        bool engineer=false;
        foreach(var unit in units)
        {
            if(unit.Owner!=PlayerOwner || !_world.BridgeEngineer(unit))continue;
            engineer=true;
            if(!_world.OrderBridgeRepair(unit,pt.X,pt.Y))continue;
            FlashMoveTarget(pt.X+.5f,pt.Y+.5f);
            PlayUnit(UnitSounds.Move(_world.VoiceTypeOf(unit)),unit,.85f);
            Notice("工程师前往修桥");
            return true;
        }
        if(engineer)Notice("工程师无法到达修桥点");
        return engineer;
    }

    private void DrawBridgeHint(int mx,int my)
    {
        if(_world.Bridges.Count==0 || IsPointerOverInterface() || _observing)return;
        var p=SurfacePointAt(mx,my);
        var target=RepairPoint(p.X,p.Y,mx,my);
        int x=target?.X??(int)MathF.Floor(p.X),y=target?.Y??(int)MathF.Floor(p.Y);
        if(!_world.Fog.IsVisible(x,y))return;
        var b=_world.BridgeRepairTarget(x,y)??_world.BridgeAt(x,y);
        if(b==null)return;
        var label=b.Intact?$"桥梁  {MathF.Ceiling(b.Hp):0} / {b.MaxHp:0}":"断桥";
        if(target!=null)label+="   工程师可修复";
        else if(b.Intact && _world.TerrainAt(x,y)==TerrainType.Water)
            label+=b.AllowUnderpass && _world.IsPassable(x,y,false,false,true)?"   桥下可通航":"   桥下禁航";
        else if(b.Intact && _world.CanDriveBelow(x,y))label+="   桥下可通车";
        float w=UiText.Measure(label,15).Width+20;
        float left=Math.Max(0,Math.Min(mx+18,SidebarLeft-w)),top=Math.Max(0,my-42);
        Renderer.Fill(left,top,w,28,.035f,.087f,.11f,.93f);
        UiText.Draw(Renderer,label,left+10,top+5,15,b.Intact?((byte)201,(byte)245,(byte)231):((byte)255,(byte)195,(byte)108));
    }
}
#endif
