#if NEX_BETA
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

/// <summary>高清地表按视野分块生成，保留原版地形绘制顺序和静态景物。</summary>
internal sealed partial class TemperateView : IDisposable
{
    private const int W = 256, H = 256;
    // The virtual base is fixed for the match. Only supplemental pages may stream.
    private readonly GraphicsQuality _quality = GraphicsQuality.Active;
    private sealed class Cached(Texture image,int factor,long frame)
    {
        public readonly Texture Image=image;
        public readonly int Factor=factor;
        public long Frame=frame;
    }
    private readonly Dictionary<(int X,int Y),Cached> cache = new();
    private readonly Dictionary<(int X,int Y),(int Factor,Task<byte[]> Job)> jobs = new();
    private long bytes, frame;
    private bool failed;
    // A cell overlaps multiple chunks. Store only 8 bytes per reference and share its template.
    private readonly record struct Tile(short Col,short Row,ushort Art,byte Sub,byte Level)
    {
        public int X => (Col-Row)*30-30;
        public int Y => (Col+Row)*15-15;
    }
    private readonly Dictionary<(string Family,TmpFile Tmp,ushort Route,int Base),ushort> _artKeys = new();
    private readonly List<(string Family,TmpFile Tmp)> _templates = new();
    private readonly record struct Sprite(byte[] Pixels, int W, int H, int X, int Y);
    private readonly Dictionary<(int,int),List<Tile>> _tiles = new();
    private readonly Dictionary<(int, int), List<Sprite>> _sprites = new();
    private readonly Palette _palette;
    private readonly Shoreline? _shore;
    private readonly TemperateHd? _atlas;
    private readonly UrbanSurface? _city;
    internal bool RepairGround { get; set; }
    internal bool IsUrban => _city != null && _cliffs?.Lunar!=true;
    private readonly CliffKit? _cliffs;
    private IceCrown? iceCrown;
    internal bool UseCliffTemplate(string family) => _cliffs!=null && _cliffs.Family(family)!=CliffTag.Skip;
    private readonly List<(Palette Mask,int Slant)> _urbanMasks=new();
    internal readonly List<(int X,int Y,int Level,int Slant)> QuayCorners=new();
    internal InlandField? CityBasins;
    private TemperateHd.Transition? transition;
    internal TemperateHd.Transition? Zones => transition;
    public WeatherLabSurface? LabSurface { get; set; }
    internal byte[,]? GeneratedCorners { get; set; }
    internal CliffRamp[] MapRamps { get; set; }=[];
    internal SkirmishLandscape? Landscape {get;set;}
    public static void LinkZones(TemperateView? desert, TemperateView? meadow, TemperateView? snow, int west,int east)
    {
        if(desert==null||meadow==null||snow==null)return;
        desert.transition=meadow.transition=snow.transition=new TemperateHd.Transition(
            desert._atlas!,meadow._atlas!,snow._atlas!,west,east);
    }
    private readonly ConcurrentBag<TemperateHd.Chunk> _scratch = new();
    private readonly ConcurrentBag<TemperateHd.Chunk> _cliffScratch = new();
    private readonly HashSet<(int,int)> _wideCliffs = new();
    private static readonly ConcurrentDictionary<string,Lazy<TemperateHd>> Atlases = new();

    readonly Dictionary<TmpFile,TmpFile> tracks;
    readonly Palette? trackPalette;
    public TemperateView(Palette palette, Shoreline? shore, string climate,Dictionary<TmpFile,TmpFile> tracks,Palette? trackPalette)
    {
        this.tracks=tracks;
        this.trackPalette=trackPalette;
        _palette = palette;
        _shore = shore;
        _cliffs=TemperatePack.Fourth ? CliffArt.Begin(_quality,climate) : null;
        _atlas = ClimateAtlas(climate);
    }

    private static TemperateHd ClimateAtlas(string climate) =>
        Atlases.GetOrAdd(climate,key => new Lazy<TemperateHd>(() =>
            new TemperateHd(Path.Combine(AppContext.BaseDirectory,"Assets",TemperatePack.Folder),key))).Value;

