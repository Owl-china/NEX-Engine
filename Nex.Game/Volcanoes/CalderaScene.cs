#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using Nex.Core;
using Nex.Engine;
using static System.MathF;
using V=System.Numerics.Vector2;
using P=System.Numerics.Vector3;

namespace Nex.App;

public sealed partial class Ra2Game
{
    CalderaLandscape? _frontierCaldera;
    readonly List<(int X,int Y)> _volcanoPatrol=new();
    readonly HashSet<(int X,int Y)> _volcanicApron=new();
    int _lavaView;
    bool InVolcanoApron(int x,int y)=>_frontierCaldera!=null && _volcanicApron.Contains((x,y));

    void NextLavaView()
    {
        var land=_frontierCaldera!;
        var s=land.Settings;
        // Local centres and horizontal spans, using the same frame as Bed.
        // Skip missing formations and return to the regular map anchor.
        while(true)
        {
            (float u,float v,float span)=++_lavaView switch
            {
                1 when s.Caldera=>(-408,13,666),
                2 when s.Arch=>(-134,223,628),
                3 when s.Shelf=>(9,74,575),
                4 when s.Cascades || s.Columns=>(291,36,747),
                5 when s.Sulphur || s.Obsidian=>(398,211,553),
                6=>(87,240,513),
                _=>(0,0,0)
            };
            if(span==0 && _lavaView<=6)continue;
            if(span==0){FocusFrontier(4);return;}
            float extent=span*land.Anchor.Scale;
            _zoom=Math.Clamp(Min(SidebarLeft/extent,Height/(extent*.6f)),.55f,4);
            var (x,y)=FrontierPeak;
            FocusPosition(x,y,SidebarLeft*.50f);
            _cameraX+=u*land.Anchor.Scale*Zoom;
            _cameraY+=v*land.Anchor.Scale*Zoom;
            ClampCamera();
            return;
        }
    }

    float FrontierLavaTime=>_elapsed*(_frontierRules.LavaRate/15f);

    void PrepareCaldera()
    {
        var settings=_volcanic?.Geology??CalderaRules.Load();
        if(!settings.Enabled || !settings.Frontier)return;
        var land=_frontierCaldera=CalderaLandscape.ForFrontier(settings,GraphicsQuality.Active,_frontierRules,
            VolcanicRules.Loaded.Glow,Ember?.FixedLight==true);
        land.Prepare();
        if(Ember?.Battle!=null)return;
        var (vx,vy)=FrontierPeak;
        if(Ember==null)
        foreach(var cell in _map!.Tiles)
        {
            int x=cell.X,y=cell.Y;
            var q=land.Local((x-vx-y+vy)*30,(x-vx+y-vy)*15);
            if(land.InApron(q.X,q.Y))_volcanicApron.Add((x,y));
            if(!FrontierMap.KeepClear(x,y) && land.Blocks(q.X,q.Y) && _world.TerrainAt(x,y)!=TerrainType.Water)
                _world.FillTerrain(x,y,1,1,TerrainType.Rock);
        }
        // Reassign only existing tanks and only to dry, passable cells.
        // No extra units, credits, damage or changes to the simulation clock.
        for(int i=0;i<9 && _volcanoPatrol.Count<settings.Patrol;i++)
        {
            int a=(int)Round(12*land.Anchor.Scale)+i%3,b=(int)Round(9*land.Anchor.Scale)-i%3+i/3;
            int x=vx+a,y=vy+b;
            if(_world.IsInside(x,y) && _world.IsPassable(x,y) && !_world.HasUnitAt(x,y)
                && _world.TerrainAt(x,y)!=TerrainType.Water)_volcanoPatrol.Add((x,y));
        }
    }

    bool ApplyMagmaAmbient(float red,float green,float blue)
    {
        // The emission pass also works with the legacy ambient curve.
        if(!UseSun && Ember?.TintFixedRock!=true)return false;
        Vector4 area;
        if(_volcanic is { ActiveGlow:>0 } v)area=new(0,0,0,v.ActiveGlow);
        else if(InFrontier && _frontierCaldera is {} a && _frontierRanges[0] is {} range)
        {
            var (x,y)=FrontierOrigin(range);
            if(!a.Visible(x,y,Zoom,Width,Height) || a.Glow<=0)return false;
            area=new(x,y,1/(Zoom*a.Anchor.Scale),a.Glow);
        }
        else return false;
        Renderer.Sunlight(CaptureLighting(),new(red,green,blue,-1),area,default);
        return true;
    }

    UnitLight MagmaLight(UnitLight light,float x,float y)
    {
        if(_frontierCaldera is {} a)
        {
            var peak=FrontierPeak;
            float dx=x-peak.X-.5f,dy=y-peak.Y-.5f;
            light=a.Illuminate(light,(dx-dy)*30,(dx+dy)*15,FrontierLavaTime);
        }
        if(_volcanic!=null)
            return _volcanic.Illuminate(light,(x-y)*30,(x+y-1)*15-_volcanic.Origin);
        return light;
    }
}

internal sealed partial class CalderaLandscape
{
    internal static CalderaLandscape ForFrontier(CalderaRules settings,GraphicsQuality quality,
        FrontierRules rules,int glow,bool fixedLight)=>new(settings,quality,rules.Seed,
            new(0,0,rules.VolcanoScale/60f),glow*.01f,fixedLight);

