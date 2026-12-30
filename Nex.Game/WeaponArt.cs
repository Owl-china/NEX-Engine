#if NEX_BETA
using System;
using System.IO;
using System.Collections.Generic;
using System.Numerics;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Formats;
using Nex.Engine.Rendering;

namespace Nex.App;

public sealed partial class VoxelUnitArt
{
    // Locate the actual exposed +X cap, including empty padding and HVA translations.
    // Use the same half-limb / identity transform as the independently recoiling twin barrels.
    internal FireOffset[] MuzzleTips(bool split,float worldStep)
    {
        var parts=BuildParts(0);
        var result=new List<FireOffset>(2);
        for(int side=0;side<(split?2:1);side++)
        {
            float front=float.NegativeInfinity;
            float sy=0,sz=0;
            int n=0;
            foreach(var (original,hva,width) in parts)
            {
                var limb=split?original.SliceHalfByY(side!=0):original;
                var m=VoxelSurface.LimbMatrix(split?HvaTransform.Identity:hva??HvaTransform.Identity,width);
                var origin=new Vector3(limb.Bounds[0],limb.Bounds[1],limb.Bounds[2]);
                for(int z=0;z<limb.SizeZ;z++)
                for(int y=0;y<limb.SizeY;y++)
                for(int x=limb.SizeX-1;x>=0;--x)
                {
                    if(!limb.IsSolid(x,y,z)||limb.GetColor(x,y,z)==0)continue;
                    var p=Vector3.Transform(origin+new Vector3(x+.5f,y,z),m);
                    if(p.X>front+.01f){front=p.X;sy=sz=0;n=0;}
                    if(Math.Abs(p.X-front)<=.01f){sy+=p.Y;sz+=p.Z;n++;}
                    if(m.M11>=0)break;
                }
                if(split)break;
            }
            if(n>0 && front>0)result.Add(new(front/worldStep,sy/n/worldStep,sz/n*VoxelSurface.Vertical));
        }
        return result.ToArray();
    }
}

public sealed partial class Ra2Game
{
    // The ground light is shared by simultaneous rounds on the same tile.
    // Keep their sprites, sound events and impact timings completely independent.
    internal sealed class WeaponLights
    {
        private readonly Dictionary<(int X,int Y,EffectKind Kind),(Effect Fx,float Remaining)> peaks=new();
        internal Dictionary<(int,int,EffectKind),(Effect,float)>.ValueCollection Values=>peaks.Values;
        internal void Clear()=>peaks.Clear();
        internal void Collect(Effect fx,FirePoint at,AlliedPresentation media)
        {
            if(fx.NoSprite || fx.Contact!=null || fx.Altitude>0)return;
            var (duration,power)=fx.Kind switch
            {
                EffectKind.Muzzle=>(media.SettingNumber("FlashLightSeconds",.12f,0,2),
                    media.SettingNumber("FlashBrightness",.52f,0,3)),
                EffectKind.Impact=>(media.SettingNumber("ImpactLightSeconds",.25f,0,2),
                    media.SettingNumber("ImpactBrightness",.6f,0,3)),
                EffectKind.Explosion=>(media.SettingNumber("ExplosionLightSeconds",.85f,0,10),
                    media.SettingNumber("ExplosionBrightness",1,0,3)),
                _=>(0f,0f)
            };
            if(duration<=fx.Age || power<=0)return;
            // Impact falloff is squared by AddEffectLight.
            float remaining=(1-fx.Age/duration)*(fx.Kind==EffectKind.Impact?MathF.Sqrt(power):power);
            var key=((int)MathF.Floor(at.GroundX??at.X),(int)MathF.Floor(at.GroundY??at.Y),fx.Kind);
            if(!peaks.TryGetValue(key,out var old) || old.Remaining<remaining ||
                (old.Remaining==remaining&&old.Fx.Size<fx.Size))
                peaks[key]=(fx,remaining);
        }
    }
    private readonly WeaponLights _weaponLights=new();
    private readonly Dictionary<string,WeaponClip> _weaponClips=new(StringComparer.OrdinalIgnoreCase);
    private readonly record struct WeaponFrame(Texture? Image,float Left,float Top);
    private sealed record WeaponClip(WeaponFrame[] Frames,float Rate,int LoopStart,int LoopEnd,int Repeats,float Opacity,float Scale)
    {
        public float Life => (Frames.Length+(LoopEnd-LoopStart)*Repeats)*Rate;
        public WeaponFrame Frame(float age)
        {
            int k=WeaponFrameIndex((int)(age/Rate),Frames.Length,LoopStart,LoopEnd,Repeats);
            return (uint)k<(uint)Frames.Length?Frames[k]:default;
        }
    }
    internal static int WeaponFrameIndex(int k,int frames,int loopStart,int loopEnd,int repeats)
    {
        int length=loopEnd-loopStart;
        if(length>0 && k>=loopEnd)
        {
            if(k<loopEnd+length*repeats)k=loopStart+(k-loopStart)%length;
            else k-=length*repeats;
        }
        return (uint)k<(uint)frames?k:-1;
    }

