#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using Nex.Core;
using Nex.Engine.Formats;
using static System.Math;

namespace Nex.App;

/// <summary>五区共用一张等距地图。u、v 为屏幕横纵方向的半格坐标，原点在观测站。</summary>
public static class WeatherLabMap
{
    public const string DisplayName = "综合试验场";
    public const int Size = 500;
    public const int MaxLevel = TerrainHeight.CliffRise;
    public const int WorldSize = 2 * Size - 1;
    public const int Center = Size - 1;
    public const int West = -240, East = 232;

    public static readonly (int X,int Y) PitSite=(Center+94,Center-362);
    public static readonly DeepWaterSites DeepSites=new(PitSite,[(96,538),(99,560)]){
        OnShelf=static (x,y)=>OuterShelf.Field(x-y,x+y+1-2*Center)<0,
        AllowOpening=ShelfFloor
    };
    private static bool ShelfFloor(int x,int y)
    {
        int u=x-y,v=x+y+1-2*Center;
        if(OuterShelf.Field(u,v)>-19)return false;
        foreach(var site in WeatherOceanSite.Sites)
            if(Abs(u-site.U)<=33 && Abs(v-site.V)<=33)return false;
        return true;
    }
    // 沿用原先命令行地图序号，现只移动镜头，不换世界。
    public static readonly IReadOnlyList<(string Label, int X, int Y)> Sites =
        Array.AsReadOnly<(string, int, int)>([
            Site("观测站", 0, 0), Site("林河", -120, 202), Site("峡湾", 350, 140),
            Site("绿洲", -342, 182), Site("群岛", 90, -166), Site("丘陵", 126, 270),
            Site("远洋", -452, -350), ("海坑",PitSite.X,PitSite.Y), ("崖坡",462,806), ("环崖",443,843)
        ]);

    private static (string, int, int) Site(string label, int u, int v)
        => (label, Center + (v+u)/2, Center + (v-u)/2);

    public static int Zone(int x, int y) => x-y <= West ? 0 : x-y >= East ? 2 : 1;

    // 只在综合试验场的外海保留短沟。中心、半长和半宽与观测点共用 u、v 坐标。
    private static readonly (int U,int V,int HalfLength,float Slope,float Radius)[] Trenches =
    [
        (-416,-367,22,.46f,2.6f), (-256,-298,23,.76f,2.9f), (454,-390,25,-.34f,2.5f),
        (-450,-347,15,.35f,2.4f),   (111,-320,35,-.58f,2.7f), (246,-260,26,.37f,3.0f),
        (390,-350,29,-.83f,2.6f),  (-365,-194,38,.29f,2.9f), (-270,-93,27,-.64f,2.5f),
        (292,-203,32,.72f,2.8f),   (415,-105,36,-.38f,2.7f)
    ];

    private readonly record struct FaultPoint(float U,float V,float Radius);
    private static readonly (FaultPoint A,FaultPoint B)[][] Faults=BuildFaults();

    private static (FaultPoint,FaultPoint)[][] BuildFaults()
    {
        var result=new (FaultPoint,FaultPoint)[Trenches.Length][];
        for(int i=0;i<Trenches.Length;i++)
        {
            var s=Trenches[i];
            var rand=new Random(s.U+901);
            var lines=new List<(FaultPoint,FaultPoint)>();
            float scale=s.HalfLength/15f;
            float sign=s.Slope<0?-1:1;
            FaultPoint Point(float x,float y,float width)
            {
                // 远洋观测点保留清晰的两条支缝，其他外海沟段分别错动断点。
                float u=x*scale;
                if(s.HalfLength>15)
                {
                    u+=rand.NextSingle()*2-1;
                    y+=rand.NextSingle()*2.6f-1.3f;
                    width*=.85f+.27f*rand.NextSingle();
                }
                return new(u,u*s.Slope+y*sign*MathF.Sqrt(scale),width*s.Radius/2.7f);
            }
            void Join(params FaultPoint[] path)
            {
                for(int j=1;j<path.Length;j++)lines.Add((path[j-1],path[j]));
            }
            var west=Point(-6.7f,-1.4f,1.9f);
            var east=Point(4.3f,1.2f,2.15f);
            Join(Point(-15,1,.14f),Point(-12,.4f,.82f),Point(-11,-1.7f,1.25f),west,Point(-4,1.6f,1.36f),
                Point(-.6f,-1.1f,2.48f),Point(1.3f,1.7f,1.72f),east,Point(7.8f,-1.7f,1.1f),
                Point(9.8f,.9f,1.35f),Point(12,-1.6f,.8f),Point(15,-1.9f,.13f));
            Join(west with {Radius=1.28f},Point(-4.1f,-5.8f,.88f),Point(-4.7f,-7.1f,.63f),Point(-1,-10,.12f));
            Join(east with {Radius=1.3f},Point(6,5.4f,1.03f),Point(9,5.8f,.7f),Point(10.5f,8.3f,.12f));
            result[i]=lines.ToArray();
        }
        return result;
    }

