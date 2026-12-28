#if NEX_BETA
using System;
using System.IO;
using System.Threading.Tasks;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Formats;
using static System.MathF;

namespace Nex.App;

// The index is shared by the navigation row, collision stencil, relief and render assets.
// u,v are the two diagonals of the five-coast lab. No changes to campaign or world maps.
public static class LabRanges
{
    private static readonly (int U,int V)[] Sites =
    [
        (270,90), (270,166), (281,349), (272,434),
        (-30,88), (-26,198), (-16,294), (-19,401),
        (-402,76), (-425,221), (-405,366), (-380,446),
        (41,73), (66,228), (53,325), (64,424),
        (-298,90), (-286,210), (-289,283), (-288,438),
        (426,236), (431,326), (424,422), (345,404),
    ];
    internal const float FixedShadowOpacity=.6f;
    public static int Count=>Sites.Length;
    public static (int X,int Y) Center(int i)
    {
        var (u,v)=Sites[i];
        return (WeatherLabMap.Center+(v+u)/2,WeatherLabMap.Center+(v-u)/2);
    }
    internal static string Asset(string file) => Path.Combine(AppContext.BaseDirectory,"Assets","LabMountains",file);

    // Bedrock under the mountain is level. Blend into the original slope outside the feet,
    // before the water locks and the ordinary ramp constraints are applied.
    internal static void Grade(byte[,] corners)
    {
        for(int i=0;i<Sites.Length;i++)
        {
            var (cx,cy)=Center(i);
            for(int x=cx-26;x<=cx+27;x++)
            for(int y=cy-26;y<=cy+27;y++)
            {
                int u=x-cx-y+cy,v=x-cx+y-cy-1;
                float w=Math.Clamp((36-Sqrt(u*u+v*v))/8,0,1);
                corners[x,y]=(byte)Round(float.Lerp(corners[x,y],2,w*w*(3-2*w)));
            }
        }
    }
    public static void Block(GameWorld world) => Block(world, null);
    internal static void Block(GameWorld world, Func<int,(int X,int Y,int H,int R)[]>? vents)
    {
        for(int i=0;i<Sites.Length;i++)
        {
            var (x,y)=Center(i);
            byte[] cells=File.ReadAllBytes(Asset($"{i}.mask"));
            if(i>=12 && vents!=null)
            {
                world.AddVolcano(i,x,y,vents(i),cells);
                continue;
            }
            for(int q=0;q<cells.Length;q+=2)
            {
                int a=x+unchecked((sbyte)cells[q]),b=y+unchecked((sbyte)cells[q+1]);
                if(world.TerrainAt(a,b)!=TerrainType.Water)world.FillTerrain(a,b,1,1,TerrainType.Rock);
            }
        }
    }
}

