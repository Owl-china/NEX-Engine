#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Nex.Core;
using Nex.Engine.Formats;
using static Nex.App.TemperateHd.Chunk;
using static System.MathF;

namespace Nex.App;

internal sealed record VolcanicRules(int Relief=4,int Flow=100,int Seed=7351,int Glow=100,
    int Margin=24,string DrillUnits="gtnk,63,65|fv,62,66",int Sparks=5,string Contours="",
    int Crags=0,string Alcoves="",string Title="熔火断岸",int DriftX=46,int DriftY=-19,int SeaSeed=0)
{
    internal static VolcanicRules Loaded = new();
    internal Vector2 Drift=>new(DriftX/10f,DriftY/10f);

    internal IEnumerable<(string Type,int X,int Y)> DrillOrders()
    {
        foreach(var order in DrillUnits.Split('|',StringSplitOptions.RemoveEmptyEntries))
        {
            var items=order.Split(',',StringSplitOptions.TrimEntries);
            if(items.Length==3 && int.TryParse(items[1],out int x) && int.TryParse(items[2],out int y))
                yield return (items[0].ToLowerInvariant(),x,y);
        }
    }

    internal VolcanicRules Apply(Dictionary<string,Dictionary<string,string>> sections)
    {
        if(!sections.TryGetValue("VolcanicTerrain",out var s))return this;
        int Read(string k,int old,int lo,int hi) =>
            int.TryParse(s.GetValueOrDefault(k),out int v) ? Math.Clamp(v,lo,hi) : old;
        return new(Read(nameof(Relief),Relief,2,6),Read(nameof(Flow),Flow,0,300),
            Read(nameof(Seed),Seed,0,1000000),Read(nameof(Glow),Glow,0,180),
            Read(nameof(Margin),Margin,20,48),s.GetValueOrDefault(nameof(DrillUnits),DrillUnits),
            Read(nameof(Sparks),Sparks,0,16),s.GetValueOrDefault(nameof(Contours),Contours),
            Read(nameof(Crags),Crags,0,100),s.GetValueOrDefault(nameof(Alcoves),Alcoves),Title,
            Read(nameof(DriftX),DriftX,-160,160),Read(nameof(DriftY),DriftY,-160,160),Read(nameof(SeaSeed),SeaSeed,0,int.MaxValue));
    }
}

internal enum VolcanicTile : byte { Lava, Cliff, Ash }

// One field drives the projected relief, the logical tile types and the radar.
// Positions are relative to the central diamond. Distances are measured before
// the isometric 2:1 foreshortening, in native terrain pixels.
internal sealed partial class VolcanicTerrain
{
    internal const int Size=64, Width=Size*2-1, Center=Size-1;
    const int Step=4;
    internal readonly FrontierVolcano? Layout;
    internal readonly int HalfSpan,Origin;
    readonly int grid,middle,N,peakScale;
    readonly float[] field;
    readonly VolcanicTile[] tiles;
    readonly AshSoil ash;
    readonly VolcanicOutcrops rocks;
    readonly GraphicsQuality quality;
    readonly int rise;
    internal readonly VolcanicRules Rules;
    internal readonly MapFile Map;
    internal CalderaRules Geology=>geology;
    internal readonly int SeaSeed;

