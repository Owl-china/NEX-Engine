#if NEX_BETA
using System;
using System.Buffers.Binary;
using System.IO;
using System.Numerics;
using System.Text.Json;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

internal enum SeaPlume { Spire, Arc, Veil, Fan }

// Both OreoFX exports share a timeline and a world-space footprint. Only their
// cropped frame rectangles and sampling resolution depend on scene quality.
internal sealed record SeaAtlas(string Id,int Fps,int[] SourceSize,float[] Pivot,float[] Landing,
    float[] Footprint,int PreviewWidth,int Width,int Height,SeaAtlas.Frame[] Frames)
{
    internal readonly record struct Frame(int I,int X,int Y,int W,int H,int Dx,int Dy);
    public int LandingFrameHint { get; init; } = -1;
    internal float Duration=>(float)Frames.Length/Fps;
    internal Vector2 Travel=>new((Landing[0]-Pivot[0])/SourceSize[0],(Landing[1]-Pivot[1])/SourceSize[1]);
    static readonly JsonSerializerOptions options=new(){PropertyNameCaseInsensitive=true};

    internal bool Valid(string id,int size)
    {
        bool Point(float[] p)=>p is [var x,var y] && x>=0 && x<size && y>=0 && y<size;
        if(Id!=id || Fps is <1 or >120 || SourceSize is not [var w,var h] || w!=size || h!=size ||
            Width is <1 or >4096 || Height is <1 or >4096 || PreviewWidth is <1 or >1024 ||
            !Point(Pivot) || !Point(Landing) || Frames is not {Length:>=2 and <=2048} ||
            Footprint is not [var a,var b,var c] || !(a>=-1 && a<0 && b>0 && b<=1 && c>=0 && c<=1) ||
            Travel.X<a || Travel.X>b)return false;
        for(int i=0;i<Frames.Length;i++)
        {
            var f=Frames[i];
            if(f.I!=i || f.W<=0 || f.H<=0 || f.W>size || f.H>size ||
                f.X<0 || f.Y<0 || f.X>Width-f.W || f.Y>Height-f.H ||
                f.Dx<0 || f.Dy<0 || f.Dx>size-f.W || f.Dy>size-f.H)return false;
        }
        return true;
    }

    internal static SeaAtlas? Load(string folder,SeaPlume kind,GraphicsQuality quality,
        Action<DecodedImage> upload,Action<Bc7Dds>? packed=null)
    {
        string id="Lava"+kind;
        return quality.Allows(QualityLevel.High) ? Try(512)??Try(256) : Try(256);
        SeaAtlas? Try(int size)
        {
            string path=Path.Combine(folder,id+"."+size);
            try
            {
                if(!File.Exists(path+".json"))return null;
                var sheet=JsonSerializer.Deserialize<SeaAtlas>(File.ReadAllBytes(path+".json"),options);
                if(sheet==null || !sheet.Valid(id,size))return null;
                if(packed!=null && Bc7Dds.ForPng(path+".png",sheet.Width,sheet.Height) is { Levels:1 } blocks)
                {
                    packed(blocks);
                    return sheet;
                }
                if(!File.Exists(path+".png"))return null;
                var png=File.ReadAllBytes(path+".png");
                // Bound the decoder allocation before it reads the IHDR dimensions.
                if(png.Length<33 || BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16))!=sheet.Width ||
                    BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20))!=sheet.Height || png[25]!=6)return null;
                var image=PngDecoder.Decode(png);
                if(image.Width!=sheet.Width || image.Height!=sheet.Height)return null;
                upload(image);
                return sheet;
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException
                or JsonException or OverflowException or ArgumentException or IndexOutOfRangeException or NotSupportedException)
            {
                Console.Error.WriteLine($"Skipping {id}.{size}: {e.Message}");
                return null;
            }
        }
    }

    internal readonly record struct Placement(int Index,float X,float Y,float Width,float Height);
    // Use the original canvas origin even as individual packed frames shrink.
    internal Placement Place(int index,Vector2 root,float span,bool mirror)
    {
        var f=Frames[index];
        float k=span/SourceSize[0];
        float dx=mirror?Pivot[0]-f.Dx-f.W:f.Dx-Pivot[0];
        return new(index,root.X+dx*k,root.Y+(f.Dy-Pivot[1])*k,f.W*k,f.H*k);
    }
}

internal sealed partial class VolcanicTerrain
{
    readonly Texture?[] seaArt=new Texture?[Enum.GetValues<SeaPlume>().Length];
    internal SeaEruptions? Eruptions { get; private set; }

    internal void PrepareSeaEruptions(string folder)
    {
        if(Eruptions!=null || !Fx.Eruptions.Runs(Fx.Enabled,Rules.Flow) || Boils.Count==0)return;
        Eruptions=new(this,Fx.Eruptions,kind=>SeaAtlas.Load(folder,kind,quality,image=>
            seaArt[(int)kind]=Texture.FromLinearGround(image.Width,image.Height,image.Rgba),
            blocks=>seaArt[(int)kind]=Texture.FromLinearBc7(blocks)));
    }

    void ReleaseSeaEruptions()
    {
        foreach(var t in seaArt)t?.Dispose();
        Array.Clear(seaArt);
        Eruptions=null;
        SeaAudio=null;
    }

    void DrawSeaEruptions(GroundView g)
    {
        if(Eruptions==null)return;
        foreach(var burst in Eruptions.Active)
        {
            var p=g.Project(burst.Root);
            float span=burst.Width*g.Z;
            var a=burst.Atlas;
            int i=burst.FrameAt(Eruptions.Time);
            var q=a.Place(i,p,span,burst.Mirror);
            if(q.X+q.Width<=0 || q.X>=g.Width || q.Y+q.Height<=0 || q.Y>=g.Height)continue;
            var f=a.Frames[i];
            // Flip UVs, not destination geometry. This keeps the wind and fog passes intact.
            g.R.DrawRegion(seaArt[(int)burst.Kind]!,burst.Mirror?f.X+f.W:f.X,f.Y,burst.Mirror?-f.W:f.W,f.H,
                q.X,q.Y,q.Width,q.Height);
        }
    }
}
#endif
