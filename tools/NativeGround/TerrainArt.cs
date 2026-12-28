using System.Numerics;
using Nex.App;
using Nex.Core;
using Nex.Engine.Formats;
using Nex.Engine.Rendering;

namespace Nex.NativeGround;

// Bake stand-alone map blocks with the same material generators as the live game.
// Do not bake moving water, weather, units, transient shadows or a map-specific shoreline.
internal sealed partial class TerrainArt
{
    readonly Bake source;
    readonly string climate;
    readonly Palette palette;
    readonly TemperateHd? ground;
    readonly SkirmishLandscape? landscape;
    readonly UrbanSurface? city;
    readonly IsoTileSurface? regolith;
    readonly CliffKit? cliffs;
    readonly Palette? roadPalette;
    readonly GraphicsQuality quality=GraphicsQuality.Resolve(QualityLevel.Ultra,16384,1920,1080);
    internal long Rendered,Graded;

    internal TerrainArt(Bake input)
    {
        source=input;
        climate=input.Climate;
        palette=input.Palette;
        string materials=Path.Combine(AppContext.BaseDirectory,"Assets","GroundV3");
        if(climate=="lun")
        {
            // The lunar shader projects a relief field. Generate one sheet and take
            // spatially coherent patches so a multi-cell crater has no internal seams.
            regolith=new IsoTileSurface(1536,896);
            for(int i=3;i<regolith.Pixels.Length;i+=4)regolith.Pixels[i]=255;
            var surface=new LunarSoil(768,448);
            surface.Bake(regolith,_=>{});
            return;
        }
        cliffs=CliffArt.Begin(quality,climate);
        if(climate is "urb" or "ubn")
        {
            city=new UrbanSurface(palette,climate=="ubn",new TemperateHd(materials,"tem"),cliffs);
            return;
        }
        if(climate=="des")roadPalette=Palette.LoadFile(Path.Combine(input.Root,"YR","MixFiles","ra2","cache","isotem.pal"));
        ground=new TemperateHd(materials,climate);
        var entries=new List<MapTileEntry>();
        for(short y=0;y<81;y++)for(short x=0;x<81;x++)entries.Add(new MapTileEntry{X=x,Y=y});
        var map=MapFile.CreateTerrain("NexTiles",climate,41,81,entries);
        landscape=new SkirmishLandscape(map,new GameWorld(81,81),new SkirmishArtProfile{Seed=777,GroundStrength=65,CoverDensity=100});
    }

    // Retain only the material classes used by the HD pass, not the source indexed picture.
    // Shore, cascade and city classifications must never cross a bucket boundary.
    internal byte[] ControlTable(string family,int index)
    {
        var result=new byte[256];
        var groups=new Dictionary<(bool water,bool fall,int material,int a,int b,int c),List<byte>>();
        for(int i=1;i<256;i++)
        {
            var (red,green,blue)=palette.GetColor(i);
            int r=red,g=green,b=blue;
            int type=city!=null?(int)UrbanSurface.Identify(family,index+1,climate=="ubn",r,g,b):0;
            int a=0,l=0,c=0;
            bool snow=climate=="sno",sand=climate=="des";
            if(city!=null || cliffs?.Family(family) is not (null or CliffTag.Skip))
            {
                a=(r+2*g+b+20)/40;
                l=(r-g+320)/24;
                c=(b-g+320)/24;
            }
            else if(RoadSurvey.Dirt(family))
            {
                a=(int)MathF.Round(32*RoadSurvey.Pressure(r,g,snow,sand));
                l=(int)(.29f*r+.57f*g+.14f*b)/10;
                if(family=="drslpe")c=g/12;
            }
            else switch(family)
            {
                case "glat": a=snow?Math.Clamp(b-r-19,0,15):sand?(r>228?1:0):
                    (int)MathF.Round(24*Math.Clamp((r-g+2)/38f,0f,1f)*Math.Clamp((r-161)/52f,0f,1f));break;
                case "clat":a=(snow?b<211:sand?r<185:g<149||b<53)?1:0;break;
                case "dlat":a=(snow?b<224:sand?g<153:g<152||r>g+7)?1:0;break;
                case "slope":case "rmpfx":a=g/6;break;
                case "shore":a=(snow||sand?g:(int)(r*.66f+g*.34f))/6;break;
                case "wbrdge":case "w-a-":case "w-b-":case "w-c-":case "w-d-":
                    a=(g>r-15&&g>b+13&&g>91)||(r>123&&g>105&&r-b>19&&r-g<62)?1:0;break;
            }
            var key=(source.Histogram[i]>=2,b-r>=(snow?40:11)&&g>38,type,a,l,c);
            if(!groups.TryGetValue(key,out var bucket))groups.Add(key,bucket=new List<byte>());
            bucket.Add((byte)i);
        }
        foreach(var values in groups.Values)
        {
            var representative=values.OrderBy(k=>palette.GetColor(k).G).ElementAt(values.Count/2);
            foreach(byte k in values)result[k]=representative;
        }
        return result;
    }

