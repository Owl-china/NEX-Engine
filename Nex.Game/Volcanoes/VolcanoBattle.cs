#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using Nex.Engine.Formats;

namespace Nex.App;

// Map data only. MapScenario, not the Frontier demonstration, owns deployment.
internal sealed class VolcanoBattle
{
    internal readonly MapWaypoint[] Starts;
    internal readonly MapOverlay[] Minerals;
    private readonly List<(Vector2 Center,int Radius)> clearings=new();

    internal VolcanoBattle(Dictionary<string,string> rules)
    {
        string Read(string key)=>rules.TryGetValue(key,out var value) ? value
            : throw new FormatException("Missing [Skirmish] "+key);
        if(!int.TryParse(Read("BaseRadius"),out int radius) || radius is <4 or >20)
            throw new FormatException("Invalid [Skirmish] BaseRadius");
        static (int x,int y) Point(string[] parts)
        {
            if(parts.Length>=2 && int.TryParse(parts[0],out int x) && int.TryParse(parts[1],out int y)
                && FrontierVolcano.OnMap(x,y))return(x,y);
            throw new FormatException("Invalid skirmish cell");
        }
        MapWaypoint Start(string key,int index)
        {
            var parts=Read(key).Split(',');
            if(parts.Length!=2)throw new FormatException("Invalid [Skirmish] "+key);
            var (x,y)=Point(parts);
            clearings.Add((FrontierVolcano.Offset(x,y),radius));
            return new MapWaypoint{Index=index,X=x,Y=y};
        }
        Starts=[Start("Player",0),Start("Enemy",1)];
        if(Math.Max(Math.Abs(Starts[0].X-Starts[1].X),Math.Abs(Starts[0].Y-Starts[1].Y))<=radius*2)
            throw new FormatException("Overlapping volcanic bases");

        var fields=new List<MapOverlay>();
        var used=new HashSet<(int,int)>();
        void AddFields(string key,string type)
        {
            foreach(string field in Read(key).Split(' ',StringSplitOptions.RemoveEmptyEntries))
            {
                var parts=field.Split(',');
                if(parts.Length!=3 || !int.TryParse(parts[2],out int r) || r is <0 or >10)
                    throw new FormatException("Invalid [Skirmish] "+key);
                var (cx,cy)=Point(parts);
                clearings.Add((FrontierVolcano.Offset(cx,cy),r));
                for(int dy=-r;dy<=r;dy++)
                for(int dx=-r;dx<=r;dx++)
                {
                    if(Math.Abs(dx)+Math.Abs(dy)>r)continue;
                    int x=cx+dx,y=cy+dy;
                    if(!FrontierVolcano.OnMap(x,y) || !used.Add((x,y)))
                        throw new FormatException("Overlapping or invalid mineral cells");
                    foreach(var start in Starts)
                        if(Math.Abs(start.X-x)<4 && Math.Abs(start.Y-y)<4)
                            throw new FormatException("Minerals inside the construction yard");
                    fields.Add(new MapOverlay{X=x,Y=y,Name=type});
                }
            }
        }
        AddFields("Ore","TIB01");
        AddFields("Gems","GEM01");
        if(fields.Count==0)throw new FormatException("No skirmish mineral fields");
        Minerals=fields.ToArray();
    }

    internal bool Reserved(float u,float v,float pad)
    {
        foreach(var (p,r) in clearings)
            if(MathF.Abs(u-p.X)+2*MathF.Abs(v-p.Y)<=r*60+pad)return true;
        return false;
    }

    // Reject an invalid edited layout before opening a match. The ordinary
    // scenario fallback may relocate a spawn or place ore across a cliff.
    internal void Validate(VolcanicTerrain land)
    {
        foreach(var start in Starts)
        for(int dy=-2;dy<=3;dy++)
        for(int dx=-2;dx<=3;dx++)
            if(land.At(start.X+dx,start.Y+dy)!=VolcanicTile.Ash)
                throw new FormatException("Blocked starting area "+start.Index);
        foreach(var p in Minerals)
            if(land.At(p.X,p.Y)!=VolcanicTile.Ash)
                throw new FormatException($"Blocked mineral cell {p.X},{p.Y}");
    }
}
#endif
