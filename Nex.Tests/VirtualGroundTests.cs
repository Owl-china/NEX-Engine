#if NEX_BETA
using System;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.IO;
using System.Security.Cryptography;
using Nex.App;

namespace Nex.Tests;

internal static class VirtualGroundTests
{
    private static void CheckBakeInputs(TestRunner t,DirectoryInfo folder)
    {
        var revision=GroundRootCache.BakeRevision;
        t.Check(!string.IsNullOrWhiteSpace(revision) && revision.Split('|').All(s=>
            s.Length==64 && s.All(Uri.IsHexDigit)),"Beta 构建包含地表烘焙源码摘要");
        byte[] Stamp(string code="a") => GroundRootCache.SharedStamp(folder.FullName,code);
        byte[] original=Stamp();
        var rules=folder.CreateSubdirectory("rules");
        File.WriteAllText(Path.Combine(rules.FullName,"rulesmd.beta.ini"),"[Frontier]\nCredits=51000");
        var impacts=folder.CreateSubdirectory(Path.Combine("Assets",TemperatePack.Folder,"WaterImpacts"));
        File.WriteAllBytes(Path.Combine(impacts.FullName,"impact.dds"),[1]);
        t.Check(original.SequenceEqual(Stamp()),"非地表规则与水花素材不清空常驻页");
        t.Check(!original.SequenceEqual(Stamp("b")),"地表烘焙版本变化使旧缓存失效");
        var assets=folder.CreateSubdirectory(Path.Combine("Assets",TemperatePack.Folder,"tem"));
        var material=Path.Combine(assets.FullName,"meadow.dds");
        File.WriteAllBytes(material,[1]);
        var added=Stamp();
        File.SetLastWriteTimeUtc(material,File.GetLastWriteTimeUtc(material).AddMinutes(1));
        t.Check(!original.SequenceEqual(added) && !added.SequenceEqual(Stamp()),
            "新增或更新气候材质使旧缓存失效");
        static byte[] Signature(CliffArt? art)
        {
            using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            TemperateView.AppendCliffs(hash,art);
            return hash.GetHashAndReset();
        }
        var settings=new CliffArt();
        var key=Signature(settings);
        t.Check(key.SequenceEqual(Signature(new CliffArt())) && !key.SequenceEqual(Signature(null)) &&
            !key.SequenceEqual(Signature(settings with { Relief=80 })) &&
            !key.SequenceEqual(Signature(settings with { FieldModels=false })) &&
            !key.SequenceEqual(Signature(settings with { SolidContours=false })) &&
            !key.SequenceEqual(Signature(settings with { Style='B' })),
            "按本局崖面参数分隔缓存，缺图回退与配置变化不会复用旧外观");
    }

