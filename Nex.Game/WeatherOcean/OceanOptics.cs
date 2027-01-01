#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

// Shared visual settings. No simulation or map RNG is touched.
internal readonly record struct OceanOptics(int Stage, float Swell, float Reflection, float Clarity,
    float Caustics, float Refraction, float Shafts, float Motes,
    float ReefCover=1, float MidShelfCover=1, float BowBreak=1, float WakeFoam=1,
    float BowSpray=1, float Whitecaps=1, float FoamDrift=1, float ShoreIce=1, float ShoreBreak=1)
{
    internal static OceanOptics Default => new(2,1,1,1,1,1,1,1);
    internal SurfProfile Surf { get; init; } = SurfProfile.Default;
    internal float ShoreFilm { get; init; } = 1;
    internal float ShoreLight { get; init; } = 1;
    internal float ShelfRelief { get; init; } = 1;
    internal float WadingStrand { get; init; } = 1;
    internal float BeachWidth { get; init; } = 1;
    internal float EbbDetail { get; init; } = 1;
    internal float PeacockBand { get; init; } = 1;
    internal float SandTransmission { get; init; } = 1;
    internal float FoamLace { get; init; } = 1;
    internal float MarineTint { get; init; } = 1;
    internal float LagoonLight { get; init; } = 1;
    internal float WaveScale { get; init; } = 1;
    internal float WaveContrast { get; init; } = 1;
    internal float RockRelief { get; init; } = 1;
    internal float ReefMosaic { get; init; } = 1;
    internal float HullContact { get; init; } = 1.25f;
    internal float CushionSpray { get; init; } = .22f;
    internal float CushionFroth { get; init; } = .5f;
    internal static OceanOptics Config { get; set; } = Default;
    internal OceanOptics Read(Dictionary<string, Dictionary<string,string>> sections)
    {
        if (!sections.TryGetValue("OceanOptics", out var row)) return this;
        float Amount(string name, float previous, float min=0, float max=1.5f) =>
            row.TryGetValue(name, out var text) &&
            float.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out float value) &&
            float.IsFinite(value) ? Math.Clamp(value,min,max) : previous;
        int stage = row.TryGetValue("Stage",out var raw) && int.TryParse(raw,out int s)
            ? Math.Clamp(s,0,2) : Stage;
        float period=Amount("ShorePeriod",Surf.Period,3,12);
        return new(stage,Amount("Swell",Swell),Amount("Reflection",Reflection),Amount("Clarity",Clarity),
            Amount("Caustics",Caustics),Amount("Refraction",Refraction),Amount("Shafts",Shafts),Amount("Motes",Motes),
            Amount("ReefCover",ReefCover),Amount("MidShelfCover",MidShelfCover),
            Amount("BowBreak",BowBreak),Amount("WakeFoam",WakeFoam),Amount("BowSpray",BowSpray),
            Amount("Whitecaps",Whitecaps),Amount("FoamDrift",FoamDrift),Amount("ShoreIce",ShoreIce),
            Amount("ShoreBreak",ShoreBreak))
        {
            Surf=new(period,Amount("ShoreVariation",Surf.Variation,0,1),Amount("ShoreOverlap",Surf.Overlap,0,1),
                Amount("ShoreReach",Surf.Reach),MathF.Min(period*3,Amount("ShoreWetSeconds",Surf.WetSeconds,0,36))),
            ShoreFilm=Amount("ShoreFilm",ShoreFilm,0,1), ShoreLight=Amount("ShoreLight",ShoreLight),
            ShelfRelief=Amount("ShelfRelief",ShelfRelief,0,1),
            WadingStrand=Amount("WadingStrand",WadingStrand,0,1),
            BeachWidth=Amount("BeachWidth",BeachWidth,0,1),
            EbbDetail=Amount("EbbDetail",EbbDetail,0,1),
            PeacockBand=Amount("PeacockBand",PeacockBand,0,1),
            SandTransmission=Amount("SandTransmission",SandTransmission,0,1),
            FoamLace=Amount("FoamLace",FoamLace,0,1),
            MarineTint=Amount("MarineTint",MarineTint,0,1),
            LagoonLight=Amount("LagoonLight",LagoonLight,0,1),
            WaveScale=Amount("WaveScale",WaveScale,.5f,2f),
            WaveContrast=Amount("WaveContrast",WaveContrast),
            RockRelief=Amount("RockRelief",RockRelief,0,1),
            ReefMosaic=Amount("ReefMosaic",ReefMosaic,0,1),
            HullContact=Amount("HullContact",HullContact),
            CushionSpray=Amount("CushionSpray",CushionSpray),
            CushionFroth=Amount("CushionFroth",CushionFroth)
        };
    }

    internal OceanOptics Select(GraphicsQuality q, string? trial, bool surfaceReady)
    {
        int stage = int.TryParse(trial,out int s) && s is >=0 and <=2 ? s : Stage;
        if (!surfaceReady || stage == 0) return default;
        bool floor = stage == 2 && q.Allows(QualityLevel.Medium);
        return this with {
            Stage = stage,
            Reflection = q.Allows(QualityLevel.Low) ? Reflection : 0,
            Caustics = floor ? Caustics : 0, Refraction = floor ? Refraction : 0,
            Shafts = floor && q.LightShafts ? Shafts : 0,
            Motes = floor && q.LightShafts ? Motes*q.ParticlePercent*.01f : 0
        };
    }

    internal int Next(int stage) => stage>=Stage ? 0 : stage+1;
    internal static Vector4 Origin(Vector2 tile, float zoom) =>
        new(tile.X+30*zoom,tile.Y,1/(30*zoom),1/(15*zoom));
}

