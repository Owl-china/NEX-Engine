#if NEX_BETA
using System;
using System.IO;
using Nex.Engine;
using Nex.Core;

namespace Nex.App;

internal sealed class WildlifeAtlas : IDisposable
{
    internal readonly record struct Rect(int X,int Y,int W,int H,int Left,int Top);
    private readonly Rect[] _regions;
    private readonly PixelCoverage _body;
    private Texture? _image;
    private Nex.Engine.Formats.Bc7Dds? _pending;
    private readonly float _scale;
    internal readonly int Bytes;

    internal WildlifeAtlas(string path,int frames,UnitPickRules rules)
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
        // The NXA alpha channel includes a dark cast. Build a one-bit body mask on
        // the loading worker and release the decoded plane before GPU upload.
        var rgba=dds.DecodeColor().Rgba;
        int black=rules.WildlifeBlackThreshold;
        for(int i=0;i<rgba.Length;i+=4)
            if(rgba[i]<=black && rgba[i+1]<=black && rgba[i+2]<=black)rgba[i+3]=0;
        _body=new PixelCoverage(w,h,rgba,threshold:rules.WildlifeAlphaThreshold);
        Bytes+=(w*h+31)/32*4;
        _pending=dds;
    }
    internal void Upload()
    {
        // The same atlas carries the cast. Preserve its point-sampled coverage at both distances.
        _image=Texture.FromBc7(_pending!).Styled(SceneMaterial.Wildlife);
        _pending=null;
    }
    // Rendering and picking share the same clipped source rectangle and pivot.
    internal readonly record struct Pose(Rect Source,float X,float Y,float W,float H,float PivotX,float PivotY,float Angle);
    internal Pose Project(int frame,float x,float y,float zoom,float angle=0)
    {
        var b=_regions[frame%_regions.Length];
        float z=zoom/_scale;
        return new(b,x+b.Left*z-26*zoom,y+b.Top*z-25.75f*zoom,b.W*z,b.H*z,x,y-7*zoom,angle);
    }
    internal void Register(UnitPickFrame picks,Unit body,in Pose p)
    {
        var b=p.Source;
        picks.Anchor(body,p.PivotX,p.PivotY);
        picks.Sprite(body,_body,p.X,p.Y,p.W,p.H,b.X,b.Y,b.W,b.H,p.Angle,p.PivotX,p.PivotY);
    }
    internal void Draw(SpriteRenderer renderer,in Pose p,float opacity)
    {
        var b=p.Source;
        if(p.Angle!=0)
            renderer.DrawTurned(_image!,b.X,b.Y,b.W,b.H,p.X,p.Y,p.W,p.H,p.PivotX,p.PivotY,p.Angle,opacity);
        else
            renderer.DrawRegion(_image!,b.X,b.Y,b.W,b.H,p.X,p.Y,p.W,p.H,opacity);
    }
    public void Dispose()=>_image?.Dispose();
}
#endif
