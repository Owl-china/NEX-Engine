#if NEX_BETA
using System;
using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace Nex.Engine
{
    // 坐标、四角水深和两个图层在本批次中的目标槽。负数表示没有该图层。
    public readonly record struct OceanTile(Vector4 Position, Vector4 Depth, Vector4 Slots, Vector2 Site);
    public readonly record struct OceanCarrier(float Height, float Offset, float Specular, uint Deep,
        float Surf, float Cap, float Lip, float Grain);
    public readonly record struct LocalWater(WaterVertex Water, Vector4 Ground, Vector4 Layer)
    {
        // One contiguous range per cell: water followed only by visible planes.
        public static int Size(int count,bool ground,bool layer) =>
            checked(count*(36+(ground?16:0)+(layer?16:0)));
        public static void Pack(Span<byte> target,ReadOnlySpan<WaterVertex> vertices,
            ReadOnlySpan<Vector4> ground,ReadOnlySpan<Vector4> layer)
        {
            if ((!ground.IsEmpty && ground.Length!=vertices.Length) ||
                (!layer.IsEmpty && layer.Length!=vertices.Length))
                throw new ArgumentException("Water plane length");
            var water=MemoryMarshal.AsBytes(vertices);
            water.CopyTo(target);
            int offset=water.Length;
            if(!ground.IsEmpty)
            {
                var data=MemoryMarshal.AsBytes(ground);
                data.CopyTo(target[offset..]);
                offset+=data.Length;
            }
            if(!layer.IsEmpty) MemoryMarshal.AsBytes(layer).CopyTo(target[offset..]);
        }
    }
    public readonly record struct OceanView(Vector4 Waves, Vector4 Wind, Vector4 Cloud, Vector4 View, Vector4 Phases);

    public sealed partial class SpriteRenderer
    {
        public bool PrepareOcean(Vector4[] corners, float[] sine) => DrawList.PrepareOcean(corners, sine);
        public void ReleaseOcean() => DrawList.ReleaseOcean();
        public void BeginOcean(OceanView view, OceanCarrier[] waves, float[] clouds, int pixels, long skyRevision = 0)
            => DrawList.BeginOcean(view, waves, clouds, pixels, skyRevision);
        public void DrawOcean(WaterGrid grid, OceanTile[] tiles, int count, byte[] local, int copied,
            Texture surface, Texture foam) => DrawList.ProjectWater(grid,tiles,count,local,copied,surface.Id,foam.Id);
        public void DrawOceanLayer(WaterGrid grid, int start, int count, Texture texture, SeafloorLight light)
            => DrawList.OceanLayer(grid,start,count,texture.Id,light);
    }
}

namespace Nex.Engine.Native
{
    internal sealed unsafe partial class DxRenderer
    {
        private ID3D12RootSignature? _waveRoot;
        private ID3D12PipelineState? _wavePS;
        private ID3D12Resource? _waveBuffer, _floorCorners, _waveSine;
        private ulong _waveAddress, _cloudAddress;
        private OceanView _waveView;
        private const ResourceStates WaveRead = ResourceStates.VertexAndConstantBuffer | ResourceStates.NonPixelShaderResource;

