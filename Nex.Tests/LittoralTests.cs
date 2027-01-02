#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;

namespace Nex.Tests;
internal static class LittoralTests
{
    public static void Run(TestRunner t)
    {
        var world=new GameWorld(90,110);
        world.FillTerrain(10,0,80,110,TerrainType.Water);
        var map=world.PrepareSea();
        var beds=new HashSet<Seabed>();
        var depths=new HashSet<WaterKind>();
        int row=0;
        for(int y=1;y<109;y++)
        for(int x=10;x<89;x++)
        {
            var tile=map[x,y];
            beds.Add(tile.Bed); depths.Add(tile.Kind);
            if(x==10 && tile.Kind==WaterKind.Beach && tile.Bed==Seabed.Sand && map[x+1,y].Kind==WaterKind.Beach)row=y;
        }
        t.Check(depths.SetEquals([WaterKind.Beach,WaterKind.Shallow,WaterKind.Coastal,WaterKind.Ocean]),"仅四个海区");
        foreach(var bed in new[]{Seabed.Sand,Seabed.Mud,Seabed.Gravel,Seabed.Sandbar,Seabed.Rock,Seabed.Grass,
                                 Seabed.Coral,Seabed.Trench})
            t.Check(beds.Contains(bed),"连续海床 "+bed);
        CheckBands(t);
        var cold=new WaterDepthMap(world,warm:false);
        var mixed=new WaterDepthMap(world,warmAt:(x,y)=>y<54);
        var sub=world.Spawn("sub",0,30.5f,24.5f,2);
        sub.ConfigureSubmarine(true);
        bool climate=true,rules=true;
        int coral=0,grass=0,trench=0;
        for(int y=1;y<109;y++)
        for(int x=10;x<89;x++)
        {
            var tile=map[x,y];
            var barren=tile.Bed switch {Seabed.Coral=>Seabed.Reef,Seabed.Grass=>Seabed.Sand,_=>tile.Bed};
            climate&=cold[x,y].Bed==barren && mixed[x,y].Bed==(y<53 ? tile.Bed : barren);
            sub.SetPosition(x+.5f,y+.5f);
            rules&=world.SonarFactor(sub)==(tile.Bed==Seabed.Grass?.8f:tile.Bed is Seabed.Trench or Seabed.Sinkhole or Seabed.SeaCave?.65f:1);
            if(tile.Bed is Seabed.Coral or Seabed.Grass)
                rules&=tile.Kind==WaterKind.Shallow;
            if(tile.Bed==Seabed.Coral)
            {
                rules&=map.Speed(x,y,MarineAccess.LargeShip)==0 && map.Speed(x,y,MarineAccess.Ship)==.55f;
                if(map[x,y+1].Bed==tile.Bed)coral++;
            }
            if(tile.Bed==Seabed.Grass && map[x,y+1].Bed==tile.Bed)grass++;
            if(tile.Bed==Seabed.Trench)
            {
                rules&=tile.Kind==WaterKind.Coastal;
                if(map[x+1,y].Bed==tile.Bed)trench++;
            }
        }
        t.Check(climate,"常温带外排除珊瑚和海草，保留暗礁，混合气候边界不串色");
        t.Check(rules,"珊瑚限航、海床水深和潜艇声呐范围");
        t.Check(coral>0 && grass>0 && trench>0,"群落和中水区海沟均有连续区块");
        t.Check(row>0 && !world.IsPassable(15,row) && world.IsPassable(15,row,false,false,true),"第六格浅海只许船只和两栖通行");
        t.Equal(WaterKind.Shallow,map[15,row].Kind,"五格滩头外为浅海");
        for(int x=15;x<29;x++)
        {
            t.Equal(x<19?WaterKind.Shallow:WaterKind.Coastal,map[x,row].Kind,"浅水四排、中水十排 "+x);
            t.Equal((byte)(x<19?x-14:x-18),map[x,row].BandRow,"带内排数 "+x);
        }
        t.Equal(WaterKind.Ocean,map[29,row].Kind,"大陆架以外为深水");
        float previous=0;
        for(int x=10;x<=14;x++)
        {
            t.Check(world.IsPassable(x,row) && !world.IsPassable(x,row,false,false,true),"滩头允许涉水且禁船 "+x);
            t.Equal((byte)(x-9),map[x,row].BeachRow,"向海排数 "+x);
            float depth=map.WadingDepth(x+.5f,row+.5f);
            t.Check(depth>previous && depth<=1,"步兵越向海外浸水越深 "+x);
            previous=depth;
            t.Check(!world.CanPlace(x,row,1,1) && !world.CanPlace(x,row,1,1,true),"潮间带不可建地面或海军建筑 "+x);
        }
        t.Check(map.WadingDepth(14.99f,row+.5f)>.95f && map.WadingDepth(9.5f,row+.5f)==0,"外缘步兵保持浸水，回陆地复原");
        t.Check(world.IsPassable(10,row,false,true,true) && world.IsPassable(15,row,false,true,true),"气垫艇可横跨滩头和浅海");
        foreach(var (type,s) in new[]{("gi",.65f),("ggi",.5f),("gtnk",.7f),("mtnk",.55f),("fv",.45f),("harv",.6f)})
        {
            var u=world.Spawn(type,0,6.5f,row+.5f,2f);float dry=u.Speed;
            u.SetPosition(10.5f,row+.5f);
            t.Check(dry>0 && MathF.Abs(u.Speed/dry-s)<.001f,type+" 涉水减速");
            u.SetPosition(6.5f,row+.5f);
            t.EqualFloat(dry,u.Speed,type+" 上岸恢复");
        }
        foreach(var type in new[]{"gi","gtnk","fv"})
        {
            var w=new GameWorld(24,110);
            w.FillTerrain(10,0,14,110,TerrainType.Water);
            w.PrepareSea();
            var u=w.Spawn(type,0,6.5f,row+.5f,2f); float dry=u.Speed;
            w.OrderMove(u,14.5f,row+.5f);
            for(int i=0;i<320;i++)w.Update(.033f);
            t.Check((int)u.X==14 && u.Speed<dry,$"{type} 实际进入第五格滩头 {u.X}");
            w.OrderMove(u,7.5f,row+.5f);
            for(int i=0;i<320;i++)w.Update(.033f);
            t.Check((int)u.X==7 && u.Speed==dry,$"{type} 实际上岸 {u.X}");
        }
        var vessel=world.Spawn("dest",0,35.5f,25.5f,2);
        vessel.SetBodyAngle(MathF.PI*.5f);
        var withFlow=vessel.Speed;
        vessel.SetBodyAngle(-MathF.PI*.5f);
        t.Check(MathF.Abs(vessel.Speed-withFlow)>.001f,"海流对相反航向产生不同影响");
        var team=new GameWorld(45,42);
        team.FillTerrain(15,0,30,42,TerrainType.Water);
        team.PrepareSea();
        var a=team.Spawn("gi",0,10.25f,18.25f,1);
        var b=team.Spawn("gi",0,10.75f,18.75f,1);
        team.OrderMoveGroup(new[]{a,b},15.5f,18.5f);
        for(int tick=0;tick<320;tick++)team.Update(.033f);
        t.Check(team.IsBeach((int)a.X,(int)a.Y)&&team.IsBeach((int)b.X,(int)b.Y),"步兵编队下水");
        var route=new GameWorld(32,28);
        route.FillTerrain(0,10,32,18,TerrainType.Water);
        route.PrepareSea(null,(x,y)=>y==9 && x>=6 && x<24 ? .2f:null);
        var finder=new Pathfinder(route);
        var path=finder.FindPath(3,9,27,9);
        t.Check(path!=null && path.Exists(k=>k.Y<9),"避开较慢滩头");
        t.Check(path!=null && finder.SmoothPath(3.5f,9.5f,path).Exists(k=>k.Y<9),"路径平滑保留绕行");
        t.Check(!route.CanPlace(8,9,1,1),"原图陆侧湿滩禁止建造");
        var channel=new GameWorld(16,16);
        channel.FillTerrain(3,0,2,16,TerrainType.Water);
        channel.PrepareSea();
        t.Check(channel.Sea!.Pit==null,"窄河没有深海坑洞");
        t.Check(!channel.IsBeach(3,5)&&!channel.IsBeach(4,5),"双格水道不会被两岸封锁");
        foreach(bool vertical in new[]{false,true})
        foreach(int width in new[]{3,4,5,6,7,8,9,10,11,12,16})
        {
            var strait=new GameWorld(32,32);
            strait.FillTerrain(vertical?5:0,vertical?0:5,vertical?width:32,vertical?32:width,TerrainType.Water);
            var water=strait.PrepareSea();
            int band=width<4?0:Math.Min(5,(width-1)/2);
            bool valid=true;
            for(int i=1;i<31;i++)
            for(int j=0;j<width;j++)
            {
                var cell=vertical?water[5+j,i]:water[i,5+j];
                int fromBank=Math.Min(j,width-1-j);
                valid&=(cell.Kind==WaterKind.Beach)==(fromBank<band);
                if(fromBank==band)valid&=cell.Kind==WaterKind.Shallow;
            }
            t.Check(valid,$"双岸宽度与水道连续性 {width} 格，纵向={vertical}");
            if(width-2*band==1)
            {
                bool clear=true;
                for(int i=1;i<31;i++)
                    clear&=water.Speed(vertical?5+band:i,vertical?i:5+band,MarineAccess.LargeShip)>0;
                t.Check(clear,"单格航道能通行大型舰艇");
            }
        }
    }

