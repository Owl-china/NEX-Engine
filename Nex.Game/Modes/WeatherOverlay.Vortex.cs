#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

internal sealed partial class WeatherOverlay
{
    // 正常游戏只读世界的固定步状态。无模拟的独立预览也使用同一求解器。
    private WeatherType _vortexType;
    private Vector2 _foot, _heading, _vortexWind;
    private float _life, _spin, _vortexSeed;
    private VortexField? _previewField;
    private int _generation;
    internal float VortexFraction { get; set; }=1;
    private bool _formed, _depthReady;
    private float _footDepth;
    private bool _restart;
    internal bool VortexVisible => _formed && ScreenX(_foot.X) >= 0 && ScreenX(_foot.X) < _viewWidth &&
        ScreenY(_foot.Y) >= 0 && ScreenY(_foot.Y) < _viewHeight;
    internal Vector2? VortexPosition => _formed ? _foot : null;
    internal bool HasVortexSurface(WeatherType type) =>
        type == WeatherType.Waterspout ? HasWater : HasLand;

    internal void RestartVortex() => _restart = true;

    internal Vector2 LabFrameCorrection()
    {
        if (!_formed || WeatherEvents.Find(_vortexType) is not { FocusInLab:true } p) return default;
        float x=ScreenX(_foot.X), y=ScreenY(_foot.Y), height=p.Height*_zoom;
        float minimum=MathF.Min(_viewHeight*.79f,height*1.18f+_viewHeight*.015f);
        if (VortexVisible && y>=minimum && y<=_viewHeight*.91f &&
            x>=_viewWidth*.43f && x<=_viewWidth*.85f) return default;
        return new(x-_viewWidth*.64f,y-MathF.Max(_viewHeight*.72f,minimum));
    }

    private void ClearVortex()
    {
        _vortexType = WeatherType.Clear;
        _life = _spin = 0;
        _previewField=null;
        _formed = _restart = _depthReady = false;
    }

    private bool Suitable(Vector2 point, bool water) =>
        MapTerrain(point.X, point.Y, out var terrain) && (terrain == TerrainType.Water) == water;

    // 先找能容纳风柱和下风路径的地面。世界坐标以地砖投影像素计。
    private bool PlantVortex(WeatherEventProfile p,VortexField field)
    {
        if (_surfaceWorld is not { } world || !HasVortexSurface(p.Type)) return false;
        float width = _viewWidth / _zoom, height = _viewHeight / _zoom;
        var center = new Vector2(.64f*width - _originX/_zoom, .72f*height - _originY/_zoom);
        float best = float.PositiveInfinity;
        Vector2 candidate = default;
        Vector2 move = new(_dirX,_dirY*.5f);
        float margin = MathF.Min(72, p.Height*.16f);
        // 画幅内的规则取样总量固定，不按地图面积分配。
        for (int row = -6; row <= 4; ++row)
        for (int col = -11; col <= 9; ++col)
        {
            float dx = col*.036f, dy = row*.046f;
            float cost = dx*dx + dy*dy;
            if (cost >= best) continue;
            Vector2 q = center + new Vector2(dx * width, dy * height);
            if (!Suitable(q, p.Water)) continue;
            if (p.Water)
            {
                // 避开浅滩。水面不足一圈时仍可在窄河道生成。
                float reach = p.Height*.235f;
                for (int k=0;k<8;k++)
                {
                    float angle = k*MathF.PI/4;
                    if (!Suitable(q+reach*new Vector2(MathF.Cos(angle),MathF.Sin(angle)*.5f),true))
                        cost += .017f;
                }
            }
            if (!Suitable(q+move*margin,p.Water)) cost += .052f;
            if (!Suitable(q-move*margin,p.Water)) cost += .012f;
            if (!Suitable(q+move*(p.Travel*4.2f),p.Water)) cost += .037f;
            if (cost >= best) continue;
            best = cost;
            candidate = q;
        }
        // 当前视野全是另一类地形时找最近的合适地格。只在生成时扫描。
        if (float.IsPositiveInfinity(best))
        {
            var list = p.Water ? _sites : _land;
            // 镜头的边界限位会使最边缘的一列地格落到试验场面板下面。
            // 优先选择有取景余量的最近地格。只有岸边一条窄带时仍保留合法备选。
            float left=_fieldLeft+80+width*.72f, right=_fieldLeft+_fieldWidth*_fieldUnit-80-width*.62f;
            float top=_fieldTop+100+height*.79f, bottom=_fieldTop+_fieldHeight*_fieldUnit-100-height*.28f;
            bool framed=false;
            foreach (int index in list)
            {
                int x = index % world.Width, y = index / world.Width;
                if (p.Water && world.TerrainAt(x,y) != TerrainType.Water) continue;
                var q = new Vector2(30*(1+x-y),15*(1+x+y-world.LevelAt(x,y)));
                bool inside=q.X>=left && q.X<=right && q.Y>=top && q.Y<=bottom;
                if (framed && !inside) continue;
                float ds=Vector2.DistanceSquared(q,center);
                if ((framed==inside && ds>=best) || !Suitable(q,p.Water)) continue;
                framed=inside;
                candidate=q;
                best = ds;
            }
        }
        if (float.IsPositiveInfinity(best)) return false;
        return SetAtProjection(p.Type,field,candidate);
    }

