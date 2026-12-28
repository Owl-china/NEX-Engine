#if NEX_BETA
using System;
using System.Numerics;
using Nex.Engine;
using Nex.Core;

namespace Nex.App;

internal sealed partial class WeatherOverlay
{
    private float[]? _responseBuffer;
    private float _responseBeam, _responseShade;
    private long _responseVersion;
    internal long SkyRevision => _responseVersion;

    internal Vector4 CopyOceanSky(ref float[] buffer, out int height)
    {
        height = 0;
        if (_skyFront is not {} map) return default;
        height = map.Height;
        int count = height * map.Width;
        if (buffer.Length < count) buffer = new float[count];
        if (!ReferenceEquals(_responseBuffer,buffer) || _responseBeam != _skyBeam || _responseShade != _skyShade)
        {
            float shade = _skyShade * (1.54f / 255f);
            for (int i = 0; i < count; i++)
                buffer[i] = _skyBeam * map.Reflection[i] - shade * map.Pixels[4*i+3];
            _responseBeam = _skyBeam;
            _responseShade = _skyShade;
            _responseBuffer = buffer;
            _responseVersion++;
        }
        return new(_skyX, _skyY, _skyStep, map.Width);
    }
}

internal sealed partial class OceanMesh
{
    internal sealed partial class LabFloor
    {
        // 仅缓存没有海床着色和生境的固定海格，动态冰盖、航迹及潜艇逐帧检查。
        internal enum PlainKind : byte { Unknown, NoGround, WithGround }
        internal readonly PlainKind[] PlainWater = new PlainKind[Size*Size];
        internal bool Gpu { get; private set; }
        internal const int CornerStride = Stride;
        // Field(u,v) <= -v-325, so at v>=-288 the outer shelf factor in
        // Panorama is exactly 1. Require the whole diamond to be in the flat
        // part of the exhibit mask too. Partial fades keep the full CPU path.
        internal bool FullExhibit(int x, int y)
        {
            int u=x-y, v=x+y-2*WeatherLabMap.Center;
            return v >= -288 && Math.Abs(u-Exhibit.U) <= 33 && Math.Abs(v+1-Exhibit.V) <= 33;
        }
        internal Vector4 ExhibitDepth(int x,int y)
        {
            int k=x+y*Stride;
            return new(_sounding[k],_sounding[k+1],_sounding[k+Stride],_sounding[k+Stride+1]);
        }
        internal void PrepareOcean(SpriteRenderer renderer)
        {
            if (Environment.GetEnvironmentVariable("NEX_GPU_OCEAN") == "0") return;
            var corners = new Vector4[Stride*Stride];
            for (int p = 0; p < corners.Length; p++)
                corners[p] = new(_natural[p], _coastOpacity[p], _rim[p], _local[p]);
            Gpu = renderer.PrepareOcean(corners, SeaWaves.RenderSine.ToArray());
        }

        // 双线性插值不会超出四角极值。只有整格都不可见才跳过该层。
        internal bool VisibleGround(int x, int y, WaterTile water)
        {
            int p = x + y * Stride;
            if (_coastOpacity[p] <= .35f && _coastOpacity[p+1] <= .35f &&
                _coastOpacity[p+Stride] <= .35f && _coastOpacity[p+Stride+1] <= .35f) return false;
            if (_rim[p] >= -1 && _rim[p+1] >= -1 && _rim[p+Stride] >= -1 && _rim[p+Stride+1] >= -1) return false;
            return water.Top < 15 || water.Right < 15 || water.Left < 15 || water.Bottom < 15 ||
                _natural[p] < .451f || _natural[p+1] < .451f ||
                _natural[p+Stride] < .451f || _natural[p+Stride+1] < .451f;
        }
    }

    private bool _gpuFrame, _waveSent, _computed;
    private readonly bool[] _offshore = new bool[MaxProjectionTiles];
    private readonly OceanTile[] _tilesGpu = new OceanTile[BatchSize];
    private OceanCarrier[] _carrier = [];
    private const int MaxBatches = MaxProjectionTiles / BatchSize;
    private readonly byte[][] _localWater = new byte[MaxBatches][];
    private readonly int[] _specialBytes = new int[MaxBatches];
    private readonly int[] _specialCount = new int[MaxBatches], _specialSlot = new int[MaxProjectionTiles];
    private readonly bool[] _groundVisible = new bool[MaxProjectionTiles];

    private void PrepareSpecialWater()
    {
        if (_carrier.Length == 0) _carrier = new OceanCarrier[_light.Length];
        int points = BatchSize * _grid.VerticesPerTile;
        int full = LocalWater.Size(points,true,true);
        for (int i = 0; i < MaxBatches && i < MaxPoints / points; i++)
            if (_localWater[i] == null || _localWater[i].Length < full)
                _localWater[i] = new byte[full];
    }

