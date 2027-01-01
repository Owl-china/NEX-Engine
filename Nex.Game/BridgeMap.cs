#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.App;

/// <summary>Read both road layers from the original map, preserving the terrain beneath the deck.</summary>
internal static class BridgeMap
{
    const int Row=PackedOverlay.Row;

    internal static void Restore(GameWorld world,MapFile map,TileSetCatalog catalog)
    {
        var rules=BattleRules.Active?.Row("NexBridges");
        if(rules?.Has("Enabled",true)==false || rules?.Has("ReadOverlayPack",true)==false ||
            map.OverlayPack==null || map.OverlayDataPack==null ||
            PackedOverlay.Plane(map.OverlayPack) is not {} types ||
            PackedOverlay.Plane(map.OverlayDataPack) is not {} frames)return;
        RestorePacked(world,map.Tiles,map.Structures,catalog,types,frames,rules);
    }

    // Overlay IDs below are zero-based declaration positions in [OverlayTypes],
    // not the sparse numeric keys in rulesmd.ini. 255 denotes an empty cell.
    static (string Kind,string File) High(int type) => type switch
    {
        24 or 25 => ("High","bridge"),
        59 or 60 => ("Rail","railbrdg"),
        237 or 238 => ("HighWood","bridgb"),
        _ => default
    };

    static int LowPart(int type) => type switch
    {
        >=74 and <=101 => type-73,
        >=205 and <=232 => type-204,
        // Alternate end overlays, ordered like the four normal end pieces.
        >=122 and <=125 => 19+(type-122)*2,
        >=233 and <=236 => 19+(type-233)*2,
        _ => 0
    };

    static string LowFile(int type) => type switch
    {
        >=233 => "lobrdgb"+(type-232),
        >=205 => "lobrdb"+(type-204).ToString("D2"),
        >=122 => "lobrdge"+(type-121),
        _ => "lobrdg"+(type-73).ToString("D2")
    };

    // Only the road's centre on the inner, raised edge of a TMP is an anchor.
    // Its other subtiles include walls, the approach and the floor under the first span.
    enum Support { None, Start, Pier, End }
    readonly record struct Head(bool AlongX,Support Role,bool Wood,int Level);
    static Head Anchor(int variant,int sub,bool wood,int level) => (variant,sub) switch
    {
        (0 or 1,7) => new(true,Support.Start,wood,level),
        (2,4) => new(true,Support.End,wood,level),
        (3 or 4,7) => new(false,Support.Start,wood,level),
        (5,2) => new(false,Support.End,wood,level),
        (>=6 and <=8,4) => new(true,Support.Pier,wood,level),
        (>=11 and <=13,2) => new(false,Support.Pier,wood,level),
        _ => default
    };
    static bool RoadSubtile(int variant,int sub) => variant switch
    {
        0 or 1 => sub is 3 or 4 or 6 or 7 or 9 or 10,
        2 => sub is >=2 and <=7,
        3 or 4 => sub is 1 or 2 or 3 or 6 or 7 or 8,
        5 => sub is 1 or 2 or 3 or 6 or 7 or 8,
        >=6 and <=8 => sub is 2 or 4 or 6,
        >=11 and <=13 => sub is 1 or 2 or 3,
        _ => false
    };

    sealed class Route(int start)
    {
        internal readonly int Start=start;
        internal int End=start;
        internal readonly List<BridgeSpan> Spans=new();
    }

