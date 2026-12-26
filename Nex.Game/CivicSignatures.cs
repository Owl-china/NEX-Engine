#if NEX_BETA
using System;
using System.IO;
using System.Collections.Concurrent;
using System.Collections.Generic;
using static System.MathF;
using Nex.Engine;
using V=System.Numerics.Vector3;

namespace Nex.App;

internal sealed partial class CivicMesh
{
    // Rectangles are authored in the transparent master. NativeWidth and Forward
    // register each silhouette to the original site's projected centre in native pixels.
    internal readonly record struct Signature(char Plate,int Left,int Top,int Right,int Bottom,
        int NativeWidth,float Forward,float Exposure);
    internal static readonly Dictionary<string,Signature> Portraits=new(StringComparer.OrdinalIgnoreCase)
    {
        ["CAEGYP03"]=new('D',579,105,1246,600,142,.17f,.87f),
        ["CAWASH19"]=new('D',39,644,603,1246,102,.15f,1.05f),
        ["CAEAST01"]=new('D',757,635,1094,1254,56,.15f,1f),
        ["CALOND05"]=new('E',229,0,404,628,47,.19f,.99f),
        ["CAPARS01"]=new('E',723,0,1156,645,169,.19f,1.10f),
        ["CAPARS12"]=new('F',45,20,577,600,191,.21f,.91f),
        ["CALOND04"]=new('F',646,43,1228,563,225,.18f,.89f),
        ["CALOND06"]=new('F',77,640,521,1240,156,.22f,.85f),
        ["CAWASH16"]=new('F',648,723,1224,1211,207,.18f,1f),
        ["CAWASH01"]=new('G',27,105,602,547,196,.14f,.84f),
        ["CASYDN03"]=new('G',649,104,1233,568,252,.20f,.86f),
        ["CATEXS02"]=new('G',17,779,609,1158,177,.17f,.82f),
        ["CACOLO01"]=new('G',647,643,1237,1223,180,.18f,.85f),
        ["CASEAT01"]=new('H',204,2,426,642,65,.11f,.90f),
        ["CACHIG06"]=new('H',780,13,1105,649,95,.19f,.90f),
        ["CALA05"]=new('H',2,731,608,1196,189,.14f,.78f),
        ["CASANF05"]=new('H',645,682,1237,1238,231,.20f,.90f),
        ["CAOILD"]=new('I',73,21,552,605,95,.13f,1.05f),
        ["CAPOWR"]=new('I',648,10,1197,613,108,.13f,1f),
        ["CASLAB"]=new('I',18,653,616,1250,152,.2f,.93f),
        ["CAAIRP"]=new('I',641,651,1238,1230,143,.15f,.98f),
        ["CANEWY04"]=new('K',108,12,485,614,137,.17f,.95f),
        ["CAEURO05"]=new('K',750,41,1131,611,64,.15f,.97f),
        ["CARUS01"]=new('K',58,648,550,1249,184,.15f,.91f),
        ["CAPARS11"]=new('K',667,668,1213,1246,148,.19f,.81f),
        ["CAPRS03"]=new('L',9,95,619,546,230,.15f,.91f),
        ["CARUS03"]=new('L',635,37,1244,582,178,.22f,.78f),
        ["CAWASH17"]=new('L',7,707,617,1175,217,.16f,.83f),
        ["CATRAN03"]=new('L',642,633,1236,1235,188,.20f,.94f),
        ["CAPARS04"]=new('M',47,8,544,703,100,.23f,.89f),
        ["CAPARS05"]=new('M',644,3,1212,709,119,.21f,.85f),
        ["CAPARS06"]=new('N',51,30,578,668,109,.21f,.90f),
        ["CALOND02"]=new('N',672,8,1195,662,94,.18f,.90f),
        ["CALOND03"]=new('N',54,669,570,1253,90,.20f,.94f)
    };
    static readonly ConcurrentDictionary<char,Lazy<DecodedImage?>> portraits=new();
    internal static DecodedImage? PortraitPlate(string folder,char plate)
    {
        string file=Path.Combine(folder,"City"+plate+".png");
        if(!File.Exists(file))return null;
        try
        {
            var img=PngDecoder.Decode(file);
            if(img.Width!=1254 || img.Height!=1254 || img.Rgba[3]!=0)return null;
            return img;
        }
        catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException or
            NotSupportedException or ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            Console.WriteLine($"Civic plate {plate}: {e.Message}");
            return null;
        }
    }

    Sprite? Portrait(GraphicsQuality quality)
    {
        if(!Portraits.TryGetValue(plan.Id,out var pic))return null;
        var source=portraits.GetOrAdd(pic.Plate,p=>new Lazy<DecodedImage?>(()=>
            PortraitPlate(Path.Combine(AppContext.BaseDirectory,"Assets","GroundV3","UrbanV2"),p)));
        if(source.Value is not {} img)return null;
        int scale=quality.TerrainFactor;
        int width=pic.NativeWidth;
        float ratio=(float)(pic.Right-pic.Left)/width;
        int height=(int)Ceiling((pic.Bottom-pic.Top)/ratio);
        int w=width+4,h=height+4;
        int ox=(int)Round((W-H)*.5f-width*.5f)-2;
        int oy=(int)Round((W+H)*.25f+pic.Forward*width)-height-2;
        var rgba=new byte[w*h*scale*scale*4];
        int[] front=new int[w],crest=new int[w*scale];
        Array.Fill(crest,h*scale);
        float footprint=ratio/scale,extent=Max(1,footprint)*.5f;
        // Area samples accumulate coverage before colour, avoiding a fringe on the steeples.
        bool visible=false;
        for(int j=0;j<height*scale;j++)
        {
            float y=pic.Top+(j+.5f)*footprint;
            int y1=Math.Max((int)Floor(y-extent),pic.Top),y2=Math.Min((int)Ceiling(y+extent),pic.Bottom);
            for(int i=0;i<width*scale;i++)
            {
                float x=pic.Left+(i+.5f)*footprint;
                int x1=Math.Max((int)Floor(x-extent),pic.Left),x2=Math.Min((int)Ceiling(x+extent),pic.Right);
                float sum=0;
                V c=default;
                for(int b=y1;b<y2;b++)
                {
                    float fy=Min(y+extent,b+1)-Max(y-extent,b);
                    for(int a=x1;a<x2;a++)
                    {
                        int p=(b*img.Width+a)*4;
                        float weight=fy*(Min(x+extent,a+1)-Max(x-extent,a))*img.Rgba[p+3];
                        sum+=weight;
                        c+=new V(img.Rgba[p],img.Rgba[p+1],img.Rgba[p+2])*weight;
                    }
                }
                float alpha=sum/(4*extent*extent);
                if(alpha<8)continue;
                c/=sum;
                float fx=(i+.5f)/scale,fy0=(j+.5f)/scale;
                if(alpha>60)
                {
                    visible=true;
                    crest[i]=Math.Min(j,crest[i]);
                    front[i/scale+2]=j/scale+2;
                }
                float side=Ramp(width*.41f,width*.69f,fx);
                float luma=.27f*c.X+.61f*c.Y+.12f*c.Z;
                float age=Field(fx*.07f,fy0*.086f);
                float weather=Rand(i+variant,j)-.5f;
                float shadow=Ramp(.81f,.98f,fy0/height)*.105f;
                c=Tone(c,.86f)*pic.Exposure*(1.04f-.13f*side-shadow)+new V(4,6,8);
                if(patina!=0)
                {
                    float stone=Ramp(53,140,luma);
                    c*=patina==1?new V(.93f,.97f,.99f):new V(1.04f,.98f,.91f);
                    c+=new V(stone*Field(fx*.033f+patina,fy0*.057f)*20);
                }
                c+=new V(age*8+weather*(quality.FieldDetail?6:3));
                if(season==Climate.Snow)
                {
                    float depth=(j-crest[i])/(float)scale;
                    float snow=Ramp(41,151,luma)*Ramp(width*.2f,width*.02f,depth+age*3);
                    c=V.Lerp(c*new V(.88f,.92f,.97f)+new V(8,10,14),new V(203,214,223)+new V(26*age),snow*.84f);
                }
                if(season==Climate.Arid)
                    c=V.Lerp(c,new V(182,149,107),Limit(.104f+age*.107f+shadow*1.86f));
                int q=4*((j+2*scale)*w*scale+i+2*scale);
                rgba[q]=(byte)Clamp(c.X);rgba[q+1]=(byte)Clamp(c.Y);rgba[q+2]=(byte)Clamp(c.Z);
                rgba[q+3]=(byte)Clamp((alpha-8)*255/247);
            }
        }
        if(!visible)return null;
        int sw=w+(int)Ceiling(h*(SunX-SunY))+14;
        int sh=h+(int)Ceiling(h*(SunX+SunY)*.5f)+14;
        byte[] shade=quality.SceneryShadows?PortraitShadow(rgba,front,w,h,scale,sw,sh):Array.Empty<byte>();
        return new(ox,oy,w,h,scale,rgba,shade,sw,sh);
    }

    // Project the alpha silhouette onto the same receiver and in the same sun direction
    // as the mesh baker. A gap between supports remains open at ground level.
    static byte[] PortraitShadow(byte[] rgba,int[] front,int w,int h,int scale,int sw,int sh)
    {
        var output=new byte[sw*sh*4];
        var cast=new byte[sw*sh];
        var contact=new byte[sw*sh];
        float last=h-3;
        for(int x=2;x<w-2;x++)
        {
            if(front[x]==0)continue;
            bool grounded=front[x]>=last-Min(w*.33f,h*.36f);
            float foot=grounded?front[x]:last-w*.15f;
            if(grounded)
            {
                for(int j=-3;j<=3;j++)for(int i=-5;i<=5;i++)
                {
                    float weight=Limit(1-i*i*.031f-j*j*.091f);
                    int p=(front[x]+6+j)*sw+x+6+i;
                    contact[p]=Math.Max(contact[p],(byte)(weight*weight*118));
                }
            }
            for(int y=2;y<=front[x];y++)
            {
                int coverage=0;
                for(int j=0;j<scale;j++)for(int i=0;i<scale;i++)
                    coverage+=rgba[((y*scale+j)*w*scale+x*scale+i)*4+3];
                if(coverage<scale*scale*17)continue;
                float z=Max(0,foot-y);
                int sx=(int)(x+6.5f+(SunX-SunY)*z);
                int sy=(int)(foot+6.5f+(SunX+SunY)*.5f*z);
                byte ink=(byte)Clamp((coverage/(255f*scale*scale))*(131-Min(32,z*.16f)));
                int k=sy*sw+sx;
                cast[k]=Math.Max(cast[k],ink);
                cast[k+sw]=Math.Max(cast[k+sw],ink);
                cast[k+1]=Math.Max(cast[k+1],ink);
            }
        }
        for(int j=2;j<sh-2;j++)for(int i=2;i<sw-2;i++)
        {
            int k=j*sw+i;
            float cover=contact[k],shade=0;
            for(int y=-2;y<=2;y++)for(int x=-2;x<=2;x++)
                shade+=(3-Abs(x))*(3-Abs(y))*cast[k+y*sw+x];
            float opacity=cover+(1-cover/255)*shade/81;
            if(opacity<.5f)continue;
            output[k*4]=17;output[k*4+1]=24;output[k*4+2]=34;
            output[k*4+3]=(byte)Clamp(opacity);
        }
        return output;
    }
}
#endif
