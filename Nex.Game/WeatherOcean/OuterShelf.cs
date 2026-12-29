#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;
using Nex.Engine;
using static System.MathF;
namespace Nex.App;

// One signed, continuous field in the lab's physical u/v axes. The gradient always points offshore.
public static class OuterShelf
{
    // A dry bank is excluded from the navigation flood fill. Its seaward corners
    // still belong to the same wave surface as the adjoining ocean.
    internal static bool SeaCorner(bool[] sea,int size,int x,int y)
    {
        int k=y*size+x;
        return x<size && y<size && sea[k] || x>0 && y<size && sea[k-1] ||
               x<size && y>0 && sea[k-size] || x>0 && y>0 && sea[k-size-1];
    }

    internal static Vector4 SurfCorners(bool[] sea,int size,int x,int y)
    {
        if(sea[y*size+x])return Vector4.One;
        return new(SeaCorner(sea,size,x,y)?1:0,SeaCorner(sea,size,x+1,y)?1:0,
                   SeaCorner(sea,size,x,y+1)?1:0,SeaCorner(sea,size,x+1,y+1)?1:0);
    }
    static float Join(float x,float y,float radius)
    {
        float h=Max(radius-Abs(x-y),0);
        return Max(x,y)+h*h/(4*radius);
    }
    // Only water reachable through wet tile edges from the open ocean belongs to the continental shelf.
    public static bool[] ConnectedSea(WaterDepthMap sea)
    {
        const int size=WeatherLabMap.WorldSize;
        var connected=new bool[size*size];
        var queue=new System.Collections.Generic.Queue<int>();
        void Visit(int x,int y){
            if((uint)x>=size||(uint)y>=size)return;
            int k=x+y*size;
            if(connected[k]||sea[x,y].Kind==WaterKind.None||sea[x,y].OnBank)return;
            connected[k]=true;
            queue.Enqueue(k);
        }
        var (_,sx,sy)=WeatherLabMap.Sites[6];
        Visit(sx,sy);
        while(queue.TryDequeue(out int k)){
            int x=k%size,y=k/size;
            Visit(x-1,y);Visit(x+1,y);Visit(x,y-1);Visit(x,y+1);
        }
        return connected;
    }
    // Irregular offshore headlands. Values are northings in half-cells, interpolated with a
    // mixture of linear and Hermite segments to retain angular changes at exposed points.
    private static readonly (float U,float North)[] Profile=[
        (-540,448),(-483,430),(-459,448),(-428,416),(-403,423),(-369,380),
        (-347,420),(-325,412),(-296,357),(-291,370),(-263,394),(-235,418),
        (-203,385),(-188,363),(-152,390),(-125,407),(-112,390),(-80,422),
        (-48,414),(-17,368),(5,365),(22,370),(55,375),(78,399),
        (96,399),(118,384),(152,359),(171,372),(187,360),(209,369),
        (233,349),(256,398),(280,412),(317,345),(333,365),(353,346),
        (378,382),(407,426),(428,415),(450,452),(469,426),(500,434),
        (525,452),
    ];
    public static float Field(float u,float v)
    {
        if(v>-230)return -190;
        float a=u+3.4f*Sin(v*.19f+u*.061f)+1.7f*Sin(.31f*v-.13f*u);
        int lo=0,hi=Profile.Length-1;
        while(hi-lo>1){
            int k=(lo+hi)/2;
            if(Profile[k].U<a)lo=k;else hi=k;
        }
        var (x0,y0)=Profile[lo];
        var (x1,y1)=Profile[hi];
        float f=Math.Clamp((a-x0)/(x1-x0),0,1);
        f=float.Lerp(f,f*f*(3-2*f),.41f);
        float edge=-v-float.Lerp(y0,y1,f);
        float neck=13-Sqrt(Pow(u+258+.8f*(v+395),2)+Pow(Max(Abs(v+395)-20,0),2));
        float bay=27-Sqrt(Pow((u+237)*.82f,2)+Pow(v+361,2));
        float rim=Join(edge,Join(bay,neck,14),13);
        float split=4.3f*Sin(.153f*u+.068f*v)+2.5f*Cos(.176f*v-.297f*u)+1.35f*Sin(.377f*u+.269f*v);
        return Min(rim+split,-v-325);
    }

