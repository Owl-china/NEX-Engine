#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using Nex.Core;
using Nex.Engine.Formats;
using Nex.Engine.Rendering;

namespace Nex.App;

// All coordinates in the plan are relative to the middle of the crossroads.
// Street furniture uses the same civic art and depth sorting as the city theatre.
internal sealed class FrontierCity
{
    internal const int Radius = 14;
    internal readonly record struct Site(int X,int Y,CivicPlan Plan,bool Detail);
    internal readonly List<Site> Sites = new();
    internal readonly List<(int X,int Y,int Species)> Trees = new();
    private readonly Dictionary<(int,int),(int Tile,byte Sub)> _tiles = new();

    internal FrontierCity(TileSetCatalog temperate)
    {
        var (cx,cy) = FrontierMap.City;
        var pavement = new HashSet<(int,int)>();
        void Pave(int x,int y,int w,int h)
        {
            for (int j=0;j<h;j++)
            for (int i=0;i<w;i++) pavement.Add((x+i,y+j));
        }
        void SiteAt(int x,int y,string id,bool detail=false)
        {
            var plan=CivicPlan.All.GetValueOrDefault(id) ?? CivicMesh.Streetscape[id];
            Sites.Add(new(cx+x,cy+y,plan,detail));
        }
        void Tree(int x,int y,int species=9) => Trees.Add((cx+x,cy+y,species));

        // Skyline at the back, low roofs and open lawns towards the camera.
        Pave(-13,-11,4,10);
        Pave(-10,-9,9,8);
        Pave(-7,-13,6,5);
        SiteAt(-13,-10,"NXCV021"); // office
        SiteAt(-13,-6,"NXCV042");  // library
        SiteAt(-6,-13,"NXCV022");  // twin towers
        // Leave the diagonal from the command post to the junction open as a plaza.
        SiteAt(-12,-3,"CAPARK01");
        SiteAt(-6,-3,"CIVIBED");
        SiteAt(-3,-6,"CIVIBED");
        SiteAt(-5,-2,"CAPARK05");
        SiteAt(-4,-8,"CAPARK01");
        SiteAt(-11,-7,"CIVICAR2",true);
        SiteAt(-6,-2,"CAMISC04",true);
        Tree(-12,-14,12); Tree(-10,-13); Tree(-10,-3); Tree(-2,-9); Tree(-2,-5);

        // Upper shopping street, with parking bays off the carriageway.
        Pave(2,-12,10,10);
        Pave(3,-13,6,1);
        Pave(12,-9,2,6);
        SiteAt(3,-13,"NXCV016");
        SiteAt(7,-12,"NXCV017");
        SiteAt(3,-6,"NXCV035");
        SiteAt(7,-5,"NXCV031");
        SiteAt(10,-6,"NXCV082");
        SiteAt(4,-3,"CAMSC02");
        SiteAt(5,-3,"CAMSC03");
        SiteAt(11,-11,"CIVICAR5",true);
        SiteAt(11,-10,"CIVICAR6",true);
        SiteAt(8,-3,"CAURB02",true);
        Tree(2,-11); Tree(6,-10); Tree(11,-13,5); Tree(13,-11,15);
        Tree(2,-6); Tree(6,-3); Tree(9,-3); Tree(13,-4,12);

        // Museum square and a public garden. Unpaved cells keep the natural map surface.
        Pave(-13,2,12,2);
        Pave(-13,4,8,4);
        Pave(-6,4,5,3);
        Pave(-5,7,2,5);
        Pave(-11,9,7,2);
        Pave(-10,8,4,4);
        SiteAt(-12,3,"NXCV050");
        SiteAt(-5,4,"NXCV092");    // clock tower
        SiteAt(-9,9,"CAPARK03");
        SiteAt(-10,7,"CAPARK01");
        SiteAt(-6,9,"CAPARK05");
        SiteAt(-4,11,"CAPARK04");
        SiteAt(-7,3,"CIVIBED");
        SiteAt(-7,5,"CIVIBED");
        SiteAt(-4,3,"CIVIPOST",true);
        Tree(-13,5,11); Tree(-12,8,12); Tree(-13,10,14); Tree(-11,12,5);
        Tree(-9,13,17); Tree(-7,12,12); Tree(-5,13,6); Tree(-3,11,15);
        Tree(-3,8); Tree(-6,7); Tree(-11,2); Tree(-5,2);

        // Low-rise residential end with a small clinic and front gardens.
        Pave(2,2,11,4);
        Pave(2,6,10,3);
        Pave(5,9,6,4);
        SiteAt(3,3,"NXCV031");
        SiteAt(3,6,"NXCV033");
        SiteAt(4,10,"NXCV001");
        SiteAt(10,3,"NXCV061");
        SiteAt(10,7,"NXCV002");
        SiteAt(10,11,"NXCV001");
        SiteAt(5,4,"CIVIBED");
        SiteAt(11,5,"CIVICAR4",true);
        SiteAt(10,9,"CAMISC04",true);
        Tree(3,8,5); Tree(2,11,13); Tree(4,12,12); Tree(6,9);
        Tree(13,6,11); Tree(12,10,17); Tree(13,11,15); Tree(10,13,7);
        foreach (int offset in new[]{-10,-2,2,10})
        {
            SiteAt(offset,-2,"CIVILAMP");
            SiteAt(offset,2,"CIVILAMP");
            if (Math.Abs(offset)>2)
            {
                SiteAt(-2,offset<0?-8:offset,"CIVILAMP");
                SiteAt(2,offset,"CIVILAMP");
            }
        }

        // Look up families by name. The global tile numbers differ between MIX versions.
        int Find(string name,int count)
        {
            int start=0;
            foreach(var set in temperate.Sets)
            {
                if (set.FileName.Equals(name,StringComparison.OrdinalIgnoreCase) && set.TilesInSet>=count)
                    return start;
                start+=set.TilesInSet;
            }
            return -1;
        }
        int slab=Find("Pvclr",1), edge=Find("plat",16);
        int road=Find("Proad",9), end=Find("p_end",4);
        void Stamp(int x,int y,int tile,int sub)
        {
            if(tile>=0) _tiles[(cx+x,cy+y)]=(tile,(byte)sub);
        }
        void Road(int x,int y,int variant,int sub)
        {
            if(road>=0) Stamp(x,y,road+variant,sub);
            else Stamp(x,y,slab,0);
        }
        void End(int x,int y,int variant,int sub)
        {
            if(end>=0) Stamp(x,y,end+variant,sub);
            else Road(x,y,variant%2,sub);
        }

        // The three-cell main roads and their side streets are continuous through the junctions.
        for(int i=-Radius;i<=Radius;i++)
        for(int j=-1;j<=1;j++)
        {
            if(Math.Abs(i)==Radius)
            {
                End(i,j,i<0?2:0,j+1);
                End(j,i,i<0?1:3,j+1);
            }
            else
            {
                Road(i,j,0,j+1);
                Road(j,i,1,j+1);
            }
            if(i is <=-2 and >=-12) Road(-8+j,i,1,j+1);
            if(i is >=2 and <=12) Road(i,-8+j,0,j+1);
            if(i is >=2 and <=11) Road(8+j,i,1,j+1);
        }
        for(int j=-1;j<=1;j++)
        {
            End(-8+j,-13,1,j+1);
            End(13,-8+j,0,j+1);
            End(8+j,12,3,j+1);
        }
        void Junction(int x,int y,int variant)
        {
            for(int j=0;j<3;j++)
            for(int i=0;i<3;i++) Road(x+i-1,y+j-1,variant,i+j*3);
        }
        Junction(0,0,2);
        Junction(-8,0,7);
        Junction(0,-8,8);
        Junction(8,0,5);

        // The four bits of the temperate LAT mask point to grass along -Y,+X,+Y,-X.
        bool Hard(int x,int y)=>pavement.Contains((x,y)) || _tiles.ContainsKey((cx+x,cy+y));
        foreach(var (x,y) in pavement)
        {
            if(_tiles.ContainsKey((cx+x,cy+y)))continue;
            int mask=(Hard(x,y-1)?0:1)|(Hard(x+1,y)?0:2)|(Hard(x,y+1)?0:4)|(Hard(x-1,y)?0:8);
            Stamp(x,y,edge>=0 && mask!=0 ? edge+mask : slab,0);
        }
    }