    internal VolcanicTerrain(VolcanicRules rules, GraphicsQuality quality,
        FrontierVolcano? layout=null,FrontierRules? deployment=null)
    {
        Layout=layout;
        peakScale=deployment?.VolcanoScale??60;
        int side=layout==null?Size:FrontierMap.Size;
        grid=2*side-1;
        middle=side-1;
        HalfSpan=side*30;
        Origin=middle*30;
        N=HalfSpan*2/Step+1;
        field=new float[N*N];
        tiles=new VolcanicTile[grid*grid];
        Rules=rules;
        // Select once per scene, never consume the terrain or simulation RNG.
        SeaSeed=rules.SeaSeed>0 ? rules.SeaSeed : new Random().Next(1,int.MaxValue);
        this.quality=quality;
        bubble=new BubbleShape(quality.Level);
        rise=rules.Relief*15;
        CreateField();
        FindAlcoves();
        geology=CalderaRules.Load();
        caldera=SecondaryVent();
        ash=new(quality,rules.Seed);
        rocks=new(quality,rules.Seed);
        var features=Populate();
        Activity=Ra2Game.ReadTerrainActivity(rules.Seed);
        LocateActivity(features);
        var cells=new List<MapTileEntry>(grid*side);
        for(int row=0;row<side;row++)
        for(int col=0;col<grid;col++)
        {
            int x=row+(col+1)/2, y=row+middle-col/2;
            int u=(x-y)*30,v=(x+y-2*middle)*15;
            float d=Distance(u,v);
            var kind=d < -18 ? VolcanicTile.Lava : d < rules.Margin ? VolcanicTile.Cliff : VolcanicTile.Ash;
            if(kind==VolcanicTile.Ash)
                foreach(var b in features)
                {
                    int a=u-b.X,c=(v-b.Y)*2;
                    if(a*a+c*c<(b.R+8)*(b.R+8)){kind=VolcanicTile.Cliff;break;}
                }
            if(kind==VolcanicTile.Ash && caldera!=null)
            {
                var local=caldera.Local(u,v);
                if(caldera.Blocks(local.X,local.Y))kind=VolcanicTile.Cliff;
            }
            tiles[y*grid+x]=kind;
            cells.Add(new MapTileEntry { X=(short)x, Y=(short)y,
                Level=(byte)(d>=0?rules.Relief:0), TileIndex=(int)kind });
        }
        if(layout!=null)
        {
            StampSummit(layout,deployment??new FrontierRules(),cells);
            layout.Battle?.Validate(this);
        }
        Map=MapFile.CreateTerrain(rules.Title,"TEMPERATE",side,side,cells,
            layout?.Battle?.Starts,layout?.Battle?.Minerals);
    }

    internal VolcanicTile At(int x,int y) => (uint)x<grid && (uint)y<grid
        ? tiles[y*grid+x] : VolcanicTile.Lava;
    // Bake the summit footprint before the scenario reads any cells. Rendering
    // and menu surveys consume these types, including the elevated lava pools.
    private void StampSummit(FrontierVolcano layout,FrontierRules rules,List<MapTileEntry> cells)
    {
        foreach(var (x,y) in FrontierVolcano.MountainCells(FrontierVolcano.MountainId,layout.Peak,rules.VolcanoScale*.01f))
            if(FrontierVolcano.OnMap(x,y))tiles[y*grid+x]=VolcanicTile.Cliff;
        using var peak=geology.Enabled && geology.Frontier
            ? CalderaLandscape.ForFrontier(geology,quality,rules,Rules.Glow,layout.FixedLight) : null;
        for(int i=0;i<cells.Count;i++)
        {
            var c=cells[i];
            int k=c.Y*grid+c.X;
            if(peak!=null)
            {
                var p=FrontierVolcano.Offset(c.X,c.Y)-layout.Summit;
                p=peak.Local(p.X,p.Y);
                if(peak.Blocks(p.X,p.Y))tiles[k]=peak.MoltenAt(p.X,p.Y)?VolcanicTile.Lava:VolcanicTile.Cliff;
            }
            if(c.TileIndex!=(int)tiles[k])cells[i]=c with { TileIndex=(int)tiles[k] };
        }
    }

    internal static (byte R,byte G,byte B) RadarColor(VolcanicTile tile)=>tile switch
    {
        VolcanicTile.Ash => (111,97,95),
        VolcanicTile.Cliff => (54,43,47),
        _ => (250,121,29)
    };
    internal TerrainType TerrainAt(int x,int y) => At(x,y)==VolcanicTile.Ash ? TerrainType.Clear : TerrainType.Rock;