    private static int Hash(int x,int y,int salt)
    {
        uint h=unchecked((uint)(x*73856093 ^ y*19349663 ^ salt*83492791));
        h^=h>>16;h*=0x7feb352d;h^=h>>15;h*=0x846ca68b;h^=h>>16;
        return (int)(h&0x7fffffff);
    }

    internal sealed class Surface(TerrainArt art, TmpFile design, string family, int seed, int left, int top,
        int width, int factor, byte[]? scene)
    {
        internal byte[] Paint(int sub,bool diamond,TmpImage im,byte[] controls)
        {
            int x0=(sub%design.Width-sub/design.Width)*30-left;
            int y0=(sub%design.Width+sub/design.Width-im.Height)*15-top;
            if(!diamond){x0+=im.ExtraX-im.X;y0+=im.ExtraY-im.Y;}
            var drawn=design.Images[sub];
            var data=diamond?drawn.TileData:drawn.ExtraData;
            var output=new byte[4*controls.Length];
            int count=0;
            int step=diamond?60:Math.Abs(im.ExtraWidth),rows=diamond?29:Math.Abs(im.ExtraHeight);
            for(int j=0;j<rows;j++)
            {
                int margin=diamond?2*Math.Abs(14-j):0;
                for(int i=margin;i<step-margin;i++,count++)
                {
                    int key=controls[count];
                    if(key==0)continue;
                    int x=x0+i,y=y0+j;
                    if(data!=null && data.Length==controls.Length && data[count]!=0)key=data[count];
                    var (r,g,b)=art.palette.GetColor(key);
                    Vector3 pigment=new(r,g,b);
                    Vector3 color=default;
                    int samples=0;
                    if(scene!=null)
                    {
                        int p=(y*width*factor+x)*factor*4;
                        for(int v=0;v<factor;v++)
                        for(int u=0;u<factor;u++)
                        {
                            int offset=p+4*(v*width*factor+u);
                            if(scene[offset+3]==0)continue;
                            color+=new Vector3(scene[offset],scene[offset+1],scene[offset+2]);samples++;
                        }
                    }
                    if(samples>0)color/=samples;
                    // Unpainted detail layers (bridge members, debris, tunnel lips) keep
                    // their designed silhouette while receiving dry, low-gloss NEX finishes.
                    if(samples==0 || Vector3.DistanceSquared(color,pigment)<.01f)
                    {
                        color=art.Material(pigment,family,x,y,seed,art.source.Histogram[controls[count]]>=2);
                        art.Graded++;
                    }
                    else art.Rendered++;
                    int dest=count*4;
                    output[dest]=Quant(color.X);output[dest+1]=Quant(color.Y);output[dest+2]=Quant(color.Z);
                    output[dest+3]=255;
                }
            }
            if(count!=controls.Length)throw new InvalidDataException("NEX footprint length");
            if(art.SharedLight(family))
                art.Balance(output,controls,diamond,step,rows,family,sub,design,seed,x0,y0);
            return output;
        }

        static byte Quant(float n)=>(byte)Math.Clamp((int)(n+.5f),0,255);
    }

    Vector3 Material(Vector3 pigment,string family,int x,int y,int seed,bool water)
    {
        float noise=(Hash(x,y,seed)&255)/255f-.5f;
        float broad=(Hash(x/4,y/3,seed)&255)/255f-.5f;
        float l=Vector3.Dot(pigment,new(.26f,.61f,.13f));
        if(regolith!=null)
        {
            int col=(x+seed%991)%regolith.Width,row=(y+(seed>>10)%529)%regolith.Height;
            int p=4*(row*regolith.Width+col);
            var v=regolith.Pixels;
            var rock=new Vector3(v[p],v[p+1],v[p+2]);
            float modulation=family is "clear" or "green" or "sandy" ? .06f : .46f;
            return rock*(.98f+Math.Clamp((l-125)/120f,-.78f,.7f)*modulation);
        }
        // Edge wear belongs to the continuous map pass. Baking it into every short road
        // segment makes a false shoulder at every join, especially on desert highways.
        if(family is "proad" or "proadc" or "p_end" or "prslpe" or "pave" or "plat" or "pvclr")
            return Vector3.Lerp(pigment,new Vector3(l),.038f)+new Vector3(2.6f*noise+1.8f*broad);
        if(water || family=="water")
        {
            var tint=climate switch {
                "des"=>new Vector3(62,99,100),"sno"=>new Vector3(59,87,116),_=>new Vector3(57,88,99)};
            return tint*(.88f+.22f*Math.Clamp(l/117,0,1.6f))+new Vector3(4*noise+3*broad);
        }
        Vector3 tone=climate switch {
            "des"=>new(1.025f,.985f,.923f),"sno"=>new(.91f,.955f,1.02f),
            "tem"=>new(.965f,.971f,.935f),_=>new(.97f,.98f,.989f)};
        float contrast=family is "cliff" or "wcliff" or "ramp" ? 1.01f : .965f;
        var dry=Vector3.Lerp(new Vector3(l),pigment,.77f);
        return (dry*contrast+new Vector3(4.2f+noise*9+broad*4))*tone;
    }

