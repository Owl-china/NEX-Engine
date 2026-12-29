using System;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

/// <summary>
/// 单位美术资源：把 SHP 帧按调色板转换成 OpenGL 纹理，按需生成并缓存。
/// </summary>
public sealed class UnitArt
{
    private readonly ShpFile _shp;
    private readonly Palette _palette;
    private readonly Texture?[] _cache;

    /// <summary>
    /// 画布裁剪框：巨龙兽这类大画布素材（400×400）里，本体只占中间一小块，
    /// 逐帧按整张画布建纹理要吃掉几百 MB 显存。传入裁剪框后只保留实际用到的区域，
    /// 帧的 x/y 同步平移，落点对齐仍按裁剪后的画布高度算，画面位置不会变。
    /// </summary>
    private readonly int _cropX;
    private readonly int _cropY;
    private readonly int _canvasWidth;
    private readonly int _canvasHeight;

    /// <summary>
    /// 每帧底部透明留白的像素数：从画布底边往上数到该帧最低的不透明像素。
    /// 步兵画布是按所有动作（含倒地）统一裁的，站立帧脚底上方一大截是空画布，
    /// 直接按画布底边落点会让整个人浮在格子中心上方；按这个留白回推，脚底才踩在格心。
    /// </summary>
    private readonly int[] _baseInsets;

    public UnitArt(ShpFile shp, Palette palette, int cropX = 0, int cropY = 0, int cropWidth = 0, int cropHeight = 0)
    {
        _shp = shp;
        _palette = palette;
        _cropX = cropX;
        _cropY = cropY;
        _canvasWidth = cropWidth > 0 ? Math.Min(cropWidth, shp.CanvasWidth) : shp.CanvasWidth;
        _canvasHeight = cropHeight > 0 ? Math.Min(cropHeight, shp.CanvasHeight) : shp.CanvasHeight;
        _cache = new Texture?[shp.Frames.Count];
        _baseInsets = new int[shp.Frames.Count];
        for (var i = 0; i < _baseInsets.Length; i++)
            _baseInsets[i] = -1;
    }

    public int FrameCount => _shp.Frames.Count;

    /// <summary>裁剪后的画布宽度，纹理尺寸就是这个值。</summary>
    public int CanvasWidth => _canvasWidth;

    /// <summary>裁剪后的画布高度，绘制时按它回推底部留白。</summary>
    public int CanvasHeight => _canvasHeight;

#if NEX_BETA
    // Only remove the two baked water highlight indices from the water action ranges.
    private bool[]? _waterFrames;
    internal UnitArt WaterFrames(string type)
    {
        if(!Nex.Core.AlliedPresentation.Active.Has("SwimTypes",type))return this;
        _waterFrames=new bool[FrameCount];
        foreach(string key in new[]{"Swim","Tread","WetIdle1","WetIdle2","WetAttack","WetDie1","WetDie2"})
            if(Nex.Core.InfantryArtRules.TryAction(type,key,out var seq))
                for(int facing=0;facing<8;facing++)
                    for(int i=0;i<seq.FramesPerDirection;i++)
                        if(seq.Index(facing,i) is int index && (uint)index<(uint)FrameCount)_waterFrames[index]=true;
        return this;
    }
#endif
#if NEX_BETA
    // 与本体同一帧，保留裁剪偏移。只为实际使用的投影帧分配紧包围框。
    private VoxelSprite?[]? _shadows;
    internal VoxelSprite? ContactShadow(int index)
    {
        if((uint)index>=FrameCount)return null;
        _shadows??=new VoxelSprite?[FrameCount];
        if(_shadows[index] is {} cached)return cached;
        var frame=_shp.Frames[index];
        if(frame.Width==0 || frame.Height==0)return null;
        var rgba=_palette.Blit(frame.Pixels,frame.Width,frame.Height,frame.Width,frame.Height,0,0);
        return _shadows[index]=VoxelSprite.BakeContactShadow(new VoxelRaster(frame.Width,frame.Height,rgba,
            _canvasWidth*.5f+_cropX-frame.X,_canvasHeight-_canvasHeight/2+_cropY-frame.Y));
    }
#endif

    public Texture? GetFrame(int index)
    {
        if (index < 0 || index >= _cache.Length)
            return null;

        if (_cache[index] is not null)
            return _cache[index];

        var frame = _shp.Frames[index];
        var pixels=frame.Pixels;
#if NEX_BETA
        if(_waterFrames?[index]==true)
        {
            pixels=(byte[])pixels.Clone();
            for(int i=0;i<pixels.Length;i++)
                if(Nex.Core.AlliedPresentation.Active.Ripple[pixels[i]])pixels[i]=0;
        }
#endif
        var rgba = _palette.Blit(
            pixels,
            frame.Width,
            frame.Height,
            _canvasWidth,
            _canvasHeight,
            frame.X - _cropX,
            frame.Y - _cropY);

        _baseInsets[index] = BaseInsetOf(rgba, _canvasWidth, _canvasHeight);

        var texture = Texture.FromUnitPixels(_canvasWidth, _canvasHeight, rgba);
#if NEX_BETA
        texture.Coverage?.ExcludeFootShadow(pixels, frame.Width, frame.X - _cropX, frame.Y - _cropY,
            UnitPickRules.Active.FootShadowIndex);
#endif
        _cache[index] = texture;
        return texture;
    }

    /// <summary>
    /// 该帧的底部透明留白（像素）。返回画布高度表示整帧透明；
    /// 绘制时把「画布高度 − 留白」对齐到脚下锚点，最低的可见像素就正好落在格心。
    /// </summary>
    public int BaseInset(int index)
    {
        if (index < 0 || index >= _baseInsets.Length)
            return 0;

        if (_baseInsets[index] < 0)
            GetFrame(index);

        return Math.Max(0, _baseInsets[index]);
    }

    private static int BaseInsetOf(byte[] rgba, int width, int height)
    {
        for (var y = height - 1; y >= 0; y--)
        {
            var rowStart = y * width * 4;
            for (var x = 0; x < width; x++)
                if (rgba[rowStart + x * 4 + 3] != 0)
                    return height - 1 - y;
        }

        return height;
    }
}
