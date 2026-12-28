#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Nex.Core;

// 仅用于雪地预览。坐标和速度分别用地图格、格/秒表示。水线和航迹与舰船渲染共用。
public sealed class IceDrift
{
    public readonly record struct Hull(Vector2 Center,float Heading,HullProfile Profile,float Speed,int Id=0);
    public readonly record struct Impact(int Id,Vector2 Point,Vector2 Forward,float Strength,float Side);
    // 同一步内所有浮冰读取相同的船体快照。保留输入顺序和原始浮点运算顺序。
    private readonly record struct HullSample(Hull Hull,Vector2 Ahead,float Reach);
    private HullSample[] _samples=Array.Empty<HullSample>();
    private readonly List<Impact> _hits=new();
    public IReadOnlyList<Impact> Hits=>_hits;
    public sealed class Body
    {
        public readonly PolarSea.Piece Source;
        public readonly int Part;
        public readonly float Radius;
        public Vector2 Position,Velocity;
        public float Angle,Spin,Rock,Flash;
        public Body(PolarSea.Piece source,int part=-1)
        {
            Source=source;
            Part=part;
            Position=new(source.X,source.Y);
            Radius=source.Radius*(part<0?.76f:.327f);
        }
        // 冰面两条不规则裂线将原纹理分开。四块分别围绕自己的重心旋转。
        public Vector2 Pivot=>Part<0?Vector2.Zero:new((Part&1)==0?-.355f:.355f,Part<2?-.265f:.265f);
    }
    public struct Chip
    {
        public Vector2 Position,Velocity;
        public float Age,Life,Scale,Angle;
        public int Variant;
    }
    private readonly WaterDepthMap _map;
    private readonly PolarSea _ice;
    private readonly List<Body> _bodies=new();
    private readonly List<Chip> _chips=new();
    private readonly List<PolarSea.Piece> _bergs=new();
    private readonly Random _random=new(3915);
    public IReadOnlyList<Body> Bodies=>_bodies;
    public IReadOnlyList<Chip> Chips=>_chips;
    public int Fractures {get;private set;}
    public int Contacts {get;private set;}

