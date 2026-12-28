#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

// 距离以等距投影展开后的地平面像素计，1 格 = 30√2 像素。与镜头倍率无关。
internal sealed record WadingStyle(bool Enabled=true, float Step=10f, float Lifetime=.88f,
    float Radius=15f, float FootOffset=2.35f, float Depth=.035f, float Speed=49f,
    float SprayHeight=4.6f, float SprayTime=.235f, int Droplets=9, float Opacity=1,
    int Limit=320, float Gap=.25f, float Jump=26f)
{
    internal static WadingStyle Active { get; set; } = new();
    internal WadingStyle Apply(Dictionary<string,Dictionary<string,string>> sections)
    {
        if (!sections.TryGetValue("InfantryWading",out var table)) return this;
        float Read(string key,float fallback,float min,float max) =>
            table.TryGetValue(key,out var raw) && float.TryParse(raw,NumberStyles.Float,
                CultureInfo.InvariantCulture,out var value) && float.IsFinite(value)
                ? Math.Clamp(value,min,max) : fallback;
        bool enabled = table.GetValueOrDefault("Enabled")?.ToLowerInvariant() switch
        {
            "yes" or "true" or "1" => true, "no" or "false" or "0" => false, _ => Enabled
        };
        return new(enabled,Read("Step",Step,5,18),Read("Lifetime",Lifetime,.3f,1.8f),
            Read("Radius",Radius,6,26),Read("FootOffset",FootOffset,0,4),
            Read("Depth",Depth,.01f,.6f),Read("Speed",Speed,10,150),
            Read("SprayHeight",SprayHeight,0,10),Read("SprayTime",SprayTime,.1f,.4f),
            (int)Read("Droplets",Droplets,0,16),Read("Opacity",Opacity,0,1.5f),
            (int)Read("Limit",Limit,16,1024),Read("Gap",Gap,.1f,.6f),Read("Jump",Jump,19,60));
    }
}

internal sealed class FootWaves
{
    internal readonly record struct Wave(Vector2 Point,Vector2 Direction,int Side,float Birth,
        float Force,float Wet,float Seed);
    private struct Walk
    {
        internal RainPools.Stride Sample;
        internal Wave? Last;
    }
    private readonly Dictionary<int,Walk> _walks = new();
    internal readonly List<Wave> Trail = new();
    private float _cleanup;
    internal void Clear() { _walks.Clear(); Trail.Clear(); _cleanup=0; }

    internal static Vector2 Plane(float x,float y) => new((x-y)*30,(x+y)*30);
    internal static Vector2 World(Vector2 p) => new((p.X+p.Y)/60,(p.Y-p.X)/60);
    internal static Vector2 Normal(Vector2 d) => new(-d.Y,d.X);

    internal Wave? Contact(int id,Vector2 p,float time,float depth,bool walking,WadingStyle style)
    {
        if (!walking || !style.Enabled || depth < style.Depth)
        {
            _walks.Remove(id);
            return null;
        }
        _walks.TryGetValue(id,out var walk);
        if (time-walk.Sample.Seen > style.Gap) walk.Last=null;
        if (walk.Sample.Advance(p.X,p.Y,time,true,out float dx,out float dy,out int side,
            out float speed,style.Step,style.Speed,style.Gap,style.Jump))
        {
            var dir=new Vector2(dx,dy);
            if ((id&1)!=0) side=-side;
            var foot = p+Normal(dir)*(side*style.FootOffset);
            float seed = (id%101)*1.73f+time*5.37f;
            var wave=new Wave(foot,dir,side,time,speed,depth,seed);
            walk.Last=wave;
            if (Trail.Count<style.Limit) Trail.Add(wave);
        }
        else if (walk.Last is {} prior && Vector2.DistanceSquared(p,prior.Point)>style.Jump*style.Jump)
            walk.Last=null;
        _walks[id]=walk;
        return walk.Last;
    }

    internal void Age(float now,WadingStyle style)
    {
        if (!style.Enabled) { if (_walks.Count+Trail.Count>0) Clear(); return; }
        if (now>=_cleanup)
        {
            _cleanup=now+1;
            foreach (var pair in _walks)
                if (now-pair.Value.Sample.Seen>style.Gap) _walks.Remove(pair.Key);
        }
        int expired=0;
        float life=Math.Max(style.Lifetime,style.SprayTime);
        while(expired<Trail.Count && now-Trail[expired].Birth>=life) ++expired;
        if (expired>0) Trail.RemoveRange(0,expired);
    }
}

