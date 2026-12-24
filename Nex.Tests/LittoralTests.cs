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
        t.Equal(5,depths.Count,"五级水深");
        foreach(var bed in Enum.GetValues<Seabed>())t.Check(beds.Contains(bed),"连续海床 "+bed);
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
                rules&=tile.Kind is WaterKind.Shallow or WaterKind.Coastal;
            if(tile.Bed==Seabed.Coral)
            {
                rules&=map.Speed(x,y,MarineAccess.LargeShip)==0 && map.Speed(x,y,MarineAccess.Ship)==.55f;
                if(map[x,y+1].Bed==tile.Bed)coral++;
            }
            if(tile.Bed==Seabed.Grass && map[x,y+1].Bed==tile.Bed)grass++;
            if(tile.Bed==Seabed.Trench)
            {
                rules&=tile.Kind is WaterKind.Deep or WaterKind.Ocean;
                if(map[x+1,y].Bed==tile.Bed)trench++;
            }
        }
        t.Check(climate,"常温带外排除珊瑚和海草，保留暗礁，混合气候边界不串色");
        t.Check(rules,"珊瑚限航、海床水深和潜艇声呐范围");
        t.Check(coral>0 && grass>0 && trench>100,"群落连片及海沟延伸");
        t.Check(row>0 && !world.IsPassable(15,row) && world.IsPassable(15,row,false,false,true),"第六格浅海只许船只和两栖通行");
        t.Equal(WaterKind.Shallow,map[15,row].Kind,"五格滩头外为浅海");
        t.Equal(WaterKind.Coastal,map[16,row].Kind,"浅海外为近海");
        t.Equal(WaterKind.Deep,map[18,row].Kind,"近海外为深海");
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
}
#endif