    private static void CheckRootCache(TestRunner t)
    {
        var folder=System.IO.Directory.CreateTempSubdirectory("NexGround-");
        try
        {
            CheckBakeInputs(t,folder);
            var disk=new GroundRootCache(folder.FullName,new byte[32]);
            byte[] key=System.Security.Cryptography.SHA256.HashData("two pages"u8);
            byte[][] src=[new byte[16384],new byte[16384]];
            byte[][] mask=[new byte[16384],new byte[16384]];
            byte[][] dst=[new byte[16384],new byte[16384]];
            byte[][] flags=[new byte[16384],new byte[16384]];
            new System.Random(42).NextBytes(src[0]);
            src[1][^1]=191;
            mask[0][17]=103;
            mask[1][31]=24;
            t.Check(!disk.Read(key,dst,flags,true),"未缓存的地形进入正常烘焙");
            disk.Write(key,src,mask,true);
            t.Check(disk.Read(key,dst,flags,true) &&
                src[0].SequenceEqual(dst[0]) && src[1].SequenceEqual(dst[1]) &&
                mask[0].SequenceEqual(flags[0]) && mask[1].SequenceEqual(flags[1]),
                "常驻页跨批次读写无损，包含材质遮罩和透明像素");
            t.Check(!disk.Read(new byte[32],dst,flags,true) && !disk.Read(key,dst,flags,false),
                "不同键和错误控制图布局不能命中");
            var file=folder.GetFiles("*.vtr").Single();
            byte[] bytes=System.IO.File.ReadAllBytes(file.FullName);
            bytes[32]^=1;
            System.IO.File.WriteAllBytes(file.FullName,bytes);
            t.Check(!disk.Read(key,dst,flags,true),"损坏的常驻页摘要回退");
            System.IO.File.WriteAllBytes(file.FullName,bytes[..16]);
            t.Check(!disk.Read(key,dst,flags,true),"截断的常驻页回退");
            disk.Write(key,src,[],false);
            t.Check(disk.Read(key,dst,[],false) && dst[1][^1]==191,"无控制图也可修复坏缓存");
            var detail=new byte[4*256*(64+256)];
            detail[2]=145;detail[^4]=221;
            disk.Write(key,[src[0],detail],mask,true,64);
            t.Check(!disk.Read(key,dst,flags,true,64,1) &&
                disk.Read(key,dst,flags,true,64,2) && dst[0].SequenceEqual(src[0]) &&
                dst[1].SequenceEqual(detail) && flags[1].SequenceEqual(mask[1]),
                "仅分配批准的崖面页，混合页宽度、掩码及颜色可无损回读");
            byte[] ledge=new byte[256*256/8],restored=new byte[ledge.Length];
            CliffPixels.Mark(ledge,256,255,23);
            dst[1]=new byte[src[1].Length];
            disk.Write(key,src,mask,true,faces:[null,ledge]);
            flags[0][17]=0;
            t.Check(!disk.Read(key,dst,flags,true) &&
                disk.Read(key,dst,flags,true,faces:[null,restored]) &&
                ledge.SequenceEqual(restored) && flags[0][17]==103,
                "命中缓存时岩面优先级与地表一同还原，未带岩面数据的布局不可混用");
            var surfaces=CliffPixels.Allocate(256,256,true);
            surfaces[0]=6;surfaces[^1]=CliffPixels.Face;
            var loaded=new byte[surfaces.Length];
            disk.Write(key,src,mask,true,faces:[null,surfaces]);
            t.Check(!disk.Read(key,dst,flags,true,faces:[null,restored]) &&
                disk.Read(key,dst,flags,true,faces:[null,loaded]) && loaded.SequenceEqual(surfaces),
                "高台层级与实体轮廓冷暖缓存一致，旧位图不能误命中");
            disk.Trim(0);
            t.Check(!disk.Read(key,dst,[],false),"常驻页磁盘预算独立淘汰");
        }
        finally { folder.Delete(true); }
    }

    private static void CheckFilterOrder(TestRunner t)
    {
        var random=new Random(2901);
        foreach (int width in new[] { 17, 63, 280, 368 })
        {
            const int rows=19;
            var input=new Vector4[width*rows];
            for(int i=0;i<input.Length;i++)
                input[i]=new Vector4(random.NextSingle(),random.NextSingle()-1,random.NextSingle()*255,-1.6f);
            foreach(bool vertical in new[] { false, true })
            {
                int radius=vertical?4:7, stride=vertical?width:1;
                int skip=vertical?radius:0, edge=vertical?0:radius;
                var expected=input.ToArray();
                var actual=input.ToArray();
                for(int y=skip;y<rows-skip;y++)
                for(int x=edge;x<width-edge;x++)
                {
                    int k=y*width+x;
                    Vector4 sum=default;
                    for(int j=-radius;j<=radius;j++)sum+=input[k+j*stride];
                    expected[k]=sum/(2*radius+1);
                }
                TemperateHd.Chunk.FilterBand(input,actual,width,rows-2*skip,edge,stride,radius,skip*width);
                t.Check(MemoryMarshal.AsBytes(actual.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(expected.AsSpan())),
                    $"滤波保留加法顺序、边缘和行尾，宽 {width}，纵向 {vertical}");
            }
        }
    }