    // Optional map override: x,y pairs in native projection, | between islands.
    // Reject incomplete contours as a set so a malformed map still has a shore.
    internal static Vector2[][]? ReadContours(string layout,int halfSpan=Size*30)
    {
        if(string.IsNullOrWhiteSpace(layout))return null;
        string[] polygons=layout.Split('|',StringSplitOptions.TrimEntries);
        if(polygons.Length>64)return null;
        var result=new Vector2[polygons.Length][];
        for(int i=0;i<polygons.Length;i++)
        {
            var points=polygons[i].Split(' ',StringSplitOptions.RemoveEmptyEntries);
            if(points.Length is <3 or >256)return null;
            var path=result[i]=new Vector2[points.Length];
            int area=0;
            for(int j=0;j<points.Length;j++)
            {
                var pair=points[j].Split(',');
                if(pair.Length!=2 || !int.TryParse(pair[0],out int x) || !int.TryParse(pair[1],out int y) ||
                   x< -halfSpan || x>halfSpan || y< -halfSpan/2 || y>halfSpan/2)return null;
                path[j]=new(x,y);
            }
            var a=path[^1];
            foreach(var b in path)
            {
                if(b==a)return null;
                area+=(int)(a.X*b.Y-a.Y*b.X);
                a=b;
            }
            if(area==0)return null;
        }
        return result;
    }

    // Author the coast as closed contours. This avoids tile-shaped bays and lets
    // the continuous silhouettes cross the same tile edges as the height field.
    void CreateField()
    {
        Vector2[][] islands=Layout!=null
            ? Array.ConvertAll(Layout.Coast,p=>(Vector2[])p.Clone())
            : ReadContours(Rules.Contours) ?? [
            [new(-1540,-120),new(-1110,-276),new(-755,-197),new(-538,-295),new(-379,-217),
             new(-330,-76),new(-208,-103),new(-100,-125),new(59,-142),new(212,-119),
             new(373,-96),new(482,-24),new(551,43),new(501,147),new(349,191),
             new(223,165),new(138,193),new(2,166),new(-109,115),new(-196,160),
             new(-300,221),new(-516,247),new(-672,198),new(-891,234),new(-1025,148),
             new(-1241,128),new(-1370,51)],
            [new(-1750,-632),new(-1111,-878),new(-617,-770),new(-283,-612),new(195,-693),
             new(522,-557),new(842,-631),new(1170,-464),new(989,-315),new(790,-351),
             new(556,-254),new(390,-333),new(211,-299),new(64,-335),new(-169,-292),
             new(-291,-384),new(-589,-416),new(-755,-368),new(-910,-448),new(-1310,-370)],
            [new(592,217),new(696,97),new(788,53),new(763,-82),new(919,-183),new(1092,-137),
             new(1177,-205),new(1360,-224),new(1714,-61),new(1520,120),new(1111,164),new(962,263),
             new(836,245),new(757,398),new(615,417),new(532,331)],
            [new(-1226,632),new(-808,353),new(-515,398),new(-378,488),new(-140,406),
             new(19,454),new(279,374),new(378,441),new(358,495),new(583,607),new(391,845),
             new(78,743),new(-198,790),new(-424,658),new(-708,704),new(-869,773)],
            [new(-1600,196),new(-1382,248),new(-1178,311),new(-1346,487),new(-1447,531),new(-1750,411)],
            [new(1090,561),new(1284,388),new(1537,327),new(1700,464),new(1681,598),new(1439,749),new(1140,734)],
            [new(512,-146),new(567,-186),new(663,-178),new(706,-127),new(604,-64)],
            [new(-156,314),new(-77,249),new(-19,277),new(-64,336)],
            [new(297,292),new(342,258),new(394,296),new(368,327)]
        ];
        var bounds=new (Vector2 Min,Vector2 Max)[islands.Length];
        for(int i=0;i<islands.Length;i++)
        {
            Vector2 lo=new(float.MaxValue),hi=new(float.MinValue);
            for(int k=0;k<islands[i].Length;k++)
            {
                var p=islands[i][k]*=new Vector2(1,2);
                lo=Vector2.Min(lo,p); hi=Vector2.Max(hi,p);
            }
            bounds[i]=(lo-new Vector2(128),hi+new Vector2(128));
        }
        Parallel.For(0,N,new ParallelOptions{MaxDegreeOfParallelism=5},row=>{
            int v=row*Step-HalfSpan;
            for(int col=0;col<N;col++)
            {
                int u=col*Step-HalfSpan;
                Vector2 p=new(u,v);
                float d=-128;
                for(int i=0;i<islands.Length;i++)
                {
                    var (lo,hi)=bounds[i];
                    if(u<lo.X || u>hi.X || v<lo.Y || v>hi.Y)continue;
                    var poly=islands[i];
                    bool inside=false;
                    float nearest=128*128;
                    var a=poly[^1];
                    foreach(var b in poly)
                    {
                        var edge=b-a;
                        var r=p-a;
                        if((a.Y>v)!=(b.Y>v) && r.X<r.Y*edge.X/edge.Y)inside=!inside;
                        float t=Math.Clamp(Vector2.Dot(r,edge)/edge.LengthSquared(),0,1);
                        nearest=Min(nearest,(r-edge*t).LengthSquared());
                        a=b;
                    }
                    d=Max(d,(inside?1:-1)*Sqrt(nearest));
                }
                if(Abs(d)<125)
                {
                    int s=Rules.Seed;
                    float ridge=27*Noise3(u/92f,v/92f,s)+14*Noise3(u/39f,v/41f,s+17)
                        +7*Noise3(u/17f,v/21f,s+31)+3.6f*Noise3(u/8f,v/7f,s+42);
                    d+=ridge*Math.Clamp((125-Abs(d))/50,0,1);
                }
                field[row*N+col]=d;
            }
        });
    }

