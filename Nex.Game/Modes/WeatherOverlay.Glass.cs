#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

internal sealed partial class WeatherOverlay
{
    // 镜头是独立于地面投影的一块玻璃。水珠位置以可用视口比例记录，速度和
    // 半径按画面高度 1000 的单位计算。滚屏、镜头缩放和地图大小都不会重置。
    private struct Bead
    {
        public Vector2 UV;
        public float Size, Phase, Speed, Slide, Time, Lifetime, Delay, NextBead;
        public bool Moving;
    }
    private readonly Bead[] _wetGlass = new Bead[256];
    private readonly LensDrop[] _lensBatch = new LensDrop[256];
    private readonly Random _lensRandom = new(24951);
    private int _lensCount;
    private float _arrival, _glassWater, _frost;
    private bool _acidGlass;
    internal int LensCount => _lensCount;
    internal Vector2 LensLocation(int index) => _wetGlass[index].UV;

    private void ResetGlass()
    {
        _lensCount=0;
        _arrival=_glassWater=_frost=0;
        _acidGlass=false;
    }

    private static float Moisture(WeatherType type) => type switch
    {
        WeatherType.LightRain => .19f,
        WeatherType.Rain => .47f,
        WeatherType.HeavyRain => .76f,
        WeatherType.Rainstorm or WeatherType.Storm => 1,
        WeatherType.AcidRain => .61f,
        WeatherType.Hail => .43f,
        WeatherType.Waterspout => .49f,
        WeatherType.Tornado => .23f,
        WeatherType.Snow => .064f,
        WeatherType.HeavySnow or WeatherType.Blizzard => .136f,
        _ => 0
    };

    private void SeedGlass(ref Bead drop, float amount, bool initial, bool margins)
    {
        var rand=_lensRandom;
        float x=rand.NextSingle(), y=rand.NextSingle();
        // 大水滴更多集中在迎风边缘，留出画面中央的操作区。
        if (margins || rand.NextSingle()<.62f)
        {
            float bias=rand.NextSingle();
            if (rand.NextSingle()<.58f)
            {
                x=.014f+.193f*bias*bias;
                if (rand.NextSingle()<.5f-.19f*_dirX) x=1-x;
            }
            else
            {
                y=.019f+.21f*bias*bias;
                if (rand.NextSingle()<.33f) y=1-y;
            }
        }
        float edge=MathF.Max(MathF.Abs(x*2-1),MathF.Abs(y*2-1));
        float u=rand.NextSingle(), seed=rand.NextSingle();
        float size=(1.49f+u*u*(5.62f+amount*8.1f))*(.57f+.56f*edge);
        if (margins) size*=.78f;
        drop=new Bead
        {
            UV=new(x,y), Size=size, Phase=seed,
            Time=initial ? .086f+rand.NextSingle()*1.7f : 0,
            Delay=rand.NextSingle()*(3.1f-amount*1.31f)+.14f,
            NextBead=(2.7f+rand.NextSingle()*4.9f)*size,
            Lifetime=2.64f+5.9f*rand.NextSingle()
        };
    }

