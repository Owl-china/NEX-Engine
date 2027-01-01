#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using Nex.Core;
using Nex.Engine.Formats;
using Nex.Engine.Rendering;

namespace Nex.App;

// Decode the project's existing overlays once per theater. No extracted image cache on disk.
internal sealed class BridgeArt
{
    internal static IEnumerable<string> Names()
    {
        yield return "bridge";yield return "bridgb";yield return "railbrdg";
        for(int i=1;i<=28;i++){yield return $"lobrdg{i:00}";yield return $"lobrdb{i:00}";}
        for(int i=1;i<=4;i++){yield return $"lobrdge{i}";yield return $"lobrdgb{i}";}
    }
    internal static string Hut(string ext)=>ext switch
    {
        ".sno"=>"cabhut.shp",".des"=>"cdbhut.shp",".urb"=>"cubhut.shp",
        ".ubn"=>"cnbhut.shp",".lun"=>"clbhut.shp",_=>"ctbhut.shp"
    };

    private readonly Dictionary<string,ShpFile> sheets=new(StringComparer.OrdinalIgnoreCase);
    private readonly Palette colors;
    internal BridgeArt(Ra2AssetLibrary lib,string ext,Palette palette)
    {
        colors=palette;
        foreach(string file in Names())
        {
            try
            {
                if((lib.LoadShp(file+ext)??lib.LoadShp(file+".tem")) is {} shp)sheets[file]=shp;
            }
            catch(InvalidDataException){ /* optional overlay, fall back to procedural geometry */ }
        }
    }

    private static (string File,int Frame)? Section(BridgeSpan b,int i,bool broken)
    {
        bool low=b.Kind is "Low" or "LowConcrete";
        var stored=b.Art(i,low?b.Width/2:0)??b.Art(i);
        if(broken && b.OriginallyBroken)return stored;
        int delta=i-b.Gap;
        if(broken && delta==0)return null;
        if(!low)
        {
            string file=b.Kind switch {"HighWood"=>"bridgb","Rail"=>"railbrdg",_=>"bridge"};
            int frame=b.AlongX?0:9;
            if(broken && Math.Abs(delta)==1)frame=b.AlongX?(delta<0?8:7):(delta<0?16:17);
            else if(!b.Repaired && !b.OriginallyBroken && stored is {} orig && orig.Frame is not (7 or 8 or 16 or 17))
                return orig;
            return (file,frame);
        }
        // The centre SHP covers all three lanes. The other two original frames are empty.
        string prefix=b.Kind=="LowConcrete"?"lobrdb":"lobrdg";
        int n=i==0?(b.AlongX?21:23):i==b.Cells-1?(b.AlongX?19:25):(b.AlongX?1:10)+i%4;
        if(broken && Math.Abs(delta)==1)n=b.AlongX?(delta<0?9:8):(delta<0?17:18);
        else if(stored is {} original && (original.File.StartsWith("lobrdge",StringComparison.OrdinalIgnoreCase) ||
            original.File.StartsWith("lobrdgb",StringComparison.OrdinalIgnoreCase) ||
            int.TryParse(original.File.AsSpan(Math.Max(0,original.File.Length-2)),out int code) &&
            code is >=1 and <=4 or >=10 and <=13 or 19 or 21 or 23 or 25))return original;
        return ($"{prefix}{n:00}",1);
    }

