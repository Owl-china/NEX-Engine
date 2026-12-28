#if NEX_BETA
using System;
using System.Linq;
using System.Numerics;
using Nex.Core;

namespace Nex.Tests;

internal static partial class VortexInteractionTests
{
    // 通过正式的规则读取路径固定触地面，不在模拟里提供测试专用的姿态或伤害分支。
    private static string Face(string face) => string.Concat(new[]{"Nose","Roof","Side","Rear","Tracks"}
        .Select(key=>$"Landing{key}Weight={(key==face ? 1 : 0)}\n"));

    private static void WindLanding(TestRunner t)
    {
        WeatherEvents.Reset();
        var rule=WeatherEvents.Find(WeatherType.Tornado)!.Impact;
        var bins=new int[Enum.GetValues<VortexLanding>().Length];
        Config("[Weather.Tornado]\nLandingNoseWeight=120\nLandingRoofWeight=-3\nLandingScatter=99\nSettleSeconds=0\nLandingBounce=29");
        var limited=WeatherEvents.Find(WeatherType.Tornado)!.Impact;
        t.Check(limited.LandingNoseWeight==100 && limited.LandingRoofWeight==0 &&
            limited.LandingScatter==12 && limited.SettleSeconds==.1f && limited.LandingBounce==16,
            "越界权重、抖动角和触地响应按配置边界限幅");
        WeatherEvents.Reset();
        var sampleUnit=new GameWorld(10,10).Spawn("gtnk",0,4,4,1,400);
        var replay=new GameWorld(10,10).Spawn("gtnk",0,4,4,1,400);
        bool matches=true;
        const int samples=20000;
        for(int i=0;i<samples;i++)
        {
            uint sample=sampleUnit.VortexSample(3,(i+1)*Tick);
            matches&=sample==replay.VortexSample(3,(i+1)*Tick);
            bins[(int)VortexFlight.SelectLanding(rule,sample)]++;
        }
        t.Check(matches && bins[0]==0,"同单位多次甩出分别抽取，可重放");
        foreach(var (face,chance) in new[]{(VortexLanding.Nose,.15),(VortexLanding.Roof,.1),
            (VortexLanding.LeftSide,.175),(VortexLanding.RightSide,.175),(VortexLanding.Rear,.1),(VortexLanding.Tracks,.3)})
            t.Check(Math.Abs(bins[(int)face]/(double)samples-chance)<.012,$"坦克落姿分布 {face} {bins[(int)face]}/{samples}");

        (Unit Unit,VortexLanding Landing,float Damage) Drop(string key,string extra="",int hp=400,
            bool invulnerable=false,bool clear=false,int prefix=0)
        {
            string label=key+" "+extra+" "+hp;
            var w=Scene(WeatherType.Tornado,Face(key)+extra);
            for(int i=0;i<prefix;i++)w.Spawn("gi",0,1.5f+i,1.5f,1);
            var u=w.Spawn("gtnk",0,16.5f,16.5f,1,hp);
            u.ConfigureSizeAndWeight(2,3.5f);
            u.IsInvulnerable=invulnerable;
            VortexFlight? flight=null;
            VortexLanding? pick=null;
            bool noEarlyCrash=true,stable=true;
            for(int k=0;k<310;k++)
            {
                w.Update(Tick);
                if(u.CarriedByWind!=null)flight=u.CarriedByWind;
                if(flight is not { Falling:true })continue;
                if(pick==null && clear){w.SetWeather(WeatherType.Clear,0);w.Weather.SnapToTarget();}
                pick??=flight.Landing;
                stable&=pick==flight.Landing;
                var hit=w.VortexImpacts.SingleOrDefault(x=>x.Kind==VortexContact.Drop && x.Object==u.Id);
                if(hit.Kind!=VortexContact.Drop)
                {
                    noEarlyCrash&=!flight.ExplodesOnLanding && !u.IsDead && u.Hp==hp;
                    continue;
                }
                var face=hit.Landing;
                t.Check(noEarlyCrash && stable && face==pick && flight.Height==0 && !u.LiftedByVortex,
                    "仅触地判伤且空中不换姿态 "+label);
                var orientation=VehiclePose.Rotation(u.BodyAngle+flight.Yaw,flight.Pitch,flight.Roll);
                var down=face switch
                {
                    VortexLanding.Nose=>Vector3.UnitX, VortexLanding.Rear=>-Vector3.UnitX,
                    VortexLanding.Roof=>Vector3.UnitZ, VortexLanding.LeftSide=>-Vector3.UnitY,
                    VortexLanding.RightSide=>Vector3.UnitY, _=>-Vector3.UnitZ
                };
                t.Check(Vector3.TransformNormal(down,orientation).Z<-.95f,"模型与实际先着地的一面一致 "+face);
                float damage=flight.Damage;
                t.Check(hit.Power==(flight.ExplodesOnLanding ? Math.Max(hp,damage) : damage) &&
                    u.Hp==(invulnerable ? hp : Math.Max(0,hp-hit.Power)),"落地仅扣一次血 "+label);
                if(u.IsDead)
                {
                    t.Check(!u.RightingAfterVortex && u.LethalHit?.Origin.Cause==DeathCause.VortexImpact &&
                        w.UnitsLost(0)==1,"坠毁只计一次损失，不回正 "+label);
                    return (u,face,damage);
                }
                t.Check(u.RightingAfterVortex==(face!=VortexLanding.None) && !u.Suspended &&
                    w.HasVehicleAt((int)u.X,(int)u.Y),"幸存者触地当步恢复控制和占格 "+label);
                var start=u.RenderVortexPose(0);
                t.Check(face==VortexLanding.None || start.Contact==1 && start.Pitch==flight.Pitch && start.Roll==flight.Roll,
                    "保留首次触地姿态 "+label);
                var f=WeatherEvents.Find(WeatherType.Tornado)!.Impact;
                float maxBounce=0;
                int steps=0;
                while(u.RightingAfterVortex && steps<190)
                {
                    w.Update(Tick);
                    maxBounce=MathF.Max(maxBounce,u.RenderVortexPose(.5f).Bounce);
                    steps++;
                }
                t.Check((face==VortexLanding.None || MathF.Abs(steps*Tick-f.SettleSeconds)<Tick+.0001f &&
                    (maxBounce>0)==(f.LandingBounce>0)) && u.RenderVortexPose(1)==default &&
                    !u.RightingAfterVortex && !u.IsFlipped && !u.LiftedByVortex,"回正有界且不留倾角 "+label);
                if(clear)
                {
                    var from=new Vector2(u.X,u.Y);
                    w.OrderMove(u,26.5f,26.5f);
                    t.Check(u.HasPath && u.State==UnitState.Moving,"停风后当步响应新指令");
                    Advance(w,144+100);
                    t.Check(Vector2.Distance(from,new(u.X,u.Y))>.2f,"停风仍能回正并继续移动");
                }
                return (u,face,damage);
            }
            throw new InvalidOperationException("缺少落地事件 "+label);
        }

        var nose=Drop("Nose");
        var roof=Drop("Roof");
        t.Check(nose.Landing==VortexLanding.Nose && roof.Landing==VortexLanding.Roof &&
            nose.Unit.IsDead && roof.Unit.IsDead,"车头扎地和炮塔倒扣同为触地瞬毁");
        var rear=Drop("Rear");
        var side=Drop("Side",clear:true);
        var tracks=Drop("Tracks");
        t.Check(side.Landing is VortexLanding.LeftSide or VortexLanding.RightSide &&
            rear.Landing==VortexLanding.Rear && tracks.Landing==VortexLanding.Tracks &&
            side.Unit.Hp==rear.Unit.Hp && rear.Unit.Hp==tracks.Unit.Hp &&
            rear.Unit.Hp==400-nose.Damage && nose.Damage==roof.Damage,"侧面、车尾、底盘均保持原落差伤害");
        var opposite=side.Landing;
        for(int i=1;i<=10 && opposite==side.Landing;i++)opposite=Drop("Side",prefix:i).Landing;
        t.Check(opposite!=side.Landing,"左右两侧实测均能回正");
        t.Check(Drop("Side",hp:1).Unit.IsDead,"侧着陆仍可能因血量不足被落差伤害击毁");
        t.Check(Drop("Roof",invulnerable:true).Unit.Hp==400,"倒扣不会绕过无敌保护");
        var spared=Drop("Nose","NoseCrash=no\nLandingBounce=0\nSettleSeconds=.25");
        var roofSafe=Drop("Roof","RoofCrash=no\nLandingScatter=12");
        t.Check(spared.Unit.Hp==tracks.Unit.Hp && roofSafe.Unit.Hp==tracks.Unit.Hp,
            "两种瞬毁可分别关闭，改为落差伤害和回正");
        var safe=Drop("Nose","RandomLanding=no");
        var zero=Drop("None");
        t.Check(safe.Landing==VortexLanding.None && zero.Landing==VortexLanding.Tracks &&
            safe.Unit.Hp==tracks.Unit.Hp && zero.Unit.Hp==tracks.Unit.Hp,"关闭抽取和零权重安全回退");
        var repeated=Scene(WeatherType.Tornado,Face("Side")+"LiftCooldown=0\nSettleSeconds=3\nThrowDistance=0\nCarrySeconds=.75");
        var again=repeated.Spawn("gtnk",0,16.5f,16.5f,1,400);
        again.ConfigureSizeAndWeight(2,3.5f);
        int lifts=0,landings=0;
        for(int i=0;i<360 && lifts<2;i++)
        {
            repeated.Update(Tick);
            lifts+=repeated.VortexImpacts.Count(x=>x.Kind==VortexContact.Lift && x.Object==again.Id);
            landings+=repeated.VortexImpacts.Count(x=>x.Kind==VortexContact.Drop && x.Object==again.Id);
        }
        t.Check(lifts==2 && landings==1 && again.LiftedByVortex && !again.RightingAfterVortex,
            "零冷却再度卷起立即结束旧回正动作，未重复结算落地");
        WeatherEvents.Reset();
    }
}
#endif
