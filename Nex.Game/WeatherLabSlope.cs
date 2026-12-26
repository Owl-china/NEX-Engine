#if NEX_BETA
using System;
using Nex.Core;

namespace Nex.App;

/// <summary>综合试验场的一格坡面。顶、右、底、左共享相邻格角点，按积雪网格的顶底对角线投影。</summary>
public readonly record struct WeatherLabSlope(int Top, int Right, int Bottom, int Left)
{
    public static WeatherLabSlope At(byte[,] corners, int x, int y) =>
        new(corners[x,y], corners[x+1,y], corners[x+1,y+1], corners[x,y+1]);

    // 输入未抬升瓦片的包围盒上沿及半格屏幕高度（含缩放）。
    public (float Top, float Right, float Bottom, float Left) ProjectY(float top, float halfHeight) =>
        (top - Top * halfHeight, top + (1 - Right) * halfHeight,
         top + (2 - Bottom) * halfHeight, top + (1 - Left) * halfHeight);


    public int Level => Math.Min(Math.Min(Top,Right), Math.Min(Bottom,Left));

    // 四个单角、四个相邻双角、四个内角、两种对角鞍部。全高时自动归入上一级平地。
    public int Mask => (Top<<3) + (Right<<2) + (Bottom<<1) + Left - 15*Level;

    public static ReadOnlySpan<int> Templates => [0,6,5,2,8,17,1,9,7,3,18,10,4,11,12,0];

    // 陡坡的最高角与最低角相差两级，不能压缩成四位的单级角点掩码。
    public static WeatherLabSlope FromRamp(int z, int type) => type switch
    {
        13 => new(z,   z+1, z+2, z+1),
        14 => new(z+1, z,   z+1, z+2),
        15 => new(z+2, z+1, z,   z+1),
        16 => new(z+1, z+2, z+1, z),
        _ => FromMask(z,MaskForRamp(type))
    };

    // 普通单级坡形的角点掩码。

    public static byte MaskForRamp(int rampType)
    {
        int mask = Templates.IndexOf(rampType);
        return mask > 0 ? (byte)mask : (byte)0;
    }

    public static WeatherLabSlope FromMask(int level, int mask)
    {
        int Corner(int bit) => level + ((mask & bit) == 0 ? 0 : TerrainHeight.SlopeRise);
        return new(Corner(8), Corner(4), Corner(2), Corner(1));
    }

    // 和地表、积雪相同的顶到底对角线。共享边的两侧都只取边上的两个端点。
    public float Height(float u, float v) => u>=v
        ? Top + (Right-Top)*u + (Bottom-Right)*v
        : Top + (Left-Top)*v + (Bottom-Left)*u;

    // 屏幕反投影沿 (1,1) 前进，始终在同一半坡上。解 z=Height(u+z/2,v+z/2)。
    public float RayLift(float u,float v)
    {
        // 13 型沿视线投影成线，没有可点击的面，交给下一格。
        int span=2+Top-Bottom;
        return span==0 ? float.NegativeInfinity : Height(u,v)/span;
    }

    // 垂直射线与左右半坡的交点。输入是相对于未抬升瓦片的像素坐标。
    public float ProjectedHeight(float px, float py)
    {
        float t = Math.Abs(px-30)/30f;
        float edge = px<30 ? Left : Right;
        float upper = float.Lerp(Top,edge,t);
        float span = 2+Top-Bottom;
        if (span==0) return upper;
        return upper + (Bottom-Top)*Math.Clamp((py/15f-t+upper)/span,0,1-t);
    }

    // 每个像素列的半开纵向区间，相对未抬高的 TMP 左上角。用同一套整数舍入计算共边，
    // 含水平边和极窄的背坡。平地正好还原原版 4,8,...,60,...,8,4 的 900 个像素。
    public (int Start, int End) Column(int column)
    {
        int side = column < 30 ? Left : Right;
        int offset = Math.Abs(2*column-59);
        int start = -15*Top + (((1+Top-side)*offset) >> 2);
        int end = 30-15*Bottom + (((Bottom-side-1)*offset) >> 2);
        return (start,end);
    }
}
#endif
