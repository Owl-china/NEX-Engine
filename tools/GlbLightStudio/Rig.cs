using System.IO;
using System.Numerics;
using Nex.Engine;
using Nex.Engine.Formats;
using Profile=Nex.Engine.MeshUnitProfile;
using Unit=Nex.Core.Unit;

namespace LightStudio;

internal readonly record struct Pose(int Hull=0,int Aim=0,int Phase=0,bool Enemy=false)
{
    public static int Wrap(int i,int count)=>((i%count)+count)%count;
    public Pose Turn(int delta,bool mount)=>mount
        ?this with{Aim=Wrap(Aim+delta,Unit.TurretFacings)}
        :this with{Hull=Wrap(Hull+delta,Unit.Facings),Aim=Wrap(Aim+delta*(Unit.TurretFacings/Unit.Facings),Unit.TurretFacings)};
    public Pose At(int index,bool mount)=>Turn(index-(mount?Aim:Hull),mount);
}
internal readonly record struct Layer(VoxelRaster Image,float Scale,Vector2 Shift);
internal sealed record Preview(Layer[] Layers,VoxelRaster? Shadow,Vector2 Offset,Vector2 Ring,Vector2 HullCenter,float HalfWidth,float HalfHeight,float Elevation);

internal sealed class Rig
{
    internal static readonly Vector3 Building=Vector3.Normalize(new Vector3(-.694f,.232f,1f));
    public const float Cell=36;
    public const float Recoil=3;
    public readonly string Asset;
    public readonly ProfileFile Config;
    public readonly MeshScene Scene;
    public readonly DecodedImage? Mask,Surface;
    public readonly bool HasBody,HasHead,HasBarrel,HasSeat,HasUV,HasGear;
    public readonly MeshBounds BodyBounds;
    public readonly Vector3? Seat;
    public readonly int NormalCount,Triangles;
    public readonly string Notes;
    public readonly List<string> Warnings=[];
    public readonly List<string> Dependencies=[];
    readonly Dictionary<string,(long size,long changed)> loaded=new(StringComparer.OrdinalIgnoreCase);
    readonly (MeshPart part,float minx,float maxx,float miny,float maxy,float maxz)[] extents;
    static readonly Palette Blue=Team(34,105,212),Red=Team(255,25,25);
    public bool HasMount=>HasBody && (HasHead || HasBarrel);
    public bool Joint=>HasBody && HasHead && HasBarrel;
    public string ID=>Path.GetFileNameWithoutExtension(Asset);
    public Rig(string asset)
    {
        Asset=Path.GetFullPath(asset);
        if(!Library.IsModel(Asset)||!File.Exists(Asset))throw new FileNotFoundException("找不到本地 GLB / glTF 文件。",Asset);
        Track(Asset);
        Config=new ProfileFile(Asset);
        var scene=MeshScene.Load(Asset,true);
        if(scene.Parts.Count==0 || scene.Parts.All(p=>p.Indices.Length<3))throw new InvalidDataException("模型没有 NEX 可显示的三角形。");
        if(scene.Parts.Any(p=>p.Positions.Any(a=>!float.IsFinite(a))))throw new InvalidDataException("模型顶点中存在无效坐标。");
        var spare=Side(".png");
        if(spare is {} tex && scene.Parts.Any(p=>!p.Material.Texture.HasValue)){
            var withColor=new MeshScene();
            foreach(var part in scene.Parts)withColor.Add(part.Material.Texture==null?part.WithMaterial(part.Material.WithBaseTexture(tex)):part);
            scene=withColor;
        }
        Scene=scene;
        HasUV=Scene.Parts.Any(p=>p.Uvs.Length==p.VertexCount*2 && p.Material.Texture.HasValue);
        Mask=Match(".mask.png"); Surface=Match(".orm.png");
        if(Mask is {} channels){
            var pixels=channels.Rgba;
            for(int i=2;i<pixels.Length;i+=4)
                if(pixels[i]>0 && pixels[i-1]!=255 && pixels[i-2]!=255){HasGear=true;break;}
        }
        var hull=Scene.Parts.Where(p=>Profile.IsBody(p)).ToList();
        HasBody=hull.Count!=0;
        HasHead=Scene.Parts.Any(p=>Profile.IsTurret(p));
        HasBarrel=Scene.Parts.Any(p=>Profile.IsBarrel(p));
        Seat=Scene.Parts.FirstOrDefault(p=>Profile.IsTurret(p))?.NodeOrigin;
        BodyBounds=MeshBounds.FromParts(HasBody?hull:Scene.Parts);
        var bounds=MeshBounds.FromParts(Scene.Parts);
        HasSeat=HasBody&&HasHead&&Seat is {} seat && Math.Abs(seat.X-bounds.CenterX)<=bounds.ExtentXy && Math.Abs(seat.Y-bounds.CenterY)<=bounds.ExtentXy;
        Triangles=Scene.Parts.Sum(p=>p.Indices.Length/3);NormalCount=Scene.Parts.Count(p=>p.CanSampleNormal);
        if(!HasBody)Warnings.Add("没有独立主体，按整体预览");
        if(!HasUV)Warnings.Add("无可用底色纹理，使用材质颜色");
        if(NormalCount==0)Warnings.Add("使用几何法线");
        else if(NormalCount!=Scene.Parts.Count)Warnings.Add("部分部件用几何法线");
        if(!Mask.HasValue&&(Config.Original.TeamMask||Config.Original.UnlitMask))Warnings.Add("未找到匹配的蒙版");
        if(!Surface.HasValue&&Config.Original.SurfaceMap)Warnings.Add("未找到匹配的 ORM");
        if(!HasGear && Config.Original.GearFill>0)Warnings.Add("缺少行走机构蒙版");
        extents=scene.Parts.Where(p=>p.VertexCount>0).Select(p=>{
            float x0=float.MaxValue,y0=x0,x1=float.MinValue,y1=x1,z1=x1;
            var v=p.Positions;for(int i=0;i<v.Length;i+=3){
                x0=MathF.Min(x0,v[i]);x1=MathF.Max(x1,v[i]);y0=MathF.Min(y0,v[i+1]);y1=MathF.Max(y1,v[i+1]);z1=MathF.Max(z1,v[i+2]);
            }
            return (p,x0,x1,y0,y1,z1);
        }).ToArray();
        if(extents.Length==0)throw new InvalidDataException("模型没有可显示的顶点。");
        Notes=string.Join("  ·  ",Warnings);
        var box=extents.Max(e=>e.maxz)-bounds.GroundZ;
        if(!float.IsFinite(bounds.ExtentXy)||!float.IsFinite(box)||box*Cell/bounds.ExtentXy>8000)
            throw new InvalidDataException("模型高度和水平宽度比例异常。请在导出工具中复核坐标轴。");
    }
    static (long size,long changed) Stamp(string name){
        var f=new FileInfo(name);return f.Exists?(f.Length,f.LastWriteTimeUtc.Ticks):(-1,0);
    }
    void Track(string name){loaded[name]=Stamp(name);}
    public void CheckAsset(){
        foreach(var item in loaded)if(Stamp(item.Key)!=item.Value)throw new IOException("磁盘上的模型或贴图发生变化，请重新载入后再保存。");
        Config.CheckExternal();
    }
    DecodedImage? Side(string suffix){
        var name=Path.ChangeExtension(Asset,suffix);
        Track(name); if(!File.Exists(name))return null;
        try{return PngDecoder.Decode(name);}
        catch(Exception e) when(e is IOException or InvalidDataException or FormatException or NotSupportedException or OverflowException or ArgumentException){
            Warnings.Add(Path.GetFileName(name)+" 无法解码");return null;
        }
    }
    DecodedImage? Match(string suffix){
        var image=Side(suffix);
        if(!image.HasValue)return null;
        if(!HasUV||Scene.Parts.Any(p=>p.Material.Texture is {} m && (m.Width!=image.Value.Width||m.Height!=image.Value.Height))){
            Warnings.Add(suffix+" 与底色不匹配");return null;
        }
        return image;
    }
    static Palette Team(byte r,byte g,byte b)
    {
        float[] k=[1,.937f,.875f,.827f,.765f,.698f,.651f,.588f,.525f,.475f,.412f,.349f,.302f,.235f,.173f,.125f];
        return Palette.Load(new byte[768]).Remap(16,k.Select(f=>((byte)(r*f),(byte)(g*f),(byte)(b*f))).ToArray());
    }
    public Profile Initial()
    {
        if(Config.Exists)return Config.Original;
        return Preset.Defaults[0].Apply(Profile.Legacy,this) with {GroundShadow=true,DetailTexture=true,DetailSamples=2};
    }
    public MeshUnitProjection UnitFor(Profile p,bool enemy=false)=>
        p.Prepare(Scene.Parts,1,p.Shading(Building,Mask,enemy?Red:Blue,16,16,Surface));
    public Preview Render(Profile p,Pose pose)
    {
        var unit=UnitFor(p,pose.Enemy);var model=unit.Model;var b=unit.Bounds;
        float angle=MathF.Tau*pose.Hull/Unit.Facings,aim=MathF.Tau*pose.Aim/Unit.TurretFacings;
        float k=Cell*p.VisualScale/b.ExtentXy;
        var shift=model.Placement.Screen(angle,Cell);
        var focus=new Vector2(b.CenterX,b.CenterY);
        var center=p.CenterBody&&HasBody?new Vector2(BodyBounds.CenterX,BodyBounds.CenterY):focus;
        float radius=0,maxZ=0;
        foreach(var e in extents){
            bool attached=Profile.IsMount(e.part);
            Vector2 anchor=attached?focus:center;
            var v=new Vector2(MathF.Max(MathF.Abs(e.minx-anchor.X),MathF.Abs(e.maxx-anchor.X)),
                MathF.Max(MathF.Abs(e.miny-anchor.Y),MathF.Abs(e.maxy-anchor.Y)));
            radius=MathF.Max(radius,(v.Length()+(attached?Vector2.Distance(focus,center):0))*k);
            maxZ=MathF.Max(maxZ,(e.maxz-b.GroundZ)*k*VoxelSprite.VerticalScale);
        }
        // Fit using the same orbit for every angle. Never fit a single cropped frame.
        float halfX=radius*1.414214f+3, halfY=radius*.707107f+maxZ*.5f+3;
        if(!float.IsFinite(halfX+halfY)||halfX*halfY>550000 || halfY>4500)throw new InvalidDataException("模型尺寸或轴心异常，NEX 投影超出安全画布。");
        var layers=new List<Layer>();
        void Add(VoxelRaster frame,VoxelRaster detail,Vector2 delta=default){
            bool hd=p.DetailTexture&&detail.Width>0;
            var raster=hd?detail:frame;
            if(raster.Width>0&&raster.Height>0)layers.Add(new(raster,hd?.5f:1f,delta));
        }
        void Draw(Predicate<MeshPart> select,float a,Vector2 delta=default){
            if(p.DetailTexture){
                var single=model.RenderWithDetail(select,a,Cell,out var high);
                Add(single,high,delta);
            }else Add(model.Render(select,a,Cell),default,delta);
        }
        Draw(unit.Body,angle);
        if(Joint && p.DepthMount){
            var (regular,detail)=model.RenderSlidingDirections(Profile.IsTurret,Profile.IsBarrel,Cell,
                Unit.TurretFacings,Recoil,p.RecoilSteps,pose.Aim,Math.Clamp(pose.Phase,0,p.RecoilSteps))[0][0];
            Add(regular,detail);
        }else if(HasMount){
            if(HasHead)Draw(Profile.IsTurret,aim);
            if(HasBarrel){
                var kick=new MeshPlacement(new Vector2(-Recoil*Math.Clamp(pose.Phase,0,p.RecoilSteps)/p.RecoilSteps,0));
                Draw(Profile.IsBarrel,aim,kick.Screen(aim,1));
            }
        }
        VoxelRaster? floor=p.GroundShadow?model.RenderFootprint(unit.Body,angle,Cell):null;
        var bodyPoint=shift+new MeshPlacement(new Vector2(BodyBounds.CenterX,BodyBounds.CenterY)-focus).Screen(angle,k);
        float up=HasSeat?(Seat!.Value.Z-b.GroundZ)*k*VoxelSprite.VerticalScale:0;
        return new(layers.ToArray(),floor,shift,shift-new Vector2(0,up),bodyPoint,halfX,halfY,maxZ*.5f);
    }
    const float MaxHorizontal=.94f;
    public static Vector3 Direction(double x,double y)
    {
        var d=new Vector2((float)x,(float)y);
        if(d.LengthSquared()>1)d=Vector2.Normalize(d);
        d*=MaxHorizontal;
        return Vector3.Normalize(new Vector3((d.X+d.Y)*.70710678f,(d.Y-d.X)*.70710678f,MathF.Sqrt(1-d.LengthSquared())));
    }
    public static Vector2 Handle(Vector3? v){
        var n=Vector3.Normalize(v??Building);
        return new Vector2(n.X-n.Y,n.X+n.Y)*(.70710678f/MaxHorizontal);
    }
}
