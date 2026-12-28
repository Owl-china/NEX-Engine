#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Nex.Core;
using Nex.Engine;
using static System.MathF;
using V=System.Numerics.Vector2;

namespace Nex.App;
public sealed partial class Ra2Game
{
    // A pulse emits a finite packet of ash. Each band remembers the integral of the
    // wind when it left the mouth. Turning the wind never teleports a drifting cloud.
    private sealed class AshCloud
    {
        internal const int Bands=16;
        internal readonly V[] Offset=new V[Bands];
        internal readonly int[] Outlet=new int[Bands];
        internal MoltenLake.Sample[][] Roots=[];
        internal float SmokeSize;
        internal int Site,Seed,Emitted,Count,Puffs;
        internal float Time,Feed,Span,Force;
        internal bool Mirror;
        internal V Advection;
        internal WaveTrain Settings=null!;
        internal void Advance(float dt,V wind)
        {
            float next=Time+dt;
            while(Emitted<Bands){
                float release=Span*Emitted/Bands;
                if(release>Feed || release>next)break;
                Offset[Emitted++]=Advection+wind*Max(0,release-Time);
            }
            Advection+=wind*dt;Time=next;
        }
    }
    private readonly List<AshCloud> _ashClouds=new(20);
    private readonly Stack<AshCloud> _ashPool=new(20);
    private Texture? _ashSheet;
    private readonly record struct AshScatter(int Page,float X,float Y,float W,float H,float Skew,float Curl,float Intensity,bool Mirror);
    private readonly AshScatter[] _litAsh=new AshScatter[32];
    private int _litCount;
    private readonly record struct AshSeed(float A,float B,float C,float D,float E,float F,float G,float H,float J,float K);
    private AshSeed[] _ashSamples=[];
    private readonly System.Numerics.Vector4[] _ashBands=new System.Numerics.Vector4[32];
    private void PrepareAsh()
    {
        // Independent material samples, never the simulation's random stream.
        var rng=new Random(62377);
        float R()=>rng.NextSingle();
        _ashSamples=new AshSeed[8192];
        for(int i=0;i<_ashSamples.Length;i++)_ashSamples[i]=new(R(),R(),R(),R(),R(),R(),R(),R(),R(),R());
        _ashSheet??=OpenAshSheet(GraphicsQuality.Active);
    }
    internal static Texture? OpenAshSheet(GraphicsQuality quality)
    {
        if(!quality.VolcanicAshDetail)return null;
        var path=VPath("ash-plume.raw");
        try{
            if(File.Exists(path) && quality.UseVolcanicSheet(new FileInfo(path).Length))
                return Texture.FromGround(768,768,File.ReadAllBytes(path));
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException) { /* Base smoke is still available. */ }
        return null;
    }
    private void EmitAsh(Volcano vent,int index,WaveTrain.Venting pulse)
    {
        var s=_waves;
        if(s.Column<=0 && s.Veil<=0 && (s.Fallout<=0 || s.Grains==0))return;
        var c=_ashPool.TryPop(out var old)?old:new AshCloud();
        c.Site=vent.Id;
        c.Roots=_lakeShapes[vent.Id%4]?.SmokeRoots??[];
        c.SmokeSize=s.Shapes[vent.Id%4].SmokeSize;
        c.Seed=(vent.Id*139+vent.Cycles*2437+index*887)&8191;
        c.Force=pulse.Intensity;
        c.Mirror=UseSun && Sin(LightingPhase*Tau)<0;
        c.Span=c.Feed=_sequence.AshDuration(index,pulse.Span*1.16f+1.27f);
        // Capture the vent once per release band. Changing site, cycle or
        // weather later must not relocate an existing plume.
        for(int b=0;b<AshCloud.Bands;b++)
            c.Outlet[b]=_sequence.AshOutlet(index,b,c.Span*b/AshCloud.Bands);
        c.Settings=s;c.Time=0;c.Emitted=0;c.Advection=default;
        var profile=GraphicsQuality.Active;
        c.Count=profile.WeatherCount((int)(s.Grains*Min(1,.25f+pulse.Intensity*.75f)));
        c.Puffs=16+profile.ParticleCount(20);
        _ashClouds.Add(c);
    }
    private void StepAshClouds(float dt)
    {
        for(int i=_ashClouds.Count-1;i>=0;i--){
            var c=_ashClouds[i];
            c.Advance(dt,new V(_ashWindX,-.5f*_ashWindY)*c.Settings.AshWind*(1+_airState.Wind));
            if(c.Time>c.Feed+c.Settings.Suspension){
                _ashClouds.RemoveAt(i);_ashPool.Push(c);
            }
        }
    }
    private void AshBillow(int page,float x,float y,float rx,float ry,float skew,float curl,
        uint top,uint bottom,bool mirror)
    {
        DrawBillow(Renderer,_ashSheet,page,x,y,rx,ry,skew,curl,top,bottom,mirror);
    }
    internal static void DrawBillow(SpriteRenderer renderer,Texture? atlas,int page,float x,float y,float rx,float ry,
        float skew,float curl,uint top,uint bottom,bool mirror)
    {
        float u=(page&3)*.25f+.0007f,v=(page>>2)*.25f+.0007f,u1=u+.2486f,v1=v+.2486f;
        if(mirror)(u,u1)=(u1,u);
        renderer.DrawGradientQuad(atlas,u,v,u1,v1,
            new(x-rx+skew,y-ry-curl),new(x+rx+skew,y-ry+curl),
            new(x+rx-skew,y+ry+curl),new(x-rx-skew,y+ry-curl),top,bottom);
    }
    private void DrawAshLight(float night)
    {
        // Reuse the same projected billows. The lower edge faces the hot vent.
        for(int i=0;i<_litCount;i++){
            ref readonly var q=ref _litAsh[i];
            float k=night*q.Intensity;
            AshBillow(q.Page,q.X,q.Y,q.W,q.H,q.Skew,q.Curl,
                SpriteRenderer.Tint(.82f,.14f,.015f,k*.053f),
                SpriteRenderer.Tint(1,.25f,.035f,k),q.Mirror);
        }
    }
    private void DrawAshClouds()
    {
        _litCount=0;
        if(_ashClouds.Count==0)return;
        float z=Zoom;
        float night=Math.Clamp((1-_lightField.Ambient.G)*1.9f,0,1);
        bool lit=night>.02f && GraphicsQuality.Active.VolcanicScatter;
        Span<float> pressure=stackalloc float[_active?.Vents.Count??0];
        for(int i=0;i<pressure.Length;i++)pressure[i]=_sequence.Power(i,_age);
        Span<float> gust=stackalloc float[AshCloud.Bands];
        Span<V> air=stackalloc V[AshCloud.Bands];
        Span<float> ageInBand=stackalloc float[AshCloud.Bands];
        bool Off(float x,float y,float w,float h)=>x+w<0 || x-w>Width || y+h<0 || y-h>Height;
        for(int pass=0;pass<2;pass++){
            foreach(var c in _ashClouds){
                var (x,y)=RangeOrigin(c.Site);
                var art=_ranges[c.Site]!;
                var vents=art.Vents;
                var cfg=c.Settings;
                float t=c.Time,power=c.Force,life=cfg.Suspension;
                float reach=1500+Max(t*cfg.AshWind,c.Advection.Length())*1.4f;
                if(Off(x,y,reach*z,(reach+500)*z) || vents.Length==0 || c.Emitted==0)continue;
                for(int i=0;i<c.Emitted;i++){
                    ageInBand[i]=t-c.Span*i/AshCloud.Bands;
                    air[i]=c.Advection-c.Offset[i];
                    if(pass==1)gust[i]=20*Sin(3.4f*ageInBand[i]+i);
                }
                if(pass==0){
                    // Rising turrets. Larger eddies roll out at the head while the
                    // younger, denser core still connects it to the lip of the vent.
                    for(int i=0;i<c.Puffs && cfg.Column>0;i++){
                        int band=i&15;if(band>=c.Emitted)continue;
                        int key=(c.Seed+53*i)&8191;
                        ref readonly var r=ref _ashSamples[key];
                        float age=ageInBand[band];
                        float p=age/(life*(.50f+.32f*r.J));
                        if(p>=1 || age<=0)continue;
                        var vent=vents[c.Outlet[band]];
                        bool spire=i%5==0;
                        float swell=SmoothPlume(age*.34f);
                        float side=(i%2==0?1:-1)*(.15f+.85f*r.C);
                        var (sn,cs)=SinCos(6.28f*r.E+age*(.56f+r.D*.31f));
                        float d=(.70f+.65f*r.A)*(.29f+.71f*SmoothPlume(age/3.2f));
                        V drift=air[band]*d;
                        float head=spire?.96f:1-.65f*(band/16f);
                        float climb=(138+152*power+136*r.H+(spire?137:0))*(1-Exp(-age*(.81f+.32f*head)));
                        float dx=vent.X+drift.X+side*(18+168*swell+age*6)*head+(12+24*swell)*sn;
                        float dy=vent.Y*.5f-vent.H*.866f+drift.Y-climb+cs*(13+21*swell)+p*p*122;
                        float sourceX=vent.X;
                        if(c.Roots.Length>0 && c.Roots[c.Outlet[band]] is { Length:>0 } roots){
                            var root=roots[(i*3+c.Seed)%roots.Length];
                            float separation=1-.74f*swell;
                            dx+=(root.X-vent.X)*separation;
                            dy+=(root.Y-vent.Y*.5f+vent.H*.866f)*separation;
                            sourceX=root.X;
                        }
                        float size=(47+54*Min(1,age)+swell*73+age*3.7f)*(.69f+.47f*r.F)*(.81f+.24f*power);
                        size*=float.Lerp(c.SmokeSize,1,.69f*swell);
                        float px=x+dx*z,py=y+dy*z,rx=size*z*(1+.19f*swell),ry=size*z*(.87f+.19f*r.K);
                        if(Off(px,py,1.35f*rx,ry*1.3f))continue;
                        float fade=SmoothPlume(age*2.43f)*SmoothPlume((1-p)*1.53f);
                        float a=Min(.96f,cfg.Column*fade*(.42f+.32f*power)*(1-.36f*band/16));
                        if(a<.004f)continue;
                        if(_ashSheet==null){
                            if(_smoke.Images is {} smoke)Renderer.Draw(smoke[key%smoke.Length],px-rx,py-ry,rx*2,ry*2,a);
                            continue;
                        }
                        float pulse=c.Site==_eventSite?pressure[c.Outlet[band]]:0;
                        float glow=(1-swell)*(.3f+.7f*pulse);
                        float tone=.81f+.22f*r.D;
                        float dust=_airState.Sand;
                        uint hi=SpriteRenderer.Tint(tone+.16f*dust,tone-.07f*dust,tone-.34f*dust,a);
                        uint lo=SpriteRenderer.Tint(.62f+glow*.53f+.27f*dust,.60f-.19f*glow,.59f-.28f*glow-.21f*dust,a*.89f);
                        float skew=rx*(.13f*_ashWindX+.14f*sn),curl=ry*.21f*cs;
                        AshBillow(key%12,px,py,rx,ry,skew,curl,hi,lo,c.Mirror);
                        if(lit && _litCount<_litAsh.Length && cfg.EmberLight>0 && age<2.1f && (i%4 is 0 or 3)){
                            float falloff=SmoothPlume((2.1f-age)*.68f)*SmoothPlume((215-Abs(dx-sourceX))/130);
                            float light=a*cfg.EmberLight*falloff*(.35f+1.3f*pulse);
                            if(light>.003f)_litAsh[_litCount++]=new(key%12,px,py,rx,ry,skew,curl,light,c.Mirror);
                        }
                    }
                    if(_ashSheet==null || cfg.Veil<=0)continue;
                    // Streaks are most visible downwind. The near-surface dust
                    // expands laterally and vanishes, leaving original scars intact.
                    for(int i=0;i<13;i++){
                        int band=7*i&15;if(band>=c.Emitted)continue;
                        ref readonly var r=ref _ashSamples[(c.Seed+67*i+97)&8191];
                        float age=ageInBand[band];
                        float p=age/(life*(.55f+.42f*r.K));
                        if(p<=.09f || p>=1)continue;
                        var vent=vents[c.Outlet[band]];
                        var drift=air[band]*(.80f+.51f*r.B);
                        float dx=vent.X+drift.X+(r.D-.5f)*(298+824*p)+28*Sin(age*1.04f+r.H*Tau);
                        float below=vent.Y*.5f-vent.H*.866f;
                        float floor=AshFloor(art,dx,drift.Y*2+134+916*r.G);
                        float fall=SmoothPlume((p-.07f)/.89f);
                        float dy=float.Lerp(below-331-120*r.F+drift.Y,floor,fall);
                        float px=x+dx*z,py=y+dy*z;
                        float fade=SmoothPlume((p-.09f)*5.9f)*SmoothPlume((1-p)*4.1f);
                        float shield=SmoothPlume((Abs(dx-vent.X)+.46f*Abs(dy-below)-48)/368);
                        float a=fade*power*cfg.Veil*(.037f+.112f*shield)*(1-.25f*fall);
                        float rx=(98+167*r.J)*z,ry=(220+162*r.C)*z;
                        if(Off(px,py,rx*2.7f,ry*1.12f)||a<.003f)continue;
                        var tint=SpriteRenderer.Tint(.56f+.27f*_airState.Sand,.55f,.53f-.24f*_airState.Sand,a);
                        var pale=SpriteRenderer.Tint(1,.98f-.14f*_airState.Sand,.96f-.39f*_airState.Sand,a*.74f);
                        AshBillow(12+(i&1),px,py,rx,ry,-ry*_ashWindX*(.23f+.38f*r.F),rx*(r.A-.5f)*.34f,tint,pale,r.A>.5f);
                        float ground=SmoothPlume((p-.52f)*4)*a*1.18f;
                        if(ground<.004f)continue;
                        tint=SpriteRenderer.Tint(1,.985f,.95f,ground);
                        pale=SpriteRenderer.Tint(.82f,.78f,.73f,ground*.65f);
                        AshBillow(14+(i&1),px,y+floor*z,rx*1.45f,ry*.24f,rx*_ashWindX*.23f,rx*.05f,tint,pale,false);
                    }
                }else if(cfg.Fallout>0 && c.Count>0){
                    DrawFallout(c,art,x,y,z,night,ageInBand,air,gust);
                }
            }
        }
    }
    // The densest preset has several thousand visible grains. Compile the hot
    // loop separately from the cloud and haze passes, before the first burst.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void DrawFallout(AshCloud c,RangeArt art,float x,float y,float z,float night,
        ReadOnlySpan<float> ageInBand,ReadOnlySpan<V> air,ReadOnlySpan<float> gust)
    {
        var vents=art.Vents;
        float life=c.Settings.Suspension,opacity=c.Settings.Fallout;
        float right=Width+6,bottom=Height+6;
        var samples=_ashSamples;
        for(int b=0;b<c.Emitted;b++)
        {
            var outlet=vents[c.Outlet[b]];
            _ashBands[2*b]=new(outlet.X,outlet.Y*.5f-outlet.H*.866f,ageInBand[b],gust[b]);
            _ashBands[2*b+1]=new(air[b],0,0);
        }
        if(Renderer.DrawAsh(samples,art.Heights,_ashBands,new(x,y,z,life),
            new(opacity,night,_airState.Sand,right),c.Count,c.Seed,c.Emitted))return;
        Span<SpriteRenderer.SolidQuad> batch=stackalloc SpriteRenderer.SolidQuad[128];
        int used=0;
        for(int i=0;i<c.Count;i++){
            int band=(i*7)&15;if(band>=c.Emitted)continue;
            ref readonly var r=ref samples[(c.Seed+i)&8191];
            float age=ageInBand[band];
            float heavy=r.A*r.A;
            float p=age/(life*(.97f-.52f*heavy-.09f*r.B));
            if(p<.094f || p>=1)continue;
            var vent=vents[c.Outlet[band]];
            V drift=air[band]*(.78f+.56f*r.D-.45f*heavy);
            float fall=(p-.094f)/.906f;
            float spread=SmoothPlume(p*1.2f);
            float turn=age*(1.7f+r.E*1.5f)+r.K*Tau;
            var (sn,cs)=SinCos(turn);
            float eddy=gust[band]+11*cs;
            float dx=vent.X+drift.X+(r.C-.5f)*(350+1250*spread)+sn*(7+13*r.D)+eddy*spread;
            float px=x+dx*z;
            if(px< -6 || px>right)continue;
            float lip=vent.Y*.5f-vent.H*.866f;
            // Airborne flakes should not climb up the DEM as a gust
            // crosses a ridge. Use the terrain only to fade on contact.
            float foot=drift.Y*2+128+1110*r.F;
            float dy=float.Lerp(lip-231-r.J*220+drift.Y,foot*.5f,fall*(.81f+.19f*fall))+cs*7+sn*9*r.K;
            float py=y+dy*z;
            if(py< -6 || py>bottom)continue;
            float fade=SmoothPlume(fall*5.3f)*SmoothPlume((1-p)*7.8f);
            if(dy>lip-160)fade*=SmoothPlume((AshFloor(art,dx,foot)-dy)/58);
            float shield=SmoothPlume((Abs(dx-vent.X)+Abs(dy-lip)-58)/248);
            float a=Min(.96f,opacity*fade*(.54f+.42f*r.H)*(.39f+.61f*shield));
            if(a<.018f)continue;
            float radius=Max(.79f+heavy*.81f,Min(3.95f,z*(.73f+1.64f*heavy+.37f*r.B)));
            float w=radius*(.69f+.54f*Abs(sn)),h=radius*(.61f+.67f*Abs(cs));
            float tone=r.G<.58f?.088f+.205f*r.D:.39f+.34f*r.E+.12f*night;
            float lum=tone+.075f+.085f*r.C;
            var hi=SpriteRenderer.Tint(lum+.12f*_airState.Sand,lum*.97f,lum*(.89f-.28f*_airState.Sand),a);
            var lo=SpriteRenderer.Tint(.69f*tone,.64f*tone,.60f*tone,a*.94f);
            float shear=.48f*w*cs;
            batch[used++]=new(new(px-w+shear,py-h*.28f),new(px+w*.57f+shear,py-h),
                new(px+w-shear,py+h*.36f),new(px-w*.31f-shear,py+h),hi,lo);
            if(used==batch.Length){Renderer.DrawSolidQuads(batch);used=0;}
        }
        if(used>0)Renderer.DrawSolidQuads(batch[..used]);
    }
    // Project the local DEM even after the vent has gone dormant. Bilinear
    // interpolation prevents stepping at the 8.125 px mountain sample interval.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float AshFloor(RangeArt art,float x,float y)
    {
        float u=128+x/8.125f,v=128+y/8.125f;
        if(u<0 || v<0 || u>=255 || v>=255)return y*.5f;
        int a=(int)u,b=(int)v;
        var field=MemoryMarshal.Cast<byte,ushort>(art.Heights.AsSpan());
        int k=a+(b<<8);
        float h=float.Lerp(float.Lerp(field[k],field[k+1],u-a),
            float.Lerp(field[k+256],field[k+257],u-a),v-b);
        return .5f*y-.8660254f*h/64;
    }
}
#endif
