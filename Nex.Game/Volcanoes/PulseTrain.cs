#if NEX_BETA
using System;
using System.IO;
using System.Collections.Generic;
using static System.MathF;
using Nex.Core;
using V=System.Numerics.Vector2;
namespace Nex.App;
public sealed partial class Ra2Game
{
    internal sealed class WaveTrain
    {
        internal record struct Venting(float Time,float Intensity,float Span,int Count,bool Feed);
        internal readonly List<Venting> Beats=new();
        internal readonly VentProfile[] Shapes=[new(),new(),new(),new()];
        internal readonly List<(float At,float Size,int Rocks)> Echoes=new();
        internal float BaseSpeed=.81f,Boost=.89f,Shake=.92f,Radius=32,Glow=5.9f,Refraction=1.25f,Steam=1;
        internal float End,HeatWindow=15,Join=1.07f,Neck=.56f;
        internal const float DefaultCrustShare=.30f;
        internal float Warning=Volcano.WarningSeconds,CoolingDelay=2,Afterheat=24,CrustShare=DefaultCrustShare;
        internal float FrontDelay=1.15f,FrontSpacing=.13f,EndCoolingLead=3.65f,MinHot=1.7f;
        internal float LaunchSpread=.83f,FlightBase=1.51f,FlightPower=.76f,FlightJitter=.36f;
        internal float PoolBase=3.8f,PoolScale=.17f;
        internal float PitFade=3.25f,PitTail=2.8f;
        internal float Column=1,Fallout=1,Veil=1,AshWind=69,Suspension=16,EmberLight=.72f;
        internal int Grains=820;
        internal float Tail=>Beats[^1].Time+Beats[^1].Span;
        internal readonly string Preset;
        internal int Bombs,OnlyShape;
        internal float FloorPressure,LaunchJitter=-1,StoneScale=1,MaxRadius=1.16f;
        private readonly VentProfile? _special;
        internal VentProfile ProfileFor(int site)=>_special!=null && Supports(site)?_special:Shapes[site%Shapes.Length];
        internal bool Supports(int site)=>OnlyShape==0 || site>=12 && site%Shapes.Length+1==OnlyShape;
        internal static int Next(WaveTrain[] modes,int current,int site)
        {
            for(int k=1;k<=modes.Length;k++){
                int next=(current+k)%modes.Length;
                if(modes[next].Supports(site))return next;
            }
            throw new InvalidDataException("No common eruption preset");
        }
        internal float Minimum(float age)=>FloorPressure<=0 || age<0?0:age<Tail?FloorPressure:
            CoolingDelay>0?FloorPressure*SmoothPlume(1-(age-Tail)/CoolingDelay):0;
        internal float Release(VentSequence.Slot slot,VentProfile profile,int index,int count,float sample)
        {
            // Spread launches over each subinterval without synchronising all rocks
            // to its centre. Negative jitter preserves the normal grouped volley.
            float t=LaunchJitter<0?profile.First+(profile.Last-profile.First)*sample:
                (index+.5f+(2*sample-1)*LaunchJitter)/count;
            return slot.At+slot.Span*t;
        }
        // Read one snapshot at map entry. The menu only switches between validated
        // programs, so changing a setting never changes a pulse already in flight.
        internal static WaveTrain[] Load(string[] lines,out int selected)
        {
            string[] names=["Short","Medium","Long","Frenzy"];
            selected=1;
            foreach(string raw in lines)
            {
                var parts=raw.Split('=',2,StringSplitOptions.TrimEntries);
                if(parts.Length!=2 || parts[0]!="DefaultPreset")continue;
                selected=Array.FindIndex(names,x=>x.Equals(parts[1],StringComparison.OrdinalIgnoreCase));
                if(selected<0)throw new InvalidDataException("DefaultPreset must be Short, Medium, Long or Frenzy");
            }
            // Preserve old four-mode files. A shape-specific mode can never
            // become the default for a map that contains other volcanoes too.
            if(Array.Exists(lines,l=>l.Trim()=="[Sustained]"))names=[..names,"Sustained"];
            return Array.ConvertAll(names,name=>new WaveTrain(name,lines));
        }

