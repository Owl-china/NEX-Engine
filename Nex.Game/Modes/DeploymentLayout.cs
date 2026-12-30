#if NEX_BETA
using System;
using System.Numerics;
using Cell = Nex.App.OrbitalConsole.Cell;

namespace Nex.App;

internal enum PanelStyle { Route,Grid,Minimal }

// Menu, campaign camera, input and rendering share the exact same logical geometry.
// Only the two panel anchors move during an entrance. A style change never moves a planet.
internal readonly record struct DeploymentLayout(float W,float H,bool Campaign,PanelStyle Style=PanelStyle.Route,float Reveal=1)
{
    internal DeploymentLayout(OpsCanvas g,bool campaign=true,PanelStyle style=PanelStyle.Route,float reveal=1)
        :this(g.W,g.H,campaign,style,reveal){}
    internal Cell Directory=>Campaign?new(28-88*(1-Reveal),H*.5f-350,252,656):new(30,H*.5f-328,344,638);
    internal Cell Brief=>Campaign?new(W-400+98*(1-Reveal),H*.5f-350,368,700):new(W-402,94,371,H-186);
    internal Cell View=>new(282,82,W-684,H-164);
    internal float MaxRadius=>Math.Min(View.W*.48f,View.H*.5f);
    internal float Radius=>Math.Min(View.W*.423f,View.H*.47f);
    internal Vector2 Center=>new(View.Mid,H*.5f);
    internal Vector2 Moon=>new(View.X+69,View.Y+67);
    internal const float MoonRadius=42;
    internal Cell Back=>Campaign?new(Directory.X,Directory.Y+671,119,41):new(49,H-81,166,46);
    internal Cell StyleButton(int i)=>new(Center.X-161+i*110,23,102,40);
    internal Cell Lens(int i)=>new(Center.X-74+52*i,H-71,44,40);

    // The skirmish browser retains its existing full-text filter and player controls.
    internal float Left=>56;
    internal float ListWidth=>304;
    internal float RowY=>H*.5f-178;
    internal Cell Search=>new(Left,RowY-103,ListWidth,41);
    internal Cell Filter(int i)=>new(Left+i*61,RowY-50,58,33);
    internal Cell Row(int i)=>new(Left,RowY+i*71,302,71);
    internal Cell Page(bool next)=>new(next?272:56,RowY+435,88,39);

    internal Cell Side(int i)
    {
        var b=Directory;
        return Style switch
        {
            PanelStyle.Grid=>new(b.X+i*131,b.Y,121,144),
            PanelStyle.Minimal=>new(b.X,b.Y+20+i*86,b.W,77),
            _=>new(b.X,b.Y+i*84,b.W,76)
        };
    }
    internal Cell Chapter(int i,int count)
    {
        var b=Directory;
        float span=(b.W+4)/Math.Max(1,count);
        return Style switch
        {
            PanelStyle.Grid=>new(b.X+i*span,b.Y+170,span-4,46),
            PanelStyle.Minimal=>new(b.X+i*span,b.Y+231,span-4,38),
            _=>new(b.X+2,b.Y+184+i*146,b.W-4,28)
        };
    }
    internal Cell Slot(int group,int number,int count)
    {
        var b=Directory;
        if(Style==PanelStyle.Grid)
            return new(b.X+64*(number%4),b.Y+241+79*(number/4),60,71);
        if(Style==PanelStyle.Minimal)
        {
            float pitch=b.W/Math.Max(1,count);
            return new(b.X+number*pitch,b.Y+486,pitch,39);
        }
        // A continuous two-row route, with a turn at the end of each chapter's first row.
        int col=number%6,row=number/6;
        if((row&1)!=0)col=5-col;
        return new(b.X+42*col+1,b.Y+218+146*group+43*row,40,40);
    }
    internal Cell Step(bool next)=>new(Directory.X+(next?210:0),Directory.Y+582,42,60);
    internal Cell RouteCaption=>new(Directory.X+43,Directory.Y+580,166,66);
    internal float Right=>Brief.X+(Campaign?17:28);
    internal float Inner=>Campaign?Brief.W-34:317;
    private float Top=>Campaign?Brief.Y:H*.5f-297;
    internal Cell Preview=>Style switch
    {
        PanelStyle.Grid=>new(Right,Top+101,Inner,208),
        PanelStyle.Minimal=>new(Right,Top+285,Inner,216),
        _=>new(Right,Top+17,Inner,212)
    };
    internal float TitleY=>Top+(Style==PanelStyle.Route?243:12);
    internal Cell Narrative=>new(Right,Top+(Style==PanelStyle.Minimal?95:323),Inner,175);
    internal Cell Tab(int i)=>new(Right+76*i,Narrative.Y,72,33);
    internal Cell TextPage(bool next)=>new(Right+(next?Inner-34:Inner-127),Narrative.Y,34,33);
    internal Cell Archive=>new(Right,Top+512,113,41);
    internal Cell Client=>new(Right+119,Top+512,Inner-119,41);
    internal Cell Faction(int i)=>new(Right+i*160,Top+370,156,44);
    internal Cell Difficulty(int i)=>Campaign?new(Right+54+i*71,Top+571,67,40):new(Right+i*80,Top+458,77,44);
    internal Cell Deploy=>new(Right,Top+(Campaign?630:545),Inner,54);
}
#endif
