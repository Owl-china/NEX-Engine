#if NEX_BETA
using Nex.App;

namespace Nex.Tests;

internal static class PlantingTests
{
    public static void Run(TestRunner t)
    {
        var p = new PlantingMap(24);
        p.Water(6,6);
        p.Sand(11,6);
        p.Sand(17,6);
        p.Beach(0,23);
        t.Check(p.IsCoast(8,8) && p.IsCoast(4,4), "对角线岸滩缓冲");
        t.Check(!p.IsCoast(9,9), "仅保留两格水边间距");
        t.Check(p.IsCoast(12,7) && p.IsCoast(11,6), "原图沙滩及向内一圈");
        t.Check(!p.IsCoast(17,6), "保留内陆沙地");
        t.Check(p.IsCoast(1,22) && !p.IsCoast(23,22), "岸线不越界到另一行");
        t.Check(!p.CanPlant(14,14), "非自然地表默认不种花草");
        p.NaturalGround(6,7);
        p.NaturalGround(14,14);
        t.Check(!p.CanPlant(6,7) && p.CanPlant(14,14), "水边禁种优先于草地");
        t.Check(p.CanDressBank(6,7) && !p.CanDressBank(6,6), "仅在陆岸候选格放岸边细节");
        t.Check(p.CanDressBank(11,6) && !p.CanDressBank(12,7), "实际沙地和海岸缓冲带分开");
        p.Reserve(6,7,0);
        t.Check(!p.CanDressBank(6,7) && !p.CanPlant(6,7), "预留格禁止生成岸边物件");
        p.Woodland(12,14);
        t.Check(p.InWoodland(14,14) && !p.InWoodland(15,14) && p.CanPlant(14,14), "林缘限制和草地兼容");
        t.Check(PlantingMap.InlandBank(-120,202) && PlantingMap.InlandBank(-342,182)
            && PlantingMap.InlandBank(86,134), "林河、绿洲和内湖可生成水草");
        t.Check(!PlantingMap.InlandBank(90,-166) && !PlantingMap.InlandBank(350,140)
            && !PlantingMap.InlandBank(-95,26), "列岛、峡湾和河口不生成水草");
        var desert = new PlantingMap(48);
        desert.Water(4,4);
        desert.NaturalGround(6,4);
        desert.NaturalGround(8,4);
        desert.Sand(18,18);
        desert.Sand(8,5);
        t.Check(!desert.CanScatterRemains(6,4) && !desert.CanScatterRemains(8,5), "潮间带和海滩不放骨骸");
        t.Check(desert.CanScatterRemains(18,18) && !desert.CanPlant(18,18), "内陆沙地放骨骸不引入花草");
        t.Check(desert.NearShore(8,4) && !desert.NearShore(18,18), "近岸干地与沙漠腹地区分");
        t.Check(!desert.CanScatterRemains(20,20), "道路和非自然格不撒骨骸");
        var found = new System.Collections.Generic.HashSet<char>();
        for (int k=0;k<1000;k++)
        {
            found.Add(PlantingMap.PickRemains(false,.001f,k/1000f));
            found.Add(PlantingMap.PickRemains(true,.001f,k/1000f));
        }
        t.Check(found.SetEquals("ABCDEFGHIK"), "常见与近水骨骸的选取范围");
        t.Check(PlantingMap.PickRemains(true,.005f,.1f)=='K' && PlantingMap.PickRemains(true,.005f,.7f)=='I'
            && PlantingMap.PickRemains(false,.005f,.7f)=='\0', "鱼骨与人鱼限在近水干地");
        desert.NaturalGround(29,29);
        desert.Woodland(30,30);
        t.Check(!desert.CanScatterRemains(29,29) && desert.CanPlant(29,29), "仙人掌正后方不放骨骸，花草不变");
        int radius = PlantingMap.RemainsRadius('L');
        desert.NaturalGround(20,20);
        desert.NaturalGround(27,27);
        desert.ReserveRemains(18,18,radius);
        t.Check(radius==2 && !desert.CanPlant(20,20), "棘龙全幅范围预留");
        t.Check(!desert.CanScatterRemains(27,27) && desert.CanPlant(27,27), "骨骸间距不影响普通植被");
        t.Check(PlantingMap.RemainsRadius('O')==1 && PlantingMap.RemainsRadius('A')==0,"大小残骸占地分级");
        p.Reserve(15,14,1);
        t.Check(!p.CanPlant(14,14) && !p.IsCoast(14,14), "建筑预留不影响已有树木");
        t.Check(PlantingMap.ShoreDistance(5,1.4) < PlantingMap.BeachEnd, "湿沙渐变外沿");
        t.Check(PlantingMap.ShoreDistance(6,2.45) > PlantingMap.BeachEnd, "内陆可生长");
    }
}
#endif
