#if NEX_BETA
using Nex.Core;
using System;
using System.Collections.Generic;
using System.Numerics;


namespace Nex.App;

public sealed partial class Ra2Game
{
    private IceDrift? _iceDrift;
    private readonly List<IceDrift.Hull> _iceHulls=new();
    private Unit? _iceShip;
    private void StartFloeRun()
    {
        _labHidden=true;
        _labSuppressReveal=true;
        _zoom=MathF.Min(SidebarLeft/1030f,Height/600f);
        int c=WeatherLabMap.Center;
        int x=c+110,y=c-233;
        if(_iceShip==null||_iceShip.IsDead)_iceShip=_world.Spawn("dest",PlayerOwner,x-6,y+6,2f);
        else if(_iceShip.X>x){_world.OrderMove(_iceShip,x-6,y+6);FocusPosition(x,y,SidebarLeft*.463f);return;}
        _world.OrderMove(_iceShip,x+7,y-7);
        FocusPosition(x,y,SidebarLeft*.463f);
    }
    private void AdvanceFloeRun(float dt)
    {
        if(_iceDrift==null)return;
        _iceHulls.Clear();
        foreach(var (ship,v) in _fleet)
        {
            if(v.Swimmer!=null || !v.Present || ship.IsDead || ship.IsLoaded || v.Surface<.36f || IsHiddenFromPlayer(ship))continue;
            _iceHulls.Add(new(v.Position+new Vector2(.5f),v.Heading,v.Shape,v.Speed*v.Surface,ship.Id));
        }
        _iceDrift.Advance(dt,_iceHulls,_sea.Wakes);
        foreach(var hit in _iceDrift.Hits)
        {
            _sea.Wakes.IceImpact(hit,_sea.Time);
            foreach(var (ship,v) in _fleet)
            {
                if(ship.Id!=hit.Id)continue;
                if((_sea.Time-v.IceTime)<.26f && v.IceStrength>hit.Strength)break;
                v.IceTime=_sea.Time;
                v.IceStrength=hit.Strength/MathF.Max(1,v.Shape.Mass*.79f);
                v.IceSide=hit.Side;
                break;
            }
        }
    }
    private const int Cuts=24;
    private readonly float[] _floeXY=new float[2*(Cuts+1)*(Cuts+1)],_floeUV=new float[2*(Cuts+1)*(Cuts+1)];
    private readonly uint[] _floeTint=new uint[(Cuts+1)*(Cuts+1)];
    private readonly int[] _floeTriangles=new int[Cuts*Cuts*6];
    private void DrawMovingIce()
    {
        if(_iceDrift==null)return;
        foreach(var b in _iceDrift.Bodies)
        {
            var p=b.Source;
            float time=_sea.Time*(.62f+.08f*p.Phase)+p.Phase;
            var pos=b.Position+new Vector2(.041f*MathF.Sin(.63f*time),.037f*MathF.Cos(time));
            float wave=_sea.HeightAt(pos.X,pos.Y,_waterDepth);
            float heave=wave*9.3f+b.Rock*24;
            float roll=(_sea.HeightAt(pos.X+.38f,pos.Y-.38f,_waterDepth)-wave)*.12f+b.Rock*.14f;
            DrawFloe(pos,p.Radius,p.Variant,b.Angle,b.Part,b.Pivot,heave,roll,1f);
        }
        foreach(var c in _iceDrift.Chips)
        {
            float t=c.Age/c.Life;
            float lift=MathF.Max(0,74*c.Age-227*c.Age*c.Age);
            DrawFloe(c.Position,c.Scale,c.Variant,c.Angle+c.Age*2,-1,Vector2.Zero,
                lift+_sea.HeightAt(c.Position.X,c.Position.Y,_waterDepth)*9,0,Math.Clamp((1-t)*2,0,1));
        }
    }

    private void DrawFloe(Vector2 pos,float size,int variant,float angle,int part,Vector2 pivot,
        float lift,float roll,float opacity)
    {
        var (x,y)=TileToScreen(pos.X,pos.Y);
        float radius=42.426407f*size*Zoom;
        x+=30*Zoom;
        y-=lift*Zoom;
        if(x< -2*radius||x>Width+2*radius||y< -radius||y>Height+radius)return;
        var texture=_iceTextures[variant+3].Art;
        // 水平面先旋转再投影。四块共享裂缝边界，两侧使用原冰板各自的纹理坐标。
        var (s,c)=MathF.SinCos(angle);
        int n=part<0?1:Cuts;
        int k=0;
        for(int j=0;j<=n;j++)
        for(int i=0;i<=n;i++)
        {
            int v=j*(n+1)+i;
            float u=part<0?4*i-2:(part%2-1)*2+2f*i/n;
            float w=part<0?4*j-2:(part/2-1)*2+2f*j/n;
            bool cut=part>=0&&(u==0||w==0);
            if(part>=0)
            {
                float du=(.115f*MathF.Sin(w*9+variant)+.053f*MathF.Sin(31*w+variant*3)+.023f*MathF.Cos(48*w-variant))*(1-.5f*MathF.Abs(u));
                float dw=(.114f*MathF.Cos(u*6+variant)+.048f*MathF.Sin(19*u-variant)+.019f*MathF.Cos(45*u+variant))*(1-.5f*MathF.Abs(w));
                u+=du;w+=dw;
            }
            _floeUV[2*v]=.5f+.25f*u;
            _floeUV[2*v+1]=.5f+.25f*w;
            u-=pivot.X;w-=pivot.Y;
            _floeXY[2*v]=x+radius*(c*u-s*w);
            _floeXY[2*v+1]=y+radius*(.5f*(s*u+c*w)+roll*u);
            _floeTint[v]=(cut?0xe8c397u:0xffffffu)|((uint)(255*opacity)<<24);
            if(i==0||j==0)continue;
            _floeTriangles[k++]=v-n-2;_floeTriangles[k++]=v-n-1;_floeTriangles[k++]=v;
            _floeTriangles[k++]=v-n-2;_floeTriangles[k++]=v;_floeTriangles[k++]=v-1;
        }
        Renderer.DrawColoredMesh(_floeXY,_floeTint,_floeTriangles,k,texture,_floeUV);
    }
}
#endif


