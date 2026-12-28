#if NEX_BETA
using System;
using System.Collections.Generic;
using static System.MathF;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // Only immutable public scenery is eligible. No scene readback, actor list,
    // fogged bases or render targets. All sampling is done during map loading.
    private void CollectRiverScenery(Waterfront picture,InlandField field,HashSet<(int,int)> sites)
    {
        foreach(var s in _scenery)
        {
            if(s.Climate!=null)continue;
            var a=s.Layer;
            bool deck=s.Type=="URBANDECK";
            bool tree=s.Type.StartsWith("TREE",StringComparison.OrdinalIgnoreCase);
            if(!deck && !tree && (a.W<=0 || !s.Type.StartsWith("CA",StringComparison.OrdinalIgnoreCase)
                || !sites.Contains(((int)a.X,(int)a.Y))))continue;

            // Find the local river plane in the direction of the reflected ray.
            float midU=a.X-a.Y+(a.W-a.H)*.5f,midV=a.X+a.Y+(a.W+a.H)*.5f;
            float half=(a.W+a.H)*.5f;
            int limit=Math.Min(48,6+s.Height/15+(int)half*2);
            bool found=false;
            for(int j=0;j<=limit && !found;j++)
            for(int k=0;k<3 && !found;k++)
            {
                float u=midU+(k==0?0:k==1?-1:1)*Max(1,half*.72f);
                int x=(int)Floor(.5f*(midV+j+u)),y=(int)Floor(.5f*(midV+j-u));
                if((uint)x>=_mapSize || (uint)y>=_mapSize)continue;
                var reach=field.Get(x,y);
                if(!reach.Full || reach.A.Z<.13f)continue;
                picture.AddReflection(a,(s.Left-TerrainAnchorX-30)/30f,(s.Top-TerrainAnchorY)/15f,
                    s.Width,s.Height,s.Scale,s.Pixels,_world.LevelAt(x,y),deck,tree);
                found=true;
            }
        }
    }
}

internal sealed partial class Waterfront
{
    private readonly record struct Source(SceneItem Foot,float Left,float Top,int W,int H,int Scale,
        byte[] Rgba,int WaterLevel,bool Deck,bool Tree);
    private readonly List<Source> _sources=new();
    internal void AddReflection(SceneItem foot,float left,float top,int w,int h,int scale,byte[] rgba,
        int waterLevel,bool deck,bool tree) => _sources.Add(new(foot,left,top,w,h,scale,rgba,waterLevel,deck,tree));

    // Write only G. The pebble bed (R) and the contact masks (BA) are
    // shared with still ponds and must be preserved.
    internal void BakeReflection(byte[] pixels)
    {
        const int n=Alluvium.Side;
        // Alluvium leaves G at zero on urban maps.
        float sx=Transform.X*n,sy=Transform.Y*n,tx=Transform.Z*n-.5f,ty=Transform.W*n-.5f;
        foreach(var s in _sources)
        {
            var a=s.Foot;
            float tip=a.X+a.W-a.Y-a.H;
            float front=a.X+a.Y+a.W+a.H-s.WaterLevel;
            float sizeU=s.W/30f,sizeV=s.H/15f;
            float dx=30*s.Scale,dy=15*s.Scale;
            float shift=2*Max(1,front-.5f*(a.W+a.H)-s.Top-sizeV*.5f);
            int start=Math.Max(0,(int)Ceiling(tx+s.Left*sx));
            int end=Math.Min(n-1,(int)Floor(tx+(s.Left+sizeU)*sx));
            for(int x=start;x<=end;x++)
            {
                float u=(x-tx)/sx;
                // The two visible facades meet on the front isometric corner.
                float baseV=front-(s.Tree?0:Abs(u-tip));
                float far=s.Deck?s.Top+sizeV+shift:2*baseV-s.Top;
                float near=s.Deck?s.Top+shift:Max(baseV,far-sizeV);
                int y0=Math.Max(0,(int)Ceiling(ty+near*sy));
                int y1=Math.Min(n-1,(int)Floor(ty+far*sy));
                for(int y=y0;y<=y1;y++)
                {
                    float v=(y-ty)/sy;
                    float px=(u-s.Left)*dx,py=(s.Deck?v-shift-s.Top:far-v)*dy;
                    float w=0;
                    // Four subpixel taps suppress aliasing from windows and parapets.
                    for(int i=0;i<4;i++)
                    {
                        int ix=(int)Floor(px+((i&1)-.5f)*.47f*dx/sx);
                        int iy=(int)Floor(py+((i>>1)-.5f)*.47f*dy/sy);
                        if((uint)ix>=s.W*s.Scale || (uint)iy>=s.H*s.Scale)continue;
                        int index=4*(ix+iy*s.W*s.Scale);
                        byte[] b=s.Rgba;
                        float luma=(.24f*b[index]+.67f*b[index+1]+.09f*b[index+2])/255;
                        w+=b[index+3]*(1-.88f*luma);
                    }
                    float strength=s.Deck?.46f:s.Tree?.84f:1;
                    float attenuate=1-.62f*ForestDrainage.Ease((v-near)/Max(1,far-near));
                    int dst=4*(y*n+x)+1;
                    pixels[dst]=Math.Max(pixels[dst],(byte)(.25f*w*strength*attenuate+.5f));
                }
            }
        }
    }
}
#endif
