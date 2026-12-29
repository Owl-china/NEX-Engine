#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;
using Ink = (byte R,byte G,byte B);

namespace Nex.App;

internal enum RankAnchor { BarLeft, Shoulder, Foot, BottomRight }
internal enum RankDesign { Chevron, Diamond, Wing, Slash }
internal enum RankTone { Silver, Gold, Ice }

internal sealed record RankStyle(RankAnchor Infantry=RankAnchor.BottomRight,
    RankAnchor Vehicle=RankAnchor.BottomRight, RankAnchor Aircraft=RankAnchor.BottomRight,
    RankDesign Design=RankDesign.Chevron, RankTone Tone=RankTone.Gold, int ChevronWidthPercent=80)
{
    internal static RankStyle Active { get; set; } = new();
    private Dictionary<string,(int X,int Y)>? _offsets;

    internal RankStyle Apply(Dictionary<string,Dictionary<string,string>> sections)
    {
        if (!sections.TryGetValue("RankInsignia",out var values)) return this;
        T Read<T>(string key,T previous) where T : struct,Enum =>
            values.TryGetValue(key,out var text) && Enum.TryParse<T>(text,true,out var value)
            && Enum.IsDefined(value) && value.ToString().Equals(text,StringComparison.OrdinalIgnoreCase)
            ? value : previous;
        int width=int.TryParse(values.GetValueOrDefault("ChevronWidthPercent"),out int n)
            ? Math.Clamp(n,60,100) : ChevronWidthPercent;
        var next=new RankStyle(Read("Infantry",Infantry),Read("Vehicle",Vehicle),Read("Aircraft",Aircraft),
            Read("Design",Design),Read("Tone",Tone),width);
        if (_offsets!=null) next._offsets=new(_offsets,StringComparer.OrdinalIgnoreCase);
        const string prefix="Offset.";
        foreach (var (key,text) in values)
        {
            if (!key.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) || key.Length<=prefix.Length) continue;
            var parts=text.Split(',');
            if (parts.Length!=2 || !int.TryParse(parts[0],out int x) || !int.TryParse(parts[1],out int y)) continue;
            next._offsets ??= new(StringComparer.OrdinalIgnoreCase);
            next._offsets[key[prefix.Length..]]=(Math.Clamp(x,0,128),Math.Clamp(y,-64,64));
        }
        return next;
    }

    internal RankAnchor Anchor(Unit u) => u.IsAircraft ? Aircraft : u.IsVehicle ? Vehicle : Infantry;

    // 横向从脚点量到图标左边，纵向量到图标中心。按型号优先、分类其次取值。
    private (int X,int Y) Offset(Unit u)
    {
        if (_offsets!=null && _offsets.TryGetValue(u.Type,out var specific)) return specific;
        (string category,int x,int y) = u.IsAircraft ? ("Aircraft",23,5) :
            !u.IsVehicle ? ("Infantry",8,0) : u.IsNaval && !u.IsHovering ? ("Ship",31,9) : ("Vehicle",19,7);
        return _offsets!=null && _offsets.TryGetValue(category,out var offset) ? offset : (x,y);
    }

    // 不跟随动作包围盒、炮塔、乘员和选中状态。
    internal (int X,int Y) Position(Unit u,UnitBarLayout bar,UnitBarStyle style,float zoom)
    {
        const int w=RankInsignia.Width, h=RankInsignia.Height;
        var anchor=Anchor(u);
        if (anchor==RankAnchor.BottomRight)
        {
            var offset=Offset(u);
            return (bar.Center+(int)MathF.Round(offset.X*zoom),bar.FeetY+(int)MathF.Round(offset.Y*zoom)-h/2);
        }
        if (anchor==RankAnchor.BarLeft) return (bar.FrameLeft-2-w,bar.Middle-h/2);
        int bottom=bar.Top+UnitBarArt.Height;
        int body=(int)MathF.Round(style.HeightFor(u)*zoom);
        if (anchor==RankAnchor.Foot) return (bar.Center-w/2,bottom+style.Gap+body+3);
        return (bar.Center-w-(int)MathF.Round((u.IsVehicle || u.IsAircraft ? 29 : 10)*zoom),
            bottom+Math.Max(u.CargoCapacity>0 || u.Type==ProductCatalog.HarvesterType ? 11 : 3,body/5));
    }
}