    private bool SetAtProjection(WeatherType type,VortexField field,Vector2 at)
    {
        if(_surfaceWorld is not {} w || !MapTerrain(at.X,at.Y,out _,out int h))return false;
        float x=(at.X-30)/60, y=at.Y/30+.5f*h;
        return field.RequestSite(w,type,new(y+x,y-x));
    }

    internal bool PlaceVortex(float x,float y,WeatherType type)
    {
        if (_surfaceWorld is not {} w || _zoom<=0 || WeatherEvents.Find(type) is not
            {Enabled:true,Vortex:true,Impact.LabPlacement:true})return false;
        var ok=SetAtProjection(type,w.Vortex,new((x-_originX)/_zoom,(y-_originY)/_zoom));
        if (ok) _restart=false;
        return ok;
    }

    internal bool NeedsLabSite(VortexField field,WeatherEventProfile p) =>
        !field.Pending(p.Type) && (_restart || field.NeedsSite(p));

    internal void PrepareLabVortex(WeatherEventProfile p)
    {
        if (_surfaceWorld is not {} w || w.Vortex.Pending(p.Type)) return;
        if (_restart || w.Vortex.NeedsSite(p))
        {
            PlantVortex(p,w.Vortex);
            _restart=false;
        }
    }

    private float _columnPower;
    private void AdvanceVortex(WeatherType type,float power,float dt)
    {
        _columnPower=power;
        if (_surfaceWorld is not {} world || WeatherEvents.Find(type) is not
            { Enabled:true,Vortex:true } p || power<=0)
        {
            if (_formed || _previewField!=null) ClearVortex();
            return;
        }
        var v=world.Vortex;
        if(!world.HasWeatherSimulation)
        {
            v=_previewField ??= new();
            v.LimitTo(_cells);
            if (_restart || v.NeedsSite(p)) PlantVortex(p,v);
            _restart=false;
            v.Step(world,type,power,_windDirection,dt);
        }
        _formed=v.Active && v.Type==type;
        if(!_formed)return;
        _vortexType=type;
        float fraction=world.HasWeatherSimulation ? VortexFraction : 1;
        var phase=v.RenderPhase(fraction);
        _life=phase.Age;
        _spin=phase.Spin;
        _path=phase.Path;
        _vortexWind=phase.Wind;
        _heading=new(phase.Heading.X,phase.Heading.Y*.5f);
        _vortexSeed=v.Seed;
        _generation=v.Generation;
        var at=Vector2.Lerp(v.Previous,v.Center,fraction);
        if(!v.Suitable(world,at,p.Water)) at=v.Center;
        _footDepth=at.X+at.Y;
        _foot=VortexField.Project(world,at);
    }

    private VortexField.VortexPath _path;
    internal VortexField.VortexPath PathOfVortex() => _path;

    private readonly record struct VortexFrame(float X, float Y, float Height, float Opacity,
        float Growth, int Kind, VortexField.VortexPath Path, Vector4 Settings,
        float SkirtDensity, float FlowDetail);

