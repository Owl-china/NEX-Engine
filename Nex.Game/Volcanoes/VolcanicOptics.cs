#if NEX_BETA
using System;
using Nex.Engine;
using static System.MathF;
namespace Nex.App;
public sealed partial class Ra2Game
{
    private readonly Texture?[] _steamPatches=new Texture?[6];
    private readonly VolcanicHeatGrid _heatGrid=new();
    private void ReleaseOptics()
    {
        _ashSheet?.Dispose();_ashSheet=null;_litCount=0;
        _ashPool.Clear();_ashSamples=[];
        _heatGrid.Dispose();
        foreach(var t in _steamPatches)t?.Dispose();
        Array.Clear(_steamPatches);
    }
    internal static Texture VapourPatch(int seed)
    {
        const int n=96;
        byte[] bytes=new byte[n*n*4];
        var random=new Random(seed+132);
        float[] f=new float[64*64];
        for(int i=0;i<f.Length;i++)f[i]=random.NextSingle()-.5f;
        float Noise(float x,float y){
            int u=(int)Floor(x),v=(int)Floor(y);
            float dx=SmoothPlume(x-u),dy=SmoothPlume(y-v);
            float p(int a,int b)=>f[(a&63)+(b&63)*64];
            return float.Lerp(float.Lerp(p(u,v),p(u+1,v),dx),float.Lerp(p(u,v+1),p(u+1,v+1),dx),dy);
        }
        for(int y=0;y<n;y++)for(int x=0;x<n;x++){
            float u=x/48f-1,v=y/48f-1;
            float a=Noise(.056f*x,.06f*y)+.55f*Noise(.12f*x,.11f*y)+.24f*Noise(.34f*x,.29f*y);
            float b=Noise(x*.04f+19,y*.05f);
            float edge=1-u*u-v*v,alpha=SmoothPlume(edge*1.62f)*SmoothPlume(.51f*edge+.95f*a+.23f*b+.18f);
            int k=(x+n*y)*4;byte tone=(byte)Math.Clamp(190+41*b+27*a-8*v,116,239);
            bytes[k]=tone;bytes[k+1]=(byte)(tone+3);bytes[k+2]=(byte)(tone+2);bytes[k+3]=(byte)(255*alpha);
        }
        return Texture.FromGround(n,n,bytes);
    }
    private float _vapourTime;
    private void StepVapourSound(float dt)
    {
        // Test phase crossings on simulation ticks. Rendering the same frame
        // twice, changing zoom or seeing two peaks must not double-play a vent.
        float t0=_vapourTime;
        _vapourTime+=dt;
        if(_active!=null || _waves.Steam<=0)return;
        bool hiss=Floor((t0+.18f)/5.35f)!=Floor((_vapourTime+.18f)/5.35f);
        bool puff=Floor((t0+3.98f)/6.8f)!=Floor((_vapourTime+3.98f)/6.8f);
        if(!hiss&&!puff)return;
        float gain=0;
        for(int i=12;i<LabRanges.Count;i++)gain=Max(gain,VentAudibility(i,0)*(1-ColdCap(i)));
        if(gain>.04f)PlayFx("steam",(puff?.098f:.082f)*gain);
    }
    private void DrawVapour(int site,float x,float y,float z)
    {
        if(_waves.Steam<=0)return;
        float idle=(1-.81f*LakeHeat(site))*(1-ColdCap(site));
        if(idle<=0)return;
        var art=_ranges[site]!;
        int budget=2+GraphicsQuality.Active.ParticleCount(6);
        void Vent(float dx,float dy,int id,float size,float period,float phase){
            if(id>budget)return;
            // Place fumaroles on the actual slope below each mouth. The offset
            // is measured on the ground, not from a fixed screen-space image.
            var mouth=art.Vents[(id-1)%art.Vents.Length];
            float scale=Sqrt(mouth.R/114f);
            dx=mouth.X+dx*scale;
            dy=AshFloor(art,dx,mouth.Y+dy*scale);
            size*=Math.Clamp(scale,.67f,1.22f);
            float time=_vapourTime+phase;
            for(int k=0;k<22;k++){
                int seed=91*id+51*k+107;
                float age=(time-period*k/22f+period)%period;
                float birth=k/22f;
                float stream=SmoothPlume((.43f-birth)*5)*SmoothPlume(birth*17);
                if(stream<=0)continue;
                float life=1.46f+.95f*HashE(seed+16);
                float t=age/life;
                if(t>=1)continue;
                float sw=HashE(seed+3)-.5f,wind=_ashWindX*.7f+.39f;
                float px=dx+size*(2*sw+(63*wind+29*sw)*t*t+(1+12*t)*Sin(5*t+seed)*t+7*t);
                float py=dy-size*(83+42*HashE(seed+8))*t*(1.29f-.29f*t);
                float radius=(3+26*t+13*t*t)*size*(.78f+.49f*HashE(seed+1));
                float fade=stream*SmoothPlume(t*11)*SmoothPlume((1-t)*1.43f);
                var tex=_steamPatches[seed%6]??=VapourPatch(seed%6);
                Renderer.Draw(tex,x+(px-radius)*z,y+(py-1.44f*radius)*z,radius*2*z,radius*2.88f*z,
                    Min(1,.71f*idle*fade*_waves.Steam));
            }
        }
        Vent(-199,144,1,.99f,5.35f,.18f);
        Vent(154,214,2,1.18f,6.8f,3.98f);
        Vent(-53,84,3,.65f,4.8f,2.2f);
        Vent(250,316,4,.93f,6.25f,2.6f);
        Vent(-332,322,5,1.15f,7.32f,5.5f);
        Vent(97,84,6,.77f,5.3f,4.03f);
        Vent(-120,210,7,.52f,4.3f,1.83f);
        Vent(64,264,8,.81f,6.21f,1.94f);
    }

