#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

internal sealed partial class WeatherOverlay
{
    private WeatherType _skyType;
    private float _windLoad;

    private void AdvanceResponse(WeatherType type, float dt)
    {
        _skyType=type;
        float load=type switch
        {
            WeatherType.Wind => .83f,
            WeatherType.Blizzard or WeatherType.Storm or WeatherType.Sandstorm => 1,
            WeatherType.Rainstorm or WeatherType.HeavyRain or WeatherType.Hail => .47f,
            WeatherType.Snow or WeatherType.HeavySnow => .22f,
            WeatherType.Tornado or WeatherType.Waterspout => .53f,
            WeatherType.DustDevil or WeatherType.FireWhirl => .28f,
            WeatherType.ElectromagneticStorm => 1.16f*GaleGust,
            WeatherType.Heat => .061f,
            _ => .108f
        };
        if (WeatherEvents.Find(type) is { } p) load*=p.Response;
        float target=type==WeatherType.Clear ? load : load*_intensity;
        _windLoad+=(target-_windLoad)*(1-MathF.Exp(-dt*2.4f));
    }

    private float LocalForce(float x,float y,Vector2 source,float radius)
    {
        if (radius<=0) return 0;
        float dx=(x-ScreenX(source.X))/(_zoom*radius);
        float dy=(y-ScreenY(source.Y))*2/(_zoom*radius);
        return Smooth(1-dx*dx-dy*dy);
    }

    // 阵风以世界坐标传播，树根固定。真实树和伪装树使用同一套挠曲，岩石不受影响。
    internal Vector2 CrownMotion(float x,float y)
    {
        if (_windLoad<.001f || _zoom<=0) return default;
        float wx=(x-_originX)/_zoom, wy=(y-_originY)/_zoom;
        float phase=wx*.0097f+wy*.0063f;
        float gust=.62f+.26f*MathF.Sin(phase+_time*2.2f)+.16f*MathF.Sin(2.63f*phase-_time*3.14f);
        float flutter=.135f*MathF.Sin(phase*8+_time*5.63f);
        Vector2 force=_airDirection*(_windLoad*gust);
        force+=new Vector2(-_airDirection.Y,_airDirection.X)*(_windLoad*flutter);
        force+=CrownForce(_primary,x,y);
        if(_secondary.Formed)force+=CrownForce(_secondary,x,y);
        return Vector2.Clamp(force,new(-1.35f),new(1.35f));
    }
    private Vector2 CrownForce(ColumnView view,float x,float y)
    {
        if(!view.Formed || WeatherEvents.Find(view.Type) is not {Vortex:true} p)return default;
        float local=LocalForce(x,y,view.Foot,p.ResponseRadius);
        var towards=new Vector2(ScreenX(view.Foot.X)-x,2*(ScreenY(view.Foot.Y)-y));
        var tangent=new Vector2(-towards.Y,towards.X)*MathF.Sign(p.Rotation);
        return (towards*.63f+tangent)*(local*view.Power*p.Response/MathF.Max(12,towards.Length()));
    }

    private readonly (float X,float Y,int Id)[] _eventContacts=new (float,float,int)[32];

    public void RegisterEventContact(float x,float y,int id)
    {
        if (_feetCount<_eventContacts.Length && (_primary.Formed || _secondary.Formed || _electricPower>0))
            _eventContacts[_feetCount++]=(x,y,id);
    }

    private void DrawEventContacts(SpriteRenderer r,WeatherType type)
    {
        for (int i=0;i<_feetCount;i++)
        {
            var (x,y,id)=_eventContacts[i];
            float phase=Frac(_time*2.1f+id*.317f);
            float pulse=MathF.Sin(phase*MathF.PI),z=Math.Clamp(_zoom,.6f,2);
            if(_primary.Formed)DrawEventContact(r,_primary.Type,_primary.Foot,x,y,z,phase,_primary.Power*pulse);
            if(_secondary.Formed)DrawEventContact(r,_secondary.Type,_secondary.Foot,x,y,z,phase,_secondary.Power*pulse);
            if(_electricPower>0 && _ionSite)DrawEventContact(r,WeatherType.ElectromagneticStorm,_ionCenter,x,y,z,phase,_electricPower*pulse);
        }
        _feetCount=0;
    }

