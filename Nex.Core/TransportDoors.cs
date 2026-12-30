#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Nex.Core;

public enum DoorLayout { Rear, Sides }

public sealed record TransportSettings
{
    public static TransportSettings Active { get; private set; } = new();
    public bool Enabled { get; init; } = true;
    public bool RearQueue { get; init; } = true;
    public float QueueDistance { get; init; } = 1.65f;
    public float QueueGap { get; init; } = 1f;
    public float QueueArrival { get; init; } = .4f;
    public float QueueClearance { get; init; } = 1.25f;
    public float QueueRetry { get; init; } = .35f;
    public float BoardingDrawRange { get; init; } = 3.2f;
    internal bool UsesQueue => Enabled && RearQueue;
    public float Approach { get; init; } = .54f;
    public float Tolerance { get; init; } = .82f;
    public float TransferSeconds { get; init; } = .24f;
    public float WalkSpeedScale { get; init; } = 1f;
    public float LoadFlashSeconds { get; init; } = .18f;
    public float LoadFlashStrength { get; init; } = .78f;
    public float CushionInterval { get; init; } = .135f;

    internal static void Reset() => Active=new();
    internal static float Read(Dictionary<string,string> row,string key,float fallback,float min,float max) =>
        UnitRules.TryParseFloat(row,key,out float x) && float.IsFinite(x)?Math.Clamp(x,min,max):fallback;

    public TransportSettings Apply(Dictionary<string,string> row) => this with
    {
        Enabled=UnitRules.TryParseFlag(row,"Enabled",out bool on)?on:Enabled,
        RearQueue=UnitRules.TryParseFlag(row,"RearQueue",out bool rear)?rear:RearQueue,
        QueueDistance=Read(row,"QueueDistance",QueueDistance,1f,3f),
        QueueGap=Read(row,"QueueGap",QueueGap,.5f,3f),
        QueueArrival=Read(row,"QueueArrival",QueueArrival,.1f,1f),
        QueueClearance=Read(row,"QueueClearance",QueueClearance,.5f,2.5f),
        QueueRetry=Read(row,"QueueRetry",QueueRetry,.1f,2f),
        BoardingDrawRange=Read(row,"BoardingDrawRange",BoardingDrawRange,0,6f),
        Approach=Read(row,"Approach",Approach,.25f,1.2f),
        Tolerance=Read(row,"Tolerance",Tolerance,.4f,1.2f),
        TransferSeconds=Read(row,"TransferSeconds",TransferSeconds,0,.35f),
        WalkSpeedScale=Read(row,"WalkSpeedScale",WalkSpeedScale,.25f,3f),
        LoadFlashSeconds=Read(row,"LoadFlashSeconds",LoadFlashSeconds,0,.35f),
        LoadFlashStrength=Read(row,"LoadFlashStrength",LoadFlashStrength,0,1),
        CushionInterval=Read(row,"CushionInterval",CushionInterval,.07f,.6f)
    };
    internal static void Load(Dictionary<string,Dictionary<string,string>> sections)
    {
        if(sections.TryGetValue("TransportDoors",out var row))Active=Active.Apply(row);
    }
}

