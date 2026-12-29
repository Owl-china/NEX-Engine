using System.Numerics;
using System.Windows.Media.Imaging;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.Tools;

sealed partial class StudioAssets
{
    internal sealed record Sample(Vector3 Position,int Color,float Seam,float Radius);
    internal sealed class Plan
    {
        internal readonly List<Sample> Samples=[];
        internal Vector3 Low=new(float.PositiveInfinity),High=new(float.NegativeInfinity);
        internal bool Voxel=>Samples.Count>0;
        internal BitmapSource? Sprite;
        internal double SpriteX,SpriteY;
        internal float Rear,Front,Half,Sweep;
        internal Vector2 UV(Vector3 p)
        {
            var q=(p-Low)/Vector3.Max(High-Low,new(.00001f));return new(q.X,q.Y);
        }
        internal static readonly int[] Colors=[0xffbc62,0x66d7c2,0x7aa9f7,0xf78d96,0xb39bec];
        internal BitmapSource Draw(ModelLayout model,double zoom,bool cuts,out int[] counts)
        {
            counts=new int[5];
            const int w=800,h=540;
            int[] pix=new int[w*h];float[] buffer=new float[pix.Length];Array.Fill(buffer,float.NegativeInfinity);
            foreach(var sample in Samples)
            {
                var p=sample.Position;
                int color=sample.Color;
                if(cuts)
                {
                    var uv=UV(p);
                    int part=ModelLayout.Classify(uv.X,uv.Y,sample.Seam,Rear,Front,Half,Sweep,model);
                    counts[part]++;
                    int rgb=Colors[part];
                    int Mix(int shift)=>((3*((rgb>>shift)&255)+((color>>shift)&255))/4)<<shift;
                    color=(255<<24)|Mix(16)|Mix(8)|Mix(0);
                }
                int x=(int)Math.Round(400+p.X*zoom),y=(int)Math.Round(270+p.Y*zoom);
                int r=(int)Math.Clamp(Math.Ceiling(sample.Radius*zoom*.54),1,16);
                for(int j=Math.Max(0,y-r);j<=Math.Min(h-1,y+r);j++)
                for(int i=Math.Max(0,x-r);i<=Math.Min(w-1,x+r);i++)
                {
                    int index=j*w+i;
                    if(buffer[index]>=p.Z)continue;
                    buffer[index]=p.Z;pix[index]=color;
                }
            }
            return Bitmap(w,h,pix);
        }
    }
    internal Plan OperationAsset(string image,bool building,bool infantry,float modelScale,float divisor,bool ignoreHva)
    {
        var plan=new Plan();
        if(!Safe(image))return plan;
        var file=infantry||building?null:Find(image+".vxl","ra2md/localmd","ra2md","ra2/local","ra2/cache");
        if(!File.Exists(Path.Combine(folder,"ra2","cache","unittem.pal")))return plan;
        var palette=PaletteFor("unittem");
        int Color(byte c)
        {
            var (r,g,b)=palette.GetColor(c);
            if(c is >=16 and <=31){r=(byte)(245-9*(c-16));g=(byte)(180-8*(c-16));b=(byte)(85-4*(c-16));}
            return (255<<24)|(r<<16)|(g<<8)|b;
        }
        if(file==null)
        {
            var ids=new List<string>{image};
            if(building&&image.Length>=3)ids.InsertRange(0,new[]{image[0]+"t"+image[2..],image[0]+"g"+image[2..]});
            foreach(var id in ids)
            {
                string? path=Find(id+".shp","ra2md/conqmd","ra2md/localmd","ra2/conquer","ra2/temperat","ra2/generic","ra2/tem","ra2/local","ra2/snow");
                if(path==null)continue;
                var shp=ShpFile.Parse(File.ReadAllBytes(path));
                var f=shp.Frames.FirstOrDefault(f=>f.Width>0&&f.Height>0&&f.Pixels.Any(x=>x!=0));
                if(f==null)continue;
                var pixels=new int[f.Width*f.Height];
                for(int i=0;i<pixels.Length;i++)if(f.Pixels[i]!=0)pixels[i]=Color(f.Pixels[i]);
                plan.Sprite=Bitmap(f.Width,f.Height,pixels);
                plan.SpriteX=f.X-shp.CanvasWidth*.5;plan.SpriteY=f.Y-shp.CanvasHeight*.5;
                break;
            }
            return plan;
        }
        var vxl=VxlFile.Parse(File.ReadAllBytes(file));
        var limbs=vxl.LimbsAt(0);
        var hp=Path.ChangeExtension(file,".hva");
        var hva=!ignoreHva&&File.Exists(hp)?HvaFile.Parse(File.ReadAllBytes(hp)):HvaFile.Empty;
        float extent=limbs.Max(l=>Math.Max(l.SizeX,Math.Max(l.SizeY,l.SizeZ))),largest=0;
        for(int i=0;i<hva.FrameCount;i++)for(int k=0;k<hva.LimbNames.Count;k++)
        {
            var (x,y,z)=hva.GetTranslation(i,k);largest=Math.Max(largest,MathF.Sqrt(x*x+y*y+z*z));
        }
        float unit=divisor>0?divisor:largest>extent*4?12:1;
        if(unit!=1)hva=hva.WithTranslations(i=>{
            var (x,y,z)=hva.GetTranslation(i/hva.LimbNames.Count,i%hva.LimbNames.Count);
            return (x/unit,y/unit,z/unit);
        });
        for(int k=0;k<limbs.Count;k++)
        {
            var limb=limbs[k];
            if(limb.VoxelCount==0)continue;
            var t=hva.GetTransform(0,limb.Name)??(k<hva.LimbNames.Count?hva.GetTransform(0,k):HvaTransform.Identity);
            float scale=60f*modelScale*(limb.Scale>.0001f?1f/12f/limb.Scale:1)/43f/30f;
            Vector3 At(float x,float y,float z)
            {
                var (a,b,c)=t.Apply(limb.Bounds[0]+x,limb.Bounds[1]+y,limb.Bounds[2]+z);
                return new Vector3(a,b,c)*scale;
            }
            var a0=At(0,0,0);
            if(Math.Abs(Vector3.Dot(Vector3.Cross(At(1,0,0)-a0,At(0,1,0)-a0),At(0,0,1)-a0))<1e-14f)continue;
            for(int b=0;b<8;b++)
            {
                var v=At((b&1)*limb.SizeX,((b>>1)&1)*limb.SizeY,((b>>2)&1)*limb.SizeZ);
                plan.Low=Vector3.Min(plan.Low,v);plan.High=Vector3.Max(plan.High,v);
            }
            for(int z=0;z<limb.SizeZ;z++)for(int y=0;y<limb.SizeY;y++)for(int x=0;x<limb.SizeX;x++)
            {
                if(!limb.IsSolid(x,y,z))continue;
                plan.Samples.Add(new(At(x+.5f,y+.5f,z+.5f),Color(limb.GetColor(x,y,z)),
                    .013f*MathF.Sin(y*2.8f+z*1.7f+x*1.1f),scale));
            }
        }
        return plan;
    }
}
