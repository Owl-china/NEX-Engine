#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;
using Nex.Engine;
using static System.MathF;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private BurstArt? _burstArt;

    // All transient pressure clouds use one small linear-filtered density atlas. Generated once
    // alongside the existing splash art, never one image per frame, ship, variant or quality tier.
    private sealed class BurstArt : IDisposable
    {
        private const int Side=96, Cells=8, MaxQuads=384;
        private readonly Texture _tex;
        private readonly float[] _xy=new float[MaxQuads*8], _uv=new float[MaxQuads*8];
        private readonly uint[] _tint=new uint[MaxQuads*4];
        private readonly int[] _faces=new int[MaxQuads*6];
        private int _count;
        private static uint Byte(float x)=>(uint)Math.Clamp(x*255+.5f,0,255);
        private static float Noise(float x,float y)
        {
            int i=(int)Floor(x),j=(int)Floor(y);
            float u=x-i,v=y-j;
            u=u*u*(3-2*u); v=v*v*(3-2*v);
            return float.Lerp(float.Lerp(Hash01(i,j),Hash01(i+1,j),u),
                float.Lerp(Hash01(i,j+1),Hash01(i+1,j+1),u),v);
        }
        private static byte[] MakeAtlas()
        {
            var data=new byte[Side*Side*Cells*4];
            for(int k=0;k<Cells;k++)
            for(int j=0;j<Side;j++)
            for(int i=0;i<Side;i++)
            {
                float x=(i+.5f)*2/Side-1,y=(j+.5f)*2/Side-1;
                float r=Sqrt(x*x+y*y);
                if(r>=.997f) continue;
                float alpha,shade=1;
                if(k<4)
                {
                    // Edge breakup and forward-scattered light from multiple scales of turbulence.
                    float u=x*2.7f+k*39.71f,v=y*2.7f+k*17.35f;
                    float p=Noise(u,v)-.5f,q=Noise(v+9,u+17)-.5f;
                    u+=.7f*q; v+=.7f*p;
                    float n=.43f*Noise(u,v)+.25f*Noise(2.3f*u,2.1f*v)+.16f*Noise(4.9f*u,4.4f*v)
                        +.10f*Noise(8.9f*u,9.2f*v)+.06f*Hash01(i+37*k,j);
                    float d=r+.21f*p+.13f*q;
                    float thickness=.84f-d+(n-.5f)*.94f;
                    alpha=ShipLoss.Ease(0,.37f,thickness)*(1-ShipLoss.Ease(.68f,.995f,r))
                        *(.34f+.72f*n);
                    shade=Math.Clamp(.33f+.88f*n-.19f*y-.11f*x+.15f*Sin((n-d)*14),.18f,1);
                }
                else if(k==4) alpha=Exp(-r*r*4.5f)*(1-r*r); // scattered light
                else if(k==5)
                {
                    float rim=Exp(-Pow((r-.74f)*8,2));
                    float glint=Exp(-((x+.37f)*(x+.37f)+(y+.48f)*(y+.48f))*31);
                    alpha=(.08f+.78f*rim+glint)*(1-ShipLoss.Ease(.85f,.99f,r));
                    shade=.48f-.39f*y+.8f*glint;
                }
                else if(k==6)
                    alpha=ShipLoss.Ease(0,.25f,1-r)*(.58f+.42f*Noise(x*7+14,y*3));
                else
                {
                    float d=r-.62f+.11f*(Noise(x*8+52,y*8)-.5f);
                    alpha=Exp(-d*d*74)*(.45f+.55f*Noise(x*21,y*21));
                }
                int at=((k/4*Side+j)*(Side*4)+k%4*Side+i)*4;
                data[at]=data[at+1]=data[at+2]=(byte)Byte(shade);
                data[at+3]=(byte)Byte(alpha);
            }
            return data;
        }
        public BurstArt()
        {
            _tex=Texture.FromLinearPixels(Side*4,Side*2,MakeAtlas());
            for(int i=0;i<MaxQuads;i++)
            {
                int v=i*4,f=i*6;
                _faces[f]=v; _faces[f+1]=v+1; _faces[f+2]=v+2;
                _faces[f+3]=v; _faces[f+4]=v+2; _faces[f+5]=v+3;
            }
        }
        public void Dispose()=>_tex.Dispose();
        public void Add(int cell,Vector2 point,float rx,float ry,float angle,Vector3 color,float opacity)
        {
            if (opacity<.004f || _count>=MaxQuads || rx<=0 || ry<=0) return;
            var (s,c)=SinCos(angle);
            var a=new Vector2(c*rx,s*rx);
            var b=new Vector2(-s*ry,c*ry);
            uint tint=Byte(color.X)|(Byte(color.Y)<<8)|(Byte(color.Z)<<16)|(Byte(opacity)<<24);
            int v=4*_count++;
            float u=(cell%4)*.25f,w=(cell/4)*.5f;
            Set(v,point-a-b,u,w,tint); Set(v+1,point+a-b,u+.25f,w,tint);
            Set(v+2,point+a+b,u+.25f,w+.5f,tint); Set(v+3,point-a+b,u,w+.5f,tint);
        }
        private void Set(int i,Vector2 xy,float u,float v,uint tint)
        {
            _xy[2*i]=xy.X; _xy[2*i+1]=xy.Y;
            _uv[2*i]=u; _uv[2*i+1]=v; _tint[i]=tint;
        }
        // The stencil clips the outside of the water mesh. Near a bank, contract the lobes
        // inside that mesh against the same continuous signed shoreline used by the water pass.
        public void FlushWater(Ra2Game game,Vector2 anchor,Vector2 origin,float k)
        {
            float inv=1/k;
            for(int i=0;i<_count;i++)
            {
                int p=8*i;
                float x=(_xy[p]+_xy[p+4])*.5f,y=(_xy[p+1]+_xy[p+5])*.5f;
                float u=anchor.X+(.5f*(x-origin.X)+y-origin.Y)*inv;
                float v=anchor.Y+(-.5f*(x-origin.X)+y-origin.Y)*inv;
                int ix=(int)Floor(u),iy=(int)Floor(v);
                if(game._waterDepth.KindAt(ix,iy)==WaterKind.None) { Array.Clear(_tint,4*i,4); continue; }
                var tile=game._waterDepth[ix,iy];
                float d=tile.Depth(u-ix,v-iy);
                if(d>4 && !tile.OnBank) continue;
                var edge=game._shoreline?.Patch(ix,iy) is {} patch ? Shoreline.Sample(patch,u-ix,v-iy) : default;
                float water=OceanMesh.BankDistance(tile,edge,d);
                float f=ShipLoss.Ease(.06f,.88f,water);
                if(f<=0){ Array.Clear(_tint,4*i,4); continue; }
                float rx=Abs(_xy[p]-x),ry=Abs(_xy[p+1]-y);
                float extent=Max(.01f,Max(ry,Abs(_xy[p+3]-y))+.5f*Max(rx,Abs(_xy[p+2]-x)));
                float gain=Min(1,k*Max(0,water-.07f)/extent);
                if(gain>=1 && f>=1) continue;
                uint c=_tint[4*i];
                uint shaded=(c&0xffffffu)|((uint)((c>>24)*f)<<24);
                for(int j=0;j<4;j++)
                {
                    _tint[4*i+j]=shaded;
                    int a=p+2*j;
                    _xy[a]=float.Lerp(x,_xy[a],gain);
                    _xy[a+1]=float.Lerp(y,_xy[a+1],gain);
                }
            }
            Flush(game.Renderer);
        }
        public void Flush(SpriteRenderer render)
        {
            if(_count==0) return;
            render.DrawColoredMesh(_xy,_tint,_faces,_count*6,_tex,_uv);
            _count=0;
        }
    }

    private static Vector2 PlumeProject(Vector2 origin,float k,Vector2 d,float depth)=>
        origin+k*new Vector2(d.X-d.Y,.5f*(d.X+d.Y)+depth);

    // Reject points projected over a bank as well as those emerging outside the water.
    private bool InBurstWater(Vector2 p,float depth)
    {
        int x=(int)Floor(p.X+depth-.5f),y=(int)Floor(p.Y+depth-.5f);
        return _world.IsInside(x,y) && _world.TerrainAt(x,y)==TerrainType.Water;
    }

    private ulong VisibleBottomBursts()
    {
        if (_breakups.Count==0) return 0;
        ulong visible=0;
        int index=0;
        foreach(ref readonly var b in _breakups.Live)
        {
            ulong bit=1UL<<index++;
            if (!b.Friendly && !_world.Fog.IsVisible(b.Center.X-.5f,b.Center.Y-.5f)) continue;
            var (x,y)=TileToScreen(b.Center.X,b.Center.Y);
            float pad=(b.Length+b.Radius*3+b.Depth+3)*TileHeight*Zoom;
            if(x>=-pad && y>=-pad && x<=Width+pad && y<=Height+pad) visible|=bit;
        }
        return visible;
    }

    private void DrawBreakupSpray(ulong visible)
    {
        float k=TileHeight*Zoom,delay=_breakupRules.SplashDelay,scale=_breakupRules.SplashScale;
        var art=_burstArt!;
        int index=0;
        foreach(ref readonly var b in _breakups.Live)
        {
            if ((visible & (1UL<<index++))==0) continue;
            int pulses=b.PulseCount;
            int budget=GraphicsQuality.Active.BreakupParticles;
            if(Zoom<1)budget/=2;
            if(_breakups.Count>5)budget=Math.Min(budget,Math.Max(10,400/_breakups.Count));
            for(int i=0;i<pulses;i++)
            {
                var pulse=b.Pulse(i);
                float t=b.SprayPhase(pulse,delay);
                if (t<0 || t>=1) continue;
                var p=b.Origin(pulse);
                if(!InBurstWater(p,0) || !WaterPoint(p,out var point,out _)) continue;
                float power=scale*pulse.Power/(1+.083f*b.Depth);
                float along=Min(1f,pulse.Height);
                float span=BurstSpan(b.Splash)*Zoom*power*(1+.19f*along);
                float alpha=Math.Clamp(.55f+.28f*power,0,1);
                bool atlas=DrawImpactFrame(b.Splash,(b.Variant-1+i)%3,t,point.X,point.Y,span,alpha);
                // A thin cap of aerated water stays after the jet collapses. Spray and foam are
                // above the stencil pass, but still below ship decks and all other foreground units.
                float fade=1-ShipLoss.Ease(.56f,1,t);
                float baseRadius=span*(.082f+.31f*Sqrt(t));
                art.Add(7,point,baseRadius*1.17f,baseRadius*.52f,0,new(.83f,.96f,.98f),fade*.56f);
                art.Add(i&3,point,baseRadius*.94f,baseRadius*.43f,0,new(.72f,.93f,.96f),fade*.42f);
                int n=Math.Max(5,(budget+pulses-1)/pulses);
                int seed=unchecked(b.Id*1549+i*233);
                float height=span/k*(.39f+.085f*pulse.Height);
                for(int j=0;j<n;j++)
                {
                    float u=Hash01(seed+j,331),v=Hash01(seed+j*11,829),w=Hash01(437,seed+j*7);
                    float birth=.18f*w,life=.4f+.39f*u;
                    float f=(t-birth)/life;
                    if(f<=0 || f>=1) continue;
                    var(s,c)=SinCos(j*2.39996f+seed*.016f);
                    var dir=b.Axis*c+b.Side*s;
                    float speed=(.19f+.72f*v)*power*b.Radius;
                    var plan=dir*speed+b.Side*(.3f*pulse.Inclination*power);
                    var d=plan*f+_sea.SurfaceWind*(f*f*.099f);
                    float h=height*(.37f+.7f*u)*4*f*(1-f);
                    var q=PlumeProject(point,k,d,-h);
                    float r=Max(.55f,Zoom*(.25f+.44f*v)*(.79f+.33f*power));
                    float a=fade*(.58f+.37f*v)*(1-ShipLoss.Ease(.78f,1,f));
                    // Align the falling streak with the tangent of the ballistic trajectory.
                    float vy=(plan.X+plan.Y)*.5f-height*(.37f+.7f*u)*4*(1-2*f);
                    float angle=Atan2(vy,plan.X-plan.Y);
                    if (!atlas || j%6==0)
                        art.Add(j&3,q,r*(atlas?5:12),r*(atlas?10:18),.33f*s,new(.83f,.93f,.96f),a*(atlas?.32f:.72f));
                    art.Add(6,q,r*(1.26f+.48f*Abs(vy)),r*.58f,angle,new(.91f,.99f,1),a);
                }
            }
            art.Flush(Renderer);
        }
    }

    private void DrawBottomBursts(ulong visible)
    {
        float k=TileHeight*Zoom;
        int slot=0;
        foreach(ref readonly var b in _breakups.Live)
        {
            if ((visible & (1UL<<slot++))==0) continue;
            var (x,y)=TileToScreen(b.Center.X,b.Center.Y);
            var origin=new Vector2(x+k,y-GroundLift(b.Center.X,b.Center.Y));
            // Texture creation is normally done with water impacts, this covers hot-reloaded rules.
            var art=_burstArt??=new();
            int particles=GraphicsQuality.Active.BreakupParticles;
            if (Zoom<1) particles=(particles+1)/2;
            if (_breakups.Count>5) particles=Math.Min(particles,Math.Max(12,480/_breakups.Count));
            int pulses=b.PulseCount;
            for(int i=0;i<pulses;i++) DrawPressurePocket(art,b,origin,k,i,(particles+pulses-1)/pulses);
            art.FlushWater(this,b.Center,origin,k);

            // The pressure front arrives before gas breaks through the surface.
            float transit=b.SurfaceDelay(_breakupRules.SplashDelay);
            if(WaterPoint(b.Center,out var water,out _))
            {
                float wave=(b.Phase-transit)/.72f;
                if(wave is >=0 and <1) DrawWaterRing(b.Center.X-.5f,b.Center.Y-.5f,b.Style,
                    water.X,water.Y,k*b.Radius*4.2f,wave,.82f);
                float follow=(b.Phase-transit-(b.Style==9?.23f:.28f))/.48f;
                if(follow is >=0 and <1) DrawWaterRing(b.Center.X-.5f,b.Center.Y-.5f,b.Id,
                    water.X,water.Y,k*b.Radius*2.87f,follow,b.Style is 6 or 9?.93f:.45f);
            }
        }
    }

    private void DrawPressurePocket(BurstArt art,in BottomBurst b,Vector2 origin,float k,int index,int count)
    {
        var pulse=b.Pulse(index);
        float t=(b.Phase-pulse.Delay)/(1-pulse.Delay);
        if(t<0 || t>=1) return;
        int seed=unchecked(b.Id*97+index*71+b.Style*313);
        var p=b.Origin(pulse);
        float size=b.Radius*pulse.Power;
        var side=b.Side;
        float scale=k*size;
        float gas=1-Exp(-11*t);
        float shock=Sqrt(t);
        float end=1-ShipLoss.Ease(.64f,1,t);
        float flash=Exp(-15*t)*(1-ShipLoss.Ease(.14f,.39f,t));
        float dim=1/(1+.16f*b.Depth);
        float power=pulse.Heat;
        var aqua=new Vector3(.49f,.82f,.86f);
        var ivory=new Vector3(.94f,1,.92f);
        var hot=Vector3.Lerp(aqua,new(1,.66f,.34f),power*(.72f+.25f*dim));
        var basePoint=PlumeProject(origin,k,p-b.Center,b.Depth);

        // Short cold pressure shell in front of the flash. The warm energy stays close to the wreck.
        if(t<.62f && InBurstWater(p,b.Depth))
        {
            float wave=.28f+1.92f*shock;
            art.Add(4,basePoint,scale*(2.1f+gas),scale*(1.33f+gas),0,aqua,.46f*dim*Exp(-7*t));
            art.Add(7,basePoint,scale*wave*1.32f,scale*wave*.85f,0,aqua,.5f*dim*Exp(-6*t));
        }
        // Dense sediment rolls out laterally, behind the brighter, rising gas.
        int clouds=Math.Min(16,4+count/5);
        for(int j=0;j<clouds;j++)
        {
            float u=Hash01(seed+j,31),v=Hash01(37,seed+3*j);
            float angle=j*2.39996f+seed*.044f;
            var (s,c)=SinCos(angle);
            var q=p+size*((.13f+.95f*gas)*(.4f+.72f*u)*(c*b.Axis+s*side)+side*(pulse.Inclination*t*.25f));
            float depth=Max(.05f,b.Depth-size*gas*(.06f+.29f*v));
            if(!InBurstWater(q,depth)) continue;
            float r=scale*(.33f+.49f*v)*(.49f+.88f*gas);
            var tint=Vector3.Lerp(new(.022f,.091f,.124f),new(.24f,.41f,.4f),v*.64f+flash*.31f);
            art.Add((index+j)%4,PlumeProject(origin,k,q-b.Center,depth),r*1.12f,r*.73f,
                .53f*s+.2f*t,tint,end*(.67f-.43f*t)*dim);
        }
        // Gas volume expands rapidly, contracts, then rises. Each lobe keeps its own angular
        // velocity and buoyancy. Larger pockets shed a ring and vent before the main column.
        int lobes=Math.Min(24,6+count/4);
        for(int j=0;j<lobes;j++)
        {
            float u=Hash01(seed+j,17),v=Hash01(seed+7*j,11),w=Hash01(61,seed+11*j);
            float angle=j*2.39996f+seed*.13f+t*(u-.5f);
            var (s,c)=SinCos(angle);
            float lift=Math.Clamp(t*(.91f+.45f*v)*pulse.Height,0,1);
            float h=ShipLoss.Ease(0,1,lift);
            // The first jet follows the shock to the surface. Wider clouds rise more slowly.
            float liftFront=ShipLoss.Ease(0,.44f,t)*(.17f+.61f*w*w);
            float depth=Max(0,b.Depth*(1-h)*(1-liftFront)-size*gas*(.14f+.49f*w));
            float radial=(.09f+gas*(.19f+.52f*u+.57f*pulse.Ring))*(1-.35f*h);
            float incline=pulse.Inclination*(.03f+gas*.36f+h*.42f)*(.65f+.5f*v);
            var q=p+size*((c*b.Axis+s*side)*radial+side*incline);
            if(!InBurstWater(q,depth)) continue;
            var spot=PlumeProject(origin,k,q-b.Center,depth);
            float r=scale*(.3f+.34f*v)*(.61f+.59f*gas)*(.93f+.1f*Sin(t*18+u*4));
            float light=1/(1+.18f*depth);
            float opacity=end*(.85f-.61f*t)*(1-.36f*h)*light;
            var color=Vector3.Lerp(new(.32f,.61f,.69f),ivory,w*.72f);
            color=Vector3.Lerp(color,hot,Min(1,flash*1.63f));
            art.Add((j+seed)&3,spot,r,r*(.94f+.27f*h),angle*.5f+t*(v-.5f)*2,color,opacity);
        }

        if(t<.44f && InBurstWater(p,b.Depth))
        {
            // Incandescent debris is rapidly quenched. Several uneven fronts avoid a solid disc.
            var glow=basePoint-new Vector2(0,k*size*gas*.26f);
            float r=scale*(.54f+.54f*gas);
            art.Add(4,glow,r*2.6f,r*1.92f,0,hot,flash*.89f);
            for(int j=0;j<5;j++)
            {
                var (s,c)=SinCos(seed+j*2.4f);
                var a=glow+new Vector2(c,s)*r*(.18f+.34f*gas);
                art.Add(j%4,a,r*.83f,r*.67f,s,hot,Min(.94f,flash*2.43f));
                art.Add(4,a,r*.71f,r*.52f,0,Vector3.Lerp(ivory,new(1,.88f,.56f),power),flash*.91f);
            }
            art.Add(4,glow,r*1.51f,r*1.31f,0,ivory,flash);
        }

        for(int j=0;j<count;j++)
        {
            float u=Hash01(seed+j*13,51),v=Hash01(81+j*7,seed),w=Hash01(j*37,seed+41);
            float a=j*2.39996f+seed*.23f;
            var (s,c)=SinCos(a);
            var dir=b.Axis*c+side*s;
            if(j%5==0)
            {
                // Dense fragments decelerate rapidly in water and fall back into the silt.
                float f=Math.Clamp(t*(1.36f+.66f*u),0,1);
                if(f>=1)continue;
                float drag=1-Exp(-6*f);
                float d=Max(0,b.Depth-size*(.26f+1.16f*v)*4*f*(1-f));
                var at=p+size*(dir*((.62f+.66f*u)*drag)+side*(pulse.Inclination*.37f*drag));
                if(!InBurstWater(at,d)) continue;
                var spot=PlumeProject(origin,k,at-b.Center,d);
                float r=Max(.93f,Zoom*(.52f+w)*size);
                float spark=power*Max(0,1-f*3);
                var tint=Vector3.Lerp(new(.037f,.11f,.14f),new(1,.81f,.44f),spark);
                art.Add(6,spot,r*1.38f,r*.48f,a+f*7,tint,(1-f)*.91f);
                continue;
            }
            float birth=v*.22f;
            float q=(t-birth)/(.51f+.34f*u);
            if(q<=0 || q>=1) continue;
            float rise=ShipLoss.Ease(0,1,Min(1,q*pulse.Height*1.14f));
            float depth=Max(0,b.Depth*(1-rise)-size*gas*w*.28f);
            var drift=dir*(.08f+(.45f+.53f*w+.43f*pulse.Ring)*Sqrt(q))
                +side*(pulse.Inclination*(.25f+.61f*rise)+.067f*Sin(q*12+j));
            var point=p+size*drift;
            if(!InBurstWater(point,depth)) continue;
            var pos=PlumeProject(origin,k,point-b.Center,depth);
            float alpha=Min(1,6*q)*(1-ShipLoss.Ease(.64f,1,q))*end;
            float radius=Max(.91f,Zoom*(.27f+1.05f*w*w)*(.83f+.51f*rise));
            if(j%4==1)
                art.Add((j+3)&3,pos,radius*4.4f,radius*7.7f,.32f*s,aqua,alpha*.47f);
            art.Add(5,pos,radius*1.46f,radius*1.33f,.32f*c,ivory,alpha*(.68f+.27f*rise));
        }
    }
}
#endif