    private void ReleaseWeaponClips()
    {
        foreach(var clip in _weaponClips.Values)
            foreach(var frame in clip.Frames)frame.Image?.Dispose();
        _weaponClips.Clear();
        _weaponPoses.Clear();
    }
    private void LoadWeaponClips(Ra2AssetLibrary library,Palette palette)
    {
        ReleaseWeaponClips();
        var unit=library.LoadPalette(_theater.UnitPalette)??library.LoadPalette("unittem.pal")??palette;
        var media=BattleMedia;
        foreach(var (id,muzzle) in media.Animations())
        {
            if(_weaponClips.ContainsKey(id))continue;
            string image=media.ArtField(id,"Image")??id;
            try
            {
                var file=WithArtExtension(image,".shp");
                var shp=library.LoadShp(file);
                if(shp==null && image!=id)shp=library.LoadShp(WithArtExtension(id,".shp"));
                if(shp==null||shp.Frames.Count==0)continue;
                var colors=media.ArtFlag(id,"AltPalette")||media.ArtFlag(id,"UseUnitPalette")?unit:palette;
                if(media.Field("WeaponUnitClips",id) is {Length:>0} name &&
                    media.Field("WeaponUnitRamps",name) is {Length:>0} ramp)
                    colors=WeaponPalette(unit,colors,ramp);
                int length=shp.Frames.Count;
                if(media.ArtFlag(id,"Shadow")&&length%2==0)length/=2;
                int start=(int)media.ArtNumber(id,"Start",0,0,length-1);
                int end=(int)media.ArtNumber(id,"End",length,start+1,length);
                int loopStart=(int)media.ArtNumber(id,"LoopStart",start,start,end)-start;
                int loopEnd=(int)media.ArtNumber(id,"LoopEnd",end,start+loopStart,end)-start;
                int repeats=(int)media.ArtNumber(id,"LoopCount",0,0,64);
                float opacity=media.ClipOpacity(id);
                float seconds=media.SettingNumber(muzzle?"FlashFrameSeconds":"ImpactFrameSeconds",
                    muzzle?.042f:.06f,.01f,1);
                float rate=media.ArtNumber(id,"Rate",0,0,5000);
                if(rate>0)seconds=Math.Clamp(media.SettingNumber("RateTimeBase",60,.01f,1000)/rate,.01f,1);
                seconds=media.ArtNumber(id,"FrameSeconds",seconds,.01f,1);
                float left=media.ArtNumber(id,"XOffset",0,-1024,1024)-shp.CanvasWidth*.5f;
                float top=media.ArtNumber(id,"YOffset",0,-1024,1024)-shp.CanvasHeight*.5f;
                // Blank frames (e.g. every other MGUN frame) are intentional pauses; retain their time.
                var frames=new WeaponFrame[end-start];
                bool visible=false;
                for(int i=start;i<end;i++)
                {
                    var frame=shp.Frames[i];
                    if(frame.Width==0||frame.Height==0)continue;
                    var rgba=colors.Blit(frame.Pixels,frame.Width,frame.Height,frame.Width,frame.Height,0,0);
                    frames[i-start]=new(Texture.FromPixels(frame.Width,frame.Height,rgba),left+frame.X,top+frame.Y);
                    visible=true;
                }
                if(!visible)continue;
                var clip=new WeaponClip(frames,seconds,loopStart,loopEnd,repeats,opacity,media.ClipScale(id));
                _weaponClips[id]=clip;
                media.RegisterClip(id,clip.Life);
            }
            catch(InvalidDataException) { /* Missing or malformed optional art falls back per shot. */ }
        }
    }

