#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;

namespace Nex.App;

internal sealed partial class OceanMesh
{
    internal WaterDepthMap? Floor;
    private readonly record struct Bottom(Vector4 A,Vector4 B,Vector4 C,Vector4 D,Vector4 Sand,Vector4 Column)
    {
        public bool Active => A!=default || B!=default || C!=default || D!=default;
        public Vector4 At(float u,float v)=>Vector4.Lerp(Vector4.Lerp(A,B,u),Vector4.Lerp(C,D,u),v);
        public float Shelf(float u,float v) => Saturate(-float.Lerp(
            float.Lerp(A.W,B.W,u),float.Lerp(C.W,D.W,u),v));
    }
    // RGB 是相对于当天光照的色差。W 正向表示礁盘的碎浪，负向表示可涉水的砂砾。
    private Vector4 Tint(int x,int y)
    {
        if(Floor==null || Floor.KindAt(x,y)==WaterKind.None)return default;
        var tile=Floor[x,y];
        if(tile.Kind==WaterKind.Beach)
        {
            Vector4 tint=tile.Bed switch {
                Seabed.Rock=>new(4,-17,-17,-.74f),
                Seabed.Gravel=>new(18,-6,-11,-.82f),
                Seabed.Mud=>new(31,-7,-22,-.88f),
                Seabed.Sandbar=>new(74,32,-6,-1.65f),
                _=>new(34,9,-7,-1)
            };
            // 外排多透出水色，保留内排的沙石色和共角插值。
            float outer=Math.Clamp((tile.BeachRow-1f)/(WaterDepthMap.BeachWidth-1),0,1);
            tint=Vector4.Lerp(tint,new Vector4(5,20,19,tint.W),outer*.82f);
            if(optics.Cold>0)
            {
                // Preserve the exact original depth component. Snowy shallows
                // show dark slate and pale silt instead of sunlit dune sand.
                float slate=.27f*tint.X+.56f*tint.Y+.17f*tint.Z;
                return new Vector4(.48f*slate-2,.58f*slate+1,.67f*slate+5,tint.W);
            }
            return tint;
        }
        return tile.Bed switch {
            Seabed.Grass => new(-10,2,-18,0),
            Seabed.Estuary => new(24,1,-17,0),
            Seabed.Reef => new(-10,-25,-30,1),
            // Coral colour is confined to ApplyHabitat, outside the shared corner tint.
            Seabed.Coral => default,
            _=>default
        };
    }
    // Use the classified wading rows: bathymetric depth alone can already
    // read as deep water on the outside row. Shared corners cross tile seams.
    internal static float SandCover(WaterKind kind,int row) => kind switch
    {
        WaterKind.Beach => 1f-.20f*Smooth((row-1f)/(WaterDepthMap.BeachWidth-1)),
        WaterKind.Shallow => .64f,
        _ => 0
    };

    // Same 1024x512 unsigned depth plane as the basin assets. Tile across
    // world vertices, including the wrap at the last pixel on both axes.
    private static readonly byte[]? ShelfBars=ReadShelf("ShelfBars");
    private static readonly byte[]? ShelfRipples=ReadShelf("ShelfRipples");
    internal static bool ShelfReady => ShelfBars!=null && ShelfRipples!=null;
    private static byte[]? ReadShelf(string name)
    {
        try
        {
            var path=System.IO.Path.Combine(AppContext.BaseDirectory,"Assets","WeatherOcean",name+".depth");
            var field=System.IO.File.ReadAllBytes(path);
            return field.Length==1024*512 ? field : null;
        }
        catch(System.IO.IOException){return null;}
        catch(UnauthorizedAccessException){return null;}
    }
    private static float SampleShelf(byte[]? plane,int x,int y) =>
        plane==null ? 0 : plane[((y&511)<<10)+(x&1023)]*(2f/255f)-1;

    // World-space shoals and tidal cuts. Evaluate only on a bed-cache miss.
    internal static float ShelfCover(WaterTile tile,int i,int j,float relief)
    {
        float cover=SandCover(tile.Kind,tile.BeachRow);
        if(ShelfBars==null || tile.Pond || relief<=0 || tile.Kind is not (WaterKind.Beach or WaterKind.Shallow))
            return cover;
        float crest=Smooth(.50f+.65f*SampleShelf(ShelfBars,i*Steps+Steps/2,j*Steps+Steps/2));
        float sand=tile.Kind switch
        {
            WaterKind.Shallow => .43f+.39f*crest,
            _ => cover*(.82f+.18f*crest)
        };
        return float.Lerp(cover,sand,relief);
    }