    private void UpdateGlass(float dt, WeatherType type)
    {
        if (WeatherEvents.LensStrength<=0 || _viewWidth<=0 || _viewHeight<=0 || type==WeatherType.Aurora)
        {
            ResetGlass();
            return;
        }
        if (dt<=0) return;
        int snow=WeatherRules.SnowLevel(type);
        float water=Moisture(type)*_intensity;
        // 从雨切换到晴时让水珠短暂滑落。切到其他介质时清空，酸雨不染下一场雨。
        if ((water<.004f && type!=WeatherType.Clear && (snow<0 || _lensCount>0)) ||
            (water>0 && _acidGlass!=(type==WeatherType.AcidRain)))
            ResetGlass();
        if (snow>=0)
        {
            float frost=(.14f+snow*.252f)*_intensity;
            _frost=float.Lerp(_frost,frost,1-MathF.Exp(-dt*1.23f));
        }
        else _frost=0;
        if (water<.004f && _lensCount==0) { _glassWater=0; return; }
        if (water>0) _acidGlass=type==WeatherType.AcidRain;
        _glassWater=float.Lerp(_glassWater,water,1-MathF.Exp(-dt*(water>0?5.3f:2.1f)));
        if (water==0 && _glassWater<.012f) { ResetGlass(); return; }
        var quality=GraphicsQuality.Active;
        bool edgeOnly=WeatherRules.SnowLevel(type)>=0 || type is WeatherType.Tornado or WeatherType.Waterspout;
        float aspect=(float)_viewWidth/_viewHeight;
        int density=quality.LensDropLimit;
        int target=Math.Clamp((int)MathF.Round(density*water*Math.Clamp(aspect*.65f,.70f,1)),0,density);
        // 当水滴滑落时预留少量容量给留下的小水珠，二者共享同一档预算。
        int fresh=quality.Allows(QualityLevel.Medium) ? target-target/8 : target;
        // 雨刚开始时少量撞击，再逐渐积满。小滴静止，大滴超过附着力后间歇滑动。
        bool first=_lensCount==0 && target>0;
        if (first) _arrival=target*.53f+1;
        if (_lensCount<fresh)
        {
            _arrival+=dt*(4+target*.45f);
            while (_arrival>=1 && _lensCount<fresh)
            {
                _arrival--;
                SeedGlass(ref _wetGlass[_lensCount++],water,first,edgeOnly);
            }
        }
        else _arrival=0;
        float step=MathF.Min(dt,.12f);
        for (int i=0;i<_lensCount;i++)
        {
            ref var d=ref _wetGlass[i];
            d.Time+=dt;
            if (d.Time>=d.Lifetime || d.UV.Y>1.12f || d.UV.X<-.03f || d.UV.X>1.03f)
            {
                _wetGlass[i--]=_wetGlass[--_lensCount];
                continue;
            }
            if (d.Time>d.Delay && d.Size>4.38f+d.Phase*2.85f) d.Moving=true;
            if (!d.Moving) continue;
            float wave=d.Time*(2.2f+1.4f*d.Phase)+d.Phase*44;
            float push=.26f+.74f*Smooth(.46f+.56f*MathF.Sin(wave));
            float goal=MathF.Min(272,MathF.Max(0,d.Size-3.67f)*20)*push;
            d.Speed=float.Lerp(d.Speed,goal,1-MathF.Exp(-7.8f*step));
            float drop=d.Speed*step;
            d.Slide+=drop;
            d.UV.Y+=drop*.001f;
            d.UV.X+=drop*(.074f*_dirX+.069f*MathF.Sin(d.Slide*.049f+wave*.44f))*.001f/aspect;
            d.Size=MathF.Max(2.2f,d.Size-drop*.0048f);
            // 脱离主滴的残珠停在玻璃上，迎风边缘水痕不会随风向整体旋转。
            if (d.Slide>=d.NextBead && _lensCount<target && quality.Allows(QualityLevel.Medium))
            {
                float seed=_lensRandom.NextSingle();
                float radius=MathF.Min(d.Size*.26f,1.16f+2.3f*seed);
                _wetGlass[_lensCount++]=new Bead
                {
                    UV=d.UV+new Vector2((seed-.5f)*d.Size*.00056f/aspect,-d.Size*.00219f),
                    Size=radius, Phase=_lensRandom.NextSingle(), Delay=4,
                    Lifetime=.93f+1.87f*seed
                };
                d.NextBead=d.Slide+d.Size*(2.34f+6.02f*_lensRandom.NextSingle());
                d.Size=MathF.Cbrt(d.Size*d.Size*d.Size-radius*radius*radius);
            }
            // 移动水滴与小滴接触时合并，合并体积与半径的三次方成正比。
            if (d.Speed<3.6f) continue;
            for (int k=_lensCount-1;k>=0;k--)
            {
                if (k==i) continue;
                ref var other=ref _wetGlass[k];
                float dy=(other.UV.Y-d.UV.Y)*1000;
                float r=(d.Size+other.Size)*.84f;
                if (other.Lifetime<=0 || MathF.Abs(dy)>r || other.Time<.09f) continue;
                float dx=(other.UV.X-d.UV.X)*1000*aspect;
                if (dx*dx+dy*dy>r*r) continue;
                float v=d.Size*d.Size*d.Size, extra=other.Size*other.Size*other.Size;
                d.UV=Vector2.Lerp(d.UV,other.UV,.44f*extra/(v+extra));
                d.Size=MathF.Min(19,MathF.Cbrt(v+extra));
                d.Lifetime=MathF.Max(d.Lifetime,d.Time+1.26f);
                other.Lifetime=0;
            }
        }
    }

