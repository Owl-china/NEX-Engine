#if NEX_BETA
using System;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class UnitHealthBarTests
{
    internal static void Run(TestRunner t)
    {
        var style = new UnitBarStyle();
        var tank = new Unit(1, "gtnk", 0, 10, 10, 1);
        var infantry = new Unit(2, "gi", 0, 10, 10, 1);
        var ship = new Unit(3, "dest", 0, 10, 10, 1);
        ship.ConfigureTransport(true, 0);
        var helicopter = new Unit(4, "shad", 0, 10, 10, 1);
        helicopter.ConfigureAircraft(3, 1, 1);
        helicopter.ConfigureHelicopter(true);
        UnitBarLayout Layout(Unit u, float zoom = 1, float altitude = 0) =>
            style.Place(u, (122.8f, 311.2f), zoom, altitude, 30);
        var initial = Layout(tank);
        t.Equal(123, initial.Center, "中心按逻辑脚点取整");
        t.Equal(311 - (int)style.VehicleHeight - style.Gap - UnitBarArt.Height, initial.Top, "车体固定高度");
        t.Equal(1 + initial.Left + initial.Width + UnitBarArt.Cap, initial.RightSlot, "号牌紧邻外框");
        tank.TakeDamage(62);
        tank.ApplyBlast(tank.Weight * Unit.FlipImpulse * .5f, 9, 9);
        tank.ConfigureTransport(false, 6);
        tank.Cargo.Add(infantry);
        for (int n = 0; n < Unit.Facings; n++)
        {
            tank.SetBodyAngle(MathF.Tau * n / Unit.Facings);
            t.Equal(initial, Layout(tank), "受损、倾斜、载员及转向不影响主条 " + n);
        }
        var foot = Layout(infantry);
        infantry.ConfigureHover(true);
        t.Equal(foot, Layout(infantry), "游泳步兵不叠加悬浮车高度");
        t.Equal((int)style.ShipHeight, 311 - style.Gap - UnitBarArt.Height - Layout(ship).Top, "舰船以水面为基准");
        t.Equal(90, Layout(helicopter, 2).Top - Layout(helicopter, 2, 1.5f).Top, "只计一次真实飞行高度");
        var airborne = Layout(helicopter, 2, 1.5f);
        helicopter.SelectWeapon(AircraftWeaponKind.Air);
        t.Equal(airborne, Layout(helicopter, 2, 1.5f), "切换弹种不挪动外框");
        tank.ConfigureHover(true);
        t.Equal((int)(Unit.HoverHeight * 30), initial.Top - Layout(tank).Top, "悬浮车只计固定离地高度");
        tank.ConfigureHover(false);
        foreach (float zoom in new[] { .5f, 1f, 1.2f, 2f })
        {
            var bar = Layout(tank, zoom);
            var moved = style.Place(tank, (422.8f, 181.2f), zoom, 0, 30);
            t.Equal(bar with { Center = bar.Center + 300, Top = bar.Top - 130, FeetY = bar.FeetY - 130 }, moved, "平移跟随 " + zoom);
            t.Equal(initial.Width, bar.Width, "缩放时宽度固定 " + zoom);
            t.Equal(initial, Layout(tank), "镜头折返无位置残留 " + zoom);
        }
        t.Check(initial.Filled(0) == 0 && initial.Filled(.0001f) == 1 &&
            initial.Filled(.9999f) == initial.Width - 1 && initial.Filled(1) == initial.Width,
            "存活与满血边界不会误读");
        t.Check(style.Band(.25f) == 0 && style.Band(.251f) == 1 && style.Band(.5f) == 1 &&
            style.Band(.501f) == 2, "红黄绿分界与默认选兵图标一致");

        var lower = style.Apply(UnitRules.ParseSections("[UnitHealthBar]\nWidth=47\nGap=8\nHeight.GTNK=51"));
        var upper = lower.Apply(UnitRules.ParseSections(
            "[UnitHealthBar]\nGap=200\nVehicleHeight=NaN\nHeight.gtnk=bad\nWarningPercent=60\nCriticalPercent=30"));
        var changed = upper.Place(tank, (123, 311), 1, 0, 30);
        t.Check(changed.Width == 46 && upper.Gap == 24 && upper.VehicleHeight == style.VehicleHeight &&
            changed.Top == 311 - 51 - 24 - UnitBarArt.Height && changed.Center == 123 &&
            upper.Band(.28f) == 0 && upper.Band(.55f) == 1, "INI 覆盖影响实算布局、分档，坏值保留上一层");
        t.Equal(initial, Layout(tank), "覆盖不污染默认配置");
        foreach (int width in new[] { 24, 40, 46, 80 })
        {
            var atlas = UnitBarArt.Rasterize(width);
            int stride = width + UnitBarArt.Cap * 2;
            t.Equal(stride * UnitBarArt.Height * UnitBarArt.Rows * 4, atlas.Length, "RGBA 图集 " + width);
            int alarm = (UnitBarArt.AlarmTrack * UnitBarArt.Height + 4) * stride * 4;
            t.Check(atlas[alarm + 4] == 255 && atlas[alarm + (stride - 2) * 4] == 255,
                "红色警示角不占用血量填充 " + width);
            for (int row = 0; row <= UnitBarArt.AlarmTrack; row++)
            {
                int pixel = ((row * UnitBarArt.Height + 3) * stride + UnitBarArt.Cap) * 4;
                t.Check(atlas[pixel + 3] == 255 && atlas[pixel + width / 2 * 4 + 1] < atlas[pixel + 1] &&
                    atlas[row * UnitBarArt.Height * stride * 4 + 3] == 0, "刻度和透明切角 " + width + "/" + row);
            }
        }
        var variant = style.Apply(UnitRules.ParseSections(
            "[UnitHealthBar]\nHitHold=0.5\nHitFade=1\nRepairPreview=15\nColorPatterns=no\nCargoStyle=ribbon\nOreStyle=Readout\nPayloadStyle=Vector"));
        t.Check(variant.CargoStyle == LoadStyle.Ribbon && variant.OreStyle == LoadStyle.Readout &&
            variant.Payload == PayloadStyle.Vector && !variant.ColorPatterns && variant.RepairPreview == 10,
            "舱显和弹种可独立覆盖，维修窗口有限幅");
        t.Check(variant.HitAlpha(.49f) == 1 && variant.HitAlpha(1) == .5f &&
            variant.HitAlpha(1.5f) == 0 && variant.HitAlpha(float.PositiveInfinity) == 0, "按模拟秒停留和淡出");
        var disabled = variant.Apply(UnitRules.ParseSections(
            "[UnitHealthBar]\nHitHold=0\nHitFade=0\nPayloadStyle=99\nCargoStyle=bad\nRepairPreview=NaN"));
        t.Check(disabled.HitAlpha(0) == 0 && disabled.Payload == variant.Payload &&
            disabled.CargoStyle == variant.CargoStyle && disabled.RepairPreview == variant.RepairPreview,
            "关闭留痕，忽略非法模式和非有限预估时长");
        t.Equal(initial, variant.Place(tank, (122.8f, 311.2f), 1, 0, 30), "两套样式共享同一主框");
        var icons = UnitBadgeArt.Rasterize();
        t.Equal(7 * 9 * 4 * 9 * 4, icons.Length, "标记图集七列四行，新增宝石占第四行");
        t.Equal(22, UnitBadgeArt.Count, "原 21 个标记和独立的宝石标记");
        foreach (var mode in new[] { PayloadStyle.Silhouette, PayloadStyle.Vector })
            t.Check(UnitBadgeArt.Weapon(AircraftWeaponKind.Air, false, mode) !=
                UnitBadgeArt.Weapon(AircraftWeaponKind.Ground, false, mode) &&
                UnitBadgeArt.Weapon(AircraftWeaponKind.Ground, true, mode) == UnitBadge.Torpedo,
                "空地和反潜形状可辨 " + mode);
        // 弹仓状态共用同一组判定。自动切换后头顶读新弹仓，竖槽保留耗尽标志。
        {
            var air = new GameWorld(32,32);
            var fighter = air.Spawn("orca",Scenario.PlayerOwner,12.5f,12.5f,1);
            var testTarget = air.Spawn("smcv",Scenario.PlayerOwner+1,19.5f,12.5f,1);
            AmmoGauge Current() => AmmoGauge.For(fighter, fighter.WeaponKind, style.Payload);
            var first = Current();
            t.Check(first.Visible && first.Symbol==null && first.Ammo==first.Limit &&
                first.Weapon==UnitBadge.Bomb, "满仓显示炸弹和连续余量");
            foreach (int span in new[]{10,12,20,28,68})
                t.Check(UnitBadgeArt.MeterFill(0,2,span)==0 && UnitBadgeArt.MeterFill(1,2,span)==span/2 &&
                    UnitBadgeArt.MeterFill(2,2,span)==span && UnitBadgeArt.MeterFill(1,999,span)==1 &&
                    UnitBadgeArt.MeterFill(998,999,span)==span-1, "连续条的空、半、满和边界 " + span);
            air.OrderAttack([fighter],testTarget);
            for(int i=0; i<210 && fighter.GroundAmmo>0; i++) air.Update(1f/30);
            t.Check(AmmoGauge.For(fighter,AircraftWeaponKind.Ground,style.Payload).Symbol==UnitBadge.Empty &&
                Current().Weapon==UnitBadge.Missile && Current().Symbol==null, "空弹标志仅属于打空的弹仓");
            fighter.SelectWeapon(AircraftWeaponKind.Ground);
            t.Check(Current().Symbol==UnitBadge.Empty, "切回空仓时显示耗尽图标");
            fighter.Rearm();
            t.Check(Current().Symbol==null && Current().Ammo==first.Limit, "补弹完成恢复连续条");
            fighter.ConfigureInfiniteAmmo(true);
            t.Check(Current().Symbol==UnitBadge.Infinite, "无限弹不误判耗尽");
            t.Check(!AmmoGauge.For(tank,AircraftWeaponKind.Air,style.Payload).Visible, "非飞机不占弹药栏");
            int red=0,bright=0;
            for(int y=0;y<9;y++) for(int x=0;x<9;x++)
            {
                int n=(int)UnitBadge.Empty;
                int p=((n/UnitBadgeArt.Columns*9+y)*UnitBadgeArt.Width+n%UnitBadgeArt.Columns*9+x)*4;
                if(icons[p+3]==0) continue;
                if(icons[p+1]<130) red++; else bright++;
            }
            t.Check(red>=9 && bright>=5, "耗尽图标具有双色弹壳和斜杠");
        }
        byte[] texture = UnitBarArt.Rasterize(40);
        byte Red(int row, int x, int y) => texture[((row * 9 + y) * 46 + 3 + x) * 4];
        t.Check(Red(5, 2, 3) < Red(1, 2, 3) && Red(6, 1, 3) < Red(2, 1, 3) &&
            Red(7, 1, 3) < Red(8, 1, 3), "红色竖纹、黄色斜纹与维修、留痕分层");
        {
            // 使用独立世界与内置规则，不在早期测试中载入整套实战 INI。
            var repairWorld = new GameWorld(32, 32);
            var repairIfv = repairWorld.Spawn("fv", Scenario.PlayerOwner, 5.5f, 5.5f, 2f);
            var mechanic = repairWorld.Spawn("engineer", Scenario.PlayerOwner, 6.5f, 5.5f, 2f);
            var patient = repairWorld.Spawn("gtnk", Scenario.PlayerOwner, 8f, 5.5f, 2f, 400f);
            repairIfv.Cargo.Add(mechanic);
            mechanic.EnterTransport(repairIfv);
            repairIfv.RefreshIfvMode();
            t.Check(float.IsPositiveInfinity(patient.SecondsSinceHit), "未受击时无伤害留痕");
            patient.TakeDamage(200);
            t.EqualFloat(400, patient.HpBeforeLastHit, "留痕取实际扣血前耐久");
            t.EqualFloat(0, patient.SecondsSinceHit, "命中当步留痕计时归零");
            float damagedHp = patient.Hp;
            repairWorld.Update(.25f);
            float healedHp = patient.Hp;
            t.Check(healedHp > damagedHp, "工程师上车后对范围内友军实施维修");
            t.EqualFloat((healedHp - damagedHp) * 4, patient.ProjectedRepair(1), "预测采用实际 IFV 持续维修速率");
            t.EqualFloat(0, patient.ProjectedRepair(0), "零时长不预支维修");
            t.EqualFloat(patient.MaxHp - healedHp, patient.ProjectedRepair(500), "长时间预估不超过缺失耐久");
            t.EqualFloat(healedHp, patient.Hp, "重复读取预估不提前回血");
            t.EqualFloat(.25f, patient.SecondsSinceHit, "维修不重置受击时钟");
            patient.IsInvulnerable = true;
            patient.TakeDamage(20);
            t.EqualFloat(.25f, patient.SecondsSinceHit, "被无敌挡下的伤害不刷新留痕");
            patient.IsInvulnerable = false;
            patient.TakeDamage(15);
            t.EqualFloat(healedHp, patient.HpBeforeLastHit, "再次命中以最新耐久为起点");
            t.EqualFloat(0, patient.SecondsSinceHit, "再次命中重新计时");
            patient.SetPosition(20.5f, 20.5f);
            repairWorld.Update(.25f);
            t.EqualFloat(0, patient.ProjectedRepair(1), "离开维修半径后下一模拟步清除预估");

            // 单独验证已排程的维修弹。此处只登记一发，不依赖全局武器表。
            patient.NoteNextRepair(1.25f, 50);
            t.EqualFloat(0, patient.ProjectedRepair(1), "预估窗外的维修弹不计入");
            t.EqualFloat(50, patient.ProjectedRepair(1.25f), "到达预估窗终点的维修弹计入");
            t.EqualFloat(50, patient.ProjectedRepair(60), "拉长预估窗不重复推算后续弹次");
            repairWorld.Update(.25f);
            t.EqualFloat(0, patient.ProjectedRepair(60), "未续约的定向维修不跨步残留");
            patient.NoteNextRepair(0, 50);
            patient.Heal(patient.MaxHp);
            t.EqualFloat(0, patient.ProjectedRepair(1), "满血时隐藏已排程的维修量");
            patient.TakeDamage(patient.MaxHp);
            t.EqualFloat(0, patient.ProjectedRepair(1), "阵亡后不显示待结算维修");

            var recovering = new Unit(101, "mtnk", Scenario.PlayerOwner, 4, 4, 1, 400);
            recovering.ConfigureSelfHealing(true);
            recovering.TakeDamage(210);
            recovering.Update(.25f);
            t.Check(recovering.Hp > 190, "半血以下实际自愈");
            t.EqualFloat(200 - recovering.Hp, recovering.ProjectedRepair(60), "自愈预估止于半血");
            recovering.HealContinuously(4, 0);
            t.EqualFloat(16 + (200 - recovering.Hp) / 5, recovering.ProjectedRepair(4),
                "合并维修速率确定自愈停止时刻");
            recovering.NoteNextRepair(3, 5);
            recovering.NoteNextRepair(.5f, 10);
            t.EqualFloat(31.5f, recovering.ProjectedRepair(4), "按到达时间处理提前跨过半血的维修弹");
        }
    }
}
#endif
