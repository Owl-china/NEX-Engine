#if NEX_BETA
using System;
using System.IO;
using System.Runtime.InteropServices;
using Nex.Engine;
using static System.MathF;
namespace Nex.App;
public sealed partial class Ra2Game
{
    // Keep this material trial separate from the same mesh in the other biomes.
    private const int BrightVent=12;
    private readonly MoltenLake?[] _lakes=new MoltenLake?[5];
    private float _lakeHeatUntil;
    private float LakeHeat=>_eventSite==BrightVent
        ? SmoothPlume(1+_age/Warning)
        : SmoothPlume((_lakeHeatUntil-_world.SurfaceClock)/18f);
    private MoltenLake LakeAt(int site)=>_lakes[site==BrightVent?4:site%4]??=new MoltenLake(site%4,site==BrightVent);
    private sealed class MoltenLake
    {
        private readonly record struct Sample(short X,short Y,ushort Vent,ushort Weight);
        private readonly record struct Rivulet(short X,short Y,float Side,float Run,float Contact);
        private readonly Rivulet[] _rills;
        private readonly int _u,_v,_width,_height;
        private readonly byte[] _channel;
        private Texture? _thread;
        private readonly Sample[] _points;
        private readonly int _x,_y,_w,_h;
        private readonly byte[] _data;
        private Texture? _tex;
        private readonly (float X,float Y,float R,int Vent)[] _sources=new (float,float,float,int)[17];
        private float _updated=-2;
        private bool _active;
        private readonly int _shape;
        private readonly bool _bright;
        // Preserve the original spatial pattern. A weighted percentile controls
        // the fraction of crust without flattening the bright fracture network.
        private readonly int[] _histogram=new int[256];
        private int _coverage;
        private uint Material(float heat,int alpha)
        {
            int k=(int)Math.Clamp(255*heat,0,255);
            if(!_bright)return Channel.Palette[k]|((uint)alpha<<24);
            _histogram[k]+=alpha;_coverage+=alpha;
            return (uint)k|((uint)alpha<<24);
        }
        private void Resolve(Span<uint> pixels)
        {
            if(!_bright)return;
            int cut=0,area=0;
            while(cut<255 && area+_histogram[cut]<_coverage*.30f)area+=_histogram[cut++];
            Span<uint> tones=stackalloc uint[256];
            for(int k=0;k<256;k++)
            {
                float molten=SmoothPlume((k-cut+8)/20f);
                float dark=.035f+.125f*k/Max(1,cut);
                float hot=.47f+.50f*Math.Clamp((k-cut)/Max(1,255-cut),0,1);
                tones[k]=Channel.Palette[(int)(255*float.Lerp(dark,hot,molten))];
            }
            for(int i=0;i<pixels.Length;i++)
            {
                uint pixel=pixels[i];
                if(pixel>>24!=0)pixels[i]=(pixel&0xff000000u)|tones[(int)(pixel&255)];
            }
            Array.Clear(_histogram);_coverage=0;
        }
        internal System.Numerics.Vector3 LaunchPoint(Random random,(int X,int Y,int H,int R) vent,float radius)
        {
            // Pick a covered texel inside the actual crater, then invert its
            // isometric projection at the height of the lava surface.
            for(int attempt=0;attempt<64;attempt++)
            {
                var p=_points[random.Next(_points.Length)];
                if(p.Weight<224)continue;
                float y=2*(p.Y+.8660254f*vent.H);
                if(SquareE(p.X-vent.X)+SquareE(y-vent.Y)>SquareE(.83f*vent.R-radius))continue;
                return new(p.X,y,vent.H);
            }
            return new(vent.X,vent.Y,vent.H);
        }
        internal MoltenLake(int shape,bool bright)
        {
            _bright=bright;
            _shape=shape;
            using var r=new BinaryReader(File.OpenRead(VPath($"{12+shape}.pool")));
            _x=r.ReadInt32();_y=r.ReadInt32();_w=r.ReadInt32();_h=r.ReadInt32();
            _points=new Sample[(r.BaseStream.Length-16)/8];
            r.BaseStream.ReadExactly(MemoryMarshal.AsBytes(_points.AsSpan()));
            _data=new byte[_w*_h*4];
            using var river=new BinaryReader(File.OpenRead(VPath($"{12+shape}.vein")));
            _u=river.ReadInt32();_v=river.ReadInt32();_width=river.ReadInt32();_height=river.ReadInt32();
            _rills=new Rivulet[(river.BaseStream.Length-16)/16];
            river.BaseStream.ReadExactly(MemoryMarshal.AsBytes(_rills.AsSpan()));
            _channel=new byte[_width*_height*4];
            for(int i=0;i<_sources.Length;i++)
            {
                var q=_points[(int)(HashE(i*73+18)*_points.Length)];
                _sources[i]=(q.X,q.Y,6+HashE(i*76+4)*13,q.Vent);
            }
        }
        internal void Drop(){_tex?.Dispose();_thread?.Dispose();_tex=_thread=null;}
        private static int At(float u,float v)=>(((int)u&255)+((int)v&2047)*256)*4;
        private void Paint(float t,float pressure,float boil)
        {
            float pulse=boil*(.72f+.28f*Cos(7.6f*t));
            var skin=Channel.Skin;var pixels=MemoryMarshal.Cast<byte,uint>(_data.AsSpan());
            foreach(ref readonly var q in _points.AsSpan())
            {
                float x=q.X,y=q.Y*2;
                // A pressure wave pulls adjacent plates apart, briefly exposing a hot seam.
                int a=At(116+x*.89f,2*y-6*t);
                float swirl=skin[a+3]*.083f;
                int b=At(63+1.72f*x+swirl,2.06f*y-9*t+sinus(x,t));
                float a1=skin[b]/255f,a2=skin[b+3]/255f;
                float h=.45f*Sin(x*.073f+y*.036f+t*2.24f)+.32f*Cos(y*.11f+t*3+swirl*.5f);
                float surge=0,open=0,roll=0;
                if(boil>0)
                {
                    // Intersecting waves advect the existing crack texture with the
                    // rising and collapsing lobes. No painted bubble outlines.
                    roll=Sin(x*.135f+y*.054f+8*t+swirl*.2f)
                        +.68f*Cos(y*.19f-x*.052f-10.7f*t)+.32f*Sin(x*.28f+14*t);
                    h+=boil*.93f*roll;
                }
                for(int i=0;i<_sources.Length;i++)
                {
                    var p=_sources[i];if(p.Vent!=q.Vent)continue;
                    float dx=x-p.X,dy=y-2*p.Y;
                    if(Abs(dx)>p.R*1.38f || Abs(dy)>p.R*1.45f)continue;
                    float phase=t*(_bright?1.48f:1)*(.63f+(i%5)*.137f)+i*.34f;phase-=Floor(phase);
                    float d=(dx*dx+dy*dy)/(p.R*p.R)+.41f*(a2-.42f)+.27f*(a1-.5f);
                    float weight=SmoothPlume(1.18f-d);
                    float deform=SmoothPlume(phase*1.45f)*(1-SmoothPlume((phase-.65f)*3.7f));
                    surge+=weight*deform*(.46f+.75f*pressure);
                    open+=weight*SmoothPlume(1-Abs(phase-.7f)*6)*pressure;
                }
                float lift=surge*(6+swirl*.49f+8*pulse)+3.7f*boil*roll;
                int j=2*(q.Y-_y)*_w+2*(q.X-_x);
                for(int sy=0;sy<2;sy++)for(int sx=0;sx<2;sx++)
                {
                    float u=x+.5f*sx+2*h,v=y+sy+lift;
                    int c=At(40+u*2.27f+swirl+h*3,988+v*2.03f+3*h-13*t);
                    int k=At(u*4.73f+109+a2*10,v*4.7f-25*t);
                    float crust=skin[c]/255f,pore=skin[k]/255f,ridge=skin[c+2]/255f;
                    float crack=skin[c+1]/255f,hot=SmoothPlume((crust*.55f+pore*.27f+a1*.32f-.30f)*2.46f);
                    float temp=.092f+.48f*hot+.1f*pore+.68f*crack+.13f*skin[k+1]/255f+.066f*h;
                    temp+=pressure*.065f+open*.48f+surge*(.19f-.2f*ridge);
                    if(_bright)temp+=.16f*crack+boil*(.13f*roll+.19f*open);
                    pixels[j+sy*_w+sx]=Material(temp,q.Weight);
                }
            }
            Resolve(pixels);
            if(_tex==null)_tex=Texture.FromGround(_w,_h,_data);
            else _tex.RefreshSurface(_data);
            var veins=MemoryMarshal.Cast<byte,uint>(_channel.AsSpan());
            foreach(ref readonly var cell in _rills.AsSpan())
            {
                float r=Abs(cell.Side);
                int f=At(100+cell.Side*24,cell.Run*1.32f-t*51);
                int g=At(133+cell.Side*30,cell.Run*2.43f-t*43);
                float a=skin[f]/255f,b=skin[g]/255f;
                float temp=.24f+.34f*a+.28f*b+.51f*skin[f+1]/255f+.11f*pressure-.46f*SmoothPlume(r);
                temp-=.19f*SmoothPlume((.49f-a)*4);
                veins[(cell.Y-_v)*_width+cell.X-_u]=Material(temp,(int)(cell.Contact*251));
            }
            Resolve(veins);
            if(_thread==null)_thread=Texture.FromGround(_width,_height,_channel);
            else _thread.RefreshSurface(_channel);
        }
        internal void Emit(Ra2Game g,float x,float y,float z,float night)
        {
            if(!_bright || _tex==null || _thread==null)return;
            float intensity=night*(.53f+.075f*g.LakeHeat);
            // Add back light only on the moving pool and the small outlet veins.
            g.Renderer.Draw(_tex,x+(_x-.25f)*z,y+(_y-.25f)*z,_w*z*.5f,_h*z*.5f,intensity);
            g.Renderer.Draw(_thread,x+_u*z,y+_v*z,_width*z,_height*z,.86f*intensity*g.VeinWeight(BrightVent));
        }
        private static float sinus(float x,float t)=>3*Sin(.089f*x+t*.7f);
        internal void Draw(Ra2Game g,int site,float x,float y,float z,float alpha=1)
        {
            bool active=site==g._eventSite;
            float t=g._elapsed+.19f*_shape;
            float p=active?SmoothPlume(1+g._age/Warning)*SmoothPlume((9-g._age)/4):0;
            float boil=_bright && active?SmoothPlume(g._age*3)*SmoothPlume((10-g._age)/2.8f):0;
            if(_tex==null || g._elapsed-_updated>=(active?.025f:.08f) || _active!=active)
            {
                Paint(t,p,boil);_updated=g._elapsed;_active=active;
            }
            // The perennial threads yield to the moving front's own texture.
            float veins=_bright?g.VeinWeight(site):1;
            g.Renderer.Draw(_thread!,x+_u*z,y+_v*z,_width*z,_height*z,.96f*alpha*veins);
            g.Renderer.Draw(_tex!,x+(_x-.25f)*z,y+(_y-.25f)*z,_w*z*.5f,_h*z*.5f,.98f*alpha);
            if(!active || p<.01f)return;
            for(int i=0;i<_sources.Length;i++)
            {
                var v=_sources[i];float f=t*(_bright?1.48f:1)*(.63f+(i%5)*.137f)+i*.34f;f-=Floor(f);
                if(f<.65f)continue;
                f=(f-.65f)/.35f;
                float px=x+v.X*z,py=y+v.Y*z;
                g.Renderer.FillGlow(px,py,1.42f*v.R*z,v.R*z,1,.30f,.035f,p*.66f*(1-f));
                for(int k=0;k<(boil>.1f?14:8);k++)
                {
                    float a=HashE(k+13*i+11),u=f*(1.14f+a*.79f);if(u>=1)continue;
                    float dx=(HashE(k+31*i)-.5f)*v.R*(2.5f+1.8f*boil);
                    float h=(.36f+1.83f*HashE(41*i+k))*v.R*p*(1+1.6f*boil);
                    float bx=px+z*dx*u,by=py-z*4*u*(1-u)*h;
                    float r=z*(.72f+1.37f*a)*p;
                    g.Renderer.DrawLine(bx,by,bx-z*dx*.09f,by+z*(1-2*u)*h*.31f,r,1,.24f+.48f*a,.03f,1-u*u);
                    g.Renderer.FillGlow(bx,by,3*r,2.2f*r,1,.27f,.014f,.48f*(1-u));
                }
            }
        }
    }
    private void Precursor(int site,float x,float y,float z)
    {
        float t=Warning+_age,p=SmoothPlume(t/Warning);
        foreach(var vent in _ranges[site]!.Vents)
        {
            float cx=x+vent.X*z,cy=y+(.5f*vent.Y-.8660254f*vent.H)*z;
            float r=z*vent.R;
            Renderer.FillGlow(cx,cy,r*1.45f,r*.78f,1,.16f,.01f,p*(.22f+.065f*Cos(t*6)));
            DustPuff(cx,cy-20*z,56*z,t*.41f,.34f*p,9,15);
        }
    }
}
#endif
