#if NEX_BETA
using System;
using Nex.Engine.Formats;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace Nex.Engine.Native;

internal sealed unsafe partial class DxRenderer
{
    internal int UploadBc7(Bc7Dds dds, int sampler)
    {
        LimitUploads();
        const Format format = Format.BC7_UNorm;
        var desc = ResourceDescription.Texture2D(format,(uint)dds.Width,(uint)dds.Height,1,(ushort)dds.Levels);
        var picture = new Picture(this, _device.CreateCommittedResource(HeapType.Default,desc,ResourceStates.CopyDest), sampler);
        for (int level = 0; level < dds.Levels; level++)
        {
            PlacedSubresourceFootPrint layout;
            _device.GetCopyableFootprints(desc,(uint)level,1,0,&layout,null,null,out var total);
            int row = dds.RowBytes(level), rows = dds.Rows(level), pitch = checked((int)layout.Footprint.RowPitch);
            var page = _frame.Allocate(checked((int)total),512,out int start);
            var blocks = dds.Blocks(level);
            for (int y = 0; y < rows; ++y)
                blocks.Slice(y*row,row).CopyTo(new Span<byte>(page.Data+start+y*pitch,row));
            layout.Offset = (ulong)start;
            var src = new TextureCopyLocation(page.Buffer,layout);
            _cmd.CopyTextureRegion(new TextureCopyLocation(picture.Resource,(uint)level),0,0,0,src,null);
        }
        _cmd.ResourceBarrierTransition(picture.Resource,ResourceStates.CopyDest,ResourceStates.PixelShaderResource);
        int id = ++_next;
        _images.Add(id,picture);
        return id;
    }
}
#endif
