#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;
using Nex.Engine;
using static System.MathF;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private readonly AirSoldier _airSoldier = new();

    private void DrawLostSoldier(WindLoss loss)
    {
        float f=_battleClock.Fraction;
        var p=loss.RenderPosition(f);
        var tile=TileToScreen(p.X,p.Y);
        float x=tile.X+TileWidth*.5f*Zoom;
        float y=tile.Y-GroundLift(p.X,p.Y)-loss.RenderHeight(f)*Zoom;
        float pad=40*Zoom;
        if(x< -pad || x>Width+pad || y< -pad || y>Height+pad)return;
        var pose=loss.RenderFigure(f);
        if(pose.Figure==WindFigure.Tumbling)
            DrawAirborneSoldier(loss.Owner,pose,x,y,_unitLighting.Sample(p.X,p.Y,0));
        if(pose.Dust>0)DrawTumbleVeil(pose,x,y,loss.Source);
        if(loss.Fire>0)DrawWindFire(x,y-5*Zoom,.67f*Zoom,loss.Fire,loss.Id);
    }

    private void DrawAirborneSoldier(Unit unit, WindFigurePose pose, float x, float y)
    {
        DrawAirborneSoldier(unit.Owner,pose,x,y,LightAtUnit(unit));
        _airSoldier.Pick(_unitPicks, unit);
    }

    private void DrawAirborneSoldier(int owner, WindFigurePose pose, float x, float y, UnitLight light)
    {
        var tint = owner == PlayerOwner ? PlayerColors[5] : EnemyColors[5];
        _airSoldier.Pose(pose, new Vector3(tint.R,tint.G,tint.B)/255);
        _airSoldier.Draw(Renderer, x, y-10.6f*Zoom, Zoom, light);
    }

    // 在原单位所在深度卷出一小股尘雾，交接窗口由模拟时钟给出，所有画质都保留中心遮挡。
    private void DrawTumbleVeil(WindFigurePose p,float x,float y,WeatherType source)
    {
        float z = Zoom, a = p.Dust, phase = p.Time*14 + p.Seed*Tau;
        y -= 10*z;
        Vector3 dust = source switch
        {
            WeatherType.Waterspout => new(.60f,.73f,.76f),
            WeatherType.FireWhirl => new(.46f,.31f,.21f),
            WeatherType.DustDevil => new(.66f,.49f,.29f),
            _ => new(.46f,.43f,.35f)
        };
        for(int i=0;i<8;i++)
        {
            var (s,c)=SinCos(phase+2.4f*i);
            float r=z*(13f+6f*a+2*s);
            var color=dust*(.82f+.18f*c);
            Renderer.FillGlow(x+6.5f*c*z,y+9.5f*s*z,r,r*.84f,
                color.X,color.Y,color.Z,a*.86f,13);
        }
        int count=GraphicsQuality.Active.ParticleCount(16);
        for(int i=0;i<count;i++)
        {
            var (s,c)=SinCos(phase*(1+.08f*(i%5))+i*2.4f);
            float r=z*(9+1.8f*(i%7));
            var color=dust*(i%2==0 ? 1.45f : .47f);
            Renderer.DrawWindChip(x+r*c,y+.74f*r*s+z*(i%9-4),-z*4*s,z*1.7f*c,z*.85f,
                color.X,color.Y,color.Z,a*.75f,.4f);
        }
    }
}

