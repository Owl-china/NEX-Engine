#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.Engine
{
    // Only source colour is adjusted. Shadow masks, vertex tint, transparency and light passes are independent.
    public enum SceneMaterial { None, Ground, Mountain, Metal, Foliage, Stone, Ore, Wildlife }
}

namespace Nex.Engine.Native
{
    internal sealed unsafe partial class DxRenderer
    {
        private Vector2 _boundTone;

        internal void SetMaterial(int id,SceneMaterial kind,float weight)
        {
            _images[id].Tone = weight > 0 && kind != SceneMaterial.None
                ? new Vector2((int)kind,Math.Min(1,weight)) : default;
        }

        // XY belongs to the viewport. ZW is constant for a texture's entire batch.
        private void BindTone(Vector2 tone)
        {
            if (_boundTone == tone) return;
            _cmd.SetGraphicsRoot32BitConstants(0,tone,2);
            _boundTone = tone;
        }
    }

    internal static class SceneResponse
    {
        // Work in the existing authored colour space before the day/night and cloud passes.
        // The same function is used after virtual page reconstruction and for regular textures.
        internal static readonly string Shader = $$"""
        float4 sceneColor(float4 s, float kind, float strength) {
            [branch] if (strength <= 0) return s;
            float3 c=s.rgb;
            float y=dot(c,float3(.235,.68,.085));
            float high=smoothstep(.48,.97,y);
            float low=1-smoothstep(.015,.48,y);
            float chroma=max(c.r,max(c.g,c.b))-min(c.r,min(c.g,c.b));
            // Lift in shade, highlight compression, chroma restraint and reflected warm light.
            float4 response;
            if (kind == {{(int)SceneMaterial.Ground}}) {
                response=float4(.007,.014,.105,.006);
                // Reduce the yellow cast of grass while leaving sand and neutral snow distinct.
                float grass=smoothstep(.04,.18,c.g-c.b)*smoothstep(-.10,.025,c.g-c.r);
                c+=grass*float3(-.025,.003,.014);
                c.b+=.009*smoothstep(.55,.8,y)*(1-smoothstep(.025,.15,chroma));
            } else if (kind == {{(int)SceneMaterial.Mountain}}) {
                response=float4(.054,.032,.085,.008);
                // Cool bounce in rock fissures, with a neutral shoulder on the snow cap.
                c+=float3(-.004,.003,.013)*(1-smoothstep(.23,.86,y));
            } else if (kind == {{(int)SceneMaterial.Metal}}) {
                response=float4(.060,.096,.110,.032);
                // Protect painted insignia, opposing team markings and signal lights.
                float paint=max(c.b-max(c.r,c.g),c.r-max(c.g,c.b));
                strength*=1-smoothstep(.065,.18,max(paint,chroma-.17));
                c+=float3(.014,.005,-.010)*(1-high);
            } else if (kind == {{(int)SceneMaterial.Wildlife}}) {
                response=float4(.059,.052,.110,.014);
                // The atlas includes both feathered contact and a fully opaque black core.
                strength*=smoothstep(.48,.91,s.a)*smoothstep(.015,.087,y);
            } else if (kind == {{(int)SceneMaterial.Ore}}) {
                response=float4(.013,.042,.105,.008);
                strength*=smoothstep(.4,.85,s.a);
            } else if (kind == {{(int)SceneMaterial.Foliage}}) {
                response=float4(.017,.024,.08+.16*smoothstep(.10,.28,chroma),.009);
                c+=float3(-.009,.001,.012)*smoothstep(.03,.18,c.g-c.b);
            } else {
                response=float4(.024,.025,.075,.013);
            }
            float3 diffuse=lerp(c,y.xxx,response.z);
            float3 indirect=low*response.x*float3(.80,.95,1.14);
            float3 sun=smoothstep(.25,.69,y)*(1-.78*high)*response.w*float3(1,.45,-.45);
            return float4(lerp(s.rgb,saturate(diffuse+indirect+sun-high*response.y),strength),s.a);
        }
        float4 groundColor(float4 s,float amount) {
            return sceneColor(s,{{(int)SceneMaterial.Ground}},amount);
        }

        """;
    }
}
#endif
