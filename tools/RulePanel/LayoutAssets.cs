using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using System.Windows.Media;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.Tools;

sealed partial class StudioAssets
{
    internal readonly record struct Sample(Vector3 Position,int Color,float Seam,bool Team,int Node);
    internal readonly record struct Face(int Piece,int Index,Vector3 Center,Vector3 U,Vector3 V,Vector3 Normal);
    internal sealed partial class Plan
    {
        internal readonly List<Sample> Samples=[];
        internal readonly List<Face> Faces=[];
        internal int Components;
        internal readonly Vector3[] Centers=new Vector3[3];
        internal readonly bool[] Available=new bool[3];
        internal Vector3 DefaultPivot;
        internal Plan? Aircraft,SiteTurret;
        internal Vector3[] Seats=[];
        internal bool PlaceAircraft(Plan? aircraft,Vector3[] seats)
        {
            if(aircraft==Aircraft&&Seats.AsSpan().SequenceEqual(seats))return false;
            Aircraft=aircraft;Seats=seats;return true;
        }
        int[]? partColors;
        // Store only adjacency, then emit both surfaces of each cut. Internal
        // faces are needed when a section is rotated or isolated independently.
        internal readonly List<(int A,int B,int Plane)> Neighbors=[];
        internal readonly List<(Vector3 U,Vector3 V)> Planes=[];
        internal List<Face> Caps {get;private set;}=[];
        internal bool ShowCaps=>sections&&Caps.Count>0;
        void RebuildCaps()
        {
            // Existing frames can still be presenting the preceding cut.
            Caps=[];
            foreach(var (a,b,plane) in Neighbors)
            {
                if(Indices[a]==Indices[b])continue;
                var x=Samples[a].Position;var y=Samples[b].Position;
                var center=(x+y)*.5f;
                var (u,v)=Planes[plane];
                var n=Vector3.Normalize(Vector3.Cross(u,v));
                if(Vector3.Dot(n,y-x)<0)n=-n;
                Caps.Add(new(0,a,center,u,v,n));Caps.Add(new(0,b,center,u,v,-n));
            }
        }
        // All cameras sample the same classification. Only a changed cut reclassifies voxels.
        internal int[] Partition(ModelLayout model)
        {
            var totals=new int[5];
            partColors=new int[Samples.Count];Indices=new int[Samples.Count];
            for(int i=0;i<Samples.Count;i++)
            {
                var sample=Samples[i];
                var uv=UV(sample.Position);
                int part=ModelLayout.Classify(uv.X,uv.Y,sample.Seam,Rear,Front,Half,Sweep,model);
                Indices[i]=part;totals[part]++;
                int rgb=Colors[part];
                int Mix(int shift)=>((3*((rgb>>shift)&255)+((sample.Color>>shift)&255))/4)<<shift;
                partColors[i]=(255<<24)|Mix(16)|Mix(8)|Mix(0);
            }
            GroupSamples();RebuildCaps();return totals;
        }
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
    }