public sealed partial class Ra2Game
{
    private readonly FootWaves _footWaves=new();
    private readonly WaterRibbon _footRibbon=new();

    private void StepInWater(Unit unit,float x,float y,float wet)
    {
        var style=WadingStyle.Active;
        if (!style.Enabled || x<0 || y<0 || x>Width || y>Height) return;
        var (wx,wy)=unit.RenderPosition(_battleClock.Fraction);
        var hit=_footWaves.Contact(unit.Id,FootWaves.Plane(wx,wy),_sea.Time,wet,
            unit.State==UnitState.Moving || unit.IsChasing,style);
        if (wet<style.Depth) return;
        float z=Zoom, strength=Math.Clamp((wet-style.Depth)*5,0,1)*style.Opacity;
        // 只在没入水面的轮廓处压一道窄暗边，不给停下的单位画完整圈。
        Renderer.FillGlow(x,y+.2f*z,5.7f*z,1.55f*z,.055f,.16f,.17f,.59f*strength,12);
        for(int s=-1;s<=1;s+=2)
        {
            float shift=.33f*MathF.Sin(_sea.Time*3+unit.Id+s);
            Renderer.DrawLine(x+s*.5f*z,y+.26f*z,x+s*(3.6f+shift)*z,y+shift*z,
                Math.Max(.7f,.53f*z),.81f,.91f,.86f,.48f*strength);
        }
        if (hit is not {} wave) return;
        float age=_sea.Time-wave.Birth;
        float flow=Math.Clamp(1-age*wave.Force*style.Speed/(1.65f*style.Step),0,1);
        float impact=Math.Clamp(1-age/style.SprayTime,0,1)*wave.Force*strength;
        if (flow>0) DrawShinWave(wave,new(x,y),FootWaves.Plane(wx,wy),flow,impact,strength,style);
        if (impact<=0) return;
        // 靴面先推起白沫。接水后一侧高、另一侧低，水珠接下来在世界坐标中运动。
        var normal=FootWaves.Normal(wave.Direction)*wave.Side;
        for(int i=0;i<6;i++)
        {
            float f=i*.2f, a=wave.Seed+i*4.1f;
            var v=normal*(1.5f+4.7f*f)+wave.Direction*(2.5f-5*f);
            float px=x+z*v.X,py=y+z*(.5f*v.Y-.8f*impact+MathF.Sin(a)*.45f);
            if(v.Y<0 && MathF.Abs(v.X)<4)continue;
            Renderer.FillGlow(px,py,z*(1.65f-.55f*f),z*(1+.32f*MathF.Cos(a)),
                .88f,.96f,.93f,.8f*impact,8);
        }
    }

    // 两胫推水形成一对向后张开的短波。弧的背面在人物后方，不穿过身体。
    private void DrawShinWave(FootWaves.Wave wave,Vector2 center,Vector2 pos,float flow,
        float impact,float strength,WadingStyle style)
    {
        var d=wave.Direction;
        int n=GraphicsQuality.Active.FootWaveSegments/2;
        float phase=_sea.Time*13.1f+wave.Seed*.08f;
        for (int side=-1;side<=1;side+=2)
        {
            var across=FootWaves.Normal(d)*side;
            float push=wave.Side==side ? impact : .12f*impact;
            for(int i=0;i<=n;i++)
            {
                float t=i/(float)n;
                float jitter=MathF.Sin(phase+11*t+side)+.48f*MathF.Cos(26*t-phase);
                float run=5.3f-14*t*t+push*1.5f;
                float span=1.1f+8.6f*t+push*2.3f;
                var outward=Vector2.Normalize(d*8.6f+across*(28*t));
                var offset=d*run+across*span+outward*(.45f*jitter);
                float face=Math.Clamp((offset.Y+MathF.Abs(offset.X)*.68f-1)*.6f,0,1);
                float force=face*strength*MathF.Sin(MathF.PI*t)*(.27f+.76f*flow)*wave.Force;
                if(wave.Wet<.68f) force*=FootCoverage(pos+offset,style);
                var p=center+new Vector2(offset.X,.5f*offset.Y-.28f*jitter)*Zoom;
                var normal=Vector2.Normalize(new Vector2(outward.X,2*outward.Y));
                _footRibbon.Section(i,p,normal*Math.Max(.72f,Zoom*(.9f+.42f*push)),force,
                    Math.Clamp(.82f+.54f*jitter+push,.15f,1.5f));
            }
            _footRibbon.Draw(Renderer,n);
        }
    }

