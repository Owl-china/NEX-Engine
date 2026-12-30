#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

internal sealed partial class WeatherOverlay
{
    // 正常游戏只读世界的固定步状态。无模拟的独立预览也使用同一求解器。
    // Only the compact frame data is per column. Terrain, noise, particle buffers,
    // scene depth and camera resources all belong to the existing WeatherOverlay.
    private sealed class ColumnView
    {
        internal WeatherType Type;
        internal int Generation;
        internal Vector2 Foot,Heading,Wind;
        internal float Age,Spin,Seed,Depth,Power;
        internal bool Formed,DepthReady,FootDrawn;
        internal VortexField.VortexPath Path;
        internal readonly System.Collections.Generic.List<HullWake> Hulls=new(12);
        internal Vector2 Conversion=Vector2.UnitX;
        internal float SceneZ(float local)=>(local-Conversion.Y)/Conversion.X;
        internal void Reset()
        {
            Type=WeatherType.Clear;
            Age=Spin=Power=0;
            Formed=DepthReady=FootDrawn=false;
            Conversion=Vector2.UnitX;
            Hulls.Clear();
        }
    }
    private readonly ColumnView _primary=new(),_secondary=new();
    private VortexField? _previewField;
    private bool _restart;
    internal float VortexFraction { get; set; }=1;
    internal bool VortexVisible => InFrame(_primary) || InFrame(_secondary);
    private bool InFrame(ColumnView v)=>v.Formed && ScreenX(v.Foot.X)>=0 && ScreenX(v.Foot.X)<_viewWidth &&
        ScreenY(v.Foot.Y)>=0 && ScreenY(v.Foot.Y)<_viewHeight;
    internal Vector2? VortexPosition => _primary.Formed ? _primary.Foot : null;
    internal Vector2? SecondVortexPosition => _secondary.Formed ? _secondary.Foot : null;
    internal bool HasVortexSurface(WeatherType type) =>
        type == WeatherType.Waterspout ? HasWater : HasLand;

    internal void RestartVortex() => _restart = true;

    internal Vector2 LabFrameCorrection()
    {
        if (!_primary.Formed || WeatherEvents.Find(_primary.Type) is not { FocusInLab:true } p) return default;
        float x=ScreenX(_primary.Foot.X), y=ScreenY(_primary.Foot.Y), height=p.Height*_zoom;
        float minimum=MathF.Min(_viewHeight*.79f,height*1.18f+_viewHeight*.015f);
        if (VortexVisible && y>=minimum && y<=_viewHeight*.91f &&
            x>=_viewWidth*.43f && x<=_viewWidth*.85f) return default;
        return new(x-_viewWidth*.64f,y-MathF.Max(_viewHeight*.72f,minimum));
    }

    private void ClearVortex()
    {
        _primary.Reset();
        _secondary.Reset();
        _previewField=null;
        _restart=false;
    }

