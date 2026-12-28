#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using static System.Math;
using Gate = Nex.App.CliffPlateau.Gate;

namespace Nex.App;

/// <summary>坡向从坡脚指向崖顶，按等距地图的地面轴命名，数值就是原版四种整坡的 TMP RampType。</summary>
public readonly record struct CliffPlateau(int X,int Y,int RadiusX,int RadiusY,CliffPlateau.Gate Opening)
{
    public enum Gate { Closed=0, DownRight=1, DownLeft=2, UpLeft=3, UpRight=4 }
    public const int LaneCount=4;
    internal CliffRamp Ramp
    {
        get
        {
            // 沿下降方向从台地边缘向内退一格。横向格线仍同原有双格崖段对齐。
            var (dx,dy)=CliffRamp.Downhill(Opening);
            if(dx==0 && dy==0)return default;
            int x=X+(dx==0 ? -(RadiusX%2) : dx*(RadiusX-1));
            int y=Y+(dy==0 ? -(RadiusY%2) : dy*(RadiusY-1));
            return new(x,y,dx,dy);
        }
    }
    public int RampX => Ramp.X;
    public int RampY => Ramp.Y;
    public bool OnRamp(int x,int y) => Ramp.Contains(x,y);
}

// X/Y 是最上排首格的索引。负向坡的上端共享角比首格索引多一格。
// 从同一组基向量导出拼接、通道判定、地面阴影与有高度的屏幕投影。
internal readonly record struct CliffRamp(int X,int Y,int DX,int DY,int Lanes=CliffPlateau.LaneCount,int Datum=0)
{
    internal static (int X,int Y) Downhill(Gate gate)
    {
        if(gate is < Gate.DownRight or > Gate.UpRight) return default;
        var slope=WeatherLabSlope.FromMask(0,WeatherLabSlope.MaskForRamp((int)gate));
        return (Sign(slope.Top-slope.Right),Sign(slope.Top-slope.Left));
    }
    internal bool Open => Abs(DX)+Abs(DY)==1 && Lanes>0;
    internal int TopX => X+(DX<0?1:0);
    internal int TopY => Y+(DY<0?1:0);
    internal int AcrossX => Abs(DY);
    internal int AcrossY => Abs(DX);
    internal int ScreenX => DX-DY;
    internal int ScreenY => DX+DY+TerrainHeight.SlopeRise;
    internal int ScreenAcross => AcrossX-AcrossY;
    internal (int X,int Y) Cell(int run,int lane) =>
        (X+run*DX+lane*AcrossX,Y+run*DY+lane*AcrossY);
    internal int Run(int x,int y) => (x-X)*DX+(y-Y)*DY;
    internal int Lane(int x,int y) => (x-X)*AcrossX+(y-Y)*AcrossY;
    internal bool Contains(int x,int y) => Open && (uint)Run(x,y)<TerrainHeight.SlopesPerCliff &&
        (uint)Lane(x,y)<Lanes;

    internal (float Run,float Lane) FromGround(float x,float y) =>
        ((x-TopX)*DX+(y-TopY)*DY,(x-TopX)*AcrossX+(y-TopY)*AcrossY);

    // 输入相对顶端的半格屏幕坐标。近坡纵向投影为两单位，背坡为零，横向始终为一单位。
    internal (float Run,float Lane) FromScreen(float u,float v)
    {
        int det=ScreenX-ScreenAcross*ScreenY;
        if(det==0) return (float.NaN,float.NaN);
        float run=(u-ScreenAcross*v)/det;
        return (run,v-ScreenY*run);
    }
}

// 与地图规则一起按层加载。未知方向、数字和部分有效的列表均保留前一层设置。
internal sealed record CliffRampRules
{
    internal static CliffRampRules Loaded {get;set;}=new();
    internal Gate ProvingGround {get;private init;}=Gate.UpLeft;
    private Gate[] World {get;init;}=[Gate.UpLeft,Gate.UpRight,Gate.Closed,Gate.DownLeft,Gate.DownRight,Gate.Closed];
    internal Gate At(int index) => World[index%World.Length];

    private static bool Read(string? value,out Gate direction)
    {
        string? name=value?.Trim();
        return Enum.TryParse(name,true,out direction) && Enum.GetName(direction) is string defined &&
            defined.Equals(name,StringComparison.OrdinalIgnoreCase);
    }

    internal CliffRampRules Apply(Dictionary<string,Dictionary<string,string>> sections)
    {
        if(!sections.TryGetValue("CliffRamps",out var row))return this;
        var result=this;
        if(Read(row.GetValueOrDefault("ProvingGround"),out var gate) && gate!=Gate.Closed)
            result=result with { ProvingGround=gate };
        if(!row.TryGetValue("World",out var value))return result;
        string[] items=value.Split(',');
        var pattern=new Gate[items.Length];
        for(int i=0;i<items.Length;i++)
            if(!Read(items[i],out pattern[i]))return result;
        return result with {World=pattern};
    }
}
#endif