    internal static void Run(TestRunner t)
    {
        CheckFilterOrder(t);
        CheckRootCache(t);
        byte[] clearBank=[255,85,9,0,255,85,9,0,0,0,0,0,0,0,0,0];
        t.Check(TemperateView.EmptyBank(clearBank,8) && TemperateView.EmptyBank(clearBank.AsSpan(0,8),8),
            "空熔岩页允许复用，单层和双层采用相同标准");
        bool distinct=true;
        for(int k=0;k<clearBank.Length;k++)
        {
            clearBank[k]^=1;
            distinct &= !TemperateView.EmptyBank(clearBank,8);
            clearBank[k]^=1;
        }
        t.Check(distinct,"任意颜色或热度差异都必须保留独立岩岸页");
        foreach(var level in Enum.GetValues<QualityLevel>())
        {
            if(level<QualityLevel.VeryLow || level>QualityLevel.Ultra)continue;
            var q=GraphicsQuality.Resolve(level,16384,3840,2065);
            int limit=q.CacheMiB*q.RootBudgetMultiplier*2;
            t.Check(TemperateView.CanPinBanks(q,limit,8) && !TemperateView.CanPinBanks(q,limit+1,8) &&
                TemperateView.CanPinBanks(q,2*limit,4),$"岩岸常驻预算同时计入颜色与热度 {level}");
        }
        const long ample=16L*1024*1024*1024;
        t.Check(TemperateView.GroundBakeWorkers(1,ample)==1 &&
            TemperateView.GroundBakeWorkers(12,ample)==6 &&
            TemperateView.GroundBakeWorkers(20,ample-1)==10 &&
            TemperateView.GroundBakeWorkers(32,0)==10,
            "地表预载在较少处理器或可用内存较小时维持原并发");
        t.Check(TemperateView.GroundBakeWorkers(16,ample)==12 &&
            TemperateView.GroundBakeWorkers(20,ample)==16 &&
            TemperateView.GroundBakeWorkers(64,ample)==16,
            "地表预载在资源充足时保留处理器余量并限制并发");
        t.Check(TemperateView.RetainDetail((-3,1),true,0,0,4,4,2) &&
            TemperateView.RetainDetail((6,1),true,0,0,4,4,2) &&
            !TemperateView.RetainDetail((7,1),true,0,0,4,4,2) &&
            !TemperateView.RetainDetail((-4,1),true,0,0,4,4,2) &&
            !TemperateView.RetainDetail((1,1),false,0,0,4,4,2),
            "拖动仅保留预测范围内的在途页，跳转或缩小后取消远页");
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
        var low=GraphicsQuality.Resolve(QualityLevel.VeryLow,0,1904,1041);
        t.Check(GroundPageTable.CliffPagesFit(low,7345,32,24) &&
            !GroundPageTable.CliffPagesFit(low,7345,32,1000) &&
            !GroundPageTable.CliffPagesFit(low,15,256,3) &&
            !GroundPageTable.CliffPagesFit(low,15,32,0),
            "悬崖原精度保留不超常驻预算，整图同进同退");
        byte[] cover=new byte[256*256];
        t.Check(ReferenceEquals(half,GroundPageTable.PackCliff(half,128,image,cover)),
            "空掩码不生成额外纹理");
        image[7]=127;
        cover[0]=198;
        cover[1]=128;
        byte[] packed=GroundPageTable.PackCliff(half,128,image,cover);
        bool rootValid=true;
        for(int j=0;j<128;j++)
            rootValid&=packed.AsSpan(j*1024,512).SequenceEqual(
                half.AsSpan(j*512,512));
        t.Check(packed.Length==256*384*4 && rootValid && packed[128*1024]==150 &&
            packed[128*1024+3]==198 && packed[128*1024+7]==64 &&
            image[3]==255 && ReferenceEquals(image,GroundPageTable.PackCliff(image,256,image,cover)),
            "原页和透明度不变，仅崖面掩码控制原精度颜色");
        table.Pin((-2,3),0,-1,true);
        table.MapDetail((-2,3),121,130);table.MapDetail((-2,3),-1,0);
        t.Check(table.Entries[3]==0 && table.Entries[0]==1 && table.Entries[15]==255 &&
            table.Entries.Skip(4).SequenceEqual(initial.Skip(4)),"常驻崖面标记与叶页、土壤控制通道独立");
        var art=new CliffArt();
        var disabled=art.Apply(Nex.Core.UnitRules.ParseSections("[CliffArt]\nPinCliffDetail=0"));
        var enabled=disabled.Apply(Nex.Core.UnitRules.ParseSections("[CliffArt]\nPinCliffDetail=1"));
        t.Check(art.PinCliffDetail && !disabled.PinCliffDetail && enabled.PinCliffDetail &&
            !new CliffKit(enabled with {ModelStrength=0},low,"des").PinCliffDetail &&
            !new CliffKit(enabled with {FieldModels=false},low,"sno").PinCliffDetail,
            "原精度崖面可独立关闭并服从模型开关");
        (int,int) Move(float x,int rings)=>GroundPageTable.Predict(x,0,1904,1041,.016f,256,rings,.08f);
        t.Check(Move(3700,2)==default && Move(-3700,2)==default &&
            Move(30,0)==default && Move(30,2)==(1,0) && Move(-30,2)==(-1,0),
            "冷跳转、关闭预取不排沿途页，平移按速度向前预取");
    }
}
#endif
