#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Threading.Tasks;
using Nex.Core;
using Nex.Engine.Formats;
using static System.Math;

namespace Nex.App;

// 等经纬投影，每行交错两列。地理栅格的纵向分辨率加倍以匹配 60×30 等距格。
public sealed class EarthMap
{
    public const int Size=1536, Center=Size-1, Width=Size*2-1;
    private const int N=2*Size;
    public enum Biome : byte { Ocean, Grass, Desert, Snow, Ice, Marsh, Forest, Steppe, River }
    private readonly byte[] kind=new byte[N*N], elevation=new byte[N*N];
    public EarthMap()
    {
        using var stream=typeof(EarthMap).Assembly.GetManifestResourceStream("WorldGrid.gz")
            ?? throw new InvalidDataException("找不到世界地图地形数据");
        using var gzip=new GZipStream(stream,CompressionMode.Decompress);
        using var input=new BinaryReader(gzip);
        if (input.ReadUInt32()!=0x3158454E || input.ReadInt32()!=N)
            throw new InvalidDataException("世界地图栅格版本不匹配");
        gzip.ReadExactly(kind);
        gzip.ReadExactly(elevation);
    }

    private static int Index(int u,int v) => Clamp(u+Center,0,N-1)+N*Clamp(v+Center,0,N-1);
    public Biome At(int u,int v) => (Biome)kind[Index(u,v)];
    public Biome Cell(int x,int y) => At(x-y,x+y-2*Center);
    public static bool Water(Biome b) => b is Biome.Ocean or Biome.River;
    public static int Zone(Biome b) => b switch { Biome.Desert=>0, Biome.Snow or Biome.Ice=>2, _=>1 };

    // 海洋和河流本身没有气候。只在陆架范围寻找最近的岸，等距时避开沙漠和冰雪。
    private static readonly (int X,int Y,int D)[] CoastOffsets=BuildCoastOffsets();
    private static (int,int,int)[] BuildCoastOffsets()
    {
        const int radius=WaterDepthMap.BeachWidth+4;
        var points=new List<(int,int,int)>();
        for(int j=-radius;j<=radius;j++)
        for(int i=-radius;i<=radius;i++)
            if(i*i+j*j<=radius*radius)points.Add((i,j,i*i+j*j));
        points.Sort((a,b)=>a.Item3.CompareTo(b.Item3));
        return points.ToArray();
    }

    public bool TemperateCoast(int x,int y)
    {
        int nearest=int.MaxValue;
        foreach(var (dx,dy,d) in CoastOffsets)
        {
            if(d>nearest)break;
            int u=x-y+dx-dy,v=x+y+dx+dy-2*Center;
            if((uint)(u+Center)>=N || (uint)(v+Center)>=N)continue;
            var b=At(u,v);
            if(Water(b))continue;
            if(Zone(b)!=1)return false;
            nearest=d;
        }
        return nearest!=int.MaxValue;
    }
    public static (int X,int Y) Locate(double longitude,double latitude)
    {
        int col=Clamp((int)((180+longitude)*N/360),0,Width-1);
        int row=Clamp((int)((90-latitude)*Size/180),0,Size-1);
        return (row+(col+1)/2,row+Center-col/2);
    }

    public MapFile Generate(TileSetCatalog desert,TileSetCatalog meadow,TileSetCatalog snow,out byte[,] corners,List<CliffPlateau>? plateaus=null,int cliffSeed=1931)
    {
        WeatherLabMap.Tiles[] sets=[new(desert),new(meadow),new(snow)];
        var h=corners=new byte[Width+1,Width+1];
        for (int y=0;y<=Width;y++)
        for (int x=Max(0,y-Size);x<=Min(Width,y+Size);x++)
        {
            int u=x-y,v=x+y-2*Center-1;
            if (Abs(u)>Size || Abs(v)>Size+1) continue;
            int p=Index(u,v);
            if (Water((Biome)kind[p])) continue;
            // 压缩实际海拔到四级，保留盆地、高原、山脊与少量低地起伏。
            int meters=25*elevation[p];
            double height=meters+45*Sin(.27*u+.19*v)+38*Cos(.14*u-.25*v);
            h[x,y]=(byte)(height switch { <125=>0, <450=>1, <1100=>2, <2400=>3, _=>WeatherLabMap.MaxLevel });
        }
        for (int row=0;row<Size;row++)
        for (int col=0;col<Width;col++)
        {
            int x=row+(col+1)/2,y=row+Center-col/2;
            if (!Water(Cell(x,y))) continue;
            // 海岸曲面覆盖水格及其一圈邻格。让整个潮间带保持在水位，再向内陆限坡。
            h[x,y]=h[x+1,y]=h[x,y+1]=h[x+1,y+1]=0;
            if (Water(Cell(x-1,y)) && Water(Cell(x+1,y)) && Water(Cell(x,y-1)) && Water(Cell(x,y+1)) &&
                Water(Cell(x-1,y-1)) && Water(Cell(x+1,y-1)) && Water(Cell(x-1,y+1)) && Water(Cell(x+1,y+1))) continue;
            for(int i=Max(0,x-1);i<=Min(Width,x+2);i++)
            for(int j=Max(0,y-1);j<=Min(Width,y+2);j++) h[i,j]=0;
        }
        var terrain=new MixedTerrain(h,[desert,meadow,snow],plateaus,cliffSeed);
        terrain.Highlands(this);
        WeatherLabMap.LimitSlopes(h,Width);
        var list=new List<MapTileEntry>(Width*Size);
        for (int row=0;row<Size;row++)
        for (int col=0;col<Width;col++)
        {
            int x=row+(col+1)/2,y=row+Center-col/2;
            var b=Cell(x,y);
            var t=sets[Zone(b)];
            var slope=WeatherLabSlope.At(h,x,y);
            int tile=Water(b)? t.Water : slope.Mask!=0 ? t.Ramp[slope.Mask] :
                b switch { Biome.Desert=>t.Sand, Biome.Forest or Biome.Marsh=>t.Lush, Biome.Steppe=>t.Rough, _=>t.Clear };
            list.Add(new MapTileEntry { X=(short)x,Y=(short)y,TileIndex=tile,Level=(byte)slope.Level });
        }
        terrain.Apply(list);
        return MapFile.CreateTerrain("世界地图","TEMPERATE",Size,Size,list);
    }

