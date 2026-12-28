#if NEX_BETA
using System;
using System.Linq;
using System.Numerics;
using Nex.Core;
using static System.MathF;

namespace Nex.Tests;

internal static partial class VortexInteractionTests
{
    private static void WindMotion(TestRunner t)
    {
        // 逐步记录同一次吸入、脱离和触地，速度取相邻位置差，不读取求解器的内部速度。
        static float Wrap(float a) => IEEERemainder(a,Tau);
        static Vector2 At(Unit u) => new(u.X,u.Y);
        var w=Scene(WeatherType.Tornado,Face("Side")+"Travel=32");
        var a=w.Spawn("gtnk",0,16.68f,16.25f,2,400);
        a.ConfigureSizeAndWeight(2,3.5f);
        Vector2 last=At(a),velocity=default;
        float heading=a.BodyAngle, turret=0,yaw=heading,rise=0,omega=0;
        float launch=99,escape=99,turn=99,up=99,airStep=0,ground=99,interpolation=0;
        int takeoffs=0,throws=0,landings=0;
        bool above=false,free=false;
        for(int k=0;k<320;k++)
        {
            if(k==39 || k==125)w.Weather.WindDirection=(k==39 ? 1 : 7);
            float height=a.VortexHeight;
            w.Update(Tick);
            Vector2 pos=At(a),v=(pos-last)/Tick;
            float h=(a.VortexHeight-height)/Tick, angle=a.BodyAngle+a.VortexYaw;
            float spin=Wrap(angle-yaw)/Tick;
            if(a.LiftedByVortex)
            {
                if(!above)
                {
                    takeoffs++;launch=(v-velocity).Length();
                    // 地面待机期间炮塔仍会扫视，取卷起当步的相对方位。
                    turret=Wrap(a.TurretAngle-a.BodyAngle);
                }
                var mid=a.RenderPosition(.5f);
                interpolation=Max(interpolation,Vector2.Distance(new(mid.X,mid.Y),.5f*(pos+last)));
                if(a.CarriedByWind!.Falling && !free)
                {
                    escape=(v-velocity).Length();
                    turn=Abs(spin-omega);
                    up=Abs(h-rise);
                    throws++;free=true;
                }
                if(!free)airStep=Max(airStep,(v-velocity).Length());
            }
            else if(above)
            {
                landings++;
                ground=Abs(Wrap(angle-yaw));
                break;
            }
            above=a.LiftedByVortex;
            last=pos;velocity=v;yaw=angle;omega=spin;rise=h;
        }
        t.Check(takeoffs==1 && throws==1 && landings==1 && !a.IsDead,"载具经两次转风仅卷入、甩出、落地各一次");
        t.Check(launch<.45f && airStep<.75f && interpolation<.0001f,$"接续地面速度，转风不中断帧间插值 {launch:F3}/{airStep:F3}/{interpolation:F5}");
        t.Check(escape<.35f && turn<.6f && up<10,$"离柱瞬间接续水平、角及垂向速度 {escape:F3}/{turn:F3}/{up:F3}");
        t.Check(ground<.13f && Abs(Wrap(a.BodyAngle-heading))>.2f &&
            Abs(Wrap(a.TurretAngle-a.BodyAngle-turret))<.001f,"触地时接管朝向并保留炮塔夹角");
        Advance(w,62);
        t.Check(!a.LiftedByVortex && a.RenderVortexPose(1)==default && Abs(Wrap(a.BodyAngle-heading))>.2f,
            "回正后不会突然转回起飞朝向");

        // 先让步进中的自行运动与滑移共存，再关闭地面控制。对照同起点无初速车辆。
        w=Scene(WeatherType.Tornado);
        Advance(w,24);
        a=w.Spawn("gtnk",0,17,16.5f,2,400);
        a.BeginWorldStep();
        a.SetPosition(17+2*Tick,16.5f);
        a.Slip.Step(w.Vortex,At(a),.16f,3.5f,true);
        var expected=a.Slip.Velocity+new Vector2(2,0);
        var initial=new VortexFlight(w.Vortex,At(a),3.5f,a,Tick);
        initial.Step(w.Vortex,Tick);
        t.Check(a.Slip.Moving && Vector2.Distance((initial.Position-At(a))/Tick,expected)<.26f,
            "卷吸第一步接入行驶速度与地面风滑合速度");

        (float Top,float PeakSpeed,float Tilt,float Range,float Final,float Rise,float Diff) Flight(string options,float mass=3.5f)
        {
            var scene=Scene(WeatherType.Tornado,Face("Tracks")+options);
            var u=scene.Spawn("gtnk",0,16.83f,16.17f,2,800);
            u.ConfigureSizeAndWeight(2,mass);
            Vector2 prev=At(u),origin=default;
            float top=0,speed=0,tilt=0,rising=0,cap=0;
            int steps=0;
            bool released=false;
            for(int k=0;k<560;k++)
            {
                scene.Update(Tick);
                if(u.CarriedByWind is not {} f)
                {
                    if(steps>0)return (top,speed,tilt,Vector2.Distance(At(u),origin),Wrap(u.BodyAngle),rising,top-cap);
                }
                else
                {
                    steps++;
                    if(steps==15)rising=f.Height;
                    if(f.Falling && !released){origin=prev;released=true;}
                    top=Max(top,f.Height);cap=f.HeightLimit;
                    speed=Max(speed,(At(u)-prev).Length()/Tick);
                    tilt=Max(tilt,Abs(f.Pitch)+Abs(f.Roll));
                }
                prev=At(u);
            }
            throw new Exception("未按时落地 "+options);
        }
        var normal=Flight("");var light=Flight("",1.5f);var heavy=Flight("",4.5f);
        t.Check(light.Top>normal.Top && normal.Top>heavy.Top && light.Rise>heavy.Rise,
            $"轻车更快升高，同一阵风峰值 {light.Top:F2}/{normal.Top:F2}/{heavy.Top:F2}");
        var calm=Flight("AirSwirl=0\nAirGust=0\nAirTilt=0\nAirSpeedLimit=.5\nKeepLandingHeading=no\nLandingScatter=0");
        t.Check(calm.PeakSpeed<.52f && calm.Tilt<.001f && Abs(calm.Final)<.001f &&
            normal.PeakSpeed>1 && normal.Tilt>.3f,"INI 限速、禁用倾斜与保留朝向");
        var drag=Flight("CoastDrag=4");var slow=Flight("AirDragSeconds=.6\nAirClimb=.9");
        t.Check(drag.Range<normal.Range && slow.Rise<normal.Rise && slow.Top<normal.Top,"INI 控制卷升惯性和抛出阻力");
        var legacy=Flight("VehicleMomentum=no\nAirTilt=0\nAirSpeedLimit=.5");
        t.Check(legacy.PeakSpeed>1 && legacy.Tilt>.3f && Abs(legacy.Final)<.001f,"关闭载具惯性沿用原轨迹");
        var extreme=Flight("AirClimb=4\nAirDragSeconds=.04\nCarrySeconds=.25\nFallSeconds=3");
        t.Check(extreme.Diff<.01f && extreme.Top>0 && float.IsFinite(extreme.Range),"短促卷升与低重力组合的惯性上冲不穿过升限");
        foreach(int direction in new[]{0,2,4,6})
        {
            var map=Scene(WeatherType.Tornado,Face("Side"));
            var edge=new Vector2(direction==2?31.35f:.65f,direction==4 ? 31.35f : .65f);
            if(!map.Vortex.RequestSite(map,WeatherType.Tornado,edge))throw new Exception("边界样本");
            map.WindDirection=direction;
            var tank=map.Spawn("gtnk",0,edge.X,edge.Y,2,400);
            tank.ConfigureSizeAndWeight(2,3.5f);
            var before=edge;
            float largest=0,offset=0;
            int caught=0;
            for(int i=0;i<245;i++)
            {
                map.Update(Tick);
                if(tank.CarriedByWind is {} held)
                {
                    caught++;
                    offset=Max(offset,Vector2.Distance(held.Position,At(tank)));
                }
                if(caught>0)largest=Max(largest,Vector2.Distance(before,At(tank)));
                if(caught>0 && !tank.LiftedByVortex)break;
                before=At(tank);
            }
            t.Check(caught>145 && !tank.LiftedByVortex && offset<.001f && largest<.32f &&
                map.Vortex.OnMap(map,At(tank)),$"地图边缘的卷吸和抛落保持连续 {direction} / {caught} / {offset:F2} / {largest:F2}");
        }
        WindFigures(t);
        WindLosses(t);
    }

