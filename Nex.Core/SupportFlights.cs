#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class Unit
{
    internal bool SupportFlight;
    internal float CameraUntil,CameraSight;
}

public sealed partial class GameWorld
{
    private sealed class MissionFlight(Unit plane,string action,float x,float y,float endX,float start,float timeout)
    {
        internal readonly Unit Plane=plane;
        internal readonly string Action=action;
        internal readonly float X=x,Y=y,EndX=endX,Start=start;
        internal float Next,Expires=timeout;
        internal bool Active;
        internal Unit? Leader;
        internal Structure? Target;
        internal bool Elite,Fired;
        internal readonly Queue<string> Troops=new();
    }

    private readonly List<MissionFlight> _flybys=new();
    private MissionFlight? BeginFlyby(int owner,string aircraft,string action,float x,float y,BattleRules rules)
    {
        if(rules.Catalog.FindCode(aircraft) is not {} item || UnitRules.Get(item.Type)?.Aircraft!=true)return null;
        bool fromLeft=x>=Width*.5f;
        float start=fromLeft?.5f:Width-.5f, end=fromLeft?Width-.5f:.5f;
        var plane=SpawnProfile(item.Type,owner,start,y,DefaultSpeed(item.Type));
        plane.ConfigureSpawned(true);
        plane.SupportFlight=true;
        plane.TakeOff();
        plane.MoveAlong(new[]{(end,y)});
        var flight=new MissionFlight(plane,action,x,y,end,start,
            MatchSeconds+rules.Support.Value("MissionTimeoutSeconds",180,1,3600));
        _flybys.Add(flight);
        return flight;
    }

    private bool LaunchOverflight(Structure source,float x,float y,BattleRules rules,string action)
    {
        bool drop=action=="AmerParaDrop";
        if(rules.Support[drop?"ParaPlane":"SpyPlane"] is not {} craft)return false;
        var group=rules.General.List("AmerParaDropInf");
        var counts=rules.General.List("AmerParaDropNum");
        if(drop && (group.Length==0 || group.Length!=counts.Length))return false;
        if(BeginFlyby(source.Owner,craft,action,x,y,rules) is not {} flight)return false;
        if(drop)
            for(int i=0;i<group.Length;i++)
                if(rules.Catalog.FindCode(group[i]) is {} actor && int.TryParse(counts[i],out var count))
                    for(int j=0;j<Math.Clamp(count,0,256);j++)flight.Troops.Enqueue(actor.Type);
        return true;
    }

    private void DropInfantry(MissionFlight flight,string type)
    {
        var soldier=SpawnProfile(type,flight.Plane.Owner,flight.X,flight.Y,DefaultSpeed(type));
        if(TryFindDropCell(soldier,(int)flight.X,(int)flight.Y,out var spot))
        {
            soldier.SetPosition(spot.X,spot.Y);
            MarkUnitCell(soldier);
            return;
        }
        RemoveUnit(soldier);
    }

    private void UpdateOverflights(float dt)
    {
        if(BattleRules.Active is not {} rules)return;
        DispatchStrikes(rules);
        if(_flybys.Count==0)return;
        for(int i=_flybys.Count-1;i>=0;i--)
        {
            var flight=_flybys[i];
            var u=flight.Plane;
            if(u.IsDead || !_units.Contains(u))
            {
                _flybys.RemoveAt(i);
                continue;
            }
            if(u.LiftedByVortex)
            {
                // 保留剩余任务时间和投放间隔，避免安全脱离后因为超时而消失。
                flight.Expires+=dt;
                if(flight.Next>0)flight.Next+=dt;
                continue;
            }
            float dx=flight.X-u.X,dy=flight.Y-u.Y;
            float distance=MathF.Sqrt(dx*dx+dy*dy);
            bool passed=(u.X-flight.X)*(flight.EndX-flight.Start)>=0;
            if(flight.Action=="Airstrike") StrikeRun(flight,distance,rules);
            if(flight.Action=="SpyPlane" && WeaponRules.Get(u.WeaponName) is {Range:{} range,Damage:{} sight} &&
                distance<=range && MatchSeconds>=flight.Next)
            {
                u.CameraSight=sight;
                flight.Next=MatchSeconds+Math.Max(.01f,rules.Support.Frames("SpyPhotoFrames",15));
                u.CameraUntil=flight.Next;
                PushSound(Media.Report(u.WeaponName,null),(u.X,u.Y));
            }
            if(!flight.Active && (passed||distance<=rules.Support.Value("DropArrivalRadius",3,0)))flight.Active=true;
            if(flight.Active && flight.Troops.Count>0 && MatchSeconds>=flight.Next)
            {
                DropInfantry(flight,flight.Troops.Dequeue());
                flight.Next=MatchSeconds+rules.Support.Frames("DropFrames",6);
            }
            if((flight.Troops.Count==0 && (Math.Abs(u.X-flight.EndX)<1 ||
                passed&&u.State==UnitState.Idle)) || MatchSeconds>=flight.Expires)
            {
                _flybys.RemoveAt(i);
                RemoveUnit(u);
            }
        }
    }
}
#endif