        private WaveTrain(string preset,string[] lines)
        {
            Preset=preset;
            bool active=false,exclusive=false;
            float flight=1,jet=1,lift=1,runout=1,width=1,fan=1;
            VentProfile? shape=null;
            foreach(var raw in lines)
            {
                var line=raw.Trim();
                if(line.StartsWith('[')){
                    shape=null;
                    if(line.StartsWith("[Shape",StringComparison.Ordinal)){
                        if(line.Length!=9 || !line.EndsWith(']') ||
                           !int.TryParse(line.AsSpan(6,2),out int id) || id<1 || id>Shapes.Length)
                            throw new InvalidDataException("eruption-pulses.ini "+line);
                        shape=Shapes[id-1];
                    }
                    exclusive=Preset=="Sustained" && line=="[Sustained]";
                    active=shape!=null || line is "[Rhythm]" or "[Surface]" or "[Ash]" or "[Craters]" || line=="["+Preset+"]";
                    continue;
                }
                if(!active || line.Length==0 || line[0] is '#' or ';')continue;
                var parts=line.Split('=',2,StringSplitOptions.TrimEntries);
                if(parts.Length!=2)throw new InvalidDataException("eruption-pulses.ini "+line);
                var values=parts[1].Split(',',StringSplitOptions.TrimEntries);
                float At(int i,float min,float max){
                    if(i>=values.Length || !float.TryParse(values[i],System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture,out float f) || !float.IsFinite(f) || f<min||f>max)
                        throw new InvalidDataException("eruption-pulses.ini "+line);
                    return f;
                }
                int Whole(int index,int min,int max){
                    float f=At(index,min,max);
                    if((int)f!=f)throw new InvalidDataException("eruption-pulses.ini "+line);
                    return (int)f;
                }
                if(shape!=null){shape.Read(parts[0],values,At,Whole);continue;}
                if(exclusive){
                    switch(parts[0]){
                        case "OnlyShape":OnlyShape=Whole(0,1,Shapes.Length);continue;
                        case "FloorPressure":FloorPressure=At(0,0,1.3f);continue;
                        case "LaunchJitter":LaunchJitter=At(0,0,.49f);continue;
                        case "StoneScale":StoneScale=At(0,.75f,1.3f);continue;
                        case "FlightScale":flight=At(0,.75f,1.8f);continue;
                        case "JetScale":jet=At(0,.5f,2);continue;
                        case "LiftScale":lift=At(0,.5f,1.5f);continue;
                        case "RunoutScale":runout=At(0,.5f,1.6f);continue;
                        case "WidthScale":width=At(0,.5f,1.5f);continue;
                        case "FanScale":fan=At(0,.5f,1.8f);continue;
                        case "MaxRadius":MaxRadius=At(0,.4f,1.6f);continue;
                    }
                }
                switch(parts[0])
                {
                    case "Warning":Warning=At(0,3,15);break;
                    case "CoolingDelay":CoolingDelay=At(0,0,4);break;
                    case "Afterheat":Afterheat=At(0,0,90);break;
                    case "CrustShare":CrustShare=At(0,.10f,.65f);break;
                    case "FrontDelay":FrontDelay=At(0,0,3);break;
                    case "FrontSpacing":FrontSpacing=At(0,0,.4f);break;
                    case "EndCoolingLead":EndCoolingLead=At(0,0,8);break;
                    case "MinHot":MinHot=At(0,.1f,4);break;
                    case "LaunchSpread":LaunchSpread=At(0,.35f,1);break;
                    case "FlightBase":FlightBase=At(0,1,2);break;
                    case "FlightPower":FlightPower=At(0,0,.8f);break;
                    case "FlightJitter":FlightJitter=At(0,0,.5f);break;
                    case "PoolBase":PoolBase=At(0,1,6);break;
                    case "PoolScale":PoolScale=At(0,0,.25f);break;
                    case "Pulse":
                        int n=Whole(3,1,24);
                        Beats.Add(new(At(0,0,120),At(1,.1f,1.3f),At(2,.15f,2),n,Whole(4,0,1)==1));Bombs+=n;break;
                    case "Echo":Echoes.Add((At(0,0,10),At(1,0,5),Whole(2,0,12)));break;
                    case "Finish":End=At(0,15,120);break;
                    case "HeatWindow":HeatWindow=At(0,8,25);break;
                    case "Join":Join=At(0,0,1.3f);break;
                    case "Neck":Neck=At(0,.20f,.85f);break;
                    case "PitFade":PitFade=At(0,1,5);break;
                    case "PitTail":PitTail=At(0,.5f,6);break;
                    case "BaseSpeed":BaseSpeed=At(0,.4f,1.2f);break;
                    case "PressureBoost":Boost=At(0,0,1.5f);break;
                    case "Shake":Shake=At(0,0,1.5f);break;
                    case "AlarmRadius":Radius=At(0,0,38);break;
                    case "CoolingGlow":Glow=At(0,0,10);break;
                    case "Refraction":Refraction=At(0,0,3);break;
                    case "Steam":Steam=At(0,0,2);break;
                    case "Column":Column=At(0,0,2);break;
                    case "Fallout":Fallout=At(0,0,2);break;
                    case "Veil":Veil=At(0,0,2);break;
                    case "EmberLight":EmberLight=At(0,0,1);break;
                    case "AshWind":AshWind=At(0,0,150);break;
                    case "Suspension":Suspension=At(0,6,24);break;
                    case "Grains":Grains=Whole(0,0,1400);break;
                }
            }
            if(Preset=="Sustained"){
                if(OnlyShape==0)throw new InvalidDataException("Sustained requires OnlyShape");
                _special=Shapes[OnlyShape-1].Scaled(flight,jet,lift,runout,width,fan);
            }
            if(Beats.Count==0||Tail>End-4||!Beats[0].Feed||Beats[0].Time!=0)
                throw new InvalidDataException($"Missing first feed or cooling time in {Preset}");
            for(int i=1;i<Beats.Count;i++)
                if(Beats[i].Time<Beats[i-1].Time+Beats[i-1].Span)
                    throw new InvalidDataException($"Overlapping pulse {i+1} in {Preset}");
        }
        internal Venting BeatFor(int k)
        {
            foreach(var w in Beats){if(k<w.Count)return w;k-=w.Count;}
            throw new ArgumentOutOfRangeException(nameof(k));
        }
        internal static float PressureAt(float elapsed,float span,float power)
        {
            float t=elapsed/span;
            return power*SmoothPlume(t*7)*SmoothPlume((1.06f-t)*1.7f);
        }
        internal static float RiseAt(float age,float at,float lead,float power)=>
            power*SmoothPlume((age-at+lead)/(.91f*lead))*SmoothPlume((at+.12f-age)*5);
        internal float LeadTime(int i)=>i==0?1.3f:Math.Clamp((Gap(i-1)-Beats[i-1].Span)*.8f,.18f,1.8f);
        internal float Pressure(float age)
        {
            float intensity=Minimum(age);
            foreach(var w in Beats)
            {
                if(age<w.Time)break;
                if(age>w.Time+w.Span*1.06f)continue;
                intensity=Max(intensity,PressureAt(age-w.Time,w.Span,w.Intensity));
            }
            return intensity;
        }
        internal float Gap(int i)=>i+1<Beats.Count?Beats[i+1].Time-Beats[i].Time:End-Beats[i].Time;
        internal float BuildUp(float age){
            float b=0;
            for(int i=0;i<Beats.Count;i++){
                var w=Beats[i];
                // Compression starts after the preceding jet recedes.
                b=Max(b,RiseAt(age,w.Time,LeadTime(i),w.Intensity));
            }
            return b;
        }
    }
    private WaveTrain[] _waveModes=[];
    private int _waveIndex;
    private WaveTrain _waves=>_waveModes[_waveIndex];
    private float Breath(int site)
    {
        float t=_elapsed+(site-12)*1.39f;
        return .5f+.33f*Sin(t*1.19f)+.17f*Cos(t*.71f+2.3f);
    }
    private readonly Dictionary<int,Nex.Engine.Formats.SoundClip> _beatCache=new();
    private void PrepareBeatSounds()
    {
        // Keep the attack of the existing explosion. Shape its decay to the next
        // onset, so the 4.85 s source never drowns out a rapid follow-up.
        const int hz=22050;
        var raw=VolcanicClip("burst").Samples;
        int skip=(int)(.065f*hz);
        // The envelope is determined only by the sample count. Voices read
        // the same PCM independently and keep their own gain and playhead.
        for(int i=0;i<_waves.Beats.Count;i++)
        {
            var beat=_waves.Beats[i];
            string key="burst"+i;
            float duration=Min(_waves.Gap(i)*.90f,1.02f+1.52f*beat.Span);
            int n=Math.Min(raw.Length-skip,(int)(duration*hz));
            if(!_beatCache.TryGetValue(n,out var clip))
            {
                var data=raw.AsSpan(skip,n).ToArray();
                for(int k=0;k<n;k++){
                    float decay=SmoothPlume((n-k-1)/(.74f*n));
                    data[k]=(short)Round(data[k]*decay*SmoothPlume(k/(hz*.009f)));
                }
                _beatCache[n]=clip=new(data,hz);
            }
            _fxBank[key]=clip;
        }
    }
    private void PressureStep(float previous)
    {
        var source=_active!;
        for(int i=0;i<_waves.Beats.Count;i++)
        {
            var w=_waves.Beats[i];
            if(previous>=w.Time || _age<w.Time)continue;
            float k=w.Intensity;
            EmitAsh(source,i,w);
            if(i>0 && _sequence.Fronts[i]>0)LaunchPioneers(source,i);
            float gap=_waves.Gap(i);
            ShakeScreen(source.X,source.Y,11*k*_waves.Shake,Min(.83f*gap,1.1f+w.Span),1560,7.4f,source);
            ShakeScreen(source.X,source.Y,2.1f*k*_waves.Shake,Min(gap,3.5f),1560,5.6f,source);
            Cue("burst"+i,.68f*k);
        }
    }
    // Keep the old slope paths, not the full channel textures. The player can
    // focus or start another volcano while loose rocks are still falling.
    private sealed class Aftershock(int site,WaveTrain settings,Channel[] channels)
    {
        internal readonly int Site=site;
        internal readonly WaveTrain Settings=settings;
        internal readonly (Channel.Point[] Bank,int Foot)[] Paths=
            Array.ConvertAll(channels,c=>(c.Bank,c.Foot));
        internal float Time;
    }
    private readonly List<Aftershock> _echoes=new();
    private void EchoStep(float dt)
    {
        for(int i=_echoes.Count-1;i>=0;i--)
        {
            var echo=_echoes[i];
            float old=echo.Time;echo.Time+=dt;
            bool live=false;
            foreach(var e in echo.Settings.Echoes)
            {
                if(echo.Time<e.At+3.7f)live=true;
                if((old>0 && old>=e.At) || echo.Time<e.At)continue;
                var c=_world.Volcanoes[echo.Site];
                ShakeScreen(c.X,c.Y,e.Size*echo.Settings.Shake,1.25f,1600,6,null,.16f);
                float gain=VentAudibility(echo.Site,0);
                if(gain<.01f)continue;
                PlayFx("tremor",.074f*e.Size*gain);
                if(e.Rocks>0)PlayFx("snap",.066f*e.Size*gain);
            }
            if(!live)_echoes.RemoveAt(i);
        }
    }
    private void DrawLateRocks()
    {
        foreach(var echo in _echoes)
        {
            var (x,y)=RangeOrigin(echo.Site);
            foreach(var e in echo.Settings.Echoes)
            for(int k=0;k<e.Rocks;k++){
                int seed=191*k+(int)(e.At*251);
                float t=echo.Time-e.At-HashE(seed)*.42f;
                if(t<0||t>3.25f)continue;
                var c=echo.Paths[seed%echo.Paths.Length];
                float start=.23f+.38f*HashE(seed+7);
                float f=Min(1,t/(1.36f+HashE(seed+51)*.67f));
                float index=c.Foot*float.Lerp(start,1,f*f*(2.2f-1.2f*f));
                int a=Math.Min(c.Bank.Length-2,(int)index);
                var p=c.Bank[a];var q=c.Bank[a+1];
                float dx=(k%3==1?-1:1)*(31+HashE(seed+17)*42);
                float sx=x+(float.Lerp(p.U,q.U,index-a)+dx+Sin(f*13+seed)*5)*Zoom;
                float sy=y+float.Lerp(p.Y,q.Y,index-a)*Zoom;
                float hop=f*4;hop-=Floor(hop);
                float h=4*hop*(1-hop)*(1-f)*(12+26*HashE(seed+13));
                float z=Zoom*(4+HashE(seed+12)*6);
                GroundFragment(sx,sy,z,seed,SmoothPlume((3.25f-t)*1.2f),h*Zoom);
                if(f<1 && hop<.44f)DustPuff(sx,sy,1.25f*z,hop,.23f*(1-hop),seed,4);
            }
        }
    }
    private sealed partial class Wildlife
    {
        internal int WakeHerd(int site,float range)
        {
            var (x,y)=LabRanges.Center(site);
            V p=new(x,y);
            int n=0;
            foreach(var herd in _hazardPacks)
            {
                if(herd.Members.Count==0||V.DistanceSquared(herd.Home,p)>range*range)continue;
                Flee(herd,p,true);herd.BlastCooldown=_clock+.55f;n+=herd.Members.Count;
            }
            return n;
        }
    }
}
#endif