public readonly record struct TransportDoor(Vector2 Center, Vector2 Normal, float Offset)
{
    // 门位和接驳寻路使用原有的门口坐标。模型的显示偏移只由 RenderFootOffset 换算。
    internal static Vector2 FootOffset(Unit p) => p.IsVehicle?Vector2.Zero:new Vector2(.5f);
    public static Vector2 Rear(Unit host)
    {
        var (sin,cos)=MathF.SinCos(host.BodyAngle);
        return new(-cos,-sin);
    }
    internal static bool Aligned(Vector2 direction,Vector2 axis) =>
        Vector2.Dot(direction,axis)>=.90f*direction.Length();
    public Vector2 Port => Center + Normal*Offset;
    public Vector2 Approach => Port + Normal*TransportSettings.Active.Approach;
    public static bool SideDoors(Unit host) =>
        (UnitRules.Get(host.Type)?.Door ?? (host.IsHelicopter ? DoorLayout.Sides : DoorLayout.Rear))==DoorLayout.Sides;

    internal static TransportDoor Custom(Unit host,Vector3 p)
    {
        var (sn,cs)=MathF.SinCos(host.BodyAngle);
        var local=new Vector2(cs*p.X-sn*p.Y,sn*p.X+cs*p.Y);
        return new(new(host.X,host.Y),Vector2.Normalize(local),local.Length());
    }
    public static TransportDoor For(Unit host, Vector2 from, bool opposite=false)
    {
        if(ModelLayout.For(host.ProfileType)?.Points[ModelLayout.Board] is {Count:>0} points)
        {
            var best=Custom(host,points[0]);float score=float.PositiveInfinity;
            foreach(var p in points)
            {
                var d=Custom(host,p);
                float dist=Vector2.DistanceSquared(from,d.Approach);
                if(dist<score){score=dist;best=d;}
            }
            return best;
        }
        return Default(host,from,opposite);
    }
    internal static TransportDoor Default(Unit host,Vector2 from,bool opposite)
    {
        var center=new Vector2(host.X,host.Y);
        bool sides=SideDoors(host);
        var rear=Rear(host);
        var axis=sides?new Vector2(rear.Y,-rear.X):rear;
        if(sides && (Vector2.Dot(from-center,axis)<0 ^ opposite))axis=-axis;
        float offset=UnitRules.Get(host.Type)?.DoorOffset ?? (host.IsNaval?.94f:sides?.45f:.57f);
        return new(center,axis,offset);
    }
}

public sealed partial class Unit
{
    private Vector2 _doorFrom, _doorTo, _portLocal;
    private float _doorFootOffset;

    // 世界坐标已经是连续的地面落点。仅海空载具保留原有的甲板和飞行投影基准。
    internal bool IsGroundVehicle => IsVehicle && !IsNaval && !IsAircraft;
    private float FootOffset => IsVehicle && !IsGroundVehicle ? .5f : 0f;

    // 单位是一个格高。进出舱仅对画面做插值，不改寻路、舱门预约或单位坐标。
    public float RenderFootOffset(float fraction)
    {
        if (!WalkingDoor) return FootOffset;
        float t = DoorProgress(fraction);
        return float.Lerp(FootOffset, _doorFootOffset, _enteringHost == null ? 1 - t : t);
    }
    public bool WalkingDoor => _transferLeft>0 && (ShowingEntry || !IsLoaded && !IsDead && _enteringHost==null);
    public float DoorWalkTime => _transferTime-_transferLeft;
    private float _lastTransferStep;
    private float _transferLeft, _transferTime, _flashLeft;
    private Unit? _enteringHost;
    private bool _turningRamp;
    public bool ShowingEntry => IsLoaded && _enteringHost is { IsDead:false, IsLoaded:false } && !IsDead && _transferLeft>0;
    // EnterTransport 会先清空候乘指令，进舱插值结束前仍由同一个载具遮挡。
    public Unit? BoardingHost => ShowingEntry ? _enteringHost :
        !IsDead && !IsLoaded && BoardingTransport is { IsDead:false, IsLoaded:false } host ? host : null;
    public float LoadFlash => _flashLeft<=0 || IsDead || IsLoaded ? 0 :
        TransportSettings.Active.LoadFlashStrength * Math.Clamp(_flashLeft/Math.Max(.001f,TransportSettings.Active.LoadFlashSeconds),0,1);

    internal void AdvanceTransfer(float dt)
    {
        _turningRamp=false;
        if (_flashLeft>0) _flashLeft-=dt;
        if (_transferLeft<=0) return;
        _lastTransferStep=dt;
        if ((_transferLeft-=dt)<=0 || IsDead || IsLoaded!=(_enteringHost!=null))
        {
            _transferLeft=0;
            _enteringHost=null;
        }
    }

