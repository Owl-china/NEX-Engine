#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using Nex.Engine.Formats;
using static System.MathF;

namespace Nex.App;

// Only paints the existing RGB planes. RGBA coverage, relief, navigation and unit depth
// are owned by the previous passes. Every zoom uses the same physical anchors in U/V.
internal readonly record struct ShelfHabitats(float Reefs,float Ridges)
{
    internal static ShelfHabitats Capture(OceanOptics config) => new(config.ReefCover,config.MidShelfCover);
    private const int Width=512,Height=288;
    private const int Pitch=4*Width;
    private static readonly Lazy<Stamp[][]?> Sheet=new(()=>Load(
        Path.Combine(AppContext.BaseDirectory,"Assets","WeatherOcean","StoneGardens.dds")));
    internal static bool Available=>Sheet.Value!=null;
    internal sealed record Stamp(int Step,int X,int Y,int W,int H,byte[] Pixels);

    // Drop the transparent margins and build two prefiltered levels just once. The
    // small 256px coastal samples need the filtered colours to keep thin branches.
    internal static Stamp[][]? Load(string path)
    {
        try
        {
            var sheet=Bc7Dds.MaskedPanel(path,Pitch,4*Height).Rgba;
            var stamps=new Stamp[16][];
            for(int kind=0;kind<stamps.Length;kind++){
                int start=4*(kind%4*Width+kind/4*Height*Pitch);
                int left=Width,right=0,top=Height,bottom=0;
                for(int y=0;y<Height;y++)for(int x=0;x<Width;x++){
                    if(sheet[start+4*(x+Pitch*y)+3]==0)continue;
                    left=Math.Min(x,left);right=Math.Max(x+1,right);
                    top=Math.Min(y,top);bottom=Math.Max(y+1,bottom);
                }
                if(left>=right||top>=bottom)return null;
                left&=~3;top&=~3;right=(right+3)&~3;bottom=(bottom+3)&~3;
                int w=right-left,h=bottom-top;
                byte[] pixels=new byte[w*h*4];
                for(int j=0;j<h;j++)
                    Buffer.BlockCopy(sheet,start+4*((top+j)*Pitch+left),pixels,4*j*w,4*w);
                var large=new Stamp(1,left,top,w,h,pixels);
                var small=Half(large);
                stamps[kind]=[large,small,Half(small)];
            }
            return stamps;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException){return null;}
    }

    private static Stamp Half(Stamp src)
    {
        int w=src.W/2,h=src.H/2;
        byte[] pixels=new byte[4*w*h],data=src.Pixels;
        for(int y=0;y<h;y++)for(int x=0;x<w;x++){
            int p=4*(y*w+x),a=0,r=0,g=0,b=0;
            for(int j=0;j<2;j++)for(int i=0;i<2;i++){
                int k=4*((y*2+j)*src.W+x*2+i);
                int v=data[k+3];a+=v;
                r+=v*data[k];g+=v*data[k+1];b+=v*data[k+2];
            }
            if(a<=0)continue;
            pixels[p]=(byte)((r+a/2)/a);pixels[p+1]=(byte)((g+a/2)/a);pixels[p+2]=(byte)((b+a/2)/a);
            pixels[p+3]=(byte)((a+2)/4);
        }
        return new Stamp(src.Step*2,src.X,src.Y,w,h,pixels);
    }

    private static float Ease(float t)=>OceanRegion.Ease(t);
    internal bool Living(int profile)=>Reefs>0 && profile is 2 or 3 or 15 or 19 && Available;
    // Keep the lake palette (including the grain reference at profile 8) byte-identical.
    internal bool Rocky(int profile)=>Ridges>0 && profile is 2 or 3 or 5 or 6 or 9 or 10 or 11 or 14 or 15 or 16 or 17 or 19 && Available;

    internal void Coast(byte[] data,int profile)
    {
        if(Living(profile)){
            int kind=profile switch{2=>4,3=>0,15=>3,_=>5};
            Paint(data,256,0,256,kind,126,129,181,Reefs);
            Paint(data,256,0,256,kind^3,164,69,94,Reefs*.92f);
            Paint(data,256,0,256,kind^6,83,184,111,Reefs*.86f);
        }
        if(Rocky(profile)){
            int kind=8+(profile*5+profile/3)%8;
            Paint(data,256,256,256,kind,129,143,208,Ridges);
            Paint(data,256,256,256,kind^5,95,77,143,Ridges*.91f);
        }
    }

    internal void ExistingBeds(byte[] reef)
    {
        if(Reefs<=0 || !Available)return;
        const int w=SeabedArt.Width,h=SeabedArt.Height;
        // Keep coral and grass in different textures. A mix of sponges,
        // sea fans and plates grows on the lit flanks of the same outcrop.
        Paint(reef,w,0,h,0,258,146,586,Reefs);
        Paint(reef,w,0,h,3,812,113,510,Reefs*.95f);
        Paint(reef,w,0,h,5,683,383,601,Reefs*.91f);
        Paint(reef,w,0,h,2,185,388,412,Reefs*.87f);
        Paint(reef,w,0,h,7,361,300,570,Reefs);
        Paint(reef,w,0,h,1,716,131,485,Reefs*.94f);
    }

    private readonly record struct Patch(int Art, float U,float V,float Span,float Strength);
    private static IEnumerable<Patch> Layout(OceanRegion region,bool temperate)
    {
        // Irregular, offset strings of shoals. Neighbouring outcrops share a line of
        // strike but leave pockets of clean sand. No gameplay random numbers.
        int stage=region.Anchor;
        var random=new Random(68371+stage*4813);
        float J(float radius)=>radius*(2*random.NextSingle()-1);
        int start=random.Next(8);
        if(temperate){
            for(int k=0;k<7;k++){
                float v=-24.7f+k*8.25f+J(1.7f);
                float u=region.Break(v)-6.3f+J(1.9f);
                if(stage==22 && k==3){u=-15.7f;v=1.45f;}
                if(stage==22 && k==2){u=-17.7f;v=-8.2f;}
                int kind=stage==22 && k==3 ? 0 : (start+3*k)%8;
                yield return new(kind,u,v,stage==22&&k==3?13.8f:10.7f+J(2.8f),1);
                if(u>-21.5f)
                    yield return new((kind+5)%8,u-8.5f+J(1.2f),v+J(2.4f)+3.8f,8.6f+J(2.2f),.87f);
            }
        }
        // Reset the local seed so switching off living reefs cannot move a mid-water rock.
        random=new Random(17761+stage*3769);
        for(int k=0;k<7;k++){
            float v=-25f+8.5f*k+J(1.6f);
            float inner=region.Break(v)+1.2f,outer=region.Boundary(v)-4.2f;
            float u=float.Lerp(inner,outer,.49f+J(.19f));
            int kind=8+(stage+5*k)%8;
            if(outer-inner<3)continue;
            yield return new(kind,u,v,13.8f+J(3.1f),.94f);
            if(outer-inner>10.5f)
                yield return new(kind^3,u+(k%2==0?5.6f:-5.4f),v+3.8f+J(.97f),8.7f+J(2.4f),.75f);
        }
    }

    // The climate of a real match supersedes the biome of the original observation site.
    internal void Basin(byte[] data,int w,int stage,byte[]? relief,string? climate=null)
    {
        if((Reefs<=0 && Ridges<=0) || !Available)return;
        var site=WeatherOceanSite.Sites[stage-8];
        if(site.Thermal)return;
        bool temperate=climate==null?site.U>WeatherLabMap.West-32 && site.U<WeatherLabMap.East+32:climate=="tem";
        var region=OceanRegion.Of(stage);
        foreach(var patch in Layout(region,temperate)){
            bool living=patch.Art<8;
            float strength=(living?Reefs:Ridges)*patch.Strength;
            if(strength<=0)continue;
            float scale=w/64f;
            Paint(data,w,0,w/2,patch.Art,(32+patch.U)*scale,(32+patch.V)*.5f*scale,
                  patch.Span*scale,strength,region,climate==null?site.U:0,relief);
        }
    }

    private static void Paint(byte[] target,int w,int row,int h,int kind,float x,float y,float span,
                              float amount,OceanRegion? region=null,int worldU=0,byte[]? relief=null)
    {
        var levels=Sheet.Value![kind];
        var art=levels[span<=175?2:span<=362?1:0];
        float pixel=span/Width,scale=pixel*art.Step;
        float yAspect=w==256?1.36f:1;
        float startX=x+pixel*(art.X-Width*.5f),startY=y+pixel*yAspect*(art.Y-Height*.5f);
        bool repeat=region==null && w==SeabedArt.Width && h==SeabedArt.Height;
        int x0=(int)Ceiling(startX-.5f),x1=(int)(startX+scale*art.W);
        int y0=(int)Ceiling(startY-.5f),y1=(int)(startY+scale*yAspect*art.H);
        if(!repeat){
            x0=Math.Max(0,x0);x1=Math.Min(w,x1);
            y0=Math.Max(0,y0);y1=Math.Min(h,y1);
        }
        if(x0>=x1||y0>=y1)return;
        bool shallow=kind<8;
        var src=art.Pixels;
        float unit=64f/w;
        bool reserve=region!=null&&(region.Parts.Length>0||region.Anchor==15);
        for(int j=y0;j<y1;j++){
            int sy=Math.Clamp((int)((j+.5f-startY)/(scale*yAspect)),0,art.H-1);
            float v=2*(j+.5f)*unit-32;
            float inner=region?.Break(v)??0,outer=region?.Boundary(v)??0;
            float lo=shallow?Math.Max(-31,WeatherLabMap.West-worldU+1):inner+.3f;
            float hi=shallow?Min(Min(inner-.45f,outer-3),WeatherLabMap.East-worldU-1):outer-3;
            int left=region==null?x0:Math.Max(x0,(int)((lo+32)/unit));
            int right=region==null?x1:Math.Min(x1,(int)((hi+32)/unit));
            int zrow=Math.Clamp((int)((j+.5f)*1024/w),0,511)*1024;
            for(int i=left;i<right;i++){
                int sx=Math.Clamp((int)((i+.5f-startX)/scale),0,art.W-1);
                int p=4*(sy*art.W+sx);
                if(src[p+3]==0)continue;
                // A fragment leaving the tile continues on the opposite
                // edge. Fixed atlas panels keep their original clipping.
                int q=repeat ? 4*((j&(h-1))*w+(i&(w-1))) : 4*((row+j)*w+i);
                float a=src[p+3]*(amount/255);
                if(region!=null){
                    float u=(i+.5f)*unit-32;
                    float distance=Min(u-lo,hi-u);
                    if(distance<=0||target[q+3]<48)continue;
                    a*=Ease(distance*.45f)*Ease((target[q+3]-48)*.014f);
                    if(reserve) {
                        // Preserve the central scene, hulls, mineral vents and casts.
                        a*=Ease((u*u+.65f*v*v-58)*.013f);
                        a*=Ease((237-target[q+3])*.025f);
                    }
                    if(relief!=null){
                        int z=relief[zrow+Math.Min(1023,(int)((i+.5f)*1024/w))];
                        a*=Ease((z-120)*.077f);
                    }
                    if(a<.003f)continue;
                }
                // Use the underlying sediment colour to carry local shadows and sand
                // variation through the reef. Blue attenuation is handled by the existing water pass.
                float luma=Math.Clamp(.81f+.0017f*target[q+1],.85f,1.14f);
                if(w==256)luma*=1.10f;
                else if(shallow)luma*=.94f;
                a=Min(1,a);
                if(repeat)
                {
                    // Warm tops catch the sun; submerged bases keep the
                    // blue-green of the limestone. Leave coverage untouched.
                    float red=src[p],green=src[p+1],blue=src[p+2];
                    float chroma=Max(0,red-blue);
                    float amber=Max(0,blue-Max(red,green)-9);
                    float sun=Min(1,(chroma+amber)*.026f);
                    float shade=Min(red,Min(green,blue))*.19f;
                    float lit=1.23f*luma;
                    target[q]=Blend(target[q],Min(255,Max(0,red*1.16f+amber*1.85f+20*sun-shade)),a,lit);
                    target[q+1]=Blend(target[q+1],Min(255,Max(0,green*1.08f+amber*.71f-shade)),a,lit);
                    target[q+2]=Blend(target[q+2],Min(255,Max(0,blue*.96f-amber*1.27f-shade)),a,lit);
                    continue;
                }
                target[q]=Blend(target[q],src[p],a,luma);
                target[q+1]=Blend(target[q+1],src[p+1],a,luma);
                target[q+2]=Blend(target[q+2],src[p+2],a,luma);
            }
        }
    }
    private static byte Blend(byte bed,float rgb,float a,float gain)=>
        (byte)Min(255,.5f+bed+a*(rgb*gain-bed));
}
#endif
