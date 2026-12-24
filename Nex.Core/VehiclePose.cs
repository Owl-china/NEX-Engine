#if NEX_BETA
using System;
using System.Numerics;
namespace Nex.Core;

public static class VehiclePose
{
    public static Matrix4x4 Rotation(float heading, float pitch, float roll)
        => Matrix4x4.CreateRotationX(roll) * Matrix4x4.CreateRotationY(-pitch) * Matrix4x4.CreateRotationZ(heading);

    public static float DeckBlend(float altitude, float distance)
    {
        float t = Math.Clamp(MathF.Max(altitude / 1.25f, (distance - 1.1f) / 1.5f), 0f, 1f);
        return 1f - t * t * (3f - 2f * t);
    }
}
#endif
