#if NEX_BETA
using System;
using Ink = (byte R, byte G, byte B);

namespace Nex.App;

// 主条中心 5 行与旧图集共用裁切范围。将刻度收进上沿，底行保留整条连续的颜色。
internal static class TacticalBar
{
    internal static Ink Color(int band) => band switch
    {
        2 => (120,211,156),
        1 => (240,182,88),
        _ => (244,100,77)
    };

    internal static byte[] Rasterize(int width)
    {
        const int h=UnitBarArt.Height, cap=UnitBarArt.Cap;
        int stride=width+cap*2;
        var result=new byte[stride*h*UnitBarArt.Rows*4];
        static Ink Scale(Ink c,float f) => ((byte)(c.R*f),(byte)(c.G*f),(byte)(c.B*f));
        static Ink Light(Ink c) => ((byte)(c.R+(255-c.R)*.26f),(byte)(c.G+(255-c.G)*.26f),
            (byte)(c.B+(255-c.B)*.26f));
        for (int row=0; row<UnitBarArt.Rows; row++)
        {
            bool track=row is 0 or UnitBarArt.AlarmTrack, alarm=row==UnitBarArt.AlarmTrack;
            Ink baseColor=row switch
            {
                0 => (40,50,51),
                UnitBarArt.AlarmTrack => (56,43,42),
                UnitBarArt.CriticalPattern => Color(0),
                UnitBarArt.WarningPattern => Color(1),
                UnitBarArt.Repair => (101,205,212),
                UnitBarArt.Hit => (231,235,221),
                _ => Color(row-1)
            };
            for(int x=0; x<stride; x++)
            for(int y=0; y<h; y++)
            {
                int side=Math.Min(x,stride-1-x), edge=Math.Min(y,h-1-y);
                if (side+edge==0) continue;
                Ink pixel=(10,15,17);
                byte alpha=side+edge==1 ? (byte)119 : (byte)255;
                if (side==1 && edge>=2 || side>=2 && edge==1)
                {
                    pixel = y==1 ? (Ink)(83,96,96) : (Ink)(42,53,56);
                    if (side==1 || side<=5 && edge==1)
                        pixel=alarm ? (Ink)(255,98,75) : y<=3 ? (Ink)(180,191,182) : (Ink)(122,139,137);
                }
                if (side>=cap && edge>=2)
                {
                    int col=x-cap;
                    bool tick=col==width/4 || col==width/2 || col==width*3/4;
                    pixel=y switch
                    {
                        2 => track ? Scale(baseColor,.78f) : Light(baseColor),
                        5 => Scale(baseColor,.92f),
                        6 => Scale(baseColor,track ? 1 : .58f),
                        _ => baseColor
                    };
                    // 警戒斜纹、危险竖纹、维修反斜纹均保留底色。
                    if (row==UnitBarArt.WarningPattern && (col+y)%5==4 ||
                        row==UnitBarArt.CriticalPattern && col%4==2 ||
                        row==UnitBarArt.Repair && (col+6-y)%4==0)
                        pixel=Scale(pixel,row==UnitBarArt.Repair ? .48f : .59f);
                    if (tick && y<=3 && row!=UnitBarArt.Repair)
                        pixel=Scale(pixel,y==2 ? .3f : .71f);
                }
                int p=((row*h+y)*stride+x)*4;
                (result[p],result[p+1],result[p+2],result[p+3])=(pixel.R,pixel.G,pixel.B,alpha);
            }
        }
        return result;
    }
}
#endif
