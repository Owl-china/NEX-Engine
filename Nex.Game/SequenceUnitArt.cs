using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Nex.Engine;

namespace Nex.App;

/// <summary>
/// 动作序列美术：由 AnimBaker 离线烘出的「动作图集 + JSON 清单」。
/// 每个动作是一张 8 列（方向）× N 行（帧）的 PNG，绘制时用 DrawRegion 取一格；
/// 影子是半分辨率剪影，放大一倍后再纵向压扁。
/// 运行时不重新光栅化，只把 PNG 传成纹理，所以动作再多也只花显存、不花 CPU。
/// </summary>
internal sealed class SequenceUnitArt
{
    private readonly Dictionary<string, SequenceAction> _actions;
    private readonly SequenceAction _first;

    private SequenceUnitArt(string type, int directions, float targetCells,
        Dictionary<string, SequenceAction> actions)
    {
        Type = type;
        Directions = Math.Max(1, directions);
        TargetCells = MathF.Max(0.05f, targetCells);
        _actions = actions;

        if (actions.Count == 0)
            throw new InvalidDataException($"{type} 的动作清单里没有任何动作");

        // 取清单里第一个动作作兜底；JSON 的书写顺序就是动作表的顺序
        _first = actions.Values.First();
    }

    /// <summary>单位类型名，与 manifest 里的 type 一致。</summary>
    public string Type { get; }

    /// <summary>每个动作的朝向数（8 向，和 SHP 一致）。</summary>
    public int Directions { get; }

    /// <summary>模型整体在屏幕上占几格，用于登记占地碰撞盒。</summary>
    public float TargetCells { get; }

    /// <summary>按名字取动作；没有该动作时返回 null，由调用方退到站立/行走。</summary>
    public SequenceAction? Get(string name) => _actions.TryGetValue(name, out var action) ? action : null;

    /// <summary>清单里的第一个动作，作为任何动作都缺时的兜底。</summary>
    public SequenceAction First => _first;

    /// <summary>全部动作，按清单顺序排列。</summary>
    public IReadOnlyDictionary<string, SequenceAction> Actions => _actions;

    /// <summary>站立动作；清单里没有 ready 时同样退到第一个动作。</summary>
    public SequenceAction Ready => Get("ready") ?? _first;

    public static SequenceUnitArt Load(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;

        var type = root.GetProperty("type").GetString() ?? Path.GetFileNameWithoutExtension(path);
        var directions = root.GetProperty("directions").GetInt32();
        var targetCells = root.GetProperty("targetCells").GetSingle();
        var directory = Path.GetDirectoryName(path) ?? ".";

        var actions = new Dictionary<string, SequenceAction>(StringComparer.OrdinalIgnoreCase);
        foreach (var element in root.GetProperty("actions").EnumerateArray())
        {
            var name = element.GetProperty("name").GetString() ?? string.Empty;
            var frames = element.GetProperty("frames").GetInt32();
            if (name.Length == 0 || frames <= 0)
                continue;

            var cellWidth = element.GetProperty("cellWidth").GetInt32();
            var cellHeight = element.GetProperty("cellHeight").GetInt32();
            var atlasName = element.GetProperty("atlas").GetString() ?? string.Empty;
            var atlasPath = Path.Combine(directory, atlasName);
            if (!File.Exists(atlasPath))
                throw new InvalidDataException($"缺少动作图集：{atlasPath}");

            // 影子沿用素材包里预烘的阴影图，和车体 / 炮塔使用同一种剪影打法
            var shadowCellWidth = element.GetProperty("shadowCellWidth").GetInt32();
            var shadowCellHeight = element.GetProperty("shadowCellHeight").GetInt32();

            Texture? shadow = null;
            if (element.TryGetProperty("shadow", out var shadowElement)
                && shadowElement.GetString() is { Length: > 0 } shadowName)
            {
                var shadowPath = Path.Combine(directory, shadowName);
                if (File.Exists(shadowPath))
                    shadow = Texture.FromFile(shadowPath);
            }

            var anchors = new float[frames * directions * 2];
            var frame = 0;
            foreach (var frameElement in element.GetProperty("anchors").EnumerateArray())
            {
                if (frame >= frames)
                    break;

                var column = 0;
                foreach (var value in frameElement.EnumerateArray())
                {
                    if (column >= directions * 2)
                        break;

                    anchors[frame * directions * 2 + column] = value.GetSingle();
                    column++;
                }

                frame++;
            }

            actions[name] = new SequenceAction(
                name,
                element.GetProperty("fps").GetSingle(),
                frames,
                cellWidth,
                cellHeight,
                shadowCellWidth,
                shadowCellHeight,
                directions,
                Texture.FromUnitFile(atlasPath),
                shadow,
                anchors);
        }

        return new SequenceUnitArt(type, directions, targetCells, actions);
    }
}

/// <summary>一个动作的图集与锚点，所有数值都是 1 倍缩放下的像素。</summary>
internal sealed class SequenceAction
{
    private readonly float[] _anchors;
    private readonly int _directions;

    public SequenceAction(string name, float fps, int frames, int cellWidth, int cellHeight,
        int shadowCellWidth, int shadowCellHeight, int directions, Texture atlas, Texture? shadow,
        float[] anchors)
    {
        Name = name;
        Fps = MathF.Max(0.01f, fps);
        Frames = frames;
        CellWidth = cellWidth;
        CellHeight = cellHeight;
        ShadowCellWidth = Math.Max(1, shadowCellWidth);
        ShadowCellHeight = Math.Max(1, shadowCellHeight);
        Atlas = atlas;
        Shadow = shadow;
        _directions = directions;
        _anchors = anchors;
    }

    public string Name { get; }
    public float Fps { get; }
    public int Frames { get; }
    public int CellWidth { get; }
    public int CellHeight { get; }
    public int ShadowCellWidth { get; }
    public int ShadowCellHeight { get; }
    public Texture Atlas { get; }
    public Texture? Shadow { get; }

    /// <summary>循环播放到第几帧：时间 × 帧率，再按总帧数取余。</summary>
    public int LoopFrame(float time)
    {
        var frame = (int)(time * Fps) % Frames;
        return frame < 0 ? frame + Frames : frame;
    }

    /// <summary>单次播放到第几帧：播完停在最后一帧（倒地、死亡用）。</summary>
    public int ClampFrame(float time) => Math.Clamp((int)(time * Fps), 0, Frames - 1);

    /// <summary>第 frame 帧、第 direction 个朝向的锚点 X（图集内像素坐标）。</summary>
    public float AnchorX(int frame, int direction)
    {
        var index = Math.Clamp(frame, 0, Frames - 1) * _directions * 2
            + (direction % _directions + _directions) % _directions * 2;
        return _anchors[index];
    }

    /// <summary>第 frame 帧、第 direction 个朝向的锚点 Y（图集内像素坐标）。</summary>
    public float AnchorY(int frame, int direction)
    {
        var index = Math.Clamp(frame, 0, Frames - 1) * _directions * 2
            + (direction % _directions + _directions) % _directions * 2 + 1;
        return _anchors[index];
    }
}