    private static void WindFigures(TestRunner t)
    {
        // 兼容未启用捕获必死的自定义天气。
        var w=Scene(WeatherType.Tornado,"FatalInfantry=no");
        var u=w.Spawn("gi",0,16.75f,16.5f,2,400);
        int id=u.Id,covered=0,swaps=0;
        bool valid=true,original=false,sawFall=false;
        var last=default(WindFigurePose);
        for(int k=0;k<300;k++)
        {
            w.Update(Tick);
            var p=u.AirFigure(1);
            if(!u.LiftedByVortex)
            {
                valid&=p==default;
                if(swaps>0)break;
                continue;
            }
            var between=u.AirFigure(.5f);
            valid&=p.Figure>=last.Figure && p.Time>last.Time && Abs(between.Time-.5f*(p.Time+last.Time))<.0001f &&
                between.Dust is >=0 and <=1 && p.Land>=last.Land && float.IsFinite(p.Turn);
            if(p.Figure==WindFigure.Soldier)original=true;
            if(p.Figure==WindFigure.Covered){covered++;valid&=p.Dust>.99f;}
            if(p.Figure==WindFigure.Tumbling && last.Figure!=p.Figure)swaps++;
            if(u.CarriedByWind!.Falling)sawFall=true;
            last=p;
        }
        t.Check(valid && original && covered>=2 && swaps==1,"同一时钟先遮盖原步兵，再切换唯一通用动作");
        t.Check(sawFall && last.Land>.98f && Abs(IEEERemainder(last.Turn,Tau))<.08f && u.AirFigure(.5f)==default,
            "步兵落地前收姿，清除通用动作");
        t.Check(!u.IsDead && u.Hp is >0 and <400 && w.Units.Count(x=>x.Id==id)==1 && !u.LiftedByVortex,
            "关闭捕获必死后原步兵按原规则落地");

        WindFigurePose At(string type,string options,int steps)
        {
            var scene=Scene(WeatherType.Tornado,options);
            var unit=scene.Spawn(type,0,16.6f,16.45f,2,400);
            for(int k=0;k<30 && !unit.LiftedByVortex && !unit.IsDead;k++)scene.Update(Tick);
            Advance(scene,steps-1);
            if(unit.LostInVortex)return scene.WindLosses.Single(l=>l.Id==unit.Id).RenderFigure(1);
            if(!unit.LiftedByVortex)throw new Exception("动画样本没有被卷起 "+type);
            return unit.AirFigure(1);
        }
        t.Check(At("gi","TumbleInfantry=no",26)==default && At("gi","TumbleExclude=GI",26)==default &&
            At("adog","",26)==default && At("dog","",26)==default && At("gtnk","",26)==default,
            "关闭动作、名单排除、两类警犬与装甲车辆均不画通用人物");
        t.Check(At("gi","TumbleVeil=.5",15).Figure==WindFigure.Covered &&
            At("cons","",15).Figure==WindFigure.Tumbling &&
            Abs(At("gi","TumbleRate=1.6",40).Turn)>Abs(At("gi","TumbleRate=.4",40).Turn),
            "INI 控制交接时刻和翻转速率，不同兵种共用姿态");
        w=Scene(WeatherType.FireWhirl);
        u=w.Spawn("gi",0,16.5f,16.5f,2,75);
        int ashes=0,drops=0;
        bool tumbling=false;
        for(int k=0;k<265;k++)
        {
            w.Update(Tick);
            tumbling |= w.WindLosses.Any(l=>l.Id==u.Id && l.RenderFigure(1).Figure==WindFigure.Tumbling && l.Fire>0);
            ashes+=w.VortexImpacts.Count(q=>q.Kind==VortexContact.Ash && q.Object==u.Id);
            drops+=w.VortexImpacts.Count(q=>q.Kind==VortexContact.Drop && q.Object==u.Id);
        }
        t.Check(tumbling && u.LostInVortex && ashes==1 && drops==0 && u.AirFigure(0)==default && w.WindLosses.Count==0,
            "火龙卷里边翻滚边着火，空中成灰后不再画人物或追加落地");
    }
}
#endif
