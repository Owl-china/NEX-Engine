using System.Numerics;
using Nex.App;
using Nex.Engine.Formats;

namespace Nex.NativeGround;

internal sealed partial class TerrainArt
{
    // At authoring time a missing neighbour must not be interpreted as water, a curb
    // or a lawn edge. Extend only the material, then cut the result by the exact mask.
    static void ExtendMaterial(Nex.Engine.Rendering.IsoTileSurface surface)
    {
        int w=surface.Width,h=surface.Height;
        var p=surface.Pixels;
        var q=new Queue<int>();
        for(int k=0;k<w*h;k++)if(p[k*4+3]!=0)q.Enqueue(k);
        void Extend(int source,int target)
        {
            if(p[4*target+3]!=0)return;
            p.AsSpan(source*4,4).CopyTo(p.AsSpan(target*4,4));
            q.Enqueue(target);
        }
        while(q.TryDequeue(out int i))
        {
            int x=i%w;
            if(x>0)Extend(i,i-1);
            if(x<w-1)Extend(i,i+1);
            if(i>=w)Extend(i,i-w);
            if(i<w*(h-1))Extend(i,i+w);
        }
    }

    internal bool SharedLight(string family) => climate=="lun" ||
        family is "clear" or "green" or "sandy" or "ruff" or "clat" or "dlat" or "glat" or
             "slope" or "rmpfx" or "water" or "shore" or "clerx";

    // Bake large-scale exposure once, not separately for each variant of a 60×30 tile.
    // Samples wrap in both axes. A native map cell therefore never resets the phase.
    internal (int Width,int Height) LightField(Stream blocks)
    {
        int width=regolith==null?512:1024,height=width/2;
        int seed=climate[0]*93+climate[2]*317;
        static float Smooth(float t) => t*t*(3-2*t);
        float Noise(int x,int y,int size,int salt)
        {
            int i=x/size,j=y/size;
            float H(int a,int b)=>(Hash(a% (width/size),b% (height/size),seed+salt)&65535)/32767.5f-1;
            float u=Smooth((x%size)/(float)size),v=Smooth((y%size)/(float)size);
            return float.Lerp(float.Lerp(H(i,j),H(i+1,j),u),float.Lerp(H(i,j+1),H(i+1,j+1),u),v);
        }
        var field=new byte[width*height*4];
        for(int y=0;y<height;y++)
        for(int x=0;x<width;x++)
        {
            float delta=9*Noise(x,y*2,128,7)+6.8f*Noise(x,y*2,64,45)+4.8f*Noise(x,y*2,32,604)+
                3.5f*Noise(x,y*2,16,99)+3.1f*Noise(x,y*2,8,381)+2.7f*Noise(x,y*2,4,5);
            if(city!=null)delta*=.52f;
            if(regolith!=null)
            {
                const int overlap=288;
                // Extract only small ridges and regolith. The lab's large fixed canyon
                // and basins would repeat at every wrap and imply false cliffs on a map.
                float Texel(int u,int v)
                {
                    int p=((v+42)*regolith.Width+u+88)*4+1,stride=regolith.Width*4;
                    var data=regolith.Pixels;
                    float blur=(data[p-20]+data[p+20]+data[p-stride*3]+data[p+stride*3]+
                        data[p+12+stride*2]+data[p-12+stride*2]+data[p+12-stride*2]+data[p-12-stride*2])*.125f;
                    return Math.Clamp(data[p]-blur,-47,48);
                }
                float ux=Smooth(Math.Min(1,x/(float)overlap)),uy=Smooth(Math.Min(1,y/(float)overlap));
                float Sample(int j)=>x<overlap?float.Lerp(Texel(x+width,j),Texel(x,j),ux):Texel(x,j);
                float m=y<overlap?float.Lerp(Sample(y+height),Sample(y),uy):Sample(y);
                delta=delta*1.25f+.36f*m+5*Noise(x,y*2,8,195)
                    +6.5f*(Noise(x+3,y*2,16,7)-Noise(x,y*2+2,16,7));
            }
            int k=4*(y*width+x);
            field[k]=field[k+1]=field[k+2]=(byte)Math.Clamp((int)MathF.Round(128+delta),0,255);
            field[k+3]=255;
        }
        var full=new byte[width*height];
        Array.Fill(full,(byte)1);
        TileFootprint.Pack(full,width,height,false,field,blocks);
        return(width,height);
    }

    Vector3 Tone(string family,int r,int g,int b)
    {
        bool snow=climate=="sno",sand=climate=="des";
        if(climate=="lun")
            return new(136,139,149);
        if(family=="water")
            return snow?new(60,84,108):sand?new(67,97,98):new(50,82,89);
        if(family=="shore")
            return snow?new(166,177,191):sand?new(166,136,102):new(122,103,79);
        if(city!=null)
        {
            if(climate=="ubn" && family=="green")return new(133,118,88);
            var kind=UrbanSurface.Identify(family,1,climate=="ubn",r,g,b);
            return kind switch {
                UrbanSurface.Kind.Lawn=>new(72,79,50),UrbanSurface.Kind.Scrub=>new(78,80,50),
                UrbanSurface.Kind.Soil=>new(106,93,68),UrbanSurface.Kind.Sand=>new(133,118,88),
                _=>new(123,120,112)
            };
        }
        var plain=snow ? new Vector3(166,178,193) : sand ? new Vector3(161,132,99) : new Vector3(76,76,44);
        var patch=snow ? new Vector3(162,175,188) : sand ? new Vector3(170,139,105) : new Vector3(122,105,83);
        var stony=snow ? new Vector3(159,171,186) : sand ? new Vector3(133,111,80) : new Vector3(68,74,38);
        var bare=snow ? new Vector3(171,181,194) : sand ? new Vector3(137,111,84) : new Vector3(93,82,64);
        return family switch {
            "green"=>patch,"ruff"=>stony,"sandy"=>bare,
            "glat"=>Vector3.Lerp(plain,patch,snow?Math.Clamp((b-r-19)/15f,0,1):sand?(r>228?1:0):
                Math.Clamp((r-g+2)/38f,0,1)*Math.Clamp((r-161)/52f,0,1)),
            "clat"=>(snow?b<211:sand?r<185:g<149||b<53)?stony:plain,
            "dlat"=>(snow?b<224:sand?g<153:g<152||r>g+7)?bare:plain,
            _=>plain
        };
    }