    public IceDrift(WaterDepthMap map,IEnumerable<PolarSea.Piece> pieces)
    {
        _map=map;
        _ice=map.Ice??throw new ArgumentException("Missing ice coverage");
        foreach(var p in pieces)
            if(p.Berg)_bergs.Add(p);
            else if(!p.Attached)_bodies.Add(new Body(p));
    }
    private bool Open(Vector2 p,float radius)
    {
        if(!_ice.Cold((int)p.X,(int)p.Y)||_ice.Blocked((int)p.X,(int)p.Y) ||
           _map.DepthAt(p.X,p.Y)<.52f+radius*.55f)return false;
        foreach(var berg in _bergs)
        {
            var d=p-new Vector2(berg.X,berg.Y);
            float a=(d.X-d.Y)*.707107f,b=(d.X+d.Y)*.707107f;
            float limit=berg.Radius*.95f+radius;
            if(a*a+1.48f*b*b<limit*limit)return false;
        }
        return true;
    }
    public void Advance(float dt,IReadOnlyList<Hull> hulls,WakeField wakes)
    {
        _hits.Clear();
        if(dt<=0)return;
        dt=MathF.Min(dt,.1f);
        int steps=Math.Max(1,(int)MathF.Ceiling(dt*60f));
        int count=hulls.Count;
        if(_samples.Length<count)_samples=new HullSample[Math.Max(count,_samples.Length*2)];
        for(int i=0;i<count;i++)
        {
            var hull=hulls[i];
            var ahead=new Vector2(MathF.Cos(hull.Heading),MathF.Sin(hull.Heading));
            _samples[i]=new(hull,ahead,hull.Profile.Length+hull.Profile.Beam);
        }
        for(int i=0;i<steps;i++)Step(dt/steps,_samples.AsSpan(0,count),wakes);
    }
    private void Step(float dt,ReadOnlySpan<HullSample> hulls,WakeField wakes)
    {
        float chipDecay=MathF.Exp(-1.85f*dt), rockDecay=MathF.Exp(-4.3f*dt), spinDecay=MathF.Exp(-dt*1.55f);
        for(int i=_chips.Count-1;i>=0;i--)
        {
            var c=_chips[i];
            c.Age+=dt;
            c.Velocity*=chipDecay;
            c.Position+=c.Velocity*dt;
            if(c.Age>c.Life||!Open(c.Position,.03f))_chips.RemoveAt(i);
            else _chips[i]=c;
        }
        for(int index=_bodies.Count-1;index>=0;index--)
        {
            var b=_bodies[index];
            b.Flash=MathF.Max(0,b.Flash-dt);
            b.Rock*=rockDecay;
            // 用同一波面的局部坡度推动碎冰。尾浪即使在舰船停车后也会经过冰片。
            var p=b.Position;
            float h=Math.Clamp(b.Radius*.36f,.11f,.45f);
            float l=wakes.At(p.X-h,p.Y).Height,r=wakes.At(p.X+h,p.Y).Height;
            float f=wakes.At(p.X,p.Y-h).Height,g=wakes.At(p.X,p.Y+h).Height;
            var slope=new Vector2(l-r,f-g);
            float wave=wakes.At(p.X,p.Y).Height;
            b.Rock+=dt*14f*(wave-b.Rock);
            b.Velocity+=slope*(dt*8f/(.54f+b.Radius));
            b.Spin+=dt*2f*(slope.X-slope.Y)/(.45f+b.Radius);
            bool split=false;
            foreach(ref readonly var sample in hulls)
            {
                var rel=b.Position-sample.Hull.Center;
                float reach=sample.Reach+b.Radius+.5f;
                if(rel.LengthSquared()>reach*reach)continue;
                if(Contact(index,b,sample.Hull,dt,rel,sample.Ahead)){split=true;break;}
            }
            if(split)continue;
            if(b.Velocity.LengthSquared()<.000002f && MathF.Abs(b.Spin)<.001f)continue;
            float speed=b.Velocity.Length();
            if(speed>5.2f)b.Velocity*=5.2f/speed;
            var next=b.Position+b.Velocity*dt;
            if(Open(next,b.Radius))b.Position=next;
            else b.Velocity*=-.22f;
            b.Angle+=Math.Clamp(b.Spin,-2.5f,2.5f)*dt;
            b.Velocity*=MathF.Exp(-dt*(1.26f+.32f*b.Radius));
            b.Spin*=spinDecay;
        }
        // 只由运动中的冰片传递碰撞冲量，静止时无需全场成对检测。
        for(int i=0;i<_bodies.Count;i++)
        {
            Body a=_bodies[i];
            if(a.Velocity.LengthSquared()<.004f)continue;
            for(int j=0;j<_bodies.Count;j++)
            {
                Body b=_bodies[j];
                var delta=b.Position-a.Position;
                float sum=(a.Radius+b.Radius)*.93f;
                if(delta.LengthSquared()>=sum*sum)continue;
                if(i==j || (j<i && b.Velocity.LengthSquared()>=.004f))continue;
                float dist=delta.Length();
                if(dist<.001f)continue;
                var n=delta/dist;
                float closing=Vector2.Dot(a.Velocity-b.Velocity,n);
                if(closing<=0)continue;
                float share=a.Radius*a.Radius/(a.Radius*a.Radius+b.Radius*b.Radius);
                var impulse=n*(closing*1.12f);
                b.Velocity+=share*impulse;
                a.Velocity-=(1-share)*impulse;
                b.Spin+=.22f*closing*MathF.Sin(b.Source.Phase);
            }
        }
    }
    private bool Contact(int index,Body b,Hull hull,float dt,Vector2 rel,Vector2 ahead)
    {
        var profile=hull.Profile;
        var right=new Vector2(-ahead.Y,ahead.X);
        float x=Vector2.Dot(rel,ahead),y=Vector2.Dot(rel,right);
        float side=y<0?-1:1;
        float axis=MathF.Max(0,profile.Length-profile.Beam);
        float dx=x-Math.Clamp(x,-axis,axis);
        float dist=MathF.Sqrt(dx*dx+y*y);
        float depth=profile.Beam+b.Radius-dist;
        if(depth<=0)return false;
        float direct=dx/MathF.Max(dist,.001f);
        float speed=MathF.Max(0,hull.Speed-Vector2.Dot(b.Velocity,ahead));
        float force=speed*MathF.Max(direct,0)*MathF.Sqrt(profile.Mass);
        if(b.Part<0 && b.Source.Radius>=1.02f && force>1.33f && direct>.61f)
        {
            Fractures++;
            Contacts++;
            var point=b.Position-ahead*(b.Radius*.78f);
            _hits.Add(new(hull.Id,point,ahead,Math.Clamp(force*.37f,.45f,1),side));
            Spray(point,ahead,right,speed,24);
            Spray(b.Position,ahead,right,speed*.67f,14);
            Spray(b.Position+ahead*(b.Radius*.62f),ahead,right,speed*.38f,9);
            for(int k=0;k<4;k++)
            {
                var child=new Body(b.Source,k){Angle=b.Angle,Flash=.55f};
                Vector2 offset=LocalToWorld(child.Pivot*b.Source.Radius,b.Angle);
                child.Position=b.Position+offset;
                if(!Open(child.Position,child.Radius))child.Position=b.Position;
                float sign=Vector2.Dot(offset,right)<0?-1:1;
                child.Velocity=b.Velocity+speed*(ahead*.41f+right*sign*.79f)+offset*.44f;
                child.Spin=sign*(.58f+.42f*_random.NextSingle());
                if(k==0)_bodies[index]=child;
                else _bodies.Add(child);
            }
            return true;
        }
        if(b.Flash<=0 && hull.Speed>.38f)
        {
            b.Flash=.68f;
            _hits.Add(new(hull.Id,b.Position-ahead*(b.Radius*.63f),ahead,
                Math.Clamp(hull.Speed*b.Radius*.123f,.045f,.33f),side));
            Contacts++;
            Spray(b.Position-Vector2.Normalize(ahead*MathF.Max(0,direct)+right*side)*b.Radius,
                ahead,right,speed,b.Radius>.39f?8:3);
        }
        // 圆钝的船艏把冰片导向两舷，质量大的冰板响应较慢。
        float push=Math.Clamp(.38f*depth/dt,0,3.9f);
        float outSpeed=MathF.Max(push,hull.Speed*(.47f+.45f*MathF.Max(0,direct)));
        float add=MathF.Max(0,outSpeed-side*Vector2.Dot(b.Velocity,right));
        float response=1-MathF.Exp(-dt*32f*profile.Mass/(.65f+b.Radius));
        b.Velocity+=right*(side*add*response);
        b.Velocity+=ahead*(speed*response*.49f*MathF.Max(direct,.08f));
        b.Spin+=side*response*add*.43f/(.52f+b.Radius);
        return false;
    }
    public static Vector2 LocalToWorld(Vector2 local,float angle)
    {
        var (s,c)=MathF.SinCos(angle+MathF.PI*.25f);
        return new(local.X*s+local.Y*c,-local.X*c+local.Y*s);
    }
    private void Spray(Vector2 p,Vector2 forward,Vector2 right,float speed,int count)
    {
        float R()=>_random.NextSingle();
        for(int i=0;i<count && _chips.Count<256;i++)
        {
            float lateral=(R()-.5f)*2;
            _chips.Add(new Chip{
                Position=p+right*lateral*.28f+forward*(R()-.5f)*.32f,
                Velocity=(forward*(R()-.14f)+right*lateral*1.84f)*Math.Clamp(speed,1.2f,3.4f),
                Life=1.17f+R()*1.61f,Scale=.068f+.164f*R(),Angle=R()*MathF.Tau,
                Variant=_random.Next(PolarSea.FloeTypes)});
        }
    }
}
#endif