    // A single depth buffer is reused across views. Each visible surface is the
    // actual HVA-transformed voxel face, including rotation of individual limbs.
    internal sealed class LayoutRenderer
    {
        const int W=800,H=540;
        readonly int[] pixels=new int[W*H];
        readonly float[] depths=new float[W*H];

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        void Triangle(Vector3 a,Vector3 b,Vector3 c,int color,int id,int[] hits)
        {
            var u=b-a;var v=c-a;
            float det=u.X*v.Y-u.Y*v.X;
            if(MathF.Abs(det)<.00001f)return;
            var lo=Vector3.Min(a,Vector3.Min(b,c));
            var hi=Vector3.Max(a,Vector3.Max(b,c));
            int l=Math.Max(0,(int)MathF.Ceiling(lo.X-.501f)),r=Math.Min(W-1,(int)MathF.Floor(hi.X-.499f));
            int t=Math.Max(0,(int)MathF.Ceiling(lo.Y-.501f)),h=Math.Min(H-1,(int)MathF.Floor(hi.Y-.499f));
            float inv=1/det;
            for(int y=t;y<=h;y++)
            for(int x=l;x<=r;x++)
            {
                float dx=x+.5f-a.X,dy=y+.5f-a.Y;
                float p=(dx*v.Y-dy*v.X)*inv,q=(dy*u.X-dx*u.Y)*inv;
                if(p<-.0001f||q<-.0001f||p+q>1.0001f)continue;
                int index=y*W+x;
                float z=a.Z+p*u.Z+q*v.Z;
                if(depths[index]>=z)continue;
                pixels[index]=color;depths[index]=z;hits[index]=id;
            }
        }
        internal WriteableBitmap Render(Plan plan,WriteableBitmap? target,LayoutCamera camera,bool cuts,int[] hits)
        {
            Rasterize(new(plan,cuts),camera,hits);
            return Present(target);
        }
        // These buffers belong exclusively to this renderer. No DispatcherObject
        // is read or written while the camera image and pick map are computed.
        internal void Rasterize(Plan.Scene scene,LayoutCamera camera,int[] hits)
        {
            Array.Clear(pixels);Array.Fill(hits,-1);
            Array.Fill(depths,float.NegativeInfinity);
            var light=Vector3.Normalize(camera.Depth*.65f-camera.Right*.4f-camera.Down*.6f+Vector3.UnitZ*.45f);
            bool cuts=scene.Cuts;
            DrawPart(scene.Hull,default);
            if(scene.Aircraft!=null)
                foreach(var seat in scene.Seats)DrawPart(scene.Aircraft,seat);
            [MethodImpl(MethodImplOptions.AggressiveOptimization)]
            void DrawPart(Plan.Surface part,Vector3 translation)
            {
                var faces=CollectionsMarshal.AsSpan(part.Faces);
                var caps=CollectionsMarshal.AsSpan(part.Caps);
                var samples=CollectionsMarshal.AsSpan(part.Samples);
                int surface=faces.Length,total=surface+caps.Length;
                for(int k=0;k<total;k++)
                {
                    ref readonly var face=ref (k<surface?ref faces[k]:ref caps[k-surface]);
                    ref readonly var sample=ref samples[face.Index];
                    ref readonly var state=ref part.State(sample.Node,face.Index);
                    if(!state.Visible)continue;
                    ref readonly var pose=ref state.Pose;
                    var normal=Vector3.TransformNormal(face.Normal,pose);
                    var center=Vector3.Transform(face.Center,pose)+translation;
                    if(Vector3.Dot(normal,camera.Perspective?camera.Eye-center:camera.Depth)<=0)continue;
                    var axisU=Vector3.TransformNormal(face.U,pose);
                    var axisV=Vector3.TransformNormal(face.V,pose);
                    float lum=(cuts?.83f:.80f)+(cuts?.24f:.55f)*Math.Max(0,Vector3.Dot(light,normal));
                    int rgb=part.Colors==null?sample.Color:part.Colors[face.Index];
                    if(state.Accent&&!sample.Team)
                        rgb=((rgb&0xfefefe)>>1)+0x296758;
                    int Shade(int shift)=>Math.Min(255,(int)(((rgb>>shift)&255)*lum)+5)<<shift;
                    int color=(255<<24)|Shade(16)|Shade(8)|Shade(0);
                    int id=state.Id;
                    if(camera.Perspective)
                    {
                        var a0=center-axisU-axisV;var a1=center+axisU-axisV;
                        var a2=center+axisU+axisV;var a3=center-axisU+axisV;
                        if(!camera.InFront(a0)||!camera.InFront(a1)||!camera.InFront(a2)||!camera.InFront(a3))continue;
                        var p0=camera.Screen(a0);var p1=camera.Screen(a1);
                        var p2=camera.Screen(a2);var p3=camera.Screen(a3);
                        Triangle(p0,p1,p2,color,id,hits);Triangle(p0,p2,p3,color,id,hits);
                        continue;
                    }
                    var c=camera.Screen(center);
                    var u=camera.Axis(axisU);
                    var v=camera.Axis(axisV);
                    float det=u.X*v.Y-u.Y*v.X;
                    if(MathF.Abs(det)<.00001f)continue;
                    float rx=MathF.Abs(u.X)+MathF.Abs(v.X),ry=MathF.Abs(u.Y)+MathF.Abs(v.Y);
                    int l=Math.Max(0,(int)MathF.Ceiling(c.X-rx-.501f)),r=Math.Min(W-1,(int)MathF.Floor(c.X+rx-.499f));
                    int t=Math.Max(0,(int)MathF.Ceiling(c.Y-ry-.501f)),b=Math.Min(H-1,(int)MathF.Floor(c.Y+ry-.499f));
                    if(r<l||b<t)continue;
                    float inv=1/det;
                    for(int y=t;y<=b;y++)
                    for(int x=l;x<=r;x++)
                    {
                        float dx=x+.5f-c.X,dy=y+.5f-c.Y;
                        float a=(dx*v.Y-dy*v.X)*inv,d=(dy*u.X-dx*u.Y)*inv;
                        if(MathF.Abs(a)>1.001f||MathF.Abs(d)>1.001f)continue;
                        int index=y*W+x;
                        float z=c.Z+u.Z*a+v.Z*d;
                        if(depths[index]>=z)continue;
                        pixels[index]=color;depths[index]=z;hits[index]=id;
                    }
                }
            }
        }
        internal WriteableBitmap Present(WriteableBitmap? target)
        {
            target??=new(W,H,96,96,PixelFormats.Bgra32,null);
            target.WritePixels(new System.Windows.Int32Rect(0,0,W,H),pixels,W*4,0);
            return target;
        }
    }
    internal Plan OperationAsset(string image,bool building,bool infantry,float modelScale,bool ignoreHva,bool turret,bool barrel,float pivot,bool airframe=false,bool siteTurret=false)
    {
        var plan=new Plan();
        if(!Safe(image))return plan;
        var file=infantry||building?null:Find(image+".vxl","ra2md/localmd","ra2md","ra2/local","ra2/cache");
        if(!File.Exists(Path.Combine(folder,"ra2","cache","unittem.pal")))return plan;
        var palette=PaletteFor("unittem");
        int Color(byte c)
        {
            var (r,g,b)=palette.GetColor(c);
            return (255<<24)|(r<<16)|(g<<8)|b;
        }
        if(file==null)
        {
            var ids=new List<string>{image};
            if(building&&image.Length>=3)ids.InsertRange(0,new[]{image[0]+"t"+image[2..],image[0]+"g"+image[2..]});
            foreach(var id in ids)
            {
                string? path=Find(id+".shp","ra2md/conqmd","ra2md/localmd","ra2md/genermd","ra2/conquer",
                    "ra2/temperat","ra2/generic","ra2/tem","ra2/isotemp","ra2/local","ra2md/snowmd","ra2/snow","ra2/isosnow");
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
        plan.DefaultPivot=new(pivot,0,0);
        AddModel(file,Vector3.Zero,siteTurret?1:0);
        if(siteTurret&&ModelLayout.SiteBarrelFile(file) is {} paired&&
            Find(paired,"ra2md/localmd","ra2md","ra2/local","ra2/cache") is {} barrelPath)
            AddModel(barrelPath,Vector3.Zero,2);
        if(turret&&Find(image+"tur.vxl","ra2md/localmd","ra2md","ra2/local","ra2/cache") is {} turretFile)
            AddModel(turretFile,plan.DefaultPivot,1);
        if(barrel&&Find(image+"barl.vxl","ra2md/localmd","ra2md","ra2/local","ra2/cache") is {} barrelFile)
            AddModel(barrelFile,plan.DefaultPivot,2);
        return plan;

        void AddModel(string path,Vector3 origin,int piece)
        {
            int before=plan.Samples.Count;
            var vxl=VxlFile.Parse(File.ReadAllBytes(path));
            var limbs=vxl.LimbsAt(0);
            var hp=Path.ChangeExtension(path,".hva");
            var hva=!ignoreHva&&File.Exists(hp)?HvaFile.Parse(File.ReadAllBytes(hp)):HvaFile.Empty;
            float extent=limbs.Max(l=>Math.Max(l.SizeX,Math.Max(l.SizeY,l.SizeZ))),largest=0;
            for(int i=0;i<hva.FrameCount;i++)for(int k=0;k<hva.LimbNames.Count;k++)
            {
                var (x,y,z)=hva.GetTranslation(i,k);largest=Math.Max(largest,MathF.Sqrt(x*x+y*y+z*z));
            }
            float unit=UnitArtRules.HvaUnitsFor(path)??(largest>extent*4?12:1);
            if(unit!=1)hva=hva.WithTranslations(i=>{
                var (x,y,z)=hva.GetTranslation(i/hva.LimbNames.Count,i%hva.LimbNames.Count);
                return (x/unit,y/unit,z/unit);
            });
            string key=piece switch {1=>ModelLayout.Tower,2=>ModelLayout.Tube,_=>ModelLayout.Body};
            string label=piece switch {1=>"炮塔",2=>"炮管",_=>"主体"};
            string parent=siteTurret&&piece==1?"":piece switch {1=>ModelLayout.Body,2=>ModelLayout.Tower,_=>""};
            int group=plan.Register(key,parent,Path.GetFileName(path),label,piece,default,piece==1?origin:default);
            for(int k=0;k<limbs.Count;k++)
            {
                var limb=limbs[k];
                if(limb.VoxelCount==0)continue;
                var t=hva.GetTransform(0,limb.Name)??(k<hva.LimbNames.Count?hva.GetTransform(0,k):HvaTransform.Identity);
                float scale=60f*modelScale*(limb.Scale>.0001f?1f/12f/limb.Scale:1)/43f/30f;
                Vector3 At(float x,float y,float z)
                {
                    var (a,b,c)=t.Apply(limb.Bounds[0]+x,limb.Bounds[1]+y,limb.Bounds[2]+z);
                    return new Vector3(a,b,c)*scale+origin;
                }
                var a0=At(0,0,0);
                if(Math.Abs(Vector3.Dot(Vector3.Cross(At(1,0,0)-a0,At(0,1,0)-a0),At(0,0,1)-a0))<1e-14f)continue;
                int node=group;
                if(limbs.Count>1)
                {
                    var (ox,oy,oz)=t.Apply(0,0,0);
                    string desc=limb.SizeX>=40&&limb.SizeY>=40&&limb.SizeZ<=8?"旋翼":
                        limb.Name.StartsWith("DUMMY",StringComparison.OrdinalIgnoreCase)&&piece==0?"机身":"肢体";
                    node=plan.Register(ModelLayout.LimbKey(key,k),key,limb.Name,$"{label}   /   {desc} {k+1:00}",
                        piece,new Vector3(ox,oy,oz)*scale);
                }
                var dx=(At(1,0,0)-a0)*.5f;
                var dy=(At(0,1,0)-a0)*.5f;
                var dz=(At(0,0,1)-a0)*.5f;
                for(int b=0;b<8;b++)
                {
                    var v=At((b&1)*limb.SizeX,((b>>1)&1)*limb.SizeY,((b>>2)&1)*limb.SizeZ);
                    plan.Low=Vector3.Min(plan.Low,v);plan.High=Vector3.Max(plan.High,v);
                }
                int plane=plan.Planes.Count;
                int stride=limb.SizeX*limb.SizeY;
                var layer=airframe&&piece==0?new int[stride]:null;
                if(layer!=null)plan.Planes.AddRange([(dy,dz),(dz,dx),(dx,dy)]);
                for(int z=0;z<limb.SizeZ;z++)for(int y=0;y<limb.SizeY;y++)for(int x=0;x<limb.SizeX;x++)
                {
                    if(!limb.IsSolid(x,y,z))continue;
                    var center=At(x+.5f,y+.5f,z+.5f);
                    int index=plan.Samples.Count;
                    if(layer!=null)
                    {
                        int slot=x+y*limb.SizeX;
                        if(x>0&&limb.IsSolid(x-1,y,z))plan.Neighbors.Add((index,layer[slot-1],plane));
                        if(y>0&&limb.IsSolid(x,y-1,z))plan.Neighbors.Add((index,layer[slot-limb.SizeX],plane+1));
                        if(z>0&&limb.IsSolid(x,y,z-1))plan.Neighbors.Add((index,layer[slot],plane+2));
                        layer[slot]=index;
                    }
                    byte colorIndex=limb.GetColor(x,y,z);
                    plan.Samples.Add(new(center,Color(colorIndex),.013f*MathF.Sin(y*2.8f+z*1.7f+x*1.1f),colorIndex is >=16 and <=31,node));
                    void Add(Vector3 offset,Vector3 u,Vector3 v)
                    {
                        var n=Vector3.Normalize(Vector3.Cross(u,v));
                        plan.Faces.Add(new(piece,index,center+offset,u,v,Vector3.Dot(n,offset)<0?-n:n));
                    }
                    if(!limb.IsSolid(x+1,y,z))Add(dx,dy,dz);
                    if(!limb.IsSolid(x-1,y,z))Add(-dx,dy,dz);
                    if(!limb.IsSolid(x,y+1,z))Add(dy,dz,dx);
                    if(!limb.IsSolid(x,y-1,z))Add(-dy,dz,dx);
                    if(!limb.IsSolid(x,y,z+1))Add(dz,dx,dy);
                    if(!limb.IsSolid(x,y,z-1))Add(-dz,dx,dy);
                }
                if(node!=group)plan.SealNode(node,origin);
            }
            plan.SealNode(group,origin);
            if(plan.Samples.Count>before)
            {
                plan.Components++;plan.Available[piece]=true;
                var sum=Vector3.Zero;
                for(int j=before;j<plan.Samples.Count;j++)sum+=plan.Samples[j].Position;
                plan.Centers[piece]=sum/(plan.Samples.Count-before);
            }
        }
    }
}
