#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using Cell = Nex.App.OrbitalConsole.Cell;

namespace Nex.App;

// One coordinate system for the moving camera, the globe, the side panels and hit tests.
internal readonly record struct DeploymentLayout(float W,float H,bool Campaign,float Reveal=1)
{
    internal DeploymentLayout(OpsCanvas g,bool campaign=true,float reveal=1)
        :this(g.W,g.H,campaign,reveal){}
    internal Cell Directory=>Campaign?new(28-88*(1-Reveal),H*.5f-350,252,656):new(30,H*.5f-328,344,638);
    internal Cell Brief=>Campaign?new(W-400+98*(1-Reveal),H*.5f-350,368,700):new(W-402,94,371,H-186);
    internal Cell View=>new(291,18,W-702,H-100);
    internal float MaxRadius=>Radius*ConsoleProfile.Active.MaxZoom;
    internal float Radius=>Math.Min((W-684)*.423f,(H-164)*.47f);
    internal Vector2 Center=>new(View.Mid,H*.5f);
    internal Vector2 Moon=>new(View.X+60,View.Y+86);
    internal static float MoonRadius=>42*ConsoleProfile.Active.MoonScale;
    internal float SatelliteRadius(float radius)=>Math.Clamp(Vector2.Distance(Center,Moon)-radius-28,0,MoonRadius);
    internal Cell Back=>Campaign?new(Directory.X,Directory.Y+671,119,41):new(49,H-81,166,46);
    internal Cell Lens(int i)=>new(Center.X-74+52*i,H-71,44,40);

    // The skirmish browser retains its existing full-text filter and player controls.
    internal float Left=>56;
    internal float ListWidth=>304;
    internal float RowY=>H*.5f-178;
    internal Cell Search=>new(Left,RowY-103,ListWidth,41);
    internal Cell Filter(int i)=>new(Left+i*61,RowY-50,58,33);
    internal Cell Row(int i)=>new(Left,RowY+i*71,302,71);
    internal Cell Page(bool next)=>new(next?272:56,RowY+435,88,39);

    internal Cell Edition(int i,int count=3)=>new(Directory.X+i*Directory.W/count,Directory.Y,Directory.W/count,42);
    internal Cell Side(int i)=>new(Directory.X+i*129,Directory.Y+50,123,58);
    internal Cell RowsArea=>new(Directory.X,Directory.Y+120,Directory.W,476);
    internal Cell Overview=>new(Directory.X,Directory.Y+606,76,46);
    internal Cell Timeline=>new(Directory.X+78,Directory.Y+606,120,46);
    internal Cell Segment(int i,int count)=>new(Timeline.X+i*Timeline.W/count,Timeline.Y,Timeline.W/count,Timeline.H);
    internal static float CompactHeight(int count)=>Math.Min(52,476f/count);
    internal Cell CompactRow(int i,int count)
    {
        float h=CompactHeight(count);
        return new(RowsArea.X,RowsArea.Y+h*i,RowsArea.W,h);
    }
    internal float Right=>Brief.X+(Campaign?17:28);
    internal float Inner=>Campaign?Brief.W-34:317;
    private float Top=>Campaign?Brief.Y:H*.5f-297;
    internal Cell Hero=>new(Brief.X,Top,Brief.W,226);
    internal Cell Preview=>Campaign?new(Brief.X,Top,Brief.W,181):new(Right,Top+17,Inner,248);
    internal float TitleY=>Top+(Campaign?182:279);
    internal Cell PhotoButton(int i,int count)=>new(Right+Inner-28-(count-i)*24,TitleY+1,24,36);
    internal Cell PhotoPause=>new(Right+Inner-27,TitleY+1,27,36);
    internal Cell Narrative=>new(Right,Top+226,Inner,238);
    internal Cell Tab(int i)=>new(Right+59*i,Narrative.Y,46,36);
    internal Cell Atlas=>new(Right,Top+466,Inner,74);
    internal Cell Miniature=>new(Right+1,Atlas.Y+7,54,60);
    internal Cell Chart=>new(Right+4,Top+69,Inner-8,420);
    internal Cell Dismiss=>new(Right+Inner-42,Top+10,42,42);
    internal Cell Legend(int i,int count)=>new(Right+Inner*i/count,Top+502,Inner/count,39);
    internal Cell TextPage(bool next)=>new(Right+(next?Inner-34:Inner-127),Narrative.Y,34,33);
    internal Cell Faction(int i)=>new(Right+i*160,Top+370,156,44);
    internal Cell Difficulty(int i)=>Campaign?new(Right+42+i*74,Top+552,70,39):new(Right+i*80,Top+458,77,44);
    internal Cell Deploy=>new(Right,Top+(Campaign?630:545),Inner,54);
}
#endif