        internal bool PrepareOcean(Vector4[] corners, float[] sine)
        {
            if (sine.Length != 65536 || sizeof(OceanTile) != 56 || sizeof(LocalWater) != 68 ||
                sizeof(OceanCarrier) != 32 || sizeof(OceanView) != 80 || sizeof(WaterVertex) != 36 ||
                sizeof(SeafloorVertex) != 24 || (!LabSurfaceReady && !PrepareFoam())) return false;
            try
            {
                if (_waveBuffer == null)
                {
                    var code = DxShaders.Compile("ProjectOcean","cs_5_1",OceanProgram);
                    var slots = new RootParameter[8];
                    slots[0] = new(new RootConstants(0,0,24),ShaderVisibility.All);
                    for (uint i=0;i<6;i++)
                        slots[i+1] = new(RootParameterType.ShaderResourceView,new RootDescriptor(i,0),ShaderVisibility.All);
                    slots[7] = new(RootParameterType.UnorderedAccessView,new RootDescriptor(0,0),ShaderVisibility.All);
                    var layout = new RootSignatureDescription(RootSignatureFlags.None,slots);
                    _waveRoot=Own(_device.CreateRootSignature(in layout,RootSignatureVersion.Version1));
                    _wavePS=Own(_device.CreateComputePipelineState(new ComputePipelineStateDescription
                        {RootSignature=_waveRoot,ComputeShader=code}));
                    _waveSine=Own(Immutable(sine,ResourceStates.NonPixelShaderResource));
                    int points = WaterGrid.Get(16).VerticesPerTile*WaterGrid.BatchSize;
                    _waveBuffer=Own(_device.CreateCommittedResource(HeapType.Default,
                        ResourceDescription.Buffer((ulong)points*84,ResourceFlags.AllowUnorderedAccess),WaveRead));
                }
                ReleaseOcean();
                _cornerCount = corners.Length;
                _floorCorners=Immutable(corners,ResourceStates.NonPixelShaderResource);
                return true;
            }
            catch(Exception ex) when(ex is SharpGen.Runtime.SharpGenException or InvalidOperationException)
            {
                Console.Error.WriteLine($"Ocean projection unavailable: {ex.Message}");
                return false;
            }
        }

        internal void ReleaseOcean()
        {
            if (_floorCorners == null) return;
            _frame.Pending.Add(_floorCorners);
            _floorCorners = null;
            if (_oceanSky != null) _frame.Pending.Add(_oceanSky);
            _oceanSky = null;
            _oceanSkySource = null;
            _waveData = [];
            _skyData = [];
            _waveAddress = 0;
        }

        internal void BeginOcean(OceanView view, OceanCarrier[] waves, float[] clouds, int pixels, long skyRevision = 0)
        {
            if (waves.Length != 65536 || (uint)pixels > (uint)clouds.Length ||
                view.View.W * view.View.W != _cornerCount || view.View.X * view.Cloud.W != pixels)
                throw new ArgumentException("Invalid ocean inputs");
            _waveView=view;

            _waveAddress = 0;
            _waveData = waves;
            _skyData = clouds;
            _skyPixels = pixels;
            _skyRevision = skyRevision;
        }

        private OceanCarrier[] _waveData = [];
        private float[] _skyData = [];
        private int _skyPixels;
        private ulong _waveSerial;
        private ID3D12Resource? _oceanSky;
        private float[]? _oceanSkySource;
        private long _skyRevision, _uploadedSkyRevision;
        private int _skyCapacity, _uploadedPixels;

        // 只有反光数据改变时才上传。云图平移仍通过每帧常量传入。
        private ulong OceanSkyAddress()
        {
            if (_oceanSky != null && _skyRevision != 0 && _uploadedSkyRevision == _skyRevision &&
                _uploadedPixels == _skyPixels && ReferenceEquals(_oceanSkySource,_skyData))
                return _oceanSky.GPUVirtualAddress;
            var page = Stream(_skyData,_skyPixels,out int offset,out uint bytes);
            if (_oceanSky == null || _skyCapacity < _skyPixels)
            {
                if (_oceanSky != null) _frame.Pending.Add(_oceanSky);
                _oceanSky = _device.CreateCommittedResource(HeapType.Default,
                    ResourceDescription.Buffer(bytes), ResourceStates.CopyDest);
                _skyCapacity = _skyPixels;
            }
            else _cmd.ResourceBarrierTransition(_oceanSky,ResourceStates.NonPixelShaderResource,ResourceStates.CopyDest);
            _cmd.CopyBufferRegion(_oceanSky,0,page.Buffer,(ulong)offset,bytes);
            _cmd.ResourceBarrierTransition(_oceanSky,ResourceStates.CopyDest,ResourceStates.NonPixelShaderResource);
            _uploadedSkyRevision = _skyRevision;
            _uploadedPixels = _skyPixels;
            _oceanSkySource = _skyData;
            return _oceanSky.GPUVirtualAddress;
        }

        // 上传页可能因贴图流送提前提交。提交后需重新取得当前页的 GPU 地址。
        private void EnsureWaveInputs(int steps)
        {
            if (_waveAddress != 0 && _waveSerial == _serial) return;
            _waveSerial = _serial;
            // Grid spacing leaves 3/4 or 15/16 of the carrier unused at smaller LODs.
            int side=16*steps;
            var carrier=Stream(_waveData,side*side,out int v,out _);
            _waveAddress=carrier.Address+(ulong)v;
            _cloudAddress = _skyPixels > 0 ? OceanSkyAddress() : _waveAddress;
        }