    public static float TrenchDistance(float x,float y)
    {
        float u=x-y,v=x+y-2*Center;
        if(v< -300 && OuterShelf.Field(u,v)>-13)return 2;
        for(int i=0;i<Trenches.Length;i++)
        {
            var s=Trenches[i];
            float du=u-s.U,dv=v-s.V;
            if(MathF.Abs(du)>s.HalfLength*1.3f || MathF.Abs(dv)>s.HalfLength+12)continue;
            float d=2;
            foreach(var (a,b) in Faults[i])
            {
                float r0=MathF.Max(.73f,a.Radius),r1=MathF.Max(.73f,b.Radius);
                float f=WaterDepthMap.FaultDistance(du,dv,a.U,a.V,r0,b.U,b.V,r1,out float t);
                // 支缝尖端向海床抬升，保留格心的连续判定，逐渐收窄可见的深沟。
                float tip=Math.Clamp(1-float.Lerp(a.Radius,b.Radius,t),0,1);
                d=MathF.Min(d,f+MathF.Max(0,1-f)*tip*.95f);
            }
            return d;
        }
        return 2f;
    }

    public static float TreeDensity(int x, int y)
    {
        int u = x-y, v = x+y-2*Center;
        if (u <= West) return .055f;
        if (u >= East) return .24f;
        if (v < -64) return .32f;
        return u < 16 + 21*Sin(v*.03) ? .46f : .065f;
    }

    // 负值为水。海岸、入海河道和峡湾共用海平面，北部连续留出开阔海域。
    internal static double Ground(double u, double v)
    {
        static double Oval(double x, double y, double aspect, double radius)
            => Sqrt(x*x + y*y*aspect*aspect) - radius;
        double irregular = 3.6*Sin(u*.079 + v*.043) + 1.9*Cos(v*.17 - u*.097)
            + .85*Sin(u*.32 + v*.29);
        double coast = v - 24*Sin(u*.016) + 13*Sin(u*.035) - 7*Cos(u*.067);
        if (v < -55)
        {
            // 中央列岛外围有宽航道，北端保留完整的东西向深水带。
            if (v < -292) return v + 270;
            double isles = Min(Oval(u-58, v+162, 1.24, 35), Oval(u+78, v+207, .82, 29));
            isles = Min(isles, Min(Oval(u+166, v+127, 1.6, 37), Oval(u-163, v+228, .78, 24)));
            isles = Min(isles, Min(Oval(u+15, v+100, 1.6, 23), Oval(u-142, v+106, 1.32, 21)));
            isles = Min(isles, Min(Oval(u+23, v+252, 1.3, 19), Oval(u+206, v+202, .84, 13)));
            return Max(coast, -isles + 4*Sin(u*.13+v*.1)) + irregular;
        }
        double d = coast;
        if (u > 208)
        {
            double channel = u-349 - 31*Sin(v*.019) - 12*Cos(v*.043);
            double inlet = Max(Abs(channel) - Max(10, 40-v*.085), v-335);
            double arm = Max(Abs(u-391-45*Sin(v*.027))-14, v-197);
            d = Min(d, Min(inlet, arm));
        }
        else if (u < -224)
        {
            d = Min(d, Min(Oval(u+369, v-177, 1.55, 36), Oval(u+303, v-351, .73, 16)));
        }
        else if (u < 0)
        {
            double river = u-ForestDrainage.River(v);
            d = Min(d, Max(Abs(river)-ForestDrainage.RiverRadius(v), v-422));
            d = Min(d, Oval(u+93, v-407, 1.28, 30));
        }
        else
        {
            d = Min(d, Min(Oval(u-86, v-134, .73, 19), Oval(u-173, v-382, 1.4, 25)));
        }
        // 中心港口保留原有舰位，向外融入主海岸。
        double blend = Clamp((Max(Abs(u+v), Abs(v-u)) - 24) / 46, 0, 1);
        blend *= blend * (3-2*blend);
        double quay = v-u + 2.7*Sin((u+v)*.225) + .76*Cos((u+v)*.46);
        double shore=d+irregular;
        // A tributary is much narrower than the old continental noise amplitude.
        // Give it its own banks before the shared corner locks, slopes and vegetation.
        if (InlandWater.Config.Tributary && u<0 && v>218)
            shore=Min(shore,ForestDrainage.Tributary(u,v,InlandWater.Config));
        return ((1-blend)*quay + blend*shore) * .5;
    }