    internal float Glow=>glow;
    internal UnitLight Illuminate(UnitLight light,float x,float y,float time)
    {
        var p=Local(x,y);
        if(p.X<Left || p.X>Left+Width || p.Y<Top || p.Y>Top+Height)return light;
        float d=Lake(p.X,p.Y);
        float dx=Lake(p.X-4,p.Y)-Lake(p.X+4,p.Y);
        float dy=Lake(p.X,p.Y-2)-Lake(p.X,p.Y+2);
        if(Settings.Caldera)
        {
            float rim=ConeRadius(p.X,p.Y)+86;
            if(rim<d)
            {
                d=rim;
                dx=Cone.X-p.X;dy=2*(Cone.Y-p.Y);
            }
        }
        return Reflect(light,p,d,new(dx,dy),Settings,time,glow);
    }

    internal static UnitLight Reflect(UnitLight light,V p,float distance,V toward,CalderaRules settings,float time,float glow)
    {
        if(!settings.Enabled || settings.Bounce<=0 || glow<=0 || distance>=settings.Range)return light;
        var ray=toward.LengthSquared()<.0001f?V.UnitX:V.Normalize(toward);
        float influence=Sq(Sat(1-Sq(Max(0,distance)/settings.Range)));
        var bank=p+new V(ray.X,ray.Y*.5f)*Max(0,distance);
        float wave=CalderaRules.Pulse(bank.X,bank.Y,time);
        float power=glow*settings.Bounce*influence*(.045f+wave*1.45f);
        var incident=P.Normalize(new P(ray.X+ray.Y,ray.Y-ray.X,.70f+.21f*wave));
        var color=P.Min(new P(1.5f),light.Radiance+new P(1,.245f,.041f)*power);
        var direction=light.LocalDirection*light.Radiance.Length()+incident*power;
        return light with
        {
            Radiance=color,
            LocalDirection=direction.LengthSquared()>1e-7f?P.Normalize(direction):light.LocalDirection,
            Melt=power>light.Melt.X?new V(power,.039f*bank.X+.055f*bank.Y+2.16f*time):light.Melt
        };
    }
}

internal sealed partial class TemperateView
{
    private int TileBytes=>volcanicGround?.ThermalBanks==true?8:4;

    // Keep the usual exact-length buffers for other terrain types. Only
    // coastal surfaces with a live level or light require a second plane.
    private System.Buffers.ArrayPool<byte> SurfacePool(int factor)
        =>volcanicGround?.ThermalBanks==true ? BankBuffers.At(factor):PixelPool(factor);
    static class BankBuffers
    {
        static System.Buffers.ArrayPool<byte> Create(int f)=>System.Buffers.ArrayPool<byte>.Create(8*W*H*f*f,6);
        static readonly System.Buffers.ArrayPool<byte> low=Create(1),mid=Create(2),high=Create(4);
        internal static System.Buffers.ArrayPool<byte> At(int f)=>f switch
        {
            1=>low,2=>mid,4=>high,_=>throw new ArgumentOutOfRangeException(nameof(f))
        };
    }
    void PaintSurface(SpriteRenderer renderer,Texture image,float x,float y,int i,int j,float size,
        Texture? previous=null,float blend=1)
    {
        float left=x+i*size,top=y+j*size;
        if(volcanicGround?.ThermalBanks!=true)
        {
            renderer.DrawGround(image,left,top,size,size);
            return;
        }
        if(!volcanicGround.DrawBank(renderer,image,new(left,top,size,size),
            new(i*W,j*H-volcanicGround.Origin,W,H),previous,blend))
            renderer.DrawRegion(image,0,0,image.Width,image.Height/2,left,top,size,size);
    }
}

internal sealed partial class VolcanicTerrain
{
    internal CalderaRules.Site? SecondarySite=>caldera?.Anchor;
    internal bool ThermalBanks=>geology.Enabled && (geology.Bounce>0 || geology.Tide>0);
    internal bool DrawBank(SpriteRenderer r,Texture image,Vector4 rect,Vector4 bounds,Texture? previous,float blend)
    {
        float t=Activity.FlowTime;
        return r.DrawLavaBank(image,rect,bounds,t,geology.Level(t),geology.Bounce*Luminosity,previous,blend);
    }

    internal float ActiveGlow=>geology.Enabled?Luminosity:0;
    readonly CalderaRules geology;
    readonly CalderaLandscape? caldera;

    CalderaLandscape? SecondaryVent()
    {
        if(Layout!=null || !geology.Enabled || Rules.Contours.Length>0 && Rules.Title!="烬脊裂谷")return null;
        var site=Rules.Title=="烬脊裂谷"?geology.Rift:geology.Islands;
        if(site.Scale<=0)return null;
        var land=new CalderaLandscape(geology,quality,Rules.Seed,site,Rules.Glow*.01f);
        // Reject placements that cross an existing cliff or an open channel.
        for(int j=-32;j<=432;j+=24)
        for(int i=-697;i<=656;i+=30)
            if(land.Blocks(i,j) && Distance(site.X+i*site.Scale,site.Y+j*site.Scale)<Rules.Margin+4)return null;
        return land;
    }

    bool InCaldera(float x,float y,float extra=0)
    {
        if(Layout!=null)return Layout.ClearOfFeatures(x,y,extra,peakScale);
        if(caldera==null)return false;
        V p=caldera.Local(x,y);
        return Abs(p.X)<683+extra && p.Y> -37-extra && p.Y<427+extra;
    }

    internal UnitLight Illuminate(UnitLight light,float x,float y)
    {
        if(!geology.Enabled || geology.Bounce<=0)return light;
        float t=Activity.FlowTime;
        if(caldera!=null)light=caldera.Illuminate(light,x,y,t);
        float d=Distance(x,y);
        if(d>=geology.Range)return light;
        return CalderaLandscape.Reflect(light,new(x,y),d,
            new(Distance(x-6,y)-Distance(x+6,y),Distance(x,y-3)-Distance(x,y+3)),
            geology,t,Luminosity);
    }
}
#endif