public sealed partial class Ra2Game
{
    private bool HasRanges => _weatherLab && _labStartSite>=0 && !_worldMap && _earth==null && _map!=null;
    private const int FirstRange=-1000000;
    private readonly RangeArt?[] _ranges=new RangeArt?[LabRanges.Count];
    private const float MountainShadowOpacity=.34f;
    private int _rangeIndex=4,_rangeSnow=-1;
    private float RangeRowY=>LabPanelTop+(HasOceanSites?342:300);
    private bool OverRange(int j)
    {
        float x=LabPanelLeft+14+j*94;
        return IsInButton(x,RangeRowY,x+84,RangeRowY+38);
    }
    private static int RangeZone(int i)=> (i/4) switch { 0 or 5=>2, 1 or 3=>1, _=>0 };
    private void DrawRangeRow()
    {
        if(!HasRanges)return;
        DrawEruptionButtons();
        for(int j=0;j<6;j++)
        {
            float x=LabPanelLeft+14+j*94;
            bool selected=j==(_rangeIndex<12?0:1);
            string label=j switch
            {
                0=>selected?$"山脉 {_rangeIndex%4+1}/4":"山脉",1=>selected?$"火山 {_rangeIndex%4+1}/4":"火山",
                2=>TestNames[RangeZone(_rangeIndex)],
                3=>"上一座",4=>"下一座",
                _=>_rangeSnow switch {0=>"原貌",1=>"薄雪",2=>"积雪",3=>"厚雪",_=>"积雪自动"}
            };
            Renderer.Fill(x,RangeRowY,84,38,selected?.15f:.12f,selected?.41f:.24f,.28f,OverRange(j)?1:.83f);
            UiText.Draw(Renderer,label,x+(84-UiText.Measure(label,16).Width)/2,RangeRowY+8,16,(222,239,224));
        }
    }
    private bool ClickRange()
    {
        if(!HasRanges)return false;
        if(_rangeIndex>=12 && _climate.Cycle && EruptionButton(4))
        {
            _periods[_rangeIndex]!.Toggle(_eventSite==_rangeIndex);
            return true;
        }
        if(_rangeIndex>=12 && EruptionButton(3)){CycleEruption();return true;}
        if(_rangeIndex>=12 && EruptionButton(0)){DeployTrial(_rangeIndex);return true;}
        if(_rangeIndex>=12 && EruptionButton(1)){ToggleEruption(_rangeIndex);return true;}
        if(_rangeIndex>=12 && EruptionButton(2)){TestBuildings(_rangeIndex);return true;}
        for(int j=0;j<6;j++)
        {
            if(!OverRange(j))continue;
            if(j==5){_rangeSnow=(_rangeSnow+2)%5-1;return true;}
            int zone=RangeZone(_rangeIndex),shape=_rangeIndex%4;
            bool volcano=_rangeIndex>=12;
            switch(j)
            {
                case 0: volcano=false;break;
                case 1: volcano=true;break;
                case 2: zone=(zone+1)%3;break;
                case 3: shape=(shape+3)%4;break;
                case 4: shape=(shape+1)%4;break;
            }
            int group=volcano ? (zone==2?5:zone==1?3:4) : 2-zone;
            FocusRange(group*4+shape);
            return true;
        }
        return false;
    }
    private void QueueChannels(int i)
    {
        if(i>=12 && _flowShape!=i && _queuedSite!=i)
        {
            _queuedSite=i;
            _queuedChannels=Task.Run(()=>ReadChannels(i));
        }
    }
    private void FocusRange(int i)
    {
        _rangeIndex=i;
        EnsurePreset(i);
        QueueChannels(i);
        _currentBase=-1;
        var (x,y)=LabRanges.Center(i);
        float start=_labHidden?0:Min(SidebarLeft*.47f,LabPanelLeft+LabPanelWidth);
        _zoom=Math.Clamp(Min((SidebarLeft-start)/(i>=12?1780f:1570f),Height/1110f),.5f,1.3f);
        FocusPosition(x,y,(SidebarLeft+start)*.5f);
        _cameraY-=104*Zoom;
        ClampCamera();
    }

    private void PrepareRanges()
    {
        // Only the compact relief, fallback images and registration data are resident
        // for all sites. Never open files when a mountain crosses the culling margin.
        for(int i=0;i<_ranges.Length;i++)_ranges[i]=new RangeArt(i);
        LabRanges.Block(_world, i => _ranges[i]!.Vents);
        _world.SetFlightTerrain(new RangeFlightTerrain(_world, i => _ranges[i]!.Heights));
        if (GraphicsQuality.Active.CloudRelief) _weatherOverlay.SetCloudRanges(i => _ranges[i]!.Heights);
    }

    private void ReleaseRanges()
    {
        _weatherOverlay.SetCloudRanges(null);
        ClearVents();
        for(int i=0;i<_ranges.Length;i++){_ranges[i]?.Dispose();_ranges[i]=null;}
        foreach(var stream in _rivers)stream.Dispose();
        _smoke.Dispose();
        _uploads.Clear();
        _nearRanges.Clear();
        _rangeIndex=4;_rangeSnow=-1;
        _ashWindX=_ashWindY=0;
    }
    private (float X,float Y) RangeOrigin(int i)
    {
        var (x,y)=LabRanges.Center(i);
        var p=TileToScreen(x,y);
        return (p.X+30*Zoom,p.Y+15*Zoom-GroundLift(x,y));
    }

    // Decode at most two sets concurrently. Upload one large image (or the small
    // ash sprites) per frame; all DX resource creation stays on the render thread.
    private readonly RangeStream[] _rivers=[new(),new(),new(),new()];
    private readonly RangeStream _smoke=new();
    private readonly System.Collections.Generic.List<RangeStream> _uploads=new(2);
    private readonly System.Collections.Generic.List<(int Id,float Gap)> _nearRanges=new(12);

