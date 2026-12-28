#if NEX_BETA
using System;
using System.Threading.Tasks;
using static System.MathF;

namespace Nex.App;

// All projected detail and the three horizon scans see the same displaced terrain.
// LunarGround, picking, excavation, foundations and driving only ever see z.
internal sealed partial class LunarSoil
{
    private readonly CliffKit? lunarCliffs=CliffArt.Begin(GraphicsQuality.Active,"lun");
    private float[]? cliffZ;
    private sbyte[]? cliffTone;
    private float RockAlbedo(int k)=>albedo[k]+(cliffTone?[k]??0);

    private void PrepareScarps()
    {
        if(lunarCliffs==null)return;
        cliffZ=(float[])z.Clone();
        cliffTone=new sbyte[z.Length];
        SculptScarps(0,0,w,h);
    }

    // Work in local ground coordinates, never in a screenshot or projected tile.
    // Only faults, crater escarpments and adjacent scree are modified. The gradients
    // use a 12-pixel halo, so an edited area and a full recomputation agree.
    private void SculptScarps(int x0,int y0,int x1,int y1)
    {
        if(cliffZ==null || cliffTone==null || lunarCliffs is not {} art)return;
        var material=art.Stone(CliffTag.Moon);
        var style=art.Style;
        float grain=art.Quality.FieldDetail?.44f:.22f;
        int l=Math.Max(12,x0),r=Math.Min(w-12,x1);
        int top=Math.Max(12,y0),end=Math.Min(h-12,y1);
        if(l>=r || top>=end)return;
        Parallel.For(top,end,workers,j=>
        {
            int k=j*w+l;
            for(int i=l;i<r;i++,k++)
            {
                float original=z[k];
                cliffZ[k]=original;
                cliffTone[k]=0;
                float gx=(z[k+12]-z[k-12])*(1f/24),gy=(z[k+12*w]-z[k-12*w])*(1f/24);
                float dx=(z[k+4]-z[k-4])*.125f,dy=(z[k+4*w]-z[k-4*w])*.125f;
                float steep=Max(gx*gx+gy*gy,(dx*dx+dy*dy)*.57f);
                if(steep<.018f)continue;
                float slope=Sqrt(steep);
                float active=Ease((slope-(style is 'B' or 'C'?.23f:.18f))*3.1f);
                if(active==0)continue;
                float x=i-ox,y=j-oy;
                float bend=N(x*.028f,y*.021f)+.33f*N(x*.061f,y*.049f);
                float grain1=N(x*.19f,y*.16f);
                float rib=x+2.6f*bend+.5f*grain1;
                if(style=='C')rib+=3.1f*N(x*.018f,y*.015f)+.8f*N(x*.07f,y*.028f);
                float depth=y*.57f-original*.96f+2.1f*bend;
                float plate=CliffSurface.Section(style,rib,depth,bend,grain1,out float seam);
                float u=rib/(style=='C'?209f:166f),v=depth/(style=='B'?115f:146f);
                float elevation=material?.Body.At(u,v).W??0;
                float fracture=material?.Layer(1).At(u,v).W??grain1;
                float lap=(z[k+10]+z[k-10]+z[k+10*w]+z[k-10*w]-4*original)*.108f;
                float apron=Ease(.23f+lap*.77f);
                float relief=active*(1-.51f*apron);
                // Strata turn and break up around a crater. On lateral slopes
                // windless scree partially buries exposed vertical joints.
                float faceOn=Abs(gy)/(slope+.001f);
                if(style=='C')relief*=.25f+.75f*Ease(faceOn*1.19f);
                float facets=style switch
                {
                    'B'=>3.10f*plate+(.78f+.36f*bend)*Sin(original*.37f+1.41f*bend+
                        .89f*N(x*.009f,y*.008f)+.17f*grain1),
                    'C'=>3.66f*plate+.66f*N(x*.085f,y*.019f),
                    'D'=>3.52f*plate+.66f*N(x*.133f+y*.074f,y*.026f),
                    _=>3.23f*plate+.83f*bend
                };
                // Cap the displacement at the dust transition. Keep sharp shadows on
                // the exposed blocks, and a smoother, lighter foot below the break.
                float face=facets+.89f*elevation+grain*grain1+.28f*fracture;
                float chips=apron*(.37f*grain1+.25f*fracture)*art.Debris;
                cliffZ[k]=original+Math.Clamp((face*relief+chips*active)*art.Relief,-6,6);
                float tint=relief*(19*fracture-16*seam-14+7*bend)+active*(13*apron-3);
                cliffTone[k]=(sbyte)Math.Clamp((int)Round(tint*art.Shade),-92,86);
            }
        });
    }
}
#endif
