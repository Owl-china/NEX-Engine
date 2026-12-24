#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;
namespace Nex.App;

public readonly record struct WeatherOceanSite(int Stage, string Name, int U, int V)
{
    // U/V 是等距地图的两条对角线。编号与图鉴一致，08 为图鉴第 03 号。
    public int Number => Stage - 5;
    public bool Thermal => Stage is 8 or 9 or 16 or 17 or 18;
    public Vector2 At(float u=0,float v=0) => new(WeatherLabMap.Center+(U+u+V+v)*.5f,
        WeatherLabMap.Center+(V+v-U-u)*.5f);
    public static readonly System.Collections.Generic.IReadOnlyList<WeatherOceanSite> Sites =
        Array.AsReadOnly<WeatherOceanSite>([
            new(8,"深渊破火山口",74,-356),
            new(9,"盐水池与白烟囱",-142,-356),
            new(10,"鲸落与鱼群",80,-238),
            new(11,"玄武岩峡谷与水母",-74,-132),
            new(12,"斜刃海脊",-272,-214),
            new(13,"海蚀台地",-338,-288),
            new(14,"岩溶石林",288,-300),
            new(15,"螺旋化石礁",180,-312),
            new(16,"蓝晶环谷",270,-368),
            new(17,"硫黄热泉群",-344,-376),
            new(18,"熔岩分流带",6,-310),
            new(19,"冰针海岭",390,-260),
            new(20,"海扇岩架",-380,-106),
            new(21,"叠伞菌礁",-160,-262),
            new(22,"绯红鞭林",-164,-58),
            new(23,"荧光星沼",156,-46),
            new(24,"交叉裂谷",324,-130),
            new(25,"陷落井群",392,-192),
            new(26,"月牙沙丘",-428,-278),
            new(27,"陨击环盆",232,-188),
            new(28,"古代桨帆船",-68,-304),
            new(29,"中式远洋帆船",52,-92),
            new(30,"三桅大帆船",-64,-374),
            new(31,"钢壳蒸汽货轮",446,-334),
            new(32,"现代集装箱船",-454,-160)
        ]);

    public bool Clear(WaterDepthMap sea)
    {
        for(int j=-33;j<=33;j++)
        for(int i=-33+((U+V+j+33)&1);i<=33;i+=2)
        {
            var p=At(i,j);
            int x=(int)p.X,y=(int)p.Y;
            if(sea.KindAt(x,y)==WaterKind.None || sea[x,y].Depth(.5f,.5f)<4.5f ||
               sea.OpeningAt(x,y)!=null || sea[x,y].Bed is Seabed.Trench or Seabed.Grass or Seabed.Coral)
                return false;
        }
        return true;
    }
}
#endif
