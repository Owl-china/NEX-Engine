#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public enum Seabed : byte { Sand, Mud, Gravel, Rock, Reef, Coral, Grass, Sandbar, Estuary, Trench, Sinkhole, SeaCave }
public enum MarineAccess : byte { Foot, HeavyFoot, Wheel, Track, Heavy, Miner, Amphibious, Hover, Ship, LargeShip }

public sealed partial class GameWorld
{
    public WaterDepthMap? Sea { get; private set; }

    // 地图地形、海拔与岸线就绪后一次性装配。潮汐只影响画面。
    public WaterDepthMap PrepareSea(bool[]? cells=null, Func<int,int,float?>? bank=null, bool warm=true,
        Func<int,int,bool>? warmAt=null,Func<float,float,float>? trenchDistance=null,DeepWaterSites? sites=null,
        OceanBands? bands=null)
        => Sea = new WaterDepthMap(this,cells,bank,warm,warmAt,trenchDistance,sites,bands);

    public bool IsBeach(int x,int y) => Sea?.KindAt(x,y)==WaterKind.Beach;
    public static MarineAccess AccessOf(Unit u)
    {
        if(u.Type=="sapc") return MarineAccess.Amphibious;
        if(u.IsHovering) return MarineAccess.Hover;
        if(u.IsNaval) return u.Type is "carrier" or "carr" or "dred" or "aegis" or "dest"
            ? MarineAccess.LargeShip : MarineAccess.Ship;
        if(!u.IsVehicle) return u.Type is "ggi" or "deso" or "shk" or "flakt"
            ? MarineAccess.HeavyFoot : MarineAccess.Foot;
        return u.Type switch {
            "harv" or "cmin" or "cmim" => MarineAccess.Miner,
            "apoc" or "mtnk" or "bfort" or "mcv" or "smcv" or "amcv" or "pcv" => MarineAccess.Heavy,
            "prism" or "htnk" or "ltnk" or "gtnk" or "ttnk" or "tnkd" or "sref" or "mirage" or "mgtk" or "v3" or "atech" => MarineAccess.Track,
            "amph" or "amphibious" => MarineAccess.Amphibious,
            _ => MarineAccess.Wheel
        };
    }

    public float SonarFactor(Unit target)
    {
        if(!target.IsSubmerged || Sea==null || !IsInside((int)target.X,(int)target.Y))return 1;
        return Sea[(int)target.X,(int)target.Y].Bed switch {
            Seabed.Trench or Seabed.Sinkhole or Seabed.SeaCave=>.65f, Seabed.Grass=>.8f, _=>1f
        };
    }

    // 自定义陆地场景可按车体方向和地面坡度返回速度系数。普通地图不设置。
    public Func<Unit,float>? GroundSpeedFactor { get; set; }

    public float SurfaceSpeed(Unit unit)
    {
        if(GroundSpeedFactor is {} factor && !unit.IsAircraft && !unit.IsNaval) return factor(unit);
        if(Sea==null || unit.IsAircraft || OnBridge(unit))return 1f;
        int x=(int)unit.X,y=(int)unit.Y;
        if(Sea.KindAt(x,y)==WaterKind.None)return 1f;
        var access=AccessOf(unit);
        var speed=Sea.Speed(x,y,access);
        if(access is MarineAccess.Ship or MarineAccess.LargeShip && !unit.IsSubmerged)
        {
            // 海流与风浪只改变航速，不移动静止舰艇。近岸流速衰减，大舰受风浪影响较小。
            var depth=Math.Clamp(Sea.DepthAt(unit.X,unit.Y)/4f,0,1);
            var wind=WindStrengthAt(unit.X,unit.Y);
            var (sx,sy)=WindForces.Direction(WindDirection);
            var (sin,cos)=MathF.SinCos(unit.BodyAngle);
            float alignment=sx*cos+sy*sin;
            float current=.055f*depth*MathF.Sin(.042f*unit.X+.059f*unit.Y+MatchSeconds*.032f);
            speed*=1f+current*sin+wind*(access==MarineAccess.Ship?.14f:.065f)*(alignment-.45f);
        }
        // 原图预置单位可能落在新禁入区，允许它缓慢驶离，寻路仍禁止驶入。
        return (speed>0 ? speed : .35f)*(unit.CurrentContact?.Thrust ?? 1);
    }
}

