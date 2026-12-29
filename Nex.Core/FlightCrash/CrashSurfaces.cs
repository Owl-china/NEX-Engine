using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;

namespace Nex.Core;

public enum CrashSurfaceKind { Ground, Sand, Snow, Water, Forest, Mountain, Building, Deck }

internal sealed record CrashMaterial(float Height, float Restitution, float Friction, bool AllowSlide,
    bool Stop, float DamagePerEnergy, float DamageCap, bool ClearDecoration, bool Ignite,
    int Particles, float Duration, Vector3 Tint);

internal readonly record struct CrashSurface(CrashSurfaceKind Kind, float Ground, float Height, Vector3 Normal,
    IDamageable? Target = null)
{
    internal CrashMaterial Material => CrashSurfaces.Material(Kind);
    internal float Top => Ground + Height;
    internal float Restitution => Material.Restitution;
    internal float Friction => Material.Friction;
    internal bool Water => Kind == CrashSurfaceKind.Water;
    internal bool AllowSlide => Material.AllowSlide && !Stop;
    internal bool Stop => Material.Stop;
}

public readonly record struct CrashContact(CrashSurfaceKind Kind, Vector3 Point, float StartTime,
    int Particles, float Duration, Vector3 Tint);

public static class CrashSurfaces
{
    internal sealed record Table(bool Enabled, float SlopeProbe, float SlopeThreshold, float DeckScanRadius,
        float DeckMargin, float DeckHalfWidth, float FloatSeconds, float SinkSeconds, float SinkDepth,
        float BobAmplitude, float BobFrequency, string WaterSplash, CrashMaterial[] Materials,
        Dictionary<string,float> Roofs);
    private static readonly string DefaultText = EmbeddedText();
    internal static Table Settings { get; private set; } = Parse(null);
    internal static CrashMaterial Material(CrashSurfaceKind kind) => Settings.Materials[(int)kind];

