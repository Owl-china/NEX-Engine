namespace TileDesk;

// The map stays in archive order. The page labels refer to the original record index.
internal sealed class TileBoard
{
    const int W=300,H=240;
    public sealed class Page(int x,int y)
    {
        public Rect Bounds {get;}=new(x*W,y*H,W,H);
        public readonly SortedSet<int> Indices=new();
        public bool Ready;
        public ushort[]? Labels;
        public void Invalidate(){Ready=false;Labels=null;}
    }
    public readonly MapDocument Document;
    public readonly TileLibrary Art;
    public readonly Cell[] Cells;
    readonly Cell[] saved;
    readonly Dictionary<(int,int),int> indices=new();
    readonly Dictionary<(int,int),Page> pages=new();
    public readonly HashSet<int> Missing=new();
    public readonly Rect Bounds;
    public readonly WriteableBitmap Image;
    public int Changed {get;private set;}
    public int At(int x,int y)=>indices.GetValueOrDefault((x,y),-1);
    public static Point Top(Cell c)=>new((c.X-c.Y)*30,(c.X+c.Y-c.Level)*15);
    public static Point Center(Cell c)=>Top(c)+new Vector(30,15);
    public TileBoard(MapDocument doc,TileLibrary art)
    {
        Document=doc;Art=art;
        Cells=doc.Map.Tiles.ToArray();
        saved=Cells.ToArray();
        if(Cells.Length>ushort.MaxValue || Cells.Length==0)throw new InvalidDataException("当前版本支持 1 至 65535 格的地图。");
        Rect extent=Rect.Empty;
        for(int i=0;i<Cells.Length;i++){
            var c=Cells[i];
            if(!indices.TryAdd((c.X,c.Y),i))throw new InvalidDataException("地图存在重复坐标。");
            var rc=Area(c,out var missing);
            if(missing)Missing.Add(i);
            extent.Union(rc);
            Index(rc,i,true);
        }
        extent.Inflate(45,80); Bounds=extent;
        if(extent.Width>16384||extent.Height>16384||extent.Width*extent.Height>68000000)
            throw new InvalidDataException("地图的显示范围超出当前版本画布限制。");
        Image=new WriteableBitmap((int)extent.Width,(int)extent.Height,96,96,PixelFormats.Bgra32,null);
        Flush();
    }
    static int PageX(double x)=>(int)Math.Floor(x/W);
    static int PageY(double y)=>(int)Math.Floor(y/H);
    public static Rect Extent(TmpImage img,int x,int y)
    {
        var rc=new Rect(x,y,60,30);
        if(img.HasExtraData)rc.Union(new Rect(x+img.ExtraX-img.X,y+img.ExtraY-img.Y,
            Math.Abs(img.ExtraWidth),Math.Abs(img.ExtraHeight)));
        return rc;
    }
    Rect Area(Cell c,out bool missing)
    {
        var (tmp,sub,bad)=Art.Resolve(c);missing=bad;
        var p=Top(c);return Extent(tmp.Images[sub],(int)p.X,(int)p.Y);
    }
    void Index(Rect rc,int i,bool add)
    {
        for(int y=PageY(rc.Top);y<=PageY(rc.Bottom-1);y++)
        for(int x=PageX(rc.Left);x<=PageX(rc.Right-1);x++){
            if(!pages.TryGetValue((x,y),out var p))pages.Add((x,y),p=new Page(x,y));
            if(add)p.Indices.Add(i);else p.Indices.Remove(i);
            p.Invalidate();
        }
    }
    void Bake(Page page)
    {
        if(page.Ready)return;
        var surface=new IsoTileSurface(W,H){OffsetX=(int)page.Bounds.X,OffsetY=(int)page.Bounds.Y};
        foreach(var i in page.Indices){
            var c=Cells[i];var (tmp,sub,_)=Art.Resolve(c);
            surface.DrawLabeledTile(tmp,sub,(c.X-c.Y)*30,(c.X+c.Y)*15,c.X+c.Y,c.Level,Art.Colors,(ushort)(i+1));
        }
        page.Labels=surface.TileLabels;
        var clip=Rect.Intersect(page.Bounds,Bounds);
        if(!clip.IsEmpty && clip.Width>0 && clip.Height>0)
            Image.WritePixels(new Int32Rect((int)(clip.X-page.Bounds.Left),(int)(clip.Y-page.Bounds.Top),(int)clip.Width,(int)clip.Height),
                TileLibrary.Bgra(surface),W*4,(int)(clip.Left-Bounds.Left),(int)(clip.Top-Bounds.Top));
        page.Ready=true;
    }
    public int Hit(Point p)
    {
        if(!pages.TryGetValue((PageX(p.X),PageY(p.Y)),out var page))return -1;
        Bake(page);
        int pixel=(int)(p.Y-page.Bounds.Y)*W+(int)(p.X-page.Bounds.X);
        return (page.Labels?[pixel]??0)-1;
    }
    // One continuous texture avoids filtered seams between independently updated pages.
    public void Flush(){foreach(var p in pages.Values)if(!p.Ready)Bake(p);}
    public void Draw(DrawingContext dc,Rect view,bool grid)
    {
        Flush();
        dc.DrawImage(Image,Bounds);
        if(grid || Missing.Count!=0){
            var stroke=new Pen(new SolidColorBrush(Color.FromArgb(80,236,251,255)),.8);stroke.Freeze();
            foreach(int i in grid?Enumerable.Range(0,Cells.Length):Missing.AsEnumerable()){
                var pos=Center(Cells[i]);
                if(!view.Contains(pos))continue;
                dc.DrawGeometry(Missing.Contains(i)?Brushes.Magenta:null,stroke,Diamond(pos));
            }
        }
    }
    public static Geometry Diamond(Point p)
    {
        var g=new StreamGeometry();
        using(var ctx=g.Open()){
            ctx.BeginFigure(new(p.X,p.Y-15),true,true);
            ctx.LineTo(new(p.X+30,p.Y),true,false);ctx.LineTo(new(p.X,p.Y+15),true,false);
            ctx.LineTo(new(p.X-30,p.Y),true,false);
        }
        g.Freeze();return g;
    }
    public void ChangeArt(bool classic){
        Art.SetClassic(classic);pages.Clear();
        for(int i=0;i<Cells.Length;i++)Index(Area(Cells[i],out _),i,true);
        Flush();
    }
    public void MarkSaved(){Cells.CopyTo(saved,0);Changed=0;}
    static bool Same(Cell a,Cell b)=>a.TileIndex==b.TileIndex&&a.SubTileIndex==b.SubTileIndex&&a.Level==b.Level;
    void Set(int i,Cell next)
    {
        var before=Cells[i]; if(Same(before,next))return;
        if(!Same(before,saved[i]))Changed--;
        if(!Same(next,saved[i]))Changed++;
        Index(Area(before,out _),i,false);
        Cells[i]=next;
        Index(Area(next,out var bad),i,true);
        if(bad)Missing.Add(i);else Missing.Remove(i);
    }

