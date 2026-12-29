using System;
using Nex.Engine.Native;
using Vertex = Nex.Engine.Native.DxRenderer.Vertex;
namespace Nex.Engine;

// 精灵、地形与粒子按绘制顺序写入同一批次，在切换渲染目标、立体模型或呈现时提交。
public sealed partial class SpriteRenderer
{
    private static DxRenderer DrawList => DxRenderer.Current;
#if NEX_BETA
    public static long DedicatedVideoMiB => DrawList.DedicatedVideoMiB;
    public void DrawGround(Texture texture,float x,float y,float width,float height)
        => DrawList.Ground(texture.Id,x,y,width,height);
    public bool PackedSnow => DrawList.PackedSnow;
    public void DrawSnow(Texture atlas,long revision,float[] xy,float[] uv,uint[] light,float[] weight,
        int vertices,int[] faces,int count,System.Numerics.Vector3 phases)
        => DrawList.Snow(atlas.Id,revision,xy,uv,light,weight,vertices,faces,count,phases);

    // Record coverage at the sprite's sorted position, before later actors.
    public void FixedLight(Texture texture, System.Numerics.Vector4 rect, float top = 0, float bottom = 1)
        => DrawList.FixedLight(texture.Id,rect,new(0,top,1,bottom));
    public void SetLightingPass(bool lighting, bool foreground = false) => DrawList.SetLightingPass(lighting,foreground);

    // 每四个 XYUV 顶点按 012、023 两个三角形绘制，沿用精灵批次、裁剪与统一透明度。
    public void DrawTexturedQuads(Texture texture, ReadOnlySpan<System.Numerics.Vector4> corners, float alpha)
    {
        uint color = Alpha(alpha);
        var batch = DrawList;
        Vertex At(System.Numerics.Vector4 v) => new(v.X, v.Y, 0, v.Z, v.W, color);
        for (int i = 0; i < corners.Length; i += 4)
            batch.Quad(texture.Id, At(corners[i]), At(corners[i + 1]), At(corners[i + 2]), At(corners[i + 3]));
    }

    public void MarkGpu(int stage) => DrawList.MarkGpu(stage);
    public static string TakeGpuTiming() => DrawList.TakeGpu();
#endif
    private static uint Byte(float c) => (uint)Math.Clamp(c * 255f + .5f, 0f, 255f);
    private static uint Color(float r, float g, float b, float a) => Byte(r) | Byte(g) << 8 | Byte(b) << 16 | Byte(a) << 24;
    private static uint Alpha(float a) => 0xffffff | Byte(a) << 24;
    private static Vertex Point(float x, float y, uint color) => new(x, y, 0, 0, 0, color);

    public void DrawColoredMesh(float[] positions, uint[] colors, int[] indices, int count,
        Texture? texture = null, float[]? uv = null, bool depth = false, bool matchDepth = false)
        => DrawList.Mesh(positions, colors, indices, count, texture?.Id ?? 0, uv, depth, matchDepth);

    public void Draw(Texture texture, float x, float y, float width, float height, float alpha = 1f, bool flipY = false)
        => Region(texture.Id, x, y, width, height, 0, flipY ? 1 : 0, 1, flipY ? 0 : 1, Alpha(alpha));
    public void DrawSheared(Texture texture, float x, float y, float width, float height, float topShift, float alpha = 1f)
        => Region(texture.Id, x, y, width, height, 0, 0, 1, 1, Alpha(alpha), topShift);
    public void DrawRegion(Texture texture, float sourceX, float sourceY, float sourceWidth, float sourceHeight,
        float x, float y, float width, float height, float alpha = 1f, bool flipV = false)
        => DrawRegionShaded(texture, sourceX, sourceY, sourceWidth, sourceHeight, x, y, width, height, alpha, alpha, alpha, alpha, flipV);

    public void DrawRegionShaded(Texture texture, float sourceX, float sourceY, float sourceWidth, float sourceHeight,
        float x, float y, float width, float height, float alpha0, float alpha1, float alpha2, float alpha3, bool flipV = false)
    {
        float u = sourceX / texture.Width, v = sourceY / texture.Height;
        float s = (sourceX + sourceWidth) / texture.Width, t = (sourceY + sourceHeight) / texture.Height;
        if (flipV) (v, t) = (1 - v, 1 - t);
        DrawList.Quad(texture.Id, new(x, y, 0, u, v, Alpha(alpha0)), new(x + width, y, 0, s, v, Alpha(alpha1)),
            new(x + width, y + height, 0, s, t, Alpha(alpha2)), new(x, y + height, 0, u, t, Alpha(alpha3)));
    }
    private static void Region(int id, float x, float y, float w, float h, float u, float v, float s, float t, uint color, float shift = 0)
        => DrawList.Quad(id, new(x + shift, y, 0, u, v, color), new(x + w + shift, y, 0, s, v, color),
            new(x + w, y + h, 0, s, t, color), new(x, y + h, 0, u, t, color));

