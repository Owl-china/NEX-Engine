#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Formats;
using AssetRipper.TextureDecoder.Bc;
using AssetRipper.TextureDecoder.Rgb.Formats;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private static readonly string FieldPath = Path.Combine(AppContext.BaseDirectory, "Assets", "GroundV3", "FieldArt");
    private static readonly bool FieldEnabled = Environment.GetEnvironmentVariable("NEX_FIELD_ART") != "0"
        && Directory.Exists(FieldPath);
    // 全部自然对象共用一套主体。关闭细节时在加载期缩小。
    private static readonly bool DetailAvailable = Environment.GetEnvironmentVariable("NEX_FIELD_DETAIL") != "0";
    internal static bool UseFieldDetail(GraphicsQuality quality) => quality.FieldDetail && DetailAvailable;
    private static bool DetailEnabled => UseFieldDetail(GraphicsQuality.Active);
    private static DecodedImage? DetailImage(string folder, string name, int width, int height)
        => DetailEnabled ? GraphicsQuality.Active.FieldVariant<DecodedImage>(level =>
            FieldImage(level == QualityLevel.Ultra ? "Ultra/" + folder : "Detail/" + folder,
                name, width, height)) : null;

    private readonly Dictionary<string, DecorationSprite?> _mapArt = new(StringComparer.OrdinalIgnoreCase);
    private readonly Texture?[] _baseGems = new Texture?[3];
    private readonly Texture?[] _minerals = new Texture?[48];
    private int _oreVisualFull = GameWorld.OrePerCell, _gemVisualFull = GameWorld.OrePerCell*2;

    private static DecodedImage? FieldImage(string folder, string name, int width, int height)
        => FieldImage(folder,name,width,height,out _);

    private static DecodedImage? FieldImage(string folder,string name,int width,int height,
        out Bc7Dds? compressed)
    {
        compressed=null;
        if (!FieldEnabled) return null;
        var path = Path.Combine(FieldPath, folder, name + ".png");
        var dds = Bc7Dds.ForPng(path);
        if (dds!=null && dds.Width==width && dds.Height==height)
        {
            // The CPU also needs the silhouette for cropping, baked shadows and shoreline masks.
            Bc7.Decompress<ColorRGBA<byte>,byte>(dds.Blocks(0),dds.Width,dds.Height,out byte[] rgba);
            compressed=dds;
            return new DecodedImage(dds.Width,dds.Height,rgba);
        }
        if (!File.Exists(path)) return null;
        try
        {
            var image = PngDecoder.Decode(path);
            if (image.Width == width && image.Height == height) return image;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException)
        {
            Console.WriteLine($"地形对象 {path} 读取失败。{ex.Message}");
        }
        return null;
    }

    // 城市双栏图的左栏仍用于城市场景，右栏和自然剧场共用。
    // 其余对象只需读取独立投影。全部自然画质共用同一个新版主体。
    private (DecodedImage Body, DecodedImage Shadow)? FieldLayers(string folder,string name,int w,int h)
        => FieldLayers(folder,name,w,h,_naturalArt,DetailEnabled);

    internal static (DecodedImage Body, DecodedImage Shadow)? FieldLayers(
        string folder,string name,int w,int h,bool natural,bool detail)
    {
        bool shared = folder switch
        {
            "tem" => !name.StartsWith("rock",StringComparison.Ordinal) ||
                (int.TryParse(name.AsSpan(4),out int id) && id<=5),
            "nature" => name.Length>=2 && int.TryParse(name.AsSpan(0,2),out int kind) && kind<=10,
            "plants" => name.StartsWith("tem_",StringComparison.Ordinal) &&
                !name.Contains("_talus_",StringComparison.Ordinal),
            _ => false
        };
        DecodedImage? sheet = shared ? FieldImage(folder,name,w*2,h) : null;
        DecodedImage Column(int offset)
        {
            var pixels = new byte[w*h*4];
            if (sheet is { } pair)
                for (int row=0;row<h;row++)
                    Buffer.BlockCopy(pair.Rgba,(row*2+offset)*w*4,pixels,row*w*4,w*4);
            return new DecodedImage(w,h,pixels);
        }

        DecodedImage? body;
        if (natural)
        {
            // 28 号仙人掌在温带和沙漠共用同一张本体。
            string material = folder=="tem" && name=="tree28" ? "des" : folder;
            // 常温灌木与城市共用投影。新版只覆盖自然场景主体，缺图时沿用共用素材。
            body = material=="plants" && name.StartsWith("tem_bush_",StringComparison.Ordinal)
                ? FieldImage("Ultra/tem",name,w*2,h*2) : null;
            body ??= FieldImage("Ultra/"+material,name,w*2,h*2);
            if (body==null) return null;
        }
        else
        {
            if (sheet==null) return null;
            // 城市高档花草继续使用共用主体。
            string tier = folder=="plants" ? "Ultra/" : "Detail/";
            // 城市的树也能成为伪装载体。各档从同一棵源树裁剪，避免树种、锚点或轮廓随画质变化。
            bool tree = folder=="tem" && name.StartsWith("tree",StringComparison.Ordinal);
            body = detail || tree && DetailAvailable ? FieldImage(tier+folder,name,w*2,h*2) : null;
            body ??= Column(0);
        }
        // 覆雪不会改变石头投影，三境坡脚碎石也共用轮廓。
        string maskFolder = folder=="sno" && name.StartsWith("rock",StringComparison.Ordinal) &&
            int.TryParse(name.AsSpan(4),out int rock) && rock<=5 ? "des" : folder;
        string maskName = folder=="plants" && name.Contains("_talus_",StringComparison.Ordinal)
            ? "tem"+name[3..] : name;
        var shadow = shared ? Column(1) : FieldImage("Shadows/"+maskFolder,maskName,w,h)
            ?? new DecodedImage(w,h,new byte[w*h*4]);
        return (body.Value,shadow);
    }

    // 投影和裁剪始终位于 2× 坐标系，树根在 (104,98)，岩石在 (56,86)。
    private DecorationSprite? FieldDecoration(string name, string extension)
    {
        if (!FieldEnabled) return null;
        bool rock = name.StartsWith("trock", StringComparison.OrdinalIgnoreCase);
        int prefix = rock ? 5 : 4;
        if (name.Length != prefix + 2 || !int.TryParse(name.AsSpan(prefix), out int id)) return null;
        if (!rock && !name.StartsWith("tree", StringComparison.OrdinalIgnoreCase)) return null;
        string climate = extension switch { ".sno" => "sno", ".des" => "des", _ => "tem" };
        string stem = (rock ? "rock" : "tree") + id.ToString("D2");
        if (FieldLayers(climate,stem,rock?224:416,rock?240:256) is not { } layers) return null;
        var decoded=DecodeFieldSprite(layers.Body,layers.Shadow,false,rock ? SceneMaterial.Stone : SceneMaterial.Foliage);
        if(decoded!=null && GraphicsQuality.Active.SceneryShadows && extension is (".tem" or ".sno" or ".des"))
            RootContact(decoded,climate,id,!rock);
        return decoded;
    }

    private DecorationSprite? DecodeFieldSprite(DecodedImage source,DecodedImage mask,bool groundCover,SceneMaterial material)
        => DecodeFieldSprite(source,mask,groundCover,material,_landscape,_naturalArt,DetailEnabled);

    internal static DecorationSprite? DecodeFieldSprite(DecodedImage source,DecodedImage mask,bool groundCover,
        SceneMaterial material,LandscapeRules landscape,bool natural,bool detail)
    {
        bool treeShadow = mask.Width==416;
        int half=mask.Width, root=treeShadow?98:86, ratio=source.Width/half;
        int left=half/2, top=root*2, bottom=(root+6)*2;
        // 先根据统一的完整轮廓裁剪，再决定上传分辨率。切换画质不会挪动锚点。
        void Include(DecodedImage layer,int divisor)
        {
            for (int y=0;y<layer.Height;y++)
            for (int x=0;x<layer.Width;x++)
            {
                if (layer.Rgba[(y*layer.Width+x)*4+3]<3) continue;
                int col=x/divisor;
                left=Math.Min(left,Math.Min(col,half-1-col));
                top=Math.Min(top,y/divisor);
                bottom=Math.Max(bottom,y/divisor);
            }
        }
        Include(mask,1);
        Include(source,ratio);
        if (left==half/2) return null;
        left=Math.Max(0,left/2-1)*2;
        top=Math.Max(0,top/2-1)*2;
        int w=half-2*left,h=Math.Min(mask.Height,(bottom/2+2)*2)-top;
        byte[] Crop(DecodedImage layer,int factor)
        {
            int stride=w*factor*4;
            var pixels=new byte[stride*h*factor];
            for(int y=0;y<h*factor;y++)
                Buffer.BlockCopy(layer.Rgba,((y+top*factor)*layer.Width+left*factor)*4,pixels,y*stride,stride);
            return pixels;
        }
        var body=Crop(source,ratio);
        var shadow=Crop(mask,1);
        landscape.ScaleShadow(shadow, treeShadow ? BuildingShadowAlpha : 1f);
        bool tree=treeShadow && !groundCover && material==SceneMaterial.Foliage;
        PixelCoverage? sourceMask=null;
        if (ratio==2 && !detail && (natural || tree))
        {
            if(tree) sourceMask=new PixelCoverage(w*ratio,h*ratio,body);
            body=HalfFieldBody(body,w,h);
            ratio=1;
        }
        return new DecorationSprite(body,shadow,w/2,h/2,root+6-top/2,2,2*ratio)
        {
            IsGroundCover=groundCover,
            DisguiseMask=sourceMask,
            Material=natural ? material : SceneMaterial.None
        };
    }

    // 入图时只缩一次。以透明度加权，避免透明背景污染细叶边缘。
    internal static byte[] HalfFieldBody(byte[] source,int width,int height)
    {
        var result=new byte[width*height*4];
        int stride=width*8;
        for(int y=0;y<height;y++)
        for(int x=0;x<width;x++)
        {
            int i=y*2*stride+x*8, dst=(y*width+x)*4;
            int a=source[i+3],b=source[i+7],c=source[i+stride+3],d=source[i+stride+7];
            int sum=a+b+c+d;
            if (sum==0) continue;
            result[dst+3]=(byte)((sum+2)/4);
            for(int k=0;k<3;k++)
                result[dst+k]=(byte)((source[i+k]*a+source[i+4+k]*b+
                    source[i+stride+k]*c+source[i+stride+4+k]*d+sum/2)/sum);
        }
        return result;
    }


    // 原地图 [Terrain] 中的非树石对象。仅匹配已知编号，其他类型继续走原版 SHP。
    private DecorationSprite? SceneryDetail(string type, bool winter)
    {
        if (type.Length < 3 || !char.IsAsciiDigit(type[^1]) || !char.IsAsciiDigit(type[^2]))
            return null;
        string id = type.ToUpperInvariant();
        if (id[..^2] is not ("LT_GEN" or "LT_SGN" or "LT_EUR" or "SIGN" or "POLE" or "TRFF"
            or "SPKR" or "TIBTRE" or "HDSTN")) return null;
        var sheet = DetailImage("scenery", winter ? "winter_" + id : id, 448, 480);
        // LT_EUR uses a full-height source canvas. Keep the same street scale when
        // the detail tier or sheet is unavailable. Do not change the original map cell.
        if (id is "LT_EUR01" or "LT_EUR02" &&
            (_theater == TheaterProfile.Urban || _theater == TheaterProfile.NewUrban) &&
            Environment.GetEnvironmentVariable("NEX_CIVIC_HD") != "0")
        {
            if (sheet is { } hd)
                return new DecorationSprite(hd.Rgba, new byte[56 * 60 * 4], 56, 60, 53, 1, 8);
            var lamp = CivicMesh.Build(CivicMesh.Streetscape["CIVILAMP"], GraphicsQuality.Active);
            return new DecorationSprite(lamp.Pixels, new byte[lamp.W * lamp.H * 4],
                lamp.W, lamp.H, TileHeight - 6 - lamp.Y, 1, lamp.Scale);
        }
        // Static map decorations have no baked projection in this path.
        return sheet is { } art
            ? new DecorationSprite(art.Rgba, new byte[112 * 120 * 4], 112, 120, 92, 1, 4)
            : null;
    }

    // 原版地图的静态树石只参与绘制，不改变地图上的可通行格和可建造区域。
    private bool QueueMapArt(string type, int x, int y)
    {
        // Never bake a harvestable cell into the permanent terrain, even with optional art off.
        if (type.StartsWith("GEM", StringComparison.OrdinalIgnoreCase)) return true;
        if (type.StartsWith("TIB", StringComparison.OrdinalIgnoreCase)
            && !type.StartsWith("TIBTRE", StringComparison.OrdinalIgnoreCase)) return true;
        if (!FieldEnabled || _launchMode == "riverbank") return false;
        if (!_mapArt.TryGetValue(type, out var sprite))
        {
            sprite = FieldDecoration(type, _theater.Extension)
                ?? SceneryDetail(type, _theater == TheaterProfile.Snow);
            if (sprite != null && type.StartsWith("TREE", StringComparison.OrdinalIgnoreCase)) sprite.Sways = true;
            _mapArt.Add(type, sprite);
        }
        if (sprite == null) return false;
        var (sx, sy) = TerrainCanvasPosition(x, y);
        _decorations.Add((sprite, sx + TileWidth / 2 - sprite.Width / 2,
            sy + TileHeight - 6 - sprite.BaseRow - TileLevelAtCell(x, y) * (TileHeight / 2), x, y));
        return true;
    }

    // 只对自动生成的景物选种，原图 [Terrain] 仍按编号读取。
    private int ClimateTree(int x, int y, int zone, int count, int index)
    {
        if (!FieldEnabled || count != 28) return index;
        if (_zoneTheaters[zone] == TheaterProfile.Snow)
            return index < 15 && (index % 3 != 0) ? 19 + index % 9 : index;
        if (_zoneTheaters[zone] != TheaterProfile.Temperate) return index;
        bool island = IsPalmZone(x,y);
        if (island) return index < 9 || index == 27 ? 19 + index % 5 : index;
        // 内陆的 20~24 号棕榈和 28 号仙人掌换为针叶、灌木和阔叶。
        return index switch { 19 or 20 or 21 => index + 5, 22 => 4, 23 => 15, 27 => 6, _ => index };
    }

    private void LoadMinerals(Ra2AssetLibrary? library = null)
    {
        var row=BattleRules.Active?.Row("NexMineralMap");
        _oreVisualFull=row?.Int("OrePerCell",GameWorld.OrePerCell,1,100000) ?? GameWorld.OrePerCell;
        _gemVisualFull=row?.Int("GemsPerCell",GameWorld.OrePerCell*2,1,100000) ?? GameWorld.OrePerCell*2;
        // All quality levels need a distinct gem marker, including when field art is disabled.
        if (library!=null && (library.LoadShp("gem01"+_theater.Extension) ?? library.LoadShp("gem01.tem"))
            is { Frames.Count: >0 } gemShp &&
            (library.LoadPalette(_theater.ResourcePalette) ?? library.LoadPalette("temperat.pal")) is {} palette)
        {
            for (int i=0;i<_baseGems.Length;i++)
            {
                var frame=gemShp.Frames[Math.Min(gemShp.Frames.Count-1,i*5+1)];
                _baseGems[i]=Texture.FromPixels(gemShp.CanvasWidth,gemShp.CanvasHeight,
                    palette.Blit(frame.Pixels,frame.Width,frame.Height,gemShp.CanvasWidth,gemShp.CanvasHeight,frame.X,frame.Y));
            }
        }
        if (!FieldEnabled) return;
        bool hasGems=false;
        foreach (var cell in _world.OreCells())
            if (_world.IsGemCell(cell.X,cell.Y)) { hasGems=true; break; }
        string? localOre = _naturalArt && _theater.Extension is (".tem" or ".sno" or ".des")
            ? "ore/" + _theater.Extension[1..] : null;
        int climateCount = 0, compressedCount = 0;
        var material = localOre!=null ? SceneMaterial.Ore : SceneMaterial.None;
        // Ore has neither a CPU shadow mask nor a picking silhouette. Upload BC7
        // directly. Both sizes come from the same climate-specific deposit.
        Texture? Deposit(string folder,string stem,int size)
        {
            var dds=Bc7Dds.ForPng(Path.Combine(FieldPath,folder,stem+".png"),size,size);
            if(dds!=null)
            {
                compressedCount++;
                return SceneTextures.Body(dds,material);
            }
            return FieldImage(folder,stem,size,size) is { } image
                ? SceneTextures.Body(image.Width,image.Height,image.Rgba,material) : null;
        }
        for (int i = 0; i < _minerals.Length; i++)
        {
            bool gem = i >= 24;
            if (gem && !hasGems) break;
            var name = (gem ? "gem" : "gold") + (i % 24).ToString("D2");
            if (localOre != null)
            {
                var deposit=DetailEnabled ? Deposit("Ultra/"+localOre,name,240) : null;
                deposit??=Deposit(localOre,name,120);
                _minerals[i]=deposit;
                if (deposit!=null) climateCount++;
                continue;
            }
            // 城市和月面继续使用各自原有的通用矿床。
            _minerals[i]=(DetailEnabled ? Deposit("Detail/ore",name,240) : null) ?? Deposit("ore",name,120);
        }
        if (localOre != null) Console.WriteLine($"Field {localOre} {climateCount} local sprites, {compressedCount} BC7");
    }

    private Texture MineralAt(int x, int y, int amount, int stage)
    {
        // Same seed across density changes. Gameplay, not the decoration list, owns the type.
        bool gem = _world.IsGemCell(x,y);
        int variant = (int)(Hash01(x * 47 + 11, y * 79 + 31) * 8);
        int full=gem ? _gemVisualFull : _oreVisualFull;
        int density=full==GameWorld.OrePerCell ? stage : amount*100L>=65*full ? 2 : amount*100L>=30*full ? 1 : 0;
        return _minerals[(gem ? 24 : 0) + 3 * variant + density] ??
            (gem ? _baseGems[density] : null) ?? _oreTiles[density];
    }

    private void ReleaseFieldArt()
    {
        foreach (var sprite in _mapArt.Values)
        {
            sprite?.BodyTexture?.Dispose();
            sprite?.ShadowTexture?.Dispose();
        }
        _mapArt.Clear();
        foreach (var texture in _baseGems) texture?.Dispose();
        Array.Clear(_baseGems);
        foreach (var texture in _minerals) texture?.Dispose();
        Array.Clear(_minerals);
        foreach (var texture in _oreTiles) texture.Dispose();
        _oreTiles = Array.Empty<Texture>();
    }
}
#endif
