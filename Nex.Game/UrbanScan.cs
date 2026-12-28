#if NEX_BETA
using System;
using System.IO;
using System.Numerics;
using System.Runtime.CompilerServices;
using Nex.Engine;

namespace Nex.App;

// Only the quay style uses this set. World-space keys and filtering do not depend on
// the current camera, the chunk origin, map file order, or the order of worker tasks.
internal sealed partial class UrbanSurface
{
    private static readonly Lazy<HarborAtlas?> Scans = new(HarborAtlas.Open);
    private readonly bool allowScans = Environment.GetEnvironmentVariable("NEX_URBAN_RELIEF")!="0";
    private HarborAtlas? Port => Design==UrbanDesign.Quay && allowScans ? Scans.Value : null;

    private sealed class HarborAtlas
    {
        public readonly GroundScan Quay,Tar,Repair,Bow,Flags,Lime,Setts,Clay,
            Bond,Coursing,Piazza,Sward,Leaves,Pasture,Soil,Scree,
            Shingle,Oxide,Verge,Litter,Moss,Loam,Tread,Patina;

        HarborAtlas(string root)
        {
            GroundScan Read(string name,float period,int pixels)
                => new(Path.Combine(root,name+".dds"),period,pixels);
            Quay=Read(nameof(Quay),194,256);
            Tar=Read(nameof(Tar),38,64);
            Repair=Read(nameof(Repair),24,32);
            Bow=Read(nameof(Bow),44,64);
            Flags=Read(nameof(Flags),29,32);
            Lime=Read(nameof(Lime),36,64);
            Setts=Read(nameof(Setts),26,32);
            Clay=Read(nameof(Clay),26,32);
            Bond=Read(nameof(Bond),34,64);
            Coursing=Read(nameof(Coursing),32,64);
            Piazza=Read(nameof(Piazza),37,64);
            Sward=Read(nameof(Sward),67,128);
            Leaves=Read(nameof(Leaves),42,64);
            Pasture=Read(nameof(Pasture),155,256);
            Soil=Read(nameof(Soil),193,256);
            Scree=Read(nameof(Scree),106,128);
            Shingle=Read(nameof(Shingle),31,64);
            Oxide=Read(nameof(Oxide),49,64);
            Verge=Read(nameof(Verge),31,64);
            Litter=Read(nameof(Litter),31,64);
            Moss=Read(nameof(Moss),22,32);
            Loam=Read(nameof(Loam),173,256);
            Tread=Read(nameof(Tread),113,128);
            Patina=Read(nameof(Patina),65,128);
        }

        internal static HarborAtlas? Open()
        {
            string root=Path.Combine(AppContext.BaseDirectory,"Assets","GroundV3","Harbor03");
            if(!Directory.Exists(root))return null;
            try
            {
                var set=new HarborAtlas(root);
                Console.WriteLine("Urban | old port III, 24 scanned surfaces");
                return set;
            }
            catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException
                or ArgumentException or OverflowException or IndexOutOfRangeException or NotSupportedException)
            {
                Console.WriteLine($"Urban | using classic quay surfaces ({ex.Message})");
                return null;
            }
        }
    }

    private sealed class GroundScan
    {
        // Periods in isometric map units. A parking bay is 12.6 units wide.
        readonly record struct Level(byte[] Pixels,int Size,float Scale);
        readonly Level[] levels=new Level[3];

        public GroundScan(string file,float period,int pixels)
        {
            var img=Nex.Engine.Formats.Bc7Dds.Panel(file);
            int n=img.Width;
            if(n!=img.Height || n<4*pixels || n>1024 || (n&(n-1))!=0)
                throw new InvalidDataException(Path.GetFileName(file));
            byte[] data=img.Rgba;
            while(true)
            {
                if(n<=4*pixels)
                    levels[n==pixels?2:n==2*pixels?1:0]=new Level(data,n,n/period);
                if(n==pixels)break;
                int stride=n*4;
                var small=new byte[n*n];
                for(int y=0;y<n/2;y++)
                for(int x=0;x<n/2;x++)
                {
                    int a=(x+y*n)*8,b=4*x+2*y*n;
                    for(int j=0;j<3;j++,a++)
                        small[b+j]=(byte)((data[a]+data[a+4]+data[a+stride]+data[a+stride+4]+2)>>2);
                }
                n>>=1;
                data=small;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector3 Pixel(byte[] p,int i)=>new(p[i],p[i+1],p[i+2]);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Vector3 At(float u,float v,int mip)
        {
            ref readonly Level level=ref levels[mip];
            int n=level.Size;
            float x=u*level.Scale-.5f,y=v*level.Scale-.5f;
            int col=(int)MathF.Floor(x),row=(int)MathF.Floor(y);
            float fx=x-col,fy=y-row;
            int a=(col&(n-1))*4,b=((col+1)&(n-1))*4;
            int top=(row&(n-1))*n*4,bot=((row+1)&(n-1))*n*4;
            var p=level.Pixels;
            return Vector3.Lerp(Vector3.Lerp(Pixel(p,top+a),Pixel(p,top+b),fx),
                Vector3.Lerp(Pixel(p,bot+a),Pixel(p,bot+b),fx),fy);
        }
    }
}
#endif