    internal CivicMesh.Sprite? Sprite(BridgeSpan b,int offset,int count,bool broken)
    {
        if(b.Width!=3 || count<=0)return null;
        // (0,0) is the top vertex of the first tile. Each high overlay includes
        // a half-cell overlap, and wood has a larger transparent canvas.
        int left=(b.AlongX?-90:-30*count)-25,top=-26;
        int w=(count+3)*30+50,h=(count+3)*15+65;
        var pixels=new byte[w*h*4];
        for(int k=0;k<count;k++)
        {
            if(Section(b,k+offset,broken) is not {} step)continue;
            if(!sheets.TryGetValue(step.File,out var sheet))return null;
            int id=step.Frame;
            if((uint)id>=sheet.Frames.Count || sheet.Frames[id].Width==0)
            {
                id=0;
                while(id<sheet.Frames.Count && sheet.Frames[id].Width==0)id++;
                if(id>=sheet.Frames.Count)continue;
            }
            var f=sheet.Frames[id];
            int x=(b.AlongX?1:-1)*(30*k-30)-left-sheet.CanvasWidth/2+f.X;
            bool low=b.Kind is "Low" or "LowConcrete";
            int y=15*k+30-top-sheet.CanvasHeight/2+f.Y+(low?0:b.AlongX?45:30);
            byte[] source;
            try{source=f.Pixels;}
            catch(InvalidDataException){return null;}
            for(int row=0;row<f.Height;row++)
            {
                if((uint)(row+y)>=h)continue;
                for(int col=0;col<f.Width;col++)
                {
                    int index=source[row*f.Width+col];
                    if(index==0 || (uint)(col+x)>=w)continue;
                    int dst=4*((row+y)*w+x+col);
                    colors.RgbaTable.AsSpan(4*index,4).CopyTo(pixels.AsSpan(dst,4));
                }
            }
        }
        return new(left,top,w,h,1,pixels,[],0,0);
    }
}

public sealed partial class Ra2Game
{
    private BridgeArt? _bridgeArt;
    private FrontierBridge? _inlet;
    private string BridgeHutType=>BattleRules.Active?.Row("NexBridges")["HutType"]??"CABHUT";

    private void RestoreBridges(Ra2AssetLibrary lib)
    {
        _bridgeArt=null;
        _inlet=InFrontier && Ember==null?FrontierBridge.Read():null;
        if(_inlet!=null)_inlet.Place(_world);
        else if(!MixedGround && !_theaterFallback && _map!=null && _mapTileCatalog!=null)
            BridgeMap.Restore(_world,_map,_mapTileCatalog);
        if(_world.Bridges.Count==0)return;
        if((lib.LoadPalette(_theater.IsoPalette)??lib.LoadPalette("isotem.pal")) is {} colors)
            _bridgeArt=new(lib,_theater.Extension,colors);
        Console.WriteLine($"Bridge spans={_world.Bridges.Count} theater={_theater.Extension}");
    }

    private CivicMesh.Sprite? BridgeSprite(BridgeSpan span,int offset,int count,bool broken) =>
        _bridgeArt?.Sprite(span,offset,count,broken);

    private void PlaceBridgeHuts(IsoTileSurface surface,float scale,Ra2AssetLibrary lib)
    {
        if(_world.Bridges.Count==0)return;
        var palette=lib.LoadPalette(_theater.UnitPalette)??lib.LoadPalette("unittem.pal");
        var hut=palette==null?null:LoadSceneryFrame(lib,palette,BridgeArt.Hut(_theater.Extension));
        var fallback=hut==null?PrepareCivic([BridgeHutType]):null;
        var used=new HashSet<(int,int)>();
        foreach(var b in _world.Bridges)
        foreach(var (x,y) in b.Huts)
        {
            if(!used.Add((x,y)) || !_world.IsInside(x,y))continue;
            if(hut is {} image)
            {
                var (px,py)=TerrainCanvasPosition(x,y);
                AddScenery(BridgeHutType,x,y,px+TileWidth/2-image.Width/2,
                    py+TileHeight-image.Height+SceneryGroundInset-TileLevelAtCell(x,y)*15,
                    image.Width,image.Height,image.Pixels);
            }
            else if(fallback!=null && fallback.TryGetValue(BridgeHutType,out var family))
                AddCivic(surface,scale,BridgeHutType,x,y,family);
        }
    }

    private bool LinkedHut(int x,int y)
    {
        foreach(var b in _world.Bridges)
        foreach(var hut in b.Huts)if(hut==(x,y))return true;
        return false;
    }

    private void SetBridgeView()
    {
        if(_inlet==null || _world.Bridges.Count==0)return;
        _inlet.Deploy(_world,_frontierRules);
        var b=_world.Bridges[0];
        var (x,y)=b.At(b.Cells/2,b.Width/2);
        _frontierViews=[.._frontierViews,("桥梁",x,y)];
    }
}
#endif
