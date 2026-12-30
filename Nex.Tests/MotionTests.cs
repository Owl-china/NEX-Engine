#if NEX_BETA
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Nex.Core;

namespace Nex.Tests;

internal static class MotionTests
{
    /// <summary>
    /// β 专属覆盖文件 rules\rulesmd.beta.ini 里的速度 / 车体转速必须是原版 rulesmd.ini 的值，
    /// 这里逐条核对，防止以后有人顺手改回「手感值」而没留记录。
    /// </summary>
    public static void Run(TestRunner t)
    {
        var text = ReadBetaRules();
        t.Check(text is not null, "β 专属覆盖文件 rules\\rulesmd.beta.ini 存在");
        if (text is null)
            return;

        var sections = UnitRules.ParseSections(text);

        t.Equal("6", SectionValue(sections, "HTNK", "Speed"), "犀牛速度按原版 6");
        t.Equal("5", SectionValue(sections, "HTNK", "ROT"), "犀牛车体转速按原版 ROT 5");
        t.Equal("4", SectionValue(sections, "APOC", "Speed"), "天启速度按原版 4");
        t.Equal("40", SectionValue(sections, "DRON", "ROT"), "恐怖机器人车体转速按原版 ROT 40");
        t.Equal("40", SectionValue(sections, "SQD", "ROT"), "乌贼车体转速按原版 ROT 40");
        t.Equal("15", SectionValue(sections, "HIND", "Speed"), "雌鹿速度按原版 15");
        t.Equal("2", SectionValue(sections, "SPYP", "ROT"), "侦察机车体转速按原版 ROT 2");
        t.Equal("9", SectionValue(sections, "LUNR", "Speed"), "登月火箭兵速度按原版 9");
        t.Equal("7", SectionValue(sections, "GTNK", "Speed"), "灰熊速度按原版 7");
        t.Equal("5", SectionValue(sections, "GTNK", "ROT"), "灰熊车体转速按原版 ROT 5");
        t.Equal("10", SectionValue(sections, "FV", "Speed"), "多功能步兵车速度按原版 10");
        t.Equal("5", SectionValue(sections, "ROBO", "ROT"), "机器人坦克车体转速按原版 ROT 5");

        // 验证实际载入后的单位制。每圈 256 个方向，运动时钟为每秒 45 帧。
        var shared = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "rules", "rulesmd.ini"));
        UnitRules.LoadFromIni(shared);
        InfantryRules.LoadFromIni(shared);
        UnitRules.LoadFromIni(text);
        t.EqualFloat(15f * 45f / 256f, UnitRules.Get("htnk")!.Speed, "犀牛每帧前进 15 个距离单位");
        t.EqualFloat(40f, UnitRules.Get("sqd")!.Rot, "乌贼 ROT 40");
        t.EqualFloat(2531.25f, UnitCatalog.BodyTurnRateFor("sqd"), "乌贼转速按 40/256 圈换算");
        t.EqualFloat(632.8125f, UnitCatalog.BodyTurnRateFor("zep"), "基洛夫转速按 10/256 圈换算");
        t.EqualFloat(17f * 45f / 256f, UnitRules.Get("gtnk")!.Speed, "灰熊每帧前进 17 个距离单位");
        t.EqualFloat(316.40625f, UnitCatalog.BodyTurnRateFor("gtnk"), "灰熊车体转速");
        t.EqualFloat(316.40625f, UnitCatalog.BodyTurnRateFor("robo"), "机器人坦克车体转速");
        CheckOrders(t, text);
    }

    private static string? SectionValue(Dictionary<string, Dictionary<string, string>> sections,
        string name, string key)
    {
        if (!sections.TryGetValue(name, out var section))
            return null;

        return section.TryGetValue(key, out var value) ? value : null;
    }

    /// <summary>先找当前工作目录，再找程序输出目录——和引擎加载规则时的顺序一致。</summary>
    internal static string? ReadBetaRules()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.CurrentDirectory, "rules", "rulesmd.beta.ini"),
            Path.Combine(AppContext.BaseDirectory, "rules", "rulesmd.beta.ini"),
        };

        foreach (var path in candidates)
            if (File.Exists(path))
            {
                var snapshot = Path.Combine(Path.GetDirectoryName(path)!, "OriginalUnits.beta.ini");
                var data = OriginalUnits.Compose(File.ReadAllText(snapshot), File.ReadAllText(path));
                return string.Join("\n", data.Sections.Select(section => "[" + section.Key + "]\n" +
                    string.Join("\n", section.Value.Select(pair => pair.Key + "=" + pair.Value))));
            }

        return null;
    }

    private static void CheckOrders(TestRunner t, string beta)
    {
        InfantryRules.LoadFromIni(beta);
        t.EqualFloat(1.7578125f, InfantryRules.Get("gi")!.Speed, "步兵也按整距离单位换算");
        t.EqualFloat(5.2734375f, UnitRules.Get("asw")!.Speed, "反潜机覆盖旧版速度");
        t.EqualFloat(63.28125f, UnitCatalog.BodyTurnRateFor("carrier"), "航母保留低 ROT");
        t.EqualFloat(189.84375f, UnitCatalog.BodyTurnRateFor("orca_cv"), "舰载机跟随陆基型");
        t.EqualFloat(316.40625f, UnitCatalog.TurretTurnRateFor("robo"), "覆写共用表的炮塔转速");
        t.EqualFloat(0f, UnitCatalog.TurretTurnRateFor("dest"), "无炮塔船只没有独立转速");

        foreach (var fps in new[] { 30, 60, 144 })
        {
            var world = new GameWorld(40, 40);
            var tank = world.Spawn("gtnk", 0, 10.5f, 10.5f, 0f);
            world.OrderMove(tank, 30.5f, 10.5f);
            var dt = 1f / fps;
            for (var i = 0; i < fps; i++)
                tank.Update(dt);
            float oneSecond = tank.HasDrive ? 10.5f + 2.98828125f * (1 - .55f / 2) : 13.48828125f;
            t.Check(MathF.Abs(tank.X - oneSecond) < 0.001f && !tank.NeedsDetour,
                $"{fps} Hz 直线行驶一秒的位移正确，且未误判卡住");
            world.OrderMove(tank, 3.5f, 10.5f);
            var x = tank.X;
            int frames = 0;
            while (tank.X >= x && frames < fps)
            {
                tank.Update(dt);
                frames++;
            }
            // The new pivot finishes before the first powered tick. Compare the
            // heading time separately from that first displacement.
            int turnFrames = tank.HasDrive ? frames - 1 : frames;
            t.Check(MathF.Abs(turnFrames * dt - 180f / 316.40625f) <= dt + 0.001f,
                $"{fps} Hz 反向改令后在一帧误差内完成掉头");
        }

        var arena = new GameWorld(32, 32);
        var gun = arena.Spawn("gtnk", 0, 12.5f, 12.5f, 0f);
        var rear = arena.Spawn("cons", 1, 9.5f, 12.5f, 0f);
        var other = arena.Spawn("cons", 1, 10.5f, 12.5f, 0f);
        var units = new[] { gun };
        const float step = 1f / 60f;
        int first = 0;
        for (var i = 1; i <= 60; i++)
        {
            arena.OrderAttack(units, rear);
            gun.Update(step);
            if (gun.TakePendingShot() == rear)
            {
                first = i;
                break;
            }
        }
        t.Check(first is 32 or 33, "连续点后方目标，炮塔进入 11.25 度射界才发射");
        t.EqualFloat(0f, gun.BodyAngle, "炮塔独立转动，车体保持朝向");
        gun.Stop();
        gun.Update(gun.AttackCooldown * 0.5f);
        arena.OrderAttack(units, other);
        gun.Update(step);
        t.Check(gun.TakePendingShot() is null, "停火再换目标不能跳过装填");
        gun.Update(gun.AttackCooldown * 0.5f);
        t.Check(gun.TakePendingShot() == other, "换目标不重置已经完成的装填进度");

        var soldier = arena.Spawn("gi", 0, 8.5f, 12.5f, 0f);
        for (var i = 0; i < 16; i++)
        {
            soldier.Attack(other);
            soldier.Update(step);
        }
        t.Check(soldier.TakePendingShot() == other, "步兵连续点同一目标不会重置抬枪动画");
        t.Check(!arena.Spawn("amcv", 0, 5.5f, 5.5f, 0f).HasTurret, "基地车不会因有车体转速而生成炮塔");

        try
        {
            UnitRules.LoadFromIni("[NexMotion]\nFramesPerSecond=15\n[GTNK]\nSpeed=100\nROT=5\nTurret=yes\nTurretROT=8\n");
            t.EqualFloat(255f * 15f / 256f, UnitRules.Get("gtnk")!.Speed, "极值速度每帧上限 255");
            t.EqualFloat(105.46875f, UnitCatalog.BodyTurnRateFor("gtnk"), "15 帧运动基准下的车体转速");
            t.EqualFloat(168.75f, UnitCatalog.TurretTurnRateFor("gtnk"), "自定义炮塔转速独立生效");
        }
        finally
        {
            UnitRules.LoadFromIni(beta);
        }
    }
}
#endif
