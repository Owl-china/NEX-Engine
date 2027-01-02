namespace TileDesk;

internal sealed record TheaterSpec(string Id,string Extension,string Title)
{
    internal static readonly TheaterSpec[] All=[
        new("TEMPERATE","tem","温带"),new("SNOW","sno","雪地"),new("DESERT","des","沙漠"),
        new("URBAN","urb","城市"),new("NEWURBAN","ubn","新城市"),new("LUNAR","lun","月面")
    ];
    internal static TheaterSpec For(string id)=>All.FirstOrDefault(t=>t.Id.Equals(id,StringComparison.OrdinalIgnoreCase))
        ??throw new InvalidDataException("没有对应的 NEX 地形包："+id);
}

internal sealed record Stamp(int Id, TileSet Set, int Index, TmpFile Tmp, string Group, string Name,int Variants)
{
    public int[] Parts { get; } = Enumerable.Range(0,Tmp.Images.Count).Where(i=>!Tmp.Images[i].IsEmpty).ToArray();
    public bool Flat {get;} = Tmp.Images.All(i=>i.IsFlatGround);
    public (int X,int Y) Offset(int part) => (part%Tmp.Width,part/Tmp.Width);
    public bool Fits(int i)=> i<Tmp.Images.Count && !Tmp.Images[i].IsEmpty;
    public BitmapSource? Icon {get;set;}
    public string Code=>Set.FileName+(Index+1).ToString("D2");
}

