#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class TacticalHudTests
{
    internal static void Run(TestRunner t)
    {
        var next = new UnitBarStyle();
        var classic = next.Apply(UnitRules.ParseSections("[UnitHealthBar]\nArtStyle=cLaSsIc"));
        t.Check(next.Tactical && !classic.Tactical && next.Width == classic.Width &&
            next.Gap == classic.Gap, "默认战术样式，经典版不改变尺寸");
        foreach (var bad in new[] {"", "1", "2", "HD", "3.5"})
            t.Check(!classic.Apply(UnitRules.ParseSections("[UnitHealthBar]\nArtStyle="+bad)).Tactical,
                "无效风格不覆盖已有配置 "+bad);
        t.Check(classic.Apply(UnitRules.ParseSections("[UnitHealthBar]\nArtStyle=Tactical")).Tactical,
            "Beta 规则可重新启用战术版");
        t.Check(next.Refined && next.TetherOpacity==64 && next.FinishPercent==90 && !classic.Refined,
            "精修提示仅用于战术版，默认高度线透明通道 64%");
        var detail=next.Apply(UnitRules.ParseSections("[UnitHealthBar]\nFieldDetails=no\nTetherOpacity=21\nFinishPercent=75"));
        t.Check(!detail.Refined && detail.TetherOpacity==21 && detail.FinishPercent==75,"支持回退和分层设置");
        var limits=detail.Apply(UnitRules.ParseSections("[UnitHealthBar]\nFieldDetails=yes\nTetherOpacity=-1\nFinishPercent=140"));
        t.Check(limits.Refined && limits.TetherOpacity==0 && limits.FinishPercent==100,"细节参数边界");
        var badDetail=next.Apply(UnitRules.ParseSections("[UnitHealthBar]\nFieldDetails=invalid\nTetherOpacity=zzz\nFinishPercent=bad"));
        t.Check(badDetail.Refined && badDetail.TetherOpacity==64 && badDetail.FinishPercent==90,"细节参数继承");
        var prev=UnitBarStyle.Active;
        var previousRank=RankStyle.Active;
        try
        {
            UnitBarStyle.Active=classic;
            RankStyle.Active=new RankStyle();
            var bars=UnitBarArt.Rasterize(40);
            var old=UnitBadgeArt.Rasterize();
            var gold=RankInsignia.Rasterize(2);
            t.Check(gold.AsSpan().SequenceEqual(RankInsignia.Rasterize(2,RankDesign.Chevron,RankTone.Gold)),
                "Classic 沿用旧金色折杠");
            UnitBarStyle.Active=next;
            var labels=UnitBadgeArt.Rasterize();
            t.Check(!bars.AsSpan().SequenceEqual(UnitBarArt.Rasterize(40)) &&
                !old.AsSpan().SequenceEqual(labels) && !gold.AsSpan().SequenceEqual(RankInsignia.Rasterize(2)),
                "样式切换同时影响三类图集");
            t.Check(labels.AsSpan().SequenceEqual(TacticalSymbols.Atlas(1)),
                "反复生成与头顶图集取样一致");
            var unit=new Unit(1,"gtnk",0,11,9,1);
            foreach (var zoom in new[]{.5f,1f,1.45f,2.4f})
                t.Equal(next.Place(unit,(323.3f,524.1f),zoom,0,30), classic.Place(unit,(323.3f,524.1f),zoom,0,30),
                    "切换样式不改变血条锚点 "+zoom);

            foreach (var design in Enum.GetValues<RankDesign>())
            foreach (var tone in Enum.GetValues<RankTone>())
            {
                RankStyle.Active = new RankStyle(Design:design,Tone:tone);
                var masks=new HashSet<string>();
                for(int rank=1; rank<=Unit.MaxRank; rank++)
                {
                    var rgba=RankInsignia.Rasterize(rank);
                    var mask=new byte[RankInsignia.Width*RankInsignia.Height];
                    for(int i=0; i<mask.Length; i++) mask[i]=rgba[i*4+3];
                    t.Check(Array.Exists(mask, x=>x==255) && Array.Exists(mask, x=>x==0) &&
                        Array.Exists(mask, x=>x is >0 and <255) && masks.Add(Convert.ToBase64String(mask)),
                        $"战术标志各阶轮廓和边缘覆盖 {design}/{tone}/{rank}");
                }
                t.Check(Array.TrueForAll(TacticalRank.Rasterize(0,design,tone,21,17,RankStyle.Active.ChevronWidthPercent), p=>p==0), "新兵头像没有军衔");
            }
            foreach(var scale in new[]{1,2})
            {
                int size=scale*UnitBadgeArt.Size, width=scale*UnitBadgeArt.Width;
                var atlas=TacticalSymbols.Atlas(scale);
                t.Equal(width*UnitBadgeArt.Height*scale*4,atlas.Length,"整倍取样图集");
                var shapes=new HashSet<string>();
                foreach (var badge in Enum.GetValues<UnitBadge>())
                {
                    var mask=new byte[size*size];
                    int left=(int)badge%UnitBadgeArt.Columns*size;
                    int top=(int)badge/UnitBadgeArt.Columns*size;
                    for(int y=0; y<size; y++)
                    for(int x=0; x<size; x++)
                        mask[y*size+x]=atlas[((top+y)*width+left+x)*4+3];
                    t.Check(Array.Exists(mask, a=>a>190) && Array.Exists(mask, a=>a==0) &&
                        Array.Exists(mask, a=>a is >0 and <255) && shapes.Add(Convert.ToBase64String(mask)),
                        $"各标识保留形状和抗锯齿 {scale}× {badge}");
                }
            }
        }
        finally
        {
            UnitBarStyle.Active=prev;
            RankStyle.Active=previousRank;
        }
    }
}
#endif
