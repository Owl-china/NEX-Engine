#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using Nex.Engine.Formats;
using static System.Math;

namespace Nex.App;

// 独立月面样地。只保存布局规则，图像和调色板由当前安装的 LUNAR 剧场提供。
internal static class LunarLabMap
{
    public const int Size = 64;
    public const int Width = 2*Size-1;
    const int Center = Size-1;

    public static MapFile Generate(TileSetCatalog catalog)
    {
        int Start(string file, int count)
        {
            int index = 0;
            foreach (var set in catalog.Sets)
            {
                if (set.FileName.Equals(file,StringComparison.OrdinalIgnoreCase) && set.TilesInSet >= count)
                    return index;
                index += set.TilesInSet;
            }
            throw new InvalidDataException($"月球剧场缺少 {file} 地块集");
        }
        int soil = Start("Clear",1), dark = Start("Ruff",1), light = Start("Green",1);
        int darkEdge = Start("clat",16), lightEdge = Start("glat",16), ramps = Start("slope",20);
        int crater = Start("crtr",8), fissure = Start("Crevas",6);
        var corners = new byte[Width+1,Width+1];
        for (int x=0; x<=Width; x++)
        for (int y=0; y<=Width; y++)
        {
            double u=x-y, v=x+y-2*Center-1;
            double ridge = Abs(v+.44*u+4*Sin(.16*u)+1.6*Sin(.23*v));
            double z = (ridge-12)/4.5 + .31*Sin(.37*u+.1*v)+.22*Cos(.34*v);
            corners[x,y]=(byte)Clamp((int)Round(z),0,3);
        }
        WeatherLabMap.LimitSlopes(corners,Width);
        var cells = new Dictionary<(int,int),MapTileEntry>(Size*Width);
        for (int row=0; row<Size; row++)
        for (int col=0; col<Width; col++)
        {
            int x=row+(col+1)/2, y=row+Center-col/2;
            var slope=WeatherLabSlope.At(corners,x,y);
            int ramp=WeatherLabSlope.Templates[slope.Mask];
            double u=x-y, v=x+y-2*Center;
            double tone=Sin(.27*u+.14*v)+Cos(.31*v-.11*u)+.55*Sin(.49*u-.38*v)+.25*Cos(1.3*v+.78*u);
            int tile=ramp!=0 ? ramps+ramp-1 : tone>1.55 ? light : tone< -1.4 ? dark : soil;
            cells[(x,y)]=new MapTileEntry { X=(short)x,Y=(short)y,Level=(byte)slope.Level,TileIndex=tile };
        }

        // 只在同高度平地放完整模板，保留模板空格，多格陨坑和裂隙互不覆盖。
        bool Place(int id,int x,int y)
        {
            if (!catalog.TryResolveTile(id,out int set,out int piece) ||
                catalog.GetTileVariant(set,piece,0) is not {} tmp)
                throw new InvalidDataException($"缺少月面地块 {id}");
            if (!cells.TryGetValue((x,y),out var root)) return false;
            for(int j=0;j<tmp.Height;j++)
            for(int i=0;i<tmp.Width;i++)
                if(!cells.TryGetValue((x+i,y+j),out var tile) || tile.Level!=root.Level ||
                    tile.TileIndex!=soil) return false;
            for(int k=0;k<tmp.Images.Count;k++)
            {
                if(tmp.Images[k].IsEmpty) continue;
                var key=(x+k%tmp.Width,y+k/tmp.Width);
                cells[key]=cells[key] with { TileIndex=id,SubTileIndex=(byte)k };
            }
            return true;
        }
        // 保证初始镜头能查看一条裂隙，其他位置保持自然分布。
        bool placed=false;
        for(int r=0;r<12 && !placed;r++)
        for(int dx=-r;dx<=r && !placed;dx++)
        for(int dy=-r;dy<=r && !placed;dy++)
            if(Max(Abs(dx),Abs(dy))==r) placed=Place(fissure+4,Center-3+dx,Center-1+dy);
        var rng=new Random(1737);
        for(int i=0;i<1300;i++)
        {
            int x=rng.Next(Width), y=rng.Next(Width);
            if(Abs(x-y)<5 && Abs(x+y-2*Center)<5) continue;
            Place(i%15==0 ? fissure+rng.Next(6) : crater+rng.Next(8),x,y);
        }

        // LAT 遮罩的四位对应 -Y、+X、+Y、-X。只向普通月壤过渡。
        bool Same(int x,int y,int id) => cells.TryGetValue((x,y),out var n) && n.TileIndex==id;
        var tiles=new List<MapTileEntry>(cells.Count);
        foreach(var t in cells.Values)
        {
            int id=t.TileIndex, x=t.X, y=t.Y;
            if(id==light || id==dark)
            {
                int mask=(Same(x,y-1,id)?0:1)|(Same(x+1,y,id)?0:2)|
                         (Same(x,y+1,id)?0:4)|(Same(x-1,y,id)?0:8);
                if(mask!=0) id=(id==light?lightEdge:darkEdge)+mask;
            }
            tiles.Add(t with { TileIndex=id });
        }
        return MapFile.CreateTerrain("月面样地","LUNAR",Size,Size,tiles);
    }
}
#endif


