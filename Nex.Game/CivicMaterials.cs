#if NEX_BETA
using System;
using System.IO;
using System.Threading.Tasks;
using System.Runtime.CompilerServices;
using Nex.Engine;
using static System.MathF;
using V = System.Numerics.Vector3;

namespace Nex.App;

// Linear sampling of the same weathered materials on civic buildings and city ground.
// Sources are four 2x2 plates. A small gutter inside each panel excludes its neighbours.
// Mips, orientation and texel density are selected before or during the CPU bake, never by a draw.
internal sealed class CivicMaterials
{
    internal enum Finish { Asphalt, Concrete, Felt, Stucco, Brick, Slate, Zinc, Pavers,
        StreetGlass, SkyGlass, Drape, Factory, Limestone, Setts, Blacktop, WetBasalt }
    static readonly Lazy<CivicMaterials> instance = new(() =>
        new CivicMaterials(Path.Combine(AppContext.BaseDirectory,"Assets","GroundV3","UrbanV2")));
    internal static CivicMaterials Shared => instance.Value;
    readonly Plane?[] planes = new Plane?[16];

    internal CivicMaterials(string directory)
    {
        Parallel.For(0,4,plate=>
        {
            string file=Path.Combine(directory,"City"+"ABCJ"[plate]+".dds");
            if(!File.Exists(file))return;
            try
            {
                var image=Nex.Engine.Formats.Bc7Dds.Panel(file,1254,1254);
                if(image.Width!=image.Height || image.Width is <512 or >4096)return;
                for(int i=0;i<4;i++)planes[plate*4+i]=new Plane(image,i);
            }
            catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException or
                NotSupportedException or ArgumentException or IndexOutOfRangeException or OverflowException)
            { Console.WriteLine($"City material {Path.GetFileName(file)}: {e.Message}"); }
        });
        Console.WriteLine($"City V2 | {Array.FindAll(planes,p=>p!=null).Length}/16 material panels");
    }

    internal bool Has(Finish finish) => planes[(int)finish]!=null;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal V Read(Finish finish,float u,float v,int mip,V fallback)
        => planes[(int)finish] is {} sheet ? sheet.Get(u,v,mip) : fallback;

    sealed class Plane
    {
        // One texel pad on the right and bottom keeps the bilinear inner loop branchless.
        // Mirrored repeat is continuous even for the non-periodic repairs and curtains.
        const int Size=512,Levels=5;
        readonly int[][] colors=new int[Levels][];
        static V RGB(int c)=>new(c&255,(c>>8)&255,(c>>16)&255);
        static int Pack(V v)=>(int)(v.X+.5f)|((int)(v.Y+.5f)<<8)|((int)(v.Z+.5f)<<16);
        public Plane(DecodedImage image,int quadrant)
        {
            int half=image.Width/2,border=Math.Max(5,half/100),length=half-2*border;
            int left=(quadrant&1)*half+border,top=(quadrant/2)*half+border;
            var pixels=image.Rgba;
            V At(int i)=>new(pixels[i],pixels[i+1],pixels[i+2]);
            for(int level=0;level<Levels;level++)
            {
                int w=Size>>level,stride=w+1;
                var row=colors[level]=new int[stride*stride];
                for(int y=0;y<w;y++)
                {
                    for(int x=0;x<w;x++)
                    {
                        if(level==0)
                        {
                            float s=(x+.5f)*length/w,t=(y+.5f)*length/w;
                            int k=((top+(int)t)*image.Width+left+(int)s)*4;
                            float fx=s-(int)s,fy=t-(int)t;
                            var a=V.Lerp(At(k),At(k+4),fx);
                            k+=image.Width*4;
                            row[y*stride+x]=Pack(V.Lerp(a,V.Lerp(At(k),At(k+4),fx),fy));
                        }
                        else
                        {
                            var p=colors[level-1];
                            int j=(2*y)*(2*w+1)+x*2;
                            row[y*stride+x]=Pack((RGB(p[j])+RGB(p[j+1])+RGB(p[j+2*w+1])+RGB(p[j+2*w+2]))*.25f);
                        }
                    }
                    row[y*stride+w]=row[y*stride+w-1];
                }
                Array.Copy(row,(w-1)*stride,row,w*stride,stride);
            }
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float Mirror(float t)=>Abs(t-2*Floor(.5f*t+.5f));
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public V Get(float u,float v,int level)
        {
            int w=Size>>level;
            float x=Mirror(u)*(w-1),y=Mirror(v)*(w-1);
            int i=(int)x,j=(int)y,k=i+j*(w+1);
            var p=colors[level];
            float dx=x-i;
            V a=V.Lerp(RGB(p[k]),RGB(p[k+1]),dx);
            k+=w+1;
            return V.Lerp(a,V.Lerp(RGB(p[k]),RGB(p[k+1]),dx),y-j);
        }
    }
}
#endif
