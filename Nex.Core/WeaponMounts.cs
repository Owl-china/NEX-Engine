#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
namespace Nex.Core;

public sealed partial class AlliedPresentation
{
    private readonly Dictionary<(string Type,string Slot),FireOffset?> mounts=new();
    private readonly Dictionary<(string Type,string Id),string> slots=new();
    private string? MountField(string type,string key) => Field("WeaponPorts",type+"."+key)
        ?? Field(type,key) ?? ArtField(ArtId(type),key);
    private readonly Dictionary<string,float> pivots=new(StringComparer.OrdinalIgnoreCase);
    // 只为注册的实测炮口附上随车身旋转的座圈偏移。替换炮口时旧映射自动失效。
    private readonly Dictionary<string,(FireOffset[] Tips,Vector2 Pivot)> anchored=new(StringComparer.OrdinalIgnoreCase);
    public void RegisterAnchoredBarrel(string type, FireOffset tip, Vector2 pivot)
    {
        var tips=new[]{tip};
        RegisterBarrels(type,tips);
        anchored[type]=(tips,pivot);
    }
    public float TurretPivot(string type)
    {
        if(!WeaponEffects)return 0;
        if(pivots.TryGetValue(type,out float known))return known;
        return pivots[type]=Math.Clamp(Scalar(MountField(type,"TurretOffset"))??0,-2048,2048)/256f;
    }
    public System.Numerics.Vector3 TurretPosition(string type)
    {
        var original=new System.Numerics.Vector3(TurretPivot(type),0,0);
        return ModelLayout.For(type)?.Mount(ModelLayout.Turret,original)??original;
    }
    public static System.Numerics.Vector3 BarrelPosition(string type)=>
        ModelLayout.For(type)?.Mount(ModelLayout.Barrel)??default;
    public FirePoint SitePivot(Structure site)
    {
        var point=new FirePoint(site.CenterX-.5f,site.CenterY-.5f,0,0,site.CenterX,site.CenterY);
        if(Pair(Field("WeaponSiteMounts",site.Type),out float x,out float y))
            return point with {PixelX=x,Lift=y};
        return point;
    }
    private static bool Pair(string? value,out float x,out float y)
    {
        x=y=0;
        if(value==null || Split(value) is not [var a,var b] || Scalar(a) is not {} u || Scalar(b) is not {} v)return false;
        x=Math.Clamp(u,-2048,2048);
        y=Math.Clamp(v,-2048,2048);
        return true;
    }
    private FireOffset? Offset(string type,string slot)
    {
        var key=(type,slot);
        if(mounts.TryGetValue(key,out var cached))return cached;
        string? text=MountField(type,slot.StartsWith("AlternateFLH",StringComparison.Ordinal)?slot:slot+"FLH");
        if(text==null||Split(text) is not [var f,var l,var h] ||
            Scalar(f) is not {} forward || Scalar(l) is not {} lateral || Scalar(h) is not {} height)
            return mounts[key]=null;
        // FLH is expressed in leptons (1/256 of a map cell); Z is projected into screen pixels.
        float scale=SettingNumber("HeightPerCell",36.742f,1,256);
        return mounts[key]=new FireOffset(Math.Clamp(forward/256,-8,8),Math.Clamp(lateral/256,-8,8),
            Math.Clamp(height/256,-8,8)*scale);
    }