// 在 17×15 原尺寸直接构图。先绘制单色明暗，再统一扩一圈深色描边。
internal static class RankInsignia
{
    // 美术只有四枚非新兵徽章，军衔计数不受图标数量限制。
    internal const int BadgeCount=4;
    internal const int Width=17, Height=15;

    // 原版头像下沿印有名称，选兵区和乘员面板按同一分界取肖像区域。
    internal static float CameoPortraitHeight(float height) => height*.72f;

    internal static (float X,float Y) Portrait(Unit unit,float x,float y,float width,float height,float inset)
    {
        float top=RankStyle.Active.Anchor(unit)==RankAnchor.BottomRight ? y+height-Height-inset : y+inset;
        return (x+width-Width-inset,top);
    }

    internal static Texture[] Build(int width=Width,int height=Height)
    {
        var badges=new Texture[BadgeCount+1];
        for (int i=1;i<=BadgeCount;i++)
            badges[i]=Texture.FromPixels(width,height,Render(i,width,height));
        return badges;
    }

    internal static byte[] Rasterize(int rank) => Render(rank,Width,Height);

    private static byte[] Render(int rank, int width, int height)
    {
        var style=RankStyle.Active;
        return UnitBarStyle.Active.Tactical
            ? TacticalRank.Rasterize(rank,style.Design,style.Tone,width,height,style.ChevronWidthPercent)
            : Rasterize(rank,style.Design,style.Tone);
    }