    internal static Vector4 SandCorners(WaterDepthMap floor,int x,int y,Vector4 mask,float relief=0)
    {
        if(mask==Vector4.Zero)return default;
        float At(int i,int j)
        {
            var k=floor.KindAt(i,j);
            return k==WaterKind.None ? 0 : ShelfCover(floor[i,j],i,j,relief);
        }
        float a=At(x-1,y-1),b=At(x,y-1),c=At(x+1,y-1);
        float d=At(x-1,y),e=At(x,y),f=At(x+1,y);
        float g=At(x-1,y+1),h=At(x,y+1),i=At(x+1,y+1);
        return new Vector4(a+b+d+e,b+c+e+f,d+e+g+h,e+f+h+i)*mask*.25f;
    }

    // A small amount of fine sand relief disappears at distance before
    // its wavelength falls below the spacing of the water mesh.
    private float sandDetail;
    private float[]? strandRidges;
    private float strandStrength;

    // Mesh coordinates are integer 1/16-cell vertices. Project them onto
    // the land baker's 60x30 grid, never the displaced wave or screen UV.
    private static float StrandGrain(int x,int y) =>
        StrandMaterial.Grain(((x-y)*30)>>4,((x+y)*15)>>4);

    // Start at warm wet sand, then attenuate red faster than blue in the
    // water column. Only additive light moves. The existing water supplies
    // cloud, hull, reflection and storm response as the sand falls away.
    internal static uint TransmittedSand(uint water,float depth,float density,float ridge,
        float grains,float light,float bars)
        => SandColumn(water,depth,density,ridge,grains,light,bars,0);

    private static uint SandColumn(uint water,float depth,float density,float ridge,
        float grains,float light,float bars,float cold,float window=0)
    {
        // A submerged sand crest stays anchored to the bed. Its relief
        // disappears before the reflected sky and moving caustics do.
        float column=MathF.Max(0,depth-.16f*bars-.035f*grains);
        float wet=Smooth((column+1.10f)*.221f);
        float outer=Smooth((column-2.18f)*.247f);
        float exposure=Smooth(density*(2.06f-.76f*density))*(.86f-.26f*outer);
        float relief=(.44f+.56f*Smooth(column*1.08f))*(1-.79f*outer);
        float irradiance=(ridge*19.5f+grains*1.1f+bars*2.5f)*relief+light*.47f;
        float r=203-85*wet-75*outer+irradiance;
        float g=185-20*wet-49*outer+irradiance*.94f;
        float b=151-19*wet-25*outer+irradiance*.78f;
        // A warm waterline transitions through a desaturated sand apron into
        // green water. The static bar relief changes the optical path only.
        if(window>0)
        {
            float cover=Smooth((column-.05f)*.46f);
            float jade=Smooth((column-1.4f)*.28f);
            float basin=cover*(1-jade);
            r+=window*(5-11*cover-24*jade+4*bars);
            g+=window*(4-8*cover-12*jade-5*basin);
            b+=window*(-3+5*cover+6*jade-6*basin);
        }
        // Cool the sediment alone. As coverage falls to zero the water must
        // match its neighbouring open-water vertex exactly, even in snow.
        if(cold>0)
        {
            float luma=.26f*r+.57f*g+.17f*b;
            r=float.Lerp(r,.55f*luma,cold);
            g=float.Lerp(g,.87f*luma,cold);
            b=float.Lerp(b,.90f*luma+6,cold);
        }
        return Pack(float.Lerp(water&255,r,exposure),
            float.Lerp((water>>8)&255,g,exposure),float.Lerp(water>>16,b,exposure));
    }

    // Wavelengths are integral on the wrapping grid. The bed stays still;
    // only the light projected through the short waves moves.
    private static readonly float[] SandRidges=BuildSandRidges();
    private static float[] BuildSandRidges()
    {
        var map=new float[SeaWaves.Grid*SeaWaves.Grid];
        for(int y=0;y<SeaWaves.Grid;y++)
        for(int x=0;x<SeaWaves.Grid;x++)
        {
            float a=x*(MathF.Tau/SeaWaves.Grid),b=y*(MathF.Tau/SeaWaves.Grid);
            float bend=1.7f*MathF.Sin(4*a-3*b)+.72f*MathF.Sin(7*b+2*a);
            float wave=MathF.Sin(22*a+11*b+bend+1.1f*MathF.Sin(5*a+7*b));
            map[SeaWaves.Index(x,y)]=wave*(.72f+.28f*MathF.Sin(3*b-a))+.22f*MathF.Sin(17*b-9*a+bend);
        }
        return map;
    }
    private float BedRelief(int p) => _bed[p]*.79f+
        sandDetail*SandRidges[p]*.51f;
    internal static uint SandLight(uint surface,float cover,float grain,float glint,float cold)
    {
        if(cover<=0)return surface;
        float through=Smooth(cover+.11f*grain);
        float tone=grain*28+glint;
        float r=surface&255,g=(surface>>8)&255,b=(surface>>16)&255;
        float a=cover*(.78f-.27f*Saturate((g-165)/80));
        return Pack(float.Lerp(r,85+106*through+tone-12*cold,a),
                    float.Lerp(g,166+26*through+.94f*tone,a),
                    float.Lerp(b,162-11*through+.78f*tone+13*cold,a));
    }

