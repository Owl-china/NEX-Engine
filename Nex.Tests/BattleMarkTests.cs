#if NEX_BETA
using Nex.Engine.Formats;
using Nex.App;
using System.Text;

namespace Nex.Tests;

internal static class BattleMarkTests
{
    public static void Run(TestRunner t)
    {
        var input = new StringBuilder("[Map]\nSize=0,0,90,90\n[Smudge]\n");
        for (int i=0; i<12; i++)
        {
            input.AppendLine($"{i*2}=Crater{i+1:D2},81, {28+i},0");
            input.AppendLine($"{i*2+1}=BURNT{i+1:D2},80, {28+i},0");
        }
        input.Append("24=BURNT00,80,30,0\n25=CRATER13,82,33,0\n26=CRATE,82,30,0\n27=BURNT02,-1,0,0\n28=CRATER04,9\n");
        var map = MapFile.TryParse(Encoding.ASCII.GetBytes(input.ToString()))!;
        t.Equal(24,map.Smudges.Count,"只接受 24 种有效印记");
        for (int i=0; i<12; i++)
        {
            t.Equal(new MapSmudge(81,28+i,false,i),map.Smudges[2*i],"弹坑坐标和索引");
            t.Equal(new MapSmudge(80,28+i,true,i),map.Smudges[2*i+1],"焦痕坐标和索引");
        }
        t.Equal(0,map.Overlays.Count,"地面印记不占树木或矿石编号");
        foreach (bool burnt in new[] { false, true })
        {
            int mask = 0;
            bool sizes = true;
            for (int n = 0; n < 12; n++)
            {
                t.Equal(n,Ra2Game.BattleMarkIndex(burnt,n,true,.999f),"预置印记不随战斗变体变化");
                for (int draw = 0; draw <= 128; draw++)
                {
                    int k = Ra2Game.BattleMarkIndex(burnt,n,false,draw/128f);
                    mask |= 1 << k;
                    sizes &= k == n || (n >= 10 ? k is >=17 and <=19
                        : !burnt ? k is >=12 and <=16
                        : n < 6 ? k is 12 or 13 : k is >=14 and <=16);
                }
            }
            t.Check(sizes,"新增战斗印记不跨越体量分档");
            t.Equal((1 << 20)-1,mask,"20 种印记均可选中");
        }
    }
}
#endif
