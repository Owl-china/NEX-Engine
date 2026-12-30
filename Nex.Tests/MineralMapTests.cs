#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Nex.App;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static class MineralMapTests
{
    public static void Run(TestRunner t)
    {
        var rules = new MineralMap(null);
        var table = new GameWorld(24,24);
        var plane = new byte[512*512];
        var tiles = new List<MapTileEntry>();
        for (int i=0;i<256;i++)
        {
            short x=(short)(4+i%16), y=(short)(4+i/16);
            tiles.Add(new MapTileEntry{X=x,Y=y});
            plane[y*512+x]=(byte)i;
        }
        tiles.Add(new MapTileEntry{X=-1,Y=4});
        tiles.Add(new MapTileEntry{X=512,Y=4});
        rules.RestorePacked(table,tiles,plane,null);
        t.Check(table.OreCells().Count()==72 && Enumerable.Range(0,256).All(i=>
        {
            int x=4+i%16, y=4+i/16;
            bool gem=i>=27 && i<27+12;
            bool ordinary=new[]{102,127,147}.Any(first=>i>=first && i<first+20);
            return table.IsGemCell(x,y)==gem && table.OreAt(x,y)==(gem?80:ordinary?40:0);
        }), "逐个检查 256 个叠加编号，保留原版 12 种宝石和三组各 20 种矿石");
        var ids = Plane(255,102,27,127,24,255,27,27,27);
        var frames = Plane(0,11,5,0,11,11,11,11,11);
        var map = Sample(ids,frames);
        var world = new GameWorld(24,24);
        world.FillTerrain(9,4,1,1,TerrainType.Water);
        world.FillTerrain(10,4,1,1,TerrainType.Rock);
        t.Check(map.Tiles.Count==7 && rules.Restore(world,map), "地图叠加层经完整地图解包后可采");
        t.Check(world.OreAt(4,4)==40 && world.OreAt(5,4)==40 && world.IsGemCell(5,4) &&
            world.OreAt(6,4)==4 && !world.IsGemCell(6,4), "原版序号识别普通矿、宝石与第二组矿，丰度从第零帧起算");
        t.Check(world.OreCells().Count()==3, "不生成桥梁、空标记、水域、岩地和瓦片列表外的矿格");

        var broken = new GameWorld(24,24);
        t.Check(!rules.Restore(broken,Sample("bad!",frames)) && !broken.OreCells().Any(),
            "损坏的矿种层不会误生矿格");
        t.Check(rules.Restore(broken,Sample(ids,"bad!")) && broken.OreAt(5,4)==80 &&
            broken.OreAt(6,4)==40, "丰度层损坏时按整格恢复");

        var overrideRules = new MineralMap(new RuleRow(new Dictionary<string,string>
        {
            ["OreOverlayIds"]="24,102", ["GemOverlayIds"]="127-130", ["OrePerCell"]="12",
            ["GemsPerCell"]="60", ["DensityLevels"]="6", ["FallbackIfEmpty"]="no"
        }));
        var custom = new GameWorld(24,24);
        overrideRules.SeedStarterFields(custom,(4,4),(16,16),4,skirmish:true);
        t.Check(!custom.OreCells().Any(), "可以关闭空图补矿");
        t.Check(overrideRules.Restore(custom,map) && custom.OreAt(4,4)==12 && custom.OreAt(5,4)==0 &&
            custom.OreAt(6,4)==10 && custom.IsGemCell(6,4) && custom.OreAt(7,4)==12,
            "修改矿种编号、格容量与丰度档数后按新规则还原");

        map.SetRuntimeOverlay(4,4,"gem03",new object());
        map.SetRuntimeOverlay(5,4,"TIB02",new object());
        map.SetRuntimeOverlay(8,4,"TIBTRE01",new object());
        map.SetRuntimeOverlay(24,6,"GEM01",new object());
        var named = new GameWorld(24,24);
        rules.Restore(named,map);
        t.Check(named.IsGemCell(4,4) && named.OreAt(4,4)==80 && !named.IsGemCell(5,4) &&
            named.OreAt(5,4)==40 && named.OreAt(8,4)==0 && named.IsOreTree(8,4) && named.OreAt(0,7)==0,
            "具名矿覆盖原图同格矿，矿树和越界叠加物不直接产矿");
        var disabled = new MineralMap(new RuleRow(new Dictionary<string,string>
        {
            ["ReadOverlayPack"]="no", ["RegisterOreTrees"]="no", ["ReadNamedFields"]="no"
        }));
        var empty = new GameWorld(24,24);
        t.Check(!disabled.Restore(empty,map) && !empty.IsOreTree(8,4), "可分别关闭压缩矿、具名矿和矿树登记");

        var coast = new GameWorld(58,36);
        coast.FillTerrain(0,0,58,4,TerrainType.Water);
        coast.FillTerrain(14,0,1,36,TerrainType.Rock);
        coast.FillTerrain(42,0,1,36,TerrainType.Water);
        rules.SeedStarterFields(coast,(5,7),(50,7),4,skirmish:false);
        t.Check(coast.OreCells().Count()==82 && coast.OreCells().All(c=>
            (c.X<14 || c.X>42) && coast.IsPassable(c.X,c.Y) && c.Amount==40),
            "空图按双方可达陆地各补一片完整菱形，不越过海峡、岩壁或地图边缘");

        var starts = new[] { new MapWaypoint { Index=0, X=8, Y=9 }, new MapWaypoint { Index=1, X=46, Y=9 } };
        var sparse = MapFile.CreateTerrain("sparse","TEMPERATE",30,30,new MapTileEntry[59*30],starts);
        sparse.SetRuntimeOverlay(5,8,"GEM01",new object());
        for(int i=0;i<6;i++) sparse.SetRuntimeOverlay(24+i,24,"TIB01",new object());
        GameWorld Deploy(bool skirmish)
        {
            var w = new GameWorld(59,59);
            MapScenario.Build(w,sparse,Faction.Allied,skirmish);
            return w;
        }
        var supplied = Deploy(true);
        t.Check(supplied.OreCells().Count()==89 && supplied.OreCells().Count(c=>c.X<20)==42 &&
            supplied.OreCells().Count(c=>c.X>35)==41 && supplied.IsGemCell(5,8) && supplied.OreAt(5,8)==80 &&
            starts.All(s=>!supplied.OreCells().Any(c=>(uint)(c.X-s.X)<4 && (uint)(c.Y-s.Y)<4)),
            "七格矿遭遇战双方各补一片，保留原宝石和两侧基地占地");
        t.Equal(7,Deploy(false).OreCells().Count(),"同一份稀疏地图作为战役保留原矿量");
        sparse.SetRuntimeOverlay(30,24,"TIB01",new object());
        t.Equal(8,Deploy(true).OreCells().Count(),"达到八格的遭遇战不重复补矿");
        static int Supplied(int minimum)
        {
            var settings = new RuleRow(new Dictionary<string,string>
                { ["SkirmishMinCells"]=minimum.ToString(), ["FallbackRadius"]="1" });
            var w = new GameWorld(59,59);
            w.AddGemField(27,24,0,7);
            new MineralMap(settings).SeedStarterFields(w,(8,9),(46,9),4,skirmish:true);
            return w.OreCells().Sum(c=>c.Amount);
        }
        t.Check(Supplied(0)==7 && Supplied(1)==7 && Supplied(2)==407,
            "少矿阈值可禁用或调整，补矿沿用半径配置且不改变原有宝石丰度");
    }

    // Seven actual map tiles. The last byte of the eight-cell ore strip is outside the footprint.
    static MapFile Sample(string ids,string density)
    {
        const int length=7*11;
        var tiles = new List<byte>{length+4,0,length,0,17+length};
        for (byte x=4;x<=10;x++) tiles.AddRange(new byte[]{x,0,4,0,0,0,0,0,0,0,0});
        tiles.AddRange(new byte[]{17,0,0});
        string text = "[Map]\nSize=0,0,12,12\n[IsoMapPack5]\n1="+Convert.ToBase64String(tiles.ToArray())+
            "\n[OverlayPack]\n1="+ids+"\n[OverlayDataPack]\n1="+density+"\n";
        return MapFile.TryParse(Encoding.ASCII.GetBytes(text)) ?? throw new InvalidOperationException();
    }

    static string Plane(byte fill,params byte[] strip)
    {
        const int start=4*512+4;
        var data = new List<byte>();
        for (int block=0;block<32;block++)
        {
            var packed = new List<byte>();
            void Run(int n) => packed.AddRange(new byte[]{254,(byte)(n&255),(byte)(n>>8),fill});
            if (block==0)
            {
                Run(start);
                packed.Add((byte)(128+strip.Length));
                packed.AddRange(strip);
                Run(8192-start-strip.Length);
            }
            else Run(8192);
            packed.Add(128);
            data.AddRange(new byte[]{(byte)packed.Count,0,0,32});
            data.AddRange(packed);
        }
        return Convert.ToBase64String(data.ToArray());
    }
}
#endif
