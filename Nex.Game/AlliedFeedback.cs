#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Formats;
namespace Nex.App;

public sealed partial class Ra2Game
{
    private static AlliedPresentation BattleMedia=>AlliedPresentation.Active;
    private readonly Dictionary<Structure,(bool Powered,float Ambient)> _siteAudio=new();
    private readonly Dictionary<string,List<BuildingAnimationSource>> _eventParts=new();
    private readonly Dictionary<(string,int),List<BuildingAnimation>> _eventFrames=new();
    private readonly Dictionary<Structure,float> _siteStart=new();
    private readonly Dictionary<Structure,(float Charge,float Released)> _superState=new();
    private string? _hornetArt;

    private void LoadAlliedParts(Ra2AssetLibrary lib,Palette palette)
    {
        _superState.Clear();_siteAudio.Clear();_eventParts.Clear();_eventFrames.Clear();_siteStart.Clear();
        if(_mediaRules is not {} media)return;
        void Parts(string type,string stem,params string[] keys)
        {
            var parts=new List<BuildingAnimationSource>();
            var section=media.Art.GetSection(stem);
            foreach(var key in keys)
            {
                if(MediaRules.Field(section,key) is not {} id)
                {
                    if(parts.Count>0)parts.Add(parts[0]);
                    else return;
                    continue;
                }
                var row=media.Art.GetSection(id);
                var image=MediaRules.Field(row,"Image")??id;
                var file=BuildingArt.TheaterShp(lib,image,_theater.ArtLetter);
                var rate=Math.Max(.04f,(row?.ReadInt("Rate",200)??200)/1000f);
                if(BuildingArt.TryAnimation(lib,file,rate) is not {} part)
                {
                    if(parts.Count>0)parts.Add(parts[0]);
                    else return;
                    continue;
                }
                int healthy=part.Frames.Count;
                if(MediaRules.Field(section,key+"Damaged") is {} damaged)
                    healthy=Math.Clamp(media.Art.GetSection(damaged)?.ReadInt("Start",healthy/2)??healthy/2,1,healthy);
                parts.Add(new(part.Frames,rate,healthy));
            }
            if(parts.Count>0)_eventParts[type]=parts;
        }
        string[] super={"SuperAnim","SuperAnimTwo","SuperAnimThree","SuperAnimFour"};
        foreach(string type in BattleMedia.MountTypes("WeaponSuperSites"))
            if(BattleMedia.Field("WeaponSuperSites",type) is {Length:>0} art)Parts(type,art,super);
        if(!BattleMedia.Enabled)return;
        Parts(BuildingCatalog.ConstructionYard,"GACNST","ProductionAnim");
        Parts(BuildingCatalog.PrismTower,"GAPRIS","SpecialAnim");
        Parts(BuildingCatalog.WeatherControl,"GAWETH",super);
        Parts(BuildingCatalog.Chronosphere,"GACSPH",super);
    }

    private static bool HasSuperBody(string type) =>
        BattleMedia.Field("WeaponSuperSites",type) is {Length:>0};

    private void UpdateSiteAudio()
    {
        if(!BattleMedia.Enabled)return;
        float now=_world.MatchSeconds;
        foreach(var s in _world.Structures)
        {
            if(s.IsDead||s.IsUnderConstruction)continue;
            if(s.Type is BuildingCatalog.WeatherControl or BuildingCatalog.Chronosphere || HasSuperBody(s.Type))
            {
                float released=_superState.TryGetValue(s,out var old)?old.Released:float.NegativeInfinity;
                if(old.Charge>=1&&s.SuperWeaponCharge<1)released=now;
                _superState[s]=(s.SuperWeaponCharge,released);
                continue;
            }
            if(s.Type==BuildingCatalog.ConstructionYard)
            {
                if(_world.ConstructionCount(s.Owner)>0)_siteStart.TryAdd(s,now);
                else _siteStart.Remove(s);
            }
            if(s.Type==BuildingCatalog.PrismTower)
            {
                float warm=BattleMedia.Number("TowerChargeSeconds",.55f,3);
                if(now-s.LastAim<.1f && s.DefenseCooldown>0 && s.DefenseCooldown<=warm)
                    _siteStart[s]=now+s.DefenseCooldown-warm;
                continue;
            }
            var ambient=BattleMedia.Cue(s.Type,"AmbientSound");
            if(ambient==null && BattleMedia.Cue(s.Type,"WorkingSound")==null)continue;
            bool powered=_world.HasPower(s.Owner);
            bool known=_siteAudio.TryGetValue(s,out var last);
            float next=last.Ambient;
            if(!IsHiddenFromPlayer(s))
            {
                if(known&&last.Powered!=powered)
                    PlayAt(BattleMedia.Cue(s.Type,powered?"WorkingSound":"NotWorkingSound"),s.CenterX,s.CenterY,.82f);
                float gap=BattleMedia.Number("AmbientInterval",9);
                if(gap>0&&ambient!=null&&now>=next)
                {
                    PlayAt(ambient,s.CenterX,s.CenterY,.45f);
                    next=now+gap;
                }
            }
            _siteAudio[s]=(powered,next);
        }
        foreach(var ray in _world.PrismRays)_siteStart[ray.Source]=ray.At;
        foreach(var pair in _superState)if(pair.Key.IsDead)_superState.Remove(pair.Key);
        foreach(var pair in _siteAudio)if(pair.Key.IsDead)_siteAudio.Remove(pair.Key);
        foreach(var pair in _siteStart)if(pair.Key.IsDead)_siteStart.Remove(pair.Key);
    }
    private (int Part, int Frame)? SitePose(Structure s, List<BuildingAnimationSource> parts)
    {
        bool super=s.Type is BuildingCatalog.WeatherControl or BuildingCatalog.Chronosphere || HasSuperBody(s.Type);
        float now=_world.MatchSeconds;
        float phase=s.SuperWeaponCharge;
        if(!super)
        {
            if(!_siteStart.TryGetValue(s,out float start))return null;
            bool prism=s.Type==BuildingCatalog.PrismTower;
            float duration=prism?BattleMedia.Number("TowerChargeSeconds",.55f,3):BattleMedia.Number("ProductionSeconds",1.6f);
            if(duration<=0||now<start||prism&&now-start>=duration)return null;
            phase=((now-start)%duration)/duration;
        }
        bool damaged=DamageState(s)>0;
        int which=0;
        if(super)
        {
            float release=BattleMedia.Number("ReleaseSeconds",1,10);
            float time=_superState.TryGetValue(s,out var state)?now-state.Released:float.PositiveInfinity;
            if(HasSuperBody(s.Type))
                foreach(var shot in _world.MissileFlights)
                    if(shot.LaunchSite==s.Id)
                        time=GameWorld.NukeTravelTime-shot.Remaining;
            float start=BattleMedia.Number("ChargeStart",.12f,1);
            if(time>=0&&time<release){which=3;phase=time/release;}
            else if(s.IsSuperWeaponReady)which=2;
            else if(phase>=start){which=1;phase=(phase-start)/Math.Max(.001f,1-start);}
        }
        if(which>=parts.Count)return null;
        var clip=parts[which];
        {
            int split=clip.HealthyCount, offset=damaged&&split<clip.Frames.Count?split:0;
            int length=offset==0?split:clip.Frames.Count-split;
            if(length<=0)return null;
            if(super && which==2)phase=(now/clip.Rate%length)/length;
            int index=offset+Math.Clamp((int)(phase*length),0,length-1);
            return (which,index);
        }
    }