public sealed partial class WaterDepthMap
{
    public const int BeachWidth=5;
    private float _pondSpeed=1;

    // Called once for each cell of a closed, shallow basin at map load.
    // Never turn a dry, blocked or decorative tile into a path. Keep the
    // original depth vertices, channel edges and shoreline mask intact.
    public void MarkPond(int x,int y,float speed)
    {
        if(KindAt(x,y)==WaterKind.None)return;
        ref var tile=ref _tiles[y*_width+x];
        int row=(int)MathF.Ceiling(tile.Depth(.5f,.5f))+1;
        tile=tile with {Kind=WaterKind.Beach,Pond=true,BandRow=0,
            Bed=tile.Bed is Seabed.Gravel or Seabed.Mud or Seabed.Sandbar ? tile.Bed : Seabed.Sand,
            BeachRow=tile.OnBank?(byte)0:(byte)Math.Clamp(row,1,BeachWidth)};
        _pondSpeed=speed;
    }

    public static float PondImmersion(float bankDistance)
    {
        float t=Math.Clamp((bankDistance+.20f)/1.40f,0,1);
        return .84f*t*t*(3-2*t);
    }

    // 以格心为基准连续插值。最外排与浅海相接时保持浸水，回到岸上才降为零。
    public float WadingDepth(float x,float y)
    {
        int cx=(int)MathF.Floor(x),cy=(int)MathF.Floor(y);
        if(KindAt(cx,cy)!=WaterKind.Beach)return 0;
        float Sample(int a,int b)
        {
            var kind=KindAt(a,b);
            if(kind==WaterKind.None)return 0;
            if(kind!=WaterKind.Beach)return 1;
            var cell=this[a,b];
            if(cell.OnBank)return .16f;
            if(cell.Pond)return PondImmersion(cell.Depth(.5f,.5f)+.51f);
            return .26f+.74f*cell.BeachRow/BeachWidth;
        }
        int i=(int)MathF.Floor(x-.5f),j=(int)MathF.Floor(y-.5f);
        float u=x-i-.5f,v=y-j-.5f;
        return float.Lerp(float.Lerp(Sample(i,j),Sample(i+1,j),u),
            float.Lerp(Sample(i,j+1),Sample(i+1,j+1),u),v);
    }

    public WaterKind KindAt(int x,int y) =>
        (uint)x<_width && (uint)y<_height ? this[x,y].Kind : WaterKind.None;

    public float Speed(int x,int y,MarineAccess access)
    {
        if(Ice?.Blocked(x,y)==true)return 0;
        var kind=KindAt(x,y);
        if(kind==WaterKind.None || access==MarineAccess.Hover) return 1;
        var bed=this[x,y].Bed;
        if(kind!=WaterKind.Beach)
        {
            if(access==MarineAccess.LargeShip)
                return bed is Seabed.Reef or Seabed.Coral ? 0 : kind==WaterKind.Shallow ? .64f : 1;
            if(access==MarineAccess.Ship) return bed is Seabed.Reef or Seabed.Coral ? .55f : 1;
            return access==MarineAccess.Amphibious ? .82f : 0;
        }
        if(access is MarineAccess.Ship or MarineAccess.LargeShip) return 0;
        if(access==MarineAccess.Amphibious) return .9f;
        var speed=access switch {
            MarineAccess.Foot=>.65f, MarineAccess.HeavyFoot=>.50f, MarineAccess.Track=>.70f,
            MarineAccess.Heavy=>.55f, MarineAccess.Miner=>.60f, _=>.45f
        };
        if(this[x,y].Pond)return speed*_pondSpeed;
        return speed*(bed switch {
            Seabed.Mud=>.72f,
            Seabed.Gravel=>access is MarineAccess.Foot or MarineAccess.HeavyFoot ? .95f : .81f,
            Seabed.Rock=>access is MarineAccess.Wheel or MarineAccess.Heavy ? 0f : .78f,
            _=>1f
        });
    }

