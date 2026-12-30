using Nex.Engine.Formats;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Nex.Tools;

// Read only files in the known art directories. No asset data is embedded in the editor or exported.
sealed partial class StudioAssets(string root)
{
    public string Root=>root;
    readonly string folder=Path.Combine(root,"assets","YR","MixFiles");
    readonly Dictionary<string,BitmapSource?> icons=new(Store.Eq);
    readonly Dictionary<string,Voxel[]> geometry=new(Store.Eq);
    readonly Dictionary<string,Palette> palettes=new();
    readonly record struct Voxel(double X,double Y,double Z,int Color);
    readonly Dictionary<(string,double,float,double,double),BitmapSource> frames=new();
    public void Clear(){frames.Clear();icons.Clear();geometry.Clear();palettes.Clear();orbit=null;}
    Palette PaletteFor(string name)
    {
        if(!palettes.TryGetValue(name,out var pal))palettes[name]=pal=Palette.LoadFile(Path.Combine(folder,"ra2","cache",name+".pal"));
        return pal;
    }
    static bool Safe(string code)=>code.Length is >0 and <60&&code.All(c=>char.IsAsciiLetterOrDigit(c)||c is '_' or '-');
    string? Find(string file,params string[] dirs)
    {
        foreach(var dir in dirs)
        {
            var path=Path.Combine(folder,dir,file);
            if(File.Exists(path))return path;
        }
        return null;
    }
    static BitmapSource Bitmap(int w,int h,int[] pix)
    {
        var bmp=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,pix,w*4);bmp.Freeze();return bmp;
    }
    public BitmapSource? Icon(string code)
    {
        if(!Safe(code))return null;
        if(icons.TryGetValue(code,out var image))return image;
        if(icons.Count>480)icons.Clear();
        try
        {
            var file=Find(code+".shp","langmd/cameomd","language/cameo","ra2/cache");
            if(file!=null)
            {
                var f=ShpFile.Parse(File.ReadAllBytes(file)).Frames[0];
                var pal=PaletteFor("cameo");
                var pixels=new int[f.Width*f.Height];
                for(int i=0;i<pixels.Length;i++)
                {
                    var (r,g,b)=pal.GetColor(f.Pixels[i]);pixels[i]=(255<<24)|(r<<16)|(g<<8)|b;
                }
                image=Bitmap(f.Width,f.Height,pixels);
            }
        }
        catch(Exception ex) when(ex is not OutOfMemoryException){System.Diagnostics.Debug.WriteLine(ex.Message);}
        return icons[code]=image;
    }
    Voxel[] Load(string code,float divisor)
    {
        List<Voxel> points=[];
        foreach(var part in new[]{"","tur","barl"})
        {
            var file=Find(code+part+".vxl","ra2md/localmd","ra2md","ra2/local","ra2/cache");
            if(file==null){if(part=="")break;continue;}
            var vxl=VxlFile.Parse(File.ReadAllBytes(file));
            var hvaFile=Path.ChangeExtension(file,".hva");
            var hva=File.Exists(hvaFile)?HvaFile.Parse(File.ReadAllBytes(hvaFile)):HvaFile.Empty;
            // Same translation units as VoxelUnitArt.NormalizeHva. Use the art table first.
            float extent=vxl.Limbs.Max(l=>Math.Max(l.SizeX,Math.Max(l.SizeY,l.SizeZ)));
            float largest=0;
            for(int frame=0;frame<hva.FrameCount;frame++)for(int i=0;i<hva.LimbNames.Count;i++)
            {
                var (x,y,z)=hva.GetTranslation(frame,i);
                largest=Math.Max(largest,MathF.Sqrt(x*x+y*y+z*z));
            }
            float units=divisor>0&&part==""?divisor:largest>extent*4?12:1;
            if(units!=1)hva=hva.WithTranslations(i=>{
                var (x,y,z)=hva.GetTranslation(i/hva.LimbNames.Count,i%hva.LimbNames.Count);
                return (x/units,y/units,z/units);
            });
            var pal=PaletteFor("unittem");
            int limbIndex=0;
            foreach(var l in vxl.Limbs)
            {
                var bounds=l.Bounds;
                float dx=(bounds[3]-bounds[0])/l.SizeX,dy=(bounds[4]-bounds[1])/l.SizeY,dz=(bounds[5]-bounds[2])/l.SizeZ;
                var transform=hva.GetTransform(0,l.Name)??(limbIndex<hva.LimbNames.Count?hva.GetTransform(0,limbIndex):HvaTransform.Identity);
                limbIndex++;
                for(int z=0;z<l.SizeZ;z++)
                for(int y=0;y<l.SizeY;y++)
                for(int x=0;x<l.SizeX;x++)
                {
                    if(!l.IsSolid(x,y,z))continue;
                    if(x>0&&x+1<l.SizeX&&y>0&&y+1<l.SizeY&&z>0&&z+1<l.SizeZ&&l.IsSolid(x-1,y,z)&&l.IsSolid(x+1,y,z)
                       &&l.IsSolid(x,y-1,z)&&l.IsSolid(x,y+1,z)&&l.IsSolid(x,y,z+1)&&l.IsSolid(x,y,z-1))continue;
                    var (a,b,c)=transform.Apply(bounds[0]+dx*(x+.5f),bounds[1]+dy*(y+.5f),bounds[2]+dz*(z+.5f));
                    int idx=l.GetColor(x,y,z);
                    var (r,g,blue)=pal.GetColor(idx);
                    double light=VxlNormals.TryGet(l.NormalType,l.GetNormal(x,y,z),out var nx,out var ny,out var nz)?
                        Math.Clamp(.95-.23*nx+.15*ny+.43*nz,.55,1.5):1;
                    int Shade(byte ch)=>(int)Math.Clamp(ch*light+5,0,255);
                    points.Add(new(a,b,c,(255<<24)|(Shade(r)<<16)|(Shade(g)<<8)|Shade(blue)));
                }
            }
        }
        return points.ToArray();
    }
    const int PreviewWidth=480,PreviewHeight=304;
    // Isometric elevation, atan(1/sqrt(2)). At the initial 45° heading all axes
    // have equal projected length. Changing heading rotates only the horizontal plane.
    static readonly double ElevationSin=Math.Sqrt(1d/3),ElevationCos=Math.Sqrt(2d/3);
    sealed record PreviewOrbit(Voxel[] Source,double Bank,double Pitch,Voxel[] Points,
        double CenterX,double CenterY,double VerticalCenter,double Scale);
    PreviewOrbit? orbit;
    // BitmapSource.Create copies the supplied pixels. Keep only one scratch pair
    // for the inspector instead of allocating two large arrays on every drag event.
    int[]? previewPixels;
    double[]? previewDepth;
    static PreviewOrbit FrameOrbit(Voxel[] source,double bank,double pitch)
    {
        var points=source;
        if(bank!=0||pitch!=0)
        {
            var (sb,cb)=Math.SinCos(bank*Math.PI/180);
            var (sp,cp)=Math.SinCos(pitch*Math.PI/180);
            points=new Voxel[source.Length];
            for(int i=0;i<points.Length;i++)
            {
                var v=source[i];
                double z=v.Z*cb+v.Y*sb;
                points[i]=new(v.X*cp-z*sp,v.Y*cb-v.Z*sb,z*cp+v.X*sp,v.Color);
            }
        }
        double xmin=points[0].X,xmax=xmin,ymin=points[0].Y,ymax=ymin;
        foreach(var v in points)
        {
            xmin=Math.Min(xmin,v.X);xmax=Math.Max(xmax,v.X);
            ymin=Math.Min(ymin,v.Y);ymax=Math.Max(ymax,v.Y);
        }
        double cx=(xmin+xmax)*.5,cy=(ymin+ymax)*.5;
        // The full turn of each voxel projects to an ellipse. Its extrema bound
        // every intermediate heading, including asymmetric turrets and rotors.
        double radius=0,top=double.PositiveInfinity,bottom=double.NegativeInfinity;
        foreach(var v in points)
        {
            double x=v.X-cx,y=v.Y-cy,r=Math.Sqrt(x*x+y*y),z=-v.Z*ElevationCos;
            radius=Math.Max(radius,r);
            top=Math.Min(top,z-r*ElevationSin);bottom=Math.Max(bottom,z+r*ElevationSin);
        }
        const double margin=15;
        double scale=Math.Min((PreviewWidth-2*margin)/Math.Max(1,2*radius),
                              (PreviewHeight-2*margin)/Math.Max(1,bottom-top));
        return new(source,bank,pitch,points,cx,cy,(top+bottom)*.5,scale);
    }

    public BitmapSource? Model(string code,double angle,float divisor=0,double bank=0,double pitch=0)
    {
        if(!Safe(code))return null;
        string key=code+"|"+divisor;
        if(!geometry.TryGetValue(key,out var points))
        {
            if(geometry.Count>10)geometry.Clear();
            try{points=Load(code,divisor);}
            catch(Exception ex) when(ex is not OutOfMemoryException){System.Diagnostics.Debug.WriteLine(ex.Message);points=[];}
            geometry[key]=points;
        }
        if(points.Length==0)return null;
        angle%=360;
        if(angle<0)angle+=360;
        var frameKey=(key,angle,divisor,bank,pitch);
        if(frames.TryGetValue(frameKey,out var cached))return cached;
        if(orbit==null||orbit.Source!=points||orbit.Bank!=bank||orbit.Pitch!=pitch)
            orbit=FrameOrbit(points,bank,pitch);
        const int w=PreviewWidth,h=PreviewHeight;
        var buf=previewPixels??=new int[w*h];
        var depth=previewDepth??=new double[w*h];
        Array.Clear(buf);Array.Fill(depth,double.NegativeInfinity);
        var (sx,cx)=Math.SinCos(angle*Math.PI/180);
        double scale=orbit.Scale;
        int r=(int)Math.Clamp(Math.Ceiling(scale*.6),2,11);
        foreach(var v in orbit.Points)
        {
            double px=v.X-orbit.CenterX,py=v.Y-orbit.CenterY,forward=px*sx+py*cx;
            double x=px*cx-py*sx,y=forward*ElevationSin-v.Z*ElevationCos,z=forward*ElevationCos+v.Z*ElevationSin;
            int u=(int)Math.Round(w*.5+x*scale),t=(int)Math.Round(h*.5+(y-orbit.VerticalCenter)*scale);
            for(int j=-r;j<=r;j++)for(int i=-r;i<=r;i++)
            {
                var dist=i*i+j*j;
                if(dist>r*r*1.45||(uint)(t+j)>=h||(uint)(u+i)>=w)continue;
                int k=(t+j)*w+u+i;
                double d=z-.4*dist/(r*r);
                if(depth[k]>=d)continue;
                depth[k]=d;buf[k]=v.Color;
            }
        }
        if(frames.Count>=12)frames.Remove(frames.Keys.First());
        return frames[frameKey]=Bitmap(w,h,buf);
    }
}
