#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using Nex.Core;
using static System.Math;

namespace Nex.App;

// Geometry belongs to the proving ground. The renderer captures these rules once per game.
internal sealed record InlandWater
{
    internal static InlandWater Config { get; set; } = new();
    internal bool Enabled { get; init; } = true;
    internal bool Tributary { get; init; }
    internal bool Urban { get; init; } = true;
    internal bool BankPlants { get; init; } = true;
    internal bool PondWading { get; init; } = true;
    internal int PondMaxCells { get; init; } = 96;
    internal float PondMaxDepth { get; init; } = 3;
    internal float PondSpeed { get; init; } = 1;
    internal int PondDrillMap { get; init; }
    internal float PondDrillZoom { get; init; } = 3;
    internal string PondDrillUnits { get; init; } = "";
    internal bool NaturalMaps { get; init; } = true;
    internal float OpenDepth { get; init; } = 8;
    internal float StreamRadius { get; init; } = 2.15f;
    internal float UrbanOpacity { get; init; } = .25f;
    internal float WallShade { get; init; } = .84f;
    internal bool UrbanRivers { get; init; } = true;
    internal float UrbanSilt { get; init; } = .32f;
    internal float UrbanWaves { get; init; } = .82f;
    internal float UrbanClarity { get; init; } = 1f;
    internal float UrbanReflection { get; init; } = .94f;
    internal float Highlights { get; init; } = .30f;
    internal float CreekWidth { get; init; } = 3.6f;
    internal float RiverSpeed { get; init; } = .76f;
    internal float CreekSpeed { get; init; } = 1.34f;
    internal float LakeWind { get; init; } = .68f;
    internal float Clarity { get; init; } = 1f;
    internal float Gravel { get; init; } = 1f;
    internal float Rapids { get; init; } = 1f;
    internal float Estuary { get; init; } = 38f;

    internal InlandWater Read(Dictionary<string,Dictionary<string,string>> sections)
    {
        if (!sections.TryGetValue("InlandWater",out var values)) return this;
        bool Flag(string name,bool fallback) =>
            values.GetValueOrDefault(name)?.Trim().ToLowerInvariant() switch {
                "yes" or "true" or "1" => true, "no" or "false" or "0" => false, _ => fallback
            };
        float Amount(string name,float fallback,float lo=0,float hi=2) =>
            values.TryGetValue(name,out string? raw) &&
            float.TryParse(raw,NumberStyles.Float,CultureInfo.InvariantCulture,out float value) &&
            float.IsFinite(value) ? Clamp(value,lo,hi) : fallback;
        return this with {
            Enabled=Flag(nameof(Enabled),Enabled), Tributary=Flag(nameof(Tributary),Tributary),
            Urban=Flag(nameof(Urban),Urban), NaturalMaps=Flag(nameof(NaturalMaps),NaturalMaps),
            BankPlants=Flag(nameof(BankPlants),BankPlants),
            PondWading=Flag(nameof(PondWading),PondWading),
            PondMaxCells=int.TryParse(values.GetValueOrDefault(nameof(PondMaxCells)),NumberStyles.Integer,
                CultureInfo.InvariantCulture,out int count) ? Clamp(count,1,512) : PondMaxCells,
            PondMaxDepth=Amount(nameof(PondMaxDepth),PondMaxDepth,.25f,3.75f),
            PondSpeed=Amount(nameof(PondSpeed),PondSpeed,.1f,1.4f),
            PondDrillMap=int.TryParse(values.GetValueOrDefault(nameof(PondDrillMap)),NumberStyles.Integer,
                CultureInfo.InvariantCulture,out int map) ? Max(0,map) : PondDrillMap,
            PondDrillZoom=Amount(nameof(PondDrillZoom),PondDrillZoom,1,4),
            PondDrillUnits=values.GetValueOrDefault(nameof(PondDrillUnits),PondDrillUnits),
            OpenDepth=Amount(nameof(OpenDepth),OpenDepth,4,16),
            StreamRadius=Amount(nameof(StreamRadius),StreamRadius,1,4),
            UrbanOpacity=Amount(nameof(UrbanOpacity),UrbanOpacity,0,1),
            WallShade=Amount(nameof(WallShade),WallShade,0,1.5f),
            UrbanRivers=Flag(nameof(UrbanRivers),UrbanRivers),
            UrbanSilt=Amount(nameof(UrbanSilt),UrbanSilt,0,1),
            UrbanWaves=Amount(nameof(UrbanWaves),UrbanWaves),
            UrbanClarity=Amount(nameof(UrbanClarity),UrbanClarity),
            UrbanReflection=Amount(nameof(UrbanReflection),UrbanReflection,0,1.5f),
            Highlights=Amount(nameof(Highlights),Highlights,0,1),
            CreekWidth=Amount(nameof(CreekWidth),CreekWidth,2.8f,5.5f),
            RiverSpeed=Amount(nameof(RiverSpeed),RiverSpeed), CreekSpeed=Amount(nameof(CreekSpeed),CreekSpeed),
            LakeWind=Amount(nameof(LakeWind),LakeWind), Clarity=Amount(nameof(Clarity),Clarity),
            Gravel=Amount(nameof(Gravel),Gravel), Rapids=Amount(nameof(Rapids),Rapids),
            Estuary=Amount(nameof(Estuary),Estuary,12,64)
        };
    }
    internal static int Detail(GraphicsQuality q, int stage, bool materialReady) =>
        !materialReady ? 1 : stage == 1 ? Min(2,(int)q.Level) : (int)q.Level;
}

