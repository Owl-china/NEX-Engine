using System;
using System.Collections.Generic;
using System.Numerics;

namespace Nex.Engine;

// Sun 指向太阳，单位为地图坐标。树木和建筑的投影朝屏幕右下，
// 在等距投影中对应地图 +X。环境色仍由整帧的 ApplyAmbient 统一处理。
public readonly record struct UnitLight(Vector3 Sun, float Direct, Vector3 LocalDirection, Vector3 Radiance)
{
#if NEX_BETA
    // Optional surface response. Zero preserves the original material and lighting.
    public float ArmorTint { get; init; }
    // Nearby molten surface: strength and moving wave phase. Zero away from lava.
    public Vector2 Melt { get; init; }
#endif
}

public sealed class UnitLighting
{
    // 按四格分桶。每帧复用索引和链表，避免交战时每辆车遍历整个战场的火点。
    private readonly Dictionary<(int, int), int> _heads = new();
    private readonly List<(PointLight Light, int Next)> _links = new();
    private UnitLight _base;
    private static int Bucket(float x) => (int)MathF.Floor(x * .25f);

    public void Begin(LightField field, float daylight, float transmission)
    {
        _heads.Clear();
        _links.Clear();
        _base = new UnitLight(SceneLight.UnitSun, Math.Clamp(daylight * transmission, 0, 1),
            Vector3.UnitZ, Vector3.Zero);
        var lights = field.Lights;
        for (int i = 0; i < lights.Count; i++)
        {
            var p = lights[i];
            for (int y = Bucket(p.Y - p.Radius); y <= Bucket(p.Y + p.Radius); y++)
            for (int x = Bucket(p.X - p.Radius); x <= Bucket(p.X + p.Radius); x++)
            {
                int next = _heads.GetValueOrDefault((x,y), -1);
                _heads[(x,y)] = _links.Count;
                _links.Add((p, next));
            }
        }
    }

    public UnitLight Sample(float x, float y, float altitude)
    {
        if (_heads.Count == 0 || !_heads.TryGetValue((Bucket(x), Bucket(y)), out int i)) return _base;
        Vector3 incident = default, color = default;
        while (i >= 0)
        {
            var (p, next) = _links[i];
            i = next;
            float dx = p.X - x, dy = p.Y - y;
            float t = 1 - (dx * dx + dy * dy + altitude * altitude) / (p.Radius * p.Radius);
            if (t <= 0) continue;
            float weight = t * t * p.Intensity;
            var vector = new Vector3(dx, dy, .44f - altitude);
            incident += vector * (weight / MathF.Sqrt(.04f + vector.LengthSquared()));
            color += new Vector3(p.R, p.G, p.B) * weight;
        }
        // 多个火点合成一个主方向，平滑限制重叠爆炸的亮度。
        return _base with {
            LocalDirection = incident.LengthSquared() > 1e-8f ? Vector3.Normalize(incident) : Vector3.UnitZ,
            Radiance = color / (Vector3.One + .65f * color)
        };
    }
}


public sealed partial class SpriteRenderer
{
    // 原图保存了步兵细节与脚下影子，只给动作帧加方向渐变，不修改图集和命中区域。
    public void DrawLitUnit(Texture sheet, float sx, float sy, float sw, float sh,
        float x, float y, float w, float h, in UnitLight light
#if NEX_BETA
        ,float radians=0,float pivotX=0,float pivotY=0,float waterCover=0
#endif
        )
    {
        float u = sx / sheet.Width, v = sy / sheet.Height;
        float s = (sx + sw) / sheet.Width, t = (sy + sh) / sheet.Height;
        float direct = light.Direct;
        float side = Math.Clamp((light.LocalDirection.X - light.LocalDirection.Y) * .5f, -.5f, .5f);
        var fire = light.Radiance;
        uint Shade(float right, float bottom, float alpha=1)
        {
            float d = direct * (.10f * right + .20f * bottom);
            var glow = fire * (.24f + .28f * side * (right * 2 - 1));
            float exposure = .97f - .08f * direct;
            return Color((1 - d) * exposure + glow.X, (.99f - .88f * d) * exposure + glow.Y,
                (.99f - .65f * d) * exposure + glow.Z, alpha);
        }
#if NEX_BETA
        // Only full-frame water sprites use this. Keep the same image coordinates and lighting
        // across the waterline. Transparent padding below the fins must not dilute the fade.
        if(waterCover>0 && radians==0)
        {
            var bounds=sheet.OpaqueBounds;
            float end=(bounds.Bottom-sy)/sh;
            float line=end-waterCover*(bounds.Bottom-bounds.Top)/sh;
            float midV=float.Lerp(v,t,line), midY=y+h*line;
            uint l=Shade(0,line),r=Shade(1,line);
            DrawList.Quad(sheet.Id,new(x,y,0,u,v,Shade(0,0)),new(x+w,y,0,s,v,Shade(1,0)),
                new(x+w,midY,0,s,midV,r),new(x,midY,0,u,midV,l));
            float lowerV=float.Lerp(v,t,end), lowerY=y+h*end;
            DrawList.Quad(sheet.Id,new(x,midY,0,u,midV,l),new(x+w,midY,0,s,midV,r),
                new(x+w,lowerY,0,s,lowerV,Shade(1,end,1-waterCover)),
                new(x,lowerY,0,u,lowerV,Shade(0,end,1-waterCover)));
            return;
        }
        if(radians!=0)
        {
            TurnedQuad(sheet,x,y,w,h,pivotX,pivotY,radians,u,v,s,t,
                Shade(0,0),Shade(1,0),Shade(1,1),Shade(0,1));
            return;
        }
#endif
        DrawList.Quad(sheet.Id, new(x, y, 0, u, v, Shade(0,0)), new(x+w, y, 0, s, v, Shade(1,0)),
            new(x+w, y+h, 0, s, t, Shade(1,1)), new(x, y+h, 0, u, t, Shade(0,1)));
    }
}
