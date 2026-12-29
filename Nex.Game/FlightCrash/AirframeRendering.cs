#if NEX_BETA
using System;
using System.Numerics;
using System.IO;
using System.Collections.Generic;
using Nex.Engine;
using Nex.Engine.Formats;
using Nex.Core;

namespace Nex.App;

public sealed partial class VoxelUnitArt
{
    internal static VoxelUnitArt LoadCrashPreview(string folder, Palette palette, VplFile? lighting, float brightness)
    {
        string stem=Path.Combine(folder,"F22");
        var model=VxlFile.Parse(File.ReadAllBytes(stem+".vxl"));
        var animation=HvaFile.Parse(File.ReadAllBytes(stem+".hva"));
        return new VoxelUnitArt(model,animation,palette,lighting,Unit.Facings,brightness,
            limb => 56f*VoxelSprite.VoxelsPerCell/limb.SizeX,false);
    }

    private record Cut(AirPart Part,VoxelSurface Mesh,Matrix4x4 Local,Matrix4x4 Detached,Vector3 Pivot);
    private Dictionary<CrashProfile,List<Cut>>? _cuts;
    private ModelLayout? _partition;
    private string _cutShape="";
    internal void PrepareFailure(CrashProfile profile,string type)
    {
        var layout=ModelLayout.For(type);
        string key=layout is {Cuts.Count:>0} or {Poses.Count:>0}?layout.Encode():"";
        if(key!=_cutShape){_cuts=null;_cutShape=key;_partition=layout;}
        var centers=new Vector3?[5];
        // 体素投影水平方向每格 30 像素。把所有肢体的共同质心转换到机体局部坐标。
        foreach (var cut in Sections(profile))
            centers[(int)cut.Part]=cut.Pivot/30f;
        var root=layout?.Pose(ModelLayout.Body)??default;
        var mass=root.Mass is {} at?Vector3.Transform(at,root.Local(default)):Vector3.Zero;
        AirframeGeometry.Register(type,centers,mass);
    }

    // HVA 第零帧的可见肢体共用一个坐标系；同一分区所有肢体绕共同的体素质心旋转。
    private List<Cut> Sections(CrashProfile profile)
    {
        _cuts ??= new();
        if(_cuts.TryGetValue(profile,out var cached)) return cached;
        var limbs=new List<(VxlLimb Limb,Matrix4x4 Local,Vector3 Origin,PartPose Pose)>();
        var lo=new Vector3(float.PositiveInfinity);
        var hi=new Vector3(float.NegativeInfinity);
        foreach(var (limb,hva,width) in BuildParts(0))
        {
            var local=VoxelSurface.LimbMatrix(hva ?? HvaTransform.Identity,width);
            if(MathF.Abs(local.GetDeterminant())<1e-9f || limb.VoxelCount==0) continue;
            var origin=new Vector3(limb.Bounds[0],limb.Bounds[1],limb.Bounds[2]);
            var pose=_partition!=null&&LimbCount(0)>1?
                _partition.Pose(ModelLayout.LimbKey(ModelLayout.Body,FileIndex(0,limb))):default;
            limbs.Add((limb,local,origin,pose));
            for(int i=0;i<8;i++)
            {
                var point=Vector3.Transform(origin+new Vector3((i&1)*limb.SizeX,((i>>1)&1)*limb.SizeY,((i>>2)&1)*limb.SizeZ),local);
                lo=Vector3.Min(lo,point);
                hi=Vector3.Max(hi,point);
            }
        }
        var span=Vector3.Max(hi-lo,new Vector3(.001f));
        var sum=new Vector3[5];
        var counts=new int[5];
        var massOffsets=new Vector3[5];
        var list=new List<Cut>();
        var body=Ra2Game.BodyPose(_partition);
        foreach(var (limb,local,origin,pose) in limbs)
        {
            // Determine membership in the original HVA frame. A moved blade
            // keeps its cuts, even if it now overlaps a different region.
            var placement=ModelLayout.Pixels(pose.Local(local.Translation/30f));
            var centroid=Vector3.Zero;
            var sections=limb.Partition(5,(x,y,z)=>{
                var p=Vector3.Transform(origin+new Vector3(x+.5f,y+.5f,z+.5f),local);
                var uv=(p-lo)/span;
                float seam=.013f*MathF.Sin(y*2.8f+z*1.7f+x*1.1f);
                int n=ModelLayout.Classify(uv.X,uv.Y,seam,profile.Rear,profile.Front,profile.HalfWidth,profile.RootSweep,_partition);
                centroid+=p;
                sum[n]+=Vector3.Transform(p,placement);
                counts[n]++;
                return n;
            });
            var bias=pose.Mass is {} mass?
                Vector3.TransformNormal(mass*30f-centroid/limb.VoxelCount,placement):Vector3.Zero;
            int total=0;
            for(int n=0;n<sections.Length;n++)
            {
                if(sections[n] is not {} section) continue;
                total+=section.VoxelCount;
                massOffsets[n]+=bias*section.VoxelCount;
                var posed=local*placement;
                list.Add(new Cut((AirPart)n,new VoxelSurface(section,_palette,_vpl,_brightness),posed*body,posed,Vector3.Zero));
            }
            if(total!=limb.VoxelCount) throw new InvalidDataException("分体前后体素数量不一致");
        }
        for(int i=0;i<list.Count;i++)
        {
            int n=(int)list[i].Part;
            var pose=_partition?.Pose(ModelLayout.DebrisKey(n))??default;
            var center=sum[n]/counts[n];
            var fragment=ModelLayout.Pixels(pose.Local(center/30f))*body;
            var mass=pose.Mass is {} at?at*30f:center+massOffsets[n]/counts[n];
            list[i]=list[i] with {Detached=list[i].Detached*fragment,Pivot=Vector3.Transform(mass,fragment)};
        }
        _cuts.Add(profile,list);
        return list;
    }

