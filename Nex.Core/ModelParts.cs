#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;

namespace Nex.Core;

// Format boundary. Providers expose rest-space nodes, never camera pixels or a
// format-specific mesh. A GLB adapter can keep node ancestry before mesh baking.
// Coordinates: cells, +X forward, +Y right, +Z up. Row vectors, child * parent.
public interface IModelPartSource
{
    string Format { get; }
    IReadOnlyList<ModelPartNode> Nodes { get; }
}

public readonly record struct ModelPartNode(string Key,string Parent,string Name,Vector3 Origin,
    Vector3 GeometricCenter,Matrix4x4 BindToParent,int SampleCount);

public readonly record struct PartPose(Vector3 Offset,Vector3 Degrees,Vector3? Reference,
    Vector3? Pivot,Vector3? Attachment,Vector3? Mass)
{
    public static Matrix4x4 Rotation(Vector3 degrees)
    {
        const float rad=MathF.PI/180;
        return Matrix4x4.CreateRotationX(degrees.X*rad)*Matrix4x4.CreateRotationY(degrees.Y*rad)*
            Matrix4x4.CreateRotationZ(degrees.Z*rad);
    }

    // Offset is the parent-side displacement. Attachment is the local point
    // that meets the original mount in the unrotated pose. A different grip
    // or mass never moves a node. A pivot alone never changes its rest pose.
    public Matrix4x4 Local(Vector3 origin,float yaw=0)
    {
        var shift=Offset+(Attachment is {} grip?origin-grip:Vector3.Zero);
        if(Degrees==default&&yaw==0)return Matrix4x4.CreateTranslation(shift);
        Vector3 pivot=Pivot??origin;
        var rotation=Rotation(Degrees);
        if(yaw!=0)rotation*=Matrix4x4.CreateRotationZ(yaw);
        return Matrix4x4.CreateTranslation(-pivot)*rotation*
            Matrix4x4.CreateTranslation(pivot+shift);
    }
    public Matrix4x4 ToParent(ModelPartNode node)=>Local(node.Origin)*node.BindToParent;
    public Matrix4x4 ToWorld(ModelPartNode node,Matrix4x4 parent)=>ToParent(node)*parent;
    // M0 * delta = Mt. Conjugating the relative animation moves its spin
    // center while preserving any translation supplied by the animator.
    public Matrix4x4 Animate(Matrix4x4 rest,Matrix4x4 animated)
    {
        if(this==default)return animated;
        Vector3 origin=rest.Translation;
        if(Pivot is {} pivot&&rest!=animated&&Matrix4x4.Invert(rest,out var inverse))
        {
            var d=pivot-origin;
            animated=rest*Matrix4x4.CreateTranslation(-d)*inverse*animated*Matrix4x4.CreateTranslation(d);
        }
        return animated*Local(origin);
    }
}

