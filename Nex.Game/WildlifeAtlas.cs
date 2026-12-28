#if NEX_BETA
using System;
using System.IO;
using Nex.Engine;

namespace Nex.App;

internal sealed class WildlifeAtlas : IDisposable
{
    internal readonly record struct Rect(int X,int Y,int W,int H,int Left,int Top);
    private readonly Rect[] _regions;
    private Texture? _image;
    private Nex.Engine.Formats.Bc7Dds? _pending;
    private readonly float _scale;
    internal readonly int Bytes;

    internal WildlifeAtlas(string path,int frames)
    {
        using var file=File.OpenRead(path);
        using var r=new BinaryReader(file);
        if (r.ReadUInt32()!=0x3141584e) throw new InvalidDataException("NXA1");
        int w=r.ReadInt32(),h=r.ReadInt32(),count=r.ReadInt32();
        _scale=r.ReadSingle();
        int expected=path.EndsWith(".far.nxa",StringComparison.OrdinalIgnoreCase)?8*frames:2*frames;
        _regions=new Rect[expected];
        if(w is <4 or >8192 || h is <4 or >8192 || ((w|h)&3)!=0 || count!=_regions.Length ||
           !float.IsFinite(_scale) || _scale is <1 or >8 || file.Length!=20+count*12+148+w*h)
            throw new InvalidDataException("动物图集尺寸或长度异常");
        for(int i=0;i<count;i++)
        {
            var box=new Rect(r.ReadUInt16(),r.ReadUInt16(),r.ReadUInt16(),r.ReadUInt16(),r.ReadUInt16(),r.ReadUInt16());
            if(box.X+box.W>w || box.Y+box.H>h || box.W==0 || box.H==0 ||
               box.Left+box.W>52*_scale || box.Top+box.H>44*_scale)
                throw new InvalidDataException("动物帧越界");
            _regions[i]=box;
        }
        Bytes=w*h;
        var dds=new Nex.Engine.Formats.Bc7Dds(r.ReadBytes(148+Bytes));
        if(dds.Width!=w||dds.Height!=h||dds.Levels!=1)throw new InvalidDataException("NXA DDS mismatch");
        _pending=dds;
    }
    internal void Upload()
    {
        // The same atlas carries the cast. Preserve its point-sampled coverage at both distances.
        _image=Texture.FromBc7(_pending!).Styled(SceneMaterial.Wildlife);
        _pending=null;
    }
    internal void Draw(SpriteRenderer renderer,int frame,float x,float y,float zoom,float opacity=1)
    {
        var b=_regions[frame%_regions.Length];
        float z=zoom/_scale;
        renderer.DrawRegion(_image!,b.X,b.Y,b.W,b.H,
            x+b.Left*z-26*zoom,y+b.Top*z-25.75f*zoom,b.W*z,b.H*z,opacity);
    }
    internal void DrawTurned(SpriteRenderer renderer,int frame,float x,float y,float zoom,float angle)
    {
        var b=_regions[frame%_regions.Length];
        float z=zoom/_scale;
        renderer.DrawTurned(_image!,b.X,b.Y,b.W,b.H,
            x+b.Left*z-26*zoom,y+b.Top*z-25.75f*zoom,b.W*z,b.H*z,x,y-7*zoom,angle);
    }
    public void Dispose()=>_image?.Dispose();
}
#endif