    internal float Distance(float x,float y)
    {
        float a=(x+HalfSpan)/Step,b=(2*y+HalfSpan)/Step;
        int i=(int)a,j=(int)b;
        if((uint)i>=N-1 || (uint)j>=N-1)return -128;
        int k=j*N+i;
        return float.Lerp(float.Lerp(field[k],field[k+1],a-i),float.Lerp(field[k+N],field[k+N+1],a-i),b-j);
    }

    List<(int X,int Y,int R)> Populate()
    {
        var list=new List<(int X,int Y,int R,int H,bool Vent,int Variant)>();
        void Add(int x,int y,int r,int h,int color=0,bool vent=false)
        {
            if(Distance(x,y)<r*1.2f+8 || InCaldera(x,y,2*r))return;
            foreach(var a in list)
                if((a.X-x)*(a.X-x)+4*(a.Y-y)*(a.Y-y)<(a.R+r+14)*(a.R+r+14))return;
            list.Add((x,y,r,h,vent,color));
        }
        if(Layout==null)
        {
            Add(58,18,35,19,0,true);
            Add(349,117,32,21,0,true);
            Add(172,-40,43,39,2);
            Add(236,-60,52,56);
            Add(302,-33,34,21,1);
            Add(117,-13,27,22,1);
            Add(166,47,45,27,1);
            Add(247,75,23,18);
            Add(358,42,49,33);
            Add(-110,74,34,44);
            Add(-211,-42,30,32);
            Add(-377,-141,47,29,0,true);
        }
        var rng=new Random(Rules.Seed);
        int tries=Layout?.Outcrops??580,rx=HalfSpan-200,ry=HalfSpan/2-152;
        for(int j=0;j<tries;j++)
        {
            int x=rng.Next(-rx,rx+1),y=rng.Next(-ry,ry+1);
            if(Layout==null && x is >-550 and <520 && y is >-260 and <240)continue;
            int r=rng.Next(13,55);
            int height=rng.Next(12,r+20),variant=rng.Next(4)%3;
            bool vent=rng.Next(8)==0;
            Add(x,y,r,vent?Math.Min(height,r*3/4):height,variant,vent);
        }
        list.Sort((a,b)=>a.Y.CompareTo(b.Y));
        var bounds=new List<(int,int,int)>();
        foreach(var p in list)
        {
            rocks.Add(p.X,p.Y-rise,p.R,p.H,p.Vent,p.Variant);
            if(p.Vent)vents.Add(new Vector3(p.X,p.Y-rise-.86f*p.H,p.R));
            bounds.Add((p.X,p.Y,p.R));
        }
        return bounds;
    }
}
#endif