    internal static double Patch(double x, double y)
        => Sin(x*.15 + Cos(y*.12)*2) + Cos(y*.17 + x*.07) + .45*Sin((x-y)*.32);

    private static int Height(double u, double v)
    {
        double d = Ground(u,v);
        if (d < 5) return 0;
        double x = (v+u)*.5, y = (v-u)*.5;
        double hills = u switch
        {
            >= East => 2.72 + 1.32*Sin(y*.105 + Sin(x*.04)) + .96*Cos(x*.12),
            <= West => 1.58 + .81*Sin(x*.14 + y*.09 + 1.6*Sin(y*.048)) + .35*Cos(x*.135),
            > 0 when v > 0 => 2.4 + 1.18*Cos(x*.081) + 1.05*Sin(y*.085 + x*.04),
            _ => 2.1 + 1.04*Sin(x*.077 + Cos(y*.108)) + .78*Cos(y*.083)
        };
        // 在缓丘间插入三级和四级高地。高地边缘先留出足够高差，水边锁定后
        // 由下方的双向限坡生成每格升一级、无需中间平台的连续坡道。
        double ridge = Sin(x*.133 + .9*Cos(y*.086)) + .84*Cos(y*.119 + .6*Sin(x*.078));
        double summit = Cos(x*.059-y*.044) > -.35 ? MaxLevel : MaxLevel-1;
        double upland = Min(summit, 1 + 17*(ridge - (u<=West ? 1.64 : .95)));
        hills = Max(hills,upland);
        // “丘陵”镜头内两道相邻的宽坡，坡脚均留一级平地，坡顶分别为四级和三级。
        // 这里的 x、y 是相对地图中心的格坐标。只在坡道两侧和前后端融回周围丘陵。
        static double Spur(double terrain,double across,double down,int top)
        {
            double edge = Max(Abs(across)-3.4,Abs(down)-3.2);
            if (edge>=4) return terrain;
            double grade = Clamp(3-down+.28*Sin(across*.5),1,top);
            double t = Max(0,edge*.25);
            return double.Lerp(grade,terrain,t*t*(3-2*t));
        }
        hills = Spur(hills,y-72,x-197,MaxLevel);
        hills = Spur(hills,x-205,y-66,MaxLevel-1);
        double coastLimit = Min((d-4)*.42, (Max(Abs(x), Abs(y))-16)*.33);
        return (int)Clamp(Min(hills,coastLimit),0,MaxLevel);
    }

    // 限坡后相邻角点最多相差一级，对侧高差为二正好表示两段同向连坡。
    internal static bool OnLongRamp(byte[,] h,int x,int y)
        => x>0 && y>0 && x<h.GetLength(0)-1 && y<h.GetLength(1)-1 && h[x,y] is >0 and <MaxLevel &&
            (Abs(h[x+1,y]-h[x-1,y])==2 || Abs(h[x,y+1]-h[x,y-1])==2 ||
             Abs(h[x+1,y+1]-h[x-1,y-1])==2 || Abs(h[x+1,y-1]-h[x-1,y+1])==2);

