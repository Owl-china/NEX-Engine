#if NEX_BETA
using System;
using Nex.App;
using Nex.Core;
using System.Linq;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static class EarthMapTests
{
    public static void Run(TestRunner t)
    {
        var earth=new EarthMap();
        EarthMap.Biome At(double lon,double lat)
        {
            var (x,y)=EarthMap.Locate(lon,lat);
            return earth.Cell(x,y);
        }
        t.Check(At(-150,0)==EarthMap.Biome.Ocean && At(-30,15)==EarthMap.Biome.Ocean,"太平洋与大西洋");
        t.Check(At(10,25)==EarthMap.Biome.Desert && At(134,-24)==EarthMap.Biome.Desert,"撒哈拉与澳洲内陆");
        t.Check(At(-44,72)==EarthMap.Biome.Ice && At(0,-86)==EarthMap.Biome.Ice,"格陵兰与南极冰原");
        t.Check(At(-57,-17)==EarthMap.Biome.Marsh,"潘塔纳尔湿地");
        t.Check(!EarthMap.Water(At(-155.5,19.6)) && !EarthMap.Water(At(114,1)),"夏威夷与婆罗洲");
        t.Check(!EarthMap.Water(At(9,50)) && !EarthMap.Water(At(113,29)),"欧洲与东亚");
        foreach(var lon in new[]{-180d,0,180})
        foreach(var lat in new[]{-90d,0,90})
        {
            var (x,y)=EarthMap.Locate(lon,lat);
            t.Check(x>=0 && x<EarthMap.Width && y>=0 && y<EarthMap.Width,"全球边缘定位");
        }
        if(Ra2AssetLibrary.FindGameDirectory() is not {} dir) return;
        using var library=Ra2AssetLibrary.Open(dir);
        TileSetCatalog Tiles(string ini,string ext)=>TileSetCatalog.Load(library,ini,ext)!;
        TileSetCatalog[] sets=[Tiles("desert.ini",".des"),Tiles("temperat.ini",".tem"),Tiles("snow.ini",".sno")];
        var plateaus=new System.Collections.Generic.List<CliffPlateau>();
        var map=earth.Generate(sets[0],sets[1],sets[2],out var h,plateaus);
        t.Equal("世界地图",map.Name,"独立世界地图");
        t.Equal(4717056,map.Tiles.Count,"全球可用地格");
        var first=new int[sets.Length];
        for(int z=0;z<sets.Length;z++)
            for(int i=0;i<sets[z].CliffSet;i++) first[z]+=sets[z].Sets[i].TilesInSet;
        int water=0,peak=0,slope=0,cliffs=0;
        int[] shores=new int[3];
        bool zonesOk=true;
        foreach(var c in map.Tiles)
        {
            var ramp=WeatherLabSlope.At(h,c.X,c.Y);
            int hi=Math.Max(Math.Max(ramp.Top,ramp.Bottom),Math.Max(ramp.Left,ramp.Right));
            bool sea=EarthMap.Water(earth.Cell(c.X,c.Y));
            int zone=EarthMap.Zone(earth.Cell(c.X,c.Y));
            if ((uint)(c.TileIndex-first[zone])<sets[zone].Sets[sets[zone].CliffSet].TilesInSet)
            {
                var catalog=sets[EarthMap.Zone(earth.Cell(c.X,c.Y))];
                if (catalog.TryResolveTile(c.TileIndex,out int set,out int index) && set==catalog.CliffSet &&
                    !sea && catalog.GetTileVariant(set,index,0) is {} tmp &&
                    c.SubTileIndex<tmp.Images.Count && !tmp.Images[c.SubTileIndex].IsEmpty && c.Level==tmp.Images[c.SubTileIndex].Height && c.Level is 0 or 4)
                {
                    cliffs++;
                    continue;
                }
                t.Fail("世界地图崖格与模板不符"); return;
            }
            if (hi>4 || ramp.Level!=c.Level || hi-c.Level>1 || (sea && hi!=0))
            {
                t.Fail($"世界地图坡面或水位异常 {c.X},{c.Y}");
                return;
            }
            if(sea)
            {
                water++;
                int x=c.X,y=c.Y;
                if(x%4==0 && Math.Abs(x-y)<EarthMap.Center-1 && Math.Abs(x+y-2*EarthMap.Center)<EarthMap.Center-1)
                {
                    int mask=0;
                    void Shore(int a,int b)
                    {
                        var land=earth.Cell(a,b);
                        if(!EarthMap.Water(land))mask|=1<<EarthMap.Zone(land);
                    }
                    Shore(x-1,y); Shore(x+1,y); Shore(x,y-1); Shore(x,y+1);
                    if(mask!=0)
                    {
                        zonesOk&=earth.TemperateCoast(x,y)==(mask==2);
                        for(int z=0;z<3;z++)if(mask==(1<<z))shores[z]++;
                    }
                }
            }
            if(c.Level==4) peak++;
            if(ramp.Mask!=0) slope++;
        }
        t.Check(zonesOk && Array.TrueForAll(shores,c=>c>0),"世界地图按相邻海岸识别常温、沙漠和冰雪海域");
        t.Check(peak>0 && slope>0,"高原和连续坡地");
        t.Check(cliffs>0 && plateaus.Count>=3 && plateaus.Select((p,i)=>p.Opening==CliffRampRules.Loaded.At(i)).All(v=>v),"世界地图按配置生成坡口和环崖");
        foreach(var site in plateaus)
        {
            // 在原图取局部窗口做寻路，避免为整张世界地图再分配一套路径缓存。
            const int mid=14,n=2*mid+1;
            var world=new GameWorld(n,n);
            var levels=new byte[n*n];
            world.SetTileLevels(levels);
            for(int y=0;y<n;y++)
            for(int x=0;x<n;x++)
            {
                int i=site.X+x-mid,j=site.Y+y-mid;
                var tile=map.Tiles[(i+j-EarthMap.Center)/2*EarthMap.Width+i-j+EarthMap.Center];
                levels[y*n+x]=tile.Level;
                var catalog=sets[EarthMap.Zone(earth.Cell(i,j))];
                if(catalog.TryResolveTile(tile.TileIndex,out var set,out _) && set==catalog.CliffSet)
                    world.FillTerrain(x,y,1,1,TerrainType.Rock);
            }
            var finder=new Pathfinder(world);
            if (site.Opening!=CliffPlateau.Gate.Closed)
            {
                int dx=site.Ramp.DX,dy=site.Ramp.DY;
                var path=finder.FindPath(mid,mid,mid+12*dx,mid+12*dy,clearance:1);
                t.Check(path!=null && path.Any(p=>site.OnRamp(site.X+p.X-mid,site.Y+p.Y-mid)),
                    "宽车能通过坡口 "+site.Opening);
                for(int lane=0;lane<CliffPlateau.LaneCount;lane++)
                {
                    var (gx,gy)=site.Ramp.Cell(1,lane);
                    world.FillTerrain(gx-site.X+mid,gy-site.Y+mid,1,1,TerrainType.Rock);
                }
            }
            t.Check(finder.FindPath(mid,mid,mid+12,mid)==null,"台地除坡口外没有旁路 "+site.Opening);
        }
        Console.WriteLine($"世界地图  台地 {plateaus.Count}  崖壁 {cliffs} 格");
        t.Check(water>3000000 && water<3450000,"世界海陆投影面积");
        Console.WriteLine($"世界地图  有效地格 {map.Tiles.Count:N0}  水域 {water:N0}  斜坡 {slope:N0}  四级高地 {peak:N0}");
    }
}
#endif
