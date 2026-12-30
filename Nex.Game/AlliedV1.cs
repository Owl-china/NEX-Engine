#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Rendering;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // 贴图用 2x，所有尺寸、锚点和建造图集按游戏的 1x 逻辑像素记录。
    private sealed record V1Layout(int X, int Y, int W, int H, int PadX, int PadY,
        int Count, int Columns, int Bw, int Bh, int Sw, int Sh)
    {
        public int Left(BuildingArt art) => art.CanvasWidth/2 + X;
        public int Top(BuildingArt art) => art.CanvasHeight/2 - TileHeight/2 + Y;
    }

    private readonly bool _drawV1 = Environment.GetEnvironmentVariable("NEX_ALLIED_V1") != "0";

    private static readonly string V1Root = Path.Combine(AppContext.BaseDirectory, "Assets", "AlliedV1");
    private readonly Dictionary<string, V1Layout> _v1Layout = ReadV1Layout();
    private readonly Dictionary<(string Id, string Climate, bool Red), V1Sprite?> _v1Sprites = new();

    private static Dictionary<string, V1Layout> ReadV1Layout()
    {
        var path = Path.Combine(V1Root, "layout.json");
        if (!File.Exists(path))
            return new();
        try { return JsonSerializer.Deserialize<Dictionary<string,V1Layout>>(File.ReadAllBytes(path)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"AlliedV1: {e.Message}");
            return new();
        }
    }

    // V1 只匹配同一建筑的资源编号。机枪塔继续走原有绘制。
    private static string? V1Id(string type) => type switch
    {
        BuildingCatalog.ConstructionYard => "GACNST",
        BuildingCatalog.PowerPlant => "GAPOWR",
        BuildingCatalog.Refinery => "GAREFN",
        BuildingCatalog.Barracks => "GAPILE",
        BuildingCatalog.WarFactory => "GAWEAP",
        BuildingCatalog.Airfield => "GAAIRC",
        BuildingCatalog.BattleLab => "GATECH",
        BuildingCatalog.WeatherControl => "GAWEAT",
        BuildingCatalog.ServiceDepot => "GADEPT",
        BuildingCatalog.OrePurifier => "GAOREP",
        BuildingCatalog.RobotControlCenter => "GAROBO",
        BuildingCatalog.SpySat => "GASPYSAT",
        BuildingCatalog.GapGenerator => "GAGAP",
        BuildingCatalog.Chronosphere => "GACSPH",
        BuildingCatalog.NavalYard => "GAYARD",
        BuildingCatalog.Pillbox => "GAPILL",
        BuildingCatalog.ConcreteWall => "GAWALL",
        BuildingCatalog.PrismTower => "ATESLA",
        BuildingCatalog.GrandCannon => "GTGCAN",
        BuildingCatalog.Patriot => "NASAM",
        _ => null
    };

    private string V1Climate(int x, int y) => FootZone(x,y) switch
    {
        "sno" => "Snow",
        "des" => "Desert",
        _ => "Temperate"
    };

    private static DecodedImage ReadV1Image(string path, int width, int height, bool red)
    {
        var image = PngDecoder.Decode(path);
        if (image.Width != width || image.Height != height) throw new InvalidDataException(path);
        if (!red) return image;
        // V1 已烘焙蓝漆。只在敌方交换蓝漆的色相，保留钢灰、金色、玻璃与透明通道。
        var p = image.Rgba;
        for (int i = 0; i < p.Length; i += 4)
        {
            int r = p[i], g = p[i+1], b = p[i+2];
            if (p[i+3] == 0 || b <= r || b <= g) continue;
            float mask = Math.Clamp((b-r-0.22f*b-5)/17f,0f,1f) *
                         Math.Clamp((b-g-0.10f*b)/10f,0f,1f);
            p[i] = (byte)MathF.Round(r+(b-r)*mask);
            p[i+1] = (byte)MathF.Round(g+(r-g)*mask*.68f);
            p[i+2] = (byte)MathF.Round(b+(r-b)*mask);
        }
        return image;
    }

    private static Texture V1Upload(DecodedImage img) => Texture.FromPixels(img.Width,img.Height,img.Rgba);
    private static Texture V1Body(DecodedImage img) =>
        SceneTextures.Body(img.Width,img.Height,img.Rgba,SceneMaterial.Metal);

    private sealed class V1Sprite : IDisposable
    {
        public readonly string Id;
        public readonly V1Layout Layout;
        public readonly Texture Body, Shadow;
        private readonly V1PickArt _pick;
        public PixelCoverage? BodyMask => _pick.BodyMask;
        private readonly string _path;
        private readonly bool _red;
        private bool _tried;
        public Texture? Motion, Cast, Dark;
        public int MotionScale { get; private set; } = 1;
        public float LastDraw;
        public long AtlasBytes => Motion is {} a && Cast is {} b
            ? 4L * (a.Width * a.Height + b.Width * b.Height) : 0;

        public V1Sprite(string path, V1Layout layout, bool red, V1PickArt pick)
        {
            _pick = pick;
            Id = Path.GetFileName(path);
            Layout = layout;
            _path = path;
            _red = red;
            var image = ReadV1Image(path+".png",layout.W*2,layout.H*2,red);
            var shadow = PngDecoder.Decode(path+".shadow.png");
            pick.Remember(".png", image, 2);
            var _alpha = new byte[layout.W*layout.H];
            for (int y=0; y<layout.H; y++)
            for (int x=0; x<layout.W; x++)
            {
                int p = 4*(y*2*image.Width+x*2)+3, q = p+4*image.Width;
                _alpha[y*layout.W+x] = Math.Max(Math.Max(image.Rgba[p],image.Rgba[p+4]),
                                                 Math.Max(image.Rgba[q],image.Rgba[q+4]));
            }
            Body = V1Body(image);
            Shadow = V1Upload(shadow);
            if (layout.Count > 0)
            {
                var mask = new byte[_alpha.Length*4];
                for (int i=0; i<_alpha.Length; i++) mask[i*4+3]=_alpha[i];
                Dark = Texture.FromPixels(layout.W,layout.H,mask);
            }
        }
        // 原版 SHP 的投影原点在画布中心上方半格，沿用原引擎的坡道尖点和地形高度。
        public int Left(BuildingArt art) => Layout.Left(art);
        public int Top(BuildingArt art) => Layout.Top(art);
        public Texture? Aim;
        private bool _aimTried;
        public bool LoadAim(int pad)
        {
            if (_aimTried) return Aim!=null;
            _aimTried=true;
            try
            {
                var image=ReadV1Image(_path+".aim.png",(Layout.W+2*pad)*16,(Layout.H+2*pad)*8,_red);
                _pick.Remember(".aim.png",image,2);
                Aim=V1Body(image);
                return true;
            }
            catch(Exception ex) when(V1AssetError(ex))
            {
                Console.Error.WriteLine(ex.Message);
                return false;
            }
        }
        public bool LoadMotion()
        {
            if (_tried) return Motion != null && Cast != null;
            _tried = true;
            var m = Layout;
            if (m.Count <= 0 || m.Columns <= 0) return false;
            try
            {
                int rows = (m.Count + m.Columns - 1) / m.Columns;
                // 帧坐标是逻辑像素。高清主体与独立软投影各自使用实际采样尺寸。
                var hd = _path+".body2x.atlas.png";
                MotionScale = File.Exists(hd) ? 2 : 1;
                var frames = ReadV1Image(MotionScale==2 ? hd : _path+".body.atlas.png",
                    m.Columns*m.Bw*MotionScale,rows*m.Bh*MotionScale,_red);
                var shadows = ReadV1Image(_path+".shadow.atlas.png",m.Columns*m.Sw,rows*m.Sh,false);
                _pick.Remember(MotionScale==2 ? ".body2x.atlas.png" : ".body.atlas.png",frames,MotionScale);
                Motion = V1Body(frames);
                Cast = V1Upload(shadows);
                return true;
            }
            catch (Exception e) when (V1AssetError(e))
            {
                Console.Error.WriteLine($"AlliedV1: {_path}: {e.Message}");
                return false;
            }
        }
        public void Dispose()
        {
            ReleaseMotion();
            Body.Dispose(); Shadow.Dispose(); Dark?.Dispose();
            Aim?.Dispose();
        }
        public void ReleaseMotion()
        {
            Motion?.Dispose(); Cast?.Dispose();
            Motion = Cast = null;
            _tried = false;
        }
    }

    private static bool V1AssetError(Exception e) =>
        e is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException;

    private V1Sprite? V1For(string type,int owner,int x,int y)
    {
        if (!_drawV1 || V1Id(type) is not {} id || !_v1Layout.TryGetValue(id,out var layout)) return null;
        string climate = V1Climate(x,y);
        bool red = owner == EnemyOwner;
        var key = (id,climate,red);
        if (_v1Sprites.TryGetValue(key,out var found)) return found;
        string path = Path.Combine(V1Root,climate,id);
        try { return _v1Sprites[key] = new V1Sprite(path,layout,red,PickArt(id,climate)); }
        catch (Exception e) when (V1AssetError(e))
        {
            Console.Error.WriteLine($"AlliedV1: {path}: {e.Message}");
            return _v1Sprites[key] = null;
        }
    }

    private void ReleaseV1()
    {
        foreach (var sprite in _v1Sprites.Values) sprite?.Dispose();
        _v1Sprites.Clear();
        _pickArt.Clear();
        ReleaseV1Idle();
        ReleaseFootings();
    }

    private void DrawV1(V1Sprite sprite, float x, float y, float alpha, int tx, int ty, Structure? structure = null, bool? ground = null)
    {
        var m = sprite.Layout;
        // 建造预览一次画全，实景分地面与楼体两遍。
        if (ground != false)
        {
            var edge = FootTexture(sprite,tx,ty,x,y);
            DrawFoot(edge,m,x,y,alpha,false);
            var shadow = sprite.Shadow;
            if (ground == true)
                DrawStructureCast(shadow,x-12*Zoom,y-12*Zoom,shadow.Width*Zoom,shadow.Height*Zoom,alpha);
            else
                Renderer.Draw(shadow,x-12*Zoom,y-12*Zoom,shadow.Width*Zoom,shadow.Height*Zoom,alpha*ObjectShadow);
            DrawFoot(edge,m,x,y,alpha,true);
            if (ground == true) return;
        }
        if (structure != null && V1AimPose(structure) is int k && sprite.LoadAim(V1AimPadding(structure.Type)))
        {
            int p=V1AimPadding(structure.Type),w=2*(m.W+2*p),h=2*(m.H+2*p);
            Renderer.DrawRegion(sprite.Aim!,k%8*w,k/8*h,w,h,x-p*Zoom,y-p*Zoom,w*.5f*Zoom,h*.5f*Zoom,alpha);
        }
        else if (structure == null || !DrawV1Idle(structure,sprite,x,y))
            Renderer.Draw(sprite.Body,x,y,m.W*Zoom,m.H*Zoom,alpha);
    }

    private static int V1AimPadding(string type) => type==BuildingCatalog.GrandCannon ? 26 : 4;

    internal static int? V1AimPose(Structure gun)
    {
        if (gun.Type is not (BuildingCatalog.GrandCannon or BuildingCatalog.Patriot) || gun.LastAim < 0) return null;
        float dx=gun.AimX-gun.CenterX,dy=gun.AimY-gun.CenterY;
        return (int)MathF.Round(MathF.Atan2(dx+dy,dx-dy)*16/MathF.PI)&31;
    }

    // 仅在首次请求新图集时回收闲置动画。静态建筑和正在播放的动画保持常驻。
    private void TrimV1Motion()
    {
        const long budget = 144L * 1024 * 1024;
        long bytes = 0;
        foreach (var sprite in _v1Sprites.Values) bytes += sprite?.AtlasBytes ?? 0;
        while (bytes > budget)
        {
            V1Sprite? oldest = null;
            foreach (var sprite in _v1Sprites.Values)
                if (sprite?.Motion != null && _elapsed - sprite.LastDraw > 3f &&
                    (oldest == null || sprite.LastDraw < oldest.LastDraw)) oldest = sprite;
            if (oldest == null) break;
            bytes -= oldest.AtlasBytes;
            oldest.ReleaseMotion();
        }
    }

    // 侧栏成品落地即上线。楼体、阴影和点选使用相同的对局时钟，暂停时冻结，镜头移回时不重播。
    internal static float PlacementFraction(Structure site,float now)
    {
        if (site.SidebarPlacedAt is not float start || site.IsDead || site.IsUnderConstruction || site.IsPacking ||
            BattleRules.Active is not {PlacementBuildupSeconds:>0} rules) return 1f;
        return Math.Clamp((now-start)/rules.PlacementBuildupSeconds,0f,1f);
    }

    private float PlacementProgress(Structure s)=>PlacementFraction(s,_world.MatchSeconds);
    private bool ShowsBuildup(Structure s)=>s.IsUnderConstruction || PlacementProgress(s)<1f;

    // 基地车展开和收起始终保留素材原有的跳帧和倒放。
    private static bool ScaleBuildup(Structure s)=>!s.IsUnderConstruction ||
        (!s.IsPacking&&!BuildingCatalog.IsConstructionYard(s.Type)&&
         BattleRules.Active?.Options.Has("ScaleBuildup",true)!=false);

    private static bool StaticSite(Structure s)=>s.IsUnderConstruction&&!s.IsPacking&&
        !BuildingCatalog.IsConstructionYard(s.Type)&&BattleRules.Active?.StaticConstruction==true;

    private float BuildupProgress(Structure s)=>!s.IsUnderConstruction ? PlacementProgress(s) :
        StaticSite(s) ? 1f : Math.Clamp(s.BuildProgress,0f,1f);

    private float BuildFrameTime(Structure s,int frames)=>
        StaticSite(s)||ScaleBuildup(s) ? BuildupProgress(s)*frames*BuildupFrameSeconds :
        Math.Clamp(s.BuildProgress,0f,1f)*s.BuildSeconds+s.BuildupSkipSeconds;

    private (float Time,float Duration,int Index) V1BuildPose(Structure s,V1Layout m)
    {
        float time=BuildFrameTime(s,m.Count);
        float duration=m.Count*BuildupFrameSeconds;
        if(!ScaleBuildup(s))duration=Math.Min(duration,s.BuildSeconds+s.BuildupSkipSeconds);
        return (time,duration,duration<=0 ? 0 : Math.Clamp((int)(time/duration*m.Count),0,m.Count-1));
    }

    private static bool UseV1Buildup(Structure s,V1Layout m)=>s.IsUnderConstruction ||
        (s.Type!=BuildingCatalog.ConcreteWall && m.Count>1 && m.Columns>0);

    private bool DrawV1Construction(Structure s,V1Sprite sprite,float x,float y,float centerX,bool ground)
    {
        var m = sprite.Layout;
        if (!UseV1Buildup(s,m)) return false;
        var (time,duration,k) = V1BuildPose(s,m);
        if (duration<=0) return false;
        // GAWALL has no original Buildup. Keep its finished sprite still during construction.
        if (k == m.Count-1 || sprite.Id=="GAWALL")
        {
            DrawV1(sprite,x,y,1,s.X,s.Y,ground:ground);
            if (ground) return true;
            if (s.IsUnderConstruction && !s.IsPacking && time>=duration && sprite.Dark is {} dark)
                Renderer.Draw(dark,x,y,m.W*Zoom,m.H*Zoom,BuildupStalledDarkAlpha);
        }
        else
        {
            bool first = sprite.Motion==null;
            if (!sprite.LoadMotion()) return false;
            sprite.LastDraw = _elapsed;
            if (first) TrimV1Motion();
            float u = x-m.PadX*Zoom, v = y-m.PadY*Zoom;
            int col = k%m.Columns, row = k/m.Columns;
            if (ground)
            {
                var edge=FootTexture(sprite,s.X,s.Y,x,y);
                float reveal=(float)k/Math.Max(1,m.Count-1);
                DrawFoot(edge,m,x,y,Math.Clamp((reveal-.07f)*2.4f,0f,1f),false);
                DrawStructureCast(sprite.Cast!,u-12*Zoom,v-12*Zoom,m.Sw*Zoom,m.Sh*Zoom,1,
                    col*m.Sw,row*m.Sh,m.Sw,m.Sh);
                DrawFoot(edge,m,x,y,Math.Clamp((reveal-.48f)*2f,0f,1f),true);
                return true;
            }
            int bw=m.Bw*sprite.MotionScale, bh=m.Bh*sprite.MotionScale;
            Renderer.DrawRegion(sprite.Motion!,col*bw,row*bh,bw,bh,u,v,m.Bw*Zoom,m.Bh*Zoom);
        }
        QueueStructureLabel(s,centerX,y);
        return true;
    }

    // 地图景物用原尺寸合入地形，不给原本纯装饰的防御建筑增设战斗或建造逻辑。
    private bool BakeV1Scenery(IsoTileSurface surface, string code, int x, int y, float scale,
        Dictionary<(string,string), (DecodedImage Body,DecodedImage Shadow)> cache)
    {
        string id = code.ToUpperInvariant() switch
        {
            "GABRCK" => "GAPILE", "GAGWALL" => "GAWALL", "GASPST" => "GASPYSAT",
            var name => name
        };
        if (!_drawV1 || !_v1Layout.TryGetValue(id,out var m)) return false;
        string climate = V1Climate(x,y);
        if (!cache.TryGetValue((id,climate),out var images))
        {
            var path = Path.Combine(V1Root,climate,id);
            try
            {
                images = (ReadV1Image(path+".map.png",m.W,m.H,false),PngDecoder.Decode(path+".shadow.png"));
                // Cache contains freshly decoded map-only art, separate from live buildings.
                if(ObjectShadow<1)
                {
                    var mask=images.Shadow.Rgba;
                    for(int i=3;i<mask.Length;i+=4)mask[i]=(byte)MathF.Round(mask[i]*ObjectShadow);
                }
                cache[(id,climate)] = images;
            }
            catch (Exception e) when (V1AssetError(e)) { return false; }
        }
        var (px,py) = TerrainCanvasPosition(x,y);
        void Bake(DecodedImage img,int dx,int dy)
        {
            surface.BlendSprite(img.Rgba,img.Width,img.Height,dx,dy,scale);
            if (_launchMode!="riverbank")
                _temperateView?.Scenery(img.Rgba,img.Width,img.Height,
                    dx-TerrainAnchorX-30,dy-TerrainAnchorY-15,false);
        }
        int left=px+TileWidth/2+m.X, top=py+m.Y;
        DecodedImage? front=null;
        int edgeTop=0;
        if (UseFootings && FootSource(id,FootZone(x,y),m) is {} source)
        {
            edgeTop=top+m.H+FootPad-source.Height/4;
            var clipped=ClipFoot(source,ShoreAt(x,y),m.X,edgeTop-py,id=="GAYARD");
            Bake(HalfFoot(clipped,false),left-FootPad,edgeTop);
            front=HalfFoot(clipped,true);
        }
        Bake(images.Shadow,left-12,top-12);
        AddScenery(id,x,y,left,top,m.W,m.H,images.Body.Rgba,climate);
        if (front is {} lip) Bake(lip,left-FootPad,edgeTop);
        return true;
    }
}
#endif
