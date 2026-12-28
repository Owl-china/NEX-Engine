#if NEX_BETA
using System;
using System.IO;
using System.Threading.Tasks;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private Task<(PolarArt.Raster[] Ice,byte[] Shelf)>? _iceJob;
    private readonly (Texture Art,float Scale,float Origin)[] _iceTextures=new (Texture,float,float)[PolarSea.FloeTypes+3];

    private const int FirstBerg=-2000000;
    private void PrepareIce()
    {
        var shoreIce=OceanOptics.Config.ShoreIce;
        _oceanMesh.EnableIce(true,shoreIce);
        _waterDepth.PreviewIce((x,y)=>TerrainZoneAt(x,y)==ZoneSnow,WeatherLabMap.Center);
        _iceDrift=new IceDrift(_waterDepth,_waterDepth.Ice!.Pieces);
        _iceJob=Task.Run(()=>
        {
            var gen=new PolarArt();
            var shapes=new PolarArt.Raster[PolarSea.FloeTypes+3];
            PolarArt.Raster Load(int i)
            {
                if(i>=3)return gen.Build(i-3,false);
                string file=Path.Combine(AppContext.BaseDirectory,"Assets","IceArt",$"berg{i}.dds");
                int r=i==0?440:300;
                try
                {
                    var image=Bc7Dds.MaskedPanel(file,4*r,5*r/2);
                    return new(image.Rgba,image.Width,image.Height,r,3*r/2);
                }
                catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    return gen.Build(i,true);
                }
            }
            Parallel.For(0,shapes.Length,new ParallelOptions{MaxDegreeOfParallelism=4},i=>
                shapes[i]=Load(i));
            return (shapes,gen.Shelf(shapes.AsSpan(3),shoreIce));
        });
    }

    private void FocusIce(int shot)
    {
        var (u,v,scale)=shot switch {2=>(344,-125,1.92f),3=>(319,-6,1.75f),4=>(320,-16,.96f),_=>(337,-36,1.78f)};
        _zoom=scale*MathF.Min(Width/1900f,Height/1040f);
        int c=WeatherLabMap.Center;
        var point=TileToScreen(c+(u+v)*.5f,c+(v-u)*.5f);
        _cameraX+=point.X+TileHeight*Zoom-Width*.5f;
        _cameraY+=point.Y-Height*.5f;
        ClampCamera();
    }

    private Unit? _passShip;
    private void StartIcePass()
    {
        _labHidden=true;
        _labSuppressReveal=true;
        _zoom=1.28f;
        foreach(var p in _waterDepth.Ice!.Pieces)
        {
            if(!p.Berg || p.Variant!=0)continue;
            if(_passShip==null||_passShip.IsDead)_passShip=_world.Spawn("dest",PlayerOwner,p.X-8,p.Y+8,2f);
            int side=_passShip.X<p.X?8:-8;
            _world.OrderMove(_passShip,p.X+side,p.Y-side);
            FocusPosition((int)p.X,(int)p.Y-2,SidebarLeft*.51f);
            break;
        }
    }

    private void ReadyIce()
    {
        if(_iceJob==null)return;
        var (ice,shelf)=_iceJob.GetAwaiter().GetResult();
        for(int i=0;i<ice.Length;i++)
        {
            var s=ice[i];
            _iceTextures[i]=(Texture.FromTiledPixels(s.Width,s.Height,s.Pixels),1f/s.R,(float)s.Line/s.R);
        }
        _oceanMesh.ShelfIce=Texture.FromTiledPixels(1024,512,shelf);
        _iceJob=null;
    }
    private void DrawIce()
    {
        foreach(var p in _waterDepth.Ice!.Pieces)
            if(p.Attached) DrawIcePiece(p);
        DrawMovingIce();
    }

    private bool IceInView(PolarSea.Piece p, out float x, out float y, out float radius)
    {
        var a = TileToScreen(p.X,p.Y);
        radius = 42.4264f*p.Radius*Zoom;
        x = a.X+30*Zoom;
        y = a.Y;
        return x >= -2*radius && x <= Width+2*radius && y >= -radius && y <= Height+2*radius;
    }

    private void DrawIcePiece(PolarSea.Piece p)
    {
            if (!IceInView(p, out float x, out float y, out float radius)) return;
            var (art,scale,origin)=_iceTextures[p.Berg?p.Variant:p.Variant+3];
            if(p.Attached)
            {
                Renderer.Draw(art,x-radius*2,y-origin*radius,art.Width*scale*radius,art.Height*scale*radius,.78f);
                return;
            }
            float wave=_sea.HeightAt(p.X,p.Y,_waterDepth);
            float phase=_sea.Time*(.62f+.08f*p.Phase)+p.Phase;
            float heave=Zoom*(p.Berg?1.1f:9.3f)*wave;
            float drift=p.Berg?0:MathF.Min(3*Zoom,radius*.18f);
            x+=drift*MathF.Sin(phase*.63f);
            y+=drift*.36f*MathF.Cos(phase)-heave;
            float pitch=(_sea.HeightAt(p.X+.43f,p.Y-.43f,_waterDepth)-wave)*.17f;
            float roll=p.Berg?0:radius*Math.Clamp(pitch,-.055f,.055f);
            Renderer.DrawSheared(art,x-radius*2,y-origin*radius,art.Width*scale*radius,art.Height*scale*radius,roll);
    }
}
#endif