    // 每段长坡都留出进出口。平地只检查沿两条格轴向外一格的相邻接点。
    internal static bool KeepRampClear(byte[,] h,int x,int y)
    {
        if (OnLongRamp(h,x,y) || OnLongRamp(h,x+1,y) ||
            OnLongRamp(h,x,y+1) || OnLongRamp(h,x+1,y+1)) return true;
        if (WeatherLabSlope.At(h,x,y).Mask!=0) return false;
        return OnLongRamp(h,x-1,y) || OnLongRamp(h,x+2,y) ||
               OnLongRamp(h,x,y-1) || OnLongRamp(h,x,y+2);
    }

    internal sealed class Tiles
    {
        public readonly int Clear, Sand, Lush, Water, Rough;
        public readonly int[] Ramp;

        public Tiles(TileSetCatalog catalog)
        {
            int Index(int set, int sub = 0)
            {
                if (catalog.GetTileVariant(set, sub, 0) is not { Width:1, Height:1 })
                    throw new InvalidDataException($"缺少 {catalog.Extension} 的单格地形 {set}/{sub}");
                for (int i = 0; i < set; i++) sub += catalog.Sets[i].TilesInSet;
                return sub;
            }
            Clear = Index(catalog.ClearTile);
            Sand = Index(catalog.SandTile);
            Lush = Index(catalog.GreenTile);
            Water = Index(catalog.WaterSet,8);
            Rough = Index(catalog.RoughTile);
            Ramp = new int[WeatherLabSlope.Templates.Length];
            for (int mask=0; mask<Ramp.Length; mask++)
            {
                int slope = WeatherLabSlope.Templates[mask];
                Ramp[mask] = slope == 0 ? Clear : Index(catalog.RampBase,slope-1);
            }
        }
    }

    public static MapFile Generate(TileSetCatalog desert, TileSetCatalog temperate, TileSetCatalog snow)
        => Generate(desert, temperate, snow, out _);

    // 保留限坡后的共享角点，积雪和雨水沿用地形模板的四角高度。
    public static MapFile Generate(TileSetCatalog desert, TileSetCatalog temperate, TileSetCatalog snow,
        out byte[,] corners,List<CliffPlateau>? plateaus=null,int cliffSeed=7351)
    {
        Tiles[] sets = [new(desert), new(temperate), new(snow)];
        var h = corners = new byte[WorldSize+1, WorldSize+1];
        for (int y = 0; y <= WorldSize; y++)
        for (int x = 0; x <= WorldSize; x++)
        {
            int u = x-y, v = x+y-2*Center-1;
            if (Abs(u) <= Size && Abs(v) <= Size+1)
                h[x,y] = checked((byte)Height(u,v));
        }

        // 先锁定每个水格的四个顶点，再限坡，窄河道和分区交界也不会悬空。
        LabRanges.Grade(h);
        var ground = new double[Size * WorldSize];
        for (int row = 0; row < Size; row++)
        for (int col = 0; col < WorldSize; col++)
        {
            int x = row+(col+1)/2, y = row+Center-col/2;
            double d = Ground(x-y, x+y-2*Center);
            ground[row*WorldSize+col] = d;
            if (d < 0) h[x,y] = h[x+1,y] = h[x,y+1] = h[x+1,y+1] = 0;
        }
        var terrain=new MixedTerrain(h,[desert,temperate,snow],plateaus,cliffSeed);
        int DryZone(int x,int y) => Ground(x-y,x+y-2*Center)>3 ? Zone(x,y) : -1;
        var (_,gx,gy)=Sites[8];
        var (_,cx,cy)=Sites[9];
        terrain.Plateau(gx,gy,8,7,CliffRampRules.Loaded.ProvingGround,DryZone);
        terrain.Plateau(cx,cy,7,6,CliffPlateau.Gate.Closed,DryZone);
        LimitSlopes(h,WorldSize);

        var tiles = new List<MapTileEntry>(WorldSize * Size);
        // 原版格坐标从 1 开始。直接生成引擎使用的零基坐标，避免末端两格被越界裁掉。
        for (int row = 0; row < Size; row++)
        for (int col = 0; col < WorldSize; col++)
        {
            int x = row + (col+1)/2, y = row + Center - col/2;
            var slope = WeatherLabSlope.At(h,x,y);
            int z = slope.Level, mask = slope.Mask;
            double d = ground[row*WorldSize+col];
            int zone = Zone(x,y);
            var t = sets[zone];
            double patch = Patch(x,y);
            int tile = d < 0 ? t.Water : mask != 0 ? t.Ramp[mask] :
                d < 2.4 + .7*patch ? t.Sand :
                patch < -1.32 || (zone == 2 && z == MaxLevel) ? t.Rough :
                zone == 0 ? (d < 6 ? t.Lush : patch > .5 ? t.Sand : t.Clear) :
                patch > .66 ? t.Lush : t.Clear;
            tiles.Add(new MapTileEntry { X=(short)x, Y=(short)y, TileIndex=tile, Level=(byte)z });
        }
        terrain.Apply(tiles);
        return MapFile.CreateTerrain(DisplayName, "TEMPERATE", Size, Size, tiles);
    }