    private bool PumpRanges()
    {
        for(int i=0;i<_uploads.Count;i++)
        {
            var stream=_uploads[i];
            if(!stream.Ready)continue;
            if(stream.Upload())_uploads.RemoveAt(i);
            return true;
        }
        return false;
    }

    private void StartStream(RangeStream stream,int level,Func<int,DecodedImage[]> decode)
    {
        if(_uploads.Count>=2 || stream.Busy || stream.Level==level)return;
        stream.Start(level,decode);
        _uploads.Add(stream);
    }

    private static DecodedImage[] ReadAsh(int unused)
    {
        var sheets=new DecodedImage[12];
        for(int i=0;i<sheets.Length;i++)sheets[i]=Bc7Dds.MaskedPanel(LabRanges.Asset($"ash{i}.dds"),184,184);
        return sheets;
    }

    private static DecodedImage[] ReadLava(int shape)
    {
        // Climates reuse identical 8x8 animation sheets. Upload each row separately
        // so even the twin crater (30 MiB) never requires a single large transfer.
        var image=Bc7Dds.MaskedPanel(LabRanges.Asset($"{12+shape}-lava.dds"));
        if((image.Width|image.Height)%8!=0)throw new InvalidDataException("Lava frame grid");
        int height=image.Height/8,bytes=height*image.Width*4;
        var rows=new DecodedImage[8];
        for(int j=0;j<rows.Length;j++)
            rows[j]=new(image.Width,height,image.Rgba.AsSpan(j*bytes,bytes).ToArray());
        return rows;
    }

    private sealed class RangeStream(bool mountain = false) : IDisposable
    {
        internal int Level { get; private set; }=-1;
        internal Texture[]? Images { get; private set; }
        private Task<DecodedImage[]>? _job;
        private Texture[]? _stage;
        private int _wanted,_next;
        internal bool Busy=>_job!=null;
        internal bool Ready=>_job?.IsCompleted==true;
        internal void Start(int level,Func<int,DecodedImage[]> decode)
        {
            _wanted=level;
            _job=Task.Run(()=>decode(level));
        }
        internal bool Upload()
        {
            // Called only after completion. Keep the previous snow level until both sides are ready.
            var data=_job!.GetAwaiter().GetResult();
            _stage??=new Texture[data.Length];
            int bytes=0;
            while(_next<data.Length && bytes<1024*1024)
            {
                var page=data[_next];
                _stage[_next]=Texture.FromGround(page.Width,page.Height,page.Rgba);
                if(mountain) _stage[_next].Styled(SceneMaterial.Mountain);
                bytes+=page.Rgba.Length;
                data[_next++]=default;
            }
            if(_next<data.Length)return false;
            if(Images!=null)foreach(var image in Images)image.Dispose();
            Images=_stage;_stage=null;_job=null;_next=0;Level=_wanted;
            return true;
        }
        public void Dispose()
        {
            if(Images!=null)foreach(var image in Images)image.Dispose();
            if(_stage!=null)foreach(var image in _stage)image?.Dispose();
            Images=_stage=null;_job=null;_next=0;Level=-1;
        }
    }

