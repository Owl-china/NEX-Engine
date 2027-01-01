#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine.Formats;
using static System.Math;

namespace Nex.App;

// 独立的 100×100 菱形地图。u、v 是相对于指挥站的两条投影轴，海岸朝北。
internal static class FrontierMap
{
    internal const string DisplayName = "五境前哨";
    internal const int Size=100, Center=Size-1, Width=2*Size-1;
    internal const int West=-34, East=34;
    // Geometry of the ash-soil material in the 1x, vertically uncompressed projection.
    // Only a separately scheduled ash region needs this material footprint.
    internal const int AshEdge=710, AshCore=370;
    internal static WeatherClimate Climate(int x,int y) => Zone(x,y) switch
    {
        0=>WeatherClimate.Desert, 2=>WeatherClimate.Snow, _=>WeatherClimate.Temperate
    };

    internal static Func<int,int,WeatherClimate> WeatherZones(FrontierRules rules) =>
        rules.VolcanoSharesDesertWeather ? Climate : ClimateWithAsh;

    static WeatherClimate ClimateWithAsh(int x,int y)
    {
        var climate=Climate(x,y);
        if(climate!=WeatherClimate.Desert)return climate;
        int u=(x-y-(Volcano.X-Volcano.Y))*30,v=(x+y-(Volcano.X+Volcano.Y))*30;
        return u*u+v*v<=AshEdge*AshEdge?WeatherClimate.Volcanic:WeatherClimate.Desert;
    }
    internal static readonly (int X,int Y) City=(126,126);
    internal static readonly (int X,int Y) Volcano=(93,159);
    internal static readonly (int X,int Y) Mountain=(130,64);
    internal static readonly (int X,int Y) Plateau=(158,94);
    internal static readonly (string Label,int X,int Y)[] LandViews =
    [
        ("常温",Center,Center), ("沙漠",61,119), ("雪地",Mountain.X,Mountain.Y),
        ("城市",City.X,City.Y), ("火山",Volcano.X,Volcano.Y), ("崖坡",Plateau.X,Plateau.Y)
    ];

    internal static int Zone(int x,int y) => x-y<=West ? 0 : x-y>=East ? 2 : 1;
    internal static bool Downtown(int x,int y) => Abs(x-City.X)<=FrontierCity.Radius && Abs(y-City.Y)<=FrontierCity.Radius;
    internal static bool AtBase(int x,int y) => Abs(x-Center)<=9 && Abs(y-Center)<=9;
    internal static bool KeepClear(int x,int y)
    {
        int u=x-y,v=x+y-2*Center;
        // 中央东西向通道和南北入城路，避开树石占格。
        return AtBase(x,y) || Downtown(x,y) || Abs(u)<=3 && v>=-42 ||
            Abs(v)<=3 && u is >-83 and <45 || Abs(u+40)<=3 && v is >0 and <65;
    }

    // 水陆按同一连续距离场取样，水边留出平缓的潮间带。
    internal static double Shore(double u,double v)
    {
        static double Cove(double x,double y,double r,double scale) => Sqrt(x*x+y*y*scale*scale)-r;
        double d = v+55+7*Sin(.067*u)+3.6*Cos(.154*u-.037*v);
        // 潮汐入口、内陆湖、绿洲与冰湖。保留中间的贯通陆桥。
        d=Min(d, Max(Abs(u+21-4*Sin(.18*v))-4.4,v+23));
        d=Min(d,Cove(u+20,v-20,8,.78));
        d=Min(d,Cove(u+65,v+25,10,.94));
        d=Min(d,Cove(u-49,v+35,7,.87));
        return d+1.2*Sin(.37*u+.17*v)+.65*Cos(.50*v-.22*u);
    }

    private static byte Height(int u,int v)
    {
        int radial=Abs(u)+Abs(v);
        if(radial<=21 || Abs(u)+Abs(v-54)<=31 || Abs(u)<=4) return 0;
        double gap=Shore(u,v);
        if(gap<6) return 0;
        double hills=1.7+1.22*Sin(u*.138+Cos(v*.185))+.86*Cos(v*.184-u*.068)+.68*Sin(.29*v+.13*u);
        double level=Min((gap-5)*.45,Min(hills,(radial-21)*.38));
        // 两座山的地基为平地，外圈恢复普通坡面。
        foreach (var point in Peaks)
        {
            int dx=u-(point.X-point.Y),dy=v-(point.X+point.Y-2*Center);
            level=Min(level,(Sqrt(dx*dx+dy*dy)-21)*.55);
        }
        return (byte)Clamp(level,0,TerrainHeight.CliffRise);
    }
    private static readonly (int X,int Y)[] Peaks=[Mountain,Volcano];

