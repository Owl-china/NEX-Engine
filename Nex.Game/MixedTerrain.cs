#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine.Formats;
using static System.Math;

namespace Nex.App;

/// <summary>台地中心、四周崖线和可选坡口。坡口原点为上端第一个坡格的顶角。</summary>
public readonly record struct CliffPlateau(int X,int Y,int RadiusX,int RadiusY,CliffPlateau.Gate Opening)
{
    public enum Gate { Closed, X, Y }
    public const int LaneCount=4;
    internal int GapX => 2*(RadiusX/2);
    internal int GapY => 2*(RadiusY/2);
    public int RampX => Opening==Gate.X ? X+RadiusX-1 : X-RadiusX+GapX;
    public int RampY => Opening==Gate.Y ? Y+RadiusY-1 : Y-RadiusY+GapY;
    public bool OnRamp(int x,int y)
    {
        int run=Opening==Gate.X ? x-RampX : y-RampY;
        int lane=Opening==Gate.X ? y-RampY : x-RampX;
        return Opening!=Gate.Closed && (uint)run<TerrainHeight.SlopesPerCliff && (uint)lane<LaneCount;
    }
}

// 先定整座台地的轮廓和坡口，再一次提交。任何一片缺失时保留原地形，不能留下漏口。
internal sealed class MixedTerrain
{
    private readonly byte[,] h;
    private readonly TileSetCatalog[] catalogs;
    private readonly int size,seed;
    private readonly Dictionary<int,MapTileEntry> walls=new();
    private readonly List<CliffPlateau>? sites;

    internal MixedTerrain(byte[,] heights,TileSetCatalog[] catalogs,List<CliffPlateau>? sites,int seed)
    {
        h=heights;
        this.seed=seed;
        size=h.GetLength(0)-1;
        this.catalogs=catalogs;
        this.sites=sites;
        sites?.Clear();
    }

    // 菱形行序不变。先生成常规地面，再以完整模板替换崖线所在格。
    internal void Apply(List<MapTileEntry> tiles)
    {
        int mid=size/2;
        foreach(var wall in walls.Values)
        {
            int i=((wall.X+wall.Y-mid)/2)*size+wall.X-wall.Y+mid;
            if (tiles[i].X!=wall.X || tiles[i].Y!=wall.Y)
                throw new InvalidOperationException("台地不在有效地形内");
            tiles[i]=wall;
        }
    }