internal sealed partial class OceanMesh
{
    internal sealed partial class LabFloor
    {
        internal OceanOptics Style;
        internal int ViewStage;
        internal Vector4 WaterLight;
        internal Vector2 Flow;
        private float _lastSurfaceTime;
        internal void AdvanceFlow(SeaWaves sea, int direction)
        {
            if (Style.Stage==0) return;
            // Integrate in simulation time, including while the camera is over land.
            float dt=MathF.Max(0,sea.Time-_lastSurfaceTime);
            _lastSurfaceTime=sea.Time;
            float wind=sea.WindActivity;
            if(wind<=0 || dt==0) return;
            var (x,y)=WindForces.Direction(direction);
            Flow+=new Vector2(x,y)*(.7f*wind*dt);
        }
        internal bool SinglePass;
    }

    internal void BeginSurface(SpriteRenderer renderer, SeaWaves sea, Vector2 tile, float zoom,
        float phase, int width, int height, bool showShafts)
    {
        var lab = Laboratory;
        var quality=GraphicsQuality.Active;
        var config=OceanOptics.Config;
        var style = lab?.Style ?? (_painted ? config.Select(quality,null,true) : OceanOptics.Default);
        if (lab!=null) { lab.SinglePass=false; lab.WaterLight=default; }
        MappedSurface=false;
        if (style.Stage==0 || lab is { Optics:false } || _surfaceMap==null ||
            lab==null && (!UsesSurface || !renderer.LabSurfaceReady)) return;

        int stage=lab?.ViewStage ?? 2;
        float wind = sea.WindActivity;
        var (east,altitude) = MathF.SinCos(phase*MathF.Tau);
        float moon = Math.Clamp(-altitude*2.4f,0,1);
        float light = lab?.Lighting.X ?? SunStrength;
        float low = lab?.Lighting.Y ?? Math.Clamp(1-light,0f,1f);
        float sun = light*(.82f+.24f*low);
        float warm = low*light;
        var tint = new Vector3(1+.07f*warm,.987f-.18f*warm,.93f-.37f*warm)*sun
            + new Vector3(1.13f,1.23f,1.29f)*(.87f*moon*(1-.73f*wind));

        float f = sea.Time;
        var fresh=_visibleFresh?.Rules;
        var flow=lab?.Flow ?? Vector2.Zero;
        var view = new SurfaceLight {
            Origin = OceanOptics.Origin(tile,zoom),
            Motion = new(flow.X+.19f*f,flow.Y+.27f*f,f,sea.Tide),
            Waves = new(style.Swell,style.Reflection,style.Clarity,wind),
            Sun = new(tint,light),
            // Sky reflection follows the viewer. Relief and moving water remain world-locked.
            Path = new(1f/width,1f/height,.5f-.29f*east,.08f*east),
            Weather = new(stage==0 ? -1 : zoom,sea.Strength,low,moon),
            River = fresh==null ? default : new(InlandWater.Detail(GraphicsQuality.Active,stage,
                _visibleFresh!.GravelMap!=null),fresh.Clarity,fresh.Gravel,fresh.Rapids),
            Bank = new(lab!=null ? WeatherLabMap.West : Fresh?.Desert==true ? 10000 : -10000,
                fresh?.LakeWind ?? 0,ShoreRain,ShoreSnow),
            Setting = new(Fresh?.Urban==true ? 1 : 0,fresh?.UrbanOpacity ?? 0,fresh?.WallShade ?? 0,
                lab!=null ? 0 : Fresh?.Snow==true ? 2 : 1),
            Waterfront = _visibleFresh?.BankUV ?? default,
            District = new(fresh?.UrbanSilt ?? 0,fresh?.UrbanReflection ?? 0,
                fresh?.UrbanWaves ?? 0,fresh?.UrbanClarity ?? 0),
            Marine = _painted ? new(_lagoon,quality.Allows(QualityLevel.High) ? 3 :
                quality.Allows(QualityLevel.Medium) ? 2 : 1,style.Caustics*config.ShoreLight,style.Refraction) : default,
            // One signed climate value. Ice has no warm marine shelf.
            Brush = new(config.WaveScale,config.WaveContrast,config.MarineTint,
                optics.Cold>0 ? -1 : config.PeacockBand)
        };
        if(lab?.ViewStage==2)
            lab.WaterLight = new(style.Refraction,style.Caustics,showShafts ? style.Shafts : 0,style.Motes);
        bool active=renderer.SetLabSurface(_surfaceMap,view,_visibleFresh?.GravelMap);
        if(lab!=null) lab.SinglePass=active;
        else MappedSurface=active;
    }
}
#endif