    private float RangeGap(int i)
    {
        var (x,y)=RangeOrigin(i);
        float z=Zoom;
        return Max(Max(-x,x-Width)-940*z,Max(-y-460*z,y-810*z-Height));
    }
    private void QueueRanges()
    {
        if(!HasRanges)return;
        bool allowShadowUpload=!PumpRanges();
        float z=Zoom;
        _nearRanges.Clear();
        for(int i=0;i<_ranges.Length;i++)
        {
            // Start work ahead of the viewport. Visible sites win on a camera jump.
            float gap=RangeGap(i);
            if(gap>Max(960,RangeArt.ShadowWidth*z*.5f))continue;
            _nearRanges.Add((i,gap));
        }
        _nearRanges.Sort(static (a,b)=>a.Gap.CompareTo(b.Gap));
        foreach(var (i,gap) in _nearRanges)
        {
            var art=_ranges[i]!;
            art.LastSeen=_elapsed;
            if(_uploads.Count<2)
            {
                LoadCaps(i,art);
                if(i>=12)
                {
                    StartStream(_smoke,0,ReadAsh);
                    StartStream(_rivers[i%4],i%4,ReadLava);
                    QueueRock(i,art);
                }
            }
            var (x,y)=RangeOrigin(i);
            float w=RangeArt.ShadowWidth*z;
            if(UseSun && _sunDirect>.01f && x+w/2>=0 && x-w/2<=Width && y+w/4>=0 && y-w/4<=Height)
            {
                var shadow=art.ShadowAt(_labClock.Minute,ref allowShadowUpload);
                if(shadow is { } pair)
                {
                    float opacity=MountainShadowOpacity*_sunDirect;
                    int span=pair.Top.Width;
                    Renderer.DrawRegion(pair.Top,0,0,span,span/2,x-w/2,y-w/4,w,w/4,opacity);
                    Renderer.DrawRegion(pair.Bottom,0,1,span,span/2,x-w/2,y,w,w/4,opacity);
                }
            }
            if(gap>0)continue;
            var (a,b)=LabRanges.Center(i);
            _drawOrder.Add(SceneItem.Point(a,b,FirstRange-i));
        }

        // Keep a bounded return path instead of re-decoding on every short round trip.
        int inactive=0,oldest=-1;
        for(int i=0;i<_ranges.Length;i++)
        {
            if(_ranges[i] is not {} art || art.LastSeen<0 || art.LastSeen==_elapsed || art.Body.Busy || art.Transition.Busy || art.Bare.Busy)continue;
            inactive++;
            if(oldest<0 || art.LastSeen<_ranges[oldest]!.LastSeen)oldest=i;
        }
        if(oldest>=0 && (inactive>5 || _elapsed-_ranges[oldest]!.LastSeen>24))
        {
            _ranges[oldest]!.Evict();
            _lakes[oldest]?.Drop();_lakes[oldest]=null;
        }
    }

