namespace TileDesk;

internal sealed record Stamp(int Id, TileSet Set, int Index, TmpFile Tmp, string Group, string Name)
{
    public int[] Parts { get; } = Enumerable.Range(0,Tmp.Images.Count).Where(i=>!Tmp.Images[i].IsEmpty).ToArray();
    public bool Flat {get;} = Tmp.Images.All(i=>i.IsEmpty || i.IsFlatGround);
    public (int X,int Y) Offset(int part) => (part%Tmp.Width,part/Tmp.Width);
    public bool Fits(int i)=> i<Tmp.Images.Count && !Tmp.Images[i].IsEmpty;
    public BitmapSource? Icon {get;set;}
}

internal sealed class TileLibrary
{
    public readonly Palette Colors;
    public readonly TileSetCatalog Catalog;
    public readonly Dictionary<int,Stamp> Items=new();
    public readonly string Theater;
    readonly Dictionary<int,List<TmpFile>> classic=new();
    public bool HasClassic=>classic.Count!=0;
    public bool Classic {get;private set;}
    public void SetClassic(bool value){
        Classic=value&&HasClassic;
        foreach(var t in Items.Values)t.Icon=null;
    }
    // Only the image changes. Keep NEX tile IDs, geometry and editing semantics.
    void LoadClassic(string ext)
    {
        var desktop=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var path=Environment.GetEnvironmentVariable("NEX_EDITOR_YR")??Path.Combine(desktop,"原版YR备份");
        if(!File.Exists(Path.Combine(path,"ra2.mix")))return;
        try {
            using var lib=Ra2AssetLibrary.Open(path);
            foreach(var t in Items.Values){
                var name=t.Set.FileName+(t.Index+1).ToString("D2");
                var variants=new List<TmpFile>();
                for(int n=0;n<=26;n++){
                    string file=name+(n==0?"":((char)('a'+n-1)).ToString())+"."+ext;
                    if(lib.ReadFile(file) is not { } bytes)break;
                    var raw=TmpFile.Parse(bytes);
                    if(raw.BlockWidth!=60||raw.BlockHeight!=30||raw.Width!=t.Tmp.Width||raw.Height!=t.Tmp.Height||
                        raw.Images.Where((im,i)=>im.IsEmpty!=t.Tmp.Images[i].IsEmpty || im.Height!=t.Tmp.Images[i].Height).Any())break;
                    variants.Add(raw);
                    if(!t.Flat||t.Set.Number==Catalog.WaterSet)break;
                }
                if(variants.Count>0)classic[t.Id]=variants;
            }
        }catch(Exception e) when(e is InvalidDataException or IOException or UnauthorizedAccessException){
            classic.Clear();
        }
    }
    public TileLibrary(Ra2AssetLibrary lib,string theater)
    {
        Theater=theater;
        string ext=theater.ToUpperInvariant() switch {
            "TEMPERATE"=>"tem","SNOW"=>"sno","DESERT"=>"des","URBAN"=>"urb",
            "NEWURBAN"=>"ubn","LUNAR"=>"lun",_=>throw new InvalidDataException("未找到剧场 "+theater)
        };
        Colors=lib.LoadPalette("iso"+ext+".pal")??throw new InvalidDataException("缺少调色板 "+ext);
        Catalog=TileSetCatalog.Load(lib,extension:"."+ext)??throw new InvalidDataException("缺少地形包 "+ext);
        int id=0;
        foreach(var set in Catalog.Sets)
        for(int j=0;j<set.TilesInSet;j++,id++){
            if(set.FileName.Equals("blank",StringComparison.OrdinalIgnoreCase))continue;
            var tmp=Catalog.GetTileVariant(set.Number,j,0);
            if(tmp==null||tmp.Images.Count>256 || tmp.Images.All(p=>p.IsEmpty))continue;
            var (group,name)=Describe(set);
            Items.Add(id,new Stamp(id,set,j,tmp,group,name));
        }
        LoadClassic(ext);
        SetClassic(true);
    }
    static (string,string) Describe(TileSet set)
    {
        string key=set.FileName.ToLowerInvariant();
        if(set.SetName.Contains("Marble",StringComparison.OrdinalIgnoreCase) || set.SetName.StartsWith("ZM") || set.SetName.StartsWith("MM ") || key=="hyte")
            return ("框架",set.SetName);
        return key switch{
            "clear"=>("地表","草地"), "ruff"=>("地表","密草"), "rough"=>("地表","农田"),
            "green"=>("地表","沙地"),"sandy"=>("地表","粗糙地"),"pvclr"=>("地表","铺装地"),
            "clat"=>("过渡","密草边缘"),"dlat"=>("过渡","粗糙边缘"),"glat"=>("过渡","沙地边缘"),"plat"=>("过渡","铺装边缘"),
            "water"=>("水域","水面"),"shore"=>("海岸","海岸"),"wcliff"=>("海岸","海崖"),
            "wcave"=>("海岸","水洞"),"w-a-" or "w-b-" or "w-c-" or "w-d-"=>("水域","瀑布"),
            "slope"=>("坡崖","斜坡"),"ramp"=>("坡崖","坡道"),"cliff" or "clifx"=>("坡崖","悬崖"),
            "rmpfx"=>("坡崖","坡缘"),"dcliff"=>("坡崖","断崖"),
            "droadc"=>("道路","弯道"),"droadj"=>("道路","路口"),"droads"=>("道路","土路"),
            "proad" or "proadc" or "p_end" or "pave"=>("道路","铺装路"),
            "prslpe" or "drslpe"=>("道路","上坡路"),"ovrps" or "ovrpsb" or "wbrdge"=>("道路","桥梁"),
            _=>("其他",set.SetName)
        };
    }
    public (TmpFile Tmp,int Sub,bool Fallback) Resolve(Cell cell)
    {
        int i=cell.SubTileIndex;
        if(!Items.TryGetValue(cell.TileIndex,out var stamp)||!stamp.Fits(i))
            return (Items[0].Tmp,0,true);
        if(Classic&&classic.TryGetValue(stamp.Id,out var choices)){
            var (a,b)=stamp.Offset(i);
            int pick=choices.Count==1?0:TileSetCatalog.PickScatteredVariant(choices.Count,cell.X-a,cell.Y-b);
            return (choices[pick],i,false);
        }
        if(stamp.Flat && stamp.Set.Number!=Catalog.WaterSet){
            var (a,b)=stamp.Offset(i);
            var tmp=Catalog.GetTileRandom(stamp.Set.Number,stamp.Index,cell.X-a,cell.Y-b);
            if(tmp!=null&&i<tmp.Images.Count&&tmp.Images[i].IsFlatGround)return (tmp,i,false);
        }
        return (stamp.Tmp,i,false);
    }
    public static byte[] Bgra(IsoTileSurface image)
    {
        var rgba=image.Pixels;
        for(int j=0;j<rgba.Length;j+=4)(rgba[j],rgba[j+2])=(rgba[j+2],rgba[j]);
        return rgba;
    }
    public static BitmapSource Raster(IsoTileSurface image)
    {
        var rgba=Bgra(image);
        var b=BitmapSource.Create(image.Width,image.Height,96,96,PixelFormats.Bgra32,null,rgba,image.Width*4);
        b.Freeze();return b;
    }
    public BitmapSource Preview(Stamp stamp)
    {
        if(stamp.Icon!=null)return stamp.Icon;
        var t=Classic&&classic.TryGetValue(stamp.Id,out var choices)?choices[0]:stamp.Tmp;
        var parts=stamp.Parts.Select(i=>(i,x:i%t.Width,y:i/t.Width,h:t.Images[i].Height)).ToArray();
        var area=Rect.Empty;
        foreach(var p in parts)area.Union(TileBoard.Extent(t.Images[p.i],(p.x-p.y)*30,(p.x+p.y-p.h)*15));
        var page=new IsoTileSurface((int)area.Width,(int)area.Height){OffsetX=(int)area.X,OffsetY=(int)area.Y};
        foreach(var p in parts.OrderBy(q=>q.x+q.y))
            page.DrawTile(t,p.i,(p.x-p.y)*30,(p.x+p.y)*15,p.x+p.y,p.h,Colors);
        return stamp.Icon=Raster(page);
    }
}