    internal readonly record struct SpriteWake(float Drive,float Foam,float Stroke,int ContactFrame,float Cover);

    // A sprite vehicle can carry one block of idle frames between the walk and attack banks.
    internal sealed record SpritePose(int Walk,int Idle,int Fire,float Fps,int[]? Facings,int[]? FireStarts,
        Vector4 WaterShadow,SpriteWake Wake)
    {
        // Phase follows the walk bank, even if a render update skips over the contact frame.
        internal int StrokeCycle(float seconds) => ((int)(seconds*Fps)+Walk-Wake.ContactFrame)/Walk;

        internal int Frame(int frames,int direction,bool firing,bool stationary,float seconds) =>
            SpriteAttackFrame(Walk,Idle,Fire,frames,Facings?[direction]??direction,firing,stationary,seconds,Fps,FireStarts);
    }

    private readonly Dictionary<string,SpritePose> _weaponPoses=new(StringComparer.OrdinalIgnoreCase);
    private SpritePose SpriteWeaponPose(string type,int walk,int fire,int frames)
    {
        if(_weaponPoses.TryGetValue(type,out var pose))return pose;
        return _weaponPoses[type]=ReadSpritePose(BattleMedia,type,walk,fire,frames);
    }

    internal static SpritePose ReadSpritePose(AlliedPresentation media,string type,int walk,int fire,int frames)
    {
        // Direction indices are a permutation. Attack offsets follow the source order, not screen order.
        int[]? ReadMap(bool lengths)
        {
            var fields=media.Field(lengths?"WeaponSpriteFireLengths":"WeaponSpriteFacings",type)?.Split(',');
            if(fields?.Length!=8)return null;
            int seen=0;
            var result=new int[lengths?9:8];
            for(int i=0;i<8;i++)
            {
                if(!int.TryParse(fields[i],out int n))return null;
                if(lengths)
                {
                    if(n is <1 or >256)return null;
                    result[i+1]=result[i]+n;
                }
                else
                {
                    if((uint)n>=8 || (seen & (1<<n))!=0)return null;
                    seen|=1<<n;
                    result[i]=n;
                }
            }
            return result;
        }
        int idle=(int)media.NumberAt("WeaponSpriteIdleFrames",type,0,256);
        var starts=ReadMap(true);
        if(starts!=null && ((long)walk+idle)*8+starts[8]>frames)starts=null;
        if(starts==null && ((long)walk+fire+idle)*8>frames)idle=0;
        float fps=Math.Max(1,media.NumberAt("WeaponSpriteFrameRate",type,12,60));
        static float Value(string s) => float.TryParse(s,System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,out float n)?n:float.NaN;
        Vector4 shadow=default;
        if(media.Field("WeaponSpriteWaterShadow",type)?.Split(',') is [var l,var b,var y,var dy])
        {
            var v=new Vector4(Value(l),Value(b),Value(y),Value(dy));
            if(v.X is >0 and <=16 && v.Y is >0 and <=16 && v.Z is >0 and <=1 && v.W is >=0 and <=64)shadow=v;
        }
        SpriteWake wake=default;
        if(shadow.X>0 && media.Field("WeaponSpriteWake",type)?.Split(',') is [var drive,var foam,var stroke,var contact,var cover]
            && int.TryParse(contact,out int frame) && frame>=0 && frame<walk)
        {
            var v=new SpriteWake(Value(drive),Value(foam),Value(stroke),frame,Value(cover));
            if(v.Drive is >0 and <=1 && v.Foam is >=0 and <=1 && v.Stroke is >=0 and <=1 && v.Cover is >=0 and <=1)wake=v;
        }
        return new(walk,idle,fire,fps,ReadMap(false),starts,shadow,wake);
    }
    internal static int SpriteAttackFrame(int walk,int idle,int fire,int frames,int direction,
        bool attacking,bool stationary,float seconds,float fps,int[]? fireStarts=null)
    {
        if(frames<=0)return -1;
        bool shoot=attacking && fire>0;
        bool stand=!shoot && stationary && idle>0;
        int run=Math.Max(1,shoot?fire:stand?idle:walk);
        int first=shoot?(walk+idle)*8:stand?walk*8:0;
        if(shoot && fireStarts!=null)
        {
            first+=fireStarts[direction];
            run=fireStarts[direction+1]-fireStarts[direction];
        }
        else first+=direction*run;
        int tick=stationary && idle==0 && !shoot ? 0 : (int)(seconds*fps)%run;
        return Math.Clamp(first+tick,0,frames-1);
    }

