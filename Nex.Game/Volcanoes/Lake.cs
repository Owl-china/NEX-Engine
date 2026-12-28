#if NEX_BETA
using System;
using System.IO;
using System.Runtime.InteropServices;
using Nex.Engine;
using static System.MathF;
namespace Nex.App;
public sealed partial class Ra2Game
{
    // A biome changes the bedrock, not the geometry of a given vent shape.
    // Share read-only masks. Never share the animated surface, timer or glow.
    private readonly MoltenLake.Geometry?[] _lakeShapes=new MoltenLake.Geometry?[4];
    private readonly MoltenLake?[] _lakes=new MoltenLake?[LabRanges.Count];
    private readonly float[] _lakeHeatUntil=new float[LabRanges.Count];
    private float LakeHeat(int site)=>_eventSite==site
        ? SmoothPlume(1+_age/Warning)
        : Max(.83f*Unrest(site),SmoothPlume((_lakeHeatUntil[site]-_world.SurfaceClock)/18f));
    private MoltenLake LakeAt(int site)
    {
        int shape=site%4;
        return _lakes[site]??=new MoltenLake(
            _lakeShapes[shape]??=new MoltenLake.Geometry(shape,_ranges[site]!.Vents.Length,
                _waves.Shapes[shape].SmokeSpread),_waves.CrustShare);
    }
    internal sealed class MoltenLake
    {
        internal readonly record struct Sample(short X,short Y,ushort Vent,ushort Weight);
        internal readonly record struct Rivulet(short X,short Y,float Side,float Run,float Contact);
        internal readonly record struct PixelSite(Sample Location,int Offset,uint Sources);
        internal sealed class Geometry
        {
            internal readonly int Shape,X,Y,W,H,U,V,Width,Height;
            internal readonly PixelSite[] Raster;
            internal readonly int Coverage;
            internal readonly (float X,float Y,float R,int Vent)[] Sources=new (float,float,float,int)[17];
            // Authored points arrive column by column. Keep the original order for
            // launch sampling, then bin the shading work by row for contiguous writes.
            private PixelSite[] Arrange(Sample[] points)
            {
                var rows=new int[H/2+1];
                foreach(ref readonly var q in points.AsSpan())rows[q.Y-Y+1]++;
                for(int i=1;i<rows.Length;i++)rows[i]+=rows[i-1];
                var raster=new PixelSite[points.Length];
                foreach(ref readonly var q in points.AsSpan()){
                    uint mask=0;
                    for(int i=0;i<Sources.Length;i++){
                        ref readonly var p=ref Sources[i];
                        if(p.Vent==q.Vent && Abs(q.X-p.X)<=p.R*1.38f && Abs(2*q.Y-2*p.Y)<=p.R*1.45f)
                            mask|=1u<<i;
                    }
                    int offset=2*(q.Y-Y)*W+2*(q.X-X);
                    raster[rows[q.Y-Y]++]=new(q,offset,mask);
                }
                return raster;
            }
            internal readonly Rivulet[] Rills;
            internal readonly Sample[][] Mouths,SmokeRoots;
            // Snap a staggered row of source positions to opaque points on
            // the actual back half of the lake. Cache once per shared shape.
            private static Sample[] Roots(Sample[] lake,float coverage)
            {
                if(coverage<=0)return [];
                float left=float.MaxValue,right=float.MinValue,back=left,front=right;
                foreach(ref readonly var p in lake.AsSpan()){
                    left=Min(left,p.X);right=Max(right,p.X);back=Min(back,p.Y);front=Max(front,p.Y);
                }
                var roots=new Sample[7];
                for(int j=0;j<roots.Length;j++){
                    float t=j/(roots.Length-1f);
                    float x=float.Lerp(left,right,.5f+(t-.5f)*coverage);
                    float y=float.Lerp(back,front,.29f+.11f*HashE(73*j+57));
                    float best=float.MaxValue;
                    foreach(ref readonly var p in lake.AsSpan()){
                        float d=SquareE(p.X-x)+SquareE(p.Y-y);
                        if(d<best){best=d;roots[j]=p;}
                    }
                }
                return roots;
            }
            internal Geometry(int shape,int mouths,float smokeSpread=0)
            {
                Shape=shape;
                using var r=new BinaryReader(File.OpenRead(VPath($"{12+shape}.pool")));
                X=r.ReadInt32();Y=r.ReadInt32();W=r.ReadInt32();H=r.ReadInt32();
                var points=new Sample[(r.BaseStream.Length-16)/8];
                r.BaseStream.ReadExactly(MemoryMarshal.AsBytes(points.AsSpan()));
                Mouths=new Sample[mouths][];SmokeRoots=new Sample[mouths][];
                for(int i=0;i<mouths;i++){
                    Mouths[i]=Array.FindAll(points,p=>p.Vent==i && p.Weight>=224);
                    if(Mouths[i].Length==0)throw new InvalidDataException($"Empty lava vent {shape}/{i}");
                    SmokeRoots[i]=Roots(Mouths[i],smokeSpread);
                }
                for(int i=0;i<Sources.Length;i++){
                    var region=mouths==1?points:Mouths[i%mouths];
                    var q=region[(int)(HashE(i*73+18)*region.Length)];
                    Sources[i]=(q.X,q.Y,6+HashE(i*76+4)*13,q.Vent);
                }
                Raster=Arrange(points);
                foreach(ref readonly var q in points.AsSpan())Coverage+=4*q.Weight;
                using var river=new BinaryReader(File.OpenRead(VPath($"{12+shape}.vein")));
                U=river.ReadInt32();V=river.ReadInt32();Width=river.ReadInt32();Height=river.ReadInt32();
                Rills=new Rivulet[(river.BaseStream.Length-16)/16];
                river.BaseStream.ReadExactly(MemoryMarshal.AsBytes(Rills.AsSpan()));
            }
        }
        private readonly Geometry _layout;
        private readonly Rivulet[] _rills;
        private readonly int _u,_v,_width,_height;
        private readonly byte[] _channel;
        private Texture? _thread;
        private readonly (float Bend,float Roll,float Drift)[] _columns;
        private readonly (float Deform,float Split)[] _wavesAt;
        private readonly int[][] _buckets;
        private readonly Action<int> _shade;
        private float _clock,_beat;
        private readonly int _x,_y,_w,_h;
        private readonly byte[] _data;
        private Texture? _tex;
        private readonly (float X,float Y,float R,int Vent)[] _sources;
        private float _updated=-2;
        private bool _active;
        private float _surfaceOffset;
        private readonly int _shape;
        private readonly float _crustShare;
        private float _currentCrust,_seal;
        private readonly (float Heat,float Boil,float Rise)[] _activity;
        // Preserve the original spatial pattern. A weighted percentile controls
        // the fraction of crust without flattening the bright fracture network.
        private readonly int[] _histogram=new int[256];
        internal static int CrustCut(ReadOnlySpan<int> histogram,int coverage,float share)
        {
            int cut=0,area=0;
            while(cut<255 && area+histogram[cut]<coverage*share)area+=histogram[cut++];
            return cut;
        }
        internal static uint Tone(int k,int cut,float seal=0)
        {
            float molten=SmoothPlume((k-cut+8)/20f);
            float dark=.035f+.125f*k/Max(1,cut);
            float hot=.47f+.50f*Math.Clamp((k-cut)/Max(1,255-cut),0,1);
            uint rgb=Channel.Palette[(int)(255*float.Lerp(dark,hot,molten))];
            if(seal>0)
            {
                // Retain a cooled, rough plate even at night. Only the
                // connected seams get red heat, never isolated white motes.
                float basalt=13+Min(1,k/Max(1,cut))*68;
                float r=float.Lerp(basalt,188,molten),g=float.Lerp(basalt*.96f,52,molten);
                float b=float.Lerp(basalt*.96f,18,molten);
                rgb=(uint)float.Lerp(rgb&255,r,seal)|
                    (uint)float.Lerp((rgb>>8)&255,g,seal)<<8|
                    (uint)float.Lerp((rgb>>16)&255,b,seal)<<16;
            }
            return rgb;
        }
        internal static float BaseHeat(float crust,float pore,float body,float crack,byte fine,float wave)
        {
            float hot=SmoothPlume((crust*.55f+pore*.27f+body*.32f-.30f)*2.46f);
            return .092f+.48f*hot+.1f*pore+.68f*crack+.13f*fine/255f+.066f*wave;
        }
        private void Resolve(Span<uint> pixels)
        {
            foreach(var bucket in _buckets){
                for(int k=0;k<bucket.Length;k++)_histogram[k]+=bucket[k];
                Array.Clear(bucket);
            }
            int cut=CrustCut(_histogram,_layout.Coverage,_currentCrust);
            Span<uint> tones=stackalloc uint[256];
            for(int k=0;k<256;k++)tones[k]=Tone(k,cut,_seal);
            foreach(ref readonly var cell in _layout.Raster.AsSpan())
            {
                int k=cell.Offset;
                uint alpha=(uint)cell.Location.Weight<<24;
                if(alpha==0)continue;
                pixels[k]=alpha|tones[(int)pixels[k]];
                pixels[k+1]=alpha|tones[(int)pixels[k+1]];
                k+=_w;
                pixels[k]=alpha|tones[(int)pixels[k]];
                pixels[k+1]=alpha|tones[(int)pixels[k+1]];
            }
            Array.Clear(_histogram);
        }
        internal System.Numerics.Vector3 LaunchPoint(Random random,int mouth,(int X,int Y,int H,int R) vent,float radius,float spread)
        {
            // Pick a covered texel inside the actual crater, then invert its
            // isometric projection at the height of the lava surface.
            var samples=_layout.Mouths[mouth];
            for(int attempt=0;attempt<64;attempt++)
            {
                var p=samples[random.Next(samples.Length)];
                float y=2*(p.Y+.8660254f*vent.H);
                if(SquareE(p.X-vent.X)+SquareE(y-vent.Y)>SquareE(Max(2,spread*vent.R-radius)))continue;
                return new(p.X,y,vent.H);
            }
            return new(vent.X,vent.Y,vent.H);
        }
        internal MoltenLake(Geometry layout,float crustShare)
        {
            _layout=layout;_shape=layout.Shape;_crustShare=crustShare;
            _activity=new (float,float,float)[layout.Mouths.Length];
            _x=layout.X;_y=layout.Y;_w=layout.W;_h=layout.H;
            _u=layout.U;_v=layout.V;_width=layout.Width;_height=layout.Height;
            _sources=layout.Sources;_rills=layout.Rills;
            _columns=new (float,float,float)[_w/2];
            _wavesAt=new (float,float)[_sources.Length];
            int workers=Math.Clamp((layout.Raster.Length+4199)/4200,1,Math.Clamp(Environment.ProcessorCount/2,1,8));
            _buckets=new int[workers][];
            for(int i=0;i<workers;i++)_buckets[i]=new int[256];
            _shade=ShadeRows;
            _data=new byte[_w*_h*4];
            _channel=new byte[_width*_height*4];
        }
        internal float SmokeLift=>_surfaceOffset*.5f;
        internal void Drop(){_tex?.Dispose();_thread?.Dispose();_tex=_thread=null;}
        private static int At(float u,float v)=>(((int)u&255)+((int)v&2047)*256)*4;
        // Workers own disjoint 2x2 texels and independent histograms. The main
        // thread resolves the common palette and performs the only GPU upload.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        private void ShadeRows(int lane)
        {
            var grid=_layout.Raster;
            int from=lane*grid.Length/_buckets.Length,to=(lane+1)*grid.Length/_buckets.Length;
            var bucket=_buckets[lane];
            float t=_clock,beat=_beat;
            var skin=Channel.Skin;var pixels=MemoryMarshal.Cast<byte,uint>(_data.AsSpan());
            foreach(ref readonly var cell in grid.AsSpan(from,to-from))
            {
                var q=cell.Location;
                ref readonly var column=ref _columns[q.X-_x];
                var (pressure,boil,_)=_activity[q.Vent];
                float pulse=boil*beat;
                float x=q.X,y=q.Y*2;
                // A pressure wave pulls adjacent plates apart, briefly exposing a hot seam.
                int a=At(116+x*.89f,2*y-6*t);
                float swirl=skin[a+3]*.083f;
                int b=At(63+1.72f*x+swirl,2.06f*y-9*t+column.Bend);
                float a1=skin[b]/255f,a2=skin[b+3]/255f;
                float h=.45f*Sin(x*.073f+y*.036f+t*2.24f)+.32f*Cos(y*.11f+t*3+swirl*.5f);
                float surge=0,open=0,roll=0;
                if(boil>0)
                {
                    // Intersecting waves advect the existing crack texture with the
                    // rising and collapsing lobes. No painted bubble outlines.
                    roll=Sin(x*.135f+y*.054f+8*t+swirl*.2f)
                        +.68f*Cos(y*.19f-x*.052f-10.7f*t)+column.Roll;
                    h+=boil*.93f*roll;
                }
                for(uint mask=cell.Sources;mask!=0;mask&=mask-1)
                {
                    int i=System.Numerics.BitOperations.TrailingZeroCount(mask);
                    ref readonly var p=ref _sources[i];
                    float dx=x-p.X,dy=y-2*p.Y;
                    float d=(dx*dx+dy*dy)/(p.R*p.R)+.41f*(a2-.42f)+.27f*(a1-.5f);
                    float weight=SmoothPlume(1.18f-d);
                    surge+=weight*_wavesAt[i].Deform*(.46f+.75f*pressure);
                    open+=weight*_wavesAt[i].Split*pressure;
                }
                float lift=surge*(6+swirl*.49f+8*pulse)+3.7f*boil*roll;
                int j=cell.Offset;
                h+=column.Drift;
                for(int sy=0;sy<2;sy++)for(int sx=0;sx<2;sx++)
                {
                    float u=x+.5f*sx+2*h,v=y+sy+lift;
                    int c=At(40+u*2.27f+swirl+h*3,988+v*2.03f+3*h-13*t);
                    int k=At(u*4.73f+109+a2*10,v*4.7f-25*t);
                    float crust=skin[c]/255f,pore=skin[k]/255f,ridge=skin[c+2]/255f;
                    float crack=skin[c+1]/255f;
                    float temp=BaseHeat(crust,pore,a1,crack,skin[k+1],h);
                    temp+=pressure*.065f+open*.48f+surge*(.19f-.2f*ridge);
                    temp+=.16f*crack+boil*(.13f*roll+.19f*open);
                    if(_seal>0)
                    {
                        // Stable UVs in the mountain frame prevent frozen plates
                        // from scrolling and make refocusing deterministic.
                        int rock=At(71+x*.76f+sx*.38f,1300+y*.86f+sy*.86f);
                        int chips=At(83+x*2.73f+sx*1.37f,650+y*2.3f+sy*2.3f);
                        float seam=skin[rock+1]/255f;
                        float plate=(skin[rock]*.16f+skin[rock+2]*.19f+skin[chips]*.20f)/255f;
                        temp=float.Lerp(temp,plate+.40f*seam,_seal);
                    }
                    int tone=(int)Math.Clamp(255*temp,0,255);
                    bucket[tone]+=q.Weight;
                    pixels[j+sy*_w+sx]=(uint)tone;
                }
            }
        }
        private void Paint(float t,float channelHeat,bool showThreads)
        {
            _clock=t;_beat=.72f+.28f*Cos(7.6f*t);
            for(int i=0;i<_columns.Length;i++){
                float x=_x+i;
                _columns[i]=(sinus(x,t),.32f*Sin(x*.28f+14*t),.47f*Sin(t*1.8f+.08f*x)+.18f*_surfaceOffset);
            }
            for(int i=0;i<_sources.Length;i++){
                float phase=t*1.48f*(.63f+(i%5)*.137f)+i*.34f;phase-=Floor(phase);
                _wavesAt[i]=(SmoothPlume(phase*1.45f)*(1-SmoothPlume((phase-.65f)*3.7f)),
                    SmoothPlume(1-Abs(phase-.7f)*6));
            }
            if(_buckets.Length==1)ShadeRows(0);
            else System.Threading.Tasks.Parallel.For(0,_buckets.Length,_shade);
            Resolve(MemoryMarshal.Cast<byte,uint>(_data.AsSpan()));
            if(_tex==null)_tex=Texture.FromGround(_w,_h,_data);
            else _tex.RefreshSurface(_data);
            if(!showThreads)return;
            var skin=Channel.Skin;
            var veins=MemoryMarshal.Cast<byte,uint>(_channel.AsSpan());
            foreach(ref readonly var cell in _rills.AsSpan())
            {
                float r=Abs(cell.Side);
                int f=At(100+cell.Side*24,cell.Run*1.32f-t*51);
                int g=At(133+cell.Side*30,cell.Run*2.43f-t*43);
                float a=skin[f]/255f,b=skin[g]/255f;
                float temp=.24f+.34f*a+.28f*b+.51f*skin[f+1]/255f+.11f*channelHeat-.46f*SmoothPlume(r);
                temp-=.19f*SmoothPlume((.49f-a)*4);
                int fine=At(27+cell.X*2.5f+cell.Side*10,cell.Y*2.23f-t*32+5*a);
                float band=skin[fine]/255f,crack=skin[fine+1]/255f;
                float folded=.34f*band+.37f*crack+.07f*Sin(cell.Y*.3f+cell.Side*3-t*3);
                float edge=SmoothPlume((r-.52f+.2f*(.5f-band))*2.8f);
                temp=.42f*temp+.27f+.15f*a+folded-.41f*edge;
                float alpha=cell.Contact*(.94f+.06f*band);
                var shade=Channel.Palette[(int)(255*Math.Clamp(temp,.03f,.96f))];
                if(_seal>0)
                {
                    // Cover the baked orange threads with the same cooled
                    // material as the lake. Sample in a fixed mountain frame.
                    int stone=At(71+cell.X*.76f,1300+cell.Y*.86f);
                    float baseTone=16+skin[stone]*(27f/255)+skin[stone+2]*(13f/255);
                    shade=(uint)float.Lerp(shade&255,baseTone+skin[stone+1]*(39f/255),_seal)|
                        (uint)float.Lerp(shade>>8&255,baseTone*.89f,_seal)<<8|
                        (uint)float.Lerp(shade>>16&255,baseTone*.85f,_seal)<<16;
                }
                veins[(cell.Y-_v)*_width+cell.X-_u]=shade|((uint)(alpha*251)<<24);
            }
            if(_thread==null)_thread=Texture.FromGround(_width,_height,_channel);
            else _thread.RefreshSurface(_channel);
        }
        internal void Emit(Ra2Game g,int site,float x,float y,float z,float night)
        {
            if(_tex==null || _thread==null)return;
            float intensity=night*(.53f+.075f*g.LakeHeat(site))*(1-.88f*g.ColdCap(site));
            // Add back light only on the moving pool and the small outlet veins.
            g.Renderer.Draw(_tex,x+(_x-.25f)*z,y+(_y-.25f-_surfaceOffset)*z,_w*z*.5f,(_h*.5f+_surfaceOffset)*z,intensity);
            g.Renderer.Draw(_thread,x+_u*z,y+_v*z,_width*z,_height*z,.86f*intensity*g.VeinWeight(site));
        }
        private static float sinus(float x,float t)=>3*Sin(.089f*x+t*.7f);
        internal void Draw(Ra2Game g,int site,float x,float y,float z,float alpha=1)
        {
            bool active=site==g._eventSite;
            float t=g._elapsed+.19f*_shape;
            float warm=active?SmoothPlume(1+g._age/g.Warning)*SmoothPlume((g._waves.Tail+3-g._age)/4):0;
            float churn=active?SmoothPlume(g._age*3)*SmoothPlume((g._waves.Tail+2-g._age)/2.8f):0;
            float cold=g.ColdCap(site),restless=g.Unrest(site);
            float breath=g.Breath(site)*(1-.97f*cold);
            _currentCrust=cold>0?float.Lerp(_crustShare,g._climate.SleepCrust,cold):_crustShare;
            float rise=0,jet=0,peak=0;
            for(int j=0;j<_activity.Length;j++){
                float build=active?g._sequence.Buildup(j,g._age):0;
                float burst=active?g._sequence.Power(j,g._age):0;
                float focus=_activity.Length==1?1:Min(1,.14f+.86f*(build+burst));
                float heat=Min(1,.08f+.18f*breath+warm*.46f*focus+build*.4f+burst*.57f);
                float bubbles=Min(1,churn*.12f*focus+build*.47f+burst*.94f+restless*.48f);
                heat=Min(1,heat+.37f*restless);
                _activity[j]=(heat,bubbles,build);
                rise=Max(rise,build);jet=Max(jet,burst);peak=Max(peak,heat);
            }
            // A common image covers all mouths. Only a shared lake should lift
            // the whole surface. Individual lips use local heat and deformation.
            _surfaceOffset=(breath-.58f)*5.3f;
            if(_activity.Length==1)_surfaceOffset+=2.8f*rise+3.1f*jet;
            if(active)_surfaceOffset+=g._sequence.Profile.Lift*warm*(.76f+.24f*Min(1,rise+jet));
            float veins=Min(1,g.VeinWeight(site)+cold);
            bool sealedLake=cold>=1 && _seal>=1;
            if(_tex==null || !sealedLake && (g._elapsed-_updated>=(active?.025f:.08f) || _active!=active))
            {
                _seal=cold;
                Paint(t,peak,veins>0||_thread==null);_updated=g._elapsed;_active=active;
            }
            // The perennial threads yield to the moving front's own texture.
            if(veins>0)g.Renderer.Draw(_thread!,x+_u*z,y+_v*z,_width*z,_height*z,.96f*alpha*veins);
            g.Renderer.Draw(_tex!,x+(_x-.25f)*z,y+(_y-.25f-_surfaceOffset)*z,_w*z*.5f,(_h*.5f+_surfaceOffset)*z,.98f*alpha);
            if(!active || peak<.01f)return;
            float fade=SmoothPlume((g._waves.End-3-g._age)/3.5f);
            if(_activity.Length>1){
                var vents=g._ranges[site]!.Vents;
                for(int j=0;j<_activity.Length;j++){
                    var vent=vents[j];
                    float signal=_activity[j].Rise;
                    if(signal<=0)continue;
                    float sx=x+vent.X*z,sy=y+(vent.Y*.5f-vent.H*.8660254f)*z;
                    g.Renderer.FillGlow(sx,sy,vent.R*z*1.53f,vent.R*z*.76f,1,.32f,.04f,.53f*signal);
                    g.DustPuff(sx,sy-12*z,vent.R*.78f*z,t*.76f,.32f*signal,31+j,8);
                }
            }
            for(int i=0;i<_sources.Length;i++)
            {
                var v=_sources[i];float f=t*1.48f*(.63f+(i%5)*.137f)+i*.34f;f-=Floor(f);
                if(f<.65f)continue;
                f=(f-.65f)/.35f;
                var (p,boil,_)=_activity[v.Vent];p*=fade;
                float px=x+v.X*z,py=y+(v.Y-(g._sequence.Profile.Lift>0?SmokeLift:0))*z;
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
        var vents=_ranges[site]!.Vents;
        for(int j=0;j<vents.Length;j++)
        {
            var vent=vents[j];
            float cue=vents.Length==1?p:p*Min(1,.06f+1.5f*_sequence.Buildup(j,_age));
            float cx=x+vent.X*z,cy=y+(.5f*vent.Y-.8660254f*vent.H)*z;
            float r=z*vent.R;
            Renderer.FillGlow(cx,cy,r*1.45f,r*.78f,1,.16f,.01f,cue*(.22f+.065f*Cos(t*6)));
            DustPuff(cx,cy-20*z,56*z,t*.41f,.34f*cue,9,15);
        }
    }
}
#endif