    internal static MapFile Generate(TileSetCatalog[] catalogs,FrontierCity city,FrontierRules rules,
        out byte[,] corners,List<CliffPlateau> plateaus)
    {
        var sets=Array.ConvertAll(catalogs,c=>new WeatherLabMap.Tiles(c));
        var h=corners=new byte[Width+1,Width+1];
        for(int y=0;y<=Width;y++)
        for(int x=0;x<=Width;x++)
            h[x,y]=Height(x-y,x+y-2*Center-1);

        var bridge=FrontierBridge.Read();
        bridge?.Grade(h);
        var ground=new double[Width*Size];
        for(int row=0,k=0;row<Size;row++)
        for(int col=0;col<Width;col++,k++)
        {
            int x=row+(col+1)/2, y=row+Center-col/2;
            double d=ground[k]=Shore(x-y,x+y-2*Center);
            if(d<0) h[x,y]=h[x+1,y]=h[x,y+1]=h[x+1,y+1]=0;
        }
        var terrain=new MixedTerrain(h,catalogs,plateaus,rules.Seed);
        terrain.Plateau(Plateau.X,Plateau.Y,7,7,CliffPlateau.Gate.DownLeft,
            (x,y)=>Shore(x-y,x+y-2*Center)>4?Zone(x,y):-1);
        WeatherLabMap.LimitSlopes(h,Width);
        var tiles=new List<MapTileEntry>(Width*Size);
        for(int row=0,k=0;row<Size;row++)
        for(int col=0;col<Width;col++,k++)
        {
            int x=row+(col+1)/2,y=row+Center-col/2,zone=Zone(x,y);
            var set=sets[zone];
            var slope=WeatherLabSlope.At(h,x,y);
            double d=ground[k],patch=WeatherLabMap.Patch(x+rules.Seed%4096,y);
            double ash=DistanceFromVent(x,y)+patch*1.45;
            byte sub=0,level=(byte)slope.Level;
            int tile;
            if(d<0) tile=set.Water;
            else if(slope.Mask!=0) tile=set.Ramp[slope.Mask];
            else if(Downtown(x,y) && city.TryTile(x,y,out int paved,out sub)) tile=paved;
            else if(ash<20) tile=set.Rough;
            else if(d<4+patch || zone==0 && patch>.12) tile=set.Sand;
            else if(patch< -1.33 || slope.Level==TerrainHeight.CliffRise) tile=set.Rough;
            else if(zone==0 ? d<8 : patch>.55) tile=set.Lush;
            else tile=set.Clear;
            if(d>=0)bridge?.TryPave(catalogs[zone],x,y,slope,ref tile,ref sub,ref level);
            tiles.Add(new MapTileEntry { X=(short)x,Y=(short)y,TileIndex=tile,SubTileIndex=sub,Level=level });
        }
        terrain.Apply(tiles);
        return MapFile.CreateTerrain(DisplayName,"TEMPERATE",Size,Size,tiles);
    }

    internal static double DistanceFromVent(int x,int y)
    {
        int vx=x-Volcano.X,vy=y-Volcano.Y;
        return Sqrt(2*(vx*vx+vy*vy));
    }

    internal static void ApplyBattleRules(GameWorld world,FrontierRules rules)
    {
        world.PlayerTechLevel=rules.TechLevel;
        world.AllowSuperWeapons=rules.AllowSuperWeapons;
        world.AllowMcvRedeploy=rules.AllowMcvRedeploy;
        world.AllowStolenTech=rules.AllowStolenTech;
        world.AllowNavalCombat=rules.AllowNavalCombat;
        world.MultiEngineer=rules.MultiEngineer;
        world.CaptureTeamSize=rules.CaptureTeamSize;
        world.BuildSpeedFactor=rules.BuildSpeed*.01f;
        world.BlackoutDrill=rules.Blackout;
        if(rules.ExploreMap)world.Fog.RevealAll();
    }

