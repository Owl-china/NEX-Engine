#if NEX_BETA
using System;
using System.IO;
using System.Runtime.InteropServices;
using Nex.Engine;
using static Nex.Engine.LavaSeaAtlas;
using static Nex.App.TemperateHd.Chunk;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // Channel, MoltenLake and the terrain share one immutable source strip.
    // The terrain makes a separate, wrapped copy before uploading it.
    internal static ReadOnlySpan<byte> BasaltSkin=>Channel.Skin;
    internal static byte[] ReadBasalt(string path)
    {
        var data=new byte[LavaSeaAtlas.Width*Rows*4];
        try
        {
            using var file=File.OpenRead(path);
            if(file.Length!=data.Length)throw new InvalidDataException("Unexpected basalt.dat length");
            file.ReadExactly(data);
            return data;
        }
        catch(Exception error) when(error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Basalt texture unavailable, using procedural crust: {error.Message}");
            // Reuse the local basalt fracture generator if the strip is absent.
            static byte Pack(float v)=>(byte)Math.Clamp((int)(255*v+.5f),0,255);
            for(int y=0;y<Rows;y++)
            for(int x=0;x<LavaSeaAtlas.Width;x++)
            {
                int k=4*(y*LavaSeaAtlas.Width+x);
                float shear=Noise3(x*.032f,y*.036f,431);
                float fold=Noise3(x*.016f,y*.019f,338);
                float relief=Fracture((x+5*shear)/32,(y+4*fold)/29,121,out float joint,out float tint);
                data[k]=Pack(.36f+.46f*fold+.71f*(tint-.5f));
                data[k+1]=Pack(.82f-2.8f*joint);
                data[k+2]=Pack(.35f+.61f*relief);
                data[k+3]=Pack(.49f+.45f*shear);
            }
            return data;
        }
    }
}

internal sealed partial class VolcanicTerrain
{
    internal Texture CreateLavaTexture()
    {
        var pixels=LavaPixels();
        MemoryMarshal.Cast<byte,uint>(pixels.AsSpan(Tones*LavaSeaAtlas.Width*4)).CopyTo(meltTones);
        return Texture.FromTiledPixels(LavaSeaAtlas.Width,Height,pixels);
    }

    internal byte[] LavaPixels()
        => LavaPixels(Ra2Game.BasaltSkin,Activity.CrustShare);

    internal static byte[] ThermalPalette(ReadOnlySpan<byte> skin,float share,int seed=LavaSeaAtlas.DefaultSeed)
    {
        var data=LavaSeaAtlas.Create(skin,seed);
        // Estimate the lake's area percentile once over the whole material,
        // independent of the camera, islands, clock, and output resolution.
        Span<int> histogram=stackalloc int[256];
        histogram.Clear();
        int area=0;
        for(int j=0;j<SpanY;j+=3)
        for(int i=0;i<SpanX;i+=3)
        {
            histogram[SampleHeat(data,i,j)]++;
            area++;
        }
        int cut=Ra2Game.MoltenLake.CrustCut(histogram,area,share);
        var tones=MemoryMarshal.Cast<byte,uint>(data.AsSpan(Tones*LavaSeaAtlas.Width*4));
        for(int i=0;i<256;i++)tones[i]=0xff000000|Ra2Game.MoltenLake.Tone(i,cut);

        return data;
    }

    internal byte[] LavaPixels(ReadOnlySpan<byte> skin,float share)
    {
        var data=ThermalPalette(skin,share,SeaSeed);
        // R is cooling at the cliff foot. G marks the small, elevated pools.
        // The terrain depth mask, not this low-frequency map, defines the rim.
        const int side=LavaSeaAtlas.Width;
        float step=HalfSpan*2f/(side-1);
        for(int j=0;j<side;j++)
        for(int i=0;i<side;i++)
        {
            float x=i*step-HalfSpan,y=(j*step-HalfSpan)*.5f;
            int p=4*((Coast+j)*side+i);
            data[p]=Pack(255*Sat(1+Distance(x,y)/68));
        }
        foreach(var vent in vents)
        {
            int x=(int)MathF.Round((HalfSpan+vent.X)/step);
            int y=(int)MathF.Round((HalfSpan+2*vent.Y)/step);
            int n=(int)MathF.Ceiling(vent.Z*.52f/step)+1;
            for(int j=Math.Max(0,y-n);j<=Math.Min(side-1,y+n);j++)
            for(int i=Math.Max(0,x-n);i<=Math.Min(side-1,x+n);i++)
                data[4*((Coast+j)*side+i)+1]=255;
        }
        MarkCascades(data);
        return data;
    }

    // One periodic resting state for percentile calibration and non-PS devices.
    // The moving version samples the same three layers along the current.
    static int SampleHeat(ReadOnlySpan<byte> data,int x,int y)
    {
        static int At(int x,int y)=>4*((y%SpanY)*LavaSeaAtlas.Width+x%SpanX);
        int c=At(x,y),k=At(2*x+109,2*y),b=At(x+63,y+388);
        float crack=data[c+1]/255f;
        float t=Ra2Game.MoltenLake.BaseHeat(data[c]/255f,data[k]/255f,data[b]/255f,crack,
            data[k+1],data[b+3]/255f-.5f);
        return Math.Clamp((int)((t+.16f*crack)*255),0,255);
    }

    internal const int BaseWidth=SpanX*4,BaseHeight=SpanY/2;
    internal static byte[] BaseLava(ReadOnlySpan<byte> data)
    {
        var rgb=new byte[BaseWidth*BaseHeight*4];
        var colors=MemoryMarshal.Cast<byte,uint>(data[(Tones*LavaSeaAtlas.Width*4)..]);
        var pixels=MemoryMarshal.Cast<byte,uint>(rgb.AsSpan());
        // Use the map's periodic current for the CPU material too. Integer
        // turns on the torus keep the tiled fallback continuous on both axes.
        var flow=data.Slice(Flow*LavaSeaAtlas.Width*4,256*256*4);
        static float Field(ReadOnlySpan<byte> f,float x,float y,int c)
        {
            int a=(int)x,b=(int)y;
            int l=(a&255)*4+c,r=((a+1)&255)*4+c,m=(b&255)*1024,n=((b+1)&255)*1024;
            return (float.Lerp(float.Lerp(f[m+l],f[m+r],x-a),float.Lerp(f[n+l],f[n+r],x-a),y-b)-128)/255f;
        }
        for(int j=0;j<BaseHeight;j++)
        for(int i=0;i<BaseWidth;i++)
        {
            float u=i*(256f/BaseWidth),v=j*(256f/BaseHeight);
            float x=2*u+v,y=256+2*v-u;
            float a=Field(flow,u,v,2),b=Field(flow,v+71,256-u,2);
            int dx=(int)(94*a+26*Field(flow,x,y,0)),dy=(int)(95*b+27*Field(flow,x,y,1));
            int heat=SampleHeat(data,2*i+SpanX+dx,2*j+SpanY+dy);
            pixels[j*BaseWidth+i]=colors[heat];
        }
        return rgb;
    }
}
#endif
