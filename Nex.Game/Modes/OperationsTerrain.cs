#if NEX_BETA
using System;
using System.IO;
using System.Numerics;
using Nex.Engine;
using static System.MathF;

namespace Nex.App;

// Orthographic tabletop. The source cartography was drawn at 45 degrees.
// Project it once onto the terrain in that reference view. Only the view
// transform and lighting change afterwards, never the map coordinates.
internal sealed class OperationsTerrain
{
    private const int Columns=256, Rows=160, Stride=Columns+1, Count=Stride*(Rows+1);
    private const float W=1672, H=941, Root2=1.41421356f;
    private readonly Vector3[] world=new Vector3[Count], normals=new Vector3[Count];
    private readonly float[] shore=new float[Count], uv=new float[2*Count], xyz=new float[3*Count];
    private readonly uint[] tint=new uint[Count], illumination=new uint[Count];
    private readonly int[] indices=new int[Columns*Rows*6];
    private Texture? surface;
    private DecodedImage? pending;
    private readonly Vector3[] road=new Vector3[9];
    private readonly float[] waveX=new float[Stride],waveY=new float[Rows+1];
    private static readonly Lazy<OperationsTerrain> Instance=new(()=>new OperationsTerrain());
    // Upload only after the worker has published the full terrain. Never wait on a menu frame.
    internal static void UploadIfReady()
    {
        if(Instance.IsValueCreated && Instance.Value.pending!=null)_=Shared;
    }
    internal static void Prepare()
    {
        if(!Instance.IsValueCreated)System.Threading.Tasks.Task.Run(()=>Instance.Value);
    }
    public static OperationsTerrain Shared
    {
        get
        {
            var terrain=Instance.Value;
            if(terrain.pending is {} img)
            {
                terrain.surface=Texture.FromTiledPixels(img.Width,img.Height,img.Rgba);
                terrain.pending=null;
            }
            return terrain;
        }
    }

    private static float Bell(float d)=>Exp(-d*d);
    private static float Fade(float t)
    {
        t=Math.Clamp(t,0,1);
        return t*t*(3-2*t);
    }
    private static float Ridge(float x,float y,float cx,float cy,float rx,float ry,float slope)
        =>Bell((x-cx)/rx)*Bell((y-cy-slope*(x-cx))/ry);

    // Signed coast masks in reference-map units. Keep the port, roads and
    // bridge low, the northern range high, and the estuary open to the sea.
    private static readonly (float X,float Y)[] North=[
        (-120,-180),(20,-95),(110,14),(255,108),(424,212),(536,256),(563,289),
        (697,330),(767,374),(793,497),(827,487),(866,421),(986,394),(1076,424),
        (1140,453),(1254,527),(1320,505),(1430,464),(1582,396),(1820,370)];
    private static readonly (float X,float Y)[] South=[
        (-120,1350),(610,1170),(855,977),(921,819),(1016,693),(1146,628),
        (1270,579),(1396,510),(1583,408),(1820,348)];
    private static float Coast((float X,float Y)[] line,float x)
    {
        for(int i=1;i<line.Length;i++)
        {
            var a=line[i-1];var b=line[i];
            if(x<=b.X)return a.Y+(b.Y-a.Y)*(x-a.X)/(b.X-a.X);
        }
        return line[^1].Y;
    }
    private static float Elevation(float x,float y,out float wet)
    {
        float coast=Math.Max(Coast(North,x)-y,y-Coast(South,x));
        float ground=Fade((coast+5)/43);
        wet=Fade((-coast-6)/35);
        float north=94*Ridge(x,y,520,122,275,87,-.02f)
            +130*Ridge(x,y,912,149,315,85,-.36f)
            +93*Ridge(x,y,1202,51,283,100,.1f)
            +109*Ridge(x,y,1584,239,120,326,-.48f);
        float south=116*Ridge(x,y,1292,810,310,105,-.48f)
            +62*Ridge(x,y,1590,786,250,142,-.27f);
        float warp=13*Sin(x*.022f+y*.014f)+7*Cos(y*.031f-x*.027f);
        float a=Sin(.025f*x+.032f*(y+warp));
        float b=Cos(.066f*x-.052f*(y+warp));
        float rock=.99f-.19f*Abs(a)-.082f*Abs(b)+.022f*Sin(.13f*y+.082f*x);
        return ground*(5+(north+south)*rock);
    }
    private static Vector3 Position(float x,float y,out float wet)
        =>new(x-W/2,(y-H/2)*Root2,Elevation(x,y,out wet));