    internal static void Deploy(GameWorld world,Faction faction,FrontierRules rules,
        IReadOnlyList<(int X,int Y)>? patrol=null,(int X,int Y)? camp=null,bool interactive=false)
    {
        var (cx,cy)=camp??(Center,Center);
        world.PlayerFaction=faction;
        if(camp==null || interactive)ApplyBattleRules(world,rules);
        else world.PlayerTechLevel=0;
        world.AddCredits(Scenario.PlayerOwner,rules.Credits-world.Credits,GameWorld.LedgerEntry.Opening);
        bool red=faction==Faction.Soviet;
        void Building(string allied,string soviet,int x,int y)
        {
            var type=red?soviet:allied;
            var def=BuildingCatalog.Get(type);
            world.PlaceStructure(type,Scenario.PlayerOwner,cx+x,cy+y,def.Width,def.Height,0);
        }
        if(rules.Base)
        {
            Building(BuildingCatalog.ConstructionYard,BuildingCatalog.SovietConstructionYard,-5,-4);
            Building(BuildingCatalog.PowerPlant,BuildingCatalog.SovietPowerPlant,-1,-6);
            Building(BuildingCatalog.PowerPlant,BuildingCatalog.SovietPowerPlant,3,-6);
            Building(BuildingCatalog.Barracks,BuildingCatalog.SovietBarracks,-6,1);
            Building(BuildingCatalog.WarFactory,BuildingCatalog.SovietWarFactory,2,-2);
            Building(BuildingCatalog.Airfield,BuildingCatalog.SovietRadar,-6,5);
            world.AddOreField(cx+8,cy+5,2,80);
        }
        for(int i=0;i<rules.Tanks;i++)
        {
            int k=rules.Tanks-1-i;
            if(patrol!=null && k<patrol.Count)
                world.Spawn(red?"htnk":"gtnk",Scenario.PlayerOwner,patrol[k].X+.5f,patrol[k].Y+.5f,1.8f);
            else world.Spawn(red?"htnk":"gtnk",Scenario.PlayerOwner,cx-1.5f+i%4*2,cy+2.5f+i/4*2,1.8f);
        }
        world.Fog.Recompute(world,Scenario.PlayerOwner);
    }

    internal static void StartGyres(GameWorld world,FrontierRules rules,bool[]? cells,NavalRules naval,
        Func<int,int,bool>? inland=null)
    {
        if(!rules.Gyre || world.Sea is not {} sea)return;
        // Keep the six test berths clear in physical space. The normal fleet is checked
        // at its actual position every time the scheduler tries to place an eye.
        bool Reserved(int x,int y)
        {
            if(!rules.NavalTrials || !rules.Fleet)return false;
            for(int j=-1;j<=1;j++)
            {
                int k=j*rules.TrialSpacing;
                if(x==rules.TrialX+k && y==rules.TrialY-k ||
                   x==rules.DeepTrialX+k && y==rules.DeepTrialY-k)return true;
            }
            return false;
        }
        sea.StartGyres(world,naval,cells,new(rules.GyreX+.5f,rules.GyreY+.5f),inland,Reserved);
    }

    // 海滩定宽和内陆水判定均会改变水格类型。按本局最终通行层选择镜头和舰船的共同坐标。
    internal static (string Label,int X,int Y)[] PrepareViews(GameWorld world, FrontierRules rules,
        Func<int,int,bool>? inland=null)
    {
        var sea=world.Sea??throw new InvalidOperationException("请先生成海岸");
        var views=new List<(string Label,int X,int Y)>(LandViews);
        bool red=world.PlayerFaction==Faction.Soviet;
        Station("浅海",WaterKind.Shallow,-2,3,red?"sapc":"lcrf");
        Station("中海",WaterKind.Coastal,30,6,red?"hyd":"dest");
        Station("深海",WaterKind.Ocean,-36,17,red?"dred":"aegis");
        if(rules.Fleet)world.Fog.Recompute(world,Scenario.PlayerOwner);
        return views.ToArray();

        void Station(string label,WaterKind kind,int targetU,float depth,string type)
        {
            int x=-1,y=-1;
            float best=float.MaxValue;
            for(int j=0;j<Width;j++)
            for(int i=0;i<Width;i++)
            {
                int u=i-j,v=i+j-2*Center;
                if(v is >-42 or <-91 || Abs(u)>80 || sea.KindAt(i,j)!=kind)continue;
                var t=sea[i,j];
                if(t.Pond || t.ChannelEdges!=0 || inland?.Invoke(i,j)==true ||
                    sea.Speed(i,j,MarineAccess.LargeShip)<=0 || world.TerrainAt(i,j)!=TerrainType.Water)continue;
                float score=Abs(u-targetU)+3*Abs(t.Depth(.5f,.5f)-depth);
                // 北缘镜头会被地图边界向南推。优先选海沟中段，留出完整画幅。
                if(kind==WaterKind.Ocean)score+=2*Abs(v+76)+(t.Bed==Seabed.Trench?0:15);
                if(score>=best)continue;
                (x,y,best)=(i,j,score);
            }
            if(x<0)throw new InvalidOperationException("五境前哨未找到可通航的"+label);
            views.Add((label,x,y));
            if(rules.Fleet)world.Spawn(type,Scenario.PlayerOwner,x+.5f,y+.5f,2);
        }
    }
}
#endif