    // 连续的地质分区在世界坐标采样，存档、重开和缩放都不改变通路。
    private static float Geology(int x,int y) => .52f*MathF.Sin(x*.149f+y*.216f)
        +.34f*MathF.Sin(x*.271f-y*.158f+1.4f)+.14f*MathF.Cos(x*.59f+y*.41f);
    private Seabed BankType(float g) => g switch {
        < -.31f when Bands.Allows(WaterKind.Beach,Seabed.Gravel)=>Seabed.Gravel,
        > .48f when Bands.Allows(WaterKind.Beach,Seabed.Mud)=>Seabed.Mud, _=>Seabed.Sand
    };

    // 格心判定声呐区域，渲染在同一距离场上细分沟壁。
    private readonly Func<float,float,float>? _trenchDistance;
    public float TrenchDistanceAt(float x,float y) =>
        !Bands.Trenches || KindAt((int)MathF.Floor(x),(int)MathF.Floor(y))!=WaterKind.Coastal
            ? 2f : _trenchDistance?.Invoke(x,y) ?? TrenchDistance(x,y);

    // 沿有限断裂线段测距，宽度在两端间变化，分支共用起点。
    public static float FaultDistance(float u,float v,float x0,float y0,float r0,float x1,float y1,float r1,out float t)
    {
        float dx=x1-x0,dy=y1-y0;
        t=Math.Clamp(((u-x0)*dx+(v-y0)*dy)/(dx*dx+dy*dy),0,1);
        float a=u-x0-t*dx,b=v-y0-t*dy;
        return MathF.Sqrt(a*a+b*b)/float.Lerp(r0,r1,t);
    }

    private static float Fracture(float x,int seed)
    {
        static float Offset(int i,int salt)
        {
            uint z=unchecked((uint)i*0x9e3779b9u+(uint)salt*0x85ebca6bu);
            z=unchecked((z^(z>>16))*0x7feb352du);
            return (z>>8)*(2f/16777216)-1;
        }
        int k=(int)MathF.Floor(x);
        return float.Lerp(Offset(k,seed),Offset(k+1,seed),x-k);
    }

    public static float TrenchDistance(float x,float y)
    {
        float along=.96f*x-.28f*y,across=.28f*x+.96f*y;
        int band=(int)MathF.Round(across/43);
        float v=across-band*43;
        if(MathF.Abs(v)>17)return 2;
        float Axis(float a)=>-4.3f*MathF.Sin(.12f*a+1.075f*band)
            +2.45f*Fracture(a*.235f,band+31)+.83f*Fracture(a*.68f,band+9);
        float width=2.98f+1.12f*Fracture(along*.17f,band+77);
        float d=MathF.Abs(v-Axis(along))/width;
        // 每隔一段从主裂谷分出一次错动，第二折收尖。
        float root=32*MathF.Round((along+band*13)/32)-band*13;
        float u=along-root;
        if(u < -2 || u > 11)return d;
        float side=Fracture(root,band+45)>0 ? 1 : -1;
        float a=(v-Axis(root))*side;
        d=MathF.Min(d,FaultDistance(u,a,0,0,1.65f,4,5.6f,1.05f,out _));
        return MathF.Min(d,FaultDistance(u,a,4,5.6f,1.05f,9.5f,7.4f,.12f,out _));
    }

