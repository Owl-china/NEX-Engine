namespace TileDesk;
public partial class MainWindow
{
    internal void Verify(string? frames){
        LoadMap(OriginalFile);
        var panel=(FrameworkElement)Content;var size=new Size(1420,865);
        panel.Measure(size);panel.Arrange(new Rect(size));panel.UpdateLayout();
        void Shot(string name,FrameworkElement? target=null){
            if(frames==null)return;
            Directory.CreateDirectory(frames);
            var view=target??panel;
            view.UpdateLayout();
            var bitmap=new RenderTargetBitmap((int)view.ActualWidth,(int)view.ActualHeight,96,96,PixelFormats.Pbgra32);
            bitmap.Render(view);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var output=File.Create(Path.Combine(frames,name+".png"));
            encoder.Save(output);
        }
        Console.WriteLine($"map={board.Cells.Length} templates={art.Items.Count} missing={board.Missing.Count} current={View.Camera} size={View.RenderSize}");
        Require(art.Items.ContainsKey(1),"real blank #1 available");
        Shot("01-editor");
        View.Fit();Shot("02-map");
        void Require(bool b,string what){if(!b)throw new InvalidDataException("Verify: "+what);Console.WriteLine("OK "+what);}
        Require(board.Cells.Length==17900 && board.Missing.Count==0,"SK003 loaded");
        var src=File.ReadAllBytes(OriginalFile);
        Require(board.Document.Encode(board.Cells).AsSpan().SequenceEqual(src),"original byte preservation");
        bool blocked=false;
        try{WriteMap(OriginalFile);}catch(IOException){blocked=true;}
        Require(blocked,"original protected");
        var loc=board.Document.Map.Waypoints[0];
        int mid=board.At(loc.X,loc.Y);
        var mapPos=TileBoard.Center(board.Cells[mid]);
        View.SetCamera(mapPos);View.ScaleAt(1);
        Point Pixel(int i)=>View.ToView(TileBoard.Center(board.Cells[i]));
        int Hit(Point p)=>board.Hit(View.ToMap(p));
        Require(Hit(Pixel(mid))==mid,"record picked on original projection");
        View.ScaleAt(.67,new Point(320,233));
        Require(Hit(Pixel(mid))==mid,"zoom anchor + labels");
        View.Begin(new(210,210),MouseButton.Middle,false);
        View.Drag(new(410,310));View.Finish();
        Require(Hit(Pixel(mid))==mid,"pan + labels");
        View.SetCamera(mapPos);View.ScaleAt(1);
        void Tap(int i){View.Begin(Pixel(i),MouseButton.Left,false);View.Finish();}
        var paint=art.Items.Values.First(t=>t.Group=="地表"&&t.Parts.Length==1&&t.Id!=board.Cells[mid].TileIndex);
        SelectStamp(paint,paint.Parts[0]);
        SizeBrush(0);Tap(mid);
        Require(board.Changed==1&&board.Cells[mid].TileIndex==paint.Id,"single cell");
        View.Begin(Pixel(mid),MouseButton.Right,false);
        Require(View.Stamp==paint&&View.Sub==paint.Parts[0],"right sample");
        Mode(Tool.Erase);Tap(mid);
        Require(board.Changed==0,"restore");
        History(false);History(false);
        Require(board.Changed==0,"undo two strokes");
        SizeBrush(1);Mode(Tool.Paint);
        View.Begin(Pixel(mid),MouseButton.Left,false);
        int last=board.At(loc.X+6,loc.Y);
        View.Drag(Pixel(last));View.Finish();
        Require(board.Changed>=9&&board.Cells[last].TileIndex==paint.Id,"3x3 drag interpolation");
        var painted=board.Cells.ToArray();
        History(false);Require(board.Changed==0,"drag undone as one operation");
        History(true);Require(painted.SequenceEqual(board.Cells),"drag redo");
        History(false);
        Search.Text="#89";Require(cards.Count==1&&cards.ContainsKey(89),"find tile by ID");
        Search.Clear();group="海岸";Gallery();
        var coast=art.Items.Values.First(t=>t.Group==group&&t.Parts.Length>1);
        SelectStamp(coast,coast.Parts[0]);
        Tap(mid);
        Require(board.Changed==coast.Parts.Length&&coast.Parts.All(part=>board.Cells.Any(c=>c.TileIndex==coast.Id&&c.SubTileIndex==part)),"multi-cell template");
        History(false);Require(board.Changed==0,"undo template");
        group="地表";Gallery();
        var grass=art.Items[131];
        SelectStamp(grass,grass.Parts[0]);SizeBrush(2);
        Tap(mid);View.PointAt(Pixel(mid));
        Require(board.Changed>0,"5x5 paint");
        Shot("03-stroke");
        var shore=Array.FindIndex(board.Cells,c=>c.TileIndex==89);
        if(shore>=0){
            View.SetCamera(TileBoard.Center(board.Cells[shore]));View.PointAt(Pixel(shore));Sample(shore);
            group="海岸";Gallery();panel.UpdateLayout();
            Shot("04-shore");
        }
        var exported=ExportHdm(Path.GetTempPath());
        try{
            Require(new MapDocument(File.ReadAllBytes(exported)).Map.Tiles.SequenceEqual(board.Cells)
                &&board.Changed!=0&&IsOriginal(file),"HDM export preserves working file and dirty state");
        }finally{File.Delete(exported);}
        var tmp=Path.Combine(Path.GetTempPath(),"TileDesk-"+Guid.NewGuid().ToString("N")+".map");
        try{
            int changed=board.Changed;
            var expected=board.Cells.ToArray();
            WriteMap(tmp);
            Require(board.Changed==0,"save point");
            var bytes=File.ReadAllBytes(tmp);
            var check=new MapDocument(bytes);
            Require(check.Map.Tiles.SequenceEqual(expected),"all 17900 tile records");
            string Other(byte[] data){
                var text=System.Text.Encoding.Latin1.GetString(data);
                var a=text.IndexOf("[IsoMapPack5]",StringComparison.Ordinal);
                return text[..a]+text[text.IndexOf("[Terrain]",a,StringComparison.Ordinal)..];
            }
            Require(Other(src)==Other(bytes),"unchanged non-terrain sections");
            History(false);Require(board.Changed==changed,"undo after save");
            WriteMap(tmp);
            Require(File.ReadAllBytes(tmp+".bak").SequenceEqual(bytes),"previous version backup");
            History(true);WriteMap(tmp);
            LoadMap(tmp);
            Require(board.Cells.SequenceEqual(expected)&&board.Changed==0,"file reopen");
            Require(File.ReadAllBytes(OriginalFile).SequenceEqual(src),"source file immutable");
            var many=board.Cells.Select(c=>new Cell{X=c.X,Y=c.Y,Level=c.Level,IceGrowth=c.IceGrowth,
                    TileIndex=c.TileIndex==0?131:0,SubTileIndex=0}).ToArray();
            Require(new MapDocument(board.Document.Encode(many)).Map.Tiles.SequenceEqual(many),"all LZO blocks including split records");
            bool refused=false;
            try{_=new MapDocument(src[..(Array.IndexOf(src,(byte)'[',System.Text.Encoding.Latin1.GetString(src).IndexOf("[IsoMapPack5]",StringComparison.Ordinal)+1)-20)]);}
            catch(Exception e)when(e is FormatException or InvalidDataException){refused=true;}
            Require(refused,"reject truncated payload");
            var chooser=new NewTerrain(this,assets,art.Spec);
            var picker=(FrameworkElement)chooser.Content;
            picker.Measure(new Size(586,double.PositiveInfinity));picker.Arrange(new Rect(0,0,586,picker.DesiredSize.Height));
            Shot("05-new",picker);
            int total=0;
            foreach(var spec in TheaterSpec.All){
                NewDraft(spec,32,28);
                Require(draft&&board.Missing.Count==0&&board.Cells.Length==63*28&&board.Document.Map.Theater==spec.Id,
                    spec.Id+" new document");
                var native=new HashSet<int>();
                int count=0;
                foreach(var t in art.Items.Values){
                    if(!art.Catalog.TryResolveTile(t.Id,out int set,out int index)||set!=t.Set.Number||index!=t.Index)
                        throw new InvalidDataException("Wrong tile ID "+t.Id);
                    for(int v=0;v<t.Variants;v++){
                        var raw=art.Catalog.GetTileVariant(set,index,v)!;
                        TileLibrary.RequireNative(raw);
                        var icon=art.Preview(t,v);
                        if(icon.PixelWidth<=0||icon.PixelHeight<=0)throw new InvalidDataException("No icon "+t.Id);
                        native.Add(raw.GroundOffset);
                    }
                    count++;
                }
                total+=count;
                Console.WriteLine($"{spec.Title} ids={count} unique records with variants={native.Count}");
                var pick=art.Items.Values.First(t=>t.Id>1&&t.Group=="地表"&&t.Parts.Length==1);
                SelectStamp(pick,pick.Parts[0]);SizeBrush(1);
                int k=board.At(30,30);Tap(k);
                Require(board.Changed==9&&board.Cells[k].TileIndex==pick.Id,spec.Id+" 3x3 paint");
                var state=board.Cells.ToArray();
                WriteMap(tmp);
                LoadMap(tmp);
                Require(!draft&&board.Cells.SequenceEqual(state)&&art.Spec==spec,spec.Id+" save + reopen");
            }
            Console.WriteLine($"NEX usable theater IDs = {total}");
        }finally{
            File.Delete(tmp);File.Delete(tmp+".bak");assets.Dispose();
        }
    }
}