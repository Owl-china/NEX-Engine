#if NEX_BETA
using System;

namespace Nex.App;

// 每个位置对应一对压测坦克。敌车位于玩家车右侧一个间距，预览和开局共用同一套坐标。
internal readonly struct StressFormation
{
    private readonly int count;
    internal int Size { get; }
    internal int Rows { get; }
    internal int Columns { get; }
    internal float Pitch { get; }

    internal StressFormation(int perSide,int minimumSize)
    {
        if((uint)perSide>20000)throw new ArgumentOutOfRangeException(nameof(perSide));
        count=perSide;
        Pitch=perSide<=1200?3f:perSide<=4000?2f:1f;
        int rows=(int)MathF.Ceiling(MathF.Sqrt(perSide));
        int columns=rows==0?0:(perSide+rows-1)/rows;
        Size=Math.Clamp((int)(2*columns*Pitch)+16,minimumSize,256);

        // 到达地图宽度上限后加深纵队，避免把多出来的单位绕回已经占用的第一列。
        int maxColumns=(int)((Size-16)/(2*Pitch));
        Rows=Math.Max(rows,(perSide+maxColumns-1)/maxColumns);
        Columns=Rows==0?0:(perSide+Rows-1)/Rows;
    }

    internal (float X,float Y) Position(int i)
    {
        if((uint)i>=(uint)count)throw new ArgumentOutOfRangeException(nameof(i));
        float center=Size*.5f+.5f;
        return (center+(2*(i/Rows)-Columns)*Pitch,center+(i%Rows-Rows*.5f)*Pitch);
    }
}
#endif