    // 保留原上层绘制接口。批次边界由纹理、混合、深度状态自动确定。
    public void BeginSpriteBatch() { }
    public void EndSpriteBatch() { }
    public void BeginDiamondBatch() { }
    public void EndDiamondBatch() { }
    public void BeginCircleBatch() { }
    public void EndCircleBatch() { }
#if NEX_BETA
    // Only homogeneous weather strokes. Mixed sprite batches keep immediate order.
    internal readonly record struct WeatherLine(float X, float Y, float EndX, float EndY, float Width, uint Tint);
    private WeatherLine[] _strokes = new WeatherLine[64];
    private int _strokeCount;
    public void BeginWeatherLines() => _strokeCount = 0;
    public void AddWeatherLine(float x, float y, float ex, float ey, float width, float r, float g, float b, float a)
    {
        if (_strokeCount == _strokes.Length) Array.Resize(ref _strokes, _strokeCount * 2);
        _strokes[_strokeCount++] = new(x, y, ex, ey, width, Color(r, g, b, a));
    }
    public void EndWeatherLines()
    {
        if (!DrawList.WeatherLines(_strokes, _strokeCount))
            foreach (ref readonly var line in _strokes.AsSpan(0, _strokeCount))
                StrokeEdge(line.X, line.Y, line.EndX, line.EndY, line.Width, line.Tint);
        _strokeCount = 0;
    }
#endif
    public void BeginLineBatch() { }
    public void EndLineBatch() { }

    public void Fill(float x, float y, float width, float height, float r, float g, float b, float a)
        => Region(0, x, y, width, height, 0, 0, 0, 0, Color(r, g, b, a));
    public void FogTile(float x, float y, float rx, float ry, float top, float right, float bottom, float left)
        => DrawList.FogTile(x, y, rx, ry, Color(top, right, bottom, left));

    public void FillDiamond(float centerX, float centerY, float halfWidth, float halfHeight, float r, float g, float b, float a)
        => AddDiamond(centerX, centerY, halfWidth, halfHeight, r, g, b, a);
    public void AddDiamond(float centerX, float centerY, float halfWidth, float halfHeight, float r, float g, float b, float a)
        => AddDiamond(centerX, centerY, halfWidth, halfHeight, r, g, b, a, a, a, a);
    public void AddDiamond(float centerX, float centerY, float halfWidth, float halfHeight, float r, float g, float b,
        float topAlpha, float rightAlpha, float bottomAlpha, float leftAlpha)
        => DrawList.Quad(0, Point(centerX, centerY - halfHeight, Color(r, g, b, topAlpha)),
            Point(centerX + halfWidth, centerY, Color(r, g, b, rightAlpha)), Point(centerX, centerY + halfHeight, Color(r, g, b, bottomAlpha)),
            Point(centerX - halfWidth, centerY, Color(r, g, b, leftAlpha)));

    public void StrokeDiamond(float centerX, float centerY, float halfWidth, float halfHeight,
        float thickness, float r, float g, float b, float a)
    {
        var color = Color(r, g, b, a);
        StrokeEdge(centerX, centerY - halfHeight, centerX + halfWidth, centerY, thickness, color);
        StrokeEdge(centerX + halfWidth, centerY, centerX, centerY + halfHeight, thickness, color);
        StrokeEdge(centerX, centerY + halfHeight, centerX - halfWidth, centerY, thickness, color);
        StrokeEdge(centerX - halfWidth, centerY, centerX, centerY - halfHeight, thickness, color);
    }
    public void DrawLine(float x1, float y1, float x2, float y2, float thickness, float r, float g, float b, float a)
        => StrokeEdge(x1, y1, x2, y2, thickness, Color(r, g, b, a));
    public void AddLine(float x1, float y1, float x2, float y2, float thickness, float r, float g, float b, float a)
        => StrokeEdge(x1, y1, x2, y2, thickness, Color(r, g, b, a));
    private static void StrokeEdge(float x1, float y1, float x2, float y2, float thickness, uint c)
    {
        float dx = x2 - x1, dy = y2 - y1;
        float length = MathF.Sqrt(dx * dx + dy * dy);
        if (length < .001f) return;
        float nx = -dy / length * thickness * .5f, ny = dx / length * thickness * .5f;
        DrawList.Quad(0, Point(x1 + nx, y1 + ny, c), Point(x1 - nx, y1 - ny, c), Point(x2 - nx, y2 - ny, c), Point(x2 + nx, y2 + ny, c));
    }
    public void FillTriangle(float x1, float y1, float x2, float y2, float x3, float y3, float r, float g, float b, float a)
    {
        var color = Color(r, g, b, a);
        DrawList.Triangle(Point(x1, y1, color), Point(x2, y2, color), Point(x3, y3, color));
    }
    public void AddCircle(float centerX, float centerY, float radiusX, float radiusY,
        float r, float g, float b, float a, int segments = 10)
        => Fan(centerX, centerY, radiusX, radiusY, Color(r, g, b, a), Color(r, g, b, a), segments);
    public void FillGlow(float centerX, float centerY, float radiusX, float radiusY,
        float r, float g, float b, float alpha, int segments = 28)
        => Fan(centerX, centerY, radiusX, radiusY, Color(r, g, b, alpha), Color(r, g, b, 0), segments);
    private static void Fan(float x, float y, float rx, float ry, uint center, uint rim, int segments)
    {
        if (segments <= 0) return;
        DrawList.Fan(x, y, rx, ry, center, rim, segments);
    }
    public void BeginAdditive() => DrawList.BlendMode = 1;
    public void EndAdditive() => DrawList.BlendMode = 0;
#if NEX_BETA
    public void Sunlight(Texture screen,System.Numerics.Vector4 view,System.Numerics.Vector4 cloud,System.Numerics.Vector4 sun)
        => DrawList.LightQuad(screen.Id,false,new(0,0,screen.Width,screen.Height),view,cloud,sun);
    public void CliffLight(Texture mask,System.Numerics.Vector4 rect,float sun,float low)
        => DrawList.LightQuad(mask.Id,true,rect,new(sun,low,0,0),default,default);
#endif
    public void ScreenMultiply(float r, float g, float b, float width, float height)
    {
        DrawList.BlendMode = 2;
        Fill(0, 0, width, height, r, g, b, 1);
        DrawList.BlendMode = 0;
    }
}
