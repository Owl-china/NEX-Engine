#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Engine;
using Nex.Engine.Formats;
using Nex.Core;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // 一个编号固定对应一张双倍采样的贴图。原版占地为 120×120 世界像素。
    private const int MarkSize = 240;
    private const int BaseMarkCount = 12;
    private const int MarkCount = 20;
    private readonly record struct BattleStamp(Texture Texture, byte[] Pixels);
    private readonly Dictionary<(string Climate,int Slot),BattleStamp> _battleStamps = new();
    private readonly HashSet<Texture> _cutStamps = new();
    private readonly List<GroundDecal> _mapStamps = new();
    private bool[]? _pavedCells;
    private static readonly HashSet<string> PavementTiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "pave", "plat", "pvclr", "pavefx", "pavfxb", "pavfxc", "proad", "proadc",
        "p_end", "prslpe", "pshore", "wash", "warub", "libbas"
    };

    // 城市的 Rough 01–06、09、10 是路面和砖广场。07、08 为草地与水景。
    private bool IsPavedTile(string? name, int variant) =>
        PavementTiles.Contains(name ?? "") ||
        ((_theater == TheaterProfile.Urban || _theater == TheaterProfile.NewUrban)
          && string.Equals(name, "rough", StringComparison.OrdinalIgnoreCase)
          && variant is (>= 0 and <= 5) or 8 or 9);

    private static string StampClimate(TheaterProfile theater) =>
        theater == TheaterProfile.Snow ? "sno" : theater == TheaterProfile.Desert ? "des" : "tem";

    private BattleStamp? LoadStamp(string climate, int slot)
    {
        if (_battleStamps.TryGetValue((climate,slot), out var stamp)) return stamp;
        string type = slot < MarkCount ? "crater" : "burnt";
        string name = $"{climate}_{type}{slot % MarkCount + 1:D2}";
        Bc7Dds? dds = null;
        var pixels = DetailEnabled ? GraphicsQuality.Active.Variant(level =>
            FieldImage(level == QualityLevel.Ultra ? "Ultra/marks" : "Detail/marks", name,
                MarkSize, MarkSize, out dds), QualityLevel.High) : null;
        pixels ??= FieldImage("marks", name, MarkSize, MarkSize, out dds);
        if (pixels is not { } image) return null;
        stamp = new BattleStamp(dds!=null ? Texture.FromBc7(dds) :
            Texture.FromPixels(MarkSize,MarkSize,image.Rgba),image.Rgba);
        _battleStamps.Add((climate,slot), stamp);
        return stamp;
    }

    private bool TryLoadBattleMarks()
    {
        if (!FieldEnabled) return false;
        string climate = StampClimate(_theater);
        for (int i = 0; i < BaseMarkCount; i++)
        {
            if (LoadStamp(climate,i) == null || LoadStamp(climate,i+MarkCount) == null)
            {
                // 一整套回退，缺号不能让后续的弹坑与焦痕错位。
                ReleaseBattleMarks();
                return false;
            }
        }
        for (int i = 0; i < BaseMarkCount; i++)
        {
            var crater = _battleStamps[(climate,i)];
            var burn = _battleStamps[(climate,i+MarkCount)];
            _craterSmudges.Add(crater.Texture);
            _craterPixels.Add(crater.Pixels);
            _burnSmudges.Add(burn.Texture);
            _burnPixels.Add(burn.Pixels);
        }
        // 13–20 只供战斗选用，缺一张仍可用同地表、同尺寸的基础图。
        for (int i = BaseMarkCount; i < MarkCount; i++)
        {
            LoadStamp(climate,i);
            LoadStamp(climate,i+MarkCount);
        }
        return true;
    }

    private void ReleaseBattleMarks()
    {
        foreach (var stamp in _battleStamps.Values) stamp.Texture.Dispose();
        foreach (var texture in _cutStamps) texture.Dispose();
        _battleStamps.Clear();
        _cutStamps.Clear();
        _mapStamps.Clear();
        _pavedCells = null;
        _craterCells.Clear();
    }

    private bool MarkOnLand(int x,int y) =>
        (uint)x < _mapSize && (uint)y < _mapSize && (_mapCells == null || _mapCells[y*_mapSize+x])
        && _world.TerrainAt(x,y) != TerrainType.Water;

    // 只对岸边与地图边缘的印记裁切。逆投影回到地图格，不依赖缩放后的地形缓存。
    private Texture StampOnLand(BattleStamp stamp, float x, float y)
    {
        int cx = (int)x, cy = (int)y;
        bool boundary = false;
        for (int j = cy-3; j <= cy+3 && !boundary; j++)
        for (int i = cx-3; i <= cx+3; i++)
            if (!MarkOnLand(i,j)) { boundary = true; break; }
        if (!boundary) return stamp.Texture;
        byte[]? cut = null;
        for (int v = 0; v < MarkSize; v++)
        for (int u = 0; u < MarkSize; u++)
        {
            int p = 4*(v*MarkSize+u)+3;
            if (stamp.Pixels[p] == 0) continue;
            float dx = (u+.5f-MarkSize/2) / (2*TileWidth);
            float dy = (v+.5f-MarkSize/2) / (2*TileHeight);
            if (MarkOnLand((int)MathF.Floor(x+.5f+dy+dx),(int)MathF.Floor(y+.5f+dy-dx))) continue;
            cut ??= (byte[])stamp.Pixels.Clone();
            cut[p] = 0;
        }
        if (cut == null) return stamp.Texture;
        var texture = Texture.FromPixels(MarkSize,MarkSize,cut);
        _cutStamps.Add(texture);
        return texture;
    }

    // 输入沿用基础图的零起始索引。按同尺寸素材数分配概率，地图预置编号不变。
    public static int BattleMarkIndex(bool burnt, int index, bool preset, float sample)
    {
        if (preset) return index;
        var (originals, firstExtra, extras) = (burnt, index) switch
        {
            (_, >= 10) => (2, 17, 3),      // 大弹坑和大爆炸
            (true, >= 6) => (4, 14, 3),    // 载具焦痕
            (true, _) => (6, 12, 2),       // 废墟小焦痕
            _ => (10, 12, 5)               // 普通弹坑
        };
        int draw = Math.Clamp((int)(sample * (originals + extras)), 0, originals + extras - 1);
        return draw < originals ? index : firstExtra + draw - originals;
    }

    private void PutBattleMark(bool burnt, int index, float x, float y, bool preset)
    {
        if (x < 0 || y < 0 || !MarkOnLand((int)x,(int)y)) return;
        int offset = burnt ? MarkCount : 0;
        float sample = Hash01((int)(x*16) + (burnt ? 137 : 61), (int)(y*16) + 179);
        int chosen = BattleMarkIndex(burnt,index,preset,sample);
        string climate = _pavedCells?[(int)y*_mapSize+(int)x] == true ? "pav"
            : StampClimate(_zoneTheaters[TerrainZoneAt((int)x,(int)y)]);
        var stamp = LoadStamp(climate,chosen+offset)
            ?? (chosen == index ? null : LoadStamp(climate,index+offset))
            ?? _battleStamps[(StampClimate(_theater),index+offset)];
        var decal = new GroundDecal(StampOnLand(stamp,x,y),x,y);
        if (preset)
        {
            _mapStamps.Add(decal);
            return;
        }
        if (_decals.Count >= MaxDecals)
        {
            var oldest = _decals[0].Texture;
            if (_cutStamps.Remove(oldest)) oldest.Dispose();
            _decals.RemoveAt(0);
        }
        _decals.Add(decal);
    }

    private void LoadPresetMarks()
    {
        if (_map == null || _battleStamps.Count == 0 || _launchMode == "riverbank") return;
        foreach (var m in _map.Smudges)
            PutBattleMark(m.Burnt,m.Index,m.X,m.Y,true);
    }
}
#endif