    // 靠镜头一侧的水珠在人物之后提交，另一侧与波峰一起画在下层。
    private void DrawFootWaves(bool front=false)
    {
        var style=WadingStyle.Active;
        float now=_sea.Time;
        if (!front) _footWaves.Age(now,style);
        if (_footWaves.Trail.Count==0 || _world.Sea==null) return;
        var quality=GraphicsQuality.Active;
        int drops=quality.ParticleCount(style.Droplets);
        if(front && (drops==0 || style.SprayHeight<=0))return;
        float z=Zoom;
        foreach(var wave in _footWaves.Trail)
        {
            float age=now-wave.Birth;
            if (front && age>=style.SprayTime) continue;
            var world=FootWaves.World(wave.Point);
            var p=GroundPointOf(world.X,world.Y);
            float margin=z*(style.Radius+7);
            if (p.X < -margin || p.Y < -margin || p.X>Width+margin || p.Y>Height+margin) continue;
            float contact=FootCoverage(wave.Point,style);
            if(contact<=0) continue;
            float strength=Math.Clamp((wave.Wet-style.Depth)*4.4f,0,1)*style.Opacity*contact;
            float energy=(.22f+.78f*wave.Force)*strength;
            float lift=.85f*wave.Wet+.55f*wave.Wet*_sea.Tide;
            Vector2 center=new(p.X,p.Y-z*lift);
            if(age<style.SprayTime && style.SprayHeight>0 && drops>0)
                DrawStepSpray(wave,center,age/style.SprayTime,energy,style,drops,front);
            if(front || age>=style.Lifetime)continue;
            float t=age/style.Lifetime;
            float radius=1.6f+(style.Radius-1.6f)*(.74f+.26f*wave.Force)*t*(1.68f-.68f*t);
            float fade=energy*(1-t)*(1-.72f*t)*Math.Min(1,t*18);
            if (fade>.009f)
            {
                DrawFootCrest(wave,center,radius,t,fade,false,style,quality);
                if (quality.Allows(QualityLevel.Medium) && radius>4)
                    DrawFootCrest(wave,center,radius*.61f,t,fade*.51f,true,style,quality);
            }
        }
    }

    private float FootCoverage(Vector2 q,WadingStyle style)
    {
        var w=FootWaves.World(q);
        var kind=_waterDepth.KindAt((int)MathF.Floor(w.X),(int)MathF.Floor(w.Y));
        if(kind==WaterKind.None) return 0;
        if(kind!=WaterKind.Beach) return 1;
        return Math.Clamp((ImmersionAt(w.X,w.Y)-style.Depth)*11,0,1);
    }

    private void DrawFootCrest(FootWaves.Wave wave,Vector2 center,float radius,float t,float energy,
        bool echo,WadingStyle style,GraphicsQuality quality)
    {
        int n=quality.FootWaveSegments;
        var d=wave.Direction;
        var side=FootWaves.Normal(d)*wave.Side;
        float seed=wave.Seed+(echo?1.7f:0);
        float width=Math.Max(.75f,Zoom*(echo?.61f:.87f))*(1-.31f*t);
        float light=UseSun ? (_sunDawn*2-1)*_sunLow : -.4f;
        // 从行进侧面向后展开，脚尖方向留出缺口。中心落地后不再跟随单位。
        for(int i=0;i<=n;i++)
        {
            float f=i/(float)n;
            float angle=.46f+4.86f*f+.19f*MathF.Sin(seed);
            var (sn,cs)=MathF.SinCos(angle);
            var axis=d*cs+side*sn;
            float rough=MathF.Sin(3*angle+seed+2*t)+.62f*MathF.Sin(7*angle-seed-3*t);
            float reach=radius*(1+.049f*rough-.12f*cs+.09f*sn);
            var offset=axis*reach;
            float a=energy*MathF.Sin(f*MathF.PI)*(.76f+.24f*sn);
            // 仅接近岸边时检查波峰。三角形窄带两端趋于透明。
            if (wave.Wet<.68f) a*=FootCoverage(wave.Point+offset,style);
            float glint=Math.Clamp(.63f+.49f*rough+.46f*MathF.Abs(axis.Y+axis.X*light),.04f,1.44f);
            float px=center.X+offset.X*Zoom,py=center.Y+offset.Y*Zoom*.5f;
            Vector2 outward=Vector2.Normalize(new Vector2(axis.X,axis.Y*2))*width;
            _footRibbon.Section(i,new(px,py),outward,a,glint);
        }
        _footRibbon.Draw(Renderer,n);
    }