    internal static void RestorePacked(GameWorld world,IReadOnlyList<MapTileEntry> tiles,
        IReadOnlyList<MapPlacement> structures,TileSetCatalog? catalog,byte[] types,byte[] frames,RuleRow? settings)
    {
        if(types.Length!=Row*Row || frames.Length!=types.Length)return;
        var rules=settings??new RuleRow(new Dictionary<string,string>());
        if(!rules.Has("Enabled",true) || !rules.Has("ReadOverlayPack",true))return;
        int width=rules.Int("MapWidth",3,1,9)|1;
        int rise=rules.Int("HighRise",4,0,32);
        int radius=rules.Int("HutSearchRadius",5,0,32);
        string hutType=rules["HutType"]??"CABHUT";
        bool open=rules.Has("OpenHeadLanes",true);
        var huts=new List<MapPlacement>();
        foreach(var s in structures)
            if(s.Type.Equals(hutType,StringComparison.OrdinalIgnoreCase) && world.IsInside(s.X,s.Y))huts.Add(s);

        var valid=new bool[Row*Row];
        var heads=new Dictionary<int,Head>();
        var lanes=new HashSet<int>();
        var templates=new Dictionary<int,(int Variant,bool Wood)>();
        var markers=new List<int>();
        foreach(var t in tiles)
        {
            if((uint)t.X>=Row || (uint)t.Y>=Row || !world.IsInside(t.X,t.Y))continue;
            int p=t.X+Row*t.Y;
            valid[p]=true;
            if(types[p] is 24 or 25 or 59 or 60 or 237 or 238 ||
                LowPart(types[p]) is >=21 and <=24 && (frames[p]==1 || types[p] is >=122 and <=125))
                markers.Add(p);
            if(catalog==null)continue;
            if(!templates.TryGetValue(t.TileIndex,out var part))
            {
                part=(-1,false);
                if(catalog.TryResolveTile(t.TileIndex,out int set,out int variant))
                {
                    string? name=catalog.GetSet(set)?.FileName;
                    bool wood=string.Equals(name,"ovrpsb",StringComparison.OrdinalIgnoreCase);
                    if(wood || string.Equals(name,"ovrps",StringComparison.OrdinalIgnoreCase))part=(variant,wood);
                }
                templates[t.TileIndex]=part;
            }
            if(part.Variant<0)continue;
            var head=Anchor(part.Variant,t.SubTileIndex,part.Wood,t.Level);
            if(head.Role!=Support.None)heads[p]=head;
            if(open && RoadSubtile(part.Variant,t.SubTileIndex))lanes.Add(p);
        }

        var routes=new List<Route>();
        int Distance(int p,MapPlacement hut)
        {
            int x=p%Row-hut.X,y=p/Row-hut.Y;
            return x*x+y*y;
        }
        bool NearHut(int p,int other) =>
            huts.Exists(h=>Distance(p,h)<=radius*radius && Distance(p,h)<Distance(other,h));
        bool Strip(int p,bool alongX,int half)
        {
            int lateral=alongX?p/Row:p%Row;
            if((uint)p>=valid.Length || lateral<half || lateral+half>=Row)return false;
            for(int j=-half;j<=half;j++)if(!valid[p+j*(alongX?Row:1)])return false;
            return true;
        }
        void OpenLanes(int p,Head head)
        {
            if(!open)return;
            // Only actual approach/column road subtiles at the deck height. Never
            // flatten the side walls or write water, even when MapWidth is wider.
            int step=head.AlongX?1:Row;
            for(int k=0;k<=(head.Role==Support.Pier?0:1);k++)
            for(int j=-1;j<=1;j++)
            {
                int q=p+(head.Role==Support.Start?-k:k)*step+j*(head.AlongX?Row:1);
                if(!lanes.Contains(q) || Math.Abs(q%Row-p%Row)>1)continue;
                int x=q%Row,y=q/Row;
                if(world.LevelAt(x,y)==head.Level && world.TerrainAt(x,y)==TerrainType.Rock)
                    world.FillTerrain(x,y,1,1,TerrainType.Clear);
            }
        }

        // Every high span has one overlay per cross-section. A destroyed area can
        // omit all middle IDs. Only a broken edge, or matched huts on BOTH banks
        // of an otherwise empty route, permits reconstructing the missing range.
        var sorted=new List<int>(heads.Keys);
        sorted.Sort();
        var atPier=new Dictionary<int,Route>();
        foreach(int first in sorted)
        {
            var a=heads[first];
            if(a.Role==Support.End)continue;
            bool x=a.AlongX;
            int step=x?1:Row,limit=Row-1-(x?first%Row:first/Row),n=1;
            while(n<=limit && !heads.ContainsKey(first+n*step))n++;
            if(n>limit)continue;
            int end=first+n*step;
            var b=heads[end];
            if(b.Role==Support.Start || a.AlongX!=b.AlongX || a.Wood!=b.Wood || a.Level!=b.Level)continue;
            var route=atPier.GetValueOrDefault(first)??new Route(first);
            if(n>1)
            {
                int id=-1;
                bool broken=false,gap=false,ok=true;
                for(int i=1;i<n;i++)
                {
                    int p=first+i*step;
                    if(!Strip(p,x,width/2)){ok=false;break;}
                    int t=types[p],f=frames[p];
                    if(t==255){gap=true;continue;}
                    if((x?t is not (24 or 59 or 237):t is not (25 or 60 or 238)) ||
                        a.Wood!=(t>=237) || id>=0 && t!=id || (x?f>8:f is <9 or >17))
                    {ok=false;break;}
                    id=t;
                    broken|=x?f>=7:f>=16;
                }
                if(!ok)continue;
                if(id<0)
                {
                    if(!rules.Has("RestoreEmptySpans",true) || a.Role!=Support.Start || b.Role!=Support.End ||
                        !NearHut(first,end) || !NearHut(end,first))continue;
                    id=(a.Wood?237:24)+(x?0:1);
                    broken=true;
                }
                if(gap && !broken)continue;
                var (kind,file)=High(id);
                int origin=first+step-width/2*(x?Row:1);
                var span=world.AddBridge(origin%Row,origin/Row,x,n-1,width,a.Level,!broken,
                    rules.Has("HighUnderpass",true),kind,mapArt:true);
                if(span==null)continue;
                for(int i=1;i<n;i++)
                {
                    int p=first+i*step;
                    if(types[p]==id)span.SetArt(i-1,file,frames[p]);
                }
                route.Spans.Add(span);
                if(route.Spans.Count==1)routes.Add(route);
            }
            OpenLanes(first,a);
            OpenLanes(end,b);
            route.End=end;
            if(b.Role==Support.Pier)atPier[end]=route;
        }

        foreach(int first in markers)
        {
            int type=types[first],part=LowPart(type);
            if(part==0)
            {
                // Custom maps may have no TMP supports. Require a complete strip
                // between two real, elevated approaches; never infer from one cell.
                bool x=type is 24 or 59 or 237;
                int step=x?1:Row,at=x?first%Row:first/Row;
                if(at==0 || types[first-step]==type || heads.ContainsKey(first-step))continue;
                int n=0;
                while(at+n<Row && types[first+n*step]==type &&
                    frames[first+n*step]==(x?0:9) && Strip(first+n*step,x,width/2))n++;
                int left=first-step,right=first+n*step;
                if(n<2 || at+n>=Row || types[right]==type || !valid[left] || !valid[right] || heads.ContainsKey(right))continue;
                int level=world.LevelAt(first%Row,first/Row)+rise;
                if(world.LevelAt(left%Row,left/Row)!=level || world.LevelAt(right%Row,right/Row)!=level)continue;
                var (kind,file)=High(type);
                int origin=first-width/2*(x?Row:1);
                var span=world.AddBridge(origin%Row,origin/Row,x,n,width,level,true,rules.Has("HighUnderpass",true),kind);
                if(span==null)continue;
                for(int i=0;i<n;i++)span.SetArt(i,file,frames[first+i*step]);
                routes.Add(new Route(left){End=right,Spans={span}});
            }
            else
            {
                // Low bridges encode all three lanes, unlike single-marker high
                // bridges. Only frame 1 carries the main sprite. Nos. 27/28 are
                // blank placeholders for missing road, not passable sections.
                bool x=part<=22,concrete=type>=205,broken=part is 22 or 24;
                int step=x?1:Row,cross=x?Row:1,limit=Row-(x?first%Row:first/Row),n=0;
                for(;n<limit;n++)
                {
                    int p=first+n*step,t=types[p],v=LowPart(t);
                    if(!Strip(p,x,1) || concrete!=(t>=205) || frames[p]!=1 && t is not (>=122 and <=125))break;
                    if(n==0)continue;
                    if(x?v is 19 or 20:v is 25 or 26)
                    {
                        broken|=v is 20 or 26;
                        int origin=first-cross;
                        var span=world.AddBridge(origin%Row,origin/Row,x,n+1,3,world.LevelAt(first%Row,first/Row),
                            !broken,rules.Has("LowUnderpass"),concrete?"LowConcrete":"Low",mapArt:true);
                        if(span==null)break;
                        for(int i=0;i<=n;i++)
                        for(int j=0;j<3;j++)
                        {
                            int q=origin+i*step+j*cross;
                            if(LowPart(types[q]) is >0 and <27 && (types[q]>=205)==concrete && frames[q]<=2)
                                span.SetArt(i,LowFile(types[q]),frames[q],j);
                        }
                        routes.Add(new Route(first){End=p,Spans={span}});
                        break;
                    }
                    if(x?v is not (>=1 and <=9 or 27):v is not (>=10 and <=18 or 28))break;
                    broken|=v is 8 or 9 or 17 or 18 or 27 or 28;
                }
            }
        }

        // A hut serves only its nearest route, including all sections linked by
        // actual piers. Two adjacent but independent crossings must not co-repair.
        foreach(var hut in huts)
        {
            int best=radius*radius+1;
            Route? nearest=null;
            foreach(var route in routes)
            {
                int d=Math.Min(Distance(route.Start,hut),Distance(route.End,hut));
                if(d>=best)continue;
                best=d;
                nearest=route;
            }
            if(nearest!=null)foreach(var span in nearest.Spans)world.LinkBridgeHut(span,hut.X,hut.Y);
        }
    }
}
#endif