    // 投影工作线程直接打包特效格，主线程只上传每批实际使用的连续区间。
    private void PackSpecial(int slot,bool noGround=false)
    {
        int batch = slot / BatchSize, points = _grid.VerticesPerTile;
        var lab = Laboratory!;
        int first=slot*points;
        bool ground=false, layer=lab.Id[slot]!=0;
        for (int p=first;!noGround && p<first+points;p++)
            if(lab.Ground[p].Z*(_vertices[p].Color>>24)>=1f) { ground=true; break; }
        int length=LocalWater.Size(points,ground,layer);
        int start=System.Threading.Interlocked.Add(ref _specialBytes[batch],length)-length;
        System.Threading.Interlocked.Increment(ref _specialCount[batch]);
        _specialSlot[slot]=start;
        LocalWater.Pack(_localWater[batch].AsSpan(start,length),_vertices.AsSpan(first,points),
            ground ? lab.Ground.AsSpan(first,points) : default,
            layer ? lab.Layer.AsSpan(first,points) : default);
        _groundVisible[slot] = ground;
    }
    private float[] _cloudBuffer = [];
    private readonly int[] _layerCount = new int[40], _layerStart = new int[40], _cursor = new int[40];

    private void SendWaveInputs(SpriteRenderer renderer, PatchInput patch)
    {
        var sea = patch.Sea;
        int height = 0;
        var sky = Clouds?.CopyOceanSky(ref _cloudBuffer, out height) ?? default;
        renderer.BeginOcean(new OceanView(
            new(sea.Amplitude, sea.RenderScale, sea.WindActivity, sea.RenderStorm),
            new(_drift, _foamDrift, _center, sea.Time), sky,
            new(height, patch.Size, sea.RenderFine, LabFloor.CornerStride), sea.RenderPhases),
            _carrier, _cloudBuffer, height * (int)sky.W, Clouds?.SkyRevision ?? 0);
        _waveSent = true;
    }

    private void DrawOffshore(SpriteRenderer renderer, int first, int count)
    {
        if (!_waveSent) SendWaveInputs(renderer, _patches[first]);
        var lab = Laboratory!;
        int batch = first / BatchSize;
        Array.Clear(_layerCount);
        for (int k = 0; k < count; k++)
        {
            int slot = first + k;
            var patch = _patches[slot];
            var tile = patch.Tile;
            int stage = lab.Id[slot];
            int cpu = _offshore[slot] ? -1 : _specialSlot[slot];
            bool ground = cpu < 0 ? lab.PlainWater[patch.Y*WeatherLabMap.WorldSize+patch.X] == LabFloor.PlainKind.WithGround
                : _groundVisible[slot];
            var depth4=new Vector4(tile.Top,tile.Right,tile.Left,tile.Bottom);
            if(cpu<0 && lab.Atlas)
            {
                // -2 sends the four local soundings in the existing corner payload.
                // At shore depth >=15 every depth ramp of ProjectOcean is saturated.
                cpu=-2;
                depth4=lab.ExhibitDepth(patch.X,patch.Y);
                ground=Math.Min(Math.Min(depth4.X,depth4.Y),Math.Min(depth4.Z,depth4.W))<.451f;
            }
            Vector2 site = default;
            if (stage >= 8 && stage < LabFloor.Plain)
            {
                var region = WeatherOceanSite.Sites[stage-8];
                site = new(region.U, region.V);
            }
            if (ground) _layerCount[LabFloor.Plain]++;
            if (stage != 0) _layerCount[stage]++;
            _tilesGpu[k] = new(new(patch.X,patch.Y,patch.Left,patch.Top),
                depth4, new(cpu,ground ? 0 : -1,-1,stage),site);
        }
        int offset = 0;
        for (int stage = 8; stage < _layerCount.Length; stage++)
        {
            _cursor[stage] = _layerStart[stage] = offset;
            offset += _layerCount[stage];
        }
        for (int k = 0; k < count; k++)
        {
            var slots = _tilesGpu[k].Slots;
            if (slots.Y >= 0) slots.Y = _cursor[LabFloor.Plain]++;
            if (slots.W != 0) slots.Z = _cursor[(int)slots.W]++;
            _tilesGpu[k] = _tilesGpu[k] with { Slots = slots };
        }
        renderer.DrawOcean(_grid,_tilesGpu,count,_localWater[batch],_specialBytes[batch],_shortWaves!,_spindrift!);
    }
}
#endif