    private void DrawRange(int i)
    {
        var art=_ranges[i]!;
        var (x,y)=RangeOrigin(i);
        float z=Zoom;
        // Opposite light bakes have matching geometry. Crossfade them as the sun crosses the ridge.
        float east=UseSun ? .5f-.5f*Math.Clamp(Sin(LightingPhase*Tau)*1.7f,-1,1)*_sunDirect : 0;
        float left=x+art.Left*z,top=y+art.Top*z;
        PaintCaps(i,art,left,top,z,east);
        if(i<12)return;
        DrawThaw(i,art,left,top,z,east);
        // The static high-frequency rock grain stays visible through the moving crust.
        DrawGroundOverlays(i);
        // Fade back the narrow perennial veins before the flow finishes.
        DrawRiver(art,x,y,.84f*VeinWeight(i));
        Overflow(i,x,y);
        DrawVapour(i,x,y,z);
        DrawContactSteam(i,x,y,z);
        if(_smoke.Images is not {} smoke)return;
        float breath=Breath(i),heat=LakeHeat(i),cold=ColdCap(i);
        if(cold>=1)return;
        var profile=_waves.Shapes[i%4];
        var origins=_lakeShapes[i%4]!.SmokeRoots;
        float smokeLift=_lakes[i]!.SmokeLift;
        for(int k=0;k<art.Vents.Length;k++)
        {
            var vent=art.Vents[k];
            var roots=origins[k];
            float size=Math.Clamp(Sqrt(vent.R/112f),.54f,1.32f);
            float cx=x+vent.X*z,cy=y+((vent.Y-.38f*vent.R)*.5f-vent.H*.8660254f)*z;
            // A dense hot column feeds a broader layer of ash. The two sides curl away
            // from the rising core and lose opacity as they entrain ambient air.
            for(int layer=0;layer<3;layer++)
            {
                bool core=layer==2;
                int count=core?16:12;
                float seedTime=(_elapsed/(core?4.8f:7.3f)+.17f*k+.32f*layer+.13f*i)*count;
                int cycle=(int)seedTime;
                float handed=layer==0?-1:1;
                for(int j=count-1;j>=0;j--)
                {
                    int seed=cycle-j+61*k+37*layer+i*11;
                    float t=(j+seedTime-cycle)/count;
                    float a=Sin(seed*13.37f),b=Cos(seed*7.71f),swell=Sin(t*4.5f+a*2);
                    float fade=SmoothPlume(t*(9+profile.SmokeSpread*8))*SmoothPlume((1-t)*(core?1.56f:2.16f));
                    float climb=(core?205:367)*t*(1.23f-.32f*t);
                    float turn=handed*(t*5.7f+seed*.73f);
                    float eddy=(9+42*t)*(core?.39f:1);
                    float lateral=(core?0:handed*(12+31*t))+eddy*(a*.64f+Cos(turn)*.63f);
                    float drift=(20*t+214*t*t)*(core?.48f:1)*(1+_airState.Wind);
                    float sx=lateral+drift*_ashWindX+9*Sin(_elapsed*.96f+t*5+k);
                    float sy=-climb+eddy*.42f*Sin(turn)-drift*.49f*_ashWindY;
                    float radius=(core?25+64*t:35+119*t)*(1+.15f*b+.09f*swell);
                    float opacity=(core?.55f:.4f)*fade*(.93f+.15f*a);
                    opacity*=(.28f+.16f*breath+.56f*heat)*(1-cold);
                    float px=cx,py=cy;
                    if(roots.Length>0){
                        // Each puff keeps its original source during ascent. The
                        // columns gradually mix as they enter the same wind.
                        var root=roots[(int)((uint)(seed*3+layer)%roots.Length)];
                        float separation=1-.76f*SmoothPlume(t*1.48f);
                        px+=separation*(x+root.X*z-cx);
                        py+=separation*(y+(root.Y-smokeLift)*z-cy);
                    }
                    radius*=float.Lerp(profile.SmokeSize,1, .67f*t);
                    opacity*=float.Lerp(profile.SmokeOpacity,1, .56f*t);
                    int index=(seed%12+12)%12;
                    var stamp=smoke[index];
                    float scale=size*z;
                    Renderer.Draw(stamp,px+(sx-radius)*scale,py+(sy-radius)*scale,
                        2*radius*scale,2*radius*scale,Min(1,opacity));
                }
            }
        }
    }

    private static float SmoothPlume(float f)
    {
        f=Math.Clamp(f,0,1);
        return f*f*(3-2*f);
    }
    private float _ashWindX,_ashWindY;
    private void UpdateAshWind(float delta)
    {
        if(!HasRanges)return;
        float angle=_world.WindDirection*PI/4;
        float change=1-Exp(-1.7f*delta);
        _ashWindX=float.Lerp(_ashWindX,Sin(angle),change);
        _ashWindY=float.Lerp(_ashWindY,Cos(angle),change);
    }

    private void DrawRiver(RangeArt art,float x,float y,float opacity,bool emission=false)
    {
        // 64 seamlessly looping, depth-tested frames. Fractional blending also keeps
        // slow-moving plates smooth at high refresh rates.
        if(_rivers[art.Shape].Images is not {} rows)return;
        float phase=_elapsed*15;
        int frame=(int)phase;
        float blend=phase-frame;
        var (dx,dy,w,h)=art.River;
        void Frame(int index,float alpha)
        {
            index&=63;
            Renderer.DrawRegion(rows[index/8],index%8*w,0,w,h,x+dx*Zoom,y+dy*Zoom,2*w*Zoom,2*h*Zoom,alpha);
        }
        // In the night pass the renderer accumulates light additively.
        float next=opacity*blend;
        Frame(frame,opacity*(1-blend)/(emission?1:1-next));
        Frame(frame+1,next);
    }