    private void DrawSiteParts(Structure s,BuildingArt art,float cx,float bottom)
    {
        if (!_eventParts.TryGetValue(s.Type,out var parts) || SitePose(s,parts) is not {} pose) return;
        if(!_eventFrames.TryGetValue((s.Type,s.Owner),out var frames))
        {
            frames=new();
            foreach(var part in parts)frames.Add(part.Build(PaletteFor(s.Owner),art.CanvasWidth,art.CanvasHeight));
            _eventFrames[(s.Type,s.Owner)]=frames;
        }
        Renderer.Draw(frames[pose.Part].Frames[pose.Frame],cx-art.CanvasWidth*Zoom*.5f,bottom-art.CanvasHeight*Zoom,
            art.CanvasWidth*Zoom,art.CanvasHeight*Zoom,DamageState(s)>0 || HasSuperBody(s.Type)?1:.88f);
    }

    private void DrawBattleRay(float x,float y,float tx,float ty,int owner,float alpha,bool chrono=false,bool thin=false)
    {
        if(alpha<=0||Math.Max(x,tx)<0||Math.Min(x,tx)>Width||Math.Max(y,ty)<0||Math.Min(y,ty)>Height)return;
        var c=PaletteFor(owner).GetColor(PlayerColorStart+5);
        float r=chrono?.24f:c.R/255f,g=chrono?.95f:c.G/255f,b=chrono?1:c.B/255f;
        float width=(thin?.7f:1)*Zoom;
        int glow=GraphicsQuality.Active.BeamGlowLayers;
        Renderer.BeginAdditive();
        for(int i=glow;i>0;--i)Renderer.DrawLine(x,y,tx,ty,(3+i*2)*width,r,g,b,alpha*.32f/i);
        Renderer.DrawLine(x,y,tx,ty,Math.Max(1.5f,2.5f*width),r,g,b,alpha);
        Renderer.DrawLine(x,y,tx,ty,Math.Max(.65f,.85f*width),.96f,1,1,alpha*.96f);
        Renderer.EndAdditive();
    }
    private void DrawFieldRays()
    {
        foreach(var ray in _world.LightRays)
        {
            if(!_weatherLab&&!_revealMap&&ray.Owner!=PlayerOwner&&!_world.Fog.IsVisible(ray.X,ray.Y))continue;
            var a=WeaponScreen(ray.From);
            var b=WeaponScreen(ray.To);
            float fade=1-Math.Clamp((_world.MatchSeconds-ray.At)/ray.Life,0,1);
            if(ray.Beam==WeaponBeam.Laser)
                DrawBattleRay(a.X,a.Y,b.X,b.Y,ray.Owner,fade*fade,false,ray.Fragment);
            else DrawSpecialBeam(a,b,ray,fade);
        }
        foreach(var u in _world.Units)
        {
            if(u.EraseTarget is not {IsDead:false} t||u.IsDead||u.IsLoaded||IsHiddenFromPlayer(u)||
               t is Unit victim&&IsHiddenFromPlayer(victim)||t is Structure site&&IsHiddenFromPlayer(site))continue;
            var a=WeaponScreen(BattleMedia.FirePort(u,t.CenterX,t.CenterY,BattleMedia.Weapon(u.WeaponName)));
            var b=WeaponScreen(BattleMedia.TargetPoint(t,t.CenterX,t.CenterY));
            DrawBattleRay(a.X,a.Y,b.X,b.Y,u.Owner,
                .82f+.15f*MathF.Sin(_world.MatchSeconds*22),true);
        }
    }
}
#endif