    internal void DrawSection(SpriteRenderer renderer, Unit u, AirPart? piece, Matrix4x4 model,
        Matrix4x4 projection, UnitLight light)
    {
        foreach(var c in Sections(u.FailureProfile))
        {
            if(piece.HasValue ? c.Part!=piece : u.Detached(c.Part)) continue;
            var local=piece.HasValue? c.Detached*Matrix4x4.CreateTranslation(-c.Pivot):c.Local;
            renderer.DrawVoxels(c.Mesh,local*model,projection,1,0,light);
        }
    }
}

public sealed partial class Ra2Game
{
    private readonly Texture?[] _crashCloud = new Texture?[8];
    private Texture CrashCloud(int seed)
    {
        int key=seed%8;
        if (_crashCloud[key] is { } existing) return existing;
        var rng=new Random(1328+key);
        var pixels=new byte[96*96*4];
        var noise=new float[128,128];
        for(int i=0;i<128;++i) for(int j=0;j<128;++j) noise[i,j]=rng.NextSingle()-.5f;
        float Noise(float x,float y)
        {
            int i=(int)x,j=(int)y;
            float a=x-i,b=y-j;
            a=a*a*(3-2*a); b=b*b*(3-2*b);
            return float.Lerp(float.Lerp(noise[i,j],noise[i+1,j],a),
                float.Lerp(noise[i,j+1],noise[i+1,j+1],a),b);
        }
        for(int y=0;y<96;++y) for(int x=0;x<96;++x)
        {
            float dx=(x-47.5f)/48f,dy=(y-47.5f)/48f;
            float r=MathF.Sqrt(dx*dx+dy*dy);
            float v=Noise(x*.067f,y*.067f)+.53f*Noise(x*.14f,y*.14f)+.25f*Noise(x*.31f,y*.31f)+.13f*Noise(x*.68f,y*.68f);
            float a=Math.Clamp((.69f-r+v*.36f)*3,0,1);
            float lum=Math.Clamp(42-23*dy+v*53,13,107);
            int k=(y*96+x)*4;
            pixels[k]=(byte)(lum*1.08f); pixels[k+1]=(byte)lum; pixels[k+2]=(byte)(lum*.95f);
            pixels[k+3]=(byte)(a*238);
        }
        return _crashCloud[key]=Texture.FromPixels(96,96,pixels);
    }