        private int _wavePoints, _cornerCount;
        internal void ProjectWater(WaterGrid grid,OceanTile[] tiles,int count,byte[] local,int copied,int surface,int foam)
        {
            if (count<=0 || count>WaterGrid.BatchSize || count>tiles.Length || (uint)copied>(uint)local.Length ||
                copied>count*grid.VerticesPerTile*sizeof(LocalWater))
                throw new ArgumentOutOfRangeException(nameof(count));
            Flush();
            var indices=WaterIndices(grid);
            EnsureWaveInputs(grid.Steps);
            var page=Stream(tiles,count,out int start,out _);
            ulong input=page.Address+(ulong)start;
            ulong special=input;
            if(copied>0)
            {
                var extra=Stream(local,copied,out int e,out _);
                special=extra.Address+(ulong)e;
            }
            var output=_waveBuffer!;
            int points=_wavePoints=count*grid.VerticesPerTile;
            _cmd.ResourceBarrierTransition(output,WaveRead,ResourceStates.UnorderedAccess);
            _cmd.SetComputeRootSignature(_waveRoot!);
            _cmd.SetPipelineState(_wavePS!);
            _bound=null;
            _cmd.SetComputeRoot32BitConstants(0,_waveView,0);
            _cmd.SetComputeRoot32BitConstants(0,new Vector4(grid.Steps,points,grid.VerticesPerTile,count),20);
            _cmd.SetComputeRootShaderResourceView(1,input);
            _cmd.SetComputeRootShaderResourceView(2,_waveAddress);
            _cmd.SetComputeRootShaderResourceView(3,_floorCorners!.GPUVirtualAddress);
            _cmd.SetComputeRootShaderResourceView(4,_waveSine!.GPUVirtualAddress);
            _cmd.SetComputeRootShaderResourceView(5,_cloudAddress);
            _cmd.SetComputeRootShaderResourceView(6,special);
            _cmd.SetComputeRootUnorderedAccessView(7,output.GPUVirtualAddress);
            _cmd.Dispatch((uint)(points+63)/64,1,1);
            _cmd.ResourceBarrierTransition(output,ResourceStates.UnorderedAccess,WaveRead);
            ulong address=output.GPUVirtualAddress;
            _cmd.IASetVertexBuffers(0,new VertexBufferView(address,(uint)points*36,36));
            uint faces=(uint)(count*grid.IndicesPerTile);
            _cmd.IASetIndexBuffer(indices.GPUVirtualAddress,faces*4,Format.R32_UInt);
            int sampler=-1;
            if (DrawLabSurface(faces)) return;
            DrawWaterLayer(surface,faces,false,ref sampler);
            BuildCaps(address,grid.Steps,faces);
            DrawWaterLayer(foam,faces,true,ref sampler);
        }

        internal void OceanLayer(WaterGrid grid,int start,int count,int texture,SeafloorLight light)
        {
            if(start<0 || count<=0 || count>WaterGrid.BatchSize || start>2*WaterGrid.BatchSize-count ||
                (start+count)*grid.VerticesPerTile>2*_wavePoints) throw new ArgumentOutOfRangeException(nameof(count));
            Flush();
            ulong address=_waveBuffer!.GPUVirtualAddress+(ulong)(_wavePoints*36+start*grid.VerticesPerTile*24);
            uint faces=(uint)(count*grid.IndicesPerTile);
            _cmd.IASetVertexBuffers(0,new VertexBufferView(address,(uint)(count*grid.VerticesPerTile*24),24));
            _cmd.IASetIndexBuffer(_waterIndices[grid].GPUVirtualAddress,faces*4,Format.R32_UInt);
            int sampler=-1;
            BindSprite(texture,ref sampler);
            _cmd.SetGraphicsRoot32BitConstants(1,light,0);
            Pipeline(Pass.LabSeabed,BlendMode,SpriteDepth(2));
            _cmd.DrawIndexedInstanced(faces,1,0,0,0);
        }
    }
}
#endif