    public static Vector3 Anchor(float u,float v)
    {
        // Invert the reference projection at an authored pin. Intersect the
        // height field near the ground instead of guessing a screen offset.
        float x=u*W,y=v*H,lo=y,hi=y+210;
        for(int i=0;i<12;i++)
        {
            float mid=(lo+hi)*.5f;
            if(mid-Elevation(x,mid,out _)/Root2<y)lo=mid;else hi=mid;
        }
        return Position(x,(lo+hi)*.5f,out _);
    }

    private OperationsTerrain()
    {
        string path=Path.Combine(AppContext.BaseDirectory,"Assets","Interface","CommandCoast.png");
        if(File.Exists(path))
        {
            try {pending=PngDecoder.Decode(path);}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException)
            { Console.Error.WriteLine(e.Message); }
        }
        // Surveyed road centreline. Lights follow the existing deck texture
        // instead of drawing a second bridge on top of the original.
        ReadOnlySpan<(float X,float Y)> marks=[(812,527),(870,544),(914,557),(969,575),
            (1021,593),(1068,609),(1113,626),(1142,638),(1153,642)];
        for(int i=0;i<marks.Length;i++)road[i]=Anchor(marks[i].X/W,marks[i].Y/H);
        int cursor=0;
        for(int j=0;j<=Rows;j++)
        for(int i=0;i<=Columns;i++)
        {
            int k=i+j*Stride;
            float x=W*(i/(float)Columns*1.16f-.08f);
            float y=H*(j/(float)Rows*1.32f-.16f);
            var p=Position(x,y,out shore[k]);
            world[k]=p;
            uv[k*2]=Math.Clamp(x/W,.001f,.999f);
            uv[k*2+1]=Math.Clamp((y-p.Z/Root2)/H,.001f,.999f);
            if(i==Columns||j==Rows)continue;
            indices[cursor++]=k;indices[cursor++]=k+1;indices[cursor++]=k+Stride;
            indices[cursor++]=k+1;indices[cursor++]=k+Stride+1;indices[cursor++]=k+Stride;
        }
        for(int j=0;j<=Rows;j++)
        for(int i=0;i<=Columns;i++)
        {
            int k=i+j*Stride;
            var dx=world[k+(i==Columns?0:1)]-world[k-(i==0?0:1)];
            var dy=world[k+(j==Rows?0:Stride)]-world[k-(j==0?0:Stride)];
            normals[k]=Vector3.Normalize(Vector3.Cross(dx,dy));
        }
    }

    private static uint Rgba(float r,float g,float b,float a=255)
    {
        static uint Channel(float v)=>(uint)Math.Clamp(v+.5f,0,255);
        return Channel(r)|Channel(g)<<8|Channel(b)<<16|Channel(a)<<24;
    }
    internal void DrawLoadingMap(OpsCanvas g)
    {
        if(surface==null)return;
        float scale=Max(g.W/surface.Width,g.H/surface.Height)*g.S;
        float w=surface.Width*scale,h=surface.Height*scale;
        g.R.Draw(surface,(g.W*g.S-w)/2,(g.H*g.S-h)/2,w,h);
    }

    public void Render(OpsCanvas g,ReliefCamera camera,float time)
    {
        if(surface==null)return;
        if(!CommandSettings.Motion)
        {
            g.R.Draw(surface,-.02f*g.W*g.S,-.02f*g.H*g.S,1.04f*g.W*g.S,1.04f*g.H*g.S);
            return;
        }
        var light=Vector3.Normalize(new Vector3(-.76f+.49f*Sin(time*.35f),-.52f+.22f*Cos(time*.27f),.7f));
        float sweep=camera.ScanPlane;
        for(int i=0;i<=Columns;i++)waveX[i]=Sin(.42f*i+time*1.23f)+.32f*Cos(.87f*i-time*1.64f);
        for(int j=0;j<=Rows;j++)waveY[j]=Cos(1.66f*j+time*1.7f)+.43f*Sin(.94f*j+time*1.1f);
        float gleam=-177+111*Sin(time*.31f);
        for(int j=0,k=0;j<=Rows;j++)
        for(int i=0;i<=Columns;i++,k++)
        {
            var p=world[k];
            var normal=normals[k];
            float wet=shore[k],wave=waveX[i]+waveY[j];
            p.Z+=wet*wave*.31f;
            var screen=camera.Project(p);
            xyz[3*k]=screen.X*g.S;xyz[3*k+1]=screen.Y*g.S;xyz[3*k+2]=screen.Z;
            float ridge=Math.Clamp(p.Z*.025f,0,1);
            float diffuse=Math.Max(0,Vector3.Dot(normal,light));
            float l=224+ridge*(diffuse-.45f)*91;
            float dist=ReliefCamera.Plane(p)-sweep;
            float scan=Math.Max(0,1-Abs(dist)/138);
            float contour=1-Abs((p.Z/13f%1)*2-1);
            float line=scan*scan*ridge*Math.Max(0,contour-.68f)*104;
            float glint=0;
            if(wet>0)
            {
                float spot=1-Math.Min(1,Abs(p.X-gleam+p.Y*.44f)/225);
                float spec=Math.Max(0,.55f*wave+.5f*Sin(j*2.43f+i*.61f+time*2.16f));
                glint=wet*spot*spot*spec*spec*17;
                l+=wet*wave*8;
            }
            float beam=Math.Max(0,1-Abs(dist)/10)*36+scan*7;
            float edge=Fade(Math.Min(Math.Min(uv[k*2],1-uv[k*2])*19,Math.Min(uv[k*2+1],1-uv[k*2+1])*17));
            l*=.35f+.65f*edge;
            tint[k]=Rgba(l*.96f,l,l+8);
            illumination[k]=Rgba(128,215,255,(glint+line+beam+Math.Max(0,diffuse-.77f)*ridge*65)*edge);
        }
        g.R.DrawColoredMesh(xyz,tint,indices,indices.Length,surface,uv,depth:true);
        g.R.BeginAdditive();
        g.R.DrawColoredMesh(xyz,illumination,indices,indices.Length,depth:true,matchDepth:true);
        g.R.EndAdditive();
        if(!camera.ScanComplete)DrawContours(g,camera);
        DrawPort(g,camera,time);
    }

    // Intersect the actual triangles with horizontal planes. The lines climb
    // around the ridges and vanish in the wake of the moving survey plane.
    private void DrawContours(OpsCanvas g,ReliefCamera camera)
    {
        float sweep=camera.ScanPlane;
        for(int i=0;i<indices.Length;i+=3)
        {
            int a=indices[i],b=indices[i+1],c=indices[i+2];
            float dist=ReliefCamera.Plane(world[a])-sweep;
            if(dist< -345 || dist>60)continue;
            if(world[a].Z>world[b].Z)(a,b)=(b,a);
            if(world[b].Z>world[c].Z)(b,c)=(c,b);
            if(world[a].Z>world[b].Z)(a,b)=(b,a);
            float lo=world[a].Z,hi=world[c].Z;
            for(float level=14*(Floor(lo/14)+1);level<=hi;level+=14)
            {
                float t=(level-lo)/(hi-lo);
                int end=level<=world[b].Z?a:c;
                float f=(level-world[end].Z)/(world[b].Z-world[end].Z);
                float x=xyz[3*a]+t*(xyz[3*c]-xyz[3*a]);
                float y=xyz[3*a+1]+t*(xyz[3*c+1]-xyz[3*a+1]);
                float u=xyz[3*end]+f*(xyz[3*b]-xyz[3*end]);
                float v=xyz[3*end+1]+f*(xyz[3*b+1]-xyz[3*end+1]);
                g.R.AddLine(x,y,u,v,Math.Max(.85f,g.S*.9f),.47f,.88f,1,
                    .63f*Fade((dist+345)/285)*Fade((60-dist)/82));
            }
        }
    }

    private void DrawPort(OpsCanvas g,ReliefCamera camera,float time)
    {
        for(int i=0;i<8;i++)
        {
            bool incoming=i%2==0;
            float t=(i*.397f+time*(.058f+.004f*i))%1;
            float position=(incoming?t:1-t)*(road.Length-1);
            int j=Math.Min(road.Length-2,(int)position);
            var p=camera.Project(Vector3.Lerp(road[j],road[j+1],position-j));
            var c=incoming?OpsCanvas.Amber:OpsCanvas.Red;
            float y=p.Y+(incoming?-1:1);
            g.Glow(p.X,y,6,c,.61f);g.Dot(p.X,y,1.15f,c);
        }
        // A slow patrol in the outer bay. Wake follows the course and fades astern.
        for(int i=0;i<2;i++)
        {
            float t=(time*.022f+i*.54f)%1;
            float alpha=Fade(t*8)*Fade((1-t)*8);
            float x=435+t*475,y=414+t*222+58*Sin(t*MathF.PI);
            Vector3 At(float aft,float side)=>camera.Project(new Vector3(x-W/2-aft,(y-H/2)*Root2
                -aft*(.66f+.54f*Cos(t*MathF.PI))+side,1));
            var p=At(0,0);var stern=At(14,0);
            for(int side=-1;side<=1;side+=2)
            {
                var tail=At(55,side*10);
                g.Line(stern.X,stern.Y,tail.X,tail.Y,(167,211,233),alpha*.33f);
            }
            g.Line(stern.X,stern.Y,p.X,p.Y,(23,32,40),alpha,4);
            g.Line(stern.X,stern.Y-1,p.X,p.Y-1,(146,174,184),alpha,1.6f);
            g.Glow(p.X,p.Y,6,OpsCanvas.Ice,alpha*.5f);g.Dot(p.X,p.Y,1.3f,OpsCanvas.Snow,alpha);
        }
    }
}