    private bool VortexInView(out VortexFrame frame)
    {
        frame=default;
        if (!_formed || WeatherEvents.Find(_vortexType) is not { Enabled:true } p || _zoom<=0) return false;
        float ramp=MathF.Min(p.RiseSeconds,.45f*p.Lifetime);
        float tau=MathF.Min(_life,p.Lifetime-_life)/ramp;
        float growth=Smooth(tau), a=_columnPower*Smooth(tau*2.3f);
        if (a<=.002f) return false;
        int kind=_vortexType switch
        {
            WeatherType.DustDevil => 1, WeatherType.FireWhirl => 2, WeatherType.Waterspout => 3, _ => 0
        };
        float x=ScreenX(_foot.X), y=ScreenY(_foot.Y);
        float h=p.ColumnHeight(growth)*_zoom;
        float extent=(kind is 0 or 3 ? 2.37f : .97f)*h;
        if (x < -extent || x>_viewWidth+extent || y<-.46f*h || y>_viewHeight+1.79f*h) return false;
        frame=new(x,y,h,a,growth,kind,PathOfVortex(),new(_life,a,Daylight,(int)GraphicsQuality.Active.Level),
            p.SkirtDensity,p.FlowDetail);
        return true;
    }

    // Below actors. Shore clipping and relief use the same terrain map as ground fog.
    private void DrawVortexWake(SpriteRenderer r, GameWorld world)
    {
        if (!VortexInView(out var f)) return;
        float h=f.Height;
        _relief ??= BuildRelief(world);
        r.WeatherQuad(_relief,WeatherEffect.Wake,new(f.X-.91f*h,f.Y-.455f*h,1.82f*h,.91f*h),
            f.Settings,new(_originX,_originY,1/_zoom,f.FlowDetail),new(f.Kind,_spin,f.Growth,_vortexSeed),
            new(1f/world.Width,1f/world.Height,world.Width,world.Height),
            new(_vortexWind.X,_vortexWind.Y,_heading.X,_heading.Y*2));
    }

    // Use the interpolated position that produced the projection, including on
    // slope boundaries. Height bias belongs to painter sorting, not to the ray.
    internal float VortexDepth => _formed ? _footDepth : float.PositiveInfinity;
    internal static float WindDepth(in SceneItem item, float axis, float scale) =>
        (item.X + item.Y + .5f*(item.W+item.H) - axis)*scale;

    internal float BeginWindScene(SpriteRenderer renderer)
    {
        _windHulls.Clear();
        _depthReady=false;
        if (!VortexInView(out var f) || !renderer.BeginWindSurfaces(f.Height)) return 0;
        _depthReady=true;
        return 30*_zoom/f.Height;
    }

    // Rear debris and the low veil receive the same scene lighting as the hulls.
    internal void DrawVortexFoot(SpriteRenderer r)
    {
        if (!VortexInView(out var f)) return;
        if (_depthReady) DrawOrbit(r,f,false);
        if (f.SkirtDensity>0) DrawVolume(r,f,true);
    }

    private void DrawVolume(SpriteRenderer r, in VortexFrame f, bool foot)
    {
        float h=f.Height;
        var rect=foot ? new Vector4(f.X-.55f*h,f.Y-.48f*h,1.1f*h,.75f*h) :
            new Vector4(f.X-.92f*h,f.Y-1.46f*h,1.84f*h,1.66f*h);
        r.WeatherQuad(Noise,WeatherEffect.Column,rect,f.Settings,
            new(_vortexWind.X,_vortexWind.Y,_spin,(_depthReady?2:0)+(foot?1:0)),
            new(f.Kind,GraphicsQuality.Active.ColumnSamples,f.Growth,_vortexSeed),
            new(f.Path.A,f.Path.B.X,f.Path.B.Y),new(f.Path.C,f.SkirtDensity,f.FlowDetail));
    }