    private void CaptureWeatherFrame(int width,int height)
    {
        if (_screenCopy is null || _screenCopy.Width!=width || _screenCopy.Height!=height)
        {
            _screenCopy?.Dispose();
            _screenCopy=Texture.CaptureScreen(width,height);
        }
        else _screenCopy.RecaptureScreen();
    }

    private void DrawGlass(SpriteRenderer r,int width,int height,WeatherType type)
    {
        if (WeatherEvents.LensStrength<=0 || width<=0 || height<=0 || type==WeatherType.Aurora) return;
        int view=Math.Min(width,_viewWidth);
        if (view<=0) return;
        var quality=GraphicsQuality.Active;
        int snow=WeatherRules.SnowLevel(type);
        bool dust=type is WeatherType.Sandstorm or WeatherType.DustDevil;
        float frost=snow<0 ? 0 : _frost;
        float strength=dust ? (type==WeatherType.Sandstorm ? .91f : .23f)*_intensity :
            frost>0 ? frost : _glassWater;
        if (strength<.006f) return;
        float power=WeatherEvents.LensStrength;
        if (quality.Allows(QualityLevel.Low))
        {
            Vector4 tint=dust ? new(.91f,.64f,.32f,1) : frost>0 ? new(.636f,.832f,.982f,1)
                : _acidGlass ? new(.75f,.88f,.52f,1) : new(.765f,.863f,.951f,1);
            r.WeatherQuad(Noise,WeatherEffect.Glass,new(0,0,view,height),Settings(power*strength),
                new((float)view/height,0,0,dust?2:frost>0?1:0),default,tint,new(_cursorX,_cursorY,0,0));
        }
        if (_lensCount==0 || _glassWater<.002f) return;
        // 残珠仍按模拟层已有规则保留，关闭折射只切换绘法，避免复制帧缓冲。
        bool refract=quality.LensRefraction;
        float scale=height*.001f;
        float wet=power*MathF.Min(1,_glassWater*5.7f);
        int count=0;
        for (int i=0;i<_lensCount;i++)
        {
            ref var d=ref _wetGlass[i];
            float x=d.UV.X*view, y=d.UV.Y*height;
            float fade=Smooth(d.Time*9)*Smooth((d.Lifetime-d.Time)*2.3f);
            float a=fade*(1-Proximity(x,y))*(.51f+.38f*d.Phase);
            float size=d.Size*scale*(1+.35f*MathF.Exp(-16*d.Time));
            if (a<.023f || size<.62f) continue;
            if (!refract)
            {
                r.FillGlow(x,y,size*1.2f,size*1.44f,.05f,.11f,.14f,.34f*a*wet);
                r.FillGlow(x-size*.22f,y-size*.39f,size*.68f,size*.37f,.93f,.98f,1,.71f*a*wet);
                r.FillGlow(x+size*.18f,y+size*.5f,size*.56f,size*.27f,.74f,.91f,1,.48f*a*wet);
                continue;
            }
            float trail=MathF.Min(1,d.Slide/MathF.Max(1,d.Size*8))*(.58f+.42f*Smooth(d.Speed/93));
            _lensBatch[count++]=new(x,y,size,d.Phase,trail,a);
        }
        if (count==0) return;
        CaptureWeatherFrame(width,height);
        r.DrawLensDrops(_screenCopy!,_lensBatch.AsSpan(0,count),Settings(wet),
            new(1f/width,1f/height,scale,(float)view/width),_acidGlass,_dirX);
    }
}
#endif
