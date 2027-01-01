#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Nex.Engine;
using Nex.Engine.Formats;
using static System.MathF;

namespace Nex.App;

// A scene takes an immutable snapshot before registering tiles. No disk or rule lookups
// in the fragment loops. The original material remains available for comparisons.
internal sealed record CliffArt
{
    internal static CliffArt Loaded { get; set; } = new();
    internal char Style { get; init; } = 'A';
    internal int Relief { get; init; } = 100;
    internal int Shade { get; init; } = 100;
    internal int Margins { get; init; } = 100;
    internal int Debris { get; init; } = 100;
    internal int Sandstone { get; init; } = 100;
    internal int SnowLedges { get; init; } = 100;
    internal int Temperate { get; init; } = 100;
    internal int Glacier { get; init; } = 100;
    internal int ModelStrength { get; init; } = 100;
    internal int Definition { get; init; } = 100;
    internal bool PinCliffDetail { get; init; } = true;
    internal bool FieldModels { get; init; } = true;
    internal bool SolidContours { get; init; } = true;
    internal static char Choice(string? text,char fallback)
    {
        string? s=text?.Trim().ToUpperInvariant();
        return s is "A" or "B" or "C" or "D" or "0" ? s[0] : fallback;
    }
    internal CliffArt Apply(Dictionary<string,Dictionary<string,string>> tables)
    {
        if(!tables.TryGetValue("CliffArt",out var row))return this;
        int Percent(string key,int current) =>
            int.TryParse(row.GetValueOrDefault(key),out int n)?Math.Clamp(n,0,150):current;
        return this with {
            Style=Choice(row.GetValueOrDefault("Style"),Style),
            Relief=Percent("Relief",Relief),Shade=Percent("Shade",Shade),
            Margins=Percent("Margins",Margins),Debris=Percent("Debris",Debris),
            Sandstone=Math.Min(100,Percent(nameof(Sandstone),Sandstone)),
            SnowLedges=Math.Min(100,Percent(nameof(SnowLedges),SnowLedges)),
            Temperate=Math.Min(100,Percent(nameof(Temperate),Temperate)),
            Glacier=Math.Min(100,Percent(nameof(Glacier),Glacier)),
            ModelStrength=Math.Min(100,Percent(nameof(ModelStrength),ModelStrength)),
            Definition=Math.Min(100,Percent(nameof(Definition),Definition)),
            PinCliffDetail=Percent(nameof(PinCliffDetail),PinCliffDetail?1:0)>0,
            FieldModels=Percent(nameof(FieldModels),FieldModels?1:0)>0,
            SolidContours=Percent(nameof(SolidContours),SolidContours?1:0)>0
        };
    }
    internal static CliffKit? Begin(GraphicsQuality q,string climate)
    {
        var config=Loaded;
        char style=Choice(Environment.GetEnvironmentVariable("NEX_CLIFF_STYLE"),config.Style);
        if(style=='0' || Environment.GetEnvironmentVariable("NEX_CLIFF_V2")=="0")return null;
        return new CliffKit(config with {Style=style},q,climate);
    }
}

[Flags]
internal enum CliffTag:byte
{
    Skip=0, Rock=1, Ice=2, Wall=3, Moon=4, Material=7,
    Bank=8, Fissure=16, Ramp=32, Cascade=64, Soil=128
}

internal sealed class CliffKit
{
    internal const int Border=56;
    internal readonly CliffArt Settings;
    internal readonly char Style;
    internal readonly string Climate;
    internal readonly float Relief, Shade, Margins, Debris;
    internal readonly float Sandstone, SnowLedges, Glacier, Temperate, ModelStrength, Definition;
    internal readonly GraphicsQuality Quality;
    internal readonly bool Snow, Sand, City, Lunar, PinCliffDetail;
    readonly Lazy<CliffStone?> rock,ice,cast;
    readonly Lazy<CliffProjection?>[]? projected;
    internal CliffProjection? Projection(int kind)=>projected?[kind].Value;
    internal CliffStone? Stone(CliffTag tag) => (tag & CliffTag.Material) switch {
        CliffTag.Ice=>ice.Value, CliffTag.Wall=>cast.Value, _=>rock.Value
    };
    internal CliffKit(CliffArt a,GraphicsQuality quality,string climate,string? dir=null)
    {
        Settings=a;
        Style=a.Style;Quality=quality;Climate=climate;
        PinCliffDetail=a.PinCliffDetail && a.FieldModels && a.ModelStrength>0;
        Snow=climate=="sno";Sand=climate=="des";City=climate is "urb" or "ubn";Lunar=climate=="lun";
        Relief=a.Relief*.01f;Shade=a.Shade*.01f;Margins=a.Margins*.01f;
        Debris=a.Debris*quality.CoverPercent*.0001f;
        ModelStrength=a.ModelStrength*.01f;
        Definition=a.Definition*.01f;
        Temperate=a.Temperate*.01f;
        Sandstone=a.Sandstone*.01f;SnowLedges=a.SnowLedges*.01f;Glacier=a.Glacier*.01f;
        dir??=Path.Combine(AppContext.BaseDirectory,"Assets","GroundV4","CliffFaces");
        Lazy<CliffStone?> Sheet(string name) => new(()=>CliffStone.TryLoad(Path.Combine(dir,name+".dds"),quality));
        rock=Sheet(Style.ToString());ice=Sheet("Ice"+Style);cast=Sheet("Cast");
        if(a.FieldModels && ModelStrength>0 && !Lunar)
        {
            string folder=Path.Combine(dir,"Relief");
            Lazy<CliffProjection?> Form(string name)=>new(()=>CliffProjection.Load(folder,name,quality));
            projected=[Form("Sandstone"),Form("Alpine"),Form("Glacier"),Form("Temperate")];
        }
    }

