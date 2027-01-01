#if NEX_BETA
using System;
using System.IO;
using Nex.Engine.Formats;

namespace Nex.App;

// Three independently wrapping fields in the existing surface texture: the
// original river/foam field, the moving water brush and the stationary strand.
// One border texel on every side keeps bilinear footprints within a field.
internal static class OceanPrint
{
    internal const int Side=512, Height=Side+2, Width=Height*3;

    internal static byte[]? Load(string name,int width,int height)
    {
        try
        {
            var path=Path.Combine(AppContext.BaseDirectory,"Assets","WeatherOcean",name);
            return Bc7Dds.Panel(path,width,height).Rgba;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException)
        { return null; }
    }

    // One immutable material per process. Loading and filtering the BC7 data
    // never runs in the vertex loop, even on a return to a previous map.
    private static readonly Lazy<byte[]?> Brush = new(() =>
        Load("SeaBrush.dds",Side*2,Side*2) is {} ink ? Filter(ink) : null);
    internal static byte[]? Relief => Brush.Value;
    private static byte[] Filter(byte[] ink)
    {
        var result=new byte[Side*Side*4];
        var height=new float[Side*Side];
        var caustics=WaterLens.FilmPattern;
        const int stride=Side*8;
        for(int y=0;y<Side;y++)
        for(int x=0;x<Side;x++)
        {
            int i=(x+2*Side*y)*8+1;
            height[y*Side+x]=.25f*(ink[i]+ink[i+4]+ink[i+stride]+ink[i+stride+4]);
        }
        float H(int x,int y)=>height[(x&(Side-1))+(y&(Side-1))*Side];
        static byte ToByte(float value)=>(byte)Math.Clamp(value+.5f,0,255);
        for(int y=0;y<Side;y++)
        for(int x=0;x<Side;x++)
        {
            int i=(x+y*Side)*4;
            // Filter across the foreshortened direction before taking a
            // derivative. This keeps the tips soft at a slanted camera angle.
            float h=.46f*H(x,y)+.21f*(H(x,y-1)+H(x,y+1))+.06f*(H(x-1,y)+H(x+1,y));
            float local=.25f*(H(x-4,y)+H(x+4,y)+H(x,y-4)+H(x,y+4));
            result[i]=ToByte(116+(h-94)*3.6f);
            result[i+1]=ToByte(128+4.2f*(h-local));
            result[i+2]=ToByte(255*WaterLens.Trace(caustics,.5f*x,.5f*y));
            result[i+3]=128;
        }
        return result;
    }

    // Separate the embossed ridges from pores and shell fragments. Pack a
    // local depression mask for thin residual water. All filters wrap on
    // both axes, including the cheap grain-only fallback.
    private static readonly Lazy<byte[]> Strand=new(() => MakeStrand(Load("EbbSand.dds",2*Side,2*Side)));
    internal static byte[] Ebb => Strand.Value;
    internal static byte[] MakeStrand(byte[]? source)
    {
        var pixels=new byte[4*Side*Side];
        var height=new float[Side*Side];
        for(int y=0;y<Side;y++)
        for(int x=0;x<Side;x++)
        {
            int j=x+y*Side, i=8*(x+y*2*Side)+1;
            float grain=StrandMaterial.Grain(x,y);
            height[j]=source==null ? 9*grain :
                .25f*(source[i]+source[i+4]+source[i+8*Side]+source[i+8*Side+4])-127;
            pixels[4*j+3]=Encode(128+42*grain);
        }
        static byte Encode(float value)=>(byte)Math.Clamp(value+.5f,0,255);
        float H(int x,int y)=>height[(x&(Side-1))+Side*(y&(Side-1))];
        // Separate channels for fine grains and slow changes in relief.
        // A grain should never form a water-filled hollow on its own.
        var temp=new float[height.Length];
        var shape=new float[height.Length];
        for(int y=0;y<Side;y++)
        for(int x=0;x<Side;x++)
            temp[x+y*Side]=(H(x-2,y)+4*H(x-1,y)+6*H(x,y)+4*H(x+1,y)+H(x+2,y))*(1f/16);
        float T(int x,int y)=>temp[x+Side*(y&(Side-1))];
        for(int y=0;y<Side;y++)
        for(int x=0;x<Side;x++)
            shape[x+y*Side]=(T(x,y-2)+4*T(x,y-1)+6*T(x,y)+4*T(x,y+1)+T(x,y+2))*(1f/16);
        float S(int x,int y)=>shape[(x&(Side-1))+Side*(y&(Side-1))];
        float Around(int x,int y,int r)=>.25f*(S(x+r,y)+S(x-r,y)+S(x,y+r)+S(x,y-r));
        for(int y=0;y<Side;y++)
        for(int x=0;x<Side;x++)
        {
            int j=x+y*Side;
            float h=height[j], low=shape[j];
            float flat=.5f*(Around(x,y,10)+Around(x,y,18));
            pixels[4*j]=Encode(128+3.5f*low);
            pixels[4*j+1]=Encode(128+5*(h-low));
            pixels[4*j+2]=Encode(118+4*(.44f*flat-low));
        }
        return pixels;
    }

    internal static byte[] Compose(byte[] field,byte[] brush,float[]? sand=null,byte[]? ebb=null)
    {
        if(field.Length!=4*Side*Side || brush.Length!=field.Length) throw new ArgumentException("Invalid ocean print");
        if(ebb!=null && ebb.Length!=field.Length) throw new ArgumentException("Invalid strand print");
        var pixels=new byte[4*Width*Height];
        void Copy(byte[] src,int offset)
        {
            for(int y=0;y<Height;y++)
            {
                int from=((y-1)&(Side-1))*Side*4, to=4*(y*Width+offset);
                Buffer.BlockCopy(src,from+4*(Side-1),pixels,to,4);
                Buffer.BlockCopy(src,from,pixels,to+4,4*Side);
                Buffer.BlockCopy(src,from,pixels,to+4*(Side+1),4);
            }
        }
        Copy(field,0);
        Copy(brush,Height);
        if(ebb!=null) Copy(ebb,2*Height);
        if(sand!=null)
        {
            for(int y=0;y<Height;y++)
            for(int x=0;x<Height;x++)
            {
                float ridge=WaterLens.Trace(sand,.5f*(x-1),.5f*(y-1));
                pixels[4*(Height+x+y*Width)+3]=(byte)Math.Clamp(128+60*ridge,0,255);
            }
        }
        return pixels;
    }
}
#endif