    internal bool TryTile(int x,int y,out int tile,out byte sub)
    {
        bool found=_tiles.TryGetValue((x,y),out var cell);
        (tile,sub)=cell;
        return found;
    }

    internal void Block(GameWorld world)
    {
        foreach(var site in Sites)
            if(site.Plan.Style!="Street")
                world.FillTerrain(site.X,site.Y,site.Plan.W,site.Plan.H,TerrainType.Rock);
        foreach(var (x,y,_) in Trees)
            world.FillTerrain(x,y,1,1,TerrainType.Decoration);
    }
}

public sealed partial class Ra2Game
{
    private void BakeFrontierCity(IsoTileSurface surface,float scale)
    {
        var city=_frontierCity!;
        var sites=city.Sites.Where(s=>!s.Detail || GraphicsQuality.Active.FieldDetail)
            .OrderBy(s=>s.X+s.Y).ToArray();
        var art=PrepareCivic(sites.Select(s=>s.Plan.Id));
        foreach(var site in sites)
            if(art.TryGetValue(site.Plan.Id,out var family))
                AddCivic(surface,scale,site.Plan.Id,site.X,site.Y,family);

        var trees=_zoneTrees[ZoneTemperate];
        if(trees.Count==0)return;
        foreach(var (x,y,species) in city.Trees)
        {
            var sprite=trees[(species-1)%trees.Count];
            var (sx,sy)=TerrainCanvasPosition(x,y);
            int top=sy+TileHeight-6-sprite.BaseRow-TileLevelAtCell(x,y)*TileHeight/2;
            _decorations.Add((sprite,sx+TileWidth/2-sprite.Width/2,top,x,y));
        }
        // VisibleDecorations binary-searches this order, even with grass turned off.
        _decorations.Sort(static (a,b)=>(a.CellX+a.CellY).CompareTo(b.CellX+b.CellY));
    }
}
#endif
