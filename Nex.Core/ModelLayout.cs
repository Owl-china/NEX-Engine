#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.IO;
using System.Linq;

namespace Nex.Core;

// Ratios keep the marks aligned when the unit is rescaled. Width is measured
// between the two outside edges. Band is the width of one tire / total width.
public readonly record struct SnowTrackGauge(float Width, float Band)
{
    public const float MinWidth=.20f, MaxWidth=1.60f, MinBand=.05f, MaxBand=.45f;
    public static readonly SnowTrackGauge Auto=new(.98f,.20f);
    public (float Outer,float Tire,float HalfSpacing) Measure(float bodyWidth)
    {
        float outer=bodyWidth*Width, tire=outer*Band;
        return (outer,tire,(outer-tire)*.5f);
    }
}

// Axes are body forward, lateral and up in cells. Cut polygons use normalized
// body X/Y after HVA frame zero. Last polygon wins, leaving other voxels intact.
public sealed partial class ModelLayout
{
    public const string Section="ModelLayout";
    public SnowTrackGauge? SnowTracks {get;set;}
    public const int MaxPoints=32, MaxCuts=48, MaxVertices=96;
    public readonly List<Vector3>[] Points={new(),new(),new(),new(),new(),new(),new()};
    public readonly List<(int Part,Vector2[] Vertices)> Cuts=new();
    public const int Board=0, Exit=1, Primary=2, Secondary=3, Turret=4, Barrel=5, Hangar=6;
    public Vector3 Mount(int channel,Vector3 fallback=default)=>Points[channel].Count>0?Points[channel][0]:fallback;
    public static Vector3? Bay(string type,int slot)
    {
        if(slot<0||For(type)?.Points[Hangar] is not {Count:>0} points)return null;
        return points[slot%points.Count];
    }
    static readonly Dictionary<string,ModelLayout> Records=new(StringComparer.OrdinalIgnoreCase);
    public static ModelLayout? For(string type)=>Records.GetValueOrDefault(type);
    public static void Load(Dictionary<string,Dictionary<string,string>> tables)
    {
        var parsed=new Dictionary<string,ModelLayout>(StringComparer.OrdinalIgnoreCase);
        if(tables.TryGetValue(Section,out var row))
            foreach(var (id,s) in row)
                try{parsed.Add(id,Parse(s));}
                catch(InvalidDataException ex){throw new InvalidDataException("素材操作图 ["+id+"] "+ex.Message,ex);}
        Records.Clear();
        foreach(var kv in parsed)Records.Add(kv.Key,kv.Value);
    }
    const string Channels="BEPSTRH";
    static string N(float v)=>v.ToString("R",CultureInfo.InvariantCulture);
    public string Encode()
    {
        var sections=new List<string>();
        for(int i=0;i<Points.Length;i++)
            if(Points[i].Count>0)sections.Add(Channels[i]+":"+string.Join("|",Points[i].Select(v=>N(v.X)+","+N(v.Y)+","+N(v.Z))));
        foreach(var (part,poly) in Cuts)
            sections.Add(part+":"+string.Join("|",poly.Select(v=>N(v.X)+","+N(v.Y))));
        foreach(var (key,node) in Poses.OrderBy(x=>x.Key,StringComparer.Ordinal))sections.Add(EncodeNode(key,node));
        if(SnowTracks is { } gauge)sections.Add("W:"+N(gauge.Width)+","+N(gauge.Band));
        return string.Join("/",sections);
    }
    public static ModelLayout Parse(string s)
    {
        var result=new ModelLayout();
        if(string.IsNullOrEmpty(s))return result;
        static InvalidDataException Error()=>new("点位、切割轮廓或车辙宽度无效，请检查数量和取值范围。");
        static float Read(string token,float lo,float hi)=>
            float.TryParse(token,NumberStyles.Float,CultureInfo.InvariantCulture,out float n)&&n>=lo&&n<=hi?n:throw Error();
        if(s.Length>200000)throw Error();
        foreach(string entry in s.Split('/'))
        {
            if(entry.Length<3||entry[1]!=':')throw Error();
            if(entry[0]=='W')
            {
                if(result.SnowTracks!=null||entry[2..].Split(',') is not [var width,var band])throw Error();
                result.SnowTracks=new SnowTrackGauge(
                    Read(width,SnowTrackGauge.MinWidth,SnowTrackGauge.MaxWidth),
                    Read(band,SnowTrackGauge.MinBand,SnowTrackGauge.MaxBand));
                continue;
            }
            int kind=Channels.IndexOf(entry[0]);
            var parts=entry[2..].Split('|');
            if(entry[0]=='N'){result.ReadNode(parts);continue;}
            if(kind>=0)
            {
                var points=result.Points[kind];
                if(points.Count!=0 || parts.Length>MaxPoints || (kind is Turret or Barrel)&&parts.Length!=1)throw Error();
                foreach(var xyz in parts)
                {
                    if(xyz.Split(',') is not [var x,var y,var z])throw Error();
                    var p=new Vector3(Read(x,-8,8),Read(y,-8,8),Read(z,-8,8));
                    if(kind<=Exit && (p.Z!=0 || p.Length() is <.1f or >1.8f))throw Error();
                    if(kind==Hangar&&p.Z<0)throw Error();
                    points.Add(p);
                }
            }
            else
            {
                int part=entry[0]-'0';
                if(part is <0 or >4||parts.Length is <3 or >MaxVertices||result.Cuts.Count>=MaxCuts)throw Error();
                var vertices=new Vector2[parts.Length];
                for(int i=0;i<parts.Length;i++)
                {
                    if(parts[i].Split(',') is not [var x,var y])throw Error();
                    vertices[i]=new(Read(x,0,1),Read(y,0,1));
                }
                float area=0;
                for(int i=0;i<vertices.Length;i++)
                {
                    var a=vertices[i];var b=vertices[(i+1)%vertices.Length];area+=a.X*b.Y-b.X*a.Y;
                }
                if(Math.Abs(area)<.00001f)throw Error();
                result.Cuts.Add((part,vertices));
            }
        }
        return result;
    }
    public static int Classify(float u,float v,float seam,float rear,float front,float half,float sweep,ModelLayout? layout)
    {
        if(layout!=null)
        for(int n=layout.Cuts.Count-1;n>=0;n--)
        {
            var (part,poly)=layout.Cuts[n];
            bool hit=false;
            for(int i=0,j=poly.Length-1;i<poly.Length;j=i++)
            {
                var a=poly[i];var b=poly[j];
                if((a.Y>v)!=(b.Y>v) && u<(b.X-a.X)*(v-a.Y)/(b.Y-a.Y)+a.X)hit=!hit;
            }
            if(hit)return part;
        }
        v-=.5f;
        return u<rear+seam?3:MathF.Abs(v)>half+sweep*(u-.36f)+seam?(v<0?1:2):u>front+seam?0:4;
    }
}
#endif