    private void DrawFailure(Unit unit,VoxelUnitArt art)
    {
        if (!DrawCrashContact(unit)) return;
        var quality=GraphicsQuality.Active;
        float z=Zoom;
        var light=LightAtUnit(unit);
        Vector2 Screen(Vector3 p)
        {
            var (x,y)=TileToScreen(p.X,p.Y);
            return new Vector2(x+30*z,y+15*z-GroundLift(p.X,p.Y)-p.Z*TileHeight*z);
        }
        void Ember(Vector2 p,float size,float a)
        {
            Renderer.FillGlow(p.X,p.Y,size*2.3f,size*2,1,.18f,.015f,.38f*a,14);
            Renderer.FillGlow(p.X,p.Y,size,size*.86f,1,.36f,.028f,.96f*a,12);
            Renderer.FillGlow(p.X,p.Y,size*.48f,size*.41f,1,.87f,.41f,a,10);
        }
        void Body(Vector3 p,Vector3 angles,float scale,AirPart? part)
        {
            var s=Screen(p);
            var rotation=VehiclePose.Rotation(angles.Z,angles.Y,angles.X);
            var model=rotation*Matrix4x4.CreateScale(z*scale);
            var projection=VoxelSurface.Projection(s.X,s.Y,s.Y+p.Z*10*z-Height*.5f,Height*.5f+2048);
            art.DrawSection(Renderer,unit,part,model,projection,light);
        }

        var main=new Vector3(unit.X,unit.Y,unit.IsCrashing ? unit.Altitude : unit.CrashRestHeight+unit.CrashFloatOffset);
        if(unit.SkidTrack is { Count: >1 } path)
        {
            for(int i=1;i<path.Count;i++)
            {
                var a=Screen(path[i-1]); var b=Screen(path[i]);
                Renderer.DrawLine(a.X,a.Y,b.X,b.Y,z*6,.09f,.065f,.035f,.58f);
                Renderer.DrawLine(a.X,a.Y-2*z,b.X,b.Y-2*z,z*1.2f,.53f,.37f,.2f,.48f);
            }
        }
        if(unit.IsCrashing)
        {
            var shadow=Screen(new(unit.X,unit.Y,0));
            Renderer.FillGlow(shadow.X,shadow.Y,24*z,10*z,0,0,0,.55f);
            if(unit.ActiveDeath!.Fall.Restitution.Length>0 && unit.Altitude<1.5f)
                Renderer.FillGlow(shadow.X,shadow.Y,35*z,15*z,0,0,0,.82f*(1-unit.Altitude/1.5f));
        }
        else if (!unit.CrashInWater)
        {
            var pit=Screen(main);
            Renderer.FillGlow(pit.X,pit.Y,57*z,27*z,.07f,.035f,.015f,.94f);
        }
        if (!unit.CrashInWater) foreach(var f in unit.Fragments)
        {
            var ground=Screen(new(f.Position.X,f.Position.Y,0));
            Renderer.FillGlow(ground.X,ground.Y,12*z,5*z,0,0,0,.64f);
        }
        if (!unit.CrashInWater) foreach(var m in unit.CrashParticles)
        {
            if (!quality.CrashParticleVisible(m.Seed,m.Kind==CrashParticle.Smoke)) continue;
            if(m.Kind!=CrashParticle.Smoke && m.Kind!=CrashParticle.Dust) continue;
            var s=Screen(m.P);
            float age=m.Age/m.Life;
            float size=(13+46*MathF.Sqrt(age))*m.Size*z;
            if(m.Kind==CrashParticle.Smoke)
            {
                Renderer.Draw(CrashCloud(m.Seed),s.X-size*.5f,s.Y-size*.5f,size,size,.87f*(1-age*age));
                if(m.Age<.35f) Ember(s,(1-m.Age/.35f)*11*z*m.Size,.94f);
            }
            else Renderer.FillGlow(s.X,s.Y,size*.68f,size*.33f,.57f,.42f,.25f,.5f*(1-age));
        }
        foreach(var f in unit.Fragments)
        {
            float scale=1+.23f*Math.Clamp(f.Position.Z/MathF.Max(.01f,unit.FlightAltitude),0,1);
            Body(f.Position+Vector3.UnitZ*unit.CrashFloatOffset,f.Angles,scale*unit.CrashFloatScale,f.Part);
            if(!unit.CrashInWater && !f.Settled && f.Age<.65f && f.Part!=AirPart.Cabin)
                Ember(Screen(f.Position),6*z*(1-f.Age/.65f),.92f);
        }
        if(unit.IsCrashing || unit.ActiveDeath!.Vxl==VxlMode.Intact)
            Body(main,new(unit.CrashRoll,unit.PitchAngle,unit.BodyAngle),AircraftDrawScale(unit)*unit.CrashFloatScale,null);
        if (!unit.CrashInWater) foreach(var m in unit.CrashParticles)
        {
            if (!quality.CrashParticleVisible(m.Seed,m.Kind==CrashParticle.Smoke)) continue;
            if(m.Kind==CrashParticle.Smoke || m.Kind==CrashParticle.Dust) continue;
            var s=Screen(m.P);
            var end=Screen(m.P-.033f*m.V);
            float a=Math.Clamp((m.Life-m.Age)*4,0,1);
            if(m.Kind==CrashParticle.Spark)
            {
                Renderer.DrawLine(s.X,s.Y,end.X,end.Y,z*.64f,1,.63f,.19f,a);
                Renderer.FillGlow(s.X,s.Y,z*2.5f,z*2,1,.22f,.025f,a);
            }
            else
            {
                float t=m.Seed+m.MotionAge*14;
                float x=2.2f*z*m.Size*MathF.Cos(t),y=2.2f*z*m.Size*MathF.Sin(t);
                float c=.31f+.2f*MathF.Sin(2*t);
                Renderer.FillTriangle(s.X+x,s.Y+y,s.X-x,s.Y-y,s.X+y*.56f,s.Y-x*.56f,c,c,c*1.07f,a);
            }
        }
    }
}
#endif
