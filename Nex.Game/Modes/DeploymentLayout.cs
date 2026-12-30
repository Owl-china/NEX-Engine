#if NEX_BETA
using System;
using System.Numerics;
using Cell = Nex.App.OrbitalConsole.Cell;

namespace Nex.App;

// All coordinates are logical pixels in OpsCanvas. The hit tests, globe projection
// and the drawing code must track the same panel boundaries at any aspect ratio.
internal readonly record struct DeploymentLayout(float W,float H,bool Campaign)
{
    internal DeploymentLayout(OpsCanvas g,bool campaign=true):this(g.W,g.H,campaign){}
    internal Cell Directory => Campaign ? new(34,H*.5f-307,246,614) : new(30,H*.5f-328,344,638);
    internal Cell Brief => Campaign ? new(W-400,H*.5f-307,366,614) : new(W-402,94,371,H-186);
    internal Cell View => new(Directory.X+Directory.W+2,82,Brief.X-Directory.X-Directory.W-4,H-164);
    internal float MaxRadius => Math.Min(View.W*.48f,View.H*.5f);
    internal float Radius => Math.Min(View.W*.423f,View.H*.47f);
    internal Vector2 Center => new(View.Mid,H*.5f);
    internal Vector2 Moon => new(View.X+69,View.Y+67);
    internal const float MoonRadius=42;
    internal float Left => Campaign ? Directory.X+14 : 56;
    internal float ListWidth => Campaign ? Directory.W-28 : 304;
    internal float RowY => Campaign ? Directory.Y+126 : H*.5f-178;
    internal Cell Search => Campaign ? new(Left,Directory.Y+45,ListWidth,35) : new(Left,RowY-103,ListWidth,41);
    internal Cell Filter(int i) => Campaign ? new(Left+i*(ListWidth+2)/5,Directory.Y+87,(ListWidth-8)/5,30)
        : new(Left+i*61,RowY-50,58,33);
    internal Cell Row(int i) => Campaign ? new(Left,RowY+i*69,ListWidth,69) : new(Left,RowY+i*71,302,71);
    internal Cell Page(bool next) => Campaign ? new(Left+(next?ListWidth-64:0),Directory.Y+558,64,36)
        : new(next?272:56,RowY+435,88,39);
    internal Cell Back => new(49,H-81,166,46);

    internal float Right => Brief.X+(Campaign?16:28);
    internal float Inner => Campaign?Brief.W-32:317;
    private float Top => Campaign?Brief.Y:H*.5f-297;
    internal Cell Preview => new(Right,Top+14,Inner,187);
    internal Cell Narrative => new(Right,Top+272,Inner,165);
    internal Cell TextPage(bool next) => new(Right+(next?158:77),Narrative.Y,30,31);
    internal Cell Archive => new(Right+Inner-126,Narrative.Y,126,31);
    internal Cell Faction(int i) => Campaign ? new(Right+54+i*142,Top+448,138,37)
        : new(Right+i*160,Top+370,156,44);
    internal Cell Difficulty(int i) => Campaign ? new(Right+54+i*71,Top+492,67,37)
        : new(Right+i*80,Top+458,77,44);
    internal Cell Deploy => new(Right,Top+(Campaign?546:545),Inner,54);
}
#endif