    private sealed partial class LavaChunk
    {
        internal void Disperse(Ra2Game g,float x,float y,float z)
        {
            if(!Luminous)return;
            for(int k=0;k<_spill.Length;k++){
                float w=_spill[k]/256;
                if(w<.017f)continue;
                float u=x+((k&7)*16+8)*z,v=y+((k>>3)*16+8)*z;
                g._heatGrid.Add(u+g._ashWindX*5*z,v-24*z,32*z,49*z,.50f*w);
            }
        }
    }
    private void RefractMelt()
    {
        if(!HasRanges || !GraphicsQuality.Active.VolcanicRefraction || _waves.Refraction<=0)return;
        _heatGrid.Begin(Width,Height);
        float z=Zoom;
        foreach(var (site,gap) in _nearRanges)
        {
            if(site<12 || gap>0 || _ranges[site] is not {} art)continue;
            var (sx,sy)=RangeOrigin(site);
            for(int j=0;j<art.Vents.Length;j++){
                var v=art.Vents[j];
                float pressure=site==_eventSite?_sequence.Power(j,_age):0;
                float scale=z*Sqrt(v.R/114f);
                _heatGrid.Add(sx+v.X*z,sy+(.5f*v.Y-.8660254f*v.H)*z-36*scale,
                    164*scale,124*scale,(.92f+.4f*Breath(site)+.45f*pressure)*(1-ColdCap(site)));
            }
        }
        var (x,y)=TileToScreen(0,0);
        foreach(var p in _lavaChunks){
            var chunk=p.Value;
            if(p.Key.Site<12 || !chunk.Luminous || chunk.Dirty)continue;
            float left=x+(chunk.X*128+30)*z,top=y+(chunk.Y*128+15)*z;
            if(left+160*z<0 || left-32*z>Width || top+180*z<0 || top-75*z>Height)continue;
            chunk.Disperse(this,left,top,z);
        }
        _heatGrid.Draw(Renderer,Width,Height,x,y,z,_elapsed,_waves.Refraction);
    }
}

