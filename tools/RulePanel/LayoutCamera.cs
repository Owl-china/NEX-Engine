using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Nex.Tools;

enum LayoutAngle { Top, Front, Right, Orbit }

internal sealed class LayoutCamera
{
    internal readonly LayoutAngle Angle;
    internal Vector3 Right,Down,Depth;
    internal double Yaw,Pitch,Scale;
    float fit;
    float radius,halfHeight;
    readonly float baseRadius,baseHeight,baseFit;
    readonly Vector3 initialPivot;
    Vector3 pivot;
    internal bool Perspective=>Angle==LayoutAngle.Orbit;
    float distance;
    bool framed;
    internal Vector3 Eye=>pivot+Depth*distance;
    internal LayoutCamera Snapshot()=>(LayoutCamera)MemberwiseClone();
    internal bool InFront(Vector3 p)=>!Perspective||Vector3.Dot(p-pivot,Depth)<distance*.96f;
    internal void Focus(Vector3 at)
    {
        pivot=at;origin=new(400,270,0);
    }
    Vector3 origin;
    internal Point Origin=>new(origin.X,origin.Y);
    internal void Pan(System.Windows.Vector shift)
    {
        origin+=new Vector3((float)shift.X,(float)shift.Y,0);
    }
    float Zoom=>(float)Scale*fit;
    internal LayoutCamera(LayoutAngle angle,StudioAssets.Plan plan)
    {
        Angle=angle;
        if(plan.Voxel)
        {
            initialPivot=pivot=(plan.High+plan.Low)*.5f;
            var half=(plan.High-plan.Low)*.5f;
            // Use a constant orbit scale so the body never pumps as it turns.
            float x=angle==LayoutAngle.Front?half.Y:half.X;
            float y=angle==LayoutAngle.Top?half.Y:half.Z;
            if(angle==LayoutAngle.Orbit)
            {
                foreach(var sample in plan.Samples)
                {
                    var v=sample.Position-pivot;
                    radius=Math.Max(radius,MathF.Sqrt(v.X*v.X+v.Y*v.Y));
                }
                halfHeight=half.Z;
            }
            fit=Math.Min(352/Math.Max(.58f,x),220/Math.Max(.46f,y));
        }
        else fit=150;
        baseRadius=radius;baseHeight=halfHeight;baseFit=fit;
        Reset();
    }
    internal void Reset()
    {
        framed=false;radius=baseRadius;halfHeight=baseHeight;fit=baseFit;
        pivot=initialPivot;Scale=1;origin=new(400,270,0);
        switch(Angle)
        {
            case LayoutAngle.Top:Right=Vector3.UnitX;Down=Vector3.UnitY;Depth=Vector3.UnitZ;break;
            case LayoutAngle.Front:Right=-Vector3.UnitY;Down=-Vector3.UnitZ;Depth=Vector3.UnitX;break;
            case LayoutAngle.Right:Right=Vector3.UnitX;Down=-Vector3.UnitZ;Depth=Vector3.UnitY;break;
            default:Rotate(36,22);break;
        }
    }
    internal void FrameBounds(Vector3 low,Vector3 high)
    {
        framed=true;Focus((low+high)*.5f);
        Scale=1;
        var half=(high-low)*.5f;
        if(Perspective)
        {
            radius=MathF.Max(.08f,new Vector2(half.X,half.Y).Length());
            halfHeight=half.Z;
            Rotate(Yaw,Pitch);
        }
        else
        {
            float x=Angle==LayoutAngle.Front?half.Y:half.X;
            float y=Angle==LayoutAngle.Top?half.Y:half.Z;
            fit=Math.Min(348/Math.Max(.08f,x),210/Math.Max(.08f,y));
        }
    }
    internal void Rotate(double yaw,double pitch)
    {
        Yaw=(yaw%360+360)%360;Pitch=Math.Clamp(pitch,-90,90);
        var (s,c)=MathF.SinCos((float)(Yaw*Math.PI/180));
        var (v,h)=MathF.SinCos((float)(Pitch*Math.PI/180));
        // Allow a larger reference at shallow pitches while maintaining clearance
        // for the full horizontal sweep at a given elevation.
        distance=3.15f*MathF.Max(.7f,MathF.Sqrt(radius*radius+halfHeight*halfHeight));
        fit=framed?Math.Min(327/radius,205/Math.Max(.08f,radius*Math.Abs(v)+halfHeight*h)):
            Math.Min(322/Math.Max(radius,.61f),201/Math.Max(.5f,radius*Math.Abs(v)+halfHeight*h));
        Right=new(c,-s,0);Down=new(s*v,c*v,-h);Depth=new(s*h,c*h,v);
    }
    // Overlay on a building's original SHP only. Match the game's native
    // pixel basis, without changing the independent orbit camera.
    internal void AlignToSprite(Point at,float scale)
    {
        pivot=default;origin=new((float)at.X,(float)at.Y,0);Scale=1;fit=scale*30;
        Right=new(1,-1,0);Down=new(.5f,.5f,-Nex.Core.ModelLayout.Vertical);
        Depth=Vector3.Normalize(new(1,1,1/Nex.Core.ModelLayout.Vertical));
    }
    internal void Wheel(Point at,double factor,double min=.1,double max=6)
    {
        double next=Math.Clamp(Scale*factor,min,max);
        if(next==Scale)return;
        var focus=new Vector3((float)at.X,(float)at.Y,0);
        origin=focus+(origin-focus)*(float)(next/Scale);
        Scale=next;
    }
    internal Vector3 Axis(Vector3 v)=>new(Vector3.Dot(Right,v)*Zoom,Vector3.Dot(Down,v)*Zoom,Vector3.Dot(Depth,v));
    internal Vector3 Screen(Vector3 v)
    {
        var q=Axis(v-pivot);
        // All three components use the same homogeneous divide. The resulting
        // depth is affine in screen space, including across tilted voxel faces.
        return origin+(Perspective?q/Math.Max(.04f,1-q.Z/distance):q);
    }
    internal Point Project(Vector3 v){var q=Screen(v);return new(q.X,q.Y);}
    internal Vector3 Motion(System.Windows.Vector delta)=>Right*(float)(delta.X/Zoom)+Down*(float)(delta.Y/Zoom);
    // Orthographic edits change only the two visible components, even after zooming.
    internal Vector3 Local(Point q,Vector3 prior,bool door)
    {
        var offset=Project(prior);
        var v=prior+Right*(float)((q.X-offset.X)/Zoom)+Down*(float)((q.Y-offset.Y)/Zoom);
        return new(Angle==LayoutAngle.Front?prior.X:MathF.Round(v.X,4),
            Angle==LayoutAngle.Right?prior.Y:MathF.Round(v.Y,4),
            door?0:Angle==LayoutAngle.Top?prior.Z:MathF.Round(v.Z,4));
    }
}