    // 船尾朝外海时原地转艇，让坡道对着可站立的岸点。整船每个逻辑步最多转一次。
    internal bool FaceRampToShore(TransportDoor door,Vector2 landing,float dt)
    {
        if(_turningRamp || State==UnitState.Moving)return false;
        var direction=landing-door.Center;
        if(TransportDoor.Aligned(direction,door.Normal))return true;
        _turningRamp=true;
        float delta=MathF.Atan2(direction.Y,direction.X)-MathF.Atan2(door.Normal.Y,door.Normal.X);
        _bodyAngle=RotateTowards(_bodyAngle,_bodyAngle+delta,_bodyStepRate*dt);
        return false;
    }

    // 逻辑位置一次性入舱或占据合法落点，画面只补齐最后一段跨过舱门的行程。
    internal void ThroughDoor(Unit host, TransportDoor door, Vector2 ground, bool entering)
    {
        if (entering) host._flashLeft=TransportSettings.Active.LoadFlashSeconds;
        var cfg=TransportSettings.Active;
        _lastTransferStep=0;
        if(entering)
            _portLocal=Vector2.Transform(door.Port-door.Center,Matrix3x2.CreateRotation(-host.BodyAngle));
        var offset = TransportDoor.FootOffset(this);
        _doorFootOffset = host.FootOffset - offset.Y;
        var port = door.Port + offset;
        _doorFrom=entering?ground:port;
        _doorTo=entering?port:ground;
        // 以乘员本身的格速走完最后一段。卸载落点被同伴占用时，远一些的位置相应多走几步。
        var path=_doorTo-_doorFrom;
        float speed=Math.Max(.01f,_baseSpeed*RankSpeed*cfg.WalkSpeedScale);
        _transferTime=_transferLeft=cfg.Enabled && cfg.TransferSeconds>0
            ? Math.Max(cfg.TransferSeconds,path.Length()/speed) : 0;
        _enteringHost=entering && _transferTime>0 ? host:null;
        if(cfg.Enabled && path.LengthSquared()>1e-6f) SetBodyAngle(MathF.Atan2(path.Y,path.X));
    }

    private float DoorProgress(float fraction) =>
        Math.Clamp(1 - (_transferLeft + (1 - fraction) * _lastTransferStep) / _transferTime, 0, 1);

    private (float X,float Y) DoorPosition(float fraction)
    {
        float u = DoorProgress(fraction);
        var end=_doorTo;
        if(_enteringHost is {} host)
        {
            // 进舱期间载具可转向。出口一旦离车就固定在下车瞬间的位置。
            var (x,y)=host.RenderPosition(fraction);
            end=new Vector2(x,y)+Vector2.Transform(_portLocal,Matrix3x2.CreateRotation(host.BodyAngle));
            end+=TransportDoor.FootOffset(this);
        }
        var p=Vector2.Lerp(_doorFrom,end,u);
        if(_enteringHost==null) p+=new Vector2(X,Y)-_doorTo;
        return (p.X,p.Y);
    }
}

public sealed partial class GameWorld
{
    private static TransportDoor Entrance(Unit host,Unit passenger) =>
        TransportDoor.For(host,new Vector2(passenger.X,passenger.Y)-TransportDoor.FootOffset(passenger));

    private bool RampReady(Unit host,Unit passenger,TransportDoor door,Vector2 landing,float dt) =>
        !TransportSettings.Active.Enabled || !host.IsNaval || !host.IsHovering ||
        TransportDoor.SideDoors(host) || CanStepOntoShip(passenger,host) ||
        host.FaceRampToShore(door,landing,dt);

