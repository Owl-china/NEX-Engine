#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nex.Engine;
using Nex.Core;
using static System.MathF;
namespace Nex.App;

// Only map generation stores the contour. GPU work stays on the render thread.
// One half-resolution RGBA texture per visible plateau, with a bounded off-screen cache.
internal sealed class ScenePlateaus : List<CliffPlateau>
{
    private const int W=728,H=480;
    private sealed class Patch(CliffPlateau site,HashSet<(int x,int y)> cells)
    {
        public int X=(site.X-site.Y)*30-W, Y=(site.X+site.Y-1)*15-H-30;
        public Texture? Mask;
        public long Last;
        public byte[] Render()=>Bake(site,cells,X,Y);
    }
    private readonly List<Patch> patches=new();
    private Task<byte[]>? pending;
    private Patch? target;
    private long frame;
    public void AddContour(CliffPlateau site,HashSet<(int x,int y)> cells)=>patches.Add(new(site,cells));
    public void ReleaseLight()
    {
        foreach(var p in patches)p.Mask?.Dispose();
        patches.Clear();
        pending=null;
        target=null;
    }
    public void DrawLight(SpriteRenderer renderer,float ox,float oy,float zoom,int width,int height,float direct,float low,float castOpacity)
    {
        if(patches.Count==0)return;
        if(pending is {IsCompleted:true} job)
        {
            if(job.IsCompletedSuccessfully)
            {
                var pixels=job.Result;
                // R/G are noon and low-sun occlusion. Keep B (rim light) unchanged.
                if(castOpacity<1)for(int p=0;p<pixels.Length;p+=4)
                {
                    pixels[p]=(byte)Round(pixels[p]*castOpacity);
                    pixels[p+1]=(byte)Round(pixels[p+1]*castOpacity);
                }
                target!.Mask=Texture.FromPixels(W,H,pixels);
            }
            else { Console.WriteLine(job.Exception); patches.Remove(target!); }
            pending=null;target=null;
        }
        frame++;
        int cached=0;
        Patch? oldest=null;
        foreach(var patch in patches)
        {
            float x=ox+patch.X*zoom,y=oy+patch.Y*zoom,w=W*2*zoom,h=H*2*zoom;
            bool near=x<width+300 && y<height+300 && x+w>-300 && y+h>-300;
            if(near)patch.Last=frame;
            if(patch.Mask==null)
            {
                if(near && pending==null) {target=patch; pending=Task.Run(patch.Render);}
                continue;
            }
            cached++;
            if(!near && (oldest==null || patch.Last<oldest.Last))oldest=patch;
            if(x<width&&y<height&&x+w>0&&y+h>0)
                renderer.CliffLight(patch.Mask,new(x,y,w,h),direct,low);
        }
        if(cached>8 && oldest!=null){oldest.Mask!.Dispose();oldest.Mask=null;}
    }
    static float Sat(float v)=>Math.Clamp(v,0,1);
    static float Soft(float a,float b,float v){float t=Sat((v-a)/(b-a));return t*t*(3-2*t);}
    static float Hash(int x,int y){
        uint k=unchecked((uint)(x*73856093 ^ y*19349663));
        k=unchecked((k^(k>>16))*0x7feb352du);k^=k>>15;
        return (k&65535)/32767.5f-1;
    }
    static float Cloud(float x,float y){
        int a=(int)Floor(x),b=(int)Floor(y);
        float u=Soft(0,1,x-a),v=Soft(0,1,y-b);
        return float.Lerp(float.Lerp(Hash(a,b),Hash(a+1,b),u),float.Lerp(Hash(a,b+1),Hash(a+1,b+1),u),v);
    }
    static void Blur(float[] src,int radius){
        var tmp=new float[W*H];int n=radius*2+1;
        for(int y=0;y<H;y++){
            float sum=0; int k=y*W;
            for(int x=-radius;x<W;x++){
                if(x+radius<W) sum+=src[k+x+radius];
                if(x>radius) sum-=src[k+x-radius-1];
                if(x>=0)tmp[k+x]=sum/n;
            }
        }
        for(int x=0;x<W;x++){
            float sum=0;
            for(int y=-radius;y<H;y++){
                if(y+radius<H)sum+=tmp[x+(y+radius)*W];
                if(y>radius)sum-=tmp[x+(y-radius-1)*W];
                if(y>=0)src[x+y*W]=sum/n;
            }
        }
    }