    public static float Density(Biome b) => b switch
    {
        Biome.Ice=>0, Biome.Snow=>.155f, Biome.Desert=>.022f, Biome.Forest=>.66f,
        Biome.Marsh=>.23f, Biome.Steppe=>.061f, _=>.29f
    };

    // 在华东平原附近寻找完整平地，不填海也不压平山地。
    internal void Populate(GameWorld world, Faction side,byte[,] h)
    {
        world.PlayerFaction=side;
        bool soviet=side==Faction.Soviet;
        var (cx,cy)=Locate(117.2,34.4);
        bool Clear(int x,int y)
        {
            for(int j=-3;j<=3;j++)
            for(int i=-7;i<=7;i++)
                if (Water(Cell(x+i,y+j)) || world.TerrainAt(x+i,y+j)==TerrainType.Rock || WeatherLabSlope.At(h,x+i,y+j).Mask!=0) return false;
            return true;
        }
        for(int r=0;r<80;r++)
        for(int y=cy-r;y<=cy+r;y++)
        for(int x=cx-r;x<=cx+r;x++)
        {
            if(Max(Abs(x-cx),Abs(y-cy))!=r || !Clear(x,y)) continue;
            void Place(string name,int dx)
            {
                var def=BuildingCatalog.Get(name);
                world.PlaceStructure(name,Scenario.PlayerOwner,x+dx,y-2,def.Width,def.Height,0);
            }
            Place(soviet?BuildingCatalog.SovietConstructionYard:BuildingCatalog.ConstructionYard,-5);
            Place(soviet?BuildingCatalog.SovietPowerPlant:BuildingCatalog.PowerPlant,0);
            Place(soviet?BuildingCatalog.SovietBarracks:BuildingCatalog.Barracks,4);
            for(int i=-1;i<=1;i++)
                world.Spawn(soviet?"htnk":"gtnk",Scenario.PlayerOwner,x+.5f+i*2,y+2.5f,1.8f);
            Base=(x,y);
            return;
        }
        throw new InvalidDataException("世界地图缺少基地平地");
    }
    public (int X,int Y) Base { get; private set; }

    // 地图总览直接使用战场的地理栅格。连续海拔用于山脊明暗，海底深度决定水色。
    internal byte[] Atlas()
    {
        Vector3[] colors=[new(18,55,83),new(110,149,93),new(218,175,109),new(158,182,174),
            new(214,235,244),new(58,133,121),new(37,111,72),new(172,163,96),new(72,159,178)];
        byte[] rgb=new byte[N*Size*4];
        Parallel.For(0,Size,j=>{
            for(int i=0;i<N;i++)
            {
                int p=j*2*N+i,k=(j*N+i)*4;
                int left=Max(0,p-1),right=Min(kind.Length-1,p+1),north=Max(0,p-2*N),south=Min(kind.Length-1,p+2*N);
                byte b=kind[p];
                float z=elevation[p], gradient=elevation[right]-elevation[left]+elevation[south]-elevation[north];
                Vector3 c=colors[b];
                if (b==0)
                {
                    c=Vector3.Lerp(new(16,49,78),new(45,116,145),MathF.Exp(-z*.022f));
                    if(kind[left]!=0||kind[right]!=0||kind[north]!=0||kind[south]!=0) c+=new Vector3(28,39,36);
                    c*=1+Clamp(gradient*.0018f,-.15f,.15f);
                }
                else if(b!=(byte)Biome.River)
                {
                    if (b!=(byte)Biome.Ice)
                    {
                        c=Vector3.Lerp(c,new(147,122,94),Min(.82f,z*.008f));
                        c=Vector3.Lerp(c,new(238,234,222),Clamp((z-92)*.009f,0,1));
                    }
                    c*=1+Clamp(gradient*.0105f,-.39f,.31f);
                }
                rgb[k]=(byte)Clamp(c.X,0,255); rgb[k+1]=(byte)Clamp(c.Y,0,255);
                rgb[k+2]=(byte)Clamp(c.Z,0,255); rgb[k+3]=255;
            }
        });
        return rgb;
    }
}
#endif