    internal static CliffTag Family(string name,bool city=false,bool moon=false)
    {
        if(moon)return name=="crevas" ? CliffTag.Moon|CliffTag.Fissure : CliffTag.Skip;
        const CliffTag r=CliffTag.Rock,i=CliffTag.Ice,w=CliffTag.Wall,b=CliffTag.Bank;
        var baseWall=city?w:r;
        return name switch {
            "cliff" or "cliffa" or "cliffc" or "mclif" or "mclifa" or "mclifc" or "dcliff"=>baseWall,
            "wcliff" or "wclifa" or "wclifb" or "wclifc" or "mwclif" or "mwclfa" or "mwclfb" =>baseWall|b,
            "wcave" or "mwcave"=>baseWall|b|CliffTag.Fissure,
            "ramp" or "mram"=>baseWall|CliffTag.Ramp,
            "clifx" or "mclfx" or "clifxl"=>i,
            "cliffx" or "mclifx"=>r,
            "wclifx" or "mwclfx"=>(city?r:i)|b,
            "rmpx"=>i|CliffTag.Ramp,
            "rampx" or "mramx"=>r|CliffTag.Ramp,
            "crevas"=>i|CliffTag.Fissure,
            "w-a-" or "w-b-" or "w-c-" or "w-d-"=>r|b|CliffTag.Cascade,
            _=>CliffTag.Skip
        };
    }
    internal CliffTag Family(string name)=>Family(name,City,Lunar);

    // Marble Madness placeholders are for the editor. Resolve only matching cell
    // footprints, keeping the logical map number and all its authored elevations.
    internal static (string Name,TmpFile Tile) DisplayTemplate(TileSetCatalog catalog,string family,int index,TmpFile original)
    {
        string? real=family switch {
            "mram"=>"ramp","mclif"=>"cliff","mwclif"=>"wcliff","mwcave"=>"wcave","mclfx"=>"clifx",
            "mclifa"=>"cliffa","mclifc"=>"cliffc","mwclfa"=>"wclifa","mwclfb"=>"wclifb",
            "mclifx"=>"cliffx","mwclfx"=>"wclifx","mramx"=>"rampx",_=>null
        };
        if(real==null)return (family,original);
        foreach(var set in catalog.Sets)
        {
            if(!set.FileName.Equals(real,StringComparison.OrdinalIgnoreCase) || index>=set.TilesInSet)continue;
            var art=catalog.GetTileVariant(set.Number,index,0);
            if(art==null || art.Width!=original.Width || art.Height!=original.Height ||
                art.BlockHeight!=original.BlockHeight || art.BlockWidth!=original.BlockWidth ||
                art.Images.Count!=original.Images.Count)continue;
            bool matches=true;
            for(int i=0;i<art.Images.Count && matches;i++)
            {
                var a=art.Images[i];var b=original.Images[i];
                matches=a.IsEmpty==b.IsEmpty && a.X==b.X && a.Y==b.Y && a.Height==b.Height;
            }
            if(matches)return (real,art);
        }
        return (family,original);
    }
    internal static bool Face(CliffTag t) => t!=CliffTag.Skip && (t&CliffTag.Soil)==0;

    // Classify original TMP indices before tinting. Snow on a rock ledge and actual
    // glacial ice are different sets. A water / waterfall pixel stays with the sea.
    internal CliffTag Classify(CliffTag tag,int r,int g,int b)
    {
        var kind=tag & CliffTag.Material;
        if(kind==0)return CliffTag.Skip;
        if(kind==CliffTag.Moon)return g<140 ? tag : CliffTag.Soil;
        if(kind==CliffTag.Ice && (tag&CliffTag.Fissure)!=0)return g<197?tag:CliffTag.Soil;
        bool wet=(tag&CliffTag.Bank)!=0;
        if(wet)
        {
            if(Snow && (tag&CliffTag.Cascade)!=0)
                return g>182 || b>r+48?CliffTag.Soil:tag;
            if((tag&CliffTag.Cascade)!=0 && (b-r>=11 && g>38 || b>r && r>160))
                return CliffTag.Skip;
            if(Snow ? b-r>26 && b>g+15 && g<67 && r<44 : b>r+11 && b>=g)
                return CliffTag.Skip;
            if((tag&CliffTag.Fissure)!=0 && r+g+b<64)return CliffTag.Skip;
        }
        if(kind==CliffTag.Wall)
        {
            if(b>r+12 && b>=g)return CliffTag.Skip;
            return g>=149 && r-b<59 ? CliffTag.Soil : tag;
        }
        if(kind==CliffTag.Ice)
            return g>203 && r>184 && b>202 ? CliffTag.Soil : tag;
        if(Snow)return g>=201 && b>=202 && r>=178 ? CliffTag.Soil : tag;
        if(g>r-7 && g>b+27 && (!wet || g>99))return CliffTag.Soil;
        if(Sand && g>154 && r>181 && b>85 && r-g<56)return CliffTag.Soil;
        return tag;
    }
}

