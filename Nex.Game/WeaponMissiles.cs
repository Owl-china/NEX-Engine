#if NEX_BETA
using System;
using System.Numerics;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Formats;
namespace Nex.App;

public sealed partial class VoxelUnitArt
{
    // Some VXL missiles are authored with the origin at the exhaust rather than midway down the body.
    internal (Vector3 Center,float Radius) ProjectileAxis()
    {
        var (limb,hva,width)=BuildParts(0)[0];
        var b=limb.Bounds;
        var mid=new Vector3(b[0]+b[3],b[1]+b[4],b[2]+b[5])*.5f;
        var matrix=VoxelSurface.LimbMatrix(hva??HvaTransform.Identity,width);
        return (Vector3.Transform(mid,matrix),Vector3.TransformNormal(new((b[3]-b[0])*.5f,0,0),matrix).Length());
    }
}

public sealed partial class Ra2Game
{
    private readonly record struct MissileModel(VoxelUnitArt Model,Vector3 Center,float Radius);
    private readonly Dictionary<string,MissileModel> _missileModels=new(StringComparer.OrdinalIgnoreCase);
    private bool LoadMissile(Ra2AssetLibrary library,Palette palette,string id,string image)
    {
        if(BattleMedia.MissileArc(id)<=0 && !MotionBindings.HasPath(id))return false;
        var file=WithArtExtension(image,".vxl");
        if(!library.Contains(file))return false;
        var model=VoxelUnitArt.Load(library,file,HvaSidecar(file),palette,_voxelVpl,
            Unit.Facings,UnitBrightness,CellWidthFor);
        if(model==null)return false;
        var (center,radius)=model.ProjectileAxis();
        _missileModels[id]=new(model,center,radius);
        return true;
    }

    internal static float MissilePitch(WeaponPath path,float fraction)
    {
        float dx=path.To.X-path.From.X,dy=path.To.Y-path.From.Y;
        float rise=path.To.Lift-path.From.Lift+MathF.PI*path.MissileArc*TileHeight*MathF.Cos(MathF.PI*fraction);
        return MathF.Atan2(rise,MathF.Max(.01f,MathF.Sqrt(dx*dx+dy*dy)*TileWidth*.5f*VoxelSurface.Vertical));
    }

    // One pose drives both the model and exhaust. The actual VXL axis uses 1.2247 pixels
    // of vertical projection per voxel, whereas MotionPath measures height in map cells.
    internal readonly record struct MissilePose(Vector3 Axis)
    {
        // Old smoke samples need only the projected axis, never the model rotation.
        public float Heading => Axis.X==0 && Axis.Y==0 ? 0 : MathF.Atan2(Axis.Y,Axis.X);
        public float Pitch => MathF.Atan2(Axis.Z,MathF.Sqrt(Axis.X*Axis.X+Axis.Y*Axis.Y));
        public Matrix4x4 Rotation => VehiclePose.Rotation(Heading,Pitch,0);
        public Vector2 ScreenAxis => new(Axis.X-Axis.Y,.5f*(Axis.X+Axis.Y)-VoxelSurface.Vertical*Axis.Z);
        public Vector2 Exhaust(float progress,Vector2 at,float radius) =>
            at-ScreenAxis*(radius*(1+progress));
    }

    internal static MissilePose MotionPose(Vector3 tangent,bool syncFacing,bool syncFacing3D,float cellPixels)
    {
        tangent.Z=syncFacing3D?tangent.Z*cellPixels/(TileWidth*.5f*VoxelSurface.Vertical):0;
        return new(syncFacing && tangent.LengthSquared()>1e-12f ? Vector3.Normalize(tangent):Vector3.UnitX);
    }

    private static MissilePose LegacyPose(WeaponPath path,float progress)
    {
        float heading=MathF.Atan2(path.To.Y-path.From.Y,path.To.X-path.From.X);
        return new(Vector3.TransformNormal(Vector3.UnitX,VehiclePose.Rotation(heading,MissilePitch(path,progress),0)));
    }

    internal static Vector2 Exhaust(WeaponPath path,float progress,Vector2 at,float radius) =>
        LegacyPose(path,progress).Exhaust(progress,at,radius);

    // Interpolate from the loaded missile's center to its nose on contact. This keeps the
    // tail seated at take-off without letting long rockets go through the target on approach.
    private void DrawMissile(MissileModel missile,MissilePose pose,float altitude,float progress,
        Vector2 at,float scale,bool jet)
    {
        var axis=missile.Center+Vector3.UnitX*(progress*missile.Radius);
        var model=Matrix4x4.CreateTranslation(-axis)*pose.Rotation*Matrix4x4.CreateScale(scale);
        var projection=VoxelSurface.Projection(at.X,at.Y,at.Y+altitude*Zoom*(4f/3f)-Height*.5f,Height*.5f+2048f);
        missile.Model.DrawSolid(Renderer,0,model,projection,1,0);
        if(!jet)return;
        float radius=Zoom*BattleMedia.SettingNumber("JetRadius",3.2f,0,24);
        if(radius<=0)return;
        var end=pose.Exhaust(progress,at,missile.Radius*scale);
        float length=scale*BattleMedia.SettingNumber("JetLength",8,0,64);
        Vector2 trail=pose.ScreenAxis*length;
        Renderer.BeginAdditive();
        for(int i=3;i>=0;i--)
        {
            var p=end-trail*(i/3f);
            float r=radius*(1-i*.21f);
            Renderer.FillGlow(p.X,p.Y,r*1.65f,r*1.65f,1,.39f,.08f,.43f,12);
            Renderer.FillGlow(p.X,p.Y,r,r,1,.93f-i*.17f,.4f,.95f-i*.16f,12);
        }
        Renderer.EndAdditive();
    }

    private void DrawSonicWave(Vector2 from,Vector2 to,float fade)
    {
        var delta=to-from;
        if(delta.LengthSquared()<1)return;
        var axis=Vector2.Normalize(delta);
        var normal=new Vector2(-axis.Y,axis.X);
        int count=(int)BattleMedia.SettingNumber("SonicWaves",5,1,16);
        float span=Zoom*BattleMedia.SettingNumber("SonicWidth",13,1,80);
        int glow=GraphicsQuality.Active.BeamGlowLayers;
        Renderer.BeginAdditive();
        for(int i=0;i<count;i++)
        {
            float t=(i+(1-fade))/count;
            float size=span*(.25f+t*.75f);
            var mid=from+t*delta;
            var p=mid-normal*size;
            for(int k=1;k<=12;k++)
            {
                float a=k/6f-1;
                var q=mid+normal*(a*size)+axis*((1-a*a)*size*.63f);
                if(glow>0)Renderer.DrawLine(p.X,p.Y,q.X,q.Y,Zoom*(glow+1),.12f,.58f,1,.20f*fade);
                Renderer.DrawLine(p.X,p.Y,q.X,q.Y,Math.Max(1,Zoom),.6f,.95f,1,.86f*fade);
                p=q;
            }
        }
        Renderer.EndAdditive();
    }
}
#endif
