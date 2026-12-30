using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Nex.Core;

namespace Nex.Tools;

internal partial class Editor
{
    // Dimension guides belong to the asset editor. Snow shading and tread
    // geometry stay entirely in the game renderer.
    sealed class GaugeEditor
    {
        internal readonly StackPanel Panel=new(){Visibility=Visibility.Collapsed};
        internal readonly TextBox WidthInput=new(), BandInput=new();
        readonly TextBlock readout=Note("",Pale,14);
        readonly Brush inner=ColorOf("SnowGauge");
        Vector3 low,high;
        bool syncing;
        internal bool Dirty {get; private set;}
        internal float BodyWidth=>high.Y-low.Y;
        float Center=>(low.Y+high.Y)*.5f;

        internal event Action? Commit;
        internal GaugeEditor()
        {
            void Input(string label,Brush color,TextBox input)
            {
                var row=new DockPanel{Margin=new Thickness(0,6,0,6)};
                var title=Note(label,color,14);
                title.Width=118;
                row.Children.Add(title);
                var percent=Note("%",color,14);
                percent.Margin=new Thickness(6,4,3,4);
                DockPanel.SetDock(percent,Dock.Right);
                row.Children.Add(percent);
                input.FontSize=15;input.Padding=new Thickness(5,4,5,4);
                input.TextChanged+=(_,_)=>{if(!syncing)Dirty=true;};
                input.KeyDown+=(_,ev)=>{if(ev.Key==Key.Enter){Commit?.Invoke();ev.Handled=true;}};
                row.Children.Add(input);Panel.Children.Add(row);
            }
            Input("总外宽 / 车宽",Gold,WidthInput);
            Input("单道宽 / 总外宽",inner,BandInput);
            var update=Tool("更新宽度",()=>Commit?.Invoke());
            update.SetResourceReference(StyleProperty,"DraftAction");Panel.Children.Add(update);
            readout.Margin=new Thickness(0,14,0,12);
            readout.LineHeight=24;
            Panel.Children.Add(readout);
        }

        // Use exposed hull faces, not the dimensions of the VXL container.
        internal void Measure(StudioAssets.Plan plan,float fallback)
        {
            (low,high)=plan.VisibleBounds(hullOnly:true);
            if(!(BodyWidth>0&&float.IsFinite(BodyWidth)))
            {
                low=new(-.5f,-.5f*fallback,0);
                high=new(.5f,.5f*fallback,.5f);
            }
        }

        internal void Display(SnowTrackGauge gauge)
        {
            syncing=true;
            WidthInput.Text=(100*gauge.Width).ToString("0.###",Invariant);
            BandInput.Text=(100*gauge.Band).ToString("0.###",Invariant);
            syncing=Dirty=false;
            var (total,tire,half)=gauge.Measure(BodyWidth);
            readout.Text=$"车体宽度    {BodyWidth:0.000} 格\n车辙外宽    {total:0.000} 格\n中心间距    {2*half:0.000} 格\n单道宽度    {tire:0.000} 格";
        }

        internal bool Read(out SnowTrackGauge value)
        {
            float w=LayoutNumber(WidthInput.Text.Trim().TrimEnd('%','％'),float.NaN)/100;
            float b=LayoutNumber(BandInput.Text.Trim().TrimEnd('%','％'),float.NaN)/100;
            value=new(w,b);
            return w>=SnowTrackGauge.MinWidth&&w<=SnowTrackGauge.MaxWidth&&
                   b>=SnowTrackGauge.MinBand&&b<=SnowTrackGauge.MaxBand;
        }

        // Stagger inner/outer handles along the non-edited axis so a thin
        // tire can still be picked in the four-view layout.
        internal Vector3 Handle(SnowTrackGauge value,int key)
        {
            bool outer=Math.Abs(key)==1;
            var (total,tire,_)=value.Measure(BodyWidth);
            float edge=Center+Math.Sign(key)*(total*.5f-(outer?0:tire));
            float at=outer?.30f:.70f;
            return new(float.Lerp(low.X,high.X,at),edge,float.Lerp(low.Z,high.Z,at));
        }

        internal int Hit(SnowTrackGauge value,Func<Vector3,Point> project,Point q,bool small)
        {
            int hit=0;
            double best=small?28:18;
            for(int i=-2;i<=2;i++)
            {
                if(i==0)continue;
                double d=(project(Handle(value,i))-q).Length;
                if(d<best){hit=i;best=d;}
            }
            return hit;
        }

        internal SnowTrackGauge Move(SnowTrackGauge value,int key,float y)
        {
            float dist=(y-Center)*Math.Sign(key);
            if(Math.Abs(key)==1)
                return value with{Width=Math.Clamp(MathF.Round(2*dist/BodyWidth,3),SnowTrackGauge.MinWidth,SnowTrackGauge.MaxWidth)};
            return value with{Band=Math.Clamp(MathF.Round(.5f-dist/(BodyWidth*value.Width),3),SnowTrackGauge.MinBand,SnowTrackGauge.MaxBand)};
        }

        internal void Paint(LayoutPane pane,SnowTrackGauge value,Func<Vector3,Point> project,bool small)
        {
            if(pane.Camera.Angle==LayoutAngle.Right)return;
            var c=pane.Overlay;
            bool front=pane.Camera.Angle==LayoutAngle.Front;
            double w=small?3.2:1.9;
            void Guide(Vector3 a,Vector3 b,Brush ink,double width)
            {
                var start=project(a);var end=project(b);
                Stroke(c,start.X,start.Y,end.X,end.Y,Deep,width+2);
                Stroke(c,start.X,start.Y,end.X,end.Y,ink,width);
            }
            for(int side=-1;side<=1;side+=2)
            {
                Vector3 a=Handle(value,side),b=Handle(value,side*2);
                for(int edge=0;edge<2;edge++)
                {
                    bool outer=edge==0;
                    Vector3 h=outer?a:b;
                    Brush ink=outer?Gold:inner;
                    Vector3 p=new(low.X,h.Y,low.Z);
                    Vector3 q=front?new(low.X,h.Y,high.Z):new(high.X,h.Y,low.Z);
                    Guide(p,q,ink,w);
                    if(pane.Orbit)continue;
                    Point at=project(h);
                    double radius=small?15:10;
                    var ring=Ring(c,at.X,at.Y,radius,ink);
                    ring.StrokeThickness=w;ring.Fill=Deep;
                    Ring(c,at.X,at.Y,radius*.36,ink).Fill=ink;
                }
                Guide(new(low.X,a.Y,low.Z),new(low.X,b.Y,low.Z),Pale,w);
            }
        }
    }
}