internal sealed class VolcanicHeatGrid : IDisposable
{
    Texture? _air;
    static float Square(float v)=>v*v;
    public void Dispose()
    {
        _air?.Dispose();_air=null;
        _cols=_rows=0;
        _thermal=_uvAir=_posAir=[];
        _colorAir=[];
        _idxAir=[];
    }
    // A low resolution temperature field drives UVs on a screen-space D3D mesh.
    // Only draw triangles touching hot air. The HUD never enters this texture.
    private const int AirStep=9;
    private int _cols,_rows,_heatLeft,_heatTop,_heatRight,_heatBottom;
    private float[] _thermal=[],_posAir=[],_uvAir=[];
    private int[] _idxAir=[];
    private uint[] _colorAir=[];
    internal void Add(float px,float py,float rx,float ry,float gain)
    {
        if(gain<.001f)return;
        int x0=Math.Max(1,(int)Floor((px-rx)/AirStep)),x1=Math.Min(_cols-2,(int)((px+rx)/AirStep));
        int y0=Math.Max(1,(int)Floor((py-ry)/AirStep)),y1=Math.Min(_rows-2,(int)((py+ry)/AirStep));
        if(x1<x0 || y1<y0)return;
        _heatLeft=Math.Min(_heatLeft,x0-1); _heatTop=Math.Min(_heatTop,y0-1);
        _heatRight=Math.Max(_heatRight,x1+1); _heatBottom=Math.Max(_heatBottom,y1+1);
        for(int j=y0;j<=y1;j++){
            float e=1-Square((j*AirStep-py)/ry);
            for(int i=x0;i<=x1;i++){
                float a=Max(0,e-Square((i*AirStep-px)/rx));
                _thermal[i+j*_cols]+=gain*a*a;
            }
        }
    }
    internal void Begin(int Width,int Height)
    {
        int nx=Width/AirStep+2,ny=Height/AirStep+2,n=nx*ny;
        if(_cols!=nx||_rows!=ny){
            _cols=nx;_rows=ny;_thermal=new float[n];_posAir=new float[n*2];_uvAir=new float[n*2];
            _idxAir=new int[n*6];_colorAir=new uint[n];
            _air?.Dispose();_air=null;
            for(int k=0;k<n;k++){_posAir[2*k]=k%nx*AirStep;_posAir[2*k+1]=k/nx*AirStep;}
        }
        Array.Clear(_thermal);
        _heatLeft=nx;_heatTop=ny;_heatRight=_heatBottom=-1;
    }

    internal void Draw(SpriteRenderer Renderer,int Width,int Height,float x,float y,float z,float time,float gain)
    {
        if(_heatRight<0)return;
        int count=0;
        int nx=_cols;
        for(int j=_heatTop;j<=_heatBottom;j++)
        for(int i=_heatLeft;i<=_heatRight;i++){
            int k=i+j*nx;
            float tx=i*AirStep,ty=j*AirStep;
            float a=Min(1,_thermal[k]);
            float xoff=0,yoff=0;
            if(a>.005f){
                float u=(tx-x)/z,v=(ty-y)/z+time*46;
                float phase=.103f*v+.061f*u+1.6f*Sin(u*.079f-v*.034f+time*1.5f);
                float power=a*Min(z,2.1f)*gain;
                xoff=power*(Sin(phase)+.49f*Cos(.146f*v-.135f*u-1.5f*time));
                yoff=.67f*power*Cos(phase*1.35f+u*.06f-time);
            }
            _uvAir[2*k]=(tx+xoff)/Width;_uvAir[2*k+1]=1-(ty+yoff)/Height;
            _colorAir[k]=0xffffffu|((uint)(209*Min(1,a*3))<<24);
            if(i==_heatLeft||j==_heatTop||a+_thermal[k-1]+_thermal[k-nx]+_thermal[k-1-nx]<.01f)continue;
            _idxAir[count++]=k-1-nx;_idxAir[count++]=k-nx;_idxAir[count++]=k;
            _idxAir[count++]=k-1-nx;_idxAir[count++]=k;_idxAir[count++]=k-1;
        }
        if(count==0)return;
        if(_air==null)_air=Texture.CaptureScreen(Width,Height);else _air.RecaptureScreen();
        Renderer.DrawColoredMesh(_posAir,_colorAir,_idxAir,count,_air,_uvAir);
    }
}
#endif