    private void DrawStepSpray(FootWaves.Wave wave,Vector2 c,float progress,float energy,WadingStyle style,int count,bool front)
    {
        var outward=FootWaves.Normal(wave.Direction)*wave.Side;
        for(int i=0;i<count;i++)
        {
            float seed=wave.Seed+i*2.39996f;
            float u=.5f+.5f*MathF.Sin(seed*1.8f);
            float t=progress/(.65f+.35f*u);
            if(t>=1)continue;
            var v=outward*(3.4f+5.1f*u)+wave.Direction*(5.2f*MathF.Cos(seed)-1.3f);
            if ((v.Y>0)!=front) continue;
            var shift=v*(.12f+t*wave.Force);
            if (wave.Wet<.68f && FootCoverage(wave.Point+shift,style)<=0)continue;
            float h=style.SprayHeight*(.27f+.73f*u)*wave.Force*(1-.38f*wave.Wet);
            float x=c.X+Zoom*shift.X,y=c.Y+Zoom*(shift.Y*.5f-4*h*t*(1-t));
            float size=Math.Max(.55f,Zoom*(.30f+.37f*u));
            float a=energy*(1-t*t);
            Renderer.DrawLine(x,y,x-.04f*v.X*Zoom,y+.04f*Zoom*(4*h*(1-2*t)-.5f*v.Y),
                size,.89f,.97f,.98f,.88f*a);
            Renderer.AddCircle(x,y,size*.6f,size*.52f,.99f,1,1,.82f*a,6);
        }
    }
}

// 每个波峰横截面由透明边、波谷、亮脊和外坡组成，共用一组预排索引。
internal sealed class WaterRibbon
{
    private const int Rows=5, Max=36;
    private readonly float[] _xy=new float[(Max+1)*Rows*2];
    private readonly uint[] _rgba=new uint[(Max+1)*Rows];
    private readonly int[] _triangles=new int[Max*(Rows-1)*6];
    public WaterRibbon()
    {
        int k=0;
        for(int i=0;i<Max;i++)
        for(int j=0;j<Rows-1;j++)
        {
            int v=i*Rows+j;
            _triangles[k++]=v; _triangles[k++]=v+1; _triangles[k++]=v+Rows;
            _triangles[k++]=v+Rows; _triangles[k++]=v+1; _triangles[k++]=v+Rows+1;
        }
    }
    public void Section(int i,Vector2 pos,Vector2 n,float a,float glint)
    {
        int v=i*Rows;
        Vertex(v,pos-1.85f*n,0x382812,0);
        Vertex(v+1,pos-.74f*n,0x382812,a*.68f);
        Vertex(v+2,pos,0xf5fff6,a*glint*1.18f);
        Vertex(v+3,pos+.58f*n,0xccc594,a*glint*.53f);
        Vertex(v+4,pos+1.46f*n,0xccc594,0);
    }
    private void Vertex(int i,Vector2 p,uint rgb,float a)
    {
        _xy[2*i]=p.X; _xy[2*i+1]=p.Y;
        _rgba[i]=rgb|((uint)Math.Clamp(a*255+.5f,0,255)<<24);
    }
    public void Draw(SpriteRenderer r,int n) => r.DrawColoredMesh(_xy,_rgba,_triangles,n*(Rows-1)*6);
}
#endif