    // Reuse the current theater's unit colors for an explicitly mapped SHP index range.
    // This runs only while loading the clip. Reject incomplete or transparent ranges.
    internal static Palette WeaponPalette(Palette unit,Palette fallback,string ramp)
    {
        var result=unit;
        foreach(string range in ramp.Split('/'))
        {
            var values=range.Split(',',StringSplitOptions.TrimEntries);
            if(values.Length<2 || !byte.TryParse(values[0],out var start) || start==0 ||
                values.Length-1>unit.Count-start)return fallback;
            var colors=new (byte,byte,byte)[values.Length-1];
            var rgba=unit.RgbaTable;
            for(int i=1;i<values.Length;i++)
            {
                if(!byte.TryParse(values[i],out var index)||index==0||index>=unit.Count)return fallback;
                int offset=index*4;
                colors[i-1]=(rgba[offset],rgba[offset+1],rgba[offset+2]);
            }
            result=result.Remap(start,colors);
        }
        return result;
    }

    private Vector2 WeaponScreen(FirePoint point)
    {
        var tile=TileToScreen(point.X,point.Y);
        return ProjectWeaponPoint(point,tile.X,tile.Y,GroundLift(point.GroundX??point.X,point.GroundY??point.Y),Zoom);
    }

    internal static Vector2 ProjectWeaponPoint(FirePoint p,float x,float y,float relief,float zoom) =>
        new(x+(TileWidth*.5f+p.PixelX)*zoom,y+((p.GroundVehicleAnchor ? 0 : TileHeight*.5f)-p.Lift)*zoom-relief);
    private void DrawWeaponEvent(Effect effect,FirePoint anchor)
    {
        if(effect.NoSprite)return;
        var animId=effect.Anim;
        if(effect.Contact is {} hold)
        {
            var (attacker,victim)=hold;
            if(!effect.ContactActive || IsHiddenFromPlayer(attacker) ||
                victim is Unit u && IsHiddenFromPlayer(u) ||
                victim is Structure b && IsHiddenFromPlayer(b))return;
            float x=victim.CenterX,y=victim.CenterY,dx=x-attacker.CenterX,dy=y-attacker.CenterY;
            var style=BattleMedia.Weapon(effect.WeaponId);
            anchor=BattleMedia.FirePort(attacker,x,y,style);
            animId=style.Flash(dx,dy)??animId;
        }
        Vector2 at=WeaponScreen(anchor);
        if(animId!=null && _weaponClips.TryGetValue(animId,out var clip))
        {
            var frame=clip.Frame(effect.Contact!=null ? effect.Progress*clip.Life:effect.Age);
            if(frame.Image is {} image)
            {
                float factor=Zoom*clip.Scale;
                float x=at.X+frame.Left*factor,y=at.Y+frame.Top*factor;
                if(x>Width||y>Height||x+image.Width*factor<0||y+image.Height*factor<0)return;
                Renderer.Draw(image,x,y,image.Width*factor,image.Height*factor,clip.Opacity);
            }
            return;
        }
        // Do not pin a completed one-shot on its last frame, even for missing mod assets.
        bool flash=effect.Kind==EffectKind.Muzzle;
        var anim=flash?_muzzleAnim:effect.Kind==EffectKind.Explosion?_explosionFlashAnim:_impactAnim;
        if(anim==null||anim.Frames.Length==0)
        {
            float radius=Zoom*(flash?3:4)*(1-effect.Progress);
            Renderer.FillGlow(at.X,at.Y,radius,radius,1,.76f,.32f,.7f);
            return;
        }
        var fallback=anim.FrameAt(effect.Progress*anim.Frames.Length*anim.Rate);
        if(fallback==null)return;
        float scale=Zoom*(flash?.48f:1f);
        Renderer.Draw(fallback,at.X-fallback.Width*.5f*scale,at.Y-fallback.Height*.5f*scale,
            fallback.Width*scale,fallback.Height*scale);
    }
}
#endif