// Wrap a photographic sample through overlapping margins once, at load time.
// The same low-frequency relief guides edge erosion and slope lighting at all zooms.
internal sealed class CliffStone
{
    internal readonly record struct Plane(int N,Vector4[] Samples)
    {
        internal Vector4 At(float u,float v)
        {
            float x=(u-Floor(u))*N,y=(v-Floor(v))*N;
            int i=(int)x, j=(int)y;
            float a=x-i,b=y-j;
            int m=N-1,l=i&m,r=(i+1)&m,t=(j&m)*N,s=((j+1)&m)*N;
            var p=Samples;
            return Vector4.Lerp(Vector4.Lerp(p[t+l],p[t+r],a),Vector4.Lerp(p[s+l],p[s+r],a),b);
        }
    }
    internal readonly Plane Body;
    readonly Plane[] layers;
    internal Plane Layer(int factor)=>layers[factor==4?2:factor==2?1:0];
    internal static CliffStone? TryLoad(string file,GraphicsQuality q)
    {
        if(!File.Exists(file))return null;
        try
        {
            var image=Nex.Engine.Formats.Bc7Dds.Panel(file,1254,1254);
            if(image.Width<128 || image.Height<128 || image.Width>4096 || image.Height>4096)return null;
            return new CliffStone(image,q);
        }
        catch(Exception e) when(e is IOException or InvalidDataException or ArgumentException
            or NotSupportedException or IndexOutOfRangeException or UnauthorizedAccessException or OverflowException)
        {
            Console.WriteLine($"CliffArt {Path.GetFileName(file)}: {e.Message}");
            return null;
        }
    }
    internal CliffStone(DecodedImage im,GraphicsQuality q)
    {
        static float S(float t){t=Math.Clamp(t,0,1);return t*t*(3-2*t);}
        var bytes=im.Rgba;
        int w=im.Width,h=im.Height;
        Vector4 Texel(int x,int y)
        {
            int k=4*(Math.Clamp(y,0,h-1)*w+Math.Clamp(x,0,w-1));
            float r=bytes[k],g=bytes[k+1],b=bytes[k+2];
            return new(r,g,b,.27f*r+.63f*g+.10f*b);
        }
        const int n=1024;
        int aw=(int)(w*.866f),ah=(int)(h*.866f);
        var flat=new Vector4[n*n];
        double sum=0,sumSq=0;
        for(int j=0;j<n;j++)
        {
            int y=(int)((j+.5f)*ah/n);
            float b=S(1-y/(float)(h-ah));
            for(int i=0;i<n;i++)
            {
                int x=(int)((i+.5f)*aw/n);
                float a=S(1-x/(float)(w-aw));
                Vector4 Read(int v)
                {
                    var one=Texel(x,v);
                    return a==0?one:Vector4.Lerp(one,Texel(x+aw,v),a);
                }
                var f=Read(y);
                if(b>0)f=Vector4.Lerp(f,Read(y+ah),b);
                flat[j*n+i]=f;
                sum+=f.W;sumSq+=f.W*f.W;
            }
        }
        float mean=(float)(sum/(n*n)),spread=Max(20,(float)Math.Sqrt(Math.Max(0,sumSq/(n*n)-mean*mean)));
        for(int k=0;k<flat.Length;k++)flat[k].W=Math.Clamp((flat[k].W-mean)/spread,-2.75f,2.75f);
        var top=new Plane(n,flat);
        Plane Half(Plane input)
        {
            int s=input.N,outSize=s/2;
            var src=input.Samples;var dst=new Vector4[outSize*outSize];
            for(int j=0;j<outSize;j++)
            for(int i=0;i<outSize;i++)
            {
                int k=j*2*s+2*i;
                dst[j*outSize+i]=.25f*(src[k]+src[k+1]+src[k+s]+src[k+s+1]);
            }
            return new(outSize,dst);
        }
        var half=Half(top);var quarter=Half(half);
        Body=Half(quarter);
        layers=[quarter,q.TerrainFactor>=2?half:quarter,q.FieldDetail?(q.TerrainFactor==4?top:half):quarter];
    }
}
#endif
