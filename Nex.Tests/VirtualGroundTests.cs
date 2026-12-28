#if NEX_BETA
using System.Linq;
using Nex.App;

namespace Nex.Tests;

internal static class VirtualGroundTests
{
    internal static void Run(TestRunner t)
    {
        foreach(bool vt in new[]{false,true})
        {
            int previous=-1;
            foreach(var step in System.Enum.GetValues<MapLoadStep>())
            {
                if(step==MapLoadStep.Pages)continue;
                int value=MapLoading.StagePercent(step,vt);
                t.Check(value>previous && (value==100)==(step==MapLoadStep.Ready),
                    $"地图读条按加载阶段前进，完成后才满格 {step} VT={vt}");
                previous=value;
            }
        }
        t.Check(MapLoading.PagePercent(0,7345)==(int)MapLoadStep.Pages &&
            MapLoading.PagePercent(1928,7345)<MapLoading.PagePercent(1928+64,7345) &&
            MapLoading.PagePercent(7345,7345)==(int)MapLoadStep.Water &&
            MapLoading.PagePercent(0,0)==(int)MapLoadStep.Water,
            "地形页跨气候累计，末批不足 64 页也完整计入，空表不除零");
        int[] expected=[64,128,128,256,256];
        for(int i=1;i<=5;i++)
        {
            var quality=GraphicsQuality.Resolve((QualityLevel)i,0,1920,1080);
            t.Equal(expected[i-1],GroundPageTable.RootSide(quality,1200),"虚拟地表五档常驻精度 "+i);
        }
        t.Equal(256,GroundPageTable.RootSide(GraphicsQuality.Resolve(QualityLevel.Ultra,0,1920,1080),7345),
            "综合试验场超高档保留全精度常驻地表");
        var table=new GroundPageTable([(-2,3),(-1,3),(0,4)]);
        table.Pin((-2,3),0,-1);
        table.Pin((-1,3),131071,68);
        table.Pin((0,4),256,-1);
        byte[] initial=table.Entries.ToArray();
        t.Check(table.Width==9 && table.Height==2 && table.Offset((-2,3))==0 &&
            table.Offset((-1,3))==12 && table.Offset((0,4))==60 &&
            initial[0]==1 && initial[4]==0 && initial[14]==2 && initial[24]==0,
            "负页坐标、空洞、首末描述符及缺少增强材质");
        foreach(var key in new[]{(-2,3),(0,4),(-1,3),(-2,3)})
        {
            table.MapDetail(key,131071,127);
            int p=table.Offset(key);
            t.Check(table.Entries[p+10]==2 && table.Entries[p+11]==127 &&
                table.Entries.Skip(p).Take(8).SequenceEqual(initial.Skip(p).Take(8)),
                "跳转和折返只改变细节映射，不动常驻页");
            table.MapDetail(key,-1,0);
            t.Check(initial.SequenceEqual(table.Entries),"淘汰后还原基础页表");
        }
        var image=new byte[256*256*4];
        image[0]=150;image[3]=255;
        byte[] half=GroundPageTable.Reduce(image,128);
        t.Check(half[0]==150 && half[3]==64 && half[4]==0 &&
            ReferenceEquals(image,GroundPageTable.Reduce(image,256)),"边缘降采样保留源色，原精度不复制");
        (int,int) Move(float x,int rings)=>GroundPageTable.Predict(x,0,1904,1041,.016f,256,rings,.08f);
        t.Check(Move(3700,2)==default && Move(-3700,2)==default &&
            Move(30,0)==default && Move(30,2)==(1,0) && Move(-30,2)==(-1,0),
            "冷跳转、关闭预取不排沿途页，平移按速度向前预取");
    }
}
#endif
