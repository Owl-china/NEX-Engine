#if NEX_BETA
using System;

namespace Nex.App;

// Curvature of a periodic gravity-wave spectrum. Each tap represents the local
// derivative of a ray's displacement, not a painted caustic. Two moving fields
// can be superimposed before evaluating their area change in the pixel shader.
internal static class WaterLens
{
    internal const int Side = 256, Pitch = 257, StripHeight = 65;
    private const int Count = 56;
    private static readonly Lazy<byte[]> _field = new(Bake);
    // Use the same curvature strip as DxWeatherSeabed. A single prefiltered
    // fold is enough for a thin film and also works on the two-pass path.
    private static readonly Lazy<float[]> _fold = new(() =>
    {
        var src=_field.Value;
        var dst=new float[Side*Side];
        for(int i=0;i<dst.Length;i++)
        {
            const float k=2.28f/255f;
            float x=(src[4*i]-128)*k,y=(src[4*i+1]-128)*k,z=(src[4*i+2]-128)*k;
            float light=Math.Clamp(1-MathF.Abs((1-x)*(1-y)-z*z)*2.15f,0,1);
            dst[i]=light*light;
        }
        return dst;
    });
    internal static float[] FilmPattern => _fold.Value;
    internal static float Trace(float[] pattern,float x,float y)
    {
        int i=(int)MathF.Floor(x),j=(int)MathF.Floor(y);
        int a=i&255,b=(i+1)&255,c=(j&255)*Side,d=((j+1)&255)*Side;
        return float.Lerp(float.Lerp(pattern[c+a],pattern[c+b],x-i),
            float.Lerp(pattern[d+a],pattern[d+b],x-i),y-j);
    }
    private static byte[] Bake()
    {
        var random = new Random(0x4c7e);
        var sine = new float[Side];
        for (int i=0; i<Side; i++) sine[i] = MathF.Sin(i*MathF.Tau/Side);
        Span<(int X,int Y,int Phase,float XX,float YY,float XY,float H)> spectrum =
            stackalloc (int,int,int,float,float,float,float)[Count];
        for(int i=0; i<Count; i++)
        {
            float angle = (i+random.NextSingle())*MathF.Tau/Count;
            float frequency = 5+random.NextSingle()*10;
            int x = (int)MathF.Round(frequency*MathF.Cos(angle));
            int y = (int)MathF.Round(frequency*MathF.Sin(angle));
            float k = (12.5f+6*random.NextSingle())/(x*x+y*y);
            spectrum[i] = (x,y,random.Next(256),k*x*x,k*y*y,k*x*y,8.7f);
        }
        var data = new byte[Side*Side*4];
        static byte Pack(float value) => (byte)Math.Clamp(value+128.5f,0,255);
        for(int y=0; y<Side; y++)
        for(int x=0; x<Side; x++)
        {
            float xx=0, yy=0, xy=0, h=0;
            foreach(ref readonly var mode in spectrum)
            {
                int phase = mode.X*x+mode.Y*y+mode.Phase;
                float v = sine[phase&255];
                xx+=mode.XX*v; yy+=mode.YY*v; xy+=mode.XY*v;
                h+=mode.H*sine[(phase+64)&255];
            }
            int offset=(x+y*Side)*4;
            data[offset]=Pack(xx); data[offset+1]=Pack(yy);
            data[offset+2]=Pack(xy); data[offset+3]=Pack(h);
        }
        return data;
    }

    // One repeated pixel at the right and bottom lets the hardware interpolate
    // across every strip, including the last-to-first seam. No art files to mount.
    internal static void Copy(byte[] atlas,int width,int x,int y,bool strips)
    {
        var data = _field.Value;
        int count = strips ? 4 : 1;
        int length = Side/count;
        for(int j=0;j<count;j++)
        for(int row=0;row<=length;row++)
        {
            int src = ((j*length+row)&255)*Side*4;
            int dst = ((y+row)*width+x+j*Pitch)*4;
            Buffer.BlockCopy(data,src,atlas,dst,Side*4);
            Buffer.BlockCopy(data,src,atlas,dst+Side*4,4);
        }
    }
}
#endif