    internal void DrawVortex(SpriteRenderer r, WeatherType type, int width, int height)
    {
        if (_vortexType!=type || !VortexInView(out var f)) return;
        float h=f.Height, x=f.X, y=f.Y, a=f.Opacity;
        if (f.Kind is 0 or 3)
        {
            Vector2 top=f.Path.At(1);
            r.WeatherQuad(Noise,WeatherEffect.Canopy,
                new(x+(top.X-1.96f)*h,y+(.5f*top.Y-1.63f)*h,3.92f*h,1.06f*h),
                f.Settings,new(_vortexWind.X,_vortexWind.Y,_spin,0),
                new(f.Kind,_depthReady?1:0,f.Growth,_vortexSeed),default,new(0,top.Y,0,f.FlowDetail));
        }
        if (f.Kind==2)
        {
            Vector2 mid=f.Path.At(.24f);
            if (GraphicsQuality.Active.Allows(QualityLevel.High))
            {
                CaptureWeatherFrame(width,height);
                r.WeatherQuad(_screenCopy!,WeatherEffect.Lens,
                    new(x+h*(mid.X-.29f),y+h*(.5f*mid.Y-.91f),h*.58f,h*1.07f),
                    f.Settings,new(1f/width,1f/height,Math.Clamp(.0025f*h,.34f,2.5f),1),
                    new(_vortexSeed,_depthReady?1:0,mid.Y,0),default,default);
            }
            r.BeginAdditive();
            if (_depthReady)
            {
                // Atmospheric bloom ends on the visible surface. The armour
                // on the camera side receives reflected light from WindLight.
                r.BeginWindDebris();
                r.WindDistance(mid.Y);
                r.WindMist(x+h*mid.X,y+h*(.5f*mid.Y-.24f),h*.31f,0,h*.49f,
                    1,.256f,.043f,.174f*a);
                r.EndWindDebris();
            }
            else r.FillGlow(x+h*mid.X,y+h*(.5f*mid.Y-.24f),h*.31f,h*.49f,1,.256f,.043f,.215f*a);
            r.EndAdditive();
        }
        if (!_depthReady) DrawOrbit(r,f,false);
        DrawVolume(r,f,false);
        DrawOrbit(r,f,true);
    }