    // 只给这一帧已绘制的移动单位附着局部反馈。没有新的目标搜索或模拟随机数消耗。
    private void DrawEventContact(SpriteRenderer r, WeatherType type,Vector2 center,
        float x,float y,float z,float phase,float alpha)
    {
        if (WeatherEvents.Find(type) is not { } p) return;
        if (p.Response==0) return;
        float power=LocalForce(x,y,center,p.ResponseRadius)*p.Response*alpha;
        if (power<=.008f) return;
        if (!p.Vortex)
        {
            float flash=power*_arc*MathF.Exp(-2.2f*MathF.Abs(_charge-.15f));
            if (flash<=.015f) return;
            r.BeginAdditive();
            r.FillGlow(x,y-z*6,z*35,z*19,.21f,.45f,1,flash*.49f);
            r.BeginLineBatch();
            float px=x-z*9, py=y-5*z;
            for (int j=1;j<=7;j++)
            {
                float sx=x+(j*2.6f-9)*z;
                float sy=y-(5+8*MathF.Sin(j*.458f)+2.7f*MathF.Sin(j*12.91f+phase*7))*z;
                r.AddLine(px,py,sx,sy,1.2f*z,.45f,.83f,1,flash*.85f);
                px=sx; py=sy;
            }
            r.EndLineBatch();
            r.EndAdditive();
        }
        else
        {
            var force=CrownMotion(x,y);
            float nx=x+force.X*phase*35*z;
            float ny=y+(force.Y*12-18)*phase*z;
            bool fire=type==WeatherType.FireWhirl, sea=p.Water;
            float size=(9+15*phase)*z;
            r.FillGlow(nx,ny,size,size*.57f,fire?1:sea?.76f:.72f,fire?.42f:sea?.90f:.58f,
                fire?.12f:sea?1:.41f,.55f*power);
        }
    }

    // 脱落的叶子成小簇随阵风掠过。只遍历画面及边缘的一圈格子。
    private void DrawWindLeaves(SpriteRenderer r, int width, int height)
    {
        if (_skyType is not (WeatherType.Wind or WeatherType.Storm or WeatherType.ElectromagneticStorm) || _windLoad<.01f || _zoom<=0) return;
        int count=GraphicsQuality.Active.ParticleCount(7);
        if (count==0) return;
        float step=269*_zoom, z=Math.Clamp(_zoom,.53f,2.1f);
        if (step<58) return;
        float tx=_originX+_airX*2.84f*_zoom, ty=_originY+_airY*2.84f*_zoom;
        int x0=(int)MathF.Floor(-tx/step)-1, y0=(int)MathF.Floor(-ty/step)-1;
        int x1=(int)MathF.Ceiling((Math.Min(_viewWidth,width)-tx)/step)+1;
        int y1=(int)MathF.Ceiling((height-ty)/step)+1;
        r.BeginLineBatch();
        for(int iy=y0;iy<=y1;iy++)
        for(int ix=x0;ix<=x1;ix++)
        {
            float hash=Lattice(ix,iy), wave=hash*24.2f;
            float gust=Smooth(.42f+.58f*MathF.Sin(_time*1.34f+wave))*_windLoad;
            if(gust<.075f || hash<.34f) continue;
            float x=tx+(ix+hash)*step, y=ty+(iy+Lattice(iy,ix))*step;
            for(int i=0;i<count;i++)
            {
                float age=_time*(2+hash)+wave+i*11.2f;
                float s=MathF.Sin(age), c=MathF.Cos(age*.81f);
                float px=x+z*(79*MathF.Cos(wave+i*4)+17*s);
                float py=y+z*(55*MathF.Sin(3*wave+i*2.3f)+18*c);
                if(px<0 || py<0 || px>=width || py>=height) continue;
                float push=Proximity(px,py)*24;
                px+=push*s;py-=push;
                float span=z*(1.35f+1.3f*hash);
                float dx=span*MathF.Cos(age),dy=span*.69f*s;
                float w=z*(1.06f+1.63f*MathF.Abs(c));
                float a=gust*(.53f+.38f*MathF.Abs(s))*(.47f+.53f*Daylight);
                r.AddLine(px-dx,py-dy+z,px+dx,py+dy+z,w*1.35f,.09f,.076f,.038f,a*.72f);
                r.AddLine(px-dx,py-dy,px+dx,py+dy,w,.49f+.39f*hash,.51f+.21f*c,.143f,a);
            }
        }
        r.EndLineBatch();
    }
}
#endif
