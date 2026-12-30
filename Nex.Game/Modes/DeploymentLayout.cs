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

    internal Cell Side(int i)=>new(Directory.X,Directory.Y+i*84,Directory.W,76);
    internal CampaignLanes Routes(IReadOnlyList<CampaignRoutes.Group> chapters)=>new(this,chapters);

    // One left-to-right run per row. Read chapter sizes from the same routes
    // that drive input, so that a side without training uses all the space.
    internal readonly struct CampaignLanes
    {
        private readonly Cell area;
        private readonly IReadOnlyList<CampaignRoutes.Group> chapters;
        private readonly float header,gap,pitch,gutter;
        private const int Columns=4;
        private static int Rows(int count)=>(count+Columns-1)/Columns;

        internal CampaignLanes(DeploymentLayout layout,IReadOnlyList<CampaignRoutes.Group> chapters)
        {
            this.chapters=chapters;
            var box=layout.Directory;
            float y=layout.Side(1).Y+layout.Side(1).H+15;
            area=new(box.X,y,box.W,layout.RouteCaption.Y-13-y);
            int rows=0;
            for(int i=0;i<chapters.Count;i++)rows+=Rows(chapters[i].Count);
            int n=chapters.Count;
            header=n<=2?39:n==3?33:28;
            gap=n<=2?26:n==3?18:9;
            pitch=Math.Min(60,(area.H-n*header-Math.Max(0,n-1)*gap+6)/Math.Max(1,rows));
            gutter=Math.Min(6,pitch*.18f);
        }

        internal Cell Chapter(int i)
        {
            float top=area.Y;
            for(int k=0;k<i;k++)top+=header+Rows(chapters[k].Count)*pitch+gap;
            return new(area.X,top,area.W,header);
        }

        internal Cell Slot(int group,int number)
        {
            var title=Chapter(group);
            int row=number/Columns,col=number%Columns;
            int span=Math.Min(Columns,chapters[group].Count-row*Columns);
            float width=title.W/span;
            return new(title.X+width*col,title.Y+header+row*pitch,width,pitch-gutter);
        }

        internal static float Tip(Cell cell)=>Math.Min(8,cell.H*.21f);
        internal int Hit(OpsCanvas g)
        {
            if(!area.Hit(g))return -1;
            for(int k=0;k<chapters.Count;k++)
            {
                var section=chapters[k];
                for(int j=0;j<section.Count;j++)
                {
                    var cell=Slot(k,j);
                    float v=(g.Y-cell.Y)/cell.H;
                    if(v<0||v>=1)continue;
                    // Hit half the gap on either side, following the actual sloping edges.
                    float inset=Tip(cell)*(.5f-Math.Abs(2*v-1));
                    float left=cell.X+(First(j)?0:inset);
                    float right=cell.X+cell.W+(Last(j,section.Count)?0:inset);
                    if(g.X>=left&&g.X<right)return section.Start+j;
                }
            }
            return -1;
        }

        internal static bool First(int j)=>j%Columns==0;
        internal static bool Last(int j,int count)=>j==count-1||First(j+1);
    }
    internal Cell Step(bool next)=>new(Directory.X+(next?210:0),Directory.Y+582,42,60);
    internal Cell RouteCaption=>new(Directory.X+43,Directory.Y+580,166,66);
    internal float Right=>Brief.X+(Campaign?17:28);
    internal float Inner=>Campaign?Brief.W-34:317;
    private float Top=>Campaign?Brief.Y:H*.5f-297;
    internal Cell Preview=>new(Right,Top+17,Inner,248);
    internal float TitleY=>Top+279;
    internal Cell Narrative=>new(Right,Top+359,Inner,198);
    internal Cell Tab(int i)=>new(Right+76*i,Narrative.Y,72,33);
    internal Cell TextPage(bool next)=>new(Right+(next?Inner-34:Inner-127),Narrative.Y,34,33);
    internal Cell Faction(int i)=>new(Right+i*160,Top+370,156,44);
    internal Cell Difficulty(int i)=>Campaign?new(Right+54+i*71,Top+571,67,40):new(Right+i*80,Top+458,77,44);
    internal Cell Deploy=>new(Right,Top+(Campaign?630:545),Inner,54);
}
#endif