internal static class ForestDrainage
{
    // u,v use the same equal-length world diagonals as WeatherLabMap.Ground.
    // The 2:1 foreshortening is applied by the camera only, never to the flow speed.
    internal static double River(double v) => -121 + 32*Sin(v*.033) + 9*Sin(v*.067);
    internal static double RiverRadius(double v) => 11+Max(0,22-.22*v);
    internal const int Head=-220, Join=-94;
    internal static double Brook(double u)
    {
        double t=u+90;
        return 244-.58*t+7.7*Sin(t*.113)+3.2*Sin(.207*t)+.86*Sin(.436*t);
    }
    private static double BrookSlope(double u) => (Brook(u+1.5)-Brook(u-1.5))/3;

    internal static double Tributary(double u,double v,InlandWater rules)
    {
        if (!rules.Tributary || u<Head-21 || u>Join+17 || v<218 || v>344) return 100;
        double along=Clamp(u,Head,Join);
        double offset=v-Brook(along), end=u-along;
        double slope=BrookSlope(along);
        double width=rules.CreekWidth*.70710678*(1+.12*Sin(.39*u+.2)+.103*Cos(.188*u));
        // Maintain a traversable water cross-section even on steep bends. A small,
        // asymmetric spring pool terminates the upstream end.
        double normal=offset/Sqrt(1+Min(3,slope*slope));
        double edge=Sqrt(normal*normal+end*end)-width;
        double pool=Sqrt(Pow((u-Head)*.84,2)+Pow(v-Brook(Head),2))-5.4;
        return Min(edge,pool)+.24*Sin(.78*u+.39*v)+.13*Sin(.63*u-.73*v);
    }

    internal static float Ease(float x)
    {
        x=Clamp(x,0,1);
        return x*x*(3-2*x);
    }