// 所有步兵共用同一副关节。局部 +Y 朝脚、+Z 朝镜头。躯干先扭转，肘膝稍后跟进。
// 每人只提交一次网格，部件按相机深度排列，避免写入战车共用的深度缓冲。
internal sealed class AirSoldier
{
    private readonly record struct Part(Vector3 A,Vector3 B,float Root,float Tip,Vector3 Color)
    {
        public float Depth => A.Z+B.Z;
    }
    private const int MaxParts=32, Sides=8, Verts=Sides*2+2;
    private readonly Part[] _parts=new Part[MaxParts];
    private readonly float[] _xy=new float[MaxParts*Verts*2];
    private readonly uint[] _color=new uint[MaxParts*Verts];
    private readonly int[] _faces=new int[MaxParts*Sides*12];
    private int _n,_count;
    private Quaternion _rotation;
    private static readonly Vector3 Cloth=new(.39f,.435f,.305f), Vest=new(.27f,.305f,.225f),
        Leather=new(.125f,.15f,.135f), Pack=new(.48f,.43f,.25f), Skin=new(.76f,.59f,.41f);

    private void Add(Vector3 a,Vector3 b,float root,float tip,Vector3 color)
    {
        Part piece=new(Vector3.Transform(a,_rotation),Vector3.Transform(b,_rotation),root,tip,color);
        int k=_n++;
        while(k>0 && piece.Depth<_parts[k-1].Depth)
        {
            _parts[k]=_parts[k-1];
            k--;
        }
        _parts[k]=piece;
    }

    private static Vector3 Limb(float spread,float swing,float length)
    {
        var (s,c)=SinCos(spread);
        var (f,b)=SinCos(swing);
        return length*new Vector3(s*b,c*b,f);
    }

    internal void Pose(WindFigurePose p,Vector3 team)
    {
        _n=0;
        float live=1-p.Land, t=p.Time*6.3f+p.Seed*Tau;
        float twist=live*(1.15f*Sin(.69f*t)+.32f*Cos(1.67f*t))+.23f;
        float tip=live*(.46f*Cos(t*.86f)-.14f)+.15f;
        _rotation=Quaternion.CreateFromAxisAngle(Vector3.UnitZ,p.Turn) *
            Quaternion.CreateFromYawPitchRoll(twist,tip,0);
        var helmet=Vector3.Lerp(team,Cloth,.26f);
        Add(new(0,-.3f,0),new(0,-6.4f,0),2.07f,2.51f,Vest);
        Add(new(0,-.45f,0),new(0,.7f,0),2.22f,2.08f,Leather);
        Add(new(0,-4.9f,-2.15f),new(0,-.5f,-2.15f),1.91f,1.72f,Pack);
        Add(new(0,-5.9f,0),new(0,-8.1f,.35f),1.08f,1.36f,Skin);
        Add(new(0,-7.4f,.55f),new(0,-9.3f,.34f),1.29f,1.7f,Skin);
        Add(new(0,-8.25f,1.26f),new(0,-9.15f,1.26f),1.42f,1.48f,Leather);
        Add(new(0,-8.96f,.24f),new(0,-9.59f,.24f),2.29f,2.20f,helmet*.82f);
        Add(new(0,-9.52f,.19f),new(0,-10.86f,.19f),2.05f,1.43f,helmet);
        for(int sign=-1;sign<=1;sign+=2)
        {
            float beat=t+sign*1.35f;
            Add(new(1.58f*sign,-6.34f,1.62f),new(1.15f*sign,-2.2f,2),.36f,.45f,Pack);
            Add(new(1.2f*sign,-1.65f,1.8f),new(1.2f*sign,-.16f,1.8f),.83f,.87f,Cloth);
            Vector3 shoulder=new(2.43f*sign,-5.68f,0);
            float arm=.20f+live*(1.41f+.73f*Sin(beat)+.15f*Cos(1.71f*beat));
            var elbow=shoulder+Limb(sign*arm,live*.54f*Cos(beat*.81f),3.84f);
            var hand=elbow+Limb(sign*(arm-.21f+.74f*live*Sin(beat-.73f)),.36f+.58f*live*Cos(beat-.38f),3.47f);
            Add(shoulder,elbow,1.11f,.85f,Cloth);
            Add(shoulder,Vector3.Lerp(shoulder,elbow,.49f),1.29f,1.14f,helmet);
            Add(elbow,hand,.91f,.62f,Cloth*1.08f);
            Add(hand,hand+.29f*(hand-elbow),.75f,.61f,Leather);

            Vector3 hip=new(1.13f*sign,0,0);
            float thigh=.08f+live*(.58f+.57f*Sin(beat-.78f));
            float kneeBend=.18f+live*(.70f+.60f*Sin(beat-1.44f));
            float split=sign*(.12f+live*(.42f+.37f*Cos(beat-.49f)));
            var knee=hip+Limb(split,thigh,4.98f);
            var ankle=knee+Limb(split*.68f,thigh-kneeBend,4.69f);
            Add(hip,knee,1.18f,.95f,Cloth);
            Add(knee,ankle,.98f,.78f,Vest*1.17f);
            Add(Vector3.Lerp(knee,ankle,.62f),ankle,.94f,.95f,Leather);
            Add(ankle,ankle+new Vector3(sign*.42f,.37f,1.62f),.95f,.77f,Leather);
        }
    }

