#if NEX_BETA
using System;
using System.Linq;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class SkirmishOceanTests
{
    public static void Run(TestRunner t)
    {
        const int size=96;
        var world = new GameWorld(size,size);
        world.FillTerrain(1,1,size-2,size-2,TerrainType.Water);
        world.FillTerrain(48,1,1,size-2,TerrainType.Clear);
        var mask = new bool[size*size];
        for (int y=0;y<size;y++)
        for (int x=0;x<size;x++)
            mask[x+y*size]=Math.Abs(x-48)+Math.Abs(y-48)<46;
        var sea = new WaterDepthMap(world,mask);
        WaterTile[] Snapshot() => Enumerable.Range(0,mask.Length).Select(k=>sea[k%size,k/size]).ToArray();
        var before = Snapshot();
        var sites = SkirmishOceanLayout.Place(sea,mask,size,4,3,"29, 19,24,19,bad");
        t.Check(sites.Count==4 && sites[0].Basin==19 && sites[1].Basin==24,
            "遭遇战海床按配置选择，跳过无效和重复素材");
        t.Check(sites.SequenceEqual(SkirmishOceanLayout.Place(sea,mask,size,4,3,"19,24")),
            "遭遇战海床重入和折返时位置一致");
        var rotated=SkirmishOceanLayout.Place(sea,mask,size,1,3,"19,24",1);
        t.Check(rotated.Count==1 && rotated[0].Basin==24 && sites.Count>0 &&
            rotated[0].X==sites[0].X && rotated[0].Y==sites[0].Y,"海床上限与种子改变素材组合，不移动航道");
        bool safe=true;
        foreach (var site in sites)
        {
            foreach (var other in sites)
                if (site!=other) safe &= Math.Abs(site.X-other.X)+Math.Abs(site.Y-other.Y)>site.Radius+other.Radius;
            for (int j=-site.Radius;j<=site.Radius;j++)
            for (int i=-site.Radius;i<=site.Radius;i++)
            {
                if (Math.Abs(i)+Math.Abs(j)>site.Radius) continue;
                int x=site.X+i,y=site.Y+j;
                safe &= x!=48 && mask[x+y*size] &&
                    sea.KindAt(x,y)==WaterKind.Coastal &&
                    sea[x,y].Bed==Seabed.Sand && sea.OpeningAt(x,y)==null;
            }
        }
        t.Check(safe && before.SequenceEqual(Snapshot()),"海床整片位于中水，不穿桥、不越界、不改原水深与航道");
        var vents=SkirmishOceanLayout.Place(sea,mask,size,3,3,"16,17,18");
        t.Check(vents.Count==3 && vents.Select(p=>p.Basin).SequenceEqual([16,17,18]) &&
            vents.Select(p=>(p.X,p.Y,p.Radius)).SequenceEqual(sites.Take(3).Select(p=>(p.X,p.Y,p.Radius))),
            "火山、海山与喷发带共用中水整片净空检查");
        bool seamless=true;
        for(int y=0;y<size-1;y++)
        for(int x=0;x<size-1;x++)
        {
            var a=OceanMesh.ColumnCorners(sea,x,y);
            var b=OceanMesh.ColumnCorners(sea,x+1,y);
            var c=OceanMesh.ColumnCorners(sea,x,y+1);
            seamless&=a.Y==b.X && a.W==b.Z && a.Z==c.X && a.W==c.Y;
        }
        t.Check(seamless,"四级水色在岸线、陆架和图界共用连续顶点");
        var rules=new SkirmishArtRules();
        rules.Merge(UnitRules.ParseSections("[OceanBands]\nShallowRows=3\nMiddleRows=9\n"+
            "NoTrenchesOn=SK003,SK007\nNoOpeningsOn=SK003\nTrenchBasins=21,25\nCaveBasins=22\nPitBasins=30\n"+
            "VolcanoBasins=16,17,18\nShallowRockThreshold=100\nCoralThreshold=90\n[SkirmishArt]\nEnabled=no"));
        rules.Merge(UnitRules.ParseSections("[OceanBands]\nMiddleRows=7"));
        var match=rules.Resolve("tem","003",1);
        t.Check(!match.Enabled && match.Bands is {ShallowRows:3,MiddleRows:7,Trenches:false,Openings:false,
            ShallowRockThreshold:100,CoralThreshold:90} &&
            rules.Resolve("tem","004",1).Bands is {Trenches:true,Openings:true,MiddleRows:7} &&
            rules.Resolve("sno","007",1).Bands is {Trenches:false,Openings:true,MiddleRows:7} &&
            rules.Resolve(null).Bands is {ShallowRows:3,MiddleRows:7,Trenches:true,Openings:true},
            "公共设定独立于气候和美术开关，禁用名单互不干扰");
        var filtered=new WaterDepthMap(world,mask,bands:match.Bands);
        t.Check(SkirmishOceanLayout.Place(filtered,mask,size,4,2,"21,22,30,10,11,9").Count==0 &&
            SkirmishOceanLayout.Place(filtered,mask,size,4,2,"12,16").Count>0,
            "沟洞禁令覆盖组合素材中的子图，保留中水岩群及火山");
        rules.Merge(UnitRules.ParseSections("[OceanBands]\nMiddleVolcanoes=no\nBeachBeds=Trench,Rock\n"+
            "ShallowBeds=Rock,SeaCave\nMiddleBeds=Coral,Grass\nRockBasins=12,26,27,14"));
        var restricted=rules.Resolve("tem","004",1).Bands;
        var bare=new WaterDepthMap(world,mask,bands:restricted);
        t.Check(!restricted.Allows(WaterKind.Beach,Seabed.Trench) && !restricted.Allows(WaterKind.Beach,Seabed.Rock)
            && !restricted.Allows(WaterKind.Shallow,Seabed.SeaCave) && !restricted.Allows(WaterKind.Coastal,Seabed.Coral)
            && !restricted.Allows(WaterKind.Ocean,Seabed.Sand) && restricted.Allows(WaterKind.Shallow,Seabed.Rock)
            && Enumerable.Range(0,mask.Length).All(k=>bare[k%size,k/size].Bed is Seabed.Sand or Seabed.Rock)
            && SkirmishOceanLayout.Place(bare,mask,size,4,2,"12,16,17,18").Count==0,
            "配置不能跨区放置素材，火山和岩群独立受公共开关控制");
        var marine=new GameWorld(size,size);
        marine.FillTerrain(0,0,size,size,TerrainType.Water);
        t.Check(SkirmishOceanLayout.Place(new WaterDepthMap(marine),null,size,4,3,"16,17,22").Count==0,
            "无岸线的远洋不生成火山、海洞和其他海床景观");
        marine.FillTerrain(0,0,1,size,TerrainType.Clear);
        var slim=marine.PrepareSea(bands:new OceanBands(1,1,false,false));
        t.Check(SkirmishOceanLayout.Place(slim,null,size,4,2,"16,17,22").Count==0 &&
            OceanMesh.SandCorners(slim,8,45,System.Numerics.Vector4.One,1)==System.Numerics.Vector4.Zero,
            "只剩一排中水时跳过跨界素材，沙纹也不外溢到深水");
        t.Check(SkirmishOceanLayout.Place(sea,mask,size,0,3,"20").Count==0 &&
                SkirmishOceanLayout.Place(sea,mask,size,4,3,"29,bad").Count==0,
            "关闭海床或无可用编号时只显示基础水面");
        world.FillTerrain(0,0,size,size,TerrainType.Clear);
        world.FillTerrain(2,2,2,80,TerrainType.Water);
        t.Check(SkirmishOceanLayout.Place(new WaterDepthMap(world),null,size,6,2,"20").Count==0,
            "狭窄河道不强塞海床场景");
    }
}
#endif
