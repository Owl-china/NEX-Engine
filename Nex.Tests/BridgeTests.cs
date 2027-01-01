#if NEX_BETA
using System;
using System.IO;
using System.Linq;
using Nex.App;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static class BridgeTests
{
    internal static void Run(TestRunner t)
    {
        using var lib=Ra2AssetLibrary.Open(Ra2AssetLibrary.FindGameDirectory()??throw new DirectoryNotFoundException("assets/YR"));
        var cfg=new FrontierRules();
        Ra2Game.LoadRules(lib,rows=>cfg=cfg.Apply(rows));
        var fixture=FrontierBridge.Read()??throw new InvalidDataException("Enable [FrontierBridge] for this suite.");
        var w=FrontierAiTrials.Terrain(lib,lib.GameDirectory,cfg);
        var b=fixture.Place(w)??throw new InvalidDataException("Frontier bridge rejected");
        Approaches(t,lib,cfg,w,fixture);
        GroundBridgeTests.Run(t,lib,cfg,fixture);
        w.Fog.FullVisibility=true;
        var (cx,cy)=b.At(b.Cells/2,b.Width/2);
        int start=b.Y-5,finish=b.Y+b.Cells+4;
        void Advance(int steps){for(int i=0;i<steps;i++)w.Update(1f/30);}
        Console.WriteLine($"Bridge ({cx},{cy}) sea={w.Sea!.KindAt(cx,cy)} levels={w.LevelAt(cx,b.Y-1)}-{b.Level}-{w.LevelAt(cx,b.Y+b.Cells)} huts={b.Huts.Count}");
        t.Check(b.Huts.Count==2 && w.Bridges.Count==1 && w.BridgeAt(cx,cy)==b,"正确登记两端修桥屋和桥段");
        t.Check(w.TerrainAt(cx,cy)==TerrainType.Water && w.LevelAt(cx,cy)==0 && w.IsPassable(cx,cy) &&
            w.IsPassable(cx,cy,false,false,true),"水底与桥面独立保留");
        t.Check(!w.CanStep(cx-2,cy,cx-1,cy) && w.CanStep(cx,b.Y-1,cx,b.Y),"只允许沿桥头出入");
        var pf=new Pathfinder(w);
        t.Check(pf.FindPath(cx,start,cx,finish) is {} path && path.Any(p=>p.Y==cy && b.Contains(p.X,p.Y)),"跨岸路线经过桥面");
        t.Check(w.AddBridge(cx,cy,false,3,3,1,true,true,"High")==null && w.Bridges.Count==1,"拒绝重叠桥段");
        var ship=w.Spawn("dlph",0,cx+.5f,cy+.5f,2);
        var tank=w.Spawn("gtnk",0,cx+.5f,start+.5f,2);
        w.OrderMove(tank,cx+.5f,finish+.5f);
        bool met=false;
        for(int i=0;i<900 && tank.Y<finish;i++)
        {
            Advance(1);
            met|=w.OnBridge(tank) && !w.OnBridge(ship) && Math.Abs(tank.Y-ship.Y)<.55f && Math.Abs(tank.X-ship.X)<.55f;
        }
        Console.WriteLine($"Tank at {tank.X:F2},{tank.Y:F2} meeting={met} ship at {ship.X:F2},{ship.Y:F2}");
        t.Check(met && tank.Y>=finish && !ship.IsDead,"坦克越过桥底同格海军，继续到达对岸");
        var shipPath=pf.FindPath(cx-5,cy-2,cx+6,cy+2,waterOnly:true);
        Console.WriteLine($"Navy path={string.Join(',',shipPath??[])}");
        t.Check(shipPath!=null && shipPath.Any(p=>b.Contains(p.X,p.Y)),"海军寻路从桥下通过");
        w.OrderMove(ship,cx-5+.5f,cy-2+.5f);
        Advance(450);
        t.Check(ship.X<cx-3,"船从桥下驶出到上游");
        Console.WriteLine($"Ship moved to {ship.X:F2},{ship.Y:F2}");
        var infantry=w.Spawn("gi",0,cx+.25f,cy+.25f,2);
        w.OrderMove(ship,cx+.5f,cy+.5f);
        Advance(350);
        t.Check((int)ship.X==cx && (int)ship.Y==cy && w.OnBridge(infantry) && !w.OnBridge(ship) &&
            !infantry.IsDead && !ship.IsDead,"舰艇停靠在步兵正下方不互相推挤");
        w.OrderMove(ship,cx+6+.5f,cy+2+.5f);
        bool under=false;
        for(int i=0;i<650;i++){Advance(1);under|=b.Contains((int)ship.X,(int)ship.Y);}
        Console.WriteLine($"Ship returned to {ship.X:F2},{ship.Y:F2}");
        t.Check(under && ship.X>cx+2 && !infantry.IsDead,"军舰通过有步兵的桥下水道");
        int before=w.BridgeVersion;
        t.Check(w.DamageBridge(cx,cy,1) && b.Intact && b.Hp==b.MaxHp-1 && before==w.BridgeVersion,"受伤但未断裂不改变通行");
        w.DamageBridge(cx,cy,b.MaxHp);
        t.Check(!b.Intact && !w.IsPassable(cx,cy) && w.IsPassable(cx,cy,false,false,true) &&
            infantry.IsDead && !ship.IsDead && w.BridgeVersion!=before,"坍塌只伤桥上单位，保留桥下航道");
        t.Check(pf.FindPath(cx,start,cx,finish)?.Any(p=>b.Contains(p.X,p.Y))!=true,"复用寻路器不走断桥");
        var engineer=w.Spawn(ProductCatalog.EngineerType,0,cx+3.25f,start+.25f,2);
        var hut=b.Huts[0];
        t.Check(!w.OrderBridgeRepair(tank,cx,cy) && w.OrderBridgeRepair(engineer,cx,cy),"点断口只派工程师");
        engineer.Stop();Advance(30);
        t.Check(!b.Intact && w.GetUnit(engineer.Id)!=null,"停止命令取消维修，单位保留");
        t.Check(w.OrderBridgeRepair(engineer,hut.X,hut.Y),"修桥屋回应维修指令");
        Advance(330);
        t.Check(b.Intact && b.Hp==b.MaxHp && w.GetUnit(engineer.Id)==null,"到位恢复耐久并消耗一名工程师");
        var back=w.Spawn("gi",0,cx+.25f,finish-1.75f,2);
        w.OrderMove(back,cx+.25f,start+.25f);
        bool crossed=false;
        for(int i=0;i<1100 && back.Y>start+1;i++){Advance(1);crossed|=w.OnBridge(back);}
        Console.WriteLine($"Infantry at {back.X:F2},{back.Y:F2} onDeck={crossed}");
        t.Check(crossed && back.Y<start+1,"维修后步兵可从另一端过桥");
        w.OrderMove(tank,cx+.5f,b.Y+b.Cells-1.5f);
        Advance(210);
        float hp=b.Hp;
        var accepted=w.TryOrderAttackGround([tank],cx+.5f,b.Y+b.Cells-4.5f);
        Advance(210);
        Console.WriteLine($"Shell test shooter={accepted?.Type} hp={b.Hp}/{hp}");
        t.Check(accepted==tank && b.Hp<hp,"真实强制射击经弹着点损伤桥梁");
        tank.Stop();
        w.OrderMove(back,cx+.25f,finish+.25f);
        w.DamageBridge(cx,cy,b.MaxHp);
        bool bypass=false;
        for(int i=0;i<450;i++){Advance(1);bypass|=b.Contains((int)back.X,(int)back.Y);}
        t.Check(!bypass,"断桥前已下达的平滑路线不会穿过断口");
        foreach(string type in new[]{"hyd","dest"})
        {
            var seaTrial=FrontierAiTrials.Terrain(lib,lib.GameDirectory,cfg);
            fixture.Place(seaTrial);
            var boat=seaTrial.Spawn(type,0,cx-5+.5f,cy-2+.5f,2);
            var guard=seaTrial.Spawn("gi",0,cx+.25f,cy+.25f,2);
            seaTrial.OrderMove(boat,cx+6+.5f,cy+2+.5f);
            bool seen=false;
            for(int k=0;k<600 && boat.X<cx+5;k++)
            {
                seaTrial.Update(1f/30);
                seen|=seaTrial.BridgeAt((int)boat.X,(int)boat.Y)!=null;
            }
            Console.WriteLine($"Vessel {type} at {boat.X:F2},{boat.Y:F2}, passed={seen}");
            t.Check(seen && boat.X>cx+3 && !guard.IsDead && seaTrial.OnBridge(guard),type+" 从桥下横穿海湾");
        }
        SceneOrderTests.Run(t);
        BridgeMapTests.Run(t);
        Art(t,lib,b);
        string Rule(string file)=>File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"rules",file));
        try
        {
            OriginalUnits.Compose(Rule("OriginalUnits.beta.ini")+"\n"+Rule("OriginalBuildings.beta.ini"),
                Rule("rulesmd.beta.ini")+"\n[NexBridges]\nStrength=42\nHighUnderpass=no\nDestroyable=no\n").Install();
            var other=FrontierAiTrials.Terrain(lib,lib.GameDirectory,cfg);
            var changed=FrontierBridge.Read()!.Place(other)!;
            t.Check(changed.MaxHp==42 && !changed.AllowUnderpass && !other.IsPassable(cx,cy,false,false,true) &&
                !other.DamageBridge(cx,cy,100),"INI 覆盖耐久、通航和可摧毁开关");
            foreach(string change in new[]{"GroundUnderpass=no","GroundClearance=5","GroundClearance=1"})
            {
                OriginalUnits.Compose(Rule("OriginalUnits.beta.ini")+"\n"+Rule("OriginalBuildings.beta.ini"),
                    Rule("rulesmd.beta.ini")+"\n[NexBridges]\n"+change+"\n").Install();
                var map=FrontierAiTrials.Terrain(lib,lib.GameDirectory,cfg);
                FrontierBridge.Read()!.Place(map);
                bool open=change=="GroundClearance=1";
                t.Check(map.CanDriveBelow(cx,b.Y+1)==open && map.CanDriveBelow(cx,87)==open &&
                    map.IsPassable(cx,cy,false,false,true) && map.IsPassable(cx,cy),
                    change+" 只改变地面车辆下穿，不影响海军和桥面");
            }
        }
        finally {Ra2Game.LoadRules(lib);}
    }

    private static void Approaches(TestRunner t,Ra2AssetLibrary lib,FrontierRules cfg,GameWorld w,FrontierBridge b)
    {
        TileSetCatalog[] sets=[TileSetCatalog.Load(lib,"desert.ini",".des")!,
            TileSetCatalog.Load(lib,"temperat.ini",".tem")!,TileSetCatalog.Load(lib,"snow.ini",".sno")!];
        var map=FrontierMap.Generate(sets,new FrontierCity(sets[1]),cfg,out var h,[]);
        var cells=map.Tiles.ToDictionary(tile=>((int)tile.X,(int)tile.Y));
        t.Check(map.Tiles.All(tile=>(w.TerrainAt(tile.X,tile.Y)==TerrainType.Water)==
            (FrontierMap.Shore(tile.X-tile.Y,tile.X+tile.Y-2*FrontierMap.Center)<0)),"桥台及路堤保留全图原水陆边界");
        int reach=2+b.Level+b.Site.Int("RoadRunout",2,1,5);
        foreach(int dir in new[]{-1,1})
        {
            int edge=dir<0?b.Y:b.Y+b.Cells,first=dir<0?edge-1:edge;
            for(int x=b.X;x<=b.X+b.Width;x++)
            {
                for(int d=0;d<=reach;d++)
                {
                    int z=Math.Clamp(b.Level+2-d,0,b.Level);
                    t.Check(h[x,edge+dir*d]==z,$"引道共享角点 x={x} 端={dir} 距={d} 预期高度={z}");
                }
                if(x==b.X+b.Width)continue;
                t.Check(w.CanStep(x,first,x,first-dir) && w.CanStep(x,first-dir,x,first),$"车道双向出入 {x},{first}");
                for(int d=0;d<reach;d++)
                {
                    int y=first+dir*d;
                    var cell=cells[(x,y)];
                    var catalog=sets[FrontierMap.Zone(x,y)];
                    var slope=WeatherLabSlope.At(h,x,y);
                    string expected=d<2?"Ovrps":d<2+b.Level?"Prslpe":d==reach-1?"p_end":"Proad";
                    t.Check(catalog.TryResolveTile(cell.TileIndex,out int set,out int variant) &&
                        string.Equals(catalog.GetSet(set)?.FileName,expected,StringComparison.OrdinalIgnoreCase) &&
                        catalog.GetTileVariant(set,variant,0)?.Images[cell.SubTileIndex] is {IsEmpty:false} img &&
                        WeatherLabSlope.FromRamp(cell.Level,img.RampType)==slope && w.IsPassable(x,y) &&
                        w.LevelAt(x,y)==slope.Level,$"桥台和路面匹配 {x},{y} {expected}");
                }
            }
            foreach(int side in new[]{b.X-1,b.X+b.Width})
                t.Check(!w.IsPassable(side,first),$"不能横穿挡墙 {side},{first}");
        }
    }

    private static void Art(TestRunner t,Ra2AssetLibrary lib,BridgeSpan b)
    {
        int count=0,templates=0;
        foreach(string ext in new[]{".tem",".sno",".urb",".des",".ubn",".lun"})
        {
            foreach(var name in BridgeArt.Names().Select(n=>n+ext).Append(BridgeArt.Hut(ext)))
            {
                var shp=lib.LoadShp(name);
                t.Check(shp is {Frames.Count:>0},"素材 "+name);
                if(shp==null)continue;
                foreach(var frame in shp.Frames)
                    if(frame.Width>0 && frame.Height>0)_=frame.Pixels;
                count++;
            }
            var art=new BridgeArt(lib,ext,lib.LoadPalette("isotem.pal")!);
            t.Check(art.Sprite(b,0,3,false)?.Pixels.Any(c=>c!=0)==true,"完整桥面可见 "+ext);
            if(TileSetCatalog.Load(lib,extension:ext) is {} cat)
                foreach(var set in cat.Sets.Where(s=>s.FileName.ToLowerInvariant() is "ovrps" or "ovrpsb" or "wbrdge"))
                for(int i=0;i<set.TilesInSet;i++)
                {
                    int n=cat.VariantCount(set.Number,i);
                    t.Check(n>0 && Enumerable.Range(0,n).All(j=>cat.GetTileVariant(set.Number,i,j)!=null),
                        $"{ext} {set.FileName} {i+1} 桥头、桥墩或涉水地块");
                    templates++;
                }
        }
        Console.WriteLine($"Theater overlays and huts: {count}, terrain templates: {templates}");
    }
}
#endif
