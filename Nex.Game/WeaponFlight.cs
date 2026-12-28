#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Formats;
using Nex.Engine.Rendering;
namespace Nex.App;

public sealed partial class Ra2Game
{
    private readonly Dictionary<string,int> _aimedShots=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,float> _shotScales=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string Id,int Owner),Texture> _siloShots=new();
    private void ReleaseShotArt()
    {
        var textures=new HashSet<Texture>();
        foreach(var group in _projectileSprites.Values)
            foreach(var sprite in group){textures.Add(sprite.Texture);textures.Add(sprite.Shadow);}
        foreach(var seq in _projectileAnims.Values)textures.UnionWith(seq.Frames);
        textures.UnionWith(_siloShots.Values);
        foreach(var image in textures)image.Dispose();
        _projectileSprites.Clear();
        _projectileAnims.Clear();
        _siloShots.Clear();
        _missileModels.Clear();
        _aimedShots.Clear();
        _shotScales.Clear();
    }

    private void LoadShotArt(Ra2AssetLibrary library,Palette unitPalette,Palette animPalette)
    {
        ReleaseShotArt();
        var sprites=new Dictionary<string,VoxelSprite[]>(StringComparer.OrdinalIgnoreCase);
        var sequences=new Dictionary<string,AnimSequence>(StringComparer.OrdinalIgnoreCase);
        var media=BattleMedia;
        var baseUnitPalette=library.LoadPalette(_theater.UnitPalette)??library.LoadPalette("unittem.pal")??unitPalette;
        bool unitColors=media.Flag("WeaponPresentation","ProjectileUnitPalette",true);
        var names=new HashSet<string>(ProjectileRules.Names,StringComparer.OrdinalIgnoreCase);
        names.UnionWith(media.ProjectileOverrides);
        var carrier=WeaponRules.Get(media.WeaponSetting("NuclearCarrier"))?.Projectile;
        var payload=WeaponRules.Get(media.WeaponSetting("NuclearPayload"))?.Projectile;
        foreach(var id in names)
        {
            var rule=ProjectileRules.Get(id);
            if(rule?.Invisible==true||media.Hidden(id))continue;
            var custom=media.Field("WeaponProjectiles",id);
            foreach(string? image in new[]{custom,rule?.Image,media.Field(id,"Image")})
            {
                if(string.IsNullOrWhiteSpace(image)||image.Equals("none",StringComparison.OrdinalIgnoreCase))continue;
                try
                {
                    if(LoadMissile(library,unitPalette,id,image))
                    {
                        _shotScales[id]=media.ProjectileScale(id,rule?.Scale??1);
                        break;
                    }
                    if(sprites.TryGetValue(image,out var baked))_projectileSprites[id]=baked;
                    else if(library.Contains(WithArtExtension(image,".vxl")) &&
                        TryBakeProjectileVxl(library,unitPalette,id,image))sprites[image]=_projectileSprites[id];
                    else
                    {
                        if(!sequences.TryGetValue(image,out var anim))
                        {
                            var color=media.ArtFlag(image,"UseUnitPalette",unitColors)||media.ArtFlag(image,"AltPalette")
                                ?baseUnitPalette:animPalette;
                            var loaded=AnimSequence.Load(library,color,WithArtExtension(image,".shp"),
                                media.SettingNumber("ProjectileFrameSeconds",.06f,.01f,1),loop:true);
                            if(loaded==null)continue;
                            sequences[image]=anim=loaded;
                        }
                        _projectileAnims[id]=anim;
                        if(media.Flag("WeaponPresentation","RemapMissiles",true) &&
                            (id.Equals(carrier,StringComparison.OrdinalIgnoreCase)||id.Equals(payload,StringComparison.OrdinalIgnoreCase))
                            && library.LoadShp(WithArtExtension(image,".shp")) is {} missile && missile.Frames.Count>0)
                        {
                            var frame=missile.Frames[0];
                            foreach(var (owner,palette) in _ownerPalettes)
                                _siloShots[(id.ToUpperInvariant(),owner)]=Texture.FromPixels(missile.CanvasWidth,missile.CanvasHeight,
                                    palette.Blit(frame.Pixels,frame.Width,frame.Height,missile.CanvasWidth,missile.CanvasHeight,frame.X,frame.Y));
                        }
                        if(media.ArtFlag(image,"Rotates")&&anim.Frames.Length>1)
                            _aimedShots[id]=(int)media.ArtNumber(image,"Facings",
                                media.SettingNumber("ProjectileFacings",32,1,256),1,anim.Frames.Length);
                    }
                    _shotScales[id]=media.ProjectileScale(id,rule?.Scale??1);
                    break;
                }
                catch(InvalidDataException) { /* try the next declared image */ }
            }
        }
    }

    // SHP faces run north, north-west, west... VXL uses the model's own +X orientation.
    internal static int ShotFacing(float sx,float sy,int facings)
    {
        if(facings<2 || sx==0&&sy==0)return 0;
        return ((int)MathF.Round(MathF.Atan2(-sx,-sy)*facings/MathF.Tau)+facings)%facings;
    }

    private void DrawSiloFlights()
    {
        foreach(var missile in _world.MissileFlights)
        {
            if(missile.Launcher==null)continue;
            float t=1-Math.Clamp(missile.Remaining/GameWorld.NukeTravelTime,0,1);
            float limit=BattleMedia.SettingNumber("MissilePhase",.4f,.01f,.5f);
            bool up=t<limit;
            if(!up && t<1-limit)continue;
            string? projectile=up?missile.Launcher:BattleMedia.Weapon(missile.Payload).Projectile??WeaponRules.Get(missile.Payload)?.Projectile;
            if(projectile==null||!_projectileAnims.TryGetValue(projectile,out var frames)||frames.Frames.Length==0)continue;
            var origin=up?missile.Port:new FirePoint(missile.X,missile.Y);
            if(!_revealMap&&!_weatherLab&&missile.Owner!=PlayerOwner&&!_world.Fog.IsVisible(origin.X,origin.Y))continue;
            float progress=(up?t:1-t)/limit;
            float lift=BattleMedia.SettingNumber("MissileHeight",450,1,4096)*progress*progress;
            var p=WeaponScreen(origin with {Lift=origin.Lift+lift});
            if(PowerOn)SiloTrail(p,progress,up);
            var sprite=_siloShots.GetValueOrDefault((projectile.ToUpperInvariant(),missile.Owner),frames.Frames[0]);
            Renderer.Draw(sprite,p.X-sprite.Width*.5f*Zoom,p.Y-sprite.Height*.5f*Zoom,
                sprite.Width*Zoom,sprite.Height*Zoom);
        }
    }

    // The two projected mounts already include ground relief, pixel offsets and aircraft
    // height. Add only the deviation of the simulated point from the logical chord.
    // Reprojecting the recorded endpoints keeps old smoke still when the target moves.
    internal static Vector2 ProjectMotion(Vector2 from,Vector2 to,Vector3 start,Vector3 aim,
        Vector3 position,float t,float zoom,float cellPixels,out float liftDelta)
    {
        var offset=position-Vector3.Lerp(start,aim,t);
        liftDelta=offset.Z*cellPixels;
        return Vector2.Lerp(from,to,t)+new Vector2((offset.X-offset.Y)*TileWidth*.5f,
            (offset.X+offset.Y)*TileHeight*.5f-liftDelta)*zoom;
    }

    private void DrawWeaponFlight(Shell shell)
    {
        var path=shell.Visual??new WeaponPath(new(shell.StartX,shell.StartY,shell.StartAltitude*TileHeight),
            BattleMedia.TargetPoint(shell.Target,shell.TargetX,shell.TargetY),BattleMedia.Weapon(shell.FiredWeapon),false);
        var projectile=shell.Projectile;
        var visualId=path.Style.Projectile??projectile?.Name;
        if(path.Style.Hidden || BattleMedia.Hidden(visualId))return;
        var from=WeaponScreen(path.From);
        var to=WeaponScreen(path.To);
        var delta=to-from;
        var motion=shell.Motion;
        float progress=motion==null?shell.Progress:shell.MotionProgress;
        var startPoint=new Vector3(shell.StartX,shell.StartY,shell.MotionStartHeight);
        float cellPixels=BattleMedia.CellPixels;
        Vector2 At(float t,FirePoint target,Vector2 end)
        {
            Vector2 at=Vector2.Lerp(from,end,t);
            float height=path.HeightFraction(projectile?.Kind,t);
            at.Y-=Zoom*(path.Arch(projectile,t)*TileHeight+(t-height)*(path.From.Lift-target.Lift));
            return at;
        }
        float liftDelta=0;
        var head=motion==null?At(progress,path.To,to):
            ProjectMotion(from,to,startPoint,shell.MotionAim,motion.Position,progress,Zoom,cellPixels,out liftDelta);
        var pose=motion==null?default:
            MotionPose(motion.Direction,motion.SyncFacing,motion.SyncFacing3D,cellPixels);
        var history=motion!=null?shell.MotionSamples:null;
        int sampleCount=motion==null?shell.FlightSamples?.Count??0:history?.Count??0;
        if(sampleCount>0)
        {
            var missileId=visualId??"";
            _missileModels.TryGetValue(missileId,out var trailModel);
            float radius=trailModel.Radius*Zoom*_shotScales.GetValueOrDefault(missileId,1);
            float opacity=BattleMedia.SettingNumber("SmokeOpacity",.42f,0,1);
            Vector2? last=null;
            for(int i=0;i<sampleCount;i++)
            {
                Vector2 p;
                if(history!=null)
                {
                    var sample=history[i];
                    var end=sample.End==path.To?to:WeaponScreen(sample.End);
                    p=ProjectMotion(from,end,startPoint,sample.Aim,sample.Position,sample.Progress,Zoom,cellPixels,out _);
                    if(radius>0)
                        p=MotionPose(sample.Direction,sample.SyncFacing,sample.SyncFacing3D,cellPixels)
                            .Exhaust(sample.Progress,p,radius);
                }
                else
                {
                    var sample=shell.FlightSamples![i];
                    if(sample.Progress>progress)break;
                    p=At(sample.Progress,sample.End,sample.End==path.To?to:WeaponScreen(sample.End));
                    if(radius>0)p=Exhaust(path with {To=sample.End},sample.Progress,p,radius);
                }
                float strength=(i+1f)/sampleCount;
                float size=(2f+5f*strength)*Zoom;
                if(radius>0)
                {
                    size=Zoom*(3.5f+(1-strength)*4);
                    if(last is {} start)
                    {
                        int steps=Math.Clamp((int)((p-start).Length()/Math.Max(1,size)),1,12);
                        for(int k=0;k<steps;k++)
                        {
                            var a=Vector2.Lerp(start,p,k/(float)steps);
                            Renderer.FillGlow(a.X,a.Y,size*1.5f,size*1.5f,.54f,.53f,.51f,opacity*strength);
                            Renderer.FillGlow(a.X,a.Y,size*.7f,size*.7f,.92f,.91f,.89f,opacity*strength*.8f);
                        }
                    }
                    last=p;
                }
                else Renderer.FillGlow(p.X,p.Y,size,size,.64f,.62f,.60f,opacity*strength);
            }
        }
        if(projectile is {Invisible:true} && visualId==projectile.Name)return;
        if(visualId is {Length:>0} id)
        {
            float scale=Zoom*_shotScales.GetValueOrDefault(id,projectile?.Scale??1);
            if(_missileModels.TryGetValue(id,out var missile))
            {
                float lift=float.Lerp(path.From.Lift,path.To.Lift,progress)+
                    (motion==null?path.Arch(null,progress)*TileHeight:liftDelta);
                DrawMissile(missile,motion==null?LegacyPose(path,progress):pose,lift,progress,head,scale,
                    motion==null||projectile?.Kind==ProjectileKind.Missile);
                return;
            }
            if(_projectileSprites.TryGetValue(id,out var sprites)&&sprites.Length>0)
            {
                float angle=motion==null?MathF.Atan2(path.To.Y-path.From.Y,path.To.X-path.From.X):pose.Heading;
                int facing=projectile?.Rotates!=false?(int)MathF.Round(angle*sprites.Length/MathF.Tau):0;
                var sprite=sprites[(facing+sprites.Length)%sprites.Length];
                Renderer.Draw(sprite.Texture,MathF.Round(head.X-sprite.AnchorX*scale),
                    MathF.Round(head.Y-sprite.AnchorY*scale),sprite.Texture.Width*scale,sprite.Texture.Height*scale);
                return;
            }
            if(_projectileAnims.TryGetValue(id,out var anim)&&anim.Frames.Length>0)
            {
                var velocity=motion==null?head-At(Math.Max(0,progress-.01f),path.To,to):pose.ScreenAxis;
                if(velocity.LengthSquared()<.0001f)velocity=delta;
                var frame=_aimedShots.TryGetValue(id,out int facings)?
                    anim.Frames[ShotFacing(velocity.X,velocity.Y,facings)] : anim.FrameAt(shell.Elapsed);
                if(frame!=null)Renderer.Draw(frame,MathF.Round(head.X-frame.Width*scale*.5f),
                    MathF.Round(head.Y-frame.Height*scale*.5f),frame.Width*scale,frame.Height*scale);
                return;
            }
        }
        // The fallback tracer never extends through the vehicle behind the muzzle.
        float length=MathF.Max(.01f,(head-from).Length());
        Vector2 backwards=default;
        if(motion!=null)
        {
            var axis=MotionPose(motion.Direction,true,true,cellPixels).ScreenAxis;
            if(axis.LengthSquared()>.0001f)backwards=Vector2.Normalize(axis);
        }
        int count=shell.SmallArms?4:8;
        for(int i=count-1;i>=0;i--)
        {
            float fraction=i*(shell.SmallArms?3.5f:7)*Zoom/length;
            if(fraction>1)continue;
            var p=motion==null?At(progress*(1-fraction),path.To,to):head-backwards*(fraction*length);
            float size=Zoom*(shell.SmallArms?1.4f:3)*(1f-i/(count+2f));
            float fade=1-i/(float)count;
            Renderer.FillGlow(p.X,p.Y,size,size,1,.8f*fade+.12f,.30f*fade,fade);
        }
    }

    private void DrawSpecialBeam(Vector2 from,Vector2 to,GameWorld.LightRay ray,float fade)
    {
        if(ray.Beam==WeaponBeam.Sonic){DrawSonicWave(from,to,fade);return;}
        bool arc=ray.Beam==WeaponBeam.Electric;
        int segments=arc?(int)BattleMedia.SettingNumber("BoltSegments",12,2,64):1;
        float jitter=BattleMedia.SettingNumber("BoltJitter",3.2f,0,24)*Zoom;
        float phase=MathF.Floor((_world.MatchSeconds-ray.At)*BattleMedia.SettingNumber("BoltHz",24,1,60));
        Vector2 delta=to-from;
        var normal=new Vector2(-delta.Y,delta.X)/Math.Max(1,delta.Length());
        int glow=GraphicsQuality.Active.BeamGlowLayers;
        if(Math.Max(from.X,to.X)<0||Math.Min(from.X,to.X)>Width||
            Math.Max(from.Y,to.Y)<0||Math.Min(from.Y,to.Y)>Height)return;
        float r=arc?.12f:.24f,g=arc?.46f:1,b=arc?1:.08f;
        var p=from;
        Renderer.BeginAdditive();
        // Adjacent quads share their edge. Independent wide line caps leave dark triangular
        // gaps and overexposed wedges where the bolt changes direction.
        void Strip(Vector2 a,Vector2 z,float width,float red,float green,float blue,float alpha)
        {
            Vector2 half=normal*(width*.5f);
            Vector2 u=a-half,v=a+half,w=z+half,x=z-half;
            Renderer.FillTriangle(u.X,u.Y,v.X,v.Y,w.X,w.Y,red,green,blue,alpha);
            Renderer.FillTriangle(u.X,u.Y,w.X,w.Y,x.X,x.Y,red,green,blue,alpha);
        }
        for(int i=1;i<=segments;i++)
        {
            float t=(float)i/segments;
            var q=Vector2.Lerp(from,to,t);
            if(i<segments)
                q+=normal*(MathF.Sin(i*21.4f+phase*13+ray.X)+.48f*MathF.Sin(i*3.1f+phase*7))*jitter;
            for(int k=glow;k>0;k--)
                Strip(p,q,(1.8f+1.65f*k)*Zoom,r,g,b,fade*.19f/k);
            Strip(p,q,1.85f*Zoom,r,g,b,fade*.88f);
            Strip(p,q,Math.Max(.85f,.67f*Zoom),.82f,1,arc?1:.47f,fade);
            if(arc&&glow>0)
            {
                var mid=Vector2.Lerp(p,q,.45f)+normal*jitter*MathF.Cos(phase+i*4);
                Renderer.DrawLine(p.X,p.Y,mid.X,mid.Y,Math.Max(1,.45f*Zoom),r,g,b,fade*.65f);
                Renderer.DrawLine(mid.X,mid.Y,q.X,q.Y,Math.Max(1,.45f*Zoom),r,g,b,fade*.65f);
            }
            p=q;
        }
        Renderer.FillGlow(to.X,to.Y,4*Zoom,4*Zoom,r,g,b,fade*.72f,12);
        Renderer.EndAdditive();
    }
}
#endif