    static byte[] Bake(CliffPlateau site,HashSet<(int x,int y)> high,int originX,int originY)
    {
        int x0=site.X-site.RadiusX,y0=site.Y-site.RadiusY;
        var ramp=site.Ramp;
        var z=new float[W*H];
        for(int y=0;y<H;y++){
            float v=(y*2+originY)/15f+1;
            for(int x=0;x<W;x++){
                float u=(x*2+originX)/30f;
                float a=(u+v)*.5f,b=(v-u)*.5f;
                if(high.Contains(((int)a-x0,(int)b-y0))) z[y*W+x]=30;
            }
        }
        Blur(z,5);Blur(z,3);
        for(int y=0;y<H;y++){
            float v=(y*2+originY)/15f+1;
            for(int x=0;x<W;x++){
                int k=y*W+x;
                float u=(x*2+originX)/30f;
                if(z[k]>0 && z[k]<30)
                    z[k]=30*Soft(.15f,.85f,z[k]/30+.045f*Cloud(x*.12f,y*.11f)+.026f*Cloud(x*.47f,y*.5f));
                if(!ramp.Open)continue;
                var (run,lane)=ramp.FromGround((v+u)*.5f,(v-u)*.5f);
                const float length=TerrainHeight.SlopesPerCliff;
                float across=lane-CliffPlateau.LaneCount*.5f;
                float bridge=(1-Soft(1.75f,2.55f,Abs(across)))*(1-Soft(2.1f,3.3f,Abs(run-length*.5f)));
                if(bridge>0)z[k]=float.Lerp(z[k],30*Sat(1-run/length),bridge);
            }
        }
        // Project each ground column. Near faces occlude the rear slope.
        var depth=new float[W*H];
        for(int x=0;x<W;x++){
            for(int y=1;y<H;y++){
                int k=y*W+x;
                float a=y-1-z[k-W],b=y-z[k];
                if(b<=a)continue;
                for(int j=Math.Max(0,(int)Ceiling(a));j<=b;j++)
                    depth[j*W+x]=float.Lerp(z[k-W],z[k],(j-a)/(b-a));
            }
        }

        Blur(depth,2);
        var shortCast=new float[W*H];
        var longCast=new float[W*H];
        var mask=new byte[W*H*4];
        for(int y=48;y<H-50;y++)
        for(int x=80;x<W-28;x++)
        {
            int k=y*W+x;
            float alt=depth[k],ground=y+alt;
            float dx=(depth[k+3]-depth[k-3])/6;
            float dy=(depth[k+W*3]-depth[k-W*3])/6;
            float nx=dx/Sqrt(.12f+dx*dx+dy*dy);
            float exposure=Sat(.93f+.64f*nx-.17f*Soft(.1f,.68f,Sqrt(dx*dx+dy*dy)));
            float a=0,b=0;
            // Both sun elevations share a direction. Find the highest occluding angle once.
            for(int r=1;r<=64 && alt+r/2.08f<31;r++)
            {
                float rise=z[(int)(ground-.38f*r+.5f)*W+x-r]-alt;
                a=Max(a,Soft(-.2f,.85f+.064f*r,rise-r/1.04f));
                b=Max(b,Soft(-.2f,.85f+.032f*r,rise-r/2.08f));
                if(a>.998f)break;
            }
            float ao=0;
            for(int i=0;i<8;i++){
                float angle=i*PI*.25f,horizon=0;
                for(int r=3;r<=21;r*=2){
                    int tx=(int)Round(x+r*Cos(angle)),ty=(int)Round(ground+.56f*r*Sin(angle));
                    horizon=Max(horizon,Sat((z[ty*W+tx]-alt-.5f)/(r*1.86f)));
                }
                ao+=horizon*.125f;
            }
            float sun=(1-a)*exposure;
            shortCast[k]=Sat((.78f-sun)*.78f+.40f*ao);
            longCast[k]=Sat((.78f-(1-b)*exposure)*.78f+.40f*ao);
            float rim=Sat((alt-depth[k+9*W+4])*.116f)*Soft(16,29,alt);
            mask[k*4+2]=(byte)(sun*(rim*76+alt/30*(1-alt/30)*104));
            mask[k*4+3]=255;
        }
        Blur(shortCast,2); Blur(shortCast,2);
        Blur(longCast,3); Blur(longCast,2);
        for(int k=0;k<W*H;k++){
            mask[k*4]=(byte)(Sat(shortCast[k])*235);
            mask[k*4+1]=(byte)(Sat(longCast[k])*235);
        }
        return mask;
    }
}
#endif