internal sealed class TileLibrary
{
    // The surface API takes a palette, but every visible channel below must be direct NEX RGBA.
    internal static readonly Palette DirectColor=Palette.Load(new byte[768]);
    public readonly TileSetCatalog Catalog;
    public readonly Dictionary<int,Stamp> Items=new();
    public readonly TheaterSpec Spec;
    public string Theater=>Spec.Id;
    readonly int[] water;
    readonly TmpImage[] sea;
    public TileLibrary(Ra2AssetLibrary lib,string theater)
    {
        Spec=TheaterSpec.For(theater);
        Catalog=TileSetCatalog.Load(lib,extension:"."+Spec.Extension)??throw new InvalidDataException("缺少地形包 "+Spec.Title);
        int id=0;
        foreach(var set in Catalog.Sets)
        for(int j=0;j<set.TilesInSet;j++,id++){
            var tmp=Catalog.GetTileVariant(set.Number,j,0);
            if(tmp==null||tmp.Images.Count>256 || tmp.Images.All(p=>p.IsEmpty))continue;
            RequireNative(tmp);
            var (group,name)=Describe(set);
            Items.Add(id,new Stamp(id,set,j,tmp,group,name,Catalog.VariantCount(set.Number,j)));
        }
        if(!Items.ContainsKey(0))throw new InvalidDataException(Spec.Title+" 缺少 NEX 基础地形。");
        water=Catalog.WaterHistogram();
        sea=Items.Values.Where(s=>s.Set.Number==Catalog.WaterSet)
            .SelectMany(s=>s.Tmp.Images).Where(im=>im.TileRgba?.Length==3600).ToArray();
    }
    public static void RequireNative(TmpFile tmp){
        if(tmp.GroundRevision.IsEmpty||tmp.Images.Any(im=>!im.IsEmpty&&
            (im.TileRgba?.Length!=4*im.TileData.Length||im.ExtraData is {Length:>0} ext&&im.ExtraRgba?.Length!=4*ext.Length)))
            throw new InvalidDataException("地形包缺少 NEX 颜色数据，请检查 NXT 和 DDS 是否配套。");
    }
    (string,string) Describe(TileSet set)
    {
        string key=set.FileName.ToLowerInvariant();
        if(set.SetName.Contains("Marble",StringComparison.OrdinalIgnoreCase)||set.SetName.StartsWith("Z",StringComparison.OrdinalIgnoreCase)
            ||set.SetName.StartsWith("MM ")||key is "mslop" or "mslpx" or "hyte" or "mram" or "mramx" or "mrmfx" or "mrmx"
            ||key.StartsWith("mcl",StringComparison.Ordinal)||key.StartsWith("mw",StringComparison.Ordinal)||key.StartsWith("mdr",StringComparison.Ordinal))
            return ("框架",set.SetName);
        string[] soil=Theater switch {
            "SNOW"=>["雪地","冻草","雪岩","冰面"],"DESERT"=>["荒地","灌丛","砾石","沙地"],
            "LUNAR"=>["月壤","暗色月壤","陨石岩","浅色月壤"],_=>["草地","密草","粗糙地","沙地"]
        };
        return key switch{
            "clear"=>("地表",soil[0]),"ruff"=>("地表",soil[1]),"sandy"=>("地表",soil[2]),"green"=>("地表",soil[3]),
            "rough"=>("地表","农田"),"pvclr" or "clerx"=>("地表","铺装地"),"blank"=>("框架","空白块"),
            "clat"=>("过渡",soil[1]+"边缘"),"dlat"=>("过渡",soil[2]+"边缘"),"glat"=>("过渡",soil[3]+"边缘"),
            "plat"=>("过渡","铺装边缘"),"grfix" or "pavefx" or "pavfxb" or "pavfxc" or "rbfix" or "gbfix"=>("过渡","地表修边"),
            "water"=>("水域","水面"),"shore"=>("海岸","海岸"),"pshore" or "pshora"=>("海岸","铺装岸线"),
            "wcliff" or "wclifx" or "wclifa" or "wclifb" or "wclifc"=>("海岸","海崖"),
            "breakr"=>("海岸","防波堤"),"wcave"=>("海岸","水洞"),"w-a-" or "w-b-" or "w-c-" or "w-d-"=>("水域","瀑布"),
            "slope" or "slpex"=>("坡崖","斜坡"),"ramp" or "rampx" or "rmpx"=>("坡崖","坡道"),
            "cliff" or "clifx" or "clifxl" or "cliffa" or "cliffc" or "cliffx"=>("坡崖","悬崖"),
            "rmpfx"=>("坡崖","坡缘"),"dcliff"=>("坡崖","断崖"),"crevas"=>("坡崖","裂谷"),"crtr"=>("坡崖","陨石坑"),
            "droadc"=>("道路","弯道"),"droadj"=>("道路","路口"),"droads"=>("道路","土路"),
            "proad" or "proadc" or "p_end" or "pave"=>("道路","铺装路"),
            "prslpe" or "drslpe"=>("道路","上坡路"),"ovrps" or "ovrpsb" or "wbrdge" or "sfbrdg"=>("道路","桥梁"),
            "tunnel" or "tunnex" or "dtunn"=>("道路","隧道"),_=>("其他",set.SetName)
        };
    }
    public (TmpFile Tmp,int Sub,bool Fallback) Resolve(Cell cell)
    {
        int i=cell.SubTileIndex;
        if(!Items.TryGetValue(cell.TileIndex,out var stamp)||!stamp.Fits(i))
            return (Items[0].Tmp,0,true);
        if(stamp.Flat && stamp.Variants>1 && stamp.Set.Number!=Catalog.WaterSet){
            var (a,b)=stamp.Offset(i);
            var tmp=Catalog.GetTileRandom(stamp.Set.Number,stamp.Index,cell.X-a,cell.Y-b);
            if(tmp!=null&&i<tmp.Images.Count&&tmp.Images.All(p=>p.IsFlatGround))return (tmp,i,false);
        }
        return (stamp.Tmp,i,false);
    }

