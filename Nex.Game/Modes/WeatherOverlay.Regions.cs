#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;
using Nex.Engine;
namespace Nex.App;

internal sealed partial class WeatherOverlay
{
    // The map is static. One small CPU record per region, one terrain lookup per
    // precipitation pixel. Moving the camera never resets a region's water cycle.
    private WeatherState? _observed;
    private RegionSurface[]? _areas;
    private RegionSurface? _local;
    private Texture? _climateMask;
    private struct GroundWaterState { public float Wet,Cover,Pool,Power,Clock; }
    private sealed class RegionSurface(RegionalWeather region)
    {
        public readonly RegionalWeather Region=region;
        public GroundWaterState Soil;
        public SnowImprints? Tracks;
        public Vector2 Travel,Velocity;
        public float Left=float.PositiveInfinity,Right=float.NegativeInfinity;
        public float Top=float.PositiveInfinity,Bottom=float.NegativeInfinity;
        public void Include(float x,float y)
        {
            Left=Math.Min(Left,x);Right=Math.Max(Right,x+60);
            Top=Math.Min(Top,y);Bottom=Math.Max(Bottom,y+30);
        }
    }

    private void ClearRegions()
    {
        _observed=null;
        _areas=null;
        _local=null;
        _climateMask?.Dispose();
        _climateMask=null;
    }
    internal void SetLocalSky(WeatherState observed)
    {
        if(ReferenceEquals(observed,_observed))return;
        _observed=observed;
        if(_surfaceWorld?.Climates is not { Mixed:true } map)return;
        if(_areas==null)
        {
            _areas=new RegionSurface[map.All.Count];
            for(int i=0;i<_areas.Length;i++)_areas[i]=new(map.All[i]);
        }
        foreach(var area in _areas)
            if(ReferenceEquals(area.Region.Sky,observed)){_local=area;break;}
        _surfaceView=null;
        _poolBounds=null;
        ResetPoolContacts();
        ResetGlass();
        ResetLightning();
        _activeSplashes=_activeRipples=_activeHails=_activeDrops=_activeFlakes=0;
        _activeHeatPatches=_boltCount=_iceCount=0;
        _impactBudget=_waterBudget=0;
        _nextStrike=2.2f;
    }

    private bool ObservedTile(int x,int y)=>_local==null ||
        ReferenceEquals(_surfaceWorld!.Climates!.At(x,y),_local.Region);

    private Texture BuildClimateMask(GameWorld world)
    {
        int w=world.Width,h=world.Height;
        var data=new byte[checked(w*h*4)];
        for(int y=0;y<h;y++)
        for(int x=0;x<w;x++)
        {
            int i=y*w+x;
            if(_cells!=null && !_cells[i])continue;
            var region=world.Climates!.At(x,y);
            int level=world.LevelAt(x,y);
            data[4*i]=(byte)Math.Clamp(level,0,255);
            data[4*i+1]=(byte)(1+(int)region.Climate);
            data[4*i+3]=255;
            foreach(var area in _areas!)
                if(region==area.Region){area.Include(30*(x-y),15*(x+y-level));break;}
        }
        return Texture.FromPixels(w,h,data);
    }

    private float Accumulate(ref GroundWaterState m,WeatherType type,float strength,float dt,bool hot)
    {
        int snow = WeatherRules.SnowLevel(type), rain = WeatherRules.RainLevel(type);
        float deposition = snow < 0 ? 0 : (snow switch { 0 => .012f, 1 => .024f, 2 => .043f, _ => .066f }) * strength;
        float water = rain >= 0 ? (.08f + rain * .095f) * strength :
            type == WeatherType.Hail ? .13f * strength : 0f;
        float melt = snow >= 0 ? 0f : MathF.Min(m.Cover, dt * (hot ? .22f : .043f + .16f * water));
        m.Cover = Math.Clamp(m.Cover + dt * deposition - melt, 0, 1);
        float drying = hot ? .24f : .018f + .026f * Daylight;
        // Exposed meltwater evaporates more slowly while the ground is still cold.
        if (melt > 0 && !hot) drying *= .16f;
        m.Wet = Math.Clamp(m.Wet + .7f * melt + dt * (water - (water > 0 ? 0 : drying)), 0, 1);
        m.Pool = RainPools.Advance(m.Pool,hot?WeatherType.Heat:type,strength,dt,Daylight);
        m.Power = (rain+1)*.25f*strength;
        m.Clock += dt*2.4f*m.Power;
        return deposition;
    }

    private void UpdateGround(float dt,WeatherType type)
    {
        GroundWaterState state;
        if(_areas!=null && _local!=null)
        {
            foreach(var area in _areas)
            {
                var sky=area.Region.Sky;
                float added=Accumulate(ref area.Soil,sky.Type,sky.Intensity,dt,sky.HeatIntensity>.01f);
                AdvanceTracks(ref area.Tracks,area.Region.Climate==WeatherClimate.Snow,area.Soil.Cover,dt,added);
            }
            state=_local.Soil;
        }
        else
        {
            state=new(){Wet=_wet,Cover=_cover,Pool=_poolLevel,Clock=_poolClock};
            float deposit=Accumulate(ref state,type,_intensity,dt,_heatPower>.01f);
            AdvanceTracks(ref _plainTracks,SnowTerrain,state.Cover,dt,deposit);
        }
        _wet=state.Wet;_cover=state.Cover;
        _poolLevel=state.Pool;_poolClock=state.Clock;_rainPower=state.Power;
    }
}
#endif