    // Shared corner controls: advection along u/v, channel character and freshwater fraction.
    // An estuary is connected to the sea. Flood-fill alone would label the entire river as sea.
    internal static Vector4 At(int u,int v,bool lake,InlandWater rules)
    {
        if (u>=WeatherLabMap.East || v<8) return default;
        if (u<=WeatherLabMap.West || u>=0)
            return lake && v>54 ? new(0,0,0,1) : default;
        float fresh=Ease((v-8)/rules.Estuary);
        float separation=(float)Abs(u-River(v));
        if (v<88) fresh*=Ease(((float)RiverRadius(v)+14-separation)/11);
        if (fresh<=0) return default;
        float reservoir=Ease((v-378)/24f);
        float dx=(float)(River(v-2)-River(v+2))*.25f;
        float bend=(float)Abs(River(v-4)+River(v+4)-2*River(v));
        float rate=(.62f+.14f*Min(1,bend)+.12f*MathF.Cos(.114f*v))*(1-reservoir);
        var river=new Vector2(dx,-1)*(rules.RiverSpeed*rate/MathF.Sqrt(1+dx*dx));
        float character=.44f*(1-reservoir);
        if (rules.Tributary && u>=Head-13 && u<Join+3 && v is >218 and <344)
        {
            float side=Ease((separation-4)/13)*Ease((float)(13-Abs(v-Brook(u)))/6);
            float source=Ease((u-Head+3)/9f);
            float dy=(float)BrookSlope(u);
            var brook=new Vector2(1,dy)*(source*rules.CreekSpeed*(.8f+.16f*MathF.Cos(.291f*u))/MathF.Sqrt(1+dy*dy));
            river=Vector2.Lerp(river,brook,side);
            character=float.Lerp(character,.74f+.26f*source,side);
        }
        return new(river,character,fresh);
    }
}

// Cache only blocks touched by freshwater. No per-frame graph search, tile allocation
// or camera-relative phase. A one-cell halo includes the land side of each bank.
internal sealed partial class InlandField
{
    private const int Shift=4, Side=1<<Shift, Mask=Side-1;
    private readonly int _stride, _size;
    internal readonly record struct Reach(Vector4 A,Vector4 B,Vector4 C,Vector4 D)
    {
        internal bool Full => A.W==1 && B.W==1 && C.W==1 && D.W==1;
        internal bool Active => A.W+B.W+C.W+D.W>0;
        internal Vector4 Sample(float i,float j) =>
            Vector4.Lerp(Vector4.Lerp(A,B,i),Vector4.Lerp(C,D,i),j);
    }
    private readonly Reach[]?[] _blocks;
    internal InlandWater Rules { get; }
    private int Block(int x,int y) => (x>>Shift)+(y>>Shift)*_stride;
    private static int Slot(int x,int y) => (x&Mask)+((y&Mask)<<Shift);
    internal Reach Get(int x,int y)
    {
        var b=_blocks[Block(x,y)];
        return b==null ? default : b[Slot(x,y)];
    }
    internal bool Urban { get; }
    internal bool Desert { get; }
    internal bool Snow { get; }
    internal int Count { get; private set; }
    private bool _mixed;
    private InlandField(InlandWater rules,int size,bool urban=false,bool desert=false,bool snow=false)
    {
        Rules=rules;
        _size=size;
        _stride=(size+Mask)>>Shift;
        _blocks=new Reach[_stride*_stride][];
        Urban=urban; Desert=desert; Snow=snow;
    }
    private void Put(int x,int y,Reach r)
    {
        var page=_blocks[Block(x,y)]??=new Reach[Side*Side];
        page[Slot(x,y)]=r;
        _mixed|=!r.Full;
        Count++;
    }
    internal InlandField(InlandWater rules,ReadOnlySpan<(int X,int Y,int Zone)> cells,
        Func<int,int,bool> inlandCorner) : this(rules,WeatherLabMap.WorldSize)
    {
        foreach (var (x,y,_) in cells)
        {
            int u=x-y,v=x+y-2*WeatherLabMap.Center-1;
            if (v+2<=8 || u>WeatherLabMap.East) continue;
            Reach r=new(ForestDrainage.At(u,v,inlandCorner(x,y),rules),
                ForestDrainage.At(u+1,v+1,inlandCorner(x+1,y),rules),
                ForestDrainage.At(u-1,v+1,inlandCorner(x,y+1),rules),
                ForestDrainage.At(u,v+2,inlandCorner(x+1,y+1),rules));
            if (!r.Active) continue;
            Put(x,y,r);
        }
    }
}
#endif