    internal Surface Render(string name,string family,int index,TmpFile template,TmpFile design)
    {
        int seed=17;
        foreach(char c in name)seed=unchecked(seed*31+c)&0x7fffffff;
        int left=0,top=0,right=60,bottom=30;
        int dx=30*((seed%23)-11),dy=15*(56+(seed/23)%28);
        var list=new List<(int sub,int x,int y,int d,int z)>();
        for(int j=0;j<template.Images.Count;j++)
        {
            var im=template.Images[j];
            if(im.IsEmpty)continue;
            int col=j%template.Width,row=j/template.Width;
            int x=30*(col-row),y=15*(col+row-im.Height);
            left=Math.Min(left,x);top=Math.Min(top,y);right=Math.Max(right,x+60);bottom=Math.Max(bottom,y+30);
            if(im.HasExtraData)
            {
                int a=x+im.ExtraX-im.X,b=y+im.ExtraY-im.Y;
                left=Math.Min(left,a);top=Math.Min(top,b);
                right=Math.Max(right,a+Math.Abs(im.ExtraWidth));bottom=Math.Max(bottom,b+Math.Abs(im.ExtraHeight));
            }
            list.Add((j,x+dx,y+dy+15*im.Height,100+row+col,im.Height));
        }
        list.Sort((a,b)=>a.d!=b.d ? a.d.CompareTo(b.d):a.sub.CompareTo(b.sub));
        int w=right-left,h=bottom-top;
        if(w>2048 || h>2048)throw new InvalidDataException(name+" bounds");
        bool wide=cliffs!=null && cliffs.Family(family)!=CliffTag.Skip;
        int factor=wide || (long)w*h>160000 ? 1 : 2;
        byte[]? pixels=null;
        if(ground!=null && family is ("proad" or "proadc" or "p_end" or "prslpe" or "pave" or "plat" or "pvclr"))
            return new Surface(this,design,family,seed,left,top,w,factor,null);
        if(city!=null)
        {
            int pad=wide?CliffKit.Border:UrbanSurface.Pad;
            var mask=new IsoTileSurface(w+pad*2,h+pad*2);
            var table=city.Mask(family,index);
            foreach(var p in list)
                mask.DrawMaterialMask(template,p.sub,p.x-left-dx+pad,p.y-top-dy+pad,p.d,p.z,table);
            if(!wide && (SharedLight(family) || family is "plat" or "pave" or "pvclr" or "rough"))
                ExtendMaterial(mask);
            pixels=city.Render(mask,left+dx,top+dy,factor,quality,null,pad);
        }
        else if(ground!=null)
        {
            var a=wide || TemperateHd.Supports(family) ? template:design;
            var chunk=new TemperateHd.Chunk(ground,w,h,left+dx,top+dy,palette,factor,wide?CliffKit.Border:12);
            chunk.Cliffs=wide?cliffs:null;
            chunk.Geography=landscape;
            chunk.GroundCover=100;
            bool road=RoadSurvey.Dirt(family);
            var survey=road?new RoadSurvey():null;
            var guide=road && roadPalette!=null?source.Import(Path.ChangeExtension(name,".tem")):null;
            if(guide!=null && (guide.Width!=a.Width || guide.Height!=a.Height))guide=null;
            foreach(var p in list)
            {
                var track=guide?.Images[p.sub].TileData;
                if(track!=null && track.Length!=900)track=null;
                survey?.Add(p.x,p.y-15*p.z,a.Images[p.sub],palette,climate=="sno",climate=="des",track,roadPalette);
                chunk.Draw(family,a,p.sub,p.x,p.y,p.d,p.z,null,track,roadPalette);
            }
            chunk.Survey=survey;
            pixels=chunk.Render(out _,false,null,null);
        }
        return new Surface(this,design,family,seed,left,top,w,factor,pixels);
    }
}
