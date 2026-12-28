#if NEX_BETA
using System.Numerics;

namespace Nex.Engine;

public sealed partial class SpriteRenderer
{
    public static bool SupportsVirtualGround => DrawList.SupportsVirtualGround;
    // Valid only while the caller retains the texture. Graphics descriptors are recycled after the fence.
    public static int GroundSlot(Texture texture) => DrawList.TextureSlot(texture.Id);
    public void DrawVirtualGround(Texture table, Vector4 rect, Vector4 region, Vector4 layout,
        Vector4 materials, float zoom)
        => DrawList.VirtualGround(table.Id,rect,region,layout,materials,zoom);
}
#endif
