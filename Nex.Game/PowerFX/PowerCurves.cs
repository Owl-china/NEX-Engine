#if NEX_BETA
using System;
namespace Nex.App;

// Shape measurements only, exported from the comparison project's motion.json.
// Normalized scalar envelopes. No game image data or texture dependencies.
internal static class PowerCurves
{
    internal static float At(ReadOnlySpan<float> v,float phase)
    {
        float t=Math.Clamp(phase,0,1)*(v.Length-1);
        int i=(int)t;
        return float.Lerp(v[i],v[Math.Min(i+1,v.Length-1)],t-i);
    }
    internal static float StormStart(float t) => At([
        0.000f,0.107f,0.192f,0.247f,0.322f,0.369f,0.574f,0.627f,0.726f,0.830f,
        0.972f,1.000f], t);
    internal static float ShiftStart(float t) => At([
        0.175f,0.145f,0.107f,0.072f,0.000f,0.003f,0.052f,0.117f,0.239f,0.398f,
        0.686f,1.000f], t);
    internal static float SiloStart(float t) => At([
        0.249f,0.189f,0.119f,0.068f,0.000f,0.031f,0.010f,0.066f,0.221f,0.401f,
        0.649f,0.682f,0.717f,0.744f,0.877f,1.000f], t);
    internal static float CurtainStart(float t) => At([
        0.000f,0.252f,0.500f,0.579f,0.583f,0.562f,0.623f,0.506f,0.310f,0.288f,
        0.427f,0.781f,0.934f,0.964f,1.000f,0.954f,0.830f,0.636f,0.450f,0.349f,
        0.637f], t);
    internal static float Cloud(float t) => At([
        0.101f,0.137f,0.170f,0.212f,0.265f,0.321f,0.360f,0.408f,0.436f,0.476f,
        0.509f,0.536f,0.563f,0.589f,0.606f,0.622f,0.651f,0.668f,0.684f,0.695f,
        0.709f,0.725f,0.734f,0.746f,0.760f,0.761f,0.769f,0.767f,0.882f,1.000f,
        0.941f,0.900f,0.761f,0.771f,0.765f,0.764f,0.760f,0.756f,0.764f,0.756f,
        0.752f,0.754f,0.745f,0.733f,0.714f,0.696f,0.676f,0.651f,0.623f,0.587f,
        0.561f,0.540f,0.522f,0.495f,0.472f,0.440f,0.406f,0.371f,0.333f], t);
    internal static float CloudSpan(float t) => At([
        0.217f,0.260f,0.316f,0.347f,0.422f,0.446f,0.515f,0.536f,0.613f,0.646f,
        0.663f,0.702f,0.716f,0.755f,0.774f,0.798f,0.807f,0.819f,0.827f,0.830f,
        0.876f,0.851f,0.851f,0.857f,0.868f,0.868f,0.884f,0.889f,0.895f,0.961f,
        0.985f,1.000f,0.990f,0.926f,0.934f,0.940f,0.935f,0.946f,0.953f,0.952f,
        0.958f,0.957f,0.962f,0.962f,0.961f,0.959f,0.956f,0.957f,0.947f,0.936f,
        0.927f,0.914f,0.858f,0.813f,0.790f,0.751f,0.739f,0.611f,0.473f,0.272f], t);
    internal static float Bolt1(float t) => At([
        1.000f,0.605f,0.851f], t);
    internal static float Bolt2(float t) => At([
        1.000f,0.953f,0.996f], t);
    internal static float Bolt3(float t) => At([
        0.752f,1.000f,0.919f], t);
    internal static float Scorch(float t) => At([
        0.322f,0.353f,0.386f,0.413f,0.451f,0.552f,0.643f,0.717f,0.812f,0.900f,
        1.000f,0.961f,0.945f,0.879f,0.751f,0.684f,0.685f,0.681f,0.653f,0.643f,
        0.624f,0.537f,0.481f,0.391f,0.287f,0.138f,0.000f,0.000f,0.000f,0.000f,
        0.000f], t);
    internal static float Lock(float t) => At([
        0.051f,0.081f,0.139f,0.206f,0.277f,0.351f,0.444f,0.559f,0.729f,0.844f,
        0.956f,0.986f,1.000f,0.959f,0.965f,1.000f,0.975f,0.929f,0.693f,0.374f,
        0.171f,0.062f], t);
    internal static float Out(float t) => At([
        0.352f,0.535f,0.727f,0.864f,0.979f,1.000f,0.993f,0.970f,0.968f,0.959f,
        0.921f,0.920f,0.916f,0.857f,0.765f,0.664f,0.143f], t);
    internal static float In(float t) => At([
        0.352f,0.535f,0.727f,0.864f,0.979f,1.000f,0.993f,0.970f,0.968f,0.959f,
        0.921f,0.920f,0.916f,0.857f,0.765f,0.664f,0.143f], t);
    internal static float SpreadOut(float t) => At([
        0.511f,0.622f,0.714f,0.701f,0.704f,0.716f,0.714f,0.705f,0.701f,0.697f,
        0.697f,0.691f,0.706f,0.714f,0.726f,0.735f,1.000f], t);
    internal static float SpreadIn(float t) => At([
        0.511f,0.622f,0.714f,0.701f,0.704f,0.716f,0.714f,0.705f,0.701f,0.697f,
        0.697f,0.691f,0.706f,0.714f,0.726f,0.735f,1.000f], t);
    internal static float Jet(float t) => At([
        0.161f,0.266f,0.399f,0.495f,0.620f,0.750f,0.823f,0.889f,0.963f,1.000f,
        0.954f,0.893f,0.854f,0.778f,0.695f,0.610f,0.529f,0.414f,0.414f,0.418f,
        0.403f,0.311f,0.190f,0.095f], t);
    internal static float Puff(float t) => At([
        0.769f,0.825f,0.812f,0.732f,0.724f,0.654f,0.669f,0.711f,0.755f,0.806f,
        0.832f,0.868f,0.900f,0.934f,0.964f,1.000f,0.933f,0.921f,0.706f,0.379f], t);
    internal static float Ball(float t) => At([
        0.544f,0.571f,0.594f,0.618f,0.643f,0.668f,0.691f,0.717f,0.739f,0.765f,
        0.788f,0.813f,0.837f,0.860f,0.886f,0.910f,0.935f,0.957f,0.980f,1.000f], t);
    internal static float Fire(float t) => At([
        0.315f,0.442f,0.576f,0.756f,0.857f,0.943f,0.976f,1.000f,0.990f,0.988f,
        0.983f,0.946f,0.937f,0.900f,0.867f,0.848f,0.784f,0.729f,0.674f,0.667f,
        0.643f,0.632f,0.602f,0.566f,0.543f,0.521f,0.506f,0.474f,0.435f,0.409f,
        0.377f,0.327f,0.315f,0.269f,0.249f,0.248f,0.290f,0.257f,0.156f], t);
    internal static float Rise(float t) => At([
        0.000f,0.139f,0.234f,0.269f,0.297f,0.337f,0.388f,0.428f,0.453f,0.470f,
        0.475f,0.482f,0.501f,0.490f,0.493f,0.503f,0.532f,0.539f,0.521f,0.541f,
        0.524f,0.501f,0.483f,0.463f,0.464f,0.462f,0.490f,0.498f,0.492f,0.518f,
        0.552f,0.610f,0.664f,0.757f,0.854f,0.954f,0.988f,1.000f,0.856f], t);
    internal static float Spread(float t) => At([
        0.427f,0.451f,0.498f,0.591f,0.670f,0.735f,0.795f,0.842f,0.874f,0.914f,
        0.940f,0.970f,0.994f,0.997f,0.989f,1.000f,0.947f,0.909f,0.868f,0.877f,
        0.885f,0.889f,0.874f,0.857f,0.849f,0.847f,0.854f,0.860f,0.843f,0.862f,
        0.837f,0.828f,0.821f,0.835f,0.862f,0.844f,0.811f,0.703f,0.749f], t);
    internal static float Curtain(float t) => At([
        0.009f,0.020f,0.039f,0.072f,0.077f,0.140f,0.211f,0.367f,0.646f,0.704f,
        0.802f,0.809f,0.861f,0.874f,0.898f,0.976f,1.000f,0.918f,0.725f,0.819f,
        0.535f,0.119f], t);
    internal static float Armor(float t) => At([
        0.266f,0.423f,0.562f,0.807f,0.880f,1.000f,0.946f,0.848f,0.653f,0.142f], t);
}
#endif