    // Emission is independent of the sun. Keep the daylight bake, then restore heat lost
    // in the ambient pass, using the exact same river texels as the moving lava.
    private float VeinWeight(int site)
    {
        if(_eventSite!=site)return 1-ColdCap(site);
        return 1-SmoothPlume((_age-FlowStart)/2.4f)*SmoothPlume((_waves.End-_age)/3f);
    }
    private void DrawRangeGlow()
    {
        if(!HasRanges)return;
        float night=Math.Clamp((1-_lightField.Ambient.G)*2.1f,0,1);
        if(night<.02f && _world.SurfaceClock>=_pitLightUntil)return;
        Renderer.BeginAdditive();
        DrawMeltLight(night);
        if(night>.02f)DrawAshLight(night);
        if(night<.02f){Renderer.EndAdditive();return;}
        for(int i=12;i<_ranges.Length;i++)
        {
            if(_ranges[i] is not {} art)continue;
            var (x,y)=RangeOrigin(i);
            if(x+900*Zoom<0 || x-900*Zoom>Width || y+460*Zoom<0 || y-810*Zoom>Height)continue;
            _lakes[i]?.Emit(this,i,x,y,Zoom,night);
            if(_rivers[art.Shape].Images!=null)DrawRiver(art,x,y,.04f*night*VeinWeight(i),true);
            foreach(var vent in art.Vents)
            {
                float r=vent.R*Zoom;
                float pulse=.92f+.08f*Sin(_elapsed*2.7f+vent.X);
                Renderer.FillGlow(x+vent.X*Zoom,y+(vent.Y*.5f-vent.H*.8660254f)*Zoom,
                    r*1.26f,r*.72f,1,.265f,.025f,.105f*night*pulse*(1-ColdCap(i)));
            }
        }
        Renderer.EndAdditive();
    }

    private sealed class RangeArt : IDisposable
    {
        internal RangeStream Body=new(true),Transition=new(true);
        internal readonly RangeStream Bare=new(true);
        internal int Shape=>_id%4;
        private Texture? _preview;
        internal float LastSeen=-1;
        internal readonly int Left,Top,Width,Height;
        internal readonly (int X,int Y,int H,int R)[] Vents;
        internal readonly (int X,int Y,int W,int H) River;
        private readonly int _id;
        private readonly int[] _rects;
        private readonly byte[] _heights,_fallback;
        internal byte[] Heights => _heights;
        private int _minute=-1,_requested;
        private Task? _sweep;
        private (Texture Top,Texture Bottom)? _shadow;

        internal RangeArt(int id)
        {
            _id=id;
            _heights=File.ReadAllBytes(LabRanges.Asset($"{id}.dem"));
            int[] values=Array.ConvertAll(File.ReadAllText(LabRanges.Asset($"{id}.txt")).Split(' '),int.Parse);
            int n=0;
            Vents=new (int,int,int,int)[values[n++]];
            for(int j=0;j<Vents.Length;j++)Vents[j]=(values[n++],values[n++],values[n++],values[n++]);
            if(Vents.Length>0)River=(values[n++],values[n++],values[n++],values[n++]);
            _rects=values[n..];
            Left=_rects[0];Top=_rects[1]-16;
            Width=_rects[2];Height=_rects[3]+16;
            _fallback=Bc7Dds.MaskedPanel(LabRanges.Asset($"{id}.small.dds"),(Width+3)/4,(Height+3)/4).Rgba;
        }

        // Keep the quarter-resolution silhouette resident for a direct jump before prefetch completes.
        internal Texture Preview()=>_preview??=Texture.FromGround((Width+3)/4,(Height+3)/4,_fallback).Styled(SceneMaterial.Mountain);
        internal void ReleasePreview(){_preview?.Dispose();_preview=null;}
        internal DecodedImage[] Surfaces(int level)=>[Surface(level,0),Surface(level,1)];

        // Cropped snow deltas only store pixels changed by the snow height and its shadows.
        private DecodedImage Surface(int level,int side)
        {
            var image=Bc7Dds.MaskedPanel(LabRanges.Asset($"{_id}-0-{side}.dds"),Width,Height-16);
            int w=Width,h=Height;
            byte[] pixels=new byte[4*w*h];
            image.Rgba.CopyTo(pixels,16*w*4);
            if(level>0)
            {
                int q=(level*2+side)*4;
                var cap=Bc7Dds.MaskedPanel(LabRanges.Asset($"{_id}-{level}-{side}.dds"),_rects[q+2],_rects[q+3]);
                int x=_rects[q]-Left,y=_rects[q+1]-Top;
                var src=System.Runtime.InteropServices.MemoryMarshal.Cast<byte,int>(cap.Rgba.AsSpan());
                var dst=System.Runtime.InteropServices.MemoryMarshal.Cast<byte,int>(pixels.AsSpan());
                for(int row=0;row<cap.Height;row++)
                for(int col=0;col<cap.Width;col++)
                {
                    int pixel=src[row*cap.Width+col];
                    // BC7 colour can bleed into fully transparent texels. Only coverage authorizes a write.
                    if((pixel>>24)!=0)dst[(row+y)*w+x+col]=pixel;
                }
            }
            return new(w,h,pixels);
        }