    private static string EmbeddedText()
    {
        using var stream=typeof(CrashSurfaces).Assembly.GetManifestResourceStream("Nex.CrashSurfaces.ini")!;
        using var reader=new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static void Load(string? path) => LoadText(path!=null && File.Exists(path) ? File.ReadAllText(path) : null);
    internal static void LoadText(string? text) => Settings=Parse(text);
    private static Table Parse(string? text)
    {
        var sections=UnitRules.ParseSections(DefaultText);
        const string general="CrashSurfaces", roofs="BuildingHeights";
        if (text!=null)
            foreach (var (name,row) in UnitRules.ParseSections(text))
            {
                if (!sections.TryGetValue(name,out var section))
                    throw new InvalidDataException($"CrashSurfaces.ini 未知节 [{name}]");
                foreach (var (key,value) in row)
                {
                    if (!name.Equals(roofs,StringComparison.OrdinalIgnoreCase) &&
                        !(name.Equals(general,StringComparison.OrdinalIgnoreCase) ? sections[general] : sections["Ground"]).ContainsKey(key))
                        throw new InvalidDataException($"CrashSurfaces.ini 未知字段 [{name}] {key}");
                    section[key]=value;
                }
            }

        string current=general;
        string Tag(string key) => sections[current].GetValueOrDefault(key) ?? sections["Ground"][key];
        InvalidDataException Invalid(string key) => new($"CrashSurfaces.ini [{current}] {key} 无效");
        float Number(string key,float min=0,float max=float.MaxValue,string? value=null)
        {
            if (!float.TryParse(value??Tag(key),NumberStyles.Float,CultureInfo.InvariantCulture,out float f) ||
                !float.IsFinite(f) || f<min || f>max) throw Invalid(key);
            return f;
        }
        bool Flag(string key) => Tag(key).ToLowerInvariant() switch
        {
            "true" or "1" or "yes" => true,
            "false" or "0" or "no" => false,
            _ => throw Invalid(key)
        };
        var materials = new CrashMaterial[Enum.GetValues<CrashSurfaceKind>().Length];
        foreach (var kind in Enum.GetValues<CrashSurfaceKind>())
        {
            current = kind.ToString();
            var rgb=Tag("Tint").Split(',');
            if (rgb.Length!=3 || !int.TryParse(Tag("Particles"),out int count) || count is <0 or >512)
                throw Invalid("Tint/Particles");
            var color = new Vector3(Number("Tint",0,1,rgb[0]), Number("Tint",0,1,rgb[1]), Number("Tint",0,1,rgb[2]));
            materials[(int)kind] = new(Number("Height"),Number("Restitution",0,1), Number("Friction"),
                Flag("AllowSlide"),Flag("Stop"),Number("DamagePerEnergy"),Number("DamageCap"),
                Flag("ClearDecoration"),Flag("Ignite"),count,Number("Duration",.001f),color);
        }
        var heights=new Dictionary<string,float>(StringComparer.OrdinalIgnoreCase);
        current=roofs;
        foreach (var key in sections[roofs].Keys) heights[key]=Number(key);
        current=general;
#if NEX_BETA
        if (!Enum.TryParse<SplashTier>(Tag("WaterSplash"),true,out var tier) || !Enum.IsDefined(tier))
            throw Invalid("WaterSplash");
#endif
        return new Table(Flag("Enabled"), Number("SlopeProbe",.001f), Number("SlopeThreshold"),
            Number("DeckScanRadius"), Number("DeckMargin"), Number("DeckHalfWidth"), Number("FloatSeconds"),
            Number("SinkSeconds",.001f), Number("SinkDepth"), Number("BobAmplitude"), Number("BobFrequency"),
            Tag("WaterSplash"),materials,heights);
    }

    internal static float GroundAt(GameWorld? world,float x,float y) =>
        world==null || !Settings.Enabled || !world.IsInside(x,y) ? 0 : world.CrashElevation(x,y);
    internal static CrashSurface Sample(GameWorld? world,float x,float y) =>
        world==null || !Settings.Enabled || !world.IsInside(x,y)
            ? new(CrashSurfaceKind.Ground,0,0,Vector3.UnitZ)
            : world.SampleCrashSurface(x,y);
}

public sealed partial class GameWorld
{
    private Func<float,float,float>? _crashElevation;
    private Func<int,int,CrashSurfaceKind>? _crashBiome;
    public void SetCrashTerrain(Func<float,float,float> elevation,Func<int,int,CrashSurfaceKind> biome)
    {
        _crashElevation=elevation;
        _crashBiome=biome;
    }
    // FlightTerrain.Surface 是地形投影以上的山体高度。Minimum 只用于存活飞机的避障。
    internal float CrashElevation(float x,float y) => _crashElevation?.Invoke(x,y) ?? LevelAt((int)x,(int)y)*.5f;
#if NEX_BETA
    private Dictionary<int,Structure>? _crashRoofs;
    private int _crashRoofRevision;
#endif
    private Structure? RoofAt(int x,int y)
    {
#if NEX_BETA
        if (_crashRoofs==null || _crashRoofRevision!=ObstacleRevision)
        {
            _crashRoofs ??= new();
            _crashRoofs.Clear();
            foreach (var building in _structures)
                for (int j=building.Y;j<building.Y+building.Height;++j)
                for (int i=building.X;i<building.X+building.Width;++i)
                    _crashRoofs[j*Width+i]=building;
            _crashRoofRevision=ObstacleRevision;
        }
        return _crashRoofs.GetValueOrDefault(y*Width+x);
#else
        return _structures.Find(s=>s.Contains(x,y));
#endif
    }
    private float Relief(float x,float y) =>
#if NEX_BETA
        _flightTerrain?.Sample(x,y).Surface ??
#endif
        0;
    private float CrashElevationWithRelief(float x,float y)
    {
        x=Math.Clamp(x,0,MathF.BitDecrement((float)Width));
        y=Math.Clamp(y,0,MathF.BitDecrement((float)Height));
        return CrashElevation(x,y)+Relief(x,y);
    }

    internal CrashSurface SampleCrashSurface(float x,float y)
    {
        int i=(int)x,j=(int)y;
        var cfg=CrashSurfaces.Settings;
        float ground=CrashElevation(x,y), relief=Relief(x,y);
        var terrain=TerrainAt(i,j);
        if (RoofAt(i,j) is {IsDead:false} building)
        {
            float height=cfg.Roofs.GetValueOrDefault(building.Type,CrashSurfaces.Material(CrashSurfaceKind.Building).Height);
            if (height>0)
                return new(CrashSurfaceKind.Building,ground,height+relief,Vector3.UnitZ,building);
        }
        if (terrain==TerrainType.Water)
        {
            if (FindCrashDeck(x,y,cfg,out float height) is {} ship)
                return new(CrashSurfaceKind.Deck,ground,height,Vector3.UnitZ,ship);
            return new(CrashSurfaceKind.Water,ground,0,Vector3.UnitZ);
        }
        float r=cfg.SlopeProbe;
        float sx=CrashElevationWithRelief(x-r,y)-CrashElevationWithRelief(x+r,y);
        float sy=CrashElevationWithRelief(x,y-r)-CrashElevationWithRelief(x,y+r);
        var normal=Vector3.Normalize(new Vector3(sx,sy,2*r));
        var kind=_crashBiome?.Invoke(i,j) ?? (terrain==TerrainType.Decoration ? CrashSurfaceKind.Forest : CrashSurfaceKind.Ground);
        if (kind==CrashSurfaceKind.Forest)
        {
            var forest=CrashSurfaces.Material(kind);
            if (terrain==TerrainType.Decoration && forest.ClearDecoration && forest.Height>0)
                return new(kind,ground,relief+forest.Height,normal);
            kind=CrashSurfaceKind.Ground;
        }
        if (terrain==TerrainType.Rock || relief>0 || sx*sx+sy*sy > 4*r*r*cfg.SlopeThreshold*cfg.SlopeThreshold)
            kind=CrashSurfaceKind.Mountain;
        return new(kind,ground,relief,normal);
    }