    private string Slot(Unit unit,WeaponStyle profile,bool secondary)
    {
        string type=unit.Type,id=profile.Id??"";
        if(secondary)return "SecondaryFire";
        if(slots.TryGetValue((type,id),out var key))return key;
        string actor=Field("WeaponActors",type)??Field("AlliedActors",type)??UnitRules.ActorSection(type)
            ??InfantryRules.ActorSection(type)??type;
        bool Matches(string k) => id.Length>0 && id.Equals(Field(actor,k),StringComparison.OrdinalIgnoreCase);
        if(Matches("Secondary")||Matches("EliteSecondary"))key="SecondaryFire";
        else
        {
            key="PrimaryFire";
            // The turret sprite index (IfvMode) is NOT the weapon number.
            if(values.TryGetValue(actor,out var row))
            foreach(var (k,v) in row)
            {
                if(id.Length==0 || !v.Equals(id,StringComparison.OrdinalIgnoreCase))continue;
                string normal=k.StartsWith("Elite",StringComparison.OrdinalIgnoreCase)?k[5..]:k;
                if(!normal.StartsWith("Weapon",StringComparison.OrdinalIgnoreCase) ||
                    !int.TryParse(normal.AsSpan(6),out int n) || n<=0)continue;
                key="Weapon"+n;
                break;
            }
        }
        return slots[(type,id)]=key;
    }
    private float UnitBase(Unit u)
    {
        float lift=u.IsAirTarget?u.Altitude*CellPixels:u.ExternallyLifted?u.RenderWindHeight(1):0;
        if(!u.IsVehicle)lift+=CellPixels*.5f;
        if(u.IsVehicle&&u.IsHovering&&!u.IsAirTarget)lift+=Unit.HoverHeight*CellPixels;
        return lift;
    }
    public FirePoint TargetPoint(IDamageable? target,float x,float y)
    {
        if(target is Structure site)
            return new(x-.5f,y-.5f,Math.Clamp(Scalar(Field(site.Type,"ImpactLift"))??
                SettingNumber("BuildingImpactLift",32),-128,512),0,x,y);
        if(target is not Unit u)return new(x,y);
        float lift=Scalar(Field(u.Type,"ImpactLift"))??(!u.IsVehicle
            ? SettingNumber(u.Swimming?"SwimImpactLift":"FootImpactLift",u.Swimming?6:12)
            : u.IsAirTarget ? SettingNumber("AirImpactLift",4,-128)
            : u.IsNaval ? SettingNumber("ShipImpactLift",9)
            : SettingNumber("VehicleImpactLift",14));
        return new(x,y,UnitBase(u)+Math.Clamp(lift,-128,512)) { GroundVehicleAnchor = u.IsGroundVehicle };
    }
    // Preview and aim probes are read-only. Only real single launches advance a
    // platform's own primary / secondary cursor. No lifetime extension for dead actors.
    sealed class MuzzleCursor
    {
        public int Primary, Secondary;
    }
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<IDamageable,MuzzleCursor> cursors=new();
    public FirePoint FirePort(IDamageable source, float tx, float ty, WeaponStyle weapon,
        int shot=0,int count=1,int passenger=-1,bool secondary=false,bool firing=false,bool siteSecondary=false)
    {
        var unit=source as Unit;
        string type=source.Type;
        float dx=tx-source.CenterX,dy=ty-source.CenterY;
        float aim=MathF.Atan2(dy,dx);
        bool seat=passenger>=0;
        string slot=unit==null ? (secondary?"SecondaryFire":"PrimaryFire") : Slot(unit,weapon,secondary);
        var origin=unit!=null ? new FirePoint(unit.X,unit.Y,UnitBase(unit)) { GroundVehicleAnchor = unit.IsGroundVehicle }
            : source is Structure site ? SitePivot(site) : new FirePoint(source.CenterX,source.CenterY);
        // Explicit hardpoints replace the stock muzzle, not the ballistic origin.
        bool alternate=slot=="SecondaryFire"||siteSecondary;
        var layout=ModelLayout.For(unit?.ProfileType??type)??(unit!=null&&unit.ProfileType!=type?ModelLayout.For(type):null);
        if(!seat && layout?.Points[alternate?ModelLayout.Secondary:ModelLayout.Primary] is {Count:>0} points)
        {
            if(count==1&&points.Count>1&&shot==0)
            {
                if(firing)
                {
                    var cursor=cursors.GetValue(source,static _=>new());
                    ref int next=ref (alternate?ref cursor.Secondary:ref cursor.Primary);
                    shot=next;
                    next=(next+1)%points.Count;
                }
                else if(cursors.TryGetValue(source,out var preview))
                    shot=alternate?preview.Secondary:preview.Primary;
            }
            var point=points[Math.Max(0,shot)%points.Count];
            float facing=unit==null?aim:unit.IsAircraft?unit.BodyAngle:unit.HasTurret?unit.TurretAngle:unit.BodyAngle;
            if(source is Structure&&layout.ChangesSiteMount)
            {
                point=Vector3.Transform(point,layout.SiteWeaponFrame(aim));
                facing=0;
            }
            if(unit!=null&&layout.ChangesWeaponFrame)
            {
                point=Vector3.Transform(point,layout.WeaponFrame(new(TurretPivot(type),0,0),
                    unit.HasTurret&&!unit.IsAircraft,facing-unit.BodyAngle,true));
                facing=unit.BodyAngle;
            }
            return origin.Extend(facing,new FireOffset(point.X,point.Y,point.Z*SettingNumber("HeightPerCell",36.742f,1,256)));
        }
        if(seat && source is Structure &&
            Pair(MountField(type,"MuzzleFlash"+passenger),out float px,out float py))
            return origin with {PixelX=px,Lift=SettingNumber("WindowLift",21,-256,512)-py};
        FireOffset? port=seat ? Offset(type,"AlternateFLH"+passenger) : null;
        bool body=seat&&port!=null;
        if(unit is { IsAircraft:true,IsAirborne:true })
            port??=Offset(type,"Airborne"+slot);
        if(unit?.Elite==true)port??=Offset(type,"Elite"+slot);
        port??=Offset(type,slot)??Offset(type,"PrimaryFire")??Offset(type,"Weapon1");
        bool tube=!seat && UseBarrel(type) && slot=="PrimaryFire";
        bool measured=false;
        if(tube && barrels.TryGetValue(type,out var tips))
        {
            port=tips[shot%tips.Length];
            measured=true;
        }
        if(port==null)
        {
            float registered=unit==null?0:UnitCatalog.MuzzleLengthFor(type);
            bool foot=unit is {IsVehicle:false};
            port=new FireOffset(registered>0 ? Math.Min(registered,2f) : unit is {IsAircraft:true}?0:
                SettingNumber(foot?"FootForward":"VehicleForward",foot?.16f:.52f,0,8),0,
                unit==null?SettingNumber("DefenseLift",25):unit.IsAircraft?0:
                Number(foot?"FootMuzzleLift":"VehicleMuzzleLift",13));
        }
        var local=port.Value;
        if(!measured && count>1 && local.Lateral!=0)
            local=local with {Lateral=local.Lateral*((shot&1)==0?1:-1)};
        if(!measured && Scalar(MountField(type,"FireHeight")) is {} h)
            local=local with {Height=Math.Clamp(h,-256,512)};
        if(Pair(MountField(type,slot+"PixelOffset"),out float offsetX,out float offsetY))
            origin=origin with {PixelX=offsetX,Lift=origin.Lift-offsetY};
        string? mode=MountField(type,"MountAngle");
        float angle=unit==null?aim : body||unit.IsAircraft||string.Equals(mode,"body",StringComparison.OrdinalIgnoreCase)
            ? unit.BodyAngle : unit.HasTurret && !string.Equals(mode,"aim",StringComparison.OrdinalIgnoreCase)
                ? unit.TurretAngle : aim;
        if(source is Structure&&!seat&&layout?.ChangesSiteMount==true)
        {
            float pixels=SettingNumber("HeightPerCell",36.742f,1,256);
            var v=Vector3.Transform(new Vector3(local.Forward,local.Lateral,local.Height/pixels),layout.SiteWeaponFrame(aim));
            return origin.Extend(0,new FireOffset(v.X,v.Y,v.Z*pixels));
        }
        if(unit!=null&&!seat&&layout?.ChangesWeaponFrame==true)
        {
            float pixels=SettingNumber("HeightPerCell",36.742f,1,256);
            bool turret=unit.HasTurret&&!unit.IsAircraft;
            var v=Vector3.Transform(new Vector3(local.Forward,local.Lateral,local.Height/pixels),
                layout.WeaponFrame(new(TurretPivot(type),0,0),turret,angle-unit.BodyAngle));
            return origin.Extend(turret?unit.BodyAngle:angle,new FireOffset(v.X,v.Y,v.Z*pixels));
        }
        if(unit!=null && measured && anchored.TryGetValue(type,out var mount)
            && ReferenceEquals(barrels[type],mount.Tips))
        {
            // 使用与烘焙方向帧相同的朝向。显式模型挂点和布局已在上方优先处理。
            float bodyFacing=MathF.Tau*unit.Facing/Unit.Facings;
            float headFacing=unit.HasTurret && !unit.IsAircraft
                ? MathF.Tau*unit.TurretFacing/Unit.TurretFacings : bodyFacing;
            return origin.Extend(bodyFacing,new FireOffset(mount.Pivot.X,mount.Pivot.Y,0)).Extend(headFacing,local);
        }
        if(unit is {HasTurret:true} && !seat)
        {
            var pivot=TurretPosition(type);
            var barrel=BarrelPosition(type);
            if(pivot!=default||barrel!=default)
            {
                float vertical=SettingNumber("HeightPerCell",36.742f,1,256);
                origin=origin.Extend(unit.BodyAngle,new FireOffset(pivot.X,pivot.Y,pivot.Z*vertical));
                origin=origin.Extend(unit.TurretAngle,new FireOffset(barrel.X,barrel.Y,barrel.Z*vertical));
            }
        }
        return origin.Extend(angle,local);
    }
}
#endif