    internal static void LimitSlopes(byte[,] h,int width)
    {
        for (int dir = 1; dir >= -1; dir -= 2)
        for (int j = 0; j <= width; j++)
        for (int i = 0; i <= width; i++)
        {
            int x = dir > 0 ? i : width-i, y = dir > 0 ? j : width-j;
            if (i > 0) h[x,y] = (byte)Min(h[x,y], h[x-dir,y]+TerrainHeight.SlopeRise);
            if (j > 0)
                for (int u = Max(0,x-1); u <= Min(width,x+1); u++)
                    h[x,y] = (byte)Min(h[x,y], h[u,y-dir]+TerrainHeight.SlopeRise);
        }
    }

    public static void Populate(GameWorld world, Faction faction, bool startBase=true, int tanks=3, bool fleet=true)
    {
        world.PlayerFaction = faction;
        bool soviet = faction == Faction.Soviet;
        void Building(string type, int x, int y)
        {
            var def = BuildingCatalog.Get(type);
            world.PlaceStructure(type, Scenario.PlayerOwner, Center+x, Center+y, def.Width, def.Height, 0);
        }
        if (startBase)
        {
            Building(soviet ? BuildingCatalog.SovietConstructionYard : BuildingCatalog.ConstructionYard, -5, 4);
            Building(soviet ? BuildingCatalog.SovietPowerPlant : BuildingCatalog.PowerPlant, 0, 5);
            Building(soviet ? BuildingCatalog.SovietBarracks : BuildingCatalog.Barracks, 4, 5);
        }

        // 保留最初三辆的位置，沿码头向两侧展开，避开后方建筑和前方水域。
        ReadOnlySpan<int> pads = [-2,0,2,-4,4,-6,6,-8,8,-10];
        for (int i = 0; i < Min(tanks,pads.Length); i++)
            world.Spawn(soviet ? "htnk" : "gtnk", Scenario.PlayerOwner, Center+pads[i]+.5f, Center+2.5f, 1.8f);

        if (!fleet) return;
        string[] ships = soviet ? ["sapc", "hyd", "dred", "sqd", "sub"] : ["lcrf", "dest", "carrier", "aegis", "sub"];
        for (int i = 0; i < ships.Length; i++)
        {
            var ship = world.Spawn(ships[i], Scenario.PlayerOwner, Center-8f+i*4+.5f, Center-(i%2==0?6.5f:4.5f), 2f);
            if (!GameWorld.IsCarrier(ship)) continue;
            world.SpawnParkedAircraft(ProductCatalog.CarrierIntruderType, ship);
            world.SpawnParkedAircraft(ProductCatalog.CarrierBlackEagleType, ship);
        }
    }
}

#endif
