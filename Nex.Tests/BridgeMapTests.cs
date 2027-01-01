#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using Nex.App;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static class BridgeMapTests
{
    public static void Run(TestRunner t)
    {
        const int size=24;
        var ids=new byte[PackedOverlay.Row*PackedOverlay.Row];
        var data=new byte[ids.Length];
        Array.Fill(ids,(byte)255);
        var heights=new byte[size*size];
        var tiles=new List<MapTileEntry>();
        for(short y=0;y<size;y++)
        for(short x=0;x<size;x++)tiles.Add(new(){X=x,Y=y});
        void Mark(int x,int y,int id,int frame)
        {
            int p=x+PackedOverlay.Row*y;
            ids[p]=(byte)id;
            data[p]=(byte)frame;
        }
        MapPlacement[] huts=[new(){Type="cabhut",X=3,Y=6},new(){Type="CABHUT",X=18,Y=10}];
        GameWorld Import(RuleRow? rules=null,TileSetCatalog? catalog=null,MapPlacement[]? sites=null)
        {
            var w=new GameWorld(size,size);
            w.SetTileLevels(heights);
            w.FillTerrain(5,7,12,3,TerrainType.Water);
            w.FillTerrain(4,8,1,1,TerrainType.Rock);
            BridgeMap.RestorePacked(w,tiles,sites??huts,catalog,ids,data,rules);
            return w;
        }
        // The centre frame alone carries the low-bridge sprite. Outer frames
        // remain recorded and may use a different undamaged variant.
        int[] low=[96,83,90,101,91,84,98];
        for(int i=0;i<low.Length;i++)
        for(int lane=0;lane<3;lane++)Mark(4+lane,13+i,low[i],lane);
        Mark(4,14,86,0);
        for(int x=5;x<17;x++)Mark(x,8,59,0);
        heights[8*size+4]=heights[8*size+17]=4;
        var a=Import();
        t.Check(!a.IsPassable(3,6) && !a.IsPassable(18,10),"已绑定的原图修桥屋占地，工程师从邻格维修");
        t.Check(a.Bridges.Count==2 && a.BridgeAt(6,16) is {Kind:"Low",AlongX:false,Intact:false,
                AllowUnderpass:false,Cells:7} l && l.Art(1,1)==("lobrdg10",1) && l.Art(1)==("lobrdg13",0)
                && l.Art(3,1)==null && l.Art(4,1)==("lobrdg18",1),"低桥方向、三车道、原始断边和缺口");
        t.Check(a.BridgeAt(5,9) is {Kind:"Rail",Level:4,AlongX:true,Cells:12,Intact:true,AllowUnderpass:true} rail &&
            rail.Art(0)==("railbrdg",0) && rail.Huts.Count==2 && a.TerrainAt(9,8)==TerrainType.Water &&
            a.LevelAt(9,8)==0,"无桥台的完整轨道桥保持原水面和高程");
        var b=Import(new RuleRow(new Dictionary<string,string>
            {["MapWidth"]="1",["HighUnderpass"]="no",["LowUnderpass"]="yes",["HutSearchRadius"]="1"}));
        t.Check(b.BridgeAt(9,9)==null && b.BridgeAt(9,8) is {Width:1,AllowUnderpass:false,Huts.Count:0} &&
            b.BridgeAt(4,13)?.AllowUnderpass==true,"INI 可改高桥宽度、两种桥下通航权和修桥屋距离");
        t.Check(Import(new RuleRow(new Dictionary<string,string>{["ReadOverlayPack"]="no"})).Bridges.Count==0,
            "可关闭桥梁叠加层导入");
        Mark(5,16,255,0);
        Mark(10,8,59,250);
        t.Check(Import().Bridges.Count==0,"缺失低桥中心格和异常高桥帧不会凭空接通");

        if(Ra2AssetLibrary.FindGameDirectory() is not {} dir)return;
        using var lib=Ra2AssetLibrary.Open(dir);
        if(TileSetCatalog.Load(lib) is not {} cat)return;
        int index=cat.Sets.TakeWhile(s=>!s.FileName.Equals("ovrps",StringComparison.OrdinalIgnoreCase))
            .Sum(s=>s.TilesInSet);
        void Head(short x,int variant,byte sub)
        {
            heights[8*size+x]=4;
            tiles[8*size+x]=new(){X=x,Y=8,Level=4,TileIndex=index+variant,SubTileIndex=sub};
        }
        Array.Fill(ids,(byte)255);
        Head(4,1,7);
        Head(17,2,4);
        t.Check(Import(catalog:cat,sites:[huts[0]]).Bridges.Count==0 &&
            Import(catalog:cat).BridgeAt(7,8) is {Intact:false,Cells:12,Huts.Count:2} &&
            Import(new RuleRow(new Dictionary<string,string>{["RestoreEmptySpans"]="no"}),cat).Bridges.Count==0,
            "全空高桥仅在两岸各有修桥屋、同向桥头及允许恢复时登记为断桥");
        Head(11,6,4);
        for(int x=5;x<17;x++)if(x!=8 && x!=11)Mark(x,8,24,x==7?8:x==9?7:0);
        var c=Import(catalog:cat);
        t.Check(c.Bridges.Count==2 && c.BridgeAt(8,8) is {Cells:6,Intact:false,Huts.Count:2} left &&
            left.Art(2)==("bridge",8) && left.Art(3)==null && left.Art(4)==("bridge",7) &&
            c.BridgeAt(11,8)==null && c.BridgeAt(12,8) is {Cells:5,Intact:true,Huts.Count:2} right &&
            left.Huts.SequenceEqual(right.Huts) && c.TerrainAt(4,8)==TerrainType.Clear &&
            c.TerrainAt(11,8)==TerrainType.Water,"原版桥头实际车道、独立桥墩、断桥及跨段修桥屋绑定");
    }
}
#endif
