#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using Nex.Engine.Formats;
using Nex.Engine.Rendering;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private const int GallerySize=UrbanDistrict.Size;
    private static MapFile GalleryMap(TileSetCatalog catalog)=>UrbanDistrict.Create(catalog);

    // Water, road markings and contact shadows have already been drawn. Sort standing props
    // together so a plant behind a roof cannot be pasted onto its front elevation.
    private void DrawCityPreview()
    {
        _drawOrder.Clear();
        if(FieldEnabled)
        {
            DrawOre();
            foreach(int i in _visibleDecorations)
            {
                var plant=_decorations[i];
                if(plant.Sprite.IsGroundCover)DrawDecorationBody(plant);
                else _drawOrder.Add(SceneItem.Point(plant.CellX+.8f,plant.CellY+.8f,i));
            }
        }
        QueueScenery();
        _sceneOrder.Sort(_drawOrder);
        foreach(var item in _drawOrder)
            if(item.Scenery>=0)DrawScenery(_scenery[item.Scenery]);
            else DrawDecorationBody(_decorations[item.Decoration]);
    }

    private void FocusGallery()
    {
        var site=UrbanDistrict.Selected(_mapOrdinal);
        var p=site.Building;
        var parts=(Environment.GetEnvironmentVariable("NEX_URBAN_VIEW")??"").Split(',');
        int Arg(int i,int fallback)=>i<parts.Length && int.TryParse(parts[i],out var n)?n:fallback;
        _zoom=Math.Clamp(Arg(2,185),100,400)/100f;
        float dx=(site.X-site.Y)*30+(p.W-p.H)*15;
        float dy=(site.X+site.Y)*15+(p.W+p.H)*7.5f-15-Math.Min(105,p.Storeys*5.56f);
        _cameraX=_viewOriginX+(dx+Arg(0,0))*Zoom-Width/2f;
        _cameraY=_viewOriginY+(dy+Arg(1,0))*Zoom-Height/2f;
    }

    private static void GalleryItems(List<(int X,int Y,int Depth,string Type,bool Building)> items)
        =>UrbanDistrict.Place(items,GraphicsQuality.Active.FieldDetail);

    internal static bool HiddenLight(string id,IniFile? source,IniFile? local,IniFile? beta)
    {
        string? Pick(string key)=>MediaRules.Field(beta?.GetSection(id),key)??
            MediaRules.Field(local?.GetSection(id),key)??MediaRules.Field(source?.GetSection(id),key);
        return (Pick("Image")??id).Equals("GALITE",StringComparison.OrdinalIgnoreCase) &&
            Pick("InvisibleInGame")?.ToLowerInvariant() is "1" or "yes" or "true";
    }

    private static IniFile? LightingOverride(string name)
    {
        if(FindLocalRules(name) is not {} file)return null;
        try{return IniFile.ParseText(File.ReadAllText(file));}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){return null;}
    }

    private static CivicPlan? SceneryPlan(string id)=>CivicPlan.All.GetValueOrDefault(id)??
        CivicMesh.Streetscape.GetValueOrDefault(id);

    // Repeated tenements share a small set of finishes. Choice depends only on the
    // original placement, so changing the camera cannot change a roof or a shopfront.
    internal static int SiteFinish(int x,int y,int count,int width,int depth)
    {
        if(count<2)return 0;
        // Advance once per frontage. A row of contiguous 3x2 sites must not all
        // get the same roof when there are three alternatives (or two on a 2x3 row).
        int column=x/width,row=y/depth;
        int phase=column+row+(width==depth?1:0)+x%width+y%depth;
        return (phase%count+count)%count;
    }

    private Dictionary<string,CivicMesh.Sprite[]?> PrepareCivic(IEnumerable<string> ids)
    {
        var cache=new Dictionary<string,CivicMesh.Sprite[]?>(StringComparer.OrdinalIgnoreCase);
        if(Environment.GetEnvironmentVariable("NEX_CIVIC_HD")=="0" && _launchMode!="citygallery" && !InFrontier)return cache;
        var q=GraphicsQuality.Active;
        var climate=_theater==TheaterProfile.Snow ? CivicMesh.Climate.Snow :
            _theater==TheaterProfile.Desert ? CivicMesh.Climate.Arid : CivicMesh.Climate.Temperate;
        var local=LightingOverride("rulesmd.ini");
        var beta=LightingOverride("rulesmd.beta.ini");
        var selected=new List<(CivicPlan Plan,CivicMesh.Sprite[] Family,int Finish)>();
        int sources=0;
        foreach(var batch in ids.GroupBy(id=>id,StringComparer.OrdinalIgnoreCase))
        {
            string id=batch.Key;
            // A null entry consumes the map editor marker before the SHP fallback.
            if(HiddenLight(id,_mediaRules?.Rules,local,beta)){cache[id]=null;sources+=batch.Count();continue;}
            if(SceneryPlan(id) is not {} item)continue;
            bool repeat=item.Style is "Loft" or "Arcade" or "Paris" or "Deco" or "Store" or "Victorian" or "House" or "Tower" or "Riad";
            int count=repeat && batch.Count()>2?Math.Min(3,(batch.Count()+1)/2):1;
            var family=new CivicMesh.Sprite[count];
            cache[id]=family;
            for(int k=0;k<count;k++)selected.Add((item,family,k));
        }
        Parallel.ForEach(selected,new ParallelOptions{MaxDegreeOfParallelism=6},entry=>{
            var img=CivicMesh.Build(entry.Plan,q,climate,entry.Finish);
            if(q.SceneryShadows)
            {
                if(entry.Plan.Style=="Street") _landscape.ScaleShadow(img.Shadow);
                FootingSediment(img,entry.Plan,_theater.Extension);
            }
            if(ObjectShadow<1)
                for(int i=3;i<img.Shadow.Length;i+=4)img.Shadow[i]=(byte)MathF.Round(img.Shadow[i]*ObjectShadow);
            entry.Family[entry.Finish]=img;
        });
        Console.WriteLine($"Civic V2 {selected.Count} appearances {sources} light sources | {climate} | {q.TerrainFactor}x");
        return cache;
    }

    private void AddCivic(IsoTileSurface ground,float scale,string id,int x,int y,CivicMesh.Sprite[]? family)
    {
        if(family==null)return;
        var plan=SceneryPlan(id)!;
        var sprite=family[SiteFinish(x,y,family.Length,plan.W,plan.H)];
        var (px,py)=TerrainCanvasPosition(x,y);
        int left=px+30+sprite.X,top=py+sprite.Y-TileLevelAtCell(x,y)*15;
        if(sprite.Shadow.Length>0)
        {
            ground.BlendSprite(sprite.Shadow,sprite.ShadowW,sprite.ShadowH,left-6,top-6,scale);
            _temperateView?.Scenery(sprite.Shadow,sprite.ShadowW,sprite.ShadowH,
                left-6-TerrainAnchorX-30,top-6-TerrainAnchorY-15,false);
        }
        var layer=new SceneItem(x,y,plan.W,plan.H,null,null,-1,_scenery.Count);
        _scenery.Add(new(id,null,left,top,sprite.W,sprite.H,sprite.Pixels,layer,sprite.Scale));
    }
}
#endif
