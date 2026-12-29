#if NEX_BETA
using System;
using System.Numerics;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

// Only the client interprets this row. Its values never enter the battle clock.
internal sealed class PowerSettings(RuleRow row)
{
    internal bool Enabled { get; } = row.Has("Enabled",true);
    internal bool ReadyLight { get; } = row.Has("ReadyLight",true);
    internal bool StartB { get; } = string.Equals(row["Style"],"B",StringComparison.OrdinalIgnoreCase);
    internal int Chord { get; } = row.Int("SwitchChord",887,0,4095);
    internal float StrengthA { get; } = row.Value("IntensityA",1,.25f,2);
    internal float StrengthB { get; } = row.Value("IntensityB",1,.25f,2);
    internal float Flash { get; } = row.Value("ScreenFlash",.32f,0,.65f);
    internal float Radius { get; } = row.Value("CloudScale",1,.4f,2);
    internal float Lift { get; } = row.Value("CloudLift",194,48,400);
    internal int Branches { get; } = row.Int("Branches",9,1,18);
    internal int Rain { get; } = row.Int("RainStreaks",145,0,450);
    internal float ShiftSeconds { get; } = row.Value("TransferSeconds",1.85f,.25f,5);
    internal float WardSeconds { get; } = row.Value("CurtainSeconds",1.58f,.25f,5);
    internal float Armor { get; } = row.Value("ArmorTint",.96f,0,1);
    internal float PlumeSeconds { get; } = row.Value("PlumeSeconds",7.6f,1,18);
    internal float PlumeScale { get; } = row.Value("PlumeScale",.90f,.45f,2);
    internal float Ignition { get; } = row.Value("DischargeSeconds",1.6f,.1f,5);
    internal int Fragments { get; } = row.Int("Sparks",92,0,260);
    internal bool Refract { get; } = row.Has("Refraction",true);
    internal float Feedback { get; } = row.Value("HitAfterglow",.48f,.08f,2);
    internal int Limit { get; } = row.Int("HistoryLimit",96,16,512);
    internal float PhaseLife(PowerBeat kind) => kind switch {
        PowerBeat.Transfer=>ShiftSeconds,PowerBeat.Curtain=>WardSeconds,
        PowerBeat.Detonation=>PlumeSeconds,PowerBeat.Discharge=>Ignition,_=>Feedback};
}

internal sealed class PowerView : IDisposable
{
    internal readonly GameWorld World;
    internal readonly PowerSettings Rules;
    internal readonly GraphicsQuality Quality;
    internal bool B;
    internal float Strength => B?Rules.StrengthB:Rules.StrengthA;
    internal bool Enabled { get; }
    internal float Now => World.MatchSeconds;
    internal readonly List<PowerSignal> Events=new();
    internal readonly Dictionary<IDamageable,Coat> Protected=new();
    private readonly List<IDamageable> _departed=new();
    internal readonly record struct Coat(float Start,float End,float Hit,Vector2 From)
    {
        internal bool Live(IDamageable target,float now) => now<=End+BattleClock.Step && !target.IsDead &&
            (target is Unit {IsInvulnerable:true} or Structure {IsInvulnerable:true});
    }

    internal PowerView(GameWorld world,PowerSettings settings,GraphicsQuality quality,bool capable,bool? style=null)
    {
        World=world;Rules=settings;Quality=quality;B=style??settings.StartB;
        Enabled=capable && settings.Enabled;
        if(Enabled)World.PowerPresented+=OnPower;
    }

    private void OnPower(PowerSignal a)
    {
        if (a.Beat==PowerBeat.Protected)
        {
            if(a.Subject!=null)
            {
                float end=a.Time+a.Seconds;
                if(Protected.TryGetValue(a.Subject,out var prior))end=MathF.Max(prior.End,end);
                Protected[a.Subject]=new(a.Time,end,float.NegativeInfinity,default);
            }
            return;
        }
        if (a.Beat==PowerBeat.Blocked)
        {
            if(a.Subject!=null && Protected.TryGetValue(a.Subject,out var live))
                Protected[a.Subject]=live with {Hit=a.Time,From=new Vector2(a.ToX,a.ToY)};
            return;
        }
        if(Events.Count>=Rules.Limit)Events.RemoveAt(0);
        Events.Add(a);
    }

    internal void Advance()
    {
        float t=Now;
        for(int i=Events.Count-1;i>=0;i--)
            if(t-Events[i].Time>=Rules.PhaseLife(Events[i].Beat))Events.RemoveAt(i);
        if(Protected.Count==0)return;
        _departed.Clear();
        foreach(var (target,coat) in Protected)
            if(!coat.Live(target,t))_departed.Add(target);
        foreach(var key in _departed)Protected.Remove(key);
    }

    public void Dispose()
    {
        World.PowerPresented-=OnPower;
        Events.Clear();Protected.Clear();_departed.Clear();
    }

    internal static byte[] Noise()
    {
        const int n=256;
        var bytes=new byte[n*n*4];
        // Separate from the gameplay random streams, consistent across maps and replays.
        var random=new Random(73309);
        for(int a=0;a<bytes.Length;a+=4) {bytes[a]=(byte)random.Next(256);bytes[a+3]=255;}
        for(int y=0;y<n;y++)
        for(int x=0;x<n;x++) bytes[(y*n+x)*4+1]=bytes[(((y+17)&255)*n+((x+37)&255))*4];
        return bytes;
    }
}

