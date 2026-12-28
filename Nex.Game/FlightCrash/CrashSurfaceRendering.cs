using System;
using System.Numerics;
using Nex.Core;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // 与撒点共用的判定器。排除画质、素材可用性和屏幕可见性的影响。
    private bool? CrashTreeAt(int x,int y)
    {
#if NEX_BETA
        if (InFrontier) return FrontierTree(x,y);
        if (_weatherLab && _map != null)
        {
            if (_earth!=null)
            {
                var biome=_earth.Cell(x,y);
                if (biome==EarthMap.Biome.Ice) return null;
                return ClusterNoise(x,y)>.49f && Hash01(x*3+11,y*5+17)<EarthMap.Density(biome);
            }
            if (Math.Abs(x-WeatherLabMap.Center)<=7 && Math.Abs(y-WeatherLabMap.Center)<=9) return null;
            return ClusterNoise(x,y)>.52f && Hash01(x*3+11,y*5+17)<WeatherLabMap.TreeDensity(x,y);
        }
#endif
        return TryPickTree(x,y,_mapSize);
    }

#if NEX_BETA
    private GameWorld? _crashConnected;
    private void ConnectCrashSurfaces()
    {
        if (ReferenceEquals(_crashConnected,_world)) return;
        _crashConnected=_world;
        _world.SetCrashTerrain((x,y)=>GroundLevel(x,y)*.5f,CrashBiome);
    }

    private CrashSurfaceKind CrashBiome(int x,int y)
    {
        if (_world.TerrainAt(x,y)==TerrainType.Decoration && CrashTreeAt(x,y)==true)
            return CrashSurfaceKind.Forest;
        if (_weatherLab)
            return TerrainZoneAt(x,y) switch
            {
                ZoneDesert => CrashSurfaceKind.Sand,
                ZoneSnow => CrashSurfaceKind.Snow,
                _ => CrashSurfaceKind.Ground
            };
        return _theater.Extension switch
        {
            ".des" => CrashSurfaceKind.Sand,
            ".sno" => CrashSurfaceKind.Snow,
            _ => CrashSurfaceKind.Ground
        };
    }

    // 只有附加颗粒读取画质。主水圈、着地点和尘雾轮廓各档都保留。
    private bool DrawCrashContact(Unit unit)
    {
        var contacts=unit.CrashContacts;
        float z=Zoom;
        for (int k=0;k<contacts.Count;++k)
        {
            var c=contacts[k];
            float age=(_world.MatchSeconds-c.StartTime)/c.Duration;
            if (age<0 || age>=1) continue;
            var p=c.Point;
            var (px,py)=TileToScreen(p.X,p.Y);
            px+=TileWidth*.5f*z;
            py+=TileHeight*(.5f-p.Z)*z-GroundLift(p.X,p.Y);
            float fade=1-age;
            var (r,g,b)=(c.Tint.X,c.Tint.Y,c.Tint.Z);
            bool water=c.Kind==CrashSurfaceKind.Water;
            bool sparks=c.Kind is CrashSurfaceKind.Deck or CrashSurfaceKind.Building;
            if (water)
            {
                float radius=(13+64*MathF.Sqrt(age))*z;
                float x=px+radius,y=py;
                for (int j=1;j<=32;j++)
                {
                    float a=MathF.Tau*j/32;
                    float nx=px+radius*MathF.Cos(a),ny=py+radius*.48f*MathF.Sin(a);
                    Renderer.DrawLine(x,y,nx,ny,z*1.65f,r,g,b,fade*.74f);
                    x=nx;
                    y=ny;
                }
            }
            else if (sparks)
                Renderer.FillGlow(px,py,27*z*fade,14*z*fade,r,g,b,.78f*fade);
            else
            {
                float size=(11+age*42)*z;
                Renderer.FillGlow(px,py-age*9*z,size,size*.5f,r,g,b,.62f*fade);
            }
            int count=GraphicsQuality.Active.ParticleCount(c.Particles);
            for(int j=0;j<count;++j)
            {
                float a=j*2.399963f+k;
                float magnitude=.45f+.55f*Hash01(j+unit.Id,k*37);
                float length=age*(water ? 55 : 45)*magnitude*z;
                float dx=MathF.Cos(a)*length,dy=MathF.Sin(a)*length*.5f;
                float h=(water ? 42 : 24)*z*magnitude*4*age*fade;
                if (sparks)
                    Renderer.DrawLine(px+dx*.85f,py+dy*.85f-h,px+dx,py+dy-h,z,r,g,b,fade);
                else
                {
                    float size=(water ? 2 : 4+10*age)*magnitude*z;
                    Renderer.FillGlow(px+dx,py+dy-h,size,size*.8f,r,g,b,fade*.67f);
                }
            }
        }
        return !unit.CrashInWater || unit.CrashFloatScale>0;
    }
#endif
}