    private void DrawOrbit(SpriteRenderer r, in VortexFrame f, bool front)
    {
        bool water=f.Kind==3, fire=f.Kind==2, dust=f.Kind==1;
        int count=GraphicsQuality.Active.ParticleCount(water ? 610 : fire ? 380 : dust ? 265 : 213);
        if (count==0) return;
        float h=f.Height, scale=Math.Clamp(h/445,.39f,2.3f);
        float direction=MathF.Sign(_spin);
        if (fire) r.BeginAdditive();
        r.BeginWindDebris();
        r.BeginLineBatch();
        for (int i=0;i<count;i++)
        {
            float seed=Lattice(i,37+_generation), speed=Lattice(i,117+_generation);
            float size=Lattice(i,391+_generation);
            float age=Frac(Lattice(i,901)+_life*(water ? .96f+.72f*speed : .29f+.49f*speed));
            float spinScale=water ? .57f-.21f*seed : 1.18f-.52f*seed;
            float angle=MathF.Tau*Lattice(i,8477)+MathF.Tau*_spin*spinScale+age*(1.4f-speed)*direction;
            var (s,c)=MathF.SinCos(angle);
            float near=Smooth(.5f+3.4f*s);
            float share=front ? near : 1-near;
            if (share<=0) continue;
            float lift=water ? age*(1-age)*(.27f+.62f*seed*seed) :
                age*(fire ? .28f+.65f*speed : (.12f+.49f*speed*speed)*(.61f+.39f*age));
            float radius=water ? .048f+age*(.12f+.33f*speed) :
                (fire ? .035f+.061f*seed+age*.106f*size :
                (.086f+.23f*seed)*(1-age)+age*(.051f+.093f*speed));
            var center=f.Path.At(lift);
            r.WindDistance(center.Y+s*radius);
            float px=f.X+h*(center.X+c*radius), py=f.Y+h*(.5f*(center.Y+s*radius)-lift);
            // Do not change the brightness in one step at the front/back boundary.
            float rim=.5f+.5f*s;
            float gain=f.Opacity*MathF.Sin(age*MathF.PI)*(.55f+.45f*rim)*(.36f+.58f*seed)*share;
            float w=scale*(.59f+size*size*(water ? 1.07f : dust ? 1.27f : fire ? .94f : 2.12f));
            float speedLine=scale*(.62f+size*(fire ? 4.13f : water ? 3.6f : 5.65f));
            float dx=speedLine*(s*direction-.41f*c*(water ? 1 : -1));
            float dy=speedLine*((water ? .87f-1.88f*age : fire ? .93f : .31f)-.5f*c*direction);
            if (water)
            {
                // Airborne spray spreads out and falls back. Only a few drops
                // catch the sun, each with a narrow fading tail along its path.
                float glint=.68f+.32f*MathF.Sin(11*_life+i*.62f+age*4);
                float light=gain*(.64f+.34f*glint)*(.64f+.36f*Daylight);
                r.DrawWindChip(px,py,dx,dy,w,.78f+.18f*glint,.917f,1,light,seed);
                if (size>.75f && f.FlowDetail>0)
                    r.DrawWindChip(px+dx*.82f,py+dy*.82f,.8f*dx,dy*.63f+.54f*w,
                        w*.58f,.83f,.97f,1,light*.54f*f.FlowDetail,speed);
            }
            else if (fire)
            {
                float heat=1-age;
                float flicker=.72f+.28f*MathF.Sin(8*_life+6*seed+i);
                float burning=gain*(.38f+.62f*heat)*flicker;
                float flare=Smooth((size-.41f)*2.4f)*f.FlowDetail;
                float bright=burning*(1+.82f*flare);
                r.DrawWindChip(px,py,dx,dy,w,1,.21f+.6f*heat,.035f+.07f*heat,bright,seed);
                if (flare>0)
                {
                    // The moving head is hottest. Only the larger pieces
                    // glow around their core and trail a dimmer orange tail.
                    if (_depthReady)
                    {
                        float emberRadius=w*(1.41f+.49f*heat);
                        r.WindMist(px,py,emberRadius,0,emberRadius,1,.64f+.31f*heat,
                            .17f+.32f*heat,bright*flare*.91f);
                        if (size>.77f)
                            r.WindMist(px+.26f*dx,py+.26f*dy,2.87f*emberRadius,0,2.87f*emberRadius,
                                1,.19f,.015f,bright*flare*.185f);
                    }
                    r.DrawWindChip(px+dx*.72f,py+dy*.72f,dx-.5f*c*w,dy+w*.93f,
                        w*.7f,1,.236f,.019f,burning*.91f*flare,speed);
                }
            }
            else
            {
                // 片状树皮与砂砾翻滚时亮边和厚度同步变化。使用各自的自转速度。
                float roll=_life*(6+11*seed)+i*3.43f;
                var (tip,face)=MathF.SinCos(roll);
                float edge=MathF.Abs(face);
                float shade=(dust ? .32f+.46f*speed : .13f+.31f*speed)*(.49f+.51f*Daylight);
                shade*=.69f+.31f*edge;
                float length=(dust ? .34f : .54f)+.48f*seed;
                float vx=dx*length+tip*w*.63f,vy=dy*length+face*w*.92f;
                float thickness=w*(.34f+.73f*edge);
                r.DrawWindChip(px,py,vx,vy,thickness,shade,shade*.79f,shade*.55f,gain,seed);
                if(dust && size>.71f && f.FlowDetail>0)
                {
                    // One pale facet catches sunlight intermittently as a grain rolls.
                    float flash=MathF.Max(0,face)*MathF.Max(0,-tip)*Daylight;
                    r.DrawWindChip(px-vy*.4f,py+vx*.4f,vx*.64f,vy*.68f,thickness*.73f,
                        .98f,.81f,.45f,gain*flash*f.FlowDetail,speed);
                }
                if(!dust && size>.84f)
                    r.DrawWindChip(px+.27f*vx,py+.27f*vy,vx*.32f-face*w,vy*.23f+w*.64f,
                        .47f*thickness,shade*.84f,shade*.68f,shade*.48f,gain*.87f,speed);
            }
        }
        if (!front && _windHulls.Count>0) DrawHullWake(r);
        r.EndLineBatch();
        r.EndWindDebris();
        if (fire) r.EndAdditive();
    }
}
#endif
