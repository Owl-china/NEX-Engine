#if NEX_BETA
using System;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.App;

// A configurable crossing over the existing tidal inlet. Never move the shoreline.
internal sealed record FrontierBridge(int X,int Y,int Cells,int Width,int Level,RuleRow Site,RuleRow Rules)
{
    internal static FrontierBridge? Read()
    {
        if(BattleRules.Active is not {} config)return null;
        var r=config.Row("NexBridges");
        var f=config.Row("FrontierBridge");
        if(!r.Has("Enabled",true) || !f.Has("Enabled"))return null;
        int x=f.Int("X",71),y=f.Int("Y",83),n=f.Int("Cells",18,3,64),w=r.Int("MapWidth",3,1,9)|1;
        if(x<1 || y<1 || x>=FrontierMap.Width-w || y>=FrontierMap.Width-n)return null;
        return new(x,y,n,w,f.Int("Level",4,1,TerrainHeight.CliffRise),f,r);
    }

    private const int Landing=2;
    private int Runout=>Site.Int("RoadRunout",2,1,5);
    private int Reach=>Landing+Level+Runout;

    // Work in corner space. Both edges of every lane share the same profile.
    // The shoreline pass and the normal slope solver have final authority.
    internal void Grade(byte[,] corners)
    {
        foreach(int sign in new[]{-1,1})
        for(int d=-Level;d<=Reach;d++)
        for(int x=Math.Max(0,X-Level);x<=Math.Min(X+Width+Level,FrontierMap.Width);x++)
        {
            int y=(sign<0?Y:Y+Cells)+sign*d;
            if((uint)y>FrontierMap.Width)continue;
            int shoulder=Math.Max(0,Math.Max(X-x,x-X-Width));
            int grade=Math.Max(0,Level-Math.Max(-d,d-Landing));
            int floor=Math.Min(grade,Level-shoulder);
            corners[x,y]=(byte)Math.Clamp((int)corners[x,y],floor,grade+shoulder);
        }
    }

    internal bool Reserved(int x,int y) => x>=X-Level-1 && x<=X+Width+Level &&
        y>=Y-Reach-1 && y<=Y+Cells+Reach;

    internal bool TryPave(TileSetCatalog catalog,int x,int y,WeatherLabSlope slope,
        ref int tile,ref byte sub,ref byte z)
    {
        if(Width!=3 || x<X-1 || x>X+Width)return false;
        bool north=y<=Y;
        int d=north ? Y-1-y : y-Y-Cells;
        if(d< -1 || d>=Reach || !Site.Has("ApproachTiles",true))return false;
        int lane=x-X;
        if(d<Landing && Level==TerrainHeight.CliffRise)
        {
            int part=(north?1-d:d)*5+lane+1;
            return BridgeApproach.Tile(catalog,"Ovrps",north?3:5,part,slope,ref tile,ref sub,ref z);
        }
        if(d<0 || lane<0 || lane>=Width)return false;
        var (family,index)=slope.Mask switch
        {
            3 or 12 => ("Prslpe",WeatherLabSlope.Templates[slope.Mask]-1),
            0 when d==Reach-1 => ("p_end",north?1:3),
            0 => ("Proad",1),
            _ => ("",-1)
        };
        return index>=0 && BridgeApproach.Tile(catalog,family,index,lane,slope,ref tile,ref sub,ref z);
    }

    internal BridgeSpan? Place(GameWorld w)
    {
        var b=w.AddBridge(X,Y,false,Cells,Width,Level,!Site.Has("Broken"),Rules.Has("HighUnderpass",true),"High");
        if(b==null)return null;
        foreach(var key in new[]{"NorthHut","SouthHut"})
            if(Site.List(key) is [var a,var c] && int.TryParse(a,out int hx) && int.TryParse(c,out int hy) &&
                w.IsInside(hx,hy) && w.TerrainAt(hx,hy)==TerrainType.Clear)
                w.LinkBridgeHut(b,hx,hy);
        return b;
    }

    internal void Deploy(GameWorld w,FrontierRules rules)
    {
        if(!Site.Has("Units",true) || rules.Opponent!=0 || w.Bridges.Count==0)return;
        bool red=w.PlayerFaction==Faction.Soviet;
        void PlaceUnit(string key,string type,bool ship=false)
        {
            if(Site.List(key) is not [var a,var c] || !int.TryParse(a,out int x) || !int.TryParse(c,out int y) ||
                !w.IsInside(x,y) || w.HasUnitAt(x,y) || !w.IsPassable(x,y,false,false,ship))return;
            if(ship && !(w.Sea?.Speed(x,y,MarineAccess.Ship)>0))return;
            w.Spawn(type,Scenario.PlayerOwner,x+.5f,y+.5f,1.8f);
        }
        PlaceUnit("Engineer",ProductCatalog.EngineerType);
        if(rules.Tanks>0)
        {
            PlaceUnit("Tank",red?"htnk":"gtnk");
            if(Rules.Has("GroundUnderpass",true) && Rules.Has("HighUnderpass",true))
                PlaceUnit("UnderpassTank",red?"htnk":"gtnk");
        }
        if(rules.Fleet)PlaceUnit("Ship",Site[red?"SovietShip":"AlliedShip"]??"hyd",true);
        w.Fog.Recompute(w,Scenario.PlayerOwner);
    }
}
#endif
