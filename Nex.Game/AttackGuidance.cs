#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;
using static Nex.App.OpsCanvas;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private bool RejectAttackInput(List<Unit> units,IDamageable? target,float x,float y)
    {
        int close=0, empty=0;
        for (int i=units.Count-1;i>=0;i--)
        {
            var u=units[i];
            if (!u.RejectWeaponOrder(target,x,y)) continue;
            if (u.MissingFlightAmmo(target)) empty++;
            else close++;
            units.RemoveAt(i);
        }
        if (close>0 || empty>0)
        {
            string message = close>0 ? $"{close} 个单位离目标过近，请后撤至射程内" : "";
            if (empty>0) message+=(close>0 ? "   " : "")+$"{empty} 架飞机对应弹仓已空";
            Notice(message);
        }
        return units.Count==0;
    }

    private void DrawMinimumRangeGuide()
    {
        if (_world.SelectedUnits.Count!=1 || CursorModeActive || BuildType!=null ||
            _boxSelecting || _skillTarget is not (null or SkillCommand.Attack) ||
            BattleRules.Active?.Field.Has("ShowMinimumRange",true)==false) return;
        var u=_world.SelectedUnits[0];
        if (u.Owner!=PlayerOwner || u.IsDead || u.IsLoaded || u.MinimumFireRange(null)<=0) return;
        IDamageable? target=PickUnitAtScreen(Input.MouseX,Input.MouseY);
        target??=PickStructureAtScreen(Input.MouseX,Input.MouseY);
        bool force=Input.IsKeyDown(Key.Control);
        if (target?.Owner==PlayerOwner && !force) target=null;
        float min=u.MinimumFireRange(target), max=u.RangeAgainst(target);
        if (min<=0 || max<=0) return;
        var (x,y)=SurfacePointAt(Input.MouseX,Input.MouseY);
        bool near=(target!=null || force) && u.InsideMinimumRange(target,x,y);
        DrawGroundCircle(u.X,u.Y,min,1,.34f,.23f,.75f,true);
        DrawGroundCircle(u.X,u.Y,max,.33f,.85f,1,.48f,true);
        string reach=$"射程 {min:0.#}–{max:0.#} 格";
        if (near) GuidanceLabel(reach+"   太近，请向远离目标的一侧后撤",Red);
        else if (target!=null || force) GuidanceLabel(reach,Ice);
    }
}
#endif