    public static Vector2 Normal(float u,float v)
    {
        var n=new Vector2(Field(u+3,v)-Field(u-3,v),Field(u,v+3)-Field(u,v-3));
        return n.LengthSquared()>.0001f?Vector2.Normalize(n):Vector2.Zero;
    }
    public static readonly string[] Names=["北","东北","东","东南","南","西南","西","西北"];
    public static readonly (int U,int V)[] Views=FindViews();
    static (int,int)[] FindViews()
    {
        (int U,int V)[] aims=[(-107,-391),(-41,-407),(-216,-396),(-316,-396),(-232,-394),(-210,-366),(-249,-387),(-269,-363)];
        var choices=new (int,int)[8];
        for(int k=0;k<8;k++){
            var (u,v)=aims[k];float best=float.MaxValue;
            var goal=new Vector2(Sin(k*PI/4),-Cos(k*PI/4));
            for(int i=-32;i<=32;i++)
            for(int j=-32;j<=32;j++){
                int a=u+i,b=v+j;
                if(((a+b)&1)!=0||Abs(a)>465||Abs(b)>465)continue;
                if(Field(a+8*goal.X,b+8*goal.Y)<=0 || Field(a-8*goal.X,b-8*goal.Y)>=0)continue;
                float score=3*Abs(Field(a,b))+.061f*(Abs(i)+Abs(j))+66*(1-Vector2.Dot(goal,Normal(a,b)));
                if(score<best){best=score;choices[k]=(a,b);}
            }
        }
        return choices;
    }
}