    internal TemperateView(Palette palette, Shoreline shore, bool modern, CliffKit? lunar=null)
    {
        _palette=palette;
        _shore=shore;
        tracks=new();
        _cliffs=lunar ?? CliffArt.Begin(_quality,modern?"ubn":"urb");
        TemperateHd? parks=null;
        try { if(lunar==null)parks=ClimateAtlas("tem"); }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or NotSupportedException
            or ArgumentException or IndexOutOfRangeException or InvalidDataException)
        {
            Console.WriteLine($"City parks: procedural fallback ({e.Message})");
        }
        _city=new UrbanSurface(palette,modern,parks,_cliffs);
    }

    public void Register(string family, TmpFile tmp, MapTileEntry tile, int index=0)
    {
        // 世界投影坐标可为负。为过渡滤波保留 12 像素边界，并纳入崖壁和斜坡扩展。
        ushort route=!IsUrban?(ushort)0:UrbanSurface.RoadPhase(family,index,tile);
        var image = tmp.Images[tile.SubTileIndex];
        if(_cliffs is {Snow:true,Glacier:>0,ModelStrength:>0} &&
            family is ("clifx" or "clifxl" or "mclfx") &&
            image.Height==Nex.Core.TerrainHeight.CliffRise && tile.Level>=image.Height)
            (iceCrown??=new IceCrown(_cliffs)).Add(tile.X,tile.Y,tile.Level);
        int datum=_city!=null && (_cliffs?.Family(family)&CliffTag.Material)==CliffTag.Wall ?
            Math.Clamp(tile.Level-image.Height,0,31):0;
        if (!_artKeys.TryGetValue((family,tmp,route,datum),out var key))
        {
            key=checked((ushort)_templates.Count);
            _templates.Add((family,tmp));
            if(_city!=null)_urbanMasks.Add((_city.Mask(family,index,route,datum),CliffSurface.Slant(family,index+1)));
            _artKeys.Add((family,tmp,route,datum),key);
        }
        var t = new Tile(tile.X,tile.Y,key,tile.SubTileIndex,tile.Level);
        RecordLine(t,family,tmp,image);
        if(_cliffs?.City==true && family.StartsWith("wclif",StringComparison.Ordinal))
        {
            int slant=_urbanMasks[key].Slant;
            _shore?.AlignQuay(t.Col,t.Row,image,slant);
            if(slant!=0 && image is {Height:4,X:0,Y:30} && t.Level>=4)
                QuayCorners.Add((t.Col,t.Row,datum,slant));
        }
        if(TemperatePack.Fourth && family is ("w-a-" or "w-b-" or "w-c-" or "w-d-"))
        {
            if(_cliffs!=null && family is ("w-a-" or "w-b-"))RegisterCurtain(t,tmp,family=="w-a-");
            else RegisterFalls(t,image);
        }
        int left=t.X, top=t.Y-15*tile.Level, right=left+60, bottom=top+30;
        if ((GeneratedCorners ?? LabSurface?.Corners) != null && family == "slope") top -= 15;
        else if(image.HasExtraData)
        {
            var ex=left+image.ExtraX-image.X;
            var ey=top+image.ExtraY-image.Y;
            left=Math.Min(left,ex);
            top=Math.Min(top,ey);
            right=Math.Max(right,ex+Math.Abs(image.ExtraWidth));
            bottom=Math.Max(bottom,ey+Math.Abs(image.ExtraHeight));
        }
        if ((GeneratedCorners ?? LabSurface?.Corners) is {} h && family is ("cliff" or "clifx" or "ovrps" or "ovrpsb" or "prslpe"))
        {
            int baseY=t.Y-15*WeatherLabSlope.At(h,tile.X,tile.Y).Level;
            top=Math.Min(top,baseY-15);
            bottom=Math.Max(bottom,baseY+30);
        }
        bool newCliff=UseCliffTemplate(family);
        if(newCliff && tile.Level>0 && _cliffs!.Settings.SolidContours)
            _contourCells.Add((tile.X,tile.Y));
        bool legacyWide=Ra2Game.HybridEnabled && LabSurface is { IsEarth:false };
        // Register neighbours in the same order so overlap always respects the TMP Z test.
        int border=_cliffs!=null || legacyWide ? CliffKit.Border : 12;
        for(int j=(int)Math.Floor((top-(double)border)/H);j<=(int)Math.Floor((bottom+border-1d)/H);j++)
        for(int i=(int)Math.Floor((left-(double)border)/W);i<=(int)Math.Floor((right+border-1d)/W);i++)
        {
            if(newCliff || legacyWide && family=="cliff") _wideCliffs.Add((i,j));
            if(!_tiles.TryGetValue((i,j),out var list)) _tiles[(i,j)]=list=new();
            list.Add(t);
        }
    }

    // 先将静态树石投影到地面，再按原顺序绘制所有景物。按图像复用投影。
    readonly Dictionary<(int, int), List<Sprite>> _shadows = new();

    private static void IndexSprite(Dictionary<(int, int), List<Sprite>> index, Sprite sprite)
    {
        for (int y = (int)Math.Floor((double)sprite.Y / H); y <= (int)Math.Floor((sprite.Y + sprite.H - 1d) / H); y++)
        for (int x = (int)Math.Floor((double)sprite.X / W); x <= (int)Math.Floor((sprite.X + sprite.W - 1d) / W); x++)
        {
            if (!index.TryGetValue((x,y), out var list)) index[(x,y)] = list = new();
            list.Add(sprite);
        }
    }
    readonly Dictionary<byte[],Sprite> _shadowCache = new();
    public void Scenery(byte[] data, int w, int h, int x, int y, bool casts)
    {
        if(!casts && IsUrban && _city!.ScannedGround && !urbanProjection.ContainsKey(data))
            urbanProjection[data]=IsGroundProjection(data,w,h);
        IndexSprite(_sprites, new Sprite(data,w,h,x,y));
        if(!casts || !_quality.SceneryShadows)return;
        if(!_shadowCache.TryGetValue(data,out var stamp))
            _shadowCache[data]=stamp=Project(data,w,h);
        if(stamp.W>0)IndexSprite(_shadows, stamp with { X=stamp.X+x, Y=stamp.Y+y });
    }
    private static Sprite Project(byte[] data,int width,int height)
    {
        int bottom=-1,top=height;
        for(int y=0;y<height;y++)
        for(int x=0;x<width;x++)
            if(data[(y*width+x)*4+3]>72){bottom=y;top=Math.Min(y,top);break;}
        if(bottom-top<4)return default;
        int h=bottom-top,sw=width+h+12,sh=h/2+13;
        var mask=new float[sw*sh];
        var rgba=new byte[4*sw*sh];
        for(int y=top;y<=bottom;y++)
        for(int x=0;x<width;x++){
            float a=data[(y*width+x)*4+3]/255f;
            if(a==0)continue;
            int z=bottom-y;
            int i=(5+(int)(z*.36f))*sw+x+5+(int)(z*.81f);
            mask[i]=MathF.Max(mask[i],a);
        }
        for(int y=2;y<sh-2;y++)
        for(int x=2;x<sw-2;x++){
            int p=y*sw+x;
            float sum=0;
            for(int v=-2;v<=2;v++)for(int u=-2;u<=2;u++)
                sum+=mask[p+v*sw+u]*(3-Math.Abs(v))*(3-Math.Abs(u));
            rgba[4*p]=18;rgba[4*p+1]=28;rgba[4*p+2]=43;
            rgba[4*p+3]=(byte)Math.Min(148,(sum/81f*109+mask[p]*17)*(1.15f-.28f*y/sh));
        }
        return new Sprite(rgba,sw,sh,-5,bottom-6);
    }

    private byte[] Bake(int left, int top,int factor,byte[]? output = null,byte[]? control=null,System.Threading.CancellationToken cancel=default,byte[]? cliffCover=null,byte[]? faces=null)
    {
        if(volcanicGround!=null)
        {
            if(volcanicGround.ThermalBanks)output??=new byte[8*W*H*factor*factor];
            return volcanicGround.Bake(left,top-volcanicGround.Origin,W,factor,output);
        }
        // Streamed pages have no pinned root. Capture their native silhouette during normal baking.
        var key=(left/W,top/H);
        bool streamed=_virtual==null && _cliffs!=null && _wideCliffs.Contains(key);
        if(streamed)faces=CliffPixels.Allocate(W,H,_cliffs!.Settings.SolidContours);
        byte[] pixels;
        if(_city!=null)
        {
            bool detailed=_cliffs!=null && _wideCliffs.Contains((left/W,top/H));
            int pad=detailed?CliffKit.Border:UrbanSurface.Pad;
            if(_cliffs?.Lunar==true && !detailed)
            {
                pixels=output??new byte[W*H*factor*factor*4];
                Array.Clear(pixels);
                return pixels;
            }
            var mask=new Nex.Engine.Rendering.IsoTileSurface(W+2*pad,H+2*pad);
            foreach(var t in _tiles[(left/W,top/H)])
            {
                var (family,tmp)=_templates[t.Art];
                ushort label=faces!=null && _cliffs!.Settings.SolidContours
                    ? CliffSurface.Label(_cliffs.Family(family),t.Level,tmp,t.Sub) : (ushort)0;
                mask.DrawLabeledTile(tmp,t.Sub,t.X-left+pad,t.Y-top+pad,
                    t.Col+t.Row,t.Level,_urbanMasks[t.Art].Mask,label,materialMask:true);
            }
            if(detailed && _cliffs!.City)
                foreach(var t in _tiles[(left/W,top/H)])
                {
                    int slant=_urbanMasks[t.Art].Slant;
                    if(slant==0)continue;
                    // Use the template origin, independent of which sub-tile touched this chunk.
                    var piece=_templates[t.Art].Tmp.Images[t.Sub];
                    CliffSurface.AlignSlant(mask,t.X-left+pad-piece.X,t.Y-top+pad-piece.Y,
                        t.Level-piece.Height,slant,top-pad);
                }
            if (CityBasins is {} basins && _shore!=null)
            {
                foreach (var t in _tiles[(left/W,top/H)])
                {
                    string family=_templates[t.Art].Family;
                    if (family=="shore" && basins.Get(t.Col,t.Row).Full &&
                        _shore.Patch(t.Col,t.Row) is {} bank)
                        UrbanSurface.ParkBank(mask,t.X-left+pad,t.Y-top+pad,t.Level,bank);
                    else if (family is "green" or "glat" && basins.NextToParkBank(_shore,t.Col,t.Row))
                        UrbanSurface.ParkBank(mask,t.X-left+pad,t.Y-top+pad,t.Level,null);
                }
            }
            // Repair only the native footprint. Kind.Open is an intentional
            // cutout in the rendered city, including ponds and canal channels.
            if(RepairGround)
            {
                if(gaps.TryGetValue(key,out var holes))
                {
                    var clear=gapMask!;
                    foreach(var (x,y) in holes)
                    {
                        int u=x-left+pad,v=y-top+pad;
                        if((uint)u>=mask.Width || (uint)v>=mask.Height)continue;
                        int k=4*(v*mask.Width+u);
                        if(mask.Pixels[k+3]==0)clear.AsSpan(4,4).CopyTo(mask.Pixels.AsSpan(k,4));
                    }
                }
                TerrainGaps.Close(mask);
            }
            pixels=_city.Render(mask,left,top,factor,_quality,output,pad,faces);
        }
        else pixels=BakeClimate(left,top,factor,output,control,cancel,cliffCover,faces);
        cancel.ThrowIfCancellationRequested();
        if(curtains.Count!=0)
        {
            // Higher-resolution city pages still sample the waterfall mask at native centres.
            byte[]? contour=faces?.Length==W*H ? faces : null;
            if(factor!=1 && contour!=null)PaintCurtains(null,left,top,1,contour);
            PaintCurtains(pixels,left,top,factor,factor==1?contour:null);
        }
        if(streamed)StoreFaces(key,faces!);
        return AddSprites(left,top,factor,pixels);
    }

    private byte[] BakeClimate(int left,int top,int factor,byte[]? output,byte[]? control,System.Threading.CancellationToken cancel,byte[]? cliffCover,byte[]? faces)
    {
        cancel.ThrowIfCancellationRequested();
        bool wide=_wideCliffs.Contains((left/W,top/H));
        var pool=wide?_cliffScratch:_scratch;
        if (pool.TryTake(out var chunk)) chunk.Reset(left,top,factor);
        else chunk = new TemperateHd.Chunk(_atlas!,W,H,left,top,_palette,factor,wide?CliffKit.Border:12);
        try
        {
            if(RepairGround) chunk.TrackGround();
            chunk.Cliffs=wide?_cliffs:null;
            chunk.Crown=iceCrown;
            chunk.GeneratedRelief=GeneratedCorners!=null;
            chunk.CliffCover=cliffCover;
            chunk.FaceBits=faces;
            // 生成地图的崖壁 TMP 只覆盖立面，先按共享角点补上背坡与崖顶底层。
            // 沿用常规剧场的后续材质、坡面光照和模板深度测试。
            if (GeneratedCorners is {} relief)
            foreach (var t in _tiles[(left/W,top/H)])
                if (_templates[t.Art].Item1 is "cliff" or "clifx" or "slope" or "ovrps" or "ovrpsb" or "prslpe")
                    chunk.DrawSlope(WeatherLabSlope.At(relief,t.Col,t.Row),t.X,t.Y);
            List<Tile>? walls=null;
            foreach (var t in _tiles[(left/W,top/H)])
            {
                var (family,tmp) = _templates[t.Art];
                if (LabSurface?.Corners is {} corners && family is "slope" or "cliff" or "clifx")
                {
                    chunk.DrawSlope(WeatherLabSlope.At(corners,t.Col,t.Row), t.X,t.Y);
                    if (family is "cliff" or "clifx") (walls??=new()).Add(t);
                    continue;
                }
                chunk.Draw(family,tmp,t.Sub,t.X,t.Y,t.Col+t.Row-(LabSurface?.IsEarth==true ? 2*EarthMap.Center : 0),t.Level,_shore?.Patch(t.Col,t.Row),
                    trackPalette!=null && tracks.TryGetValue(tmp,out var guide) ? guide.Images[t.Sub].TileData : null,trackPalette);
            }
            // 先铺满连续底面，再画真实崖体，避免后画的相邻坡面裁掉崖沿。
            if (walls!=null)
            foreach (var t in walls)
            {
                var (family,tmp) = _templates[t.Art];
                chunk.Draw(family,tmp,t.Sub,t.X,t.Y,t.Col+t.Row-(LabSurface!.IsEarth ? 2*EarthMap.Center : 0),
                    t.Level,null,null,null);
            }
            if(RepairGround) chunk.ResolveGround(gaps.GetValueOrDefault((left/W,top/H)));
            chunk.Mountains = _skirmishMountains;
            chunk.Landscape = Landscape;
            chunk.Survey = survey;
            chunk.GroundCover = _quality.CoverPercent;
            chunk.Geography = Geography;
            if(wide && _cliffs!=null && LabSurface==null)
                foreach(var ramp in MapRamps)chunk.JoinRampEnds(ramp);
            cancel.ThrowIfCancellationRequested();
            var pixels = chunk.Render(out _,_shore is null,transition,LabSurface,output,control,cancel);
            // A ramp can extend into a narrow, soil-only chunk. Use the scene's immutable
            // palette on both sides of the boundary, before object shadows and sprites.
            if(LabSurface!=null)
            {
                foreach(var site in LabSurface.Plateaus)
                    chunk.RampShoulders(pixels,W*factor,H*factor,site.Ramp,_cliffs,fromTemplate:false);
            }
            else if(_cliffs!=null)
            {
                foreach(var ramp in MapRamps)
                    chunk.RampShoulders(pixels,W*factor,H*factor,ramp,_cliffs);
            }
            return pixels;
        }
        finally { chunk.CliffCover=chunk.FaceBits=null;pool.Add(chunk); }
    }

    private byte[] AddSprites(int left,int top,int factor,byte[] pixels)
    {
        // Maintain original registration order within each pass.
        for (int pass = 0; pass < 2; pass++)
        if ((pass == 0 ? _shadows : _sprites).TryGetValue((left / W, top / H), out var visible))
        foreach (var s in visible)
        {
            var x0 = Math.Max(0,s.X-left);
            var y0 = Math.Max(0,s.Y-top);
            var x1 = Math.Min(W,s.X+s.W-left);
            var y1 = Math.Min(H,s.Y+s.H-top);
            if (x0>=x1 || y0>=y1) continue;
            if(pass==1 && urbanProjection.Count!=0 && urbanProjection.TryGetValue(s.Pixels,out bool projected) && projected)
            {
                ReceiveProjection(s.Pixels,s.W,s.H,s.X-left,s.Y-top,pixels,factor,x0,y0,x1,y1);
                continue;
            }
            for (var y=y0; y<y1; y++)
            for (var x=x0; x<x1; x++)
            {
                var p = 4*((y+top-s.Y)*s.W+x+left-s.X);
                var alpha = s.Pixels[p+3];
                if(pass==0 && LabSurface!=null)alpha=(byte)MathF.Round(alpha*LabSurface.CastOpacity);
                if (alpha==0) continue;
                for (var j=0; j<factor; j++)
                for (var i=0; i<factor; i++)
                {
                    var q = 4*((y*factor+j)*W*factor+x*factor+i);
                    for (var k=0; k<3; k++)
                        pixels[q+k] = (byte)((s.Pixels[p+k]*alpha + pixels[q+k]*(255-alpha)+127)/255);
                }
            }
        }
        return pixels;
    }
    private void Upload((int X,int Y) key,int factor,byte[] pixels)
    {
        Drop(key);
        var image=MakeSurface(factor,pixels);
        cache[key]=new Cached(image,factor,frame);
        bytes+=pixels.Length;
    }
    private Texture MakeSurface(int factor,byte[] pixels)
    {
        int side=W*factor;
        var image=volcanicGround?.ThermalBanks==true
            ?Texture.FromLinearGround(side,2*side,pixels):Texture.FromGround(side,side,pixels);
        if (_atlas!=null && _city==null && volcanicGround==null) image.Styled(SceneMaterial.Ground);
        return image;
    }

    private Task<Dictionary<(int X,int Y),byte[]>>? _initial;

    private int _initialFactor;

    internal static int TargetFactor(float zoom, int limit) =>
        Math.Min(limit, zoom > 2.08f ? TemperateHd.Scale : zoom > 1.08f ? 2 : 1);

    private (int X0,int Y0,int X1,int Y1,int Factor) Bounds(float x,float y,float zoom,int width,int height)
    {
        float size=W*zoom;
        int factor=TargetFactor(zoom,_quality.TerrainFactor);
        return ((int)MathF.Floor(-x/size),(int)MathF.Floor(-y/size),
            (int)MathF.Floor((width-x)/size),(int)MathF.Floor((height-y)/size),factor);
    }

    // 地块与静态景物登记完毕后，趁窗口线程加载单位时准备首屏像素。后台不接触显卡资源。
    public void PrepareFirstView(float x,float y,float zoom,int width,int height)
    {
        if (CanUseVirtualGround) return;
        if(frame!=0 || _initial!=null)return;
        var (x0,y0,x1,y1,factor)=Bounds(x,y,zoom,width,height);
        if(volcanicGround!=null){PrepareBanks(x0,y0,x1,y1,factor);return;}
        if((long)(x1-x0+1)*(y1-y0+1)*W*H*factor*factor*TileBytes>Math.Min(96,_quality.CacheMiB)*MiB)return;
        var keys=new List<(int X,int Y)>();
        for(int j=y0;j<=y1;j++)
        for(int i=x0;i<=x1;i++)
            if(_tiles.ContainsKey((i,j)))keys.Add((i,j));
        if(keys.Count==0)return;
        _initialFactor=factor;
        _initial=Task.Run(() =>
        {
            var images=new byte[keys.Count][];
            Parallel.For(0,keys.Count,new ParallelOptions { MaxDegreeOfParallelism=3 },i=>{
                var key=keys[i];
                images[i]=Bake(key.X*W,key.Y*H,factor);
            });
            var ready=new Dictionary<(int,int),byte[]>(keys.Count);
            for(int i=0;i<keys.Count;i++)ready.Add(keys[i],images[i]);
            return ready;
        });
    }

    // 开局只准备首屏。后续平移和缩放异步补块，保留已加载的地面直到新层级就绪。
    private void FirstView(int x0,int y0,int x1,int y1,int factor)
    {
        var keys=new List<(int X,int Y)>();
        for(int j=y0;j<=y1;j++)
        for(int i=x0;i<=x1;i++)
            if(_tiles.ContainsKey((i,j)))keys.Add((i,j));
        // 开局镜头可能因地图单位、缩放或窗口尺寸改变。只复用相同分辨率和坐标的块。
        var pending=_initial;
        _initial=null;
        Dictionary<(int X,int Y),byte[]>? ready=null;
        if(pending!=null && factor==_initialFactor)
        {
            try { ready=pending.Result; }
            catch(AggregateException ex) { Console.WriteLine(ex); } // 原同步路径仍可重试。
        }
        var pixels=new byte[keys.Count][];
        Parallel.For(0,keys.Count,new ParallelOptions { MaxDegreeOfParallelism=6 },i=>{
            var key=keys[i];
            pixels[i]=ready!=null && ready.TryGetValue(key,out var image) ? image : Bake(key.X*W,key.Y*H,factor);
        });
        for(int i=0;i<keys.Count;i++)Upload(keys[i],factor,pixels[i]);
    }

    public void Draw(SpriteRenderer renderer,float x,float y,float zoom,int width,int height)
    {
        if (failed || _tiles.Count==0) return;
        if(frame==0 && volcanicGround!=null)PrepareFirstView(x,y,zoom,width,height);
        frame++;
        var (x0,y0,x1,y1,factor)=Bounds(x,y,zoom,width,height);
        try
        {
            if (_virtual != null)
            {
                DrawVirtual(renderer,x,y,zoom,width,height);
                return;
            }
            if(frame==1 && volcanicGround!=null)FinishBanks(factor);
            else if (frame==1) FirstView(x0,y0,x1,y1,factor);
            else if(_city!=null) CompleteUrbanView(x0,y0,x1,y1,factor);
            StreamGround(renderer,x,y,zoom,x0,y0,x1,y1,factor);
        }
        catch (AggregateException ex)
        {
            Console.Error.WriteLine(ex);
            failed=true;
            Dispose();
        }
    }

    // On a city map, never show the legacy unshaded base during a pan.
    private void CompleteUrbanView(int x0,int y0,int x1,int y1,int factor)
    {
        List<(int X,int Y)>? missing=null;
        for(int j=y0;j<=y1;j++)
        for(int i=x0;i<=x1;i++)
        {
            var key=(i,j);
            if(!_tiles.ContainsKey(key) || cache.TryGetValue(key,out var item) && item.Factor==factor)continue;
            (missing??=new()).Add(key);
        }
        if(missing==null)return;
        var ready=new byte[missing.Count][];
        var pending=new (int Factor,Task<byte[]> Job)[missing.Count];
        for(int i=0;i<missing.Count;i++)jobs.Remove(missing[i],out pending[i]);
        Parallel.For(0,missing.Count,new ParallelOptions{MaxDegreeOfParallelism=6},i=>{
            var (x,y)=missing[i];
            var (level,job)=pending[i];
            if(job!=null && level!=factor)SurfacePool(level).Return(job.Result);
            ready[i]=level==factor?job!.Result:Bake(x*W,y*H,factor);
        });
        for(int i=0;i<missing.Count;i++)
        {
            Upload(missing[i],factor,ready[i]);
            if(pending[i].Factor==factor)SurfacePool(factor).Return(ready[i]);
        }
    }

    private void Drop((int,int) key)
    {
        if(volcanicGround!=null)EndBankFade(key);
        if(!cache.Remove(key,out var c))return;
        bytes-=4*c.Image.Width*c.Image.Height;
        c.Image.Dispose();
    }
    public void Dispose()
    {
        DisposeBankPages();
        _virtual?.Dispose();
        _virtual=null;
        foreach(var c in cache.Values)c.Image.Dispose();
        cache.Clear();
        foreach (var (factor,task) in jobs.Values)
            _ = task.ContinueWith(t => {
                if (t.IsCompletedSuccessfully) SurfacePool(factor).Return(t.Result);
                else _ = t.Exception;
            }, TaskScheduler.Default);
        jobs.Clear();
        _initial=null;
        bytes=0;
    }
}
#endif