    private static void CheckBands(TestRunner t)
    {
        const int w=99,h=113;
        var world=new GameWorld(w,h);
        world.FillTerrain(0,0,w,h,TerrainType.Water);
        world.FillTerrain(0,0,9,h,TerrainType.Clear);
        world.FillTerrain(9,6,12,17,TerrainType.Clear);
        world.FillTerrain(9,50,19,2,TerrainType.Clear);
        world.FillTerrain(42,15,5,19,TerrainType.Rock);
        world.FillTerrain(36,29,10,5,TerrainType.Clear);
        var valid=new bool[w*h];
        for(int k=0;k<valid.Length;k++)valid[k]=k%w+k/w>9 && k%w-k/w<94;
        static int Rank(WaterKind k)=>k switch {
            WaterKind.Beach=>1, WaterKind.Shallow=>2, WaterKind.Coastal=>3,
            WaterKind.Ocean=>4, WaterKind.None=>0, _=>99
        };
        foreach(var bands in new[]{new OceanBands(),new OceanBands(0,-2,false,false),new OceanBands(7,29)})
        {
            var m=world.PrepareSea(valid,bands:bands);
            bool adjacent=true, beds=true,access=true;
            int mask=0;
            for(int k=0;k<valid.Length;k++)
            {
                int x=k%w,y=k/w;
                var tile=m[x,y];
                var r=Rank(tile.Kind);
                if(!valid[k])beds&=r==0;
                if(r==0)continue;
                mask|=1<<r;
                for(int b=y-1;b<=y+1;b++)
                for(int a=x-1;a<=x+1;a++)
                {
                    int n=Rank(m.KindAt(a,b));
                    adjacent&=n==0 || Math.Abs(n-r)<=1;
                }
                beds&=tile.Bed switch {
                    Seabed.Coral or Seabed.Grass or Seabed.Reef or Seabed.Estuary=>r==2,
                    Seabed.Rock=>r==2 || r==3,
                    Seabed.Trench=>r==3 && bands.Trenches,
                    Seabed.Sinkhole or Seabed.SeaCave=>r==3 && bands.Openings,
                    Seabed.Sand=>true, _=>r==1
                };
                if(m.OpeningAt(x,y)!=null)beds&=r==3 && bands.Openings;
                for(var a=MarineAccess.Foot;a<=MarineAccess.Miner;a++)
                    access&=(m.Speed(x,y,a)>0)==(r==1);
            }
            t.Check(mask==30 && adjacent,"转角、双岸、岩岛和图界的八邻格顺序 "+bands.ShallowRows);
            t.Check(beds,"分区限制覆盖整个洞口及河口 "+bands.MiddleRows);
            t.Check(access,"六类地面单位仅可进入浅滩 "+bands.MiddleRows);
        }
        var coast=new GameWorld(98,114);
        coast.FillTerrain(7,0,91,114,TerrainType.Water);
        var plain=new OceanBands(4,45,false,true){ShelfRockThreshold=100,OpeningAttempts=0};
        var sites=new DeepWaterSites((38,59),[(20,11),(62,95),(84,70),(15,11)]);
        var holes=coast.PrepareSea(sites:sites,bands:plain);
        t.Check(holes.Pit!=null && holes[38,59].Bed==Seabed.Sinkhole && holes[20,11].Bed==Seabed.SeaCave &&
            holes.OpeningAt(62,95)==null && holes.OpeningAt(84,70)==null && holes.OpeningAt(15,11)==null,
            "指定洞坑也须整片在中水内，跨区和陆架外拒绝");
        var clear=coast.PrepareSea(sites:sites,bands:new OceanBands(4,45,false,false),trenchDistance:(_,_)=>0);
        t.Check(clear.Pit==null && clear.OpeningAt(20,11)==null && clear.TrenchDistanceAt(38,59)>1 &&
            clear[38,59].Bed!=Seabed.Trench,"禁用规则覆盖指定的沟、坑和洞口，重建无残留");
        t.Equal(24,System.Runtime.CompilerServices.Unsafe.SizeOf<WaterTile>(),"分区排数复用对齐空间");
        var atlas=sites with {OnShelf=(x,y)=>x<56+(y%3)};
        var chart=coast.PrepareSea(sites:atlas,bands:new OceanBands(4,5,false,true){OpeningAttempts=0});
        t.Check(chart[38,59].Kind==WaterKind.Coastal && chart[38,59].Bed==Seabed.Sinkhole &&
            chart[56,45].Kind==WaterKind.Ocean && chart[56,47].Kind==WaterKind.Coastal &&
            chart.OpeningAt(62,95)==null && chart.OpeningAt(84,70)==null,
            "手绘陆架向外延长中水区，仍按整片占地拒绝架外海洞");
    }
}
#endif