internal sealed partial class OceanMesh
{
    internal sealed partial class LabFloor
    {
        internal const int Lip=39;
        internal bool Atlas;
        internal WeatherOceanSite Exhibit;
        private float Panorama(float u,float v)
        {
            if(!Atlas)return 0;
            float fade=Smooth((47-Max(Abs(u-Exhibit.U),Abs(v-Exhibit.V)))*.077f);
            return fade<=0?0:fade*Smooth((-OuterShelf.Field(u,v)-26)/11);
        }
        private bool[] _connected=null!;
        internal bool Inland(int x,int y)=>!_connected[x+y*Size];
        internal bool InlandCorner(int x,int y)=>!OuterShelf.SeaCorner(_connected,Size,x,y);
        internal Vector4 SurfCorners(int x,int y)=>OuterShelf.SurfCorners(_connected,Size,x,y);
        private readonly float[] _rim=new float[Stride*Stride];
        private readonly float[] _natural=new float[Stride*Stride];
        private readonly float[] _local=new float[Stride*Stride];
        private readonly byte[] _worldTiles=new byte[Size*Size];
        private Texture? _noiseMap;
        internal Texture EdgeTexture()
        {
            if(_noiseMap!=null)return _noiseMap;
            // Orthographic section of the same shelf used for the water depth. One u unit
            // projects to 30 px, one v unit to 15 px. Heights below use 15 px per unit.
            // Project from back to front so a high foreground ledge hides the wall behind it.
            const int w=4096,h=1024,scale=4;
            var bytes=new byte[w*(h+513)*4];
            var random=new Random(57094);
            // One wrapped texel at right/bottom for linear filtering, separate from the wall.
            for(int j=0;j<512;j++)
            {
                random.NextBytes(bytes.AsSpan(j*w*4,512*4));
                Buffer.BlockCopy(bytes,j*w*4,bytes,(j*w+512)*4,4);
            }
            Buffer.BlockCopy(bytes,0,bytes,512*w*4,513*4);
            var elevation=new float[w*h];
            var strength=new byte[w*h];
            float Noise(float u,float v)
            {
                int x=(int)Floor(u),y=(int)Floor(v);
                float a=Smooth(u-x),b=Smooth(v-y);
                float At(int i,int j)=>bytes[4*((j&511)*w+(i&511))]/127.5f-1;
                return float.Lerp(float.Lerp(At(x,y),At(x+1,y),a),float.Lerp(At(x,y+1),At(x+1,y+1),a),b);
            }
            System.Threading.Tasks.Parallel.For(0,h,Workers,j=>{
                float v=j/(float)scale-512;
                for(int i=0;i<w;i++){
                    float u=i/(float)scale-512;
                    int k=j*w+i;
                    float d=OuterShelf.Field(u,v);
                    if(d>24 || d< -20){elevation[k]=d>0?-17:0;continue;}
                    float slab=Noise(.22f*u,.21f*v),stone=Noise(u*.71f,v*.77f);
                    float split=Noise(1.53f*u+.12f*v,1.44f*v);
                    float r=d+2.1f*slab+.94f*stone+.39f*split;
                    float cut=Smooth((.25f-Abs(Noise(.56f*u,.18f*v)+stone*.18f))*4.3f);
                    float width=1+.22f*Noise(.094f*u,.113f*v);
                    float lip=Smooth((r+13)*.11f);
                    // Three offset strata with overhanging buttresses and erosion channels.
                    float top=3.1f+1.57f*slab+stone*.91f+split*.38f-1.16f*cut;
                    float a=Smooth((r+1.6f+cut)/2.7f);
                    float b=Smooth((r+1.3f*stone-2.3f*width)/2.35f);
                    float c=Smooth((r-6*width+.94f*slab)/5.35f);
                    elevation[k]=lip*(top*(1-.81f*c)-5.6f*a-5.2f*b-6.25f*c);
                    strength[k]=(byte)(255*Smooth((r+14)/9)*(1-Smooth((r-11)/6)));
                }
            });
            System.Threading.Tasks.Parallel.For(1,w-1,Workers,i=>{
                for(int j=1;j<h-2;j++){
                    int k=j*w+i;
                    if((strength[k]|strength[k+w])==0)continue;
                    float z=elevation[k],z1=elevation[k+w];
                    float y0=j-scale*z,y1=j+1-scale*z1;
                    if(y1<=y0)continue; // back face
                    int first=Math.Max(0,(int)Ceiling(y0)),end=Math.Min(h,(int)Ceiling(y1));
                    float dx=.5f*scale*(elevation[k+1]-elevation[k-1]),dy=(z1-z)*scale;
                    float inv=1/Sqrt(1+dx*dx+dy*dy);
                    float illumination=Saturate(.36f+(.44f*dx-.32f*dy+.41f)*inv);
                    if(j>13 && j<h-14){
                        float ao=Max(0,Max(elevation[k+9*w],elevation[k-9*w])-z);
                        illumination*=1-.45f*Smooth(ao/5);
                    }
                    for(int row=first;row<end;row++){
                        float f=(row-y0)/(y1-y0);
                        int dst=((row+513)*w+i)*4;
                        bytes[dst]=(byte)Channel((float.Lerp(z,z1,f)+20)*9);
                        bytes[dst+1]=(byte)Channel(255*illumination);
                        bytes[dst+2]=(byte)Channel(255*(1-inv));
                        bytes[dst+3]=(byte)Channel(float.Lerp(strength[k],strength[k+w],f));
                    }
                }
            });
            if (Style.Caustics > 0) WaterLens.Copy(bytes,w,1024,0,false);
            return _noiseMap=Texture.FromLinearGround(w,h+513,bytes);
        }
        static float SampleCorner(float[] field,int p,float u,float v)=>
            float.Lerp(float.Lerp(field[p],field[p+1],u),float.Lerp(field[p+Stride],field[p+Stride+1],u),v);
        internal byte Tile(int index)
        {
            if(!Atlas)return _worldTiles[index];
            int x=index%Size,y=index/Size;
            float m=Panorama(x-y,x+y-2*WeatherLabMap.Center);
            return m>.999f?Tiles[index]:_worldTiles[index];
        }
        // The navigation field saturates at 18. Extend its shoreline samples for the optical layer only.
        private void InitOuterShelf(WaterDepthMap sea)
        {
            _connected=OuterShelf.ConnectedSea(sea);
            Array.Fill(_natural,192f);
            for(int y=0;y<Size;y++)
            for(int x=0;x<Size;x++){
                var water=sea[x,y];
                if(water.Kind==WaterKind.None || water.Top>=17)continue;
                _natural[x+Stride*y]=water.Top;
            }
            for(int dir=1;dir>=-1;dir-=2)
            for(int y=0;y<=Size;y++)
            for(int x=0;x<=Size;x++){
                int i=x+y*Stride;
                if(dir<0)i=_natural.Length-1-i;
                ref float dist=ref _natural[i];
                if(x>0)dist=Min(dist,_natural[i-dir]+1);
                if(y==0)continue;
                int row=i-dir*Stride;
                dist=Min(dist,_natural[row]+1);
                if(x>0)dist=Min(dist,_natural[row-dir]+1.414214f);
                if(x<Size)dist=Min(dist,_natural[row+dir]+1.414214f);
            }
            for(int y=0;y<=Size;y++)
            for(int x=0;x<=Size;x++){
                int p=y*Stride+x;
                float u=x-y,v=x+y-2*WeatherLabMap.Center;
                float distance=_natural[p];
                bool lake=x<Size&&y<Size&&Inland(x,y)&&sea[x,y].Kind!=WaterKind.None;
                float d=lake?-192f:Min(OuterShelf.Field(u,v),1.414214f*(distance-55));
                _rim[p]=d;
                float swell=Sin(.07f*u-.037f*v)+.74f*Cos(.056f*u+.091f*v);
                float normal=float.Lerp(.017f,.205f+.018f*swell,Smooth((distance-14+3*swell)/31));
                _natural[p]=lake?.027f+.009f*swell:float.Lerp(normal,.987f,Smooth((d+4.5f)*.046f));
            }
            Array.Copy(Tiles,_worldTiles,Tiles.Length);
            foreach(var site in Active){
                var profile=OceanRegion.Of(site.Stage);
                for(int j=-36;j<=36;j++){
                    float left=profile.Break(j),right=profile.Boundary(j);
                    for(int i=-36+((site.U+site.V+j)&1);i<=36;i+=2){
                        var pt=site.At(i,j);
                        int k=(int)pt.X+(int)pt.Y*Stride;
                        float m=Smooth((right-i-1.35f)*.152f)*Smooth((-_rim[k]-26)*.1f);
                        _local[k]=m;
                        float coast=.022f+.162f*Smooth((i-left+8)*.0625f);
                        if(site.Thermal){
                            float zone=Smooth((35-Max(Abs(i),Abs(j)))*.125f);
                            coast=Max(.164f,coast);
                            _natural[k]=float.Lerp(_natural[k],Max(.178f,_natural[k]),zone);
                        }
                        _natural[k]=float.Lerp(_natural[k],coast,.41f*m*Smooth((35-Abs(i))*.094f)*Smooth((35-Abs(j))*.099f));
                    }
                }
            }
            for(int y=0;y<Size;y++)
            for(int x=0;x<Size;x++){
                int t=y*Size+x,p=y*Stride+x;
                float d=_rim[p];
                if(d<-21)continue;
                _worldTiles[t]=(byte)(d<39&&sea[x,y].Kind!=WaterKind.None?Lip:0);
            }
        }
        internal float RimDistance(int x,int y,float u,float v)=>SampleCorner(_rim,x+y*Stride,u,v);
        internal void EdgeSample(int vertex,float x,float y,float a,float b,int tx,int ty,float depth,float cap,float d){
            float cover=Smooth((depth-4.5f)*.105f)*Smooth((d+18)*.16f)*(1-Smooth((d-24)*.12f));
            float safe=SampleCorner(_coastOpacity,tx+ty*Stride,a,b);
            // The projected wall atlas already stores the face illumination. Only alpha
            // and world UVs reach boundaryWater, no finite differences per vertex.
            const uint data=0;
            Layer[vertex]=new(x-y,x+y-2*WeatherLabMap.Center,cover*(1-Saturate(cap))*safe*(1-Panorama(x-y,x+y-2*WeatherLabMap.Center)),data);
        }
        internal float LocalOpacity(int x,int y,float u,float v)=>
            float.Lerp(SampleCorner(_local,x+y*Stride,u,v),1,Panorama(x-y+u-v,x+y+u+v-2*WeatherLabMap.Center));
    }
}
#endif
