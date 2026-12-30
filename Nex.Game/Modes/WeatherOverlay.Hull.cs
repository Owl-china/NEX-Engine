#if NEX_BETA
using System;
using System.Numerics;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

internal sealed partial class WeatherOverlay
{
    // A value copied from the current draw, never retained as a world-space
    // emitter. Interpolated positions and the air column use the same fraction.
    private readonly record struct HullWake(Vector2 Center,Vector2 Trail,float Width,
        float Depth,float Drift,float Radius,float Gain,int Seed);

    internal UnitLight WindLight(in UnitLight light,float x,float y,float height)
    {
        var first=ColumnLight(_primary,light,x,y,height);
        return _secondary.Formed ? ColumnLight(_secondary,first,x,y,height) : first;
    }
    private UnitLight ColumnLight(ColumnView view,in UnitLight light,float x,float y,float height)
    {
        if (!view.Formed || WeatherEvents.Find(view.Type) is not { } p ||
            p.Response<=0 || p.ResponseRadius<=0 || p.FlowDetail<=0) return light;
        float z=Math.Clamp(height/p.Height,0,1);
        var bend=view.Path.At(z)*p.Height;
        float dx=view.Foot.X-30*(1+x-y)+bend.X;
        float dy=30*(view.Depth-x-y)+bend.Y;
        float range=MathF.Min(p.ResponseRadius,p.Height*.47f);
        float fraction=(dx*dx+dy*dy)/(range*range);
        if (fraction>=1) return light;
        float ramp=MathF.Min(p.RiseSeconds,.45f*p.Lifetime);
        float amount=Smooth(1-fraction)*Smooth(MathF.Min(view.Age,p.Lifetime-view.Age)/ramp)
            *view.Power*p.Response*p.FlowDetail;
        bool fire=view.Type==WeatherType.FireWhirl;
        if (fire) amount*=.91f+.065f*MathF.Sin(view.Age*10.3f)+.043f*MathF.Cos(view.Age*16.2f);
        else amount*=.39f+.61f*Daylight;
        // Convert back from (east-west, twice screen depth) to the two map
        // axes. Keep existing explosions and directional lights in the sum.
        Vector3 reflected=view.Type switch
        {
            WeatherType.FireWhirl => new(1.16f,.39f,.048f),
            WeatherType.Waterspout => new(.179f,.32f,.396f),
            WeatherType.DustDevil => new(.37f,.232f,.094f),
            _ => Vector3.Lerp(new(.245f,.176f,.107f),new(.138f,.176f,.22f),Smooth(z*4.6f))
        };
        Vector3 direction=Vector3.Normalize(new Vector3(dy+dx,dy-dx,
            p.Height*(fire?.149f:p.Water?.083f:.179f)));
        var glow=reflected*amount;
        var combined=light.LocalDirection*light.Radiance.Length()+direction*glow.Length();
        return light with
        {
            Direct=light.Direct*(1-(fire?.38f:.45f)*amount),
            Radiance=light.Radiance+glow/(Vector3.One+light.Radiance),
            LocalDirection=combined.LengthSquared()>.000001f ? Vector3.Normalize(combined) : light.LocalDirection
        };
    }

    private ColumnView Carrier(Unit unit)=>_secondary.Formed && _secondary.Type==unit.VortexSource ? _secondary:_primary;

    internal bool ShedDust(Unit unit) => unit.LiftedByVortex && Carrier(unit).DepthReady &&
        unit.VortexSource is WeatherType.Tornado or WeatherType.DustDevil &&
        GraphicsQuality.Active.WindShedCount>0;

    internal void RecordHullWake(Unit unit, (float Left,float Top,float Right,float Bottom) bounds, float alpha)
    {
        var view=Carrier(unit);
        if (bounds.Right<=bounds.Left || bounds.Bottom<=bounds.Top || alpha<=0 ||
            WeatherEvents.Find(view.Type) is not {} p || p.Response<=0 || p.ResponseRadius<=0 ||
            p.FlowDetail<=0 || p.SkirtDensity<=0 || !VortexInView(view,out var f)) return;
        float h=unit.RenderWindHeight(VortexFraction);
        var (x,y)=unit.RenderPosition(VortexFraction);
        var (px,py)=unit.RenderPosition(0);
        var now=unit.RenderPosition(1);
        float vx=now.X-px,vy=now.Y-py;
        float depth=30*(x+y-view.Depth)*_zoom/f.Height;
        float size=Math.Clamp((bounds.Right-bounds.Left)*.5f,7*_zoom,43*_zoom);
        Vector2 center=new(.5f*(bounds.Left+bounds.Right),.5f*(bounds.Top+bounds.Bottom));
        var wind=new Vector2((center.X-f.X)/f.Height,depth)-f.Path.At(Math.Clamp(h/p.Height,0,1));
        float reach=MathF.Min(p.ResponseRadius/p.Height,.46f);
        float gain=alpha*f.Opacity*p.Response*p.FlowDetail*MathF.Min(p.SkirtDensity,1)*
            Smooth(h/12)*Smooth(1-wind.Length()/reach);
        if (gain<=.003f) return;
        // The cambers shed dust tangentially. During ejection the last measured
        // velocity takes over and the trail separates from the retreating eye.
        float fall=unit.RenderWindHeight(0)-unit.RenderWindHeight(1);
        Vector2 trail=-new Vector2(30*(vx-vy),15*(vx+vy)+fall);
        trail+=new Vector2(-.27f,-.31f);
        trail*=.154f*_zoom/BattleClock.Step;
        trail*=MathF.Min(1,2.8f*size/MathF.Max(1,trail.Length()));
        float drift=-30*(vx+vy)*.154f*_zoom/(BattleClock.Step*f.Height);
        view.Hulls.Add(new(center,trail,size,depth,drift,size/f.Height,gain,unit.Id));
    }

    private void DrawHullWake(ColumnView view,SpriteRenderer r)
    {
        int count=GraphicsQuality.Active.WindShedCount;
        foreach (var wake in view.Hulls)
        {
            Vector2 along=wake.Trail/MathF.Max(1,wake.Trail.Length());
            Vector2 normal=new(-along.Y,along.X);
            for(int i=0;i<count;i++)
            {
                float seed=Lattice(i+217,wake.Seed), roll=Lattice(i+1761,wake.Seed);
                float age=Frac(Lattice(i,301+wake.Seed)+view.Age*(1.86f+roll*1.39f));
                float cross=(2*seed-1)*(.58f+.59f*age)+.21f*age*MathF.Cos(age*4+10*roll);
                float loft=age*(1-age);
                Vector2 q=wake.Center+wake.Trail*age+
                    wake.Width*(cross*normal+new Vector2(.14f*age,-.96f*loft));
                float width=wake.Width*(.36f+.54f*age+.36f*roll);
                float strength=wake.Gain*loft*(.47f+.56f*seed);
                r.WindDistance(view.SceneZ(wake.Depth+wake.Drift*age+wake.Radius*(1.19f-.54f*age+cross)));
                float light=.61f+.24f*roll;
                r.WindMist(q.X,q.Y,along.X*width,along.Y*width,width*(.37f+.27f*roll),
                    light,light*.81f,light*.58f,strength);
                if (roll>.46f)
                {
                    float chip=Math.Clamp(wake.Width*.061f,.61f,3.6f);
                    r.DrawWindChip(q.X,q.Y,along.X*chip*2.3f,along.Y*chip*2.3f,chip,
                        .293f,.217f,.141f,strength*3,seed);
                }
            }
        }
    }
}
#endif
