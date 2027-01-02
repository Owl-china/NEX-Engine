namespace TileDesk;

internal enum Tool { Paint, Pick, Erase, Pan }

public sealed class SurfaceView: FrameworkElement
{
    internal TileBoard? Board;
    internal Stamp? Stamp;
    internal int Sub,Radius;
    internal bool Whole,ShowGrid;
    internal Tool Tool;
    internal Action<int>? Hovered,Sample;
    internal Action? Moved,Edited;
    internal Action<string>? Warning;
    internal double Zoom=1;
    internal Point Camera;
    bool drawing,panning;
    int hovered=-1,last=-1;
    Point start,from;
    internal Rect Region=>new(Camera.X-ActualWidth/Zoom/2,Camera.Y-ActualHeight/Zoom/2,ActualWidth/Zoom,ActualHeight/Zoom);
    internal Point ToMap(Point p)=>new(Region.Left+p.X/Zoom,Region.Top+p.Y/Zoom);
    internal Point ToView(Point p)=>new((p.X-Region.Left)*Zoom,(p.Y-Region.Top)*Zoom);
    internal void SetCamera(Point p){
        if(Board==null)return;
        var b=Board.Bounds;
        hovered=-1;Hovered?.Invoke(-1);
        Camera=new(Math.Clamp(p.X,b.Left,b.Right),Math.Clamp(p.Y,b.Top,b.Bottom));
        Moved?.Invoke();InvalidateVisual();
    }
    internal void ScaleAt(double z,Point? pivot=null){
        var p=pivot??new Point(ActualWidth/2,ActualHeight/2);
        var q=ToMap(p);Zoom=Math.Clamp(z,.05,4);
        SetCamera(Camera+(q-ToMap(p)));
        if(pivot.HasValue)PointAt(p);
    }
    internal void Fit(){
        if(Board==null)return;
        var b=Board.Bounds;
        Zoom=Math.Clamp(Math.Min(ActualWidth/b.Width,ActualHeight/b.Height)*.97,.05,4);
        SetCamera(new(b.X+b.Width*.5,b.Y+b.Height*.5));
    }
    internal void Attach(TileBoard board){
        Finish();Board=board;hovered=-1;Zoom=1;
        var wp=board.Document.Map.Waypoints.GetValueOrDefault(0);
        var i=wp==null?-1:board.At(wp.X,wp.Y);
        var area=board.Bounds;
        SetCamera(i>=0?TileBoard.Center(board.Cells[i]):new(area.X+area.Width/2,area.Y+area.Height/2));
        Hovered?.Invoke(-1);
    }
    internal void PointAt(Point pos){
        hovered=Board?.Hit(ToMap(pos))??-1;
        Hovered?.Invoke(hovered);InvalidateVisual();
    }
    protected override void OnMouseWheel(MouseWheelEventArgs e){
        if(!drawing)ScaleAt(Zoom*Math.Pow(1.18,e.Delta/120.0),e.GetPosition(this));
        e.Handled=true;
    }
    internal void Begin(Point p,MouseButton key,bool space){
        if(Board==null||drawing||panning)return;
        PointAt(p);
        if(key==MouseButton.Right || key==MouseButton.Left&&Tool==Tool.Pick&&!space){
            if(hovered>=0)Sample?.Invoke(hovered);
            return;
        }
        if(key==MouseButton.Middle || key==MouseButton.Left&&(space||Tool==Tool.Pan)){
            panning=true;start=p;from=Camera; Cursor=Cursors.ScrollAll;
        }else if(key==MouseButton.Left&&hovered>=0){
            drawing=true;last=-1;Stroke(hovered);
        }
    }
    protected override void OnMouseDown(MouseButtonEventArgs e){
        Focus();
        Begin(e.GetPosition(this),e.ChangedButton,Keyboard.IsKeyDown(Key.Space));
        if(panning||drawing)CaptureMouse();
        e.Handled=true;
    }
    protected override void OnMouseUp(MouseButtonEventArgs e){
        if(e.ChangedButton==MouseButton.Left||e.ChangedButton==MouseButton.Middle)Finish();
    }
    protected override void OnLostMouseCapture(MouseEventArgs e)=>Finish();
    protected override void OnMouseLeave(MouseEventArgs e){hovered=-1;Hovered?.Invoke(-1);InvalidateVisual();}
    protected override void OnMouseMove(MouseEventArgs e)=>Drag(e.GetPosition(this));
    internal void Drag(Point p){
        if(panning){SetCamera(from-(p-start)/Zoom);return;}
        PointAt(p);
        if(drawing){
            if(hovered>=0)Stroke(hovered);else last=-1;
        }
    }
    internal void Finish(){
        bool commit=drawing;
        drawing=panning=false;last=-1;Cursor=Tool==Tool.Pan?Cursors.Hand:Cursors.Cross;
        if(IsMouseCaptured)ReleaseMouseCapture();
        if(commit){Board!.EndStroke(); Edited?.Invoke();}
    }
    List<(int Id,Cell Tile)> Plan(int i)=>Board!.Plan(i,Stamp!,Sub,Whole,Radius,Tool==Tool.Erase);
    void Stroke(int i){
        if(Board==null||Stamp==null||last==i)return;
        bool full=Whole&&Stamp.Parts.Length>1&&Tool==Tool.Paint;
        if(full && last>=0)return;
        if(last>=0){
            var a=Board.Cells[last];var b=Board.Cells[i];
            int steps=Math.Max(Math.Abs(b.X-a.X),Math.Abs(b.Y-a.Y));
            for(int n=1;n<steps;n++){
                int k=Board.At(a.X+(int)Math.Round((b.X-a.X)*n/(double)steps),a.Y+(int)Math.Round((b.Y-a.Y)*n/(double)steps));
                if(k>=0)Board.Apply(Plan(k));
            }
        }
        var plan=Plan(i);
        if(plan.Count==0){Warning?.Invoke("整块超出地图或高度范围，未落笔");return;}
        Board.Apply(plan);last=i;InvalidateVisual();
    }
    protected override void OnRenderSizeChanged(SizeChangedInfo info){base.OnRenderSizeChanged(info);Moved?.Invoke();}
    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(11,17,23)),null,new Rect(RenderSize));
        if(Board==null)return;
        var view=Region;
        dc.PushTransform(new MatrixTransform(Zoom,0,0,Zoom,-view.X*Zoom,-view.Y*Zoom));
        Board.Draw(dc,view,ShowGrid&&Zoom>=.35);
        if(!panning&&hovered>=0&&Stamp!=null&&Tool!=Tool.Pan){
            var plan=Tool==Tool.Pick?new List<(int Id,Cell Tile)>{(hovered,Board.Cells[hovered])}:Plan(hovered);
            var color=Color.FromRgb(73,248,224);
            if(Tool==Tool.Erase)color=Color.FromRgb(255,188,96);
            if(plan.Count==0){color=Colors.OrangeRed;plan.Add((hovered,Board.Cells[hovered]));}
            var edge=new Pen(new SolidColorBrush(color),1.6/Zoom);
            color.A=56;
            var fill=new SolidColorBrush(color);
            foreach(var (id,_) in plan)dc.DrawGeometry(fill,edge,TileBoard.Diamond(TileBoard.Center(Board.Cells[id])));
        }
        dc.Pop();
    }
}