    readonly Dictionary<int,Cell> stroke=new();
    record Delta(int Id,Cell From,Cell To);
    readonly List<Delta[]> undo=new(),redo=new();
    public bool CanUndo=>undo.Count!=0;
    public bool CanRedo=>redo.Count!=0;
    public void Apply(IEnumerable<(int Id,Cell Tile)> plan)
    {
        foreach(var (i,c) in plan){
            if(Same(Cells[i],c))continue;
            stroke.TryAdd(i,Cells[i]); Set(i,c);
        }
    }
    public void EndStroke()
    {
        if(stroke.Count==0)return;
        var change=stroke.Where(p=>!Same(p.Value,Cells[p.Key])).Select(p=>new Delta(p.Key,p.Value,Cells[p.Key])).ToArray();
        stroke.Clear();
        if(change.Length==0)return;
        undo.Add(change);redo.Clear();
        if(undo.Count>150)undo.RemoveAt(0);
    }
    public void History(bool forward)
    {
        EndStroke();
        var src=forward?redo:undo;
        if(src.Count==0)return;
        var step=src[^1];src.RemoveAt(src.Count-1);
        foreach(var d in step)Set(d.Id,forward?d.To:d.From);
        (forward?undo:redo).Add(step);
    }

    // Both the preview and the actual stroke use the same placement plan.
    public List<(int Id,Cell Tile)> Plan(int anchor,Stamp stamp,int sub,bool entire,int radius,bool restore)
    {
        var result=new List<(int,Cell)>();
        if(anchor<0)return result;
        var cell=Cells[anchor];
        if(entire&&!restore&&stamp.Parts.Length>1){
            var (ax,ay)=stamp.Offset(sub);
            var baseLevel=Math.Max(0,(int)cell.Level-stamp.Tmp.Images[sub].Height);
            foreach(int part in stamp.Parts){
                var (x,y)=stamp.Offset(part);
                int i=At(cell.X+x-ax,cell.Y+y-ay);
                int level=baseLevel+stamp.Tmp.Images[part].Height;
                if(i<0 || level>Math.Max(4,(int)Document.Map.Tiles[i].Level))return [];
                result.Add((i,Paint(Cells[i],stamp.Id,part,level)));
            }
        } else {
            for(int y=-radius;y<=radius;y++)
            for(int x=-radius;x<=radius;x++){
                int i=At(cell.X+x,cell.Y+y);if(i<0)continue;
                result.Add((i,restore?Document.Map.Tiles[i]:Paint(Cells[i],stamp.Id,sub,Cells[i].Level)));
            }
        }
        return result;
    }
    static Cell Paint(Cell c,int id,int part,int level)=>new(){X=c.X,Y=c.Y,Level=(byte)level,
        IceGrowth=c.IceGrowth,TileIndex=id,SubTileIndex=(byte)part};
}