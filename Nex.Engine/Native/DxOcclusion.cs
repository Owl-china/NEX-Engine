#if NEX_BETA
using System;
using System.Numerics;
using Vortice.Direct3D12;

namespace Nex.Engine
{
    public sealed partial class SpriteRenderer
    {
        /// <summary>屏蔽一组屏幕像素矩形 (x, y, width, height)。配对调用，不嵌套。</summary>
        public void BeginOcclusion(ReadOnlySpan<Vector4> rectangles) => DrawList.BeginOcclusion(rectangles);
        public void EndOcclusion() => DrawList.EndOcclusion();
    }
}

namespace Nex.Engine.Native
{
    internal sealed unsafe partial class DxRenderer
    {
        private const byte OcclusionBit = 4;
        private ClipMode _clipMode;
        private Vector4 _clipBounds;

        private static void ConfigureOcclusion(ClipMode mode, ref DepthStencilDescription depth, ref BlendDescription blend)
        {
            if (mode == ClipMode.Write)
            {
                // The same solid-quad PSO marks the spans and clears their bounding box.
                // A zero write mask applies to both the colour and wind targets.
                blend.IndependentBlendEnable = false;
                blend.RenderTarget[0].RenderTargetWriteMask = 0;
                depth.DepthEnable = false;
                depth.DepthWriteMask = DepthWriteMask.Zero;
                depth.StencilEnable = true;
                depth.StencilReadMask = 0;
                depth.StencilWriteMask = OcclusionBit;
                depth.FrontFace = depth.BackFace = new DepthStencilOperationDescription(
                    StencilOperation.Keep, StencilOperation.Keep, StencilOperation.Replace, ComparisonFunction.Always);
                return;
            }

            // Normal draws use reference 1 or 3, both of which have bit 2 clear.
            // Conjoin the existing water/light equality test, keeping its pass operation.
            var face = depth.FrontFace;
            if (!depth.StencilEnable)
            {
                depth.StencilWriteMask = 0;
                face.StencilPassOp = StencilOperation.Keep;
            }
            if (!depth.StencilEnable || face.StencilFunc == ComparisonFunction.Always)
                depth.StencilReadMask = 0;
            depth.StencilReadMask |= OcclusionBit;
            depth.StencilEnable = true;
            face.StencilFunc = ComparisonFunction.Equal;
            depth.FrontFace = depth.BackFace = face;
        }

        private void OcclusionQuad(float x, float y, float right, float bottom) =>
            Quad(0, new(x,y,0,0,0,0), new(right,y,0,0,0,0), new(right,bottom,0,0,0,0), new(x,bottom,0,0,0,0));

        internal void BeginOcclusion(ReadOnlySpan<Vector4> rectangles)
        {
            if (_clipMode != ClipMode.None) throw new InvalidOperationException("Nested terrain occlusion.");
            float left = _width, top = _height, right = 0, bottom = 0;
            foreach (ref readonly var r in rectangles)
            {
                float x = Math.Max(0, r.X), y = Math.Max(0, r.Y);
                float endX = Math.Min(_width, r.X + r.Z), endY = Math.Min(_height, r.Y + r.W);
                if (!(endX > x && endY > y)) continue;
                if (_clipMode == ClipMode.None)
                {
                    Flush();
                    _clipMode = ClipMode.Write;
                    _cmd.OMSetStencilRef(1 | OcclusionBit);
                }
                left = Math.Min(left, x);
                top = Math.Min(top, y);
                right = Math.Max(right, endX);
                bottom = Math.Max(bottom, endY);
                OcclusionQuad(x, y, endX, endY);
            }
            if (_clipMode == ClipMode.None) return;
            Flush();
            _cmd.OMSetStencilRef(1);
            _clipBounds = new(left, top, right, bottom);
            _clipMode = ClipMode.Test;
        }

        internal void EndOcclusion()
        {
            if (_clipMode == ClipMode.None) return;
            Flush();
            _clipMode = ClipMode.Write;
            OcclusionQuad(_clipBounds.X, _clipBounds.Y, _clipBounds.Z, _clipBounds.W);
            Flush();
            _clipMode = ClipMode.None;
        }
    }
}
#endif
