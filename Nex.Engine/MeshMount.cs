using System;
using Nex.Engine.Formats;

namespace Nex.Engine;

public sealed partial class MeshModel
{
    /// <summary>一组固定件和一组沿模型前轴后退的部件。先按方向合成，再按滑动位置索引。</summary>
    public (VoxelRaster Frame, VoxelRaster Detail)[][] RenderSlidingDirections(
        Predicate<MeshPart> fixedPart, Predicate<MeshPart> slidingPart, float cellWidth,
        int directions, float travelPixels, int steps, int? onlyFacing = null, int? onlyStep = null)
    {
        if (!float.IsFinite(cellWidth) || cellWidth <= 0) throw new ArgumentOutOfRangeException(nameof(cellWidth));
        if (!float.IsFinite(travelPixels) || travelPixels < 0) throw new ArgumentOutOfRangeException(nameof(travelPixels));
        if (steps is < 1 or > 8) throw new ArgumentOutOfRangeException(nameof(steps));
        int count = Math.Max(1, directions);
        // 预览与游戏共用同一光栅化路径。单方向返回 [后坐位置][0]，角度仍按完整方向数计算。
        if (onlyFacing.HasValue && (uint)onlyFacing.Value >= (uint)count) throw new ArgumentOutOfRangeException(nameof(onlyFacing));
        int slots = onlyFacing.HasValue ? 1 : count;
        if (onlyStep.HasValue && (uint)onlyStep.Value > (uint)steps) throw new ArgumentOutOfRangeException(nameof(onlyStep));
        // 只预览某一档时，返回 [0][方向]。保留完整行程包围盒，避免单帧重定心。
        var frames = new (VoxelRaster Frame, VoxelRaster Detail)[onlyStep.HasValue ? 1 : steps + 1][];
        for (int p = 0; p < frames.Length; p++) frames[p] = new (VoxelRaster, VoxelRaster)[slots];

        float scale = cellWidth * _targetCells / _extentXy * Supersample;
        float travel = travelPixels * Supersample / scale;
        bool Included(MeshPart part) => fixedPart(part) || slidingPart(part);
        void Draw(int i)
        {
            float angle = MathF.Tau * (onlyFacing ?? i) / count, cos = MathF.Cos(angle), sin = MathF.Sin(angle);
            var (left, top, width, height) = Canvas(Included, cos, sin, scale, false, slidingPart, travel);
            if (width == 0)
            {
                for (int p = 0; p < frames.Length; p++)
                    frames[p][i] = (new VoxelRaster(1, 1, new byte[4], 0f, 0f), default);
                return;
            }

            // 只让固定件投射阴影。滑动件跟着实际位置接收光照，后坐时没有留在原处的炮管影。
            var sunlight = CastSurfaceShadow(fixedPart, cos, sin);
            // 基础帧始终使用同样的覆盖采样；高分辨率显示图与拾取图分开。
            void Pass(int factor)
            {
                int w = checked(width * factor), h = checked(height * factor);
                float x = left * factor, y = top * factor, k = scale * factor;
                int size = checked(w*h);
                var depth = new float[size];
                var rgba = new byte[checked(4*size)];
                Array.Fill(depth, float.MinValue);
                foreach (var part in _parts)
                    if (fixedPart(part)) RasterizePart(part, cos, sin, k, x, y, w, h, depth, rgba, false, sunlight: sunlight);

                // 每档后坐只重画滑动件。逐样本与固定件同一深度比较后才缩小，不做整张图的前后互换。
                var scratch = new float[size];
                var pixels = new byte[rgba.Length];
                for (int p = 0; p < frames.Length; p++)
                {
                    depth.CopyTo(scratch, 0);
                    rgba.CopyTo(pixels, 0);
                    float offset = travel * (onlyStep ?? p) / steps;
                    foreach (var part in _parts)
                        if (slidingPart(part))
                            RasterizePart(part, cos, sin, k, x, y, w, h, scratch, pixels, false, offset, sunlight);

                    var image = Downsample(w, h, pixels, x, y);
                    if (factor == 1)
                    {
                        frames[p][i].Frame = image;
                        if (!DetailTexture || DetailSamples == 2) continue;
                        image = new VoxelRaster(w, h, (byte[])pixels.Clone(), -x, -y);
                    }
                    ExtendEdgeColor(image.Pixels, image.Width, image.Height);
                    frames[p][i].Detail = image;
                }
            }
            Pass(1);
            if (DetailTexture && DetailSamples == 2) Pass(Supersample);
        }
        ForDirections(slots, Draw);
        return frames;
    }

    public VoxelSprite[][] BakeSliding(Predicate<MeshPart> fixedPart, Predicate<MeshPart> slidingPart,
        float cellWidth, int directions, float travelPixels, int steps)
    {
        var images = RenderSlidingDirections(fixedPart, slidingPart, cellWidth, directions, travelPixels, steps);
        var sprites = new VoxelSprite[images.Length][];
        for (int p = 0; p < images.Length; p++)
        {
            sprites[p] = new VoxelSprite[images[p].Length];
            for (int i = 0; i < images[p].Length; i++)
                sprites[p][i] = ToSprite(images[p][i]);
        }
        return sprites;
    }
}