    // Separate the per-material mean from the local grain. Accumulate the mean with
    // alpha-aware summed areas so transparent corners cannot darken a boundary.
    void Balance(byte[] rgba,byte[] control,bool diamond,int w,int h,string family,int sub,TmpFile design,int seed,int x0,int y0)
    {
        if(control.Length==0)return;
        int stride=w+1;
        var sums=new Vector4[(w+1)*(h+1)];
        var tones=new Vector3[sums.Length];
        int n=0;
        for(int y=0;y<h;y++)
        {
            int inset=diamond?2*Math.Abs(14-y):0;
            Vector4 accum=default;
            Vector3 tone=default;
            for(int x=0;x<w;x++)
            {
                int p=(y+1)*stride+x+1;
                if(x>=inset && x<w-inset)
                {
                    int off=4*n,code=control[n++];
                    if(code!=0)
                    {
                        var (r,g,b)=palette.GetColor(code);
                        accum+=new Vector4(rgba[off],rgba[off+1],rgba[off+2],1);
                        tone+=Tone(family,r,g,b);
                    }
                }
                sums[p]=sums[p-stride]+accum;
                tones[p]=tones[p-stride]+tone;
            }
        }
        n=0;
        for(int y=0;y<h;y++)
        {
            int inset=diamond?2*Math.Abs(14-y):0;
            for(int x=inset;x<w-inset;x++,n++)
            {
                if(control[n]==0)continue;
                int a=Math.Max(0,x-7),b=Math.Min(w,x+8),u=stride*Math.Max(0,y-4),v=stride*Math.Min(h,y+5);
                var sum=sums[v+b]-sums[v+a]-sums[u+b]+sums[u+a];
                var avg=new Vector3(sum.X,sum.Y,sum.Z)/sum.W;
                int k=n*4;
                var texel=new Vector3(rgba[k],rgba[k+1],rgba[k+2]);
                var mid=(tones[v+b]-tones[v+a]-tones[u+b]+tones[u+a])/sum.W;
                var drift=Vector3.Clamp(avg-mid,new(-25),new(25));
                var color=mid+drift*.115f+(texel-avg)*(city==null?.85f:.74f);
                float grit=(Hash(x+x0,y+y0,seed)&1023)/1023f-.5f;
                var rgb=palette.GetColor(control[n]);
                if(climate=="lun")
                {
                    float shade=grit*8.5f+Math.Clamp((texel.Y-avg.Y)*.15f,-10,11);
                    if(family=="crtr")
                    {
                        // Use both footprint axes: adjoining subtiles share a single rim.
                        float du=(x-29.5f)/60f,dv=(y+1f)/30f;
                        float cx=(sub%design.Width+dv+du)/design.Width-.5f;
                        float cy=(sub/design.Width+dv-du)/design.Height-.5f;
                        float size=1.76f+((seed>>6)&255)*.0031f;
                        float xx=(cx-cy)*size,yy=(cx+cy)*size;
                        float d=MathF.Sqrt(xx*xx+yy*yy)+.042f*grit+.021f*MathF.Sin(13*xx+7*yy+seed%17)
                            +.034f*MathF.Sin(6*xx-12*yy);
                        float angle=(.84f*xx-.57f*yy)/Math.Max(d,.02f);
                        float Ring(float center,float width)
                        {
                            float k=(d-center)/width;
                            return 1/((1+k*k)*(1+k*k));
                        }
                        shade+=(23+angle*62)*Ring(.82f,.13f)-(26+angle*95)*Ring(.66f,.18f)-12*Ring(.3f,.48f);
                        shade+=grit*23*Ring(.88f,.23f);
                    }
                    else if(family=="crevas")shade+=Math.Clamp((rgb.G-159)*.62f,-75,35);
                    else if(family is "slope" or "rmpfx")shade+=Math.Clamp((rgb.G-164)*.21f,-19,18);
                    else if(family is "green" or "ruff" or "clat" or "glat")shade+=Math.Clamp((rgb.G-145)*.13f,-11,12);
                    color=mid+new Vector3(shade);
                }
                else
                {
                    if(family is "slope" or "rmpfx")
                        color+=new Vector3(Math.Clamp((rgb.G-(climate=="sno"?234:climate=="des"?177:172))*.23f,-19,17));
                    if(family=="shore")
                        color=mid+new Vector3(Math.Clamp((texel.Y-avg.Y)*.45f,-16,16)+grit*10);
                    else color+=new Vector3(grit*3);
                }
                static byte Byte(float value)=>(byte)Math.Clamp((int)(value+.5f),0,255);
                rgba[k]=Byte(color.X);rgba[k+1]=Byte(color.Y);rgba[k+2]=Byte(color.Z);
            }
        }
    }
}
