#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // 只缓存不可变地图上的投影与索引。视图不动时仍要推进海面、风浪和海床流送。
    private readonly record struct WaterView(float X, float Y, float OriginX, float OriginY, float Zoom,
        int Width, int Height, (int X,int Y,int Zone)[] Cells, byte[]? Levels, byte[,]? Corners, byte[]? Terrain);
    private (int X,int Y,int Zone)[]? _indexedWater;
    private WaterView _lastWaterView;
    private bool _allInlandInView, _anyInlandInView;
    private const int BlockSize = 32;
    private (int Min, int Max)[] _waterBounds = [];

    private void IndexLabWater()
    {
        _indexedWater = _waterCells;
        _lastWaterView = default;
        _waterBounds = new (int,int)[(_waterCells.Length + BlockSize - 1)/BlockSize];
        for (int first = 0; first < _waterCells.Length; first += BlockSize)
        {
            int min = int.MaxValue, max = int.MinValue;
            for (int i = first; i < Math.Min(first+BlockSize,_waterCells.Length); i++)
            {
                var (x,y,_) = _waterCells[i];
                min = Math.Min(min,x-y);
                max = Math.Max(max,x-y);
            }
            _waterBounds[first/BlockSize] = (min,max);
        }
    }

    private void SelectLabWater(float size)
    {
        var levels = _weatherOverlay.WaterLevels;
        var view = new WaterView(_cameraX,_cameraY,_viewOriginX,_viewOriginY,Zoom,Width,Height,
            _waterCells,levels,_labCorners,_tileLevel);
        if (view == _lastWaterView) return;
        if (!ReferenceEquals(_indexedWater,_waterCells)) IndexLabWater();
        _labWaterView.Clear();
        var field=_oceanMesh.Fresh;
        _allInlandInView=field!=null;
        _anyInlandInView=false;

        // 与原水格顺序一致，不能按 X 重排透明面。纵向二分后整段剔除左右不可见区。
        int rowOrigin = _map!.Width-1;
        int FirstRow(float screenY)
        {
            int depth = (int)MathF.Floor((screenY+_cameraY-_viewOriginY)*2/size);
            int row = (depth-rowOrigin)>>1;
            int lo = 0, hi = _waterCells.Length;
            while (lo < hi)
            {
                int mid = (lo+hi)/2;
                var c = _waterCells[mid];
                if (((c.X+c.Y-rowOrigin)>>1) < row) lo = mid+1;
                else hi = mid;
            }
            return lo;
        }
        float TopX(int diagonal) => _viewOriginX-size+diagonal*size-_cameraX+size;
        int end = FirstRow(Height+2*size);
        for (int first = FirstRow(-2*size); first < end;)
        {
            int block = first/BlockSize;
            int next = Math.Min(end,(block+1)*BlockSize);
            var (min,max) = _waterBounds[block];
            if (TopX(max) >= -size && TopX(min) <= Width+size)
            {
                for (int i = first; i < next; i++)
                {
                    var (x,y,_) = _waterCells[i];
                    float left = TopX(x-y);
                    if (left < -size || left > Width+size) continue;
                    float top = _viewOriginY+(x+y)*(size*.5f)-_cameraY-
                        (levels != null ? levels[y*_mapSize+x]*TileHeight*Zoom*.5f : GroundLift(x,y));
                    if (top < -1.5f*size || top > Height+size*.5f) continue;
                    _labWaterView.Add((x,y,left,top));
                    if (field!=null && (_allInlandInView || !_anyInlandInView))
                    {
                        var reach=field.Get(x,y);
                        _anyInlandInView|=reach.Active;
                        _allInlandInView&=reach.Full;
                    }
                }
            }
            first = next;
        }
        _lastWaterView = view;
    }


    private void PrepareLabModels()
    {
        var warmed = new HashSet<VoxelUnitArt>();
        void Warm(VoxelUnitArt? art)
        {
            if (art != null && warmed.Add(art)) art.PrepareLabMeshes();
        }
        foreach (var unit in _world.Units)
        {
            if (unit.IsDead || unit.IsLoaded) continue;
            if (_unitArts.TryGetValue(ArtKeyOf(unit), out var body)) Warm(body);
            if (_turretArts.TryGetValue(PartArtKeyOf(unit,_turretSprites), out var turret)) Warm(turret);
            if (_barrelArts.TryGetValue(PartArtKeyOf(unit,_barrelSprites), out var barrel)) Warm(barrel);
        }
    }

    // 初次看见哨站时无需同步解码。仅准备素材，首次播放时刻仍由 DrawV1Idle 决定。
    private void PrepareBuildingView(Structure structure)
    {
        if(!_buildingArt.TryGetValue(structure.Type,out var art))return;
        if(V1For(structure.Type,structure.Owner,structure.X,structure.Y) is not {} sprite)
        {
            _=art.TexturesFor(structure.Owner,PaletteFor(structure.Owner));
            return;
        }
        _ = sprite.Body;
        _ = sprite.Shadow;
        var (cx,bottom) = StructureAnchor(structure.X,structure.Y,structure.Width,structure.Height,art);
        var left = cx - art.CanvasWidth*Zoom/2f + sprite.Left(art)*Zoom;
        var top = bottom - art.CanvasHeight*Zoom + sprite.Top(art)*Zoom;
        _ = FootTexture(sprite,structure.X,structure.Y,left,top);
        _ = V1Clip(sprite.Id,V1Climate(structure.X,structure.Y),structure.Owner==EnemyOwner);
    }
}
#endif



