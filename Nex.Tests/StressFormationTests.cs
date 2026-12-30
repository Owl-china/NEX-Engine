#if NEX_BETA
using System.Collections.Generic;
using Nex.App;

namespace Nex.Tests;

internal static class StressFormationTests
{
    internal static void Run(TestRunner t)
    {
        var normal=new StressFormation(2000,96);
        t.Check(normal is {Size:196,Rows:45,Columns:45,Pitch:2f} &&
            normal.Position(0)==(8.5f,53.5f) && normal.Position(45)==(12.5f,53.5f),
            "性能测试默认规模和首两列坐标保持不变");
        t.Check(new StressFormation(4000,96) is {Size:256,Rows:67,Columns:60,Pitch:2f} &&
            new StressFormation(20000,96) is {Size:256,Rows:167,Columns:120,Pitch:1f},
            "地图到达宽度上限后增加纵深");
        foreach(int minimum in new[]{96,160})
        {
            var empty=new StressFormation(0,minimum);
            t.Check(empty.Size==minimum && empty.Rows==0 && empty.Columns==0,"空场保留最小边长 "+minimum);
            int n=1;
            for(;n<=20000;n++)
            {
                var f=new StressFormation(n,minimum);
                if(f.Size<minimum || f.Size>256 || f.Rows*f.Columns<n ||
                    f.Columns*2*f.Pitch>f.Size-16 || f.Rows*f.Pitch>f.Size ||
                    f.Pitch!=(n<=1200?3:n<=4000?2:1))break;
            }
            t.Check(n==20001,$"性能测试全规模容量、间距和边界，最小边长 {minimum}，检查至 {n-1}");
            foreach(int count in new[]{1,50,500,1200,1201,2000,3600,3661,4000,4001,14400,15121,20000})
            {
                var f=new StressFormation(count,minimum);
                var cells=new HashSet<(int,int)>();
                for(int i=0;i<count;i++)
                {
                    var (x,y)=f.Position(i);
                    if(x<0 || y<0 || x+f.Pitch>=f.Size || y>=f.Size)break;
                    cells.Add(((int)x,(int)y));
                    cells.Add(((int)(x+f.Pitch),(int)y));
                }
                t.Check(cells.Count==count*2,$"性能测试双方均在界内且无重叠，最小边长 {minimum}，每方 {count}");
            }
        }
    }
}
#endif
