#if NEX_BETA
using System;
using Nex.App;

namespace Nex.Tests;

internal static class WildlifeSkirmishTests
{
    public static void Run(TestRunner t)
    {
        t.Equal(0,WildlifeStocking.Capacity(0,140),"没有适生地时不投放动物");
        t.Equal(1,WildlifeStocking.Capacity(32,140),"小片林地可容纳一只林栖动物");
        t.Equal(3,WildlifeStocking.Capacity(420,140),"密度按实际适生格数计算");
        t.Equal(6,WildlifeStocking.Capacity(420,70),"降低每只所需格数可提高栖息地容量");
        var random=new Random(91);
        t.Equal(-1,WildlifeStocking.Pick(random,[0,0],[false,false],true),"没有物种配额时停止投放");
        t.Equal(1,WildlifeStocking.Pick(random,[99,1,0],[true,false,false],true),"优先投放有栖息地的新物种");
        t.Equal(0,WildlifeStocking.Pick(random,[1,0],[true,false],true),"可用物种均已出现后继续补群");

        var expected=new Random(123);
        var actual=new Random(123);
        bool legacy=true;
        for(int i=0;i<64;i++)
            legacy&=WildlifeStocking.Pick(actual,[2,0,3],[true,false,false],false)==(expected.Next(5)<2?0:2);
        t.Check(legacy,"关闭多样性后维持原有配额权重和随机序列");
    }
}
#endif