internal partial class Editor
{
    sealed class LayoutPane
    {
        internal readonly LayoutCamera Camera;
        internal readonly Border Tile;
        internal readonly Canvas Overlay=new(){Background=Brushes.Transparent};
        internal readonly Border Viewport=new(){Background=Brushes.Transparent};
        internal readonly Image Art=new(){Stretch=Stretch.Fill,IsHitTestVisible=false};
        internal readonly TextBlock Caption,Info;
        internal readonly Button Expand=new(){Width=27,Height=25,Padding=new Thickness(5),Margin=new Thickness(0,2,4,2)};
        bool compactHeader;
        Point? lastGridCenter;
        (double Yaw,double Pitch)? lastAxes;
        StudioAssets.LayoutRenderer? raster;
        internal StudioAssets.LayoutRenderer Raster=>raster??=new();
        internal readonly Canvas GridLines=new(){IsHitTestVisible=false};
        internal readonly Grid Frame;
        internal readonly List<Point> Labels=[];
        internal readonly int[] Hits;
        internal int Pick(Point at)=>at.X>=0&&at.X<800&&at.Y>=0&&at.Y<540?Hits[(int)at.Y*800+(int)at.X]:-1;
        internal bool Dirty=true;
        internal bool Orbit=>Camera.Angle==LayoutAngle.Orbit;
        internal bool Top=>Camera.Angle==LayoutAngle.Top;
        internal LayoutPane(LayoutAngle angle,StudioAssets.Plan plan)
        {
            Camera=new(angle,plan);Hits=plan.Voxel?new int[800*540]:[];
            var content=new DockPanel();
            var header=new DockPanel{Background=ColorOf("ViewHeader"),LastChildFill=false};
            Caption=Note("",Orbit?Pale:Ink,14);Caption.VerticalAlignment=VerticalAlignment.Center;
            Caption.FontWeight=FontWeights.SemiBold;Caption.Margin=new Thickness(10,5,0,5);
            Info=Note("",Grey,13);Info.Margin=new Thickness(0,6,11,5);Info.VerticalAlignment=VerticalAlignment.Center;
            Caption.TextWrapping=Info.TextWrapping=TextWrapping.NoWrap;
            Caption.TextTrimming=TextTrimming.CharacterEllipsis;
            Expand.SetResourceReference(StyleProperty,"ToolIcon");Expand.Foreground=Grey;
            Info.Margin=new Thickness(0,5,3,5);
            DockPanel.SetDock(Expand,Dock.Right);header.Children.Add(Expand);
            DockPanel.SetDock(Info,Dock.Right);
            header.SizeChanged+=(_,e)=>{
                bool compact=e.NewSize.Width<255;
                if(compact==compactHeader)return;
                compactHeader=compact;Describe();
            };
            header.Children.Add(Info);header.Children.Add(Caption);
            if(plan.Voxel){DockPanel.SetDock(header,Dock.Top);content.Children.Add(header);}
            Frame=new Grid{Width=800,Height=540,ClipToBounds=true,Background=Brushes.Transparent};
            Overlay.Cursor=Orbit?Cursors.Hand:Cursors.Cross;
            // Magnify source pixels accurately when placing points on SHP frames.
            if(!plan.Voxel)RenderOptions.SetBitmapScalingMode(Art,BitmapScalingMode.NearestNeighbor);
            Frame.Children.Add(GridLines);Frame.Children.Add(Art);Frame.Children.Add(Overlay);
            Viewport.Child=new Viewbox{Child=Frame};
            if(Orbit)Viewport.Cursor=Cursors.Hand;
            content.Children.Add(Viewport);
            Tile=new Border{Child=content,BorderThickness=new Thickness(1),BorderBrush=Line,
                Margin=new Thickness(3),CornerRadius=new CornerRadius(7)};
            Tile.SetResourceReference(Border.BackgroundProperty,Orbit?"ViewGlow":"ViewGrid");
            RedrawGrid();
        }
        internal void RedrawGrid()
        {
            if(Orbit)
            {
                if(lastAxes==(Camera.Yaw,Camera.Pitch))return;
                lastAxes=(Camera.Yaw,Camera.Pitch);
                GridLines.Children.Clear();
                // A fixed square grid would imply a parallel projection.
                foreach(var (axis3,brush,tag) in new[]{(Vector3.UnitX,Gold,"前"),(Vector3.UnitY,Pale,"右"),(Vector3.UnitZ,Blue,"上")})
                {
                    var vec=new System.Windows.Vector(Vector3.Dot(axis3,Camera.Right),Vector3.Dot(axis3,Camera.Down));
                    Stroke(GridLines,78,460,78+vec.X*46,460+vec.Y*46,brush,3);
                    if(vec.Length>.26)Place(GridLines,Note(tag,brush,20),68+vec.X*63,445+vec.Y*63);
                }
                return;
            }
            var origin=Camera.Project(Vector3.Zero);
            if(lastGridCenter==origin)return;
            lastGridCenter=origin;
            GridLines.Children.Clear();
            for(int x=0;x<800;x+=50)Stroke(GridLines,x,0,x,540,Line);
            for(int y=20;y<540;y+=50)Stroke(GridLines,0,y,800,y,Line);
            var axis=ColorOf("ViewAxis");
            Stroke(GridLines,0,origin.Y,800,origin.Y,axis,1.5);
            Stroke(GridLines,origin.X,0,origin.X,540,axis,1.5);
        }
        // Capture all WPF state on the dispatcher. Each worker gets only CPU
        // buffers and value data. Present the image and its hit map in one frame.
        readonly record struct Job(StudioAssets.LayoutRenderer Buffer,LayoutCamera Camera,int[] Hits);
        internal static void Rasterize(LayoutPane[] panes,StudioAssets.Plan plan,bool cuts)
        {
            List<Job>? batch=null;
            foreach(var pane in panes)
                if(pane.Dirty&&pane.Tile.Visibility==Visibility.Visible)
                    (batch??=new(panes.Length)).Add(new(pane.Raster,pane.Camera.Snapshot(),pane.Hits));
            if(batch==null)return;
            var scene=new StudioAssets.Plan.Scene(plan,cuts);
            void PaintView(int index)
            {
                var job=batch[index];
                job.Buffer.Rasterize(scene,job.Camera,job.Hits);
            }
            if(batch.Count==1)PaintView(0);
            else Parallel.For(0,batch.Count,PaintView);
        }
        internal void Paint(bool small)
        {
            Caption.FontSize=small?13:15;
            if(!Dirty)return;
            Dirty=false;
            RedrawGrid();
            Art.Source=Raster.Present(Art.Source as WriteableBitmap);
            Describe();
        }
        void Describe()
        {
            Caption.Text=Camera.Angle switch
            {
                LayoutAngle.Top=>"俯视   ·   前方 →",
                LayoutAngle.Front=>"正视   ·   高度 ↑",
                LayoutAngle.Right=>"右视   ·   前方 →",
                _=>compactHeader?"透视":"透视   ·   拖动旋转"
            };
            Info.Text=(Orbit&&!compactHeader?$"{Camera.Yaw:0}° / {Camera.Pitch:0}°    ":"")+Camera.Scale.ToString("0%");
            if(Orbit&&compactHeader)Caption.ToolTip=$"拖动旋转   {Camera.Yaw:0}° / {Camera.Pitch:0}°";
            else Caption.ToolTip=null;
        }
    }
}
