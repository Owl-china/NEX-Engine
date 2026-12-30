using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using Key=System.Windows.Input.Key;
using Nex.Engine;
using NVector=System.Numerics.Vector3;
using N2=System.Numerics.Vector2;

namespace LightStudio;
internal static class Ink
{
    public static SolidColorBrush Make(string c)
    {
        var a=new SolidColorBrush((Color)ColorConverter.ConvertFromString(c));a.Freeze();return a;
    }
    public static Pen Line(string c,double w=1)=>new(Make(c),w);
}
public sealed class SunPad : FrameworkElement
{
    internal NVector? Direction;
    internal Action<NVector>? Changed;
    public SunPad(){
        Focusable=true;Cursor=Cursors.Hand;
        MouseLeftButtonDown+=(_,e)=>{Focus();CaptureMouse();Set(e.GetPosition(this));e.Handled=true;};
        MouseMove+=(_,e)=>{if(IsMouseCaptured && e.LeftButton==MouseButtonState.Pressed)Set(e.GetPosition(this));};
        MouseLeftButtonUp+=(_,e)=>{if(IsMouseCaptured)ReleaseMouseCapture();};
        KeyDown+=(_,e)=>{
            var d=Rig.Handle(Direction);
            var delta=e.Key switch {Key.Left=>new N2(-.04f,0),Key.Right=>new N2(.04f,0),Key.Up=>new N2(0,-.04f),Key.Down=>new N2(0,.04f),_=>default};
            if(delta==default)return;
            Changed?.Invoke(Rig.Direction(d.X+delta.X,d.Y+delta.Y));e.Handled=true;
        };
    }
    double R=>Math.Max(1,Math.Min(ActualWidth,ActualHeight)/2-14);
    Point Center=>new(ActualWidth/2,ActualHeight/2);
    internal void Set(Point p){var d=p-Center;Changed?.Invoke(Rig.Direction(d.X/R,d.Y/R));}
    protected override void OnRender(DrawingContext dc){
        var mid=Center;var h=Rig.Handle(Direction); double r=R;
        var pos=mid+new Vector(r*h.X,r*h.Y);
        dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
        dc.DrawEllipse(new RadialGradientBrush(Color.FromRgb(76,98,107),Color.FromRgb(29,43,57))
            {GradientOrigin=new Point(.5+.4*h.X,.5+.4*h.Y),Center=new Point(.5+.25*h.X,.5+.25*h.Y),RadiusX=.75,RadiusY=.75},
            Ink.Line(IsKeyboardFocused?"#FFD17A":"#5B7281",1.4),mid,r,r);
        for(int j=0;j<36;j++){
            double t=j*Math.PI/18;
            var n=new Vector(Math.Cos(t),Math.Sin(t));
            dc.DrawLine(Ink.Line(j%9==0?"#B1CDD5":"#677D8B"),mid+n*(r+3),mid+n*(r+(j%9==0?9:6)));
        }
        var line=Ink.Line("#668EA6AE");
        dc.DrawLine(line,new Point(mid.X-r,mid.Y),new Point(mid.X+r,mid.Y));
        dc.DrawLine(line,new Point(mid.X,mid.Y-r),new Point(mid.X,mid.Y+r));
        dc.DrawEllipse(null,line,mid,r*.50,r*.50);
        dc.DrawEllipse(Ink.Make("#CBD5DB"),null,mid,2,2);
        dc.DrawLine(Ink.Line("#DAB97C",1.6),mid,pos);
        dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb(135,255,189,67),Colors.Transparent),null,pos,28,28);
        dc.DrawEllipse(Ink.Make("#FFC566"),Ink.Line("#FFF0C1",1.8),pos,8.2,8.2);
    }
}
public sealed class Stage : FrameworkElement
{
    private sealed record Layer(BitmapSource Image,double X,double Y,double Scale);
    private Layer[] layers=[];
    private Layer? shadow;
    private Preview? image;
    internal bool Close=true,ShowGrid=true,ShowAxes,HasHead,Turret;
    internal double Magnification=1,GameZoom=1.37;
    internal double DisplayScale => GameZoom/VisualTreeHelper.GetDpi(this).DpiScaleX;
    internal double DragStep=>Math.Max(2,ActualWidth/(Turret?128:64));
    internal double DragRemainder {get;private set;}
    internal void Drag(double dx)
    {
        DragRemainder+=dx;
        int delta=(int)Math.Truncate(DragRemainder/DragStep);
        if(delta==0)return;
        DragRemainder-=delta*DragStep;
        Rotate?.Invoke(delta);
    }
    internal void EndDrag(){DragRemainder=0;}
    internal string Ground="石板";
    internal Action<int>? Rotate;
    internal Action<int>? ZoomAction;
    double lastX;
    public Stage(){
        ClipToBounds=true;Cursor=Cursors.SizeWE;
        RenderOptions.SetBitmapScalingMode(this,BitmapScalingMode.Linear);
        MouseLeftButtonDown+=(_,e)=>{EndDrag();lastX=e.GetPosition(this).X;CaptureMouse();};
        MouseMove+=(_,e)=>{if(!IsMouseCaptured || e.LeftButton!=MouseButtonState.Pressed)return;
            double x=e.GetPosition(this).X;Drag(x-lastX);lastX=x;};
        MouseLeftButtonUp+=(_,e)=>{if(IsMouseCaptured)ReleaseMouseCapture();};
        MouseWheel+=(_,e)=>{ZoomAction?.Invoke(e.Delta);e.Handled=true;};
    }
    internal void Update(Preview p){
        image=p;
        layers=p.Layers.Select(a=>ToLayer(a.Image,false,a.Scale,p.Offset+a.Shift)).ToArray();
        shadow=p.Shadow is {} v?ToLayer(v,true,1,p.Offset):null;
        InvalidateVisual();
    }
    internal void Clear(){image=null;layers=[];shadow=null;InvalidateVisual();}
    static Layer ToLayer(VoxelRaster v,bool shade,double unit,N2 delta)
    {
        int pad=shade?4:0,w=v.Width+pad*2,h=v.Height+pad*2;
        var px=new byte[w*h*4];
        if(!shade)
        {
            for(int i=0;i<px.Length;i+=4){
                px[i]=v.Pixels[i+2];px[i+1]=v.Pixels[i+1];px[i+2]=v.Pixels[i];px[i+3]=v.Pixels[i+3];
            }
        }
        else{
            // CPU display of the footprint using the engine's 1-4-6-4-1 contact shadow kernel.
            int[] tmp=new int[w*h];
            for(int y=0;y<v.Height;y++)for(int x=0;x<v.Width;x++)px[((y+pad)*w+x+pad)*4+3]=v.Pixels[(y*v.Width+x)*4+3];
            int A(int i)=>px[i*4+3];
            for(int i=2;i<w*h-2;i++)tmp[i]=A(i-2)+4*A(i-1)+6*A(i)+4*A(i+1)+A(i+2);
            for(int i=2*w;i<w*(h-2);i++){
                int b=tmp[i-2*w]+4*tmp[i-w]+6*tmp[i]+4*tmp[i+w]+tmp[i+2*w];
                px[i*4+3]=(byte)((A(i)*48+b*100/256)/255);
            }
        }
        var bmp=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,px,w*4);
        bmp.Freeze();return new(bmp,v.AnchorX+pad-delta.X/unit,v.AnchorY+pad-delta.Y/unit,unit);
    }
    protected override void OnRender(DrawingContext dc){
        double w=ActualWidth,h=ActualHeight;
        if(w<1||h<1)return;
        bool grass=Ground=="草地";
        dc.DrawRectangle(new RadialGradientBrush(Artwork(grass?"#636B4E":"#4B616C"),Artwork(grass?"#2D3628":"#23333E"))
            {RadiusX=.75,RadiusY=.85},null,new Rect(0,0,w,h));
        double fit=Math.Min((w-42)/Math.Max(74,2*(image?.HalfWidth??52)),(h-70)/Math.Max(40,2*(image?.HalfHeight??37)));
        double z=Close?Math.Max(.02,fit*Magnification):DisplayScale;
        var center=new Point(w*.5,h*.5+z*(image?.Elevation??0));
        if(ShowGrid && z>.13){
            var a=new Vector(30*z,15*z);var b=new Vector(-30*z,15*z);
            int n=(int)Math.Ceiling((h+w)/(30*z))+3;
            var pen=Ink.Line("#4FB1C8CC",1.1);
            for(int i=-n;i<=n;i++){
                var u=center+a*(i+.5);var v=center+b*(i+.5);
                dc.DrawLine(pen,u-b*n,u+b*n);
                dc.DrawLine(pen,v-a*n,v+a*n);
            }
            var tile=new StreamGeometry();
            using(var g=tile.Open()){
                g.BeginFigure(center-(a+b)*.5,true,true);
                g.LineTo(center+(a-b)*.5,true,false);g.LineTo(center+(a+b)*.5,true,false);
                g.LineTo(center+(b-a)*.5,true,false);
            }
            dc.DrawGeometry(Ink.Make("#62442D17"),Ink.Line("#E7B565",1.65),tile);
        }
        void Draw(Layer? p){if(p==null)return;double s=z*p.Scale;
            dc.DrawImage(p.Image,new Rect(center.X-p.X*s,center.Y-p.Y*s,p.Image.PixelWidth*s,p.Image.PixelHeight*s));}
        Draw(shadow);
        foreach(var layer in layers)Draw(layer);
        if(ShowAxes && image is {} p){
            Point At(N2 v)=>center+new Vector(v.X*z,v.Y*z);
            void Cross(Point at,string color,double r){
                var outline=Ink.Line("#B20F1820",3.5);
                var pen=Ink.Line(color,1.6);
                foreach(var line in new[]{outline,pen}){
                    dc.DrawEllipse(null,line,at,r*.61,r*.61);
                    dc.DrawLine(line,new Point(at.X-r,at.Y),new Point(at.X+r,at.Y));
                    dc.DrawLine(line,new Point(at.X,at.Y-r),new Point(at.X,at.Y+r));
                }
            }
            if(HasHead)dc.DrawLine(Ink.Line("#B6FFCB81",1.3),At(p.HullCenter),At(p.Ring));
            dc.DrawEllipse(null,Ink.Line("#F2FAFE",1.4),center,13,13);
            Cross(At(p.HullCenter),"#86E9FF",11.5);
            if(HasHead)Cross(At(p.Ring),"#FFBE65",9);
        }
    }
    static Color Artwork(string hex)=>(Color)ColorConverter.ConvertFromString(hex);
}