    readonly Dictionary<TmpFile,byte[][]> coastMasks=new();
    // Filter the theater's wet material mask across the assembled template, before
    // it is clipped into pages. Only actual samples contribute at the silhouette.
    byte[][] CoastMask(TmpFile tmp)
    {
        if(coastMasks.TryGetValue(tmp,out var cached))return cached;
        int width=(tmp.Width+tmp.Height)*30+16,height=(tmp.Width+tmp.Height)*15+10;
        var wet=new int[width*height];var weight=new int[width*height];
        var masks=new byte[tmp.Images.Count][];
        for(int i=0;i<tmp.Images.Count;i++){
            var im=tmp.Images[i];
            masks[i]=new byte[im.TileData.Length];
            if(im.IsEmpty)continue;
            int x0=(i%tmp.Width-i/tmp.Width+tmp.Height-1)*30+8,y0=(i%tmp.Width+i/tmp.Width)*15+5;
            int p=0;
            for(int y=0;y<29;y++){
                int margin=2*Math.Abs(14-y);
                for(int x=margin;x<60-margin;x++,p++){
                    byte code=im.TileData[p];
                    if(code==0)continue;
                    int at=(y0+y)*width+x0+x;
                    wet[at]=water[code]>=2?1:0;
                    weight[at]=1;
                }
            }
        }
        // Summed areas keep the cost independent of the filter radius.
        for(int k=width+1;k<wet.Length;k++){
            if(k%width==0)continue;
            wet[k]+=wet[k-1]+wet[k-width]-wet[k-width-1];
            weight[k]+=weight[k-1]+weight[k-width]-weight[k-width-1];
        }
        int Sum(int[] field,int k)=>field[k+3*width+6]-field[k-4*width+6]-field[k+3*width-7]+field[k-4*width-7];
        for(int i=0;i<tmp.Images.Count;i++){
            var im=tmp.Images[i];
            if(im.IsEmpty)continue;
            int x0=(i%tmp.Width-i/tmp.Width+tmp.Height-1)*30+8,y0=(i%tmp.Width+i/tmp.Width)*15+5;
            int p=0;
            for(int y=0;y<29;y++){
                int margin=2*Math.Abs(14-y);
                for(int x=margin;x<60-margin;x++,p++){
                    if(im.TileData[p]==0)continue;
                    int at=(y0+y)*width+x0+x;
                    double coverage=(double)Sum(wet,at)/Math.Max(1,Sum(weight,at));
                    masks[i][p]=(byte)Math.Round(255*coverage);
                }
            }
        }
        return coastMasks[tmp]=masks;
    }
    // The live sea draws over a dry shore texture. Reuse its material mask with
    // the theater's own static water texels. Never mutate shared tile data or Z.
    public void Draw(IsoTileSurface target,int id,TmpFile tmp,int sub,int x,int y,int depth,int level,ushort label)
    {
        target.DrawLabeledTile(tmp,sub,x,y,depth,level,DirectColor,label);
        if(sea.Length==0||!Items.TryGetValue(id,out var t)||t.Group!="海岸")return;
        var mask=CoastMask(tmp)[sub];
        var rgb=sea[sub%sea.Length].TileRgba!;
        int left=x-target.OffsetX,top=y-target.OffsetY-level*15,p=0;
        for(int row=0;row<29;row++){
            int margin=2*Math.Abs(14-row);
            for(int col=margin;col<60-margin;col++,p++){
                int alpha=mask[p];
                if(alpha==0)continue;
                int xx=left+col,yy=top+row;
                if((uint)xx>=target.Width||(uint)yy>=target.Height)continue;
                int pos=xx+yy*target.Width;
                if(target.TileLabels![pos]!=label||rgb[p*4+3]==0)continue;
                for(int c=0;c<3;c++){
                    int k=4*pos+c;
                    target.Pixels[k]=(byte)((rgb[p*4+c]*alpha+target.Pixels[k]*(255-alpha)+127)/255);
                }
            }
        }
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
    public BitmapSource Preview(Stamp stamp,int variant=0)
    {
        if(variant==0&&stamp.Icon!=null)return stamp.Icon;
        var t=variant==0?stamp.Tmp:Catalog.GetTileVariant(stamp.Set.Number,stamp.Index,variant)!;
        var parts=Enumerable.Range(0,t.Images.Count).Where(i=>!t.Images[i].IsEmpty)
            .Select(i=>(i,x:i%t.Width,y:i/t.Width,h:t.Images[i].Height)).ToArray();
        var area=Rect.Empty;
        foreach(var p in parts)area.Union(TileBoard.Extent(t.Images[p.i],(p.x-p.y)*30,(p.x+p.y-p.h)*15));
        var page=new IsoTileSurface((int)area.Width,(int)area.Height){OffsetX=(int)area.X,OffsetY=(int)area.Y};
        foreach(var p in parts.OrderBy(q=>q.x+q.y))
            Draw(page,stamp.Id,t,p.i,(p.x-p.y)*30,(p.x+p.y)*15,p.x+p.y,p.h,(ushort)(p.i+1));
        var image=Raster(page);
        if(variant==0)stamp.Icon=image;
        return image;
    }
}