    private bool AtDoor(Unit p,Unit host)
    {
        var door=Entrance(host,p);
        var pos=new Vector2(p.X,p.Y);
        var delta=pos-door.Center;
        // 水上接驳保留岸边可达距离，绝不派地面乘客走进水格。
        if (host.IsNaval && !CanStepOntoShip(p,host))
            return delta.LengthSquared()<=BoardingRange*BoardingRange;
        float r=TransportSettings.Active.Tolerance;
        var local=pos-(TransportSettings.Active.UsesQueue ? Vector2.Zero : TransportDoor.FootOffset(p));
        return Vector2.Dot(local-door.Center,door.Normal)>0 &&
            (Vector2.DistanceSquared(local,door.Approach)<=r*r || Vector2.DistanceSquared(local,door.Port)<=r*r);
    }

    // 岸点与队位使用相同的滩涂代价，避免把能涉水的乘员派到更深的一排。
    private float BeachPenalty(Vector2 pos)
    {
        int x=(int)pos.X, y=(int)pos.Y;
        return Sea is {} sea && sea.KindAt(x,y)==WaterKind.Beach
            ? 2.1f*sea[x,y].BeachRow+1.35f*sea.DepthAt(pos.X,pos.Y) : 0;
    }

    // 只在装卸时搜索。沿用地形、载具占格和步兵 2×2 小格判定。两侧门分别评估。
    private bool DoorLanding(Unit host,Unit p,bool boarding,out TransportDoor chosen,out (float X,float Y) point)
    {
        chosen=default;
        point=default;
        var from=new Vector2(p.X,p.Y);
        bool sides=TransportDoor.SideDoors(host);
        bool shore=host.IsNaval && !CanStepOntoShip(p,host);
        var shift=shore || boarding && TransportSettings.Active.UsesQueue ? Vector2.Zero : TransportDoor.FootOffset(p);
        int n=p.IsVehicle?1:2, radius=BoardingSearchRadius*n;
        int cx=(int)host.X*n, cy=(int)host.Y*n;
        float best=float.PositiveInfinity;
        var custom=ModelLayout.For(host.ProfileType)?.Points[boarding?ModelLayout.Board:ModelLayout.Exit];
        int total=custom is {Count:>0}?custom.Count:(sides?2:1);
        for(int side=0;side<total;side++)
        {
            var door=custom is {Count:>0}?TransportDoor.Custom(host,custom[side]):TransportDoor.Default(host,from,side!=0);
            var approach=door.Approach+shift;
            for(int j=cy-radius;j<=cy+radius+n-1;j++)
            for(int i=cx-radius;i<=cx+radius+n-1;i++)
            {
                if((uint)i>=Width*n || (uint)j>=Height*n)continue;
                var pos=new Vector2((i+.5f)/n,(j+.5f)/n);
                var delta=pos-door.Center;
                if(i/n==cx/n && j/n==cy/n)continue;
                // 下车点必须在门外，避免侧门下车时横着穿过车体。
                if(!shore && Vector2.Dot(delta-shift,door.Normal)<=(boarding?0:door.Offset))continue;
                if(boarding && shore && delta.LengthSquared()>BoardingRange*BoardingRange)continue;
                float cost=Vector2.DistanceSquared(pos,approach);
                if(shore)
                {
                    // 宽潮滩最外排虽然可通行，画面上仍在水里。优先对准干滩，避免落在艇底。
                    float gap=delta.Length()-(door.Offset+(p.IsVehicle?1.05f:.72f));
                    cost=.13f*cost+gap*gap;
                    cost+=BeachPenalty(pos);
                }
                if(boarding && !shore && cost>TransportSettings.Active.Tolerance*TransportSettings.Active.Tolerance)continue;
                if(boarding)cost+=.24f*Vector2.Distance(pos,from);
                if(cost>=best || !AllowsMover(i/n,j/n,p))continue;
                if(!p.IsVehicle && (HasVehicleAt(i/n,j/n) ||
                    (HasInfantryAtSubCell(i,j) && !(boarding && (int)(p.X*n)==i && (int)(p.Y*n)==j))))continue;
                if(IsBlockedByOtherUnit(p,pos.X,pos.Y,out _))continue;
                point=(pos.X,pos.Y);
                chosen=door;
                best=cost;
            }
        }
        return float.IsFinite(best);
    }
}
#endif