// World units are independent of the monitor's pixels. The same orthographic
// basis projects mesh vertices, clickable locations, and the moving vessels.
internal sealed class ReliefCamera
{
    private Vector3 right,down,depth;
    private float cx,cy,pan,tilt,dragX,dragY,lastX,lastY;
    private bool dragging;
    private float zoom,zoomTarget,scanStart;
    private bool scanHeld;
    public float ScanPlane { get;private set; }
    public bool ScanComplete=>ScanPlane>1310;
    public static float Plane(Vector3 p)=>p.X+.18f*p.Y;
    public void Update(OpsCanvas g,InputState input,float delta,float time,bool interactive,bool allowZoom)
    {
        if(!CommandSettings.Motion){dragging=false;dragX=dragY=zoom=zoomTarget=pan=tilt=0;return;}
        bool scan=input.IsKeyDown('T');
        if(interactive&&scan&&!scanHeld)scanStart=time;
        scanHeld=scan;
        bool orbit=interactive&&input.RightDown;
        if(orbit&&dragging)
        {
            dragX=Math.Clamp(dragX+(g.X-lastX)*.00052f,-.082f,.082f);
            dragY=Math.Clamp(dragY+(g.Y-lastY)*.00065f,-.065f,.065f);
        }
        if(!orbit)
        {
            float decay=Exp(-delta*.85f);dragX*=decay;dragY*=decay;
        }
        lastX=g.X;lastY=g.Y;dragging=orbit;
        if(interactive&&allowZoom&&input.WheelDelta!=0)
            zoomTarget=Math.Clamp(zoomTarget+input.WheelDelta/120f*.025f,0,.075f);
        zoom+=(zoomTarget-zoom)*(1-Exp(-delta*6));
        float mouseX=interactive?Math.Clamp(g.X/g.W-.5f,-.5f,.5f):0;
        float mouseY=interactive?Math.Clamp(g.Y/g.H-.5f,-.5f,.5f):0;
        float blend=1-Exp(-delta*5);
        pan+=(mouseX*.042f+dragX-pan)*blend;
        tilt+=(mouseY*.047f+dragY-tilt)*blend;
        Frame(g,time);
    }
    public void Frame(OpsCanvas g,float time)
    {
        // The relief rises once. Later sweeps only illuminate it. A manual
        // rescan eases it down first, so the city and mountain crests do not pop.
        float t=time-scanStart;
        ScanPlane=t<4.6f ? -1000+540*t : -1150+Math.Min(2850,380*((t-4.6f)%13));
        float collapse=scanStart>0?Math.Clamp(t*2.5f,0,1):1;
        rise=t<4.6f ? .58f*collapse*collapse*(3-2*collapse):0;
        float yaw=Sin(time*.29f)*.047f+pan;
        float pitch=PI*.25f+Sin(time*.38f)*.043f+tilt;
        float k=1.1f+.012f*Sin(time*.34f)+zoom;
        var (sn,cs)=SinCos(yaw);var (sp,cp)=SinCos(pitch);
        cx=g.W*.5f;cy=g.H*.5f;
        right=new Vector3(cs,-sn,0)*(k*g.W/1672);
        down=new Vector3(sn*sp,cs*sp,-cp)*(k*g.H/941);
        depth=new Vector3(sn*cp,cs*cp,sp)/1550;
    }
    private float rise;
    public Vector3 Project(Vector3 p)
    {
        if(rise>0&&p.Z>6)
        {
            float f=Math.Clamp((Plane(p)-ScanPlane+230)/370,0,1);
            p.Z-=(p.Z-6)*rise*f*f*(3-2*f);
        }
        return new(cx+Vector3.Dot(p,right),cy+Vector3.Dot(p,down),Vector3.Dot(p,depth));
    }
    public (float X,float Y) Pin(OpsCanvas g,(float X,float Y) uv)
    {
        if(!CommandSettings.Motion||cx==0)return (g.W*(.5f+(uv.X-.5f)*1.04f),g.H*(.5f+(uv.Y-.5f)*1.04f));
        var p=Project(OperationsTerrain.Anchor(uv.X,uv.Y));
        return(p.X,p.Y);
    }
}
#endif
