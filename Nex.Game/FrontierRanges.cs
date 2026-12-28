#if NEX_BETA
using System;
using System.IO;
using Nex.Core;
using Nex.Engine;
using static System.MathF;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // 两座山只共享原素材和投影算法。锚点、占地、纹理均由这一局持有。
    private const int FirstFrontierRange = -1500000;
    private readonly FrontierRange?[] _frontierRanges = new FrontierRange?[2];

    private sealed class FrontierRange : IDisposable
    {
        internal readonly int X, Y;
        internal readonly float Scale;
        internal readonly RangeArt Art;
        internal Texture[] Body = [], Lava = [], Ash = [];
        internal bool FixedLight;

        internal FrontierRange((int X,int Y) point, int scale, int id)
        {
            (X,Y) = point;
            Scale = scale * .01f;
            Art = new RangeArt(id);
        }

        // 一次选定全局光照的两面图。缺增强图时，两面一起退回基础山体。
        internal static Texture[] Load(Func<DecodedImage[]> decode)
        {
            DecodedImage[] images;
            try { images = decode(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException
                or InvalidDataException or NotSupportedException or ArgumentException)
            {
                Console.WriteLine($"Frontier range fallback: {e.Message}");
                return [];
            }
            var result = new Texture[images.Length];
            try
            {
                for (int i=0; i<images.Length; i++)
                {
                    var image = images[i];
                    result[i] = Texture.FromGround(image.Width,image.Height,image.Rgba);
                }
                return result;
            }
            catch
            {
                foreach (var image in result) image?.Dispose();
                throw;
            }
        }

        // The common quarter-size preview includes a snow cap. Reduce
        // the two exposed rock faces instead, weighting by real coverage.
        internal static DecodedImage BarePreview(DecodedImage source)
        {
            int w=(source.Width+3)/4,h=(source.Height+3)/4;
            byte[] dst=new byte[w*h*4],src=source.Rgba;
            for(int j=0;j<h;j++)
            for(int i=0;i<w;i++)
            {
                int a=0,r=0,g=0,b=0,n=0;
                for(int y=j*4;y<Math.Min(source.Height,j*4+4);y++)
                for(int x=i*4;x<Math.Min(source.Width,i*4+4);x++)
                {
                    int p=4*(y*source.Width+x),weight=src[p+3];
                    r+=src[p]*weight;g+=src[p+1]*weight;b+=src[p+2]*weight;
                    a+=weight;n++;
                }
                if(a==0)continue;
                int q=(j*w+i)*4;
                dst[q]=(byte)(r/a);dst[q+1]=(byte)(g/a);dst[q+2]=(byte)(b/a);dst[q+3]=(byte)((a+n/2)/n);
            }
            return new(w,h,dst);
        }

        public void Dispose()
        {
            Art.Dispose();
            foreach (var image in Body) image.Dispose();
            foreach (var image in Lava) image.Dispose();
            foreach (var image in Ash) image.Dispose();
        }
    }

    private void PrepareFrontierRanges()
    {
        ReleaseFrontierRanges();
        if (!InFrontier) return;
        try
        {
            Place(0,16,FrontierPeak,_frontierRules.VolcanoScale);
            if(Ember==null)Place(1,2,FrontierMap.Mountain,_frontierRules.MountainScale);
            PrepareCaldera();
        }
        catch
        {
            ReleaseFrontierRanges();
            throw;
        }

        void Place(int index,int id,(int X,int Y) point,int scale)
        {
            var range = _frontierRanges[index] = new FrontierRange(point,scale,id);
            var art = range.Art;
            // 模板坐标是成对的有符号格偏移。与山体共享同一缩放，画质不参与占地。
            var mask = File.ReadAllBytes(LabRanges.Asset($"{id}.mask"));
            for (int n=0; n<mask.Length; n+=2)
            {
                int x = point.X + (int)Round(unchecked((sbyte)mask[n]) * range.Scale);
                int y = point.Y + (int)Round(unchecked((sbyte)mask[n+1]) * range.Scale);
                if (_world.IsInside(x,y) && _world.TerrainAt(x,y)!=TerrainType.Water)
                    MarkFrontierRock(x,y);
            }
            if (index==0 && Ember is { FixedLight:true } layout)
            {
                range.FixedLight=true;
                range.Body=FrontierRange.Load(() =>
                {
                    var faces=art.Surfaces(0);
                    var stone=FrontierVolcano.Basalt(faces[0],faces[1],layout.StoneValue);
                    return [GraphicsQuality.Active.FieldDetail?stone:FrontierRange.BarePreview(stone)];
                });
            }
            else if (GraphicsQuality.Active.FieldDetail)
                range.Body = FrontierRange.Load(() => art.Surfaces(0));
            else if(index==0)
                range.Body = FrontierRange.Load(() => Array.ConvertAll(art.Surfaces(0),FrontierRange.BarePreview));
            foreach (var face in range.Body) face.Styled(SceneMaterial.Mountain);
            if (range.Body.Length == 0) art.Preview();
            if (art.Vents.Length == 0) return;
            range.Lava = FrontierRange.Load(() => ReadLava(art.Shape));
            if (_frontierRules.AshDensity > 0)
                range.Ash = FrontierRange.Load(() => ReadAsh(0));
        }
    }

    private void ReleaseFrontierRanges()
    {
        foreach (var range in _frontierRanges) range?.Dispose();
        Array.Clear(_frontierRanges);
        _frontierCaldera?.Dispose();
        _frontierCaldera=null;
        _volcanoPatrol.Clear();
        _volcanicApron.Clear();
        _lavaView=0;
    }

    private (float X,float Y) FrontierOrigin(FrontierRange range)
    {
        var p = TileToScreen(range.X,range.Y);
        return (p.X+30*Zoom,p.Y+15*Zoom-GroundLift(range.X,range.Y));
    }

    private void QueueFrontierRanges()
    {
        if (!InFrontier) return;
        bool allowUpload = true;
        for (int i=0; i<_frontierRanges.Length; i++)
        {
            if (_frontierRanges[i] is not {} range) continue;
            var (x,y) = FrontierOrigin(range);
            float z = Zoom*range.Scale, w = RangeArt.ShadowWidth*z;
            if ((x+w/2<0 || x-w/2>Width || y+w/4<0 || y-w/4>Height) &&
                (i!=0 || _frontierCaldera==null || !_frontierCaldera.Visible(x,y,Zoom,Width,Height)))continue;
            var quality = GraphicsQuality.Active;
            if (quality.SceneryShadows)
                Renderer.FillGlow(x,y,range.Art.Width*z*.54f,range.Art.Height*z*.50f,.06f,.04f,.03f,.46f);
            if (!range.FixedLight && quality.MountainShadows && UseSun && _sunDirect>.01f)
            {
                int minute = (int)(LightingPhase*1440+720) % 1440;
                if (range.Art.ShadowAt(minute,ref allowUpload) is {} shadow)
                {
                    int span = shadow.Top.Width;
                    float opacity = MountainShadowOpacity*_sunDirect*ObjectShadowAt(x,y);
                    Renderer.DrawRegion(shadow.Top,0,0,span,span/2,x-w/2,y-w/4,w,w/4,opacity);
                    Renderer.DrawRegion(shadow.Bottom,0,1,span,span/2,x-w/2,y,w,w/4,opacity);
                }
            }
            _drawOrder.Add(SceneItem.Point(range.X+.5f,range.Y+.5f,FirstFrontierRange-i));
        }
    }

    private void DrawFrontierRange(int index)
    {
        if (_frontierRanges[index] is not {} range) return;
        var (x,y) = FrontierOrigin(range);
        var art = range.Art;
        float z = range.Scale*Zoom, left = x+art.Left*z, top = y+art.Top*z;
        float width = art.Width*z, height = art.Height*z;
        if (range.FixedLight || range.Body.Length == 0)
        {
            var surface=range.Body.Length==0?art.Preview():range.Body[0];
            Renderer.Draw(surface,left,top,width,height);
            if(range.FixedLight)Renderer.FixedLight(surface,new(left,top,width,height));
        }
        else
        {
            float east = UseSun ? .5f-.5f*Math.Clamp(Sin(LightingPhase*Tau)*1.7f,-1,1)*_sunDirect : 0;
            if (east<1) Renderer.Draw(range.Body[0],left,top,width,height);
            if (east>0) Renderer.Draw(range.Body[1],left,top,width,height,east);
        }
        if (range.Lava.Length != 0)
        {
            float phase = _elapsed*_frontierRules.LavaRate;
            int frame = (int)phase;
            var (dx,dy,w,h) = art.River;
            void Frame(int f,float opacity)
            {
                f &= 63;
                Renderer.DrawRegion(range.Lava[f/8],f%8*w,0,w,h,x+dx*z,y+dy*z,2*w*z,2*h*z,opacity);
            }
            float next = .92f*(phase-frame);
            Frame(frame,(.92f-next)/(1-next));
            if (next>0) Frame(frame+1,next);
        }
        // The upstream stream runs behind the newly projected fall lips.
        if(index==0)_frontierCaldera?.Draw(Renderer,x,y,Zoom,Width,Height,FrontierLavaTime,
            _frontierRules.AshDensity*.01f);
        foreach (var vent in art.Vents)
        {
            float vx=x+vent.X*z, vy=y+(.5f*vent.Y-.8660254f*vent.H)*z;
            float r = vent.R*z;
            Renderer.FillGlow(vx,vy,1.24f*r,.62f*r,1,.26f,.04f,range.FixedLight?.36f:.36f+.07f*Sin(_elapsed*2.6f));
            if (range.Ash.Length==0) continue;
            float wind = _world.WindDirection*PI/4;
            int count = GraphicsQuality.Active.WeatherCount(24);
            for (int i=count-1; i>=0; i--)
            {
                float t = (_elapsed*.16f+i/(float)count)%1;
                float drift = 182*t*t, size = (32+103*t)*z;
                float dx = Sin(wind)*drift + (9+29*t)*Sin(i*14.9f+t*4);
                float dy = -350*t - .5f*Cos(wind)*drift + 12*Cos(i*7.3f+t*3);
                float fade = SmoothPlume(7*t)*SmoothPlume(1.45f*(1-t));
                float alpha = Min(.82f,4.8f/count)*fade*_frontierRules.AshDensity*.01f;
                Renderer.Draw(range.Ash[i%range.Ash.Length],vx+dx*z-size,vy+dy*z-size,2*size,2*size,Min(1,alpha));
            }
        }
        if(range.FixedLight)Renderer.SetLightingPass(false,foreground:true);
    }
}
#endif