    private Unit? FindCrashDeck(float x,float y,CrashSurfaces.Table cfg,out float height)
    {
        height=0;
        GetBucketRange(x,y,cfg.DeckScanRadius,cfg.DeckScanRadius,out int left,out int right,out int top,out int bottom);
        for(int by=top;by<=bottom;by++)
        for(int bx=left;bx<=right;bx++)
        foreach(var unit in _unitBuckets[by*_bucketColumns+bx])
        {
            if(unit.IsDead || unit.IsLoaded || !IsCarrier(unit)) continue;
            var pads=UnitArtRules.DeckPadsFor(unit.Type);
            int count=Math.Min(UnitArtRules.DeckPadCountFor(unit.Type),pads.Length);
            if(count<=0) continue;
            float scale=UnitArtRules.ModelScaleFor(unit.Type)/UnitArtRules.DefaultModelScale;
            float dx=x-unit.X,dy=y-unit.Y,c=MathF.Cos(unit.BodyAngle),s=MathF.Sin(unit.BodyAngle);
            float along=dx*c+dy*s, across=dy*c-dx*s;
            float minX=float.PositiveInfinity,maxX=float.NegativeInfinity;
            float minY=float.PositiveInfinity,maxY=float.NegativeInfinity;
            for(int k=0;k<count;k++)
            {
                var pad=pads[k];
#if NEX_BETA
                if(ModelLayout.For(unit.Type) is {} layout&&layout.ChangesPlacement(ModelLayout.Body))
                {
                    var posed=layout.DeckGame(new(pad.Forward,pad.Lateral,pad.Height),scale)/scale;
                    pad=(posed.X,posed.Y,posed.Z);
                }
#endif
                minX=MathF.Min(minX,pad.Forward);
                maxX=MathF.Max(maxX,pad.Forward);
                minY=MathF.Min(minY,pad.Lateral);
                maxY=MathF.Max(maxY,pad.Lateral);
            }
            if (along<(minX-cfg.DeckMargin)*scale || along>(maxX+cfg.DeckMargin)*scale ||
                across<(minY-cfg.DeckHalfWidth)*scale || across>(maxY+cfg.DeckHalfWidth)*scale) continue;
            height=CarrierPadPosition(unit,0).Height;
            return unit;
        }
        return null;
    }

    internal void ApplySurfaceContact(Unit source,CrashSurface surface,float energy)
    {
        var m=surface.Material;
        if(surface.Kind==CrashSurfaceKind.Forest && m.ClearDecoration)
        {
            ClearDecoration((int)source.X,(int)source.Y);
            if(m.Ignite) _effects.Add(new Effect(EffectKind.Explosion,source.X,source.Y,1,m.Duration));
        }
#if NEX_BETA
        if(surface.Water)
            EmitWaterImpact(source.X,source.Y,Enum.Parse<SplashTier>(CrashSurfaces.Settings.WaterSplash,true));
#endif
        if (surface.Target is { IsDead:false } victim && m.DamageCap>0 && m.DamagePerEnergy>0 && energy>0)
            DamageUnit(victim,MathF.Min(m.DamageCap,m.DamagePerEnergy*energy),source);
    }
}

public sealed partial class Unit
{
    private List<CrashContact>? _crashContacts;
    public IReadOnlyList<CrashContact> CrashContacts => _crashContacts ?? (IReadOnlyList<CrashContact>)Array.Empty<CrashContact>();
    public bool CrashInWater {get; private set;}
    public float CrashFloatScale => CrashInWater ?
        Math.Clamp(1-(DeadTime-CrashSurfaces.Settings.FloatSeconds)/CrashSurfaces.Settings.SinkSeconds,0,1) : 1;
    public float CrashFloatOffset => CrashInWater ?
        MathF.Sin(DeadTime*CrashSurfaces.Settings.BobFrequency)*CrashSurfaces.Settings.BobAmplitude*CrashFloatScale
            -CrashSurfaces.Settings.SinkDepth*(1-CrashFloatScale) : 0;

    internal void ContactSurface(CrashSurface surface,float energy)
    {
        var m=surface.Material;
        CrashInWater=surface.Water;
        if (CrashWorld is not {} world || !CrashSurfaces.Settings.Enabled) return;
        (_crashContacts??=new()).Add(new(surface.Kind,new(X,Y,surface.Height),world.MatchSeconds,m.Particles,m.Duration,m.Tint));
        world.ApplySurfaceContact(this,surface,energy);
    }
}