    internal static byte[] Rasterize(int rank,RankDesign design,RankTone tone)
    {
        var rgba=new byte[Width*Height*4];
        if (rank<1 || rank>BadgeCount) return rgba;
        (Ink light,Ink face,Ink shade) palette=tone switch
        {
            RankTone.Gold => ((255,245,182),(255,203,83),(215,139,34)),
            RankTone.Ice => ((214,255,255),(110,232,255),(53,159,201)),
            _ => ((255,255,255),(222,233,240),(143,165,183))
        };
        var (light,face,shade)=palette;
        void Set(int x,int y,Ink c)
        {
            int i=(y*Width+x)*4;
            (rgba[i],rgba[i+1],rgba[i+2],rgba[i+3])=(c.R,c.G,c.B,(byte)255);
        }
        void Chevron(int top,int depth)
        {
            for(int x=-6;x<=6;x++)
            {
                int y=top+(Math.Abs(x)+1)/2;
                Set(8+x,y,light);
                Set(8+x,y+1,face);
                if(depth==3) Set(8+x,y+2,shade);
            }
        }
        void Diamond(int cx,int cy,int size)
        {
            for (int y=-size;y<=size;y++)
            {
                int r=size-Math.Abs(y);
                for (int x=-r;x<=r;x++)
                    Set(cx+x,cy+y,y<0 && x<=0 ? light : y>0 && x>=0 ? shade : face);
            }
        }
        void Star(int top)
        {
            string[] rows=["....#....","...###...","...###...","#########",
                ".#######.","..#####..","..#####..",".###.###.",".#.....#."];
            for(int y=0;y<rows.Length;y++)
            for(int x=0;x<rows[y].Length;x++)
                if(rows[y][x]=='#') Set(4+x,top+y,y<4 ? light : x>4 && y>5 ? shade : face);
        }
        switch(design)
        {
            case RankDesign.Chevron:
                if (rank==4)
                {
                    Star(1);
                    for (int x=-6;x<=6;x++)
                    {
                        Set(x+8,11,light);
                        Set(x+8,12,face);
                    }
                }
                else
                {
                    int start=rank==1 ? 5 : rank==2 ? 2 : 1;
                    for (int i=0;i<rank;i++) Chevron(start+i*(rank==3 ? 4 : 5),rank==3 ? 2 : 3);
                }
                break;
            case RankDesign.Diamond:
                if (rank==1) Diamond(8,7,3);
                if (rank==2) { Diamond(4,7,3); Diamond(12,7,3); }
                if (rank==3) { Diamond(8,4,3); Diamond(4,10,3); Diamond(12,10,3); }
                if (rank==4)
                {
                    Diamond(8,3,2); Diamond(3,7,2); Diamond(13,7,2); Diamond(8,11,2);
                }
                break;
            case RankDesign.Wing:
                if (rank==4) Star(2); else Diamond(8,7,rank==1 ? 3 : 2);
                for(int side=-1;side<=1;side+=2)
                for(int line=0;line<rank-1;line++)
                for(int dx=0;dx<(rank==4 ? 3 : 4);dx++)
                {
                    int x=8+side*(7-dx);
                    int y=7-(rank-1)*2+line*4+dx/2;
                    Set(x,y,light);
                    Set(x,y+1,face);
                    if (rank<4) Set(x,y+2,shade);
                }
                break;
            case RankDesign.Slash:
                for(int i=0;i<rank;i++)
                for(int y=0;y<9;y++)
                {
                    int x=8-2*(rank-1)+4*i-y/3;
                    if (rank==4) x+=i==0 ? 1 : i==3 ? -1 : 0;
                    Set(x+1,3+y,light);
                    Set(x+2,3+y,y==8 ? shade : face);
                }
                break;
        }
        // 仅用原始前景生成轮廓，深色像素不会再次扩张。
        for (int y=1;y<Height-1;y++)
        for (int x=1;x<Width-1;x++)
        {
            if (rgba[(y*Width+x)*4]<15) continue;
            for (int dy=-1;dy<=1;dy++)
            for (int dx=-1;dx<=1;dx++)
                if (rgba[((y+dy)*Width+x+dx)*4+3]==0) Set(x+dx,y+dy,(5,11,19));
        }
        return rgba;
    }
}

public sealed partial class Ra2Game
{
    private Texture[]? _rankBadges, _portraitRanks;

    private void DrawRankBadge(Unit unit,float x,float y,float scale=1)
    {
        if (unit.Rank<=0) return;
        int width=Math.Max(1,(int)MathF.Round(RankInsignia.Width*scale));
        int height=Math.Max(1,(int)MathF.Round(RankInsignia.Height*scale));
        Texture[] ranks;
        if (UnitBarStyle.Active.Tactical && (width!=RankInsignia.Width || height!=RankInsignia.Height))
        {
            if (_portraitRanks==null || _portraitRanks[1].Width!=width || _portraitRanks[1].Height!=height)
            {
                ReleaseRanks(ref _portraitRanks);
                _portraitRanks=RankInsignia.Build(width,height);
            }
            ranks=_portraitRanks;
        }
        else ranks=_rankBadges ??= RankInsignia.Build();
        Renderer.Draw(ranks[Math.Min(unit.Rank,RankInsignia.BadgeCount)],MathF.Round(x),MathF.Round(y),width,height);
    }

    private (int X,int Y) RankPosition(Unit u,UnitBarLayout bar)
        => RankStyle.Active.Position(u,bar,UnitBarStyle.Active,Zoom);

    private void ReleaseRankBadges()
    {
        ReleaseRanks(ref _rankBadges);
        ReleaseRanks(ref _portraitRanks);
    }

    private static void ReleaseRanks(ref Texture[]? badges)
    {
        if (badges==null) return;
        foreach (var texture in badges) texture?.Dispose();
        badges=null;
    }
}
#endif
