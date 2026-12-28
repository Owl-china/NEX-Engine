#if NEX_BETA
using System;
using Vortice.Direct3D12;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace Nex.Engine
{
    public sealed partial class SpriteRenderer
    {
        // Both coordinates use the projected height of the current column as one unit.
        public bool BeginWindSurfaces(float height) => DrawList.BeginWindSurfaces(height);
        public void WindDistance(float depth) => DrawList.WindZ = Math.Clamp(depth, -2f, 2f);
        // 绘制有遮挡关系的实体，与普通精灵共享该单位的风柱深度。
        public void DrawWindSurface(float[] xy, uint[] colors, int[] indices, int count)
            => DrawList.Mesh(xy, colors, indices, count, 0, null, false, false, DrawList.WindSurfaceZ);
        public void ResumeWindSurfaces() => DrawList.ResumeWindSurfaces();
        public void EndWindSurfaces() => DrawList.EndWindSurfaces();
        public void BeginWindDebris() => DrawList.BeginWindDebris();
        public void EndWindDebris() => DrawList.EndWindDebris();

        public void WindMist(float x, float y, float dx, float dy, float width,
            float red, float green, float blue, float opacity)
        {
            float span = MathF.Sqrt(dx * dx + dy * dy);
            if (span <= .1f || width <= 0 || opacity <= 0) return;
            float vx = -dy * width / span, vy = dx * width / span;
            uint tint = Color(red,green,blue,opacity);
            DrawList.Quad(0, new(x-dx-vx,y-dy-vy,0,-1,-1,tint),new(x+dx-vx,y+dy-vy,0,1,-1,tint),
                new(x+dx+vx,y+dy+vy,0,1,1,tint),new(x-dx+vx,y-dy+vy,0,-1,1,tint));
        }
    }
}

namespace Nex.Engine.Native
{
    internal sealed unsafe partial class DxRenderer
    {
        // One view-sized buffer shared by the four columns. R = signed ground depth
        // times coverage, G = coverage. The ordinary Z/stencil still tests VXL parts.
        private const Format WindFormat = Format.R16G16_Float;
        private Picture? _windSurface;
        private int _windLastFrame;
        private bool _windWriting, _windReady, _windDebris, _windUnavailable;
        private float _windInverseHeight;
        internal float WindZ;
        internal float WindSurfaceZ => _windWriting || _windDebris ? .5f + .2f * WindZ : 0;
        private readonly byte[][] _windPs = new byte[(int)Pass.Count][];

        private void CreateWindSurface()
        {
            var desc = ResourceDescription.Texture2D(WindFormat, (uint)_width, (uint)_height,
                1, 1, 1, 0, ResourceFlags.AllowRenderTarget);
            var texture = _device.CreateCommittedResource(HeapType.Default, desc, ResourceStates.PixelShaderResource,
                new ClearValue(WindFormat, new Color4(0, 0, 0, 0)));
            _windSurface = new Picture(this, texture, 0);
            _device.CreateRenderTargetView(texture, null, _rtv.Cpu(Buffers));
        }

        private void BindWindTargets()
        {
            ReadOnlySpan<CpuDescriptorHandle> targets = [TargetView, _rtv.Cpu(Buffers)];
            _cmd.OMSetRenderTargets(targets, _dsv.Cpu(0));
        }

        internal bool BeginWindSurfaces(float height)
        {
            if (_windUnavailable || !(height > 0)) return false;
            if (_windSurface == null)
            {
                try { CreateWindSurface(); }
                catch (SharpGen.Runtime.SharpGenException)
                {
                    // A device under memory pressure keeps the sorted foot layer.
                    _windUnavailable = true;
                    return false;
                }
            }
            _windLastFrame = _frameNumber;
            _windInverseHeight = 1 / height;
            ResumeWindSurfaces();
            _cmd.ClearRenderTargetView(_rtv.Cpu(Buffers), new Color4(0, 0, 0, 0));
            return true;
        }

        internal void ResumeWindSurfaces()
        {
            Flush();
            _windWriting = true;
            _cmd.ResourceBarrierTransition(_windSurface!.Resource,
                ResourceStates.PixelShaderResource, ResourceStates.RenderTarget);
            BindWindTargets();
        }

        internal void EndWindSurfaces()
        {
            Flush();
            _windWriting = false;
            _cmd.OMSetRenderTargets(TargetView, _dsv.Cpu(0));
            _cmd.ResourceBarrierTransition(_windSurface!.Resource,
                ResourceStates.RenderTarget, ResourceStates.PixelShaderResource);
            _windReady = true;
        }

        private void RetireWindSurface()
        {
            if (_windSurface == null || _frameNumber - _windLastFrame < 96) return;
            _frame.Pending.Add(_windSurface);
            _windSurface = null;
        }

        internal void BeginWindDebris()
        {
            if (!_windReady) return;
            Flush();
            _windDebris = true;
        }

        internal void EndWindDebris()
        {
            if (!_windDebris) return;
            Flush();
            _windDebris = false;
        }

        // For a voxel with screen y = ground - height and projected D = ground +
        // height / 3, twice its horizontal depth is (y + 3D) / 2. Remove this
        // part's projection anchor before adding its interpolated world depth.
        private Pose WithWindDepth(in Pose pose, in System.Numerics.Matrix4x4 projection)
        {
            float half = .5f * _windInverseHeight;
            float depth = 1.5f * half / projection.M13;
            return pose with
            {
                Flags = pose.Flags with { Z = half, W = WindZ - half * projection.M42 + depth * (1 - projection.M43) },
                LocalDirection = pose.LocalDirection with { W = -2 * depth }
            };
        }
    }

    internal static unsafe partial class DxShaders
    {
        // Retain the unmodified material and hardware depth test. The second
        // output uses the very same alpha, including holes in foliage and SHPs.
        private const string WindOutputs = """
        struct WindOutput { float4 color : SV_Target0; float4 depth : SV_Target1; };
        WindOutput windSurface(float4 color, float depth, float mask) {
            WindOutput o;
            o.color=color;
            o.depth=float4(depth,1,0,mask*color.a);
            return o;
        }
        WindOutput windSpriteSurface(VSOut i, float4 color) {
            return windSurface(color,2-4*i.pos.z,1);
        }
        """;

        internal static byte[] WindShader(string entry) => Compile(entry, "ps_5_1", Source + "\n" + WindOutputs + "\n" + """
        WindOutput WindSprite(VSOut i) {
            return windSpriteSurface(i,Surface(i));
        }
        WindOutput WindSolid(VSOut i) {
            // Opaque surfaces opt in. Glows, fans and lines leave the depth lane at zero.
            float z=1-2*i.pos.z;
            return windSurface(i.col, (z-.5)*5, step(.06,z));
        }
        WindOutput WindModel(ArmorVertex i) {
            float z=dot(i.pos.yz,float2(params1.z,incident.w))+params1.w;
            return windSurface(Armor(i),clamp(z,-2,2),1);
        }
        """);
    }
}
#endif
