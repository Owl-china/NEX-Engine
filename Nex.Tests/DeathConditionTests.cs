#if NEX_BETA
using System;
using System.IO;
using Nex.Core;

namespace Nex.Tests;

internal static class DeathConditionTests
{
    private const string Ini = """
        [DeathConditions]
        Enabled=yes
        Order=Overkill,Flak,High,Low
        [Overkill]
        Type=Fixed
        MinOverkill=0.5
        Modes=D
        [Flak]
        Type=Fixed
        Unit=orca
        Cause=Shell
        Source=htk
        Weapon=FlakGun
        Warhead=SA
        Projectile=Bullet
        Direction=Port,Starboard
        MinDamageRatio=0.5
        MaxDamage=150
        MinAltitude=1.0
        Modes=B
        HitWing=Near
        [High]
        Type=Fixed
        MinAltitude=1.0
        Modes=I:1,J:3
        [Low]
        Type=Fixed
        MaxAltitude=1.0
        Modes=H
        """;

    private static Unit Plane(int id=72,int ticks=40)
    {
        var u = new Unit(id,"orca",Scenario.PlayerOwner,6,6,4,150);
        u.ConfigureAircraft(3,1,1);
        u.TakeOff();
        for (int i=0;i<ticks;i++) u.Update(.05f);
        u.SetBodyAngle(0);
        return u;
    }

    internal static void Run(TestRunner t)
    {
        string? original = DeathConditions.CurrentText;
        try
        {
            DeathConditions.LoadText(Ini);
            var killer=new Unit(3,"htk",Scenario.PlayerOwner,20,24,2,150);
            var u=Plane();
            var shell=new Shell(u.X,u.Y-3,150,.01f,u,shooter:killer,
                projectile:new ProjectileRule {Kind=ProjectileKind.Bullet},warhead:new WarheadRule {Name="SA"})
                { FiredWeapon="FlakGun" };
            var world=new GameWorld(32,32);
            var hit=DamageOrigin.FromShell(shell,false);
            world.DamageUnit(u,10,killer,new DamageOrigin(DeathCause.Nuclear));
            world.DamageUnit(u,150,killer,hit);
            t.Check(u.DeathTypeId=="B" && u.MatchedDeathRule=="Flak" && u.HitWingSign==1 &&
                u.LethalHit?.Direction==HitDirection.Port,"致命一击按弹道发射点与弹种、来源、武器、弹头选定左翼");
            u.Update(.32f);
            t.Check(u.Detached(AirPart.Port) && !u.Detached(AirPart.Starboard),"条件判定实际驱动首个断翼位置");
            var right=Plane();
            right.TakeDamage(150,killer,hit with { Point=(right.X,right.Y+3) });
            t.Check(right.HitWingSign==-1 && right.DeathTypeId=="B","右侧来袭选择右侧断翼");
            var splash=Plane();
            shell.TargetX=splash.X;
            shell.TargetY=splash.Y+1;
            splash.TakeDamage(150,killer,DamageOrigin.FromShell(shell,true));
            t.Check(splash.MatchedDeathRule=="High" && splash.LethalHit?.Direction==HitDirection.Starboard,
                "范围伤害按爆心判断，直击条件不会误触");
            var excessive=Plane();
            excessive.TakeDamage(100);
            excessive.TakeDamage(125,killer,hit);
            t.Check(excessive.DeathTypeId=="D" && excessive.LethalHit?.Overkill==.5f,
                "过量比例按致死前耐久计算，先匹配规则优先");
            var low=Plane(ticks:2);
            low.TakeDamage(150);
            t.Check(low.DeathTypeId=="H","低空另选死亡类型");
            var preview=Plane();
            preview.SetCrashPreview(CrashKind.Glide);
            preview.TakeDamage(400,killer,hit);
            t.Check(preview.DeathTypeId=="A" && preview.MatchedDeathRule==null,"指定预览不受战斗条件干扰");
            var ground=new Unit(9,"gtnk",Scenario.PlayerOwner,1,1,2,150);
            ground.TakeDamage(225,killer,hit);
            t.Check(ground.ActiveDeath==null,"固定翼规则不影响地面单位");

            var weighted=Plane();
            weighted.TakeDamage(150);
            int j=0;
            for (uint seed=0;seed<4;seed++)
                if (DeathConditions.Resolve(weighted,"orca",true,false,seed,null).Item1=="J") j++;
            t.Check(j==3 && weighted.DeathTypeId==splash.DeathTypeId,"权重命中比例与同编号重放一致");

            foreach(string invalid in new[]{Ini.Replace("J:3","J:0"),Ini.Replace("Warhead=","Warp="),
                Ini.Replace("Modes=B","Modes=Unknown"),Ini.Replace("MaxDamage=150","MaxDamage=-1")})
            {
                bool rejected=false;
                try { DeathConditions.LoadText(invalid); } catch (InvalidDataException) { rejected=true; }
                t.Check(rejected && DeathConditions.CurrentText==Ini,"错误条件不能覆盖已加载规则");
            }
            DeathConditions.LoadText(Ini.Replace("Modes=B","Modes=I"));
            var changed=Plane();
            changed.TakeDamage(150,killer,hit);
            t.Check(changed.DeathTypeId=="I","替换 INI 触发同一命中条件的新模式");
            DeathConditions.LoadText(Ini.Replace("Enabled=yes","Enabled=no"));
            var off=Plane();
            off.TakeDamage(150,killer,hit);
            t.Check(off.MatchedDeathRule==null && off.HitWingSign==0,"INI 开关关闭后回退机型配置");
        }
        finally { DeathConditions.LoadText(original); }
    }
}
#endif
