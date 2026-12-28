#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class RankInsigniaTests
{
    internal static void Run(TestRunner t)
    {
        var style = new RankStyle();
        t.Check(style.Tone == RankTone.Gold && style.Design == RankDesign.Chevron, "军衔默认使用金色折杠星章");
        t.Check(style.Infantry == RankAnchor.BottomRight && style.Vehicle == RankAnchor.BottomRight &&
                style.Aircraft == RankAnchor.BottomRight, "步兵、车船和飞机默认在单位本体右下角");
        var alternative = style.Apply(UnitRules.ParseSections(
            "[RankInsignia]\nInfantry=barleft\nVehicle=FOOT\nAircraft=Shoulder"));
        t.Check(alternative == new RankStyle(RankAnchor.BarLeft, RankAnchor.Foot, RankAnchor.Shoulder)
            && alternative.Apply(UnitRules.ParseSections("[RankInsignia]\nVehicle=bad")) == alternative,
            "可分单位类型改位置，错误值保留上一层");

        t.Equal(4, Unit.MaxRank, "含无章新兵共五级");
        foreach (int n in new[] { -1, 0, Unit.MaxRank + 1 })
            t.Check(Array.TrueForAll(RankInsignia.Rasterize(n), b => b == 0), "新兵及越界等级留空 " + n);
        foreach (var design in Enum.GetValues<RankDesign>())
        foreach (var tone in Enum.GetValues<RankTone>())
        {
            var config = style.Apply(UnitRules.ParseSections($"[RankInsignia]\nTone={tone}\nDesign={design}"));
            t.Check(config.Design == design && config.Tone == tone &&
                config.Apply(UnitRules.ParseSections("[RankInsignia]\nDesign=1\nTone=bad")) == config, "徽章配置覆盖 " + config);
            var shapes = new HashSet<string>();
            HashSet<int>? colors = null;
            for (int n = 1; n <= Unit.MaxRank; n++)
            {
                var pixels = RankInsignia.Rasterize(n,design,tone);
                t.Equal(17 * 15 * 4, pixels.Length, "固定画幅 " + n);
                var mask = new byte[pixels.Length / 4];
                var inks = new HashSet<int>();
                for (int i = 0; i < mask.Length; i++)
                {
                    mask[i] = pixels[4 * i + 3];
                    if (mask[i] != 0) inks.Add(BitConverter.ToInt32(pixels,4*i));
                }
                t.Check(inks.Count >= 3 && Array.Exists(mask, b => b == 0) &&
                    shapes.Add(Convert.ToBase64String(mask)), "各级轮廓独立可辨 " + design + n);
                colors ??= inks;
                colors.UnionWith(inks);
                t.Check(colors.Count <= 4, "共用同一色调和描边 " + config);
            }
        }

        var bars = new UnitBarStyle();
        var tank = new Unit(1, "gtnk", 0, 8, 9, 1);
        var gi = new Unit(2, "gi", 0, 8, 9, 1);
        var fighter = new Unit(3, "orca", 0, 8, 9, 1);
        fighter.ConfigureAircraft(4,1,2);
        foreach(var u in new[]{ gi, tank, fighter })
        {
            var bar = bars.Place(u,(121,300),1,0,30);
            var mark = style.Position(u,bar,bars,1);
            int dx=u==gi ? 8 : u==fighter ? 23 : 19, dy=u==gi ? 0 : u==fighter ? 5 : 7;
            t.Equal((121+dx,300+dy-RankInsignia.Height/2),mark,"右下角以单位脚点定位");
            var otherBars=bars with { Gap=20, Width=70, InfantryHeight=53, VehicleHeight=60, AircraftHeight=78 };
            t.Equal(mark,style.Position(u,otherBars.Place(u,(121,300),1,0,30),otherBars,1),"不受血条宽度和高度影响");
            t.Equal((83f,43f),RankInsignia.Portrait(u,10,20,92,40,2),"头像军衔靠右下角");
            t.Check(bar.Below==bar.Top+9 && bar.CenteredLeft(20)+10==bar.Center,"下方信息居中且不挤占军衔位");
            for (int i = 0; i < Unit.Facings; i++)
            {
                u.SetBodyAngle(MathF.Tau*i/Unit.Facings);
                t.Equal(mark,style.Position(u,bars.Place(u,(121,300),1,0,30),bars,1),"转向不改变军衔位置 "+i);
            }
        }
        foreach(int h in new[]{34,48,82})
        {
            float w=h*1.25f;
            var p=RankInsignia.Portrait(fighter,0,0,w,RankInsignia.CameoPortraitHeight(h),2);
            t.Check(p.X+RankInsignia.Width==w-2 && p.Y>=2 &&
                MathF.Round(p.Y)+RankInsignia.Height<=MathF.Floor(h*.72f),
                "多选面板军衔贴肖像右下角且避开自带名称，图高 "+h);
        }
        var oldBar=bars.Place(gi,(121,300),1,0,30);
        t.Equal((oldBar.FrameLeft-2-RankInsignia.Width,oldBar.Middle-RankInsignia.Height/2),
            alternative.Position(gi,oldBar,bars,1),"保留原左侧配置");
        var moved=style.Apply(UnitRules.ParseSections(
            "[RankInsignia]\nOffset.Aircraft=31,6\nOffset.ORCA=37,8\nChevronWidthPercent=100"));
        var flying=bars.Place(fighter,(121,300),1.5f,2,30);
        t.Equal((177,215),moved.Position(fighter,flying,bars,1.5f),"型号偏移优先，升空量只计一次");
        var invalid=moved.Apply(UnitRules.ParseSections("[RankInsignia]\nOffset.orca=invalid\nChevronWidthPercent=no"));
        t.Equal(moved.Position(fighter,flying,bars,1.5f),invalid.Position(fighter,flying,bars,1.5f),"非法偏移保留上一层");
        t.Check(style.ChevronWidthPercent==80 && invalid.ChevronWidthPercent==100,"战术折杠收窄，可恢复宽度");
        for (int n=1;n<=4;n++)
        {
            var thin=TacticalRank.Rasterize(n,RankDesign.Chevron,RankTone.Gold,17,15,style.ChevronWidthPercent);
            var wide=TacticalRank.Rasterize(n,RankDesign.Chevron,RankTone.Gold,17,15,moved.ChevronWidthPercent);
            static int SpanWidth(byte[] rgba)
            {
                int lo=17,hi=-1;
                for(int i=0;i<17*15;i++) if(rgba[4*i+3]>63){lo=Math.Min(lo,i%17);hi=Math.Max(hi,i%17);}
                return hi-lo+1;
            }
            t.Check(n==4 ? thin.AsSpan().SequenceEqual(wide) : SpanWidth(thin)<SpanWidth(wide),
                "只收窄前三阶，英雄图案逐像素保持不变 "+n);
        }
        var details = new UnitDetailStyle();
        var off = details.Apply(UnitRules.ParseSections("[UnitDetails]\nAllowOrdering=no\nShowOreMix=0"));
        t.Check(details.AllowOrdering && details.ShowOreMix && !off.AllowOrdering && !off.ShowOreMix &&
            off.Enabled, "两个详情开关可独立关闭");
        t.Check(off.Apply(UnitRules.ParseSections("[UnitDetails]\nAllowOrdering=true\nShowOreMix=bad"))
                == off with { AllowOrdering = true }, "关闭矿种明细时仍能单独开启调序");
    }
}
#endif