public sealed partial class Ra2Game
{
    private PowerView? _power;
    private Texture? _powerNoise,_powerCopy;
    private bool _powerCopied;
    private float _powerNotice;
    private bool? _powerLook;
    internal void ConfigurePowerStyle(string? style) =>
        _powerLook=style?.ToUpperInvariant() switch {"A"=>false,"B"=>true,_=>null};
    private bool PowerOn => _power is {Enabled:true};
    private bool ClassicPower => _power is {B:true};
    private PowerSettings PowerOptions => _power!.Rules;
    private GraphicsQuality PowerQuality => _power!.Quality;
    private float PowerStrength => _power!.Strength;

    private void BindPowers(bool? style=null)
    {
        if(_power?.World==_world)return;
        _power?.Dispose();
        var row=BattleRules.Active?.Row("SuperPowerFX") ?? new RuleRow(new Dictionary<string,string>());
        _power=new PowerView(_world,new PowerSettings(row),GraphicsQuality.Active,Renderer.PowerFieldsReady,style);
        if(PowerOn)_powerNoise??=Texture.FromTiledPixels(256,256,PowerView.Noise());
    }

    private void ReleasePowers()
    {
        _power?.Dispose();_power=null;
        _powerNoise?.Dispose();_powerNoise=null;
        _powerCopy?.Dispose();_powerCopy=null;
        _powerNotice=0;
    }

    private bool ChangePowerStyle(int chord)
    {
        if(!PowerOn || chord<=0 || chord!=PowerOptions.Chord)return false;
        _power!.B=!_power.B;_powerNotice=2.4f;
        return true;
    }

    private void DrawPowerNotice()
    {
        if(_powerNotice<=0 || !PowerOn)return;
        float left=MathF.Max(8,(SidebarLeft-290)*.5f);
        Renderer.Fill(left,62,290,38,.018f,.045f,.076f,.91f);
        UiText.Draw(Renderer,ClassicPower?"超武特效   B    原版时序增强":"超武特效   A    独立设计",
            left+18,69,18,ClassicPower?((byte)255,(byte)192,(byte)114):((byte)139,(byte)225,(byte)255));
    }

    private UnitLight ArmorLight(Unit u,UnitLight light)
    {
        if(!PowerOn || !u.IsInvulnerable || !_power!.Protected.TryGetValue(u,out var coat))return light;
        float t=_power.Now;
        float f=Gate(t-coat.Start,0,.17f)*Gate(coat.End-t,0,.28f);
        float crest=Gate(PowerOptions.Feedback-(t-coat.Hit),0,PowerOptions.Feedback);
        if(ClassicPower)
            return light with {ArmorTint=PowerOptions.Armor*f,
                Radiance=light.Radiance+new Vector3(.75f,.046f,.019f)*f*(.62f+crest)};
        return light with {Radiance=light.Radiance+new Vector3(.68f,.29f,.032f)*f*(.87f+crest)};
    }

    // Places every aperture on the very same terrain-height projection used by the weapon system.
    private Vector2 PowerPoint(float x,float y,float z=0) => WeaponScreen(new FirePoint(x,y,z));
    private bool VisiblePower(float x,float y,int owner) => _revealMap || _weatherLab ||
        owner==PlayerOwner || _world.Fog.IsVisible(x,y);
    private bool VisiblePower(IDamageable obj) => !obj.IsDead && obj switch {
        Unit u=>!u.IsLoaded && !u.IsDockedOnCarrier && !IsHiddenFromPlayer(u),
        Structure site=>!IsHiddenFromPlayer(site),_=>false};
    private bool InPowerView(Vector2 center,float rx,float ry) => center.X+rx>0 && center.X-rx<Width && center.Y+ry>0 && center.Y-ry<Height;
    private static float Gate(float t,float a,float b)
    {
        float k=Math.Clamp((t-a)/(b-a),0,1);
        return k*k*(3-2*k);
    }

    private Texture? PowerBackdrop()
    {
        if(!PowerOptions.Refract || !PowerQuality.PowerRefraction)return null;
        if(!_powerCopied)
        {
            if(_powerCopy==null || _powerCopy.Width!=Width || _powerCopy.Height!=Height)
            {
                _powerCopy?.Dispose();
                _powerCopy=Texture.CaptureScreen(Width,Height);
            }
            else _powerCopy.RecaptureScreen();
            _powerCopied=true;
        }
        return _powerCopy;
    }

    private void PowerQuad(PowerField type,Vector2 center,Vector2 half,float age,float alpha,
        Vector4 data,Vector4 detail=default,Vector4 glow=default,bool lens=false)
    {
        if(alpha<.001f || half.X<.5f || half.Y<.5f || !InPowerView(center,half.X,half.Y))return;
        Renderer.DrawPowerField(type,_powerNoise!,lens?PowerBackdrop():null,
            new Vector4(center-half,2*half.X,2*half.Y),new Vector4(age,ClassicPower?1:0,PowerQuality.PowerDetail,alpha),
            data,detail,glow);
    }
}
#endif