        // Each height sample spans 5 source texels (8.125 world pixels). Sweep along the
        // dominant solar axis, interpolating the incoming horizon between adjacent rays.
        // A soft threshold at grazing incidence gives a penumbra without an extra blur pass.
        private const int Span=464;
        private const float Pitch=8.125f;
        internal const float ShadowWidth=Span*Pitch;
        private readonly float[] _line=new float[Span+2];
        private readonly float[] _next=new float[Span+2];
        // Half-height masks stay below the 512 KiB DX heap pool threshold.
        // Duplicate one row at the seam to preserve filtering at fractional zoom.
        private const int Half=Span/2;
        private byte[]? _upper,_lower;
        private void DropShadow()
        {
            if(_shadow is not {} pair)return;
            pair.Top.Dispose();
            pair.Bottom.Dispose();
            _shadow=null;
        }
        // One writer per DEM. Publish only complete buffers on the render thread;
        // the preceding projection remains valid during the next horizon sweep.
        internal (Texture Top,Texture Bottom)? ShadowAt(int minute,ref bool allowUpload)
        {
            if(allowUpload && _sweep is { IsCompleted:true } job)
            {
                job.GetAwaiter().GetResult();
                _sweep=null;
                DropShadow();
                _shadow=(Texture.FromGround(Span,Half+1,_upper!),Texture.FromGround(Span,Half+1,_lower!));
                allowUpload=false;
                _minute=_requested;
            }
            if(_minute!=minute && _sweep==null)
            {
                _requested=minute;
                _sweep=Task.Run(()=>Sweep(minute));
            }
            return _shadow;
        }
        private void Sweep(int minute)
        {
            _upper??=new byte[Span*(Half+1)*4];
            _lower??=new byte[Span*(Half+1)*4];
            float phase=(minute-720)*Tau/1440;
            float lx=-Sin(phase),ly=.34f+.46f*Max(0,Cos(phase));
            bool horizontal=Abs(lx)>Abs(ly);
            float major=horizontal?lx:ly,minor=horizontal?ly:lx;
            int adj=minor<0?-1:1;
            float mix=Abs(minor/major);
            float altitude=Max(0,Cos(phase));
            float fall=Pitch*(.332f+1.06f*altitude*altitude)/Abs(major);
            var prev=_line;var next=_next;
            Array.Clear(prev);
            const int pad=(Span-256)/2;
            for(int i=0;i<Span;i++)
            {
                int along=major>0?Span-1-i:i;
                for(int j=0;j<Span;j++)
                {
                    int x=horizontal?along:j,y=horizontal?j:along;
                    float incoming=float.Lerp(prev[j+1],prev[j+1+adj],mix)-fall;
                    int u=x-pad,v=y-pad;
                    float elevation=0;
                    if((uint)u<256 && (uint)v<256)
                    {
                        int p=2*(v*256+u);
                        elevation=(_heights[p]+256*_heights[p+1])/64f;
                    }
                    next[j+1]=Max(elevation,incoming);
                    float f=Math.Clamp((incoming-elevation)/32,0,1);
                    byte value=(byte)(255*f*f*(3-2*f));
                    if(y<=Half)_upper[(x+y*Span)*4+3]=value;
                    if(y>=Half-1)_lower[(x+(y-Half+1)*Span)*4+3]=value;
                }
                (prev,next)=(next,prev);
            }
        }
        internal void Evict()
        {
            Body.Dispose(); Transition.Dispose(); Bare.Dispose();
            ReleasePreview();
            DropShadow();
            _minute=-1;
            LastSeen=-1;
            if(_sweep==null || _sweep.IsCompleted)
            {
                _sweep=null;
                _upper=_lower=null;
            }
        }
        public void Dispose()=>Evict();
    }
}
#endif
