#if NEX_BETA
using System;
using System.Linq;
using Nex.Core;

namespace Nex.Tests;

internal static partial class VortexInteractionTests
{
    private static void WindLosses(TestRunner t)
    {
        // 每个样本都先通过真实的重量和风力门槛。尘卷风仅在配置为轻步兵后触发。
        foreach(var (type,kind) in new[]{
            (WeatherType.Tornado,"gi"),(WeatherType.DustDevil,"cons"),
            (WeatherType.Waterspout,"engineer"),(WeatherType.FireWhirl,"ggi")})
        {
            var w=Scene(type,type==WeatherType.DustDevil?"InfantryWeight=.15":"",type==WeatherType.Waterspout);
            var u=w.Spawn(kind,0,16.5f,16.5f,2,9000);
            int id=u.Id,lifts=0,drops=0,ashes=0,frames=0;
            bool removed=false,covered=false,tumbled=false,heating=false,continuous=true;
            float peak=0;
            w.Select(u);
            for(int k=0;k<300;k++)
            {
                w.Update(Tick);
                foreach(var e in w.VortexImpacts.Where(h=>h.Object==id))
                {
                    if(e.Kind==VortexContact.Lift)
                    {
                        lifts++;
                        removed=e.FatalCapture && u.State==UnitState.Dead && u.Hp==0 && u.DyingTime==0 &&
                            u.LostInVortex && !u.LiftedByVortex && !u.Suspended && w.UnitsLost(0)==1 &&
                            !w.Units.Contains(u) && w.GetUnit(id)==null && !w.IsSelected(u);
                    }
                    if(e.Kind==VortexContact.Drop)drops++;
                    if(e.Kind==VortexContact.Ash && e.Height>0)ashes++;
                }
                foreach(var loss in w.WindLosses)
                {
                    frames++;
                    var pose=loss.RenderFigure(.5f);
                    covered|=pose.Figure==WindFigure.Covered;
                    tumbled|=covered && pose.Figure==WindFigure.Tumbling;
                    heating|=loss.Fire>0;
                    peak=Math.Max(peak,loss.Height);
                    continuous&=pose.Land==0 && loss.Id==id && loss.Owner==u.Owner &&
                        loss.RenderPosition(1)==loss.Position && loss.RenderHeight(1)==loss.Height &&
                        float.IsFinite(pose.Turn) && pose.Dust is >=0 and <=1;
                }
            }
            t.Check(lifts==1 && removed && drops==0 && u.IsDead && w.UnitsLost(0)==1 && w.WindLosses.Count==0,
                $"{type} 捕获当步移除满血步兵，计损一次，不抛落 {lifts}/{removed}/{drops}/{w.UnitsLost(0)}");
            t.Check(covered && tumbled && continuous && frames>30 && peak>10,
                $"{type} 唯一通用动作在柱内消失，不收姿着地 {frames}/{peak:F1}");
            t.Check(type==WeatherType.FireWhirl ? heating && ashes==1 : !heating && ashes==0,
                $"{type} 仅火龙卷在空中燃烧成灰");
        }

        foreach(bool relocate in new[]{false,true})
        {
            var w=Scene(WeatherType.Tornado);
            var u=w.Spawn("gi",0,16.5f,16.5f,1,400);
            for(int k=0;k<45 && !u.IsDead;k++)w.Update(Tick);
            bool started=u.IsDead && w.WindLosses.Count==1;
            if(relocate)w.Vortex.RequestSite(w,WeatherType.Tornado,new(6.5f,6.5f));
            else { w.SetWeather(WeatherType.Clear,0);w.Weather.SnapToTarget(); }
            w.Update(Tick);
            bool cleared=w.WindLosses.Count==0 && w.VortexImpacts.All(e=>e.Kind!=VortexContact.Drop);
            Advance(w,240);
            t.Check(started && cleared && u.IsDead && w.UnitsLost(0)==1 && w.GetUnit(u.Id)==null,
                relocate?"换位不把步兵送到新风柱或地面":"卷入后立即转晴也不能生还");
        }

        var world=Scene(WeatherType.Tornado,"PullSpeed=0\nSwirlSpeed=0\nLandingDamage=0");
        var field=WeatherEvents.Find(WeatherType.Tornado)!.Impact;
        var far=world.Spawn("gi",0,16.5f+(field.CoreRadius+field.ForceRadius)*.5f,16.5f,2,250);
        var guarded=world.Spawn("cons",0,16.4f,16.5f,2,1000);
        guarded.IsInvulnerable=true;
        world.DamageUnit(guarded,1000);
        bool normalShield=guarded.Hp==1000;
        Advance(world,60);
        t.Check(far.Hp==250 && !far.LiftedByVortex && !far.IsDead,"只有接触外围风的步兵不阵亡");
        t.Check(normalShield && guarded.LostInVortex && guarded.IsInvulnerable && world.UnitsLost(0)==1,
            "卷走必死独立于无敌与落地伤害，未改变无敌标志及常规伤害");

        world=Scene(WeatherType.Tornado,"TumbleInfantry=no\nTumbleExclude=GI\nInfantryVanishAt=.25");
        var hidden=world.Spawn("gi",0,16.5f,16.5f,1,300);
        Advance(world,20);
        bool invisible=hidden.LostInVortex && world.WindLosses.Single().RenderFigure(1)==default;
        Advance(world,33);
        t.Check(invisible && world.WindLosses.Count==0 && world.UnitsLost(0)==1,
            "关闭演出不豁免阵亡，缩短演出时长生效");

        world=Scene(WeatherType.Tornado,"MaxLifted=1");
        var a=world.Spawn("gi",0,16.5f,16.5f,2,100);
        var b=world.Spawn("cons",0,16.6f,16.5f,2,100);
        Advance(world,30);
        t.Check(a.IsDead!=b.IsDead && world.WindLosses.Count==1 && world.UnitsLost(0)==1,
            "人物动作结束前仍占用原携带名额");

        foreach(string kind in new[]{"adog","gi"})
        {
            world=Scene(WeatherType.Tornado,kind=="gi"?"FatalExclude=GI":"");
            var excluded=world.Spawn(kind,0,16.5f,16.5f,2,300);
            Advance(world,25);
            t.Check(excluded.LiftedByVortex && !excluded.IsDead && world.WindLosses.Count==0,
                "警犬和自定义排除名单保留原行为 "+kind);
        }
    }
}
#endif