    // 先找能容纳风柱和下风路径的地面。世界坐标以地砖投影像素计。
    private bool PlantVortex(WeatherEventProfile p,VortexField field,bool secondary=false)
    {
        if (_surfaceWorld is not { } world || !HasVortexSurface(p.Type)) return false;
        bool Candidate(Vector2 at) => ProjectedTile(at,out var tile) && field.CanStart(world,tile,p);
        float width = _viewWidth / _zoom, height = _viewHeight / _zoom;
        var center = new Vector2((secondary?.32f:.64f)*width - _originX/_zoom, .72f*height - _originY/_zoom);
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
            if (!Candidate(q)) continue;
            if (p.Water)
            {
                // 避开浅滩。水面不足一圈时仍可在窄河道生成。
                float reach = p.Height*.235f;
                for (int k=0;k<8;k++)
                {
                    float angle = k*MathF.PI/4;
                    if (!Candidate(q+reach*new Vector2(MathF.Cos(angle),MathF.Sin(angle)*.5f)))
                        cost += .017f;
                }
            }
            if (!Candidate(q+move*margin)) cost += .052f;
            if (!Candidate(q-move*margin)) cost += .012f;
            if (!Candidate(q+move*(p.Travel*4.2f))) cost += .037f;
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
                if ((framed==inside && ds>=best) || !Candidate(q)) continue;
                framed=inside;
                candidate=q;
                best = ds;
            }
        }
        if (float.IsPositiveInfinity(best)) return false;
        return SetAtProjection(p.Type,field,candidate);
    }

    private bool ProjectedTile(Vector2 at,out Vector2 tile)
    {
        tile=default;
        if(!MapTerrain(at.X,at.Y,out _,out int h))return false;
        float x=(at.X-30)/60, y=at.Y/30+.5f*h;
        tile=new(y+x,y-x);
        return true;
    }

    private bool SetAtProjection(WeatherType type,VortexField field,Vector2 at) =>
        _surfaceWorld is {} w && ProjectedTile(at,out var tile) && field.RequestSite(w,type,tile);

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

    internal void PrepareLabVortex(WeatherEventProfile p,bool secondary=false)
    {
        if(_surfaceWorld is not {} w)return;
        var field=secondary?w.SecondVortex:w.Vortex;
        field.LimitTo(_cells);
        if(!NeedsLabSite(field,p))return;
        PlantVortex(p,field,secondary);
        if(!secondary)_restart=false;
    }

    private void AdvanceVortex(WeatherType type,float power,float dt)
    {
        if(_surfaceWorld is not {} world){ClearVortex();return;}
        var v=world.Vortex;
        if(!world.HasWeatherSimulation && WeatherEvents.Find(type) is {Enabled:true,Vortex:true} p && power>0)
        {
            v=_previewField ??= new();
            v.LimitTo(_cells);
            if(_restart || v.NeedsSite(p))PlantVortex(p,v);
            _restart=false;
            v.Step(world,type,power,_windDirection,dt);
        }
        else if(!world.HasWeatherSimulation)_previewField=null;
        SampleColumn(_primary,world,v,type,power);
        var other=world.SecondVortex;
        if(world.HasWeatherSimulation && other.Active)
            SampleColumn(_secondary,world,other,other.Type,world.ColumnWeather.PowerOf(other.Type));
        else if(_secondary.Formed)_secondary.Reset();
    }

    private void SampleColumn(ColumnView view,GameWorld world,VortexField v,WeatherType type,float power)
    {
        if(!v.Active || type==WeatherType.Clear || v.Type!=type || power<=0){view.Reset();return;}
        view.Power=power;
        view.Generation=v.Generation;
        view.Formed=true;
        view.Type=type;
        float fraction=world.HasWeatherSimulation ? VortexFraction : 1;
        var phase=v.RenderPhase(fraction);
        view.Age=phase.Age;
        view.Spin=phase.Spin;
        view.Path=phase.Path;
        view.Wind=phase.Wind;
        view.Heading=new(phase.Heading.X,phase.Heading.Y*.5f);
        view.Seed=v.Seed;
        var at=v.InterpolatedCenter(world,fraction);
        view.Depth=at.X+at.Y;
        view.Foot=VortexField.Project(world,at);
    }

    internal VortexField.VortexPath PathOfVortex() => _primary.Path;

    private readonly record struct VortexFrame(float X, float Y, float Height, float Opacity,
        float Growth, int Kind, VortexField.VortexPath Path, Vector4 Settings,
        float SkirtDensity, float FlowDetail);

    private bool VortexInView(ColumnView view,out VortexFrame frame)
    {
        frame=default;
        if (!view.Formed || WeatherEvents.Find(view.Type) is not { Enabled:true } p || _zoom<=0) return false;
        float ramp=MathF.Min(p.RiseSeconds,.45f*p.Lifetime);
        float tau=MathF.Min(view.Age,p.Lifetime-view.Age)/ramp;
        float growth=Smooth(tau), a=view.Power*Smooth(tau*2.3f);
        if (a<=.002f) return false;
        int kind=view.Type switch
        {
            WeatherType.DustDevil => 1, WeatherType.FireWhirl => 2, WeatherType.Waterspout => 3, _ => 0
        };
        float x=ScreenX(view.Foot.X), y=ScreenY(view.Foot.Y);
        float h=p.ColumnHeight(growth)*_zoom;
        float extent=(kind is 0 or 3 ? 2.37f : .97f)*h;
        if (x < -extent || x>_viewWidth+extent || y<-.46f*h || y>_viewHeight+1.79f*h) return false;
        frame=new(x,y,h,a,growth,kind,view.Path,new(view.Age,a,Daylight,(int)GraphicsQuality.Active.Level),
            p.SkirtDensity,p.FlowDetail);
        return true;
    }

    // Below actors. Shore clipping and relief use the same terrain map as ground fog.
    private void DrawVortexWake(ColumnView view,SpriteRenderer r, GameWorld world)
    {
        if (!VortexInView(view,out var f)) return;
        float h=f.Height;
        _relief ??= BuildRelief(world);
        r.WeatherQuad(_relief,WeatherEffect.Wake,new(f.X-.91f*h,f.Y-.455f*h,1.82f*h,.91f*h),
            f.Settings,new(_originX,_originY,1/_zoom,f.FlowDetail),new(f.Kind,view.Spin,f.Growth,view.Seed),
            new(1f/world.Width,1f/world.Height,world.Width,world.Height),
            new(view.Wind.X,view.Wind.Y,view.Heading.X,view.Heading.Y*2));
    }

    // Use the interpolated position that produced the projection, including on
    // slope boundaries. Height bias belongs to painter sorting, not to the ray.
    internal float VortexDepth => _primary.Formed ? _primary.Depth : float.PositiveInfinity;
    internal float WindSceneDepth {get;private set;}
    internal static float WindDepth(in SceneItem item, float axis, float scale) =>
        (item.X + item.Y + .5f*(item.W+item.H) - axis)*scale;
    internal static Vector2 DepthConversion(float axis,float sceneHeight,float foot,float height,float zoom) =>
        new(sceneHeight/height,(axis-foot)*30*zoom/height);

    internal float BeginWindScene(SpriteRenderer renderer)
    {
        bool a=VortexInView(_primary,out var f),b=VortexInView(_secondary,out var g);
        _primary.Hulls.Clear();
        _secondary.Hulls.Clear();
        _primary.FootDrawn=!a;
        _secondary.FootDrawn=!b;
        _primary.DepthReady=_secondary.DepthReady=false;
        _primary.Conversion=_secondary.Conversion=Vector2.UnitX;
        if(!a && !b){WindSceneDepth=float.PositiveInfinity;return 0;}
        WindSceneDepth=a && b?(_primary.Depth+_secondary.Depth)*.5f:a?_primary.Depth:_secondary.Depth;
        // Both stop planes are written once relative to their midpoint. The shader
        // converts it to the local eye; debris uses the inverse on the CPU.
        float height=a && b?MathF.Max(f.Height,g.Height)+15*_zoom*MathF.Abs(_primary.Depth-_secondary.Depth):
            a?f.Height:g.Height;
        if(!renderer.BeginWindSurfaces(height))return 0;
        _primary.DepthReady=a;
        _secondary.DepthReady=b;
        if(a)_primary.Conversion=DepthConversion(WindSceneDepth,height,_primary.Depth,f.Height,_zoom);
        if(b)_secondary.Conversion=DepthConversion(WindSceneDepth,height,_secondary.Depth,g.Height,_zoom);
        return 30*_zoom/height;
    }

    private bool SecondBehind=>_secondary.Formed && (!_primary.Formed || _secondary.Depth<_primary.Depth);
    internal bool DrawVortexFoot(SpriteRenderer r,float through=float.PositiveInfinity)
    {
        bool swap=SecondBehind;
        Foot(swap?_secondary:_primary);
        Foot(swap?_primary:_secondary);
        return !_primary.FootDrawn || !_secondary.FootDrawn;

        void Foot(ColumnView view)
        {
            if(view.FootDrawn || through<view.Depth)return;
            view.FootDrawn=true;
            if(!VortexInView(view,out var f))return;
            if(view.DepthReady)DrawOrbit(view,r,f,false);
            if(f.SkirtDensity>0)DrawVolume(view,r,f,true);
        }
    }

    private void DrawVolume(ColumnView view,SpriteRenderer r, in VortexFrame f, bool foot)
    {
        float h=f.Height;
        var rect=foot ? new Vector4(f.X-.55f*h,f.Y-.48f*h,1.1f*h,.75f*h) :
            new Vector4(f.X-.92f*h,f.Y-1.46f*h,1.84f*h,1.66f*h);
        r.WeatherQuad(Noise,WeatherEffect.Column,rect,f.Settings,
            new(view.Wind.X,view.Wind.Y,view.Spin,(view.DepthReady?2:0)+(foot?1:0)),
            new(f.Kind,GraphicsQuality.Active.ColumnSamples,f.Growth,view.Seed),
            new(f.Path.A,f.Path.B.X,f.Path.B.Y),new(f.Path.C,f.SkirtDensity,f.FlowDetail),depthTransform:view.Conversion);
    }

    internal void DrawVortex(SpriteRenderer r, WeatherType type, int width, int height)
    {
        bool swap=SecondBehind;
        DrawColumn(swap?_secondary:_primary,r,width,height);
        DrawColumn(swap?_primary:_secondary,r,width,height);
    }

    private void DrawColumn(ColumnView view,SpriteRenderer r,int width,int height)
    {
        if(!VortexInView(view,out var f))return;
        float h=f.Height, x=f.X, y=f.Y, a=f.Opacity;
        if (f.Kind is 0 or 3)
        {
            Vector2 top=f.Path.At(1);
            r.WeatherQuad(Noise,WeatherEffect.Canopy,
                new(x+(top.X-1.96f)*h,y+(.5f*top.Y-1.63f)*h,3.92f*h,1.06f*h),
                f.Settings,new(view.Wind.X,view.Wind.Y,view.Spin,0),
                new(f.Kind,view.DepthReady?1:0,f.Growth,view.Seed),default,new(0,top.Y,0,f.FlowDetail),depthTransform:view.Conversion);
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
                    new(view.Seed,view.DepthReady?1:0,mid.Y,0),default,default,depthTransform:view.Conversion);
            }
            r.BeginAdditive();
            if (view.DepthReady)
            {
                // Atmospheric bloom ends on the visible surface. The armour
                // on the camera side receives reflected light from WindLight.
                r.BeginWindDebris();
                r.WindDistance(view.SceneZ(mid.Y));
                r.WindMist(x+h*mid.X,y+h*(.5f*mid.Y-.24f),h*.31f,0,h*.49f,
                    1,.256f,.043f,.174f*a);
                r.EndWindDebris();
            }
            else r.FillGlow(x+h*mid.X,y+h*(.5f*mid.Y-.24f),h*.31f,h*.49f,1,.256f,.043f,.215f*a);
            r.EndAdditive();
        }
        if (!view.DepthReady) DrawOrbit(view,r,f,false);
        DrawVolume(view,r,f,false);
        DrawOrbit(view,r,f,true);
    }

    private void DrawOrbit(ColumnView view,SpriteRenderer r, in VortexFrame f, bool front)
    {
        bool water=f.Kind==3, fire=f.Kind==2, dust=f.Kind==1;
        int count=GraphicsQuality.Active.ParticleCount(water ? 610 : fire ? 380 : dust ? 265 : 213);
        if (count==0) return;
        float h=f.Height, scale=Math.Clamp(h/445,.39f,2.3f);
        float direction=MathF.Sign(view.Spin);
        if (fire) r.BeginAdditive();
        r.BeginWindDebris();
        r.BeginLineBatch();
        for (int i=0;i<count;i++)
        {
            float seed=Lattice(i,37+view.Generation), speed=Lattice(i,117+view.Generation);
            float size=Lattice(i,391+view.Generation);
            float age=Frac(Lattice(i,901)+view.Age*(water ? .96f+.72f*speed : .29f+.49f*speed));
            float spinScale=water ? .57f-.21f*seed : 1.18f-.52f*seed;
            float angle=MathF.Tau*Lattice(i,8477)+MathF.Tau*view.Spin*spinScale+age*(1.4f-speed)*direction;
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
            r.WindDistance(view.SceneZ(center.Y+s*radius));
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
                float glint=.68f+.32f*MathF.Sin(11*view.Age+i*.62f+age*4);
                float light=gain*(.64f+.34f*glint)*(.64f+.36f*Daylight);
                r.DrawWindChip(px,py,dx,dy,w,.78f+.18f*glint,.917f,1,light,seed);
                if (size>.75f && f.FlowDetail>0)
                    r.DrawWindChip(px+dx*.82f,py+dy*.82f,.8f*dx,dy*.63f+.54f*w,
                        w*.58f,.83f,.97f,1,light*.54f*f.FlowDetail,speed);
            }
            else if (fire)
            {
                float heat=1-age;
                float flicker=.72f+.28f*MathF.Sin(8*view.Age+6*seed+i);
                float burning=gain*(.38f+.62f*heat)*flicker;
                float flare=Smooth((size-.41f)*2.4f)*f.FlowDetail;
                float bright=burning*(1+.82f*flare);
                r.DrawWindChip(px,py,dx,dy,w,1,.21f+.6f*heat,.035f+.07f*heat,bright,seed);
                if (flare>0)
                {
                    // The moving head is hottest. Only the larger pieces
                    // glow around their core and trail a dimmer orange tail.
                    if (view.DepthReady)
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
                float roll=view.Age*(6+11*seed)+i*3.43f;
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
        if (!front && view.Hulls.Count>0) DrawHullWake(view,r);
        r.EndLineBatch();
        r.EndWindDebris();
        if (fire) r.EndAdditive();
    }
}
#endif