    // 每加一格礁石，原有航路都必须能沿八邻域绕过。按固定顺序检查已放置的礁石。
    private bool CanPlaceReef(int x,int y)
    {
        ReadOnlySpan<int> ring=[-1,-1, 0,-1, 1,-1, 1,0, 1,1, 0,1, -1,1, -1,0];
        int open=0, joins=0;
        bool previous=false,first=false;
        for(int i=0;i<16;i+=2)
        {
            int a=x+ring[i],b=y+ring[i+1];
            bool free=KindAt(a,b) is not (WaterKind.None or WaterKind.Beach)
                && this[a,b].Bed is not (Seabed.Reef or Seabed.Coral);
            if(i==0)first=free;
            if(free){open++;if(!previous)joins++;}
            previous=free;
        }
        if(first && previous)joins--;
        return open>=3 && joins<=1;
    }

    private void Classify(GameWorld world,bool[]? cells,Func<int,int,float?>? bank,bool warm,Func<int,int,bool>? warmAt,
        Func<int,int,bool>? shelf)
    {
        int height=_tiles.Length/_width;
        bool Valid(int x,int y)=> (uint)x<_width && (uint)y<height && (cells==null||cells[y*_width+x]);
        // 海床贴图和水色按相邻九格插值，边界留出一格，避免群落越过气候线。
        bool TemperateShelf(int x,int y)
        {
            if(!warm)return false;
            if(warmAt==null)return true;
            for(int j=y-1;j<=y+1;j++)
            for(int i=x-1;i<=x+1;i++)
                if(Valid(i,j) && !warmAt(i,j))return false;
            return true;
        }
        bool Flat(int x,int y,int a,int b)=>Valid(a,b) && world.LevelAt(x,y)==world.LevelAt(a,b);
        bool Land(int x,int y,int a,int b)=>Flat(x,y,a,b) && world.TerrainAt(a,b)==TerrainType.Clear
            && (bank==null || bank(a,b).HasValue);
        bool Wet(int x,int y,int a,int b)=>Flat(x,y,a,b) && world.TerrainAt(a,b)==TerrainType.Water;
        // 从第一排水格量起，陆侧潮线不计入宽度。
        var inner=new List<int>();
        for(int y=0;y<height;y++)
        for(int x=0;x<_width;x++)
        {
            if(!Valid(x,y))continue;
            int k=y*_width+x;
            var t=_tiles[k];
            if(t.Kind==WaterKind.None)
            {
                if(world.TerrainAt(x,y)==TerrainType.Clear && bank?.Invoke(x,y) is float distance && distance>-.52f)
                    _tiles[k]=t with {Kind=WaterKind.Beach,Bed=BankType(Geology(x,y)),OnBank=true};
                continue;
            }
            float d=t.Depth(.5f,.5f);
            if(d>=3.8f)continue;
            var g=Geology(x,y);
            var bed=g>.52f && Bands.Allows(WaterKind.Shallow,Seabed.Estuary) ? Seabed.Estuary : Seabed.Sand;
            if(d>=.85f){_tiles[k]=t with {Bed=bed};continue;}
            bool edge=Land(x,y,x-1,y)||Land(x,y,x+1,y)||Land(x,y,x,y-1)||Land(x,y,x,y+1);
            // 保留至少一条水路。狭水道、孤立水坑、峭壁和地图外缘不生成新渡口。
            bool open=(Wet(x,y,x-1,y)&&Wet(x,y,x+1,y)) || (Wet(x,y,x,y-1)&&Wet(x,y,x,y+1));
            bool room=(Land(x,y,x-1,y)&&Wet(x,y,x+1,y)&&Wet(x,y,x+2,y)&&Wet(x,y,x+3,y))
                || (Land(x,y,x+1,y)&&Wet(x,y,x-1,y)&&Wet(x,y,x-2,y)&&Wet(x,y,x-3,y))
                || (Land(x,y,x,y-1)&&Wet(x,y,x,y+1)&&Wet(x,y,x,y+2)&&Wet(x,y,x,y+3))
                || (Land(x,y,x,y+1)&&Wet(x,y,x,y-1)&&Wet(x,y,x,y-2)&&Wet(x,y,x,y-3));
            if(edge && open && room)
            {
                _tiles[k]=t with {Kind=WaterKind.Beach,Bed=BankType(g),BeachRow=1};
                inner.Add(k);
            }
            else _tiles[k]=t with {Bed=bed};
        }

        // 按原始岸线法向量取宽度。双岸各占最多五格，窄水道至少保留一格航道。
        void Extend(int x,int y,int dx,int dy)
        {
            if(!Land(x,y,x-dx,y-dy))return;
            int span=1;
            while(span<2*BeachWidth+1 && Wet(x,y,x+dx*span,y+dy*span))span++;
            if(span<4)return;
            int width=(span-1)/2;
            var bed=this[x,y].Bed;
            int start=y*_width+x,stride=dy*_width+dx;
            ref var next=ref _tiles[start+width*stride];
            for(int step=1;step<width;step++)
            {
                ref var outer=ref _tiles[start+step*stride];
                if(outer.Kind==WaterKind.Beach && outer.BeachRow<=step+1)continue;
                if(span==2*BeachWidth+1 && next.Kind!=WaterKind.Beach && outer.Bed==Seabed.Estuary)
                    next=next with {Bed=outer.Bed};
                int a=x+dx*step,b=y+dy*step;
                var material=bed==Seabed.Sand && Bands.Allows(WaterKind.Beach,Seabed.Sandbar) &&
                    MathF.Sin(.34f*a+.41f*b)+MathF.Cos(.21f*b-.47f*a)>=1.12f
                    ? Seabed.Sandbar : bed;
                outer=outer with {Kind=WaterKind.Beach,Bed=material,BeachRow=(byte)(step+1)};
            }
        }
        foreach(int k in inner)
        {
            int x=k%_width,y=k/_width;
            Extend(x,y,1,0);
            Extend(x,y,-1,0);
            Extend(x,y,0,1);
            Extend(x,y,0,-1);
        }
        GrowBands(shelf);
        // 先锁定分区，再分配海床。大陆架外保留无覆盖的基础水面。
        for(int k=0;k<_tiles.Length;k++)
        {
            ref var t=ref _tiles[k];
            // 河口只是一枚候选标记。极窄配置下，距岸不足四格也可能已越过陆架。
            if(t.Kind==WaterKind.Ocean && t.Bed!=Seabed.Sand)t=t with {Bed=Seabed.Sand};
            if(t.Kind is not (WaterKind.Shallow or WaterKind.Coastal))continue;
            int x=k%_width,y=k/_width;
            float d=t.Depth(.5f,.5f);
            float g=Geology(x,y);
            if(t.Kind==WaterKind.Coastal)
            {
                var bed=TrenchDistanceAt(x+.5f,y+.5f)<1 ? Seabed.Trench :
                    shelf==null && g>Bands.ShelfRockThreshold*.01f && Bands.Allows(t.Kind,Seabed.Rock) ? Seabed.Rock : Seabed.Sand;
                t=t with {Bed=bed};
                continue;
            }
            if(t.Bed==Seabed.Estuary)continue;
            if(d>1.7f && g<-Bands.CoralThreshold*.01f && CanPlaceReef(x,y))
            {
                bool coral=TemperateShelf(x,y);
                var reef=coral ? Seabed.Coral : Seabed.Reef;
                if(Bands.Allows(t.Kind,reef))t=t with {Bed=reef};
            }
            else if(d>1.7f && g>Bands.ShallowRockThreshold*.01f && Bands.Allows(t.Kind,Seabed.Rock))
                t=t with {Bed=Seabed.Rock};
            else if(d>.85f && .63f*MathF.Cos(.21f*x-.31f*y)+.37f*MathF.Sin(.32f*x+.22f*y)>Bands.GrassThreshold*.01f
                && Bands.Allows(t.Kind,Seabed.Grass) && TemperateShelf(x,y))
                t=t with {Bed=Seabed.Grass};
        }
    }
}
#endif
