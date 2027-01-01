#if NEX_BETA
using System;
using System.IO;
using Nex.Engine;

namespace Nex.App;

// Shared by the ground baker and the moving water mesh. Only albedo variation
// is sampled here. Illumination, foam and wave motion stay in their own passes.
internal static class StrandMaterial
{
    const int Width=1024, Height=512;
    private static string FileName(string name) =>
        Path.Combine(AppContext.BaseDirectory,"Assets","GroundV4","Coast",name);

    private static readonly byte[]? Grains=LoadGrains();
    internal static float Strength => Grains==null ? 0 : OceanOptics.Config.WadingStrand;
    static byte[]? LoadGrains()
    {
        try
        {
            byte[] data=File.ReadAllBytes(FileName("WadingBeach.depth"));
            return data.Length==Width*Height ? data : null;
        }
        catch(IOException){return null;}
        catch(UnauthorizedAccessException){return null;}
    }

    // Pixel coordinates at 1x in the same unscrolled isometric plane.
    internal static float Grain(int x,int y) =>
        Grains==null ? 0 : (Grains[(y&(Height-1))*Width+(x&(Width-1))]-128)*(1f/38);

    // Only medium and above request the optional print. Resolve once before
    // dispatching mesh workers. Never retain a decoded RGBA copy.
    private static readonly Lazy<float[]?> Print=new(LoadPrint);
    internal static float[]? Ridges => Print.Value;

    private static float[]? LoadPrint()
    {
        try
        {
            var image=PngDecoder.Decode(FileName("SandRipples.png"));
            if(image.Width<288 || image.Height<288)return null;
            return Tile(image);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException
            or NotSupportedException or ArgumentException or IndexOutOfRangeException or OverflowException)
        {return null;}
    }

    // Reduce the photograph in linear blocks, then overlap the outer 32
    // samples. Wrapping directly at the source border would leave a hard seam.
    internal static float[] Tile(DecodedImage image)
    {
        const int side=256, pad=32, size=side+pad;
        var plane=new float[size*size];
        for(int j=0;j<size;j++)
        for(int i=0;i<size;i++)
        {
            int x0=i*image.Width/size, x1=(i+1)*image.Width/size;
            int y0=j*image.Height/size, y1=(j+1)*image.Height/size;
            int luma=0;
            for(int y=y0;y<y1;y++)
            for(int x=x0;x<x1;x++)
            {
                int t=(y*image.Width+x)*4;
                luma+=image.Rgba[t]+2*image.Rgba[t+1]+image.Rgba[t+2];
            }
            plane[j*size+i]=luma/(4f*(x1-x0)*(y1-y0));
        }
        static float Blend(int i)
        {
            float t=i/(float)pad;
            return t*t*(3-2*t);
        }
        for(int y=0;y<size;y++)
        for(int x=0;x<pad;x++)
        {
            int k=y*size+x;
            plane[k]=float.Lerp(plane[k+side],plane[k],Blend(x));
        }
        var field=new float[side*side];
        double sum=0,square=0;
        for(int y=0;y<side;y++)
        for(int x=0;x<side;x++)
        {
            int k=y*size+x;
            float f=y<pad ? float.Lerp(plane[k+side*size],plane[k],Blend(y)) : plane[k];
            field[y*side+x]=f;
            sum+=f;
            square+=f*f;
        }
        float avg=(float)(sum/field.Length);
        float scale=1f/MathF.Sqrt(MathF.Max(16,(float)(square/field.Length)-avg*avg));
        for(int k=0;k<field.Length;k++)field[k]=Math.Clamp((field[k]-avg)*scale,-2.1f,2.1f);
        // Reshape the printed sand once. Wavelength and crest height vary
        // between packets, while all integer periods close on the same tile.
        var ripples=new float[field.Length];
        for(int y=0;y<side;y++)
        for(int x=0;x<side;x++)
        {
            float u=x*(MathF.Tau/side),v=y*(MathF.Tau/side);
            // Refract the sediment crests in overlapping, periodic packets.
            // The longer bend gives the exposed face room to taper into flat sand.
            float bend=MathF.Sin(2*u-v)+.51f*MathF.Sin(4*u+v);
            float phase=y+6.25f*bend+.98f*MathF.Sin(7*u-2*v);
            int j=(int)MathF.Floor(phase);
            float t=phase-j;
            int a=x+(j&255)*side,b=x+((j+1)&255)*side;
            float z=float.Lerp(field[a],field[b],t);
            // A pair of sand-wave trains split and rejoin. Bend their phase
            // with the print and taper each group out into undisturbed sand.
            float lobe=MathF.Sin(2*v-u)+.59f*MathF.Sin(3*u+v);
            float drift=MathF.Sin(6*u+3*v);
            float angle=phase*(22*MathF.Tau/side)+.47f*drift+.11f*z;
            float shoal=.69f*MathF.Sin(angle)+.16f*MathF.Sin(2*angle-.71f);
            float crossing=MathF.Sin(17*v-3*u+1.65f*bend+.74f*drift);
            float train=shoal*(.72f+.41f*lobe)+crossing*(.35f-.19f*lobe);
            ripples[y*side+x]=z*(.51f+.16f*lobe)+train;
        }
        // Orthographic height field. Smooth along the sand crest, then
        // differentiate in the water grid basis (u=x-y, v=2x+y). Heights
        // wrap before all samples. Reuse the scratch plane for the result.
        for(int y=0;y<side;y++)
        for(int x=0;x<side;x++)
        {
            int k=y*side+x;
            float ridge=.30f*ripples[k]+.225f*(ripples[y*side+((x-1)&255)]+ripples[y*side+((x+1)&255)])
                +.125f*(ripples[y*side+((x-2)&255)]+ripples[y*side+((x+2)&255)]);
            // Filter photographic sand grain before evaluating the light. This
            // is done once at load, with no additional lookups in ProjectGrid.
            field[k]=.58f*ridge+.21f*(ripples[((y-1)&255)*side+x]+ripples[((y+1)&255)*side+x]);
        }
        float At(int x,int y)=>field[(y&255)*side+(x&255)];
        for(int y=0;y<side;y++)
        for(int x=0;x<side;x++)
        {
            float dx=(At(x+1,y+2)-At(x-1,y-2))*.24f;
            float dy=(At(x-1,y+1)-At(x+1,y-1))*.24f;
            // Same light direction as OceanMesh.Begin. The steeper face
            // catches a thin strip of refracted light above the darker trough.
            float sun=(.37f+.24f*dx+.89f*dy)/MathF.Sqrt(1f+dx*dx+dy*dy);
            float focus=MathF.Max(0,sun-.42f);
            float tone=.46f*At(x,y)+2.35f*(sun-.37f)+9.3f*focus*focus;
            ripples[y*side+x]=Math.Clamp(tone,-1.48f,2.1f);
        }
        return ripples;
    }
}
#endif
