using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // 中立建筑和立体地物只参与绘制，不占用寻路或战斗格。
    private sealed record MapProp(string Type, string? Climate, int Left, int Top,
        int Width, int Height, byte[] Pixels, SceneItem Layer, int Scale=1);

    private readonly List<MapProp> _scenery = new();
    private readonly Dictionary<byte[], Texture> _sceneryTextures = new();

    private static bool IsStandingProp(string type)
    {
        var id = type.ToUpperInvariant();
        return id.StartsWith("TREE") || id.StartsWith("TROCK") || id.StartsWith("LT_") ||
         id.StartsWith("SIGN") || id.StartsWith("POLE") || id.StartsWith("TRFF") ||
         id.StartsWith("SPKR") || id.StartsWith("TIBTRE") || id.StartsWith("HDSTN");
    }

    private void AddScenery(string type, int tx, int ty, int left, int top, int w, int h,
        byte[] pixels, string? climate = null)
    {
#if NEX_BETA
        if (_launchMode == "riverbank") return;
#endif
        // 原版静态 SHP 以落地格为锚。V1 以占地起点为锚，可恢复完整占地。
        var layer = SceneItem.Point(tx + .5f, ty + .5f, -1);
        if (climate != null && MapScenario.TryGetBuildingType(type, out var key))
        {
            var def = BuildingCatalog.Get(key);
            layer = new SceneItem(tx, ty, def.Width, def.Height, null, null, -1);
        }
        _scenery.Add(new(type, climate, left, top, w, h, pixels, layer with { Scenery = _scenery.Count }));
    }

    private bool SceneryVisible(MapProp a)
    {
        var (ox, oy, z) = DecorationOrigin();
        float x = ox + a.Left*z, y = oy + a.Top*z;
        return x <= Width+12*z && y <= Height+12*z && x+(a.Width+12)*z >= 0 && y+(a.Height+12)*z >= 0;
    }

    private void QueueScenery()
    {
        foreach (var prop in _scenery)
            if (SceneryVisible(prop)) _drawOrder.Add(prop.Layer);
    }

    private void DrawScenery(MapProp a)
    {
        var (ox, oy, z) = DecorationOrigin();
        float x = ox + a.Left*z, y = oy + a.Top*z;
#if NEX_BETA
        if (a.Climate is {} climate && V1Clip(a.Type,climate,false) is {} clip)
        {
            DrawV1Frame(clip,_world.MatchSeconds,x,y);
            return;
        }
#endif
        if (!_sceneryTextures.TryGetValue(a.Pixels, out var t))
        {
#if NEX_BETA
            var material = a.Climate!=null && _v1Layout.ContainsKey(a.Type) ? SceneMaterial.Metal : SceneMaterial.None;
            t = SceneTextures.Body(a.Width*a.Scale, a.Height*a.Scale, a.Pixels, material);
#else
            t = Texture.FromPixels(a.Width*a.Scale, a.Height*a.Scale, a.Pixels);
#endif
            _sceneryTextures[a.Pixels] = t;
        }
        Renderer.Draw(t,x,y,a.Width*z,a.Height*z);
    }

    private void ReleaseScenery()
    {
        foreach (var texture in _sceneryTextures.Values) texture.Dispose();
        _sceneryTextures.Clear();
        _scenery.Clear();
#if NEX_BETA
        _deckShadows.Clear();
        _bridgePieces.Clear();
        _bridgeMesh.Clear();
        _bridgeTop = 0;
#endif
    }
}