    internal bool Plateau(int cx,int cy,int rx,int ry,CliffPlateau.Gate gate,Func<int,int,int> landZone)
    {
        int x0=cx-rx,y0=cy-ry,w=rx*2,d=ry*2;
        int zone=landZone(cx,cy);
        if (zone<0 || rx<6 || ry<6) return false;
        // 轮廓外留两格平地，再交给限坡算法接回原地面。不能跨水、越界或截断另一座台地。
        for(int x=x0-6;x<=x0+w+6;x++)
        for(int y=y0-6;y<=y0+d+6;y++)
            if (Abs(x-y)>size/2 || Abs(x+y-size+1)>size/2 ||
                landZone(x,y)!=zone || walls.ContainsKey(y*size+x)) return false;

        var cat=catalogs[zone];
        if(cat.CliffSet<0) return false;
        int first=0;
        for(int i=0;i<cat.CliffSet;i++) first+=cat.Sets[i].TilesInSet;
        var pieces=new Dictionary<int,MapTileEntry>();
        var site=new CliffPlateau(cx,cy,rx,ry,gate);
        var rand=new Random(unchecked(seed ^ (cx*73856093) ^ (cy*19349663)));
        double a=rand.NextDouble()*Tau,b=rand.NextDouble()*Tau,c=rand.NextDouble()*Tau;
        var high=new HashSet<(int x,int y)>();
        bool AlongGate(int x,int y,int margin) =>
            gate==CliffPlateau.Gate.X && x>=rx && y>=site.GapY-margin && y<site.GapY+CliffPlateau.LaneCount+margin ||
            gate==CliffPlateau.Gate.Y && y>=ry && x>=site.GapX-margin && x<site.GapX+CliffPlateau.LaneCount+margin;
        // 极角首尾连续。大尺度改变台地轮廓，小尺度形成岩岬和凹湾，坡口两肩留足直段。
        for(int y=-2;y<=d+2;y++)
        for(int x=-2;x<=w+2;x++)
        {
            double u=(x-rx)/(double)rx,v=(y-ry)/(double)ry,t=Atan2(v,u);
            double radius=1+.125*Sin(3*t+a)+.105*Sin(5*t+b)+.07*Sin(8*t+c);
            bool inside=Pow(Abs(u),2.55)+Pow(Abs(v),2.55)<=Pow(radius,2.55);
            if(AlongGate(x,y,2)) inside=gate==CliffPlateau.Gate.X ? x<=w : y<=d;
            if(inside) high.Add((x,y));
        }
        bool High(int x,int y) => high.Contains((x,y));
        int Key(int x,int y) => (y0+y)*size+x0+x;
        bool Free(int x,int y) => !pieces.ContainsKey(Key(x,y)) && !AlongGate(x,y,0);
        bool Edge(int x,int y)
        {
            if(!High(x,y) || !Free(x,y)) return false;
            for(int i=-1;i<=1;i++)
            for(int j=-1;j<=1;j++)
                if(!High(x+i,y+j)) return true;
            return false;
        }
        bool FrontX(int x,int y) => Edge(x,y) && !High(x+1,y) && Free(x+1,y);
        bool FrontY(int x,int y) => Edge(x,y) && !High(x,y+1) && Free(x,y+1);
        bool Place(int x,int y,int id)
        {
            var tmp=cat.GetTileVariant(cat.CliffSet,id-1,0);
            if(tmp==null) return false;
            int before=pieces.Count;
            for(int i=0;i<tmp.Images.Count;i++)
            {
                var image=tmp.Images[i];
                if(image.IsEmpty) continue;
                int u=x+i%tmp.Width,v=y+i/tmp.Width;
                if(!Free(u,v) || image.Height!=TerrainHeight.CliffLevel(0,High(u,v))) return false;
                pieces.Add(Key(u,v),new MapTileEntry {
                    X=(short)(x0+u),Y=(short)(y0+v),TileIndex=first+id-1,
                    SubTileIndex=(byte)i,Level=image.Height
                });
            }
            return pieces.Count>before;
        }

        // 先处理共用两个面的转角，按模板的完整非空子格占位。09–11 为凸角，12–14 为内角。
        for(int y=-2;y<=d+3;y++)
        for(int x=-2;x<=w+3;x++)
        {
            if(FrontX(x,y) && FrontY(x,y) && !Place(x,y,rand.Next(9,12))) return false;
            if(!High(x,y) && Free(x,y) && High(x-1,y) && High(x,y-1) &&
                !Place(x,y,rand.Next(12,15))) return false;
        }
        // 斜行、双格直段、单格收头按邻格方向选择，背沿与向阳面的模板不可互换。
        foreach(var (x,y) in high)
        {
            if(FrontX(x,y))
            {
                int id=FrontX(x+1,y+1) ? rand.Next(19,22) :
                    FrontX(x,y+1) ? rand.Next(15,18) : rand.Next(2)==0 ? 18 : 22;
                if(!Place(x,y,id)) return false;
            }
            else if(FrontY(x,y))
            {
                int id=FrontY(x+1,y+1) ? rand.Next(3) switch { 0=>1,1=>3,_=>4 } :
                    FrontY(x+1,y) ? rand.Next(5,8) : rand.Next(2)==0 ? 2 : 8;
                if(!Place(x,y,id)) return false;
            }
        }
        for(int y=-2;y<=d+2;y++)
        for(int x=-2;x<=w+2;x++)
        {
            if(!Edge(x+1,y) || !Edge(x,y+1)) continue;
            if(!High(x,y) && Edge(x+1,y+1))
            {
                if(!Place(x,y,rand.Next(2)==0?28:32)) return false;
            }
            else if(Edge(x,y) && !High(x-1,y) && !High(x,y-1))
            {
                if(!Place(x,y,rand.Next(2)==0?27:31)) return false;
            }
        }
        foreach(var (x,y) in high)
        {
            if(!Edge(x,y)) continue;
            bool north=!High(x,y-1),west=!High(x-1,y);
            int id=north && west ? rand.Next(29,31) :
                north ? (Edge(x+1,y) && !High(x+1,y-1) ? rand.Next(23,26) : 26) :
                west ? (Edge(x,y+1) && !High(x-1,y+1) ? rand.Next(35,38) : 38) :
                !High(x+1,y+1) ? rand.Next(33,35) : rand.Next(39,41);
            if(!Place(x,y,id)) return false;
        }

        // 以向内收一格的顶面为源，向外每格降一级。坡口使用这些原生共享角点，
        // 其余边缘在连续底面上铺真正的 0/4 崖块。外围保持原有水陆和坡向。
        const int rise=TerrainHeight.CliffRise;
        var relief=new byte[w+13,d+13];
        foreach(var (x,y) in high)
        {
            bool summit=true;
            for(int j=-2;j<=1 && summit;j++)
            for(int i=-2;i<=1;i++)
                if(!High(x+i,y+j)) { summit=false; break; }
            if(!summit) continue;
            for(int j=1-rise;j<rise;j++)
            for(int i=1-rise;i<rise;i++)
            {
                int z=rise-Max(Abs(i),Abs(j));
                ref byte current=ref relief[x+i+6,y+j+6];
                if(z>current) current=(byte)z;
            }
        }
        for(int y=-6;y<=d+6;y++)
        for(int x=-6;x<=w+6;x++)
        {
            int edge=Max(Abs(x-rx)-rx,Abs(y-ry)-ry);
            int retain=Max(0,edge-4);
            h[x0+x,y0+y]=Max(relief[x+6,y+6],(byte)Min(retain,h[x0+x,y0+y]));
        }
        foreach(var (key,cell) in pieces) walls.Add(key,cell);
        if(sites is ScenePlateaus scene) scene.AddContour(site,high);
        sites?.Add(site);
        return true;
    }

    // 从已有四级山地中选起伏明显、远离海岸的峰顶，控制密度并避开基地平原。
    internal void Highlands(EarthMap earth)
    {
        int Land(int x,int y)
        {
            var b=earth.Cell(x,y);
            return EarthMap.Water(b) || b==EarthMap.Biome.Ice ? -1 : EarthMap.Zone(b);
        }
        var centers=new List<(int x,int y)>();
        for(int y=20;y<size-20;y+=4)
        for(int x=20;x<size-20;x+=4)
        {
            if(h[x,y]!=TerrainHeight.CliffRise || h[x+2,y]!=TerrainHeight.CliffRise || h[x,y+2]!=TerrainHeight.CliffRise ||
               Min(Min(h[x-12,y],h[x+12,y]),Min(h[x,y-12],h[x,y+12]))>2) continue;
            if(centers.Exists(c=>Max(Abs(x-c.x),Abs(y-c.y))<140)) continue;
            var gate=(centers.Count%3) switch { 0=>CliffPlateau.Gate.X,1=>CliffPlateau.Gate.Y,_=>CliffPlateau.Gate.Closed };
            if(Plateau(x,y,6+(x%3),6+(y%3),gate,Land)) centers.Add((x,y));
        }
    }
}
#endif