public sealed partial class ModelLayout
{
    public const string Body="B",Tower="T",Tube="R";
    public const int MaxNodes=256;
    public readonly Dictionary<string,PartPose> Poses=new(StringComparer.Ordinal);
    // Imported scene nodes must keep a stable key independent of translated
    // display names. A GLB adapter may use the original glTF node index.
    public static string GlbKey(int index)=>index>=0?LimbKey("G",index):throw new ArgumentOutOfRangeException(nameof(index));
    public static string LimbKey(string root,int index)=>root+index.ToString(CultureInfo.InvariantCulture);
    public static string DebrisKey(int index)=>LimbKey("F",index);
    public PartPose Pose(string key)=>Poses.GetValueOrDefault(key);
    public bool HasPose(string key)=>Poses.ContainsKey(key);
    public void SetPose(string key,PartPose pose)
    {
        if(!ValidNode(key))throw new InvalidDataException("部件标识无效。");
        if(pose==default){Poses.Remove(key);return;}
        static bool Outside(Vector3? v,float limit=8)=>v is {} p&&(!float.IsFinite(p.LengthSquared())||
            Math.Max(Math.Abs(p.X),Math.Max(Math.Abs(p.Y),Math.Abs(p.Z)))>limit);
        if(Outside(pose.Offset)||Outside(pose.Degrees,360)||Outside(pose.Reference)||Outside(pose.Pivot)||
            Outside(pose.Attachment)||Outside(pose.Mass)||(key is Tower or Tube)&&pose.Offset!=default)
            throw new InvalidDataException("部件位置或角度无效。");
        if(!Poses.ContainsKey(key)&&Poses.Count>=MaxNodes)throw new InvalidDataException("部件数量超出范围。");
        Poses[key]=pose;
    }
    static bool ValidNode(string key)
    {
        if(key is Body or Tower or Tube)return true;
        if(key.Length<2||key.Length>48)return false;
        if(key[0]=='G')
        {
            foreach(var c in key.AsSpan(1))
                if(!char.IsAsciiLetterOrDigit(c)&&c!='_'&&c!='-'&&c!='.')return false;
            return true;
        }
        return key[0] is 'B' or 'T' or 'R' or 'F' && (key.Length==2||key[1]!='0') &&
            int.TryParse(key.AsSpan(1),NumberStyles.None,CultureInfo.InvariantCulture,out int n)&&
            n>=0&&n<(key[0]=='F'?5:4096);
    }
    public static Matrix4x4 Pixels(Matrix4x4 cells,float unit=30)
    {
        cells.Translation*=unit;return cells;
    }
    public static Matrix4x4 Cells(Matrix4x4 pixels,float unit=30)
    {
        pixels.Translation/=unit;return pixels;
    }
    // Shared provider boundary. Bind matrices include the original coordinate
    // conversion and rest placement. No VXL volume or triangle data is needed.
    public Matrix4x4 ParentSpace(ModelPartNode node,Matrix4x4 parent)
    {
        var bind=node.BindToParent;
        if(node.Key is Tower or Tube)bind.Translation=Mount(node.Key==Tower?Turret:Barrel,bind.Translation);
        return bind*parent;
    }
    public IReadOnlyDictionary<string,Matrix4x4> ResolveNodes(IModelPartSource source)
    {
        var remaining=new Dictionary<string,ModelPartNode>(StringComparer.Ordinal);
        var resolved=new Dictionary<string,Matrix4x4>(StringComparer.Ordinal);
        foreach(var node in source.Nodes)
            if(string.IsNullOrEmpty(node.Key)||!ValidNode(node.Key)||!remaining.TryAdd(node.Key,node))
                throw new InvalidDataException("模型节点标识无效或重复。");
        var chain=new Stack<ModelPartNode>();
        foreach(var node in source.Nodes)
        {
            var key=node.Key;
            while(!string.IsNullOrEmpty(key)&&!resolved.ContainsKey(key))
            {
                if(!remaining.Remove(key,out var n))throw new InvalidDataException("缺少父节点或出现循环引用。");
                chain.Push(n);key=n.Parent;
            }
            var parent=string.IsNullOrEmpty(key)?Matrix4x4.Identity:resolved[key];
            while(chain.TryPop(out var n))
            {
                parent=Pose(n.Key).Local(n.Origin)*ParentSpace(n,parent);
                resolved.Add(n.Key,parent);
            }
        }
        return resolved;
    }
    public Matrix4x4 BodyTransform()=>Pose(Body).Local(default);
    public Matrix4x4 TurretTransform(Vector3 original,float angle=0)=>
        Pose(Tower).Local(default,angle)*Matrix4x4.CreateTranslation(Mount(Turret,original));
    public Matrix4x4 BarrelTransform(float recoil=0)=>
        Matrix4x4.CreateTranslation(recoil,0,0)*Pose(Tube).Local(default)*Matrix4x4.CreateTranslation(Mount(Barrel));
    public bool ChangesPlacement(string key)=>Poses.TryGetValue(key,out var p)&&
        (p.Offset!=default||p.Degrees!=default||p.Attachment!=null||p.Pivot!=null);
    public static string? SiteBarrelFile(string turret)
    {
        string stem=Path.GetFileNameWithoutExtension(turret);
        return stem.Length>3&&stem.EndsWith("tur",StringComparison.OrdinalIgnoreCase)?stem[..^3]+"barl.vxl":null;
    }
    public Matrix4x4 SiteWeaponFrame(float yaw=0)=>BarrelTransform()*TurretTransform(default,yaw);
    public bool ChangesSiteMount
    {
        get
        {
            if(Points[Turret].Count>0||Points[Barrel].Count>0||ChangesPlacement(Tower)||ChangesPlacement(Tube))return true;
            foreach(var key in Poses.Keys)if(key.Length>1&&key[0] is 'T' or 'R'&&ChangesPlacement(key))return true;
            return false;
        }
    }
    public bool ChangesWeaponFrame=>ChangesPlacement(Body)||ChangesPlacement(Tower)||ChangesPlacement(Tube);
    public Matrix4x4 WeaponFrame(Vector3 stock,bool turret,float yaw=0,bool absolute=false)
    {
        var body=BodyTransform();
        if(!turret)return body;
        // Explicit points were authored in the neutral body frame. FLH muzzle
        // offsets, including measured barrel tips, start in the gun frame.
        var from=absolute?Matrix4x4.CreateTranslation(-stock):Matrix4x4.Identity;
        return from*BarrelTransform()*TurretTransform(stock,yaw)*body;
    }
    public const float Vertical=1.2247f;
    public Vector3 DeckModel(Vector3 pad,float scale)=>
        Vector3.Transform(new Vector3(pad.X,pad.Y,pad.Z/Vertical)*scale,BodyTransform());
    public Vector3 DeckGame(Vector3 pad,float scale)
    {
        var v=DeckModel(pad,scale);
        return new(v.X,v.Y,v.Z*Vertical);
    }
    static string Triple(Vector3? v)=>v is {} p?N(p.X)+","+N(p.Y)+","+N(p.Z):"-";
    static string EncodeNode(string key,PartPose n)=>"N:"+string.Join("|",key,Triple(n.Offset),
        Triple(n.Degrees),Triple(n.Reference),Triple(n.Pivot),Triple(n.Attachment),Triple(n.Mass));
    void ReadNode(string[] parts)
    {
        static InvalidDataException Error()=>new("部件坐标无效。位置范围为 ±8 格，角度范围为 ±360°，同一部件不能重复。");
        static Vector3? Read(string text,float limit=8)
        {
            if(text=="-")return null;
            float Axis(string value)=>float.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out var n)
                &&float.IsFinite(n)&&Math.Abs(n)<=limit?n:throw Error();
            if(text.Split(',') is not [var x,var y,var z])throw Error();
            return new Vector3(Axis(x),Axis(y),Axis(z));
        }
        if(parts.Length!=7||!ValidNode(parts[0])||Poses.ContainsKey(parts[0]))throw Error();
        var pose=new PartPose(Read(parts[1])??throw Error(),Read(parts[2],360)??throw Error(),
            Read(parts[3]),Read(parts[4]),Read(parts[5]),Read(parts[6]));
        // Turret/barrel translation already lives in T/R. Never add a second position.
        if((parts[0] is Tower or Tube)&&pose.Offset!=Vector3.Zero||pose==default)throw Error();
        SetPose(parts[0],pose);
    }
}
#endif