    // 只修正着色用的水柱。孔雀绿和外海随所设排数伸缩，保留局部岸距起伏和窄水道原色。
    // 每个角都按相同顺序平均四个格心，避免弯岸处出现菱形台阶。
    internal static Vector4 ColumnCorners(WaterDepthMap floor,int x,int y)
    {
        float Shift(int i,int j)
        {
            var k=floor.KindAt(i,j);
            if(k is not (WaterKind.Shallow or WaterKind.Coastal or WaterKind.Ocean))return 0;
            var t=floor[i,j];
            if(t.Pond || t.ChannelEdges!=0)return 0;
            float d=t.Depth(.5f,.5f);
            float target=k switch
            {
                WaterKind.Shallow=>float.Lerp(4.6f,9.6f,(t.BandRow-.5f)/floor.Bands.ShallowRows),
                WaterKind.Coastal=>float.Lerp(9.6f,15f,Saturate((t.BandRow-.5f)/floor.Bands.MiddleRows)),
                _=>18f
            };
            return (target-d)*.82f;
        }
        float a=Shift(x-1,y-1),b=Shift(x,y-1),c=Shift(x+1,y-1);
        float d=Shift(x-1,y),e=Shift(x,y),f=Shift(x+1,y);
        float g=Shift(x-1,y+1),h=Shift(x,y+1),i=Shift(x+1,y+1);
        return new Vector4(a+b+d+e,b+c+e+f,d+e+g+h,e+f+h+i)*.25f;
    }
    private Bottom FloorPatch(int x,int y,WaterTile tile)
    {
        if(Floor==null)return default;
        // 相邻格以完全一致的加法顺序取四角，避免地貌变化处出现菱形边。
        var a=Tint(x-1,y-1);var b=Tint(x,y-1);var c=Tint(x+1,y-1);
        var d=Tint(x-1,y);var e=Tint(x,y);var f=Tint(x+1,y);
        var g=Tint(x-1,y+1);var h=Tint(x,y+1);var i=Tint(x+1,y+1);
        return new((a+b+d+e)*.25f,(b+c+e+f)*.25f,(d+e+g+h)*.25f,(e+f+h+i)*.25f,
            SandCorners(Floor,x,y,MarineSky(x,y),OceanOptics.Config.ShelfRelief),
            _matchSea==null ? default : ColumnCorners(Floor,x,y));
    }
    private static uint BedColor(in Bottom bed,bool active,float u,float v,uint color,float depth,float grain,float ripple,ref float foam)
    {
        var r=(float)(color&255);
        var g=(float)((color>>8)&255);
        var b=(float)(color>>16);
        if(depth>4f)
        {
            float t=Saturate((depth-4f)/10f);
            r*=1f-.27f*t;g*=1f-.35f*t;b*=1f-.21f*t;
        }
        if(active)
        {
            var f=bed.At(u,v);
            float weight=Math.Clamp((g+48f)/165f,.32f,1.1f);
            float brightness=weight*(f.W<0?.86f:1f)*Math.Clamp(1f+.58f*grain+.13f*ripple,.46f,1.45f);
            float sparkle=0;
            if(f.W>0)
            {
                float rock=Saturate((grain+.1f)*3);
                sparkle=weight*f.W*(15-53*rock);
                foam=MathF.Max(foam,.46f*f.W*rock*Saturate(.36f+ripple*4));
            }
            else if(f.W<0)
                sparkle=-f.W*weight*(grain*23+MathF.Abs(grain)*9);
            r+=f.X*brightness+sparkle;g+=f.Y*brightness+sparkle;b+=f.Z*brightness+sparkle;
        }
        return Pack(r,g,b);
    }
}
#endif