    private void Face(int a,int b,int c)
    {
        float ax=_xy[2*a],ay=_xy[2*a+1];
        if((_xy[2*b]-ax)*(_xy[2*c+1]-ay)<=(_xy[2*c]-ax)*(_xy[2*b+1]-ay))return;
        _faces[_count++]=a; _faces[_count++]=b; _faces[_count++]=c;
    }

    private static uint Channel(float v) => (uint)Math.Clamp(v*255f+.5f,0,255);
    private static uint Tint(Vector3 c) => Channel(c.X) | Channel(c.Y)<<8 | Channel(c.Z)<<16 | 0xff000000u;

    internal void Pick(UnitPickFrame frame, Unit unit) => frame.Mesh(unit, _xy, _faces, _count);

    internal void Draw(SpriteRenderer r,float x,float y,float scale,UnitLight light)
    {
        _count=0;
        var sun=light.Sun;
        var key=new Vector3(.7071f*(sun.X-sun.Y),.35355f*(sun.X+sun.Y)-.866f*sun.Z,
            .6124f*(sun.X+sun.Y)+.5f*sun.Z);
        var fill=Vector3.Min(light.Radiance,new Vector3(.48f));
        for(int i=0;i<_n;i++)
        {
            var part=_parts[i];
            Vector3 axis=Vector3.Normalize(part.B-part.A);
            Vector3 side=Vector3.Normalize(Vector3.Cross(axis,Abs(axis.Z)>.99f?Vector3.UnitY:Vector3.UnitZ));
            Vector3 front=Vector3.Cross(axis,side);
            int start=i*Verts;
            for(int j=0;j<Sides;j++)
            {
                var (s,c)=SinCos(Tau*j/Sides);
                var normal=side*c+front*s;
                Point(start+j,part.A+part.Root*normal,normal);
                Point(start+j+Sides,part.B+part.Tip*normal,normal);
            }
            int bottom=start+Sides*2, top=bottom+1;
            Point(bottom,part.A-.51f*part.Root*axis,-axis);
            Point(top,part.B+.51f*part.Tip*axis,axis);
            for(int j=0;j<Sides;j++)
            {
                int a=start+j,b=start+(j+1)%Sides;
                Face(a,b,b+Sides);
                Face(a,b+Sides,a+Sides);
                Face(bottom,b,a);
                Face(top,a+Sides,b+Sides);
            }
            void Point(int k,Vector3 pos,Vector3 n)
            {
                _xy[2*k]=x+scale*pos.X;
                _xy[2*k+1]=y+scale*pos.Y;
                float value=.68f+.32f*n.Z+(.45f+.50f*light.Direct)*Max(0,Vector3.Dot(n,key));
                _color[k]=Tint(part.Color*(new Vector3(value)+fill));
            }
        }
        r.DrawWindSurface(_xy,_color,_faces,_count);
    }
}
#endif
