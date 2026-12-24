using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Nex.Engine;

namespace Nex.App;

/// <summary>征服场景返回给外壳的动作。</summary>
internal enum ConquestSceneAction
{
    None,
    BackToMenu,
}

/// <summary>
/// 征服模式的显示与交互层：六边形棋盘、单位标记、右侧指挥面板与战斗日志。
/// 规则与状态都在 <see cref="ConquestGame"/> 里，这里只负责把它画出来并收输入。
/// </summary>
internal sealed class ConquestScene
{
    private const float HexRadius = 42f;
    private static readonly float HexWidth = MathF.Sqrt(3f) * HexRadius;
    private const float RowStep = HexRadius * 1.5f;

    private const float PanelWidth = 520f;
    private const float PanelRightMargin = 36f;
    private const float PanelTop = 116f;
    private const float PanelHeight = 810f;

    private static readonly (float R, float G, float B) PlayerColor = (0.26f, 0.56f, 0.96f);
    private static readonly (float R, float G, float B) EnemyColor = (0.92f, 0.32f, 0.26f);
    private static readonly (float R, float G, float B) Gold = (0.95f, 0.82f, 0.42f);

    private ConquestGame _game = new();
    private ConquestUnit? _selected;
    private Dictionary<(int Col, int Row), int> _reach = new();
    private List<ConquestUnit> _targets = new();

    // 单位美术：原版苏军 / 盟军素材，缺素材时为 null，退回矢量棋子
    private readonly ConquestUnitArt? _unitArt;

    // 逐格移动动画：逻辑位置在走完后才落点，路径上的画面按格插值
    // 再快一倍：步兵约 2.4 秒/格，坦克约 2.9 秒/格，炮兵约 3.1 秒/格
    private const float InfantryCellsPerSecond = 0.425f;
    private const float TankCellsPerSecond = 0.35f;
    private const float ArtilleryCellsPerSecond = 0.325f;

    // 车体转向速度取自测试模式：Rot=5，逻辑帧率 15，即 75°/秒；
    // 步兵是 8 向 SHP，原版换向本来就是即时的
    private const float VehicleTurnDegreesPerSecond = 75f;

    private const float DefaultUnitAngle = MathF.PI / 4f;

    private sealed class UnitMotion
    {
        public ConquestUnit Unit = null!;
        public List<(int Col, int Row)> Path = new();
        public int Step;
        public float Progress;
        public float StepSeconds = 1f / InfantryCellsPerSecond;

        /// <summary>true 表示走完要把逻辑位置改到终点；AI 的补间只做画面，逻辑已经落位。</summary>
        public bool MoveLogical;
    }

    private readonly Dictionary<int, UnitMotion> _motions = new();
    private readonly Dictionary<int, float> _unitAngles = new();
    private readonly Dictionary<int, float> _unitTargetAngles = new();

    private bool _aiThinking;
    private float _aiTimer;
    private float _time;
    private (int Col, int Row)? _hoverCell;
    private int _hoverRecruit = -1;
    private bool _menuHover;
    private bool _endTurnHover;
    private bool _restartHover;
    private bool _backHover;

    private bool _escapeHeld;
    private bool _spaceHeld;
    private bool _enterHeld;

    // 斜向棋盘：把平面六边形网格做 45° 旋转 + 2:1 压扁（与测试模式的等距地图同一套透视）
    private float _isoScale = 1f;
    private float _isoOffsetX;
    private float _isoOffsetY;
    private float _hexScreenRadius = HexRadius;
    private float _panelLeft;
    private ConquestMapArt? _mapArt;
    private float _mapArtScale = float.NaN;
    private float _mapArtOffsetX = float.NaN;
    private float _mapArtOffsetY = float.NaN;
    private readonly (float X, float Y)[] _hexPoints = new (float X, float Y)[6];

    public ConquestScene(int width, int height, ConquestUnitArt? unitArt = null)
    {
        _unitArt = unitArt;
        UpdateLayout(width, height);
    }

    public ConquestSceneAction Update(InputState input, float delta, int width, int height)
    {
        _time += delta;
        UpdateLayout(width, height);
        UpdateAngles(delta);

        // 多个单位可以同时在路上，移动结算互不阻塞，输入期间照常操作别的单位
        UpdateMotions(delta);

        var escape = input.IsKeyDown(Key.Escape);
        if (escape && !_escapeHeld)
        {
            _escapeHeld = true;
            return ConquestSceneAction.BackToMenu;
        }
        _escapeHeld = escape;

        if (ReturnToMenuRequested)
        {
            ReturnToMenuRequested = false;
            return ConquestSceneAction.BackToMenu;
        }

        if (_game.GameOver)
        {
            UpdateGameOverInput(input, width, height);
            return ConquestSceneAction.None;
        }

        if (_aiThinking)
        {
            UpdateAi(delta);
            return ConquestSceneAction.None;
        }

        _hoverCell = HexAt(input.MouseX, input.MouseY);
        _menuHover = InRect(input.MouseX, input.MouseY, MenuButtonRect());
        _endTurnHover = InRect(input.MouseX, input.MouseY, EndTurnButtonRect());
        _hoverRecruit = RecruitHit(input.MouseX, input.MouseY);

        if (input.LeftPressed)
        {
            if (_menuHover)
                return ConquestSceneAction.BackToMenu;

            if (_endTurnHover)
            {
                EndPlayerTurn();
                return ConquestSceneAction.None;
            }

            if (_hoverRecruit >= 0)
            {
                _game.TryRecruit((ConquestUnitKind)_hoverRecruit);
                return ConquestSceneAction.None;
            }

            HandleMapClick();
        }

        if (input.RightPressed)
            ClearSelection();

        var space = input.IsKeyDown(Key.Space);
        var enter = input.IsKeyDown(0x0D);
        if ((space && !_spaceHeld) || (enter && !_enterHeld))
            EndPlayerTurn();
        _spaceHeld = space;
        _enterHeld = enter;

        return ConquestSceneAction.None;
    }

    public void Draw(SpriteRenderer renderer, InputState input, int width, int height)
    {
        UpdateLayout(width, height);

        renderer.Fill(0f, 0f, width, height, 0.030f, 0.045f, 0.038f, 1f);

        DrawMap(renderer);
        DrawHighlights(renderer);
        DrawUnits(renderer);
        DrawTopBar(renderer, width);
        DrawPanel(renderer, width);
        DrawBottomLog(renderer, width, height);

        if (_game.GameOver)
            DrawGameOver(renderer, width, height);
        else
            DrawHoverInfo(renderer, input, width, height);
    }

    private void UpdateLayout(int width, int height)
    {
        _panelLeft = width - PanelWidth - PanelRightMargin;

        var areaLeft = 40f;
        var areaTop = 128f;
        var areaRight = _panelLeft - 32f;
        var areaBottom = height - 132f;
        var areaWidth = MathF.Max(200f, areaRight - areaLeft);
        var areaHeight = MathF.Max(200f, areaBottom - areaTop);

        // 先在「等距单位空间」里算出整块棋盘的包围盒，再统一缩放塞进地图区域
        var minX = float.MaxValue;
        var maxX = float.MinValue;
        var minY = float.MaxValue;
        var maxY = float.MinValue;

        for (var row = 0; row < ConquestGame.Rows; row++)
        {
            for (var col = 0; col < ConquestGame.Columns; col++)
            {
                var (flatX, flatY) = FlatCenter(col, row);
                foreach (var (offsetX, offsetY) in FlatHexOffsets)
                {
                    var x = flatX + offsetX - (flatY + offsetY);
                    var y = (flatX + offsetX + flatY + offsetY) * 0.5f;
                    minX = MathF.Min(minX, x);
                    maxX = MathF.Max(maxX, x);
                    minY = MathF.Min(minY, y);
                    maxY = MathF.Max(maxY, y);
                }
            }
        }

        var spanX = MathF.Max(1f, maxX - minX);
        var spanY = MathF.Max(1f, maxY - minY);
        _isoScale = MathF.Min(areaWidth / spanX, areaHeight / spanY) * 0.98f;
        _isoOffsetX = areaLeft + (areaWidth - spanX * _isoScale) / 2f - minX * _isoScale;
        _isoOffsetY = areaTop + (areaHeight - spanY * _isoScale) / 2f - minY * _isoScale;
        _hexScreenRadius = HexRadius * _isoScale;
    }

    private static readonly (float X, float Y)[] FlatHexOffsets =
    {
        (0f, -HexRadius),
        (HexWidth * 0.5f, -HexRadius * 0.5f),
        (HexWidth * 0.5f, HexRadius * 0.5f),
        (0f, HexRadius),
        (-HexWidth * 0.5f, HexRadius * 0.5f),
        (-HexWidth * 0.5f, -HexRadius * 0.5f),
    };

    private static (float X, float Y) FlatCenter(int col, int row)
        => (HexWidth * (col + ((row & 1) == 0 ? 0f : 0.5f)), RowStep * row);

    private (float X, float Y) Project(float flatX, float flatY)
        => ((flatX - flatY) * _isoScale + _isoOffsetX,
            (flatX + flatY) * 0.5f * _isoScale + _isoOffsetY);

    private (float X, float Y) Unproject(float screenX, float screenY)
    {
        var a = (screenX - _isoOffsetX) / _isoScale;        // flatX - flatY
        var b = 2f * (screenY - _isoOffsetY) / _isoScale;   // flatX + flatY
        return ((a + b) * 0.5f, (b - a) * 0.5f);
    }

    private void UpdateAi(float delta)
    {
        _aiTimer -= delta;
        if (_aiTimer > 0f)
            return;

        if (_game.GameOver)
        {
            _aiThinking = false;
            ClearSelection();
            return;
        }

        // 记下 AI 行动前的位置：行动结束后用它补一段“开过去”的平移，而不是直接瞬移
        var positionsBefore = SnapshotPositions();
        if (_game.AiStep())
        {
            StartAiGhost(positionsBefore);
            _aiTimer = 0.3f;
            return;
        }

        _aiThinking = false;
        _game.BeginPlayerTurn();
        ClearSelection();
    }

    private Dictionary<int, (int Col, int Row)> SnapshotPositions()
    {
        var snapshot = new Dictionary<int, (int Col, int Row)>();
        foreach (var unit in _game.Units)
            snapshot[unit.Id] = (unit.Col, unit.Row);

        return snapshot;
    }

    /// <summary>AI 的逻辑位置已经落位，这里只按新旧格补一段位移，让棋子开过去而不是闪过去。</summary>
    private void StartAiGhost(Dictionary<int, (int Col, int Row)> before)
    {
        foreach (var unit in _game.Units)
        {
            if (unit.Side != ConquestSide.Enemy)
                continue;

            if (!before.TryGetValue(unit.Id, out var old) || old == (unit.Col, unit.Row))
                continue;

            var distance = Math.Max(1, ConquestGame.Distance(old.Col, old.Row, unit.Col, unit.Row));
            _unitTargetAngles[unit.Id] = AngleBetween(old, (unit.Col, unit.Row));
            _motions[unit.Id] = new UnitMotion
            {
                Unit = unit,
                Path = new List<(int Col, int Row)> { old, (unit.Col, unit.Row) },
                MoveLogical = false,
                StepSeconds = distance / CellsPerSecond(unit.Kind),
            };

            // 一次只演一个，免得几个单位叠在一起同时滑
            return;
        }
    }

    private void StartMove(ConquestUnit unit, List<(int Col, int Row)> path)
    {
        var motion = new UnitMotion
        {
            Unit = unit,
            Path = path,
            MoveLogical = true,
            StepSeconds = 1f / CellsPerSecond(unit.Kind),
        };

        _motions[unit.Id] = motion;
        UpdateMotionAngle(motion);
        _selected = null;
        _reach = new Dictionary<(int Col, int Row), int>();
        _targets = new List<ConquestUnit>();
    }

    /// <summary>移动速度（格/秒），与测试模式 rules 的数值一致。</summary>
    private static float CellsPerSecond(ConquestUnitKind kind) => kind switch
    {
        ConquestUnitKind.Infantry => InfantryCellsPerSecond,
        ConquestUnitKind.Tank => TankCellsPerSecond,
        _ => ArtilleryCellsPerSecond,
    };

    /// <summary>
    /// 车体按测试模式的转速平滑转向，步兵直接换向。
    /// 每帧都推进，所以走到一半改变方向时也能看出车头慢慢摆过去。
    /// </summary>
    private void UpdateAngles(float delta)
    {
        foreach (var unit in _game.Units)
        {
            if (!_unitAngles.TryGetValue(unit.Id, out var current))
            {
                current = DefaultUnitAngle;
                _unitAngles[unit.Id] = current;
            }

            if (!_unitTargetAngles.TryGetValue(unit.Id, out var target))
                continue;

            if (unit.Kind == ConquestUnitKind.Infantry)
            {
                _unitAngles[unit.Id] = target;
                continue;
            }

            var step = VehicleTurnDegreesPerSecond * MathF.PI / 180f * delta;
            _unitAngles[unit.Id] = RotateTowards(current, target, step);
        }
    }

    private static float RotateTowards(float current, float target, float maxStep)
    {
        var difference = NormalizeAngle(target - current);
        if (MathF.Abs(difference) <= maxStep)
            return target;

        return current + MathF.Sign(difference) * maxStep;
    }

    private static float NormalizeAngle(float angle)
    {
        while (angle > MathF.PI)
            angle -= MathF.PI * 2f;
        while (angle < -MathF.PI)
            angle += MathF.PI * 2f;

        return angle;
    }

    private void UpdateMotions(float delta)
    {
        if (_motions.Count == 0)
            return;

        List<UnitMotion>? finished = null;
        foreach (var motion in _motions.Values)
        {
            motion.Progress += delta / motion.StepSeconds;

            while (motion.Progress >= 1f)
            {
                motion.Progress -= 1f;
                motion.Step++;

                if (motion.Step >= motion.Path.Count - 1)
                {
                    (finished ??= new List<UnitMotion>()).Add(motion);
                    break;
                }

                UpdateMotionAngle(motion);
            }
        }

        if (finished is null)
            return;

        foreach (var motion in finished)
            FinishMotion(motion);
    }

    private void FinishMotion(UnitMotion motion)
    {
        var unit = motion.Unit;
        var target = motion.Path[^1];

        _motions.Remove(unit.Id);

        if (motion.MoveLogical && _game.Units.Contains(unit))
            _game.MoveUnit(unit, target.Col, target.Row);

        // 玩家可能已经点了别的单位，只有空手且轮到自己时才把刚走完的单位选中
        if (_selected is null && !_aiThinking && _game.Turn == ConquestSide.Player
            && !_game.GameOver && _game.Units.Contains(unit))
        {
            SelectUnit(unit);
        }
    }

    private void UpdateMotionAngle(UnitMotion motion)
    {
        var index = Math.Clamp(motion.Step, 0, motion.Path.Count - 2);
        _unitTargetAngles[motion.Unit.Id] = AngleBetween(motion.Path[index], motion.Path[index + 1]);
    }

    private static float AngleBetween((int Col, int Row) from, (int Col, int Row) to)
    {
        var a = FlatCenter(from.Col, from.Row);
        var b = FlatCenter(to.Col, to.Row);
        return MathF.Atan2(b.Y - a.Y, b.X - a.X);
    }

    private void EndPlayerTurn()
    {
        if (_aiThinking || _game.GameOver || _game.Turn != ConquestSide.Player)
            return;

        ClearSelection();
        _game.BeginEnemyTurn();
        _aiThinking = true;
        _aiTimer = 0.7f;
    }

    private void HandleMapClick()
    {
        if (_hoverCell is not { } cell)
            return;

        var clicked = _game.UnitAt(cell.Col, cell.Row);

        if (_selected is not null)
        {
            if (clicked is not null && clicked.Side == _selected.Side)
            {
                if (clicked.Id == _selected.Id)
                    ClearSelection();
                else
                    SelectUnit(clicked);

                return;
            }

            if (clicked is not null && _game.CanAttack(_selected, clicked))
            {
                _game.AttackUnit(_selected, clicked);
                ClearSelection();
                return;
            }

            if (_reach.ContainsKey((cell.Col, cell.Row)))
            {
                var path = _game.FindPath(_selected, cell.Col, cell.Row);
                if (path.Count > 1)
                {
                    StartMove(_selected, path);
                }
                else
                {
                    _game.MoveUnit(_selected, cell.Col, cell.Row);
                    RefreshSelection();
                }

                return;
            }

            ClearSelection();
            return;
        }

        if (clicked is not null && clicked.Side == ConquestSide.Player)
            SelectUnit(clicked);
    }

    private void SelectUnit(ConquestUnit unit)
    {
        // 已经在路上的单位不接受新指令，避免同一支部队叠出两段移动
        if (_motions.ContainsKey(unit.Id))
            return;

        _selected = unit;
        _reach = _game.Reachable(unit);
        _targets = _game.AttackTargets(unit);
    }

    private void RefreshSelection()
    {
        if (_selected is null)
            return;

        var stillAlive = false;
        foreach (var unit in _game.Units)
            if (unit.Id == _selected.Id)
            {
                stillAlive = true;
                break;
            }

        if (!stillAlive || _game.GameOver)
            ClearSelection();
        else
            SelectUnit(_selected);
    }

    private void ClearSelection()
    {
        _selected = null;
        _reach = new Dictionary<(int Col, int Row), int>();
        _targets = new List<ConquestUnit>();
    }

    private (float X, float Y) HexCenter(int col, int row)
    {
        var (flatX, flatY) = FlatCenter(col, row);
        return Project(flatX, flatY);
    }

    private (int Col, int Row)? HexAt(float mouseX, float mouseY)
    {
        var (flatX, flatY) = Unproject(mouseX, mouseY);

        // 平面空间里用轴向坐标反推所在六边形，再做一次 cube 取整
        var q = (MathF.Sqrt(3f) / 3f * flatX - flatY / 3f) / HexRadius;
        var r = 2f * flatY / (3f * HexRadius);
        var s = -q - r;

        var rq = MathF.Round(q);
        var rr = MathF.Round(r);
        var rs = MathF.Round(s);

        var dq = MathF.Abs(rq - q);
        var dr = MathF.Abs(rr - r);
        var ds = MathF.Abs(rs - s);

        if (dq > dr && dq > ds)
            rq = -rr - rs;
        else if (dr > ds)
            rr = -rq - rs;

        var row = (int)rr;
        var col = (int)rq + (row - (row & 1)) / 2;

        return ConquestGame.InBounds(col, row) ? (col, row) : null;
    }

    private void ComputeHexPoints(int col, int row)
    {
        var (flatX, flatY) = FlatCenter(col, row);
        for (var i = 0; i < 6; i++)
        {
            var (ox, oy) = FlatHexOffsets[i];
            _hexPoints[i] = Project(flatX + ox, flatY + oy);
        }
    }

    private void FillHexPolygon(SpriteRenderer renderer, int col, int row, float r, float g, float b,
        float alpha)
    {
        ComputeHexPoints(col, row);
        var (cx, cy) = HexCenter(col, row);

        for (var i = 0; i < 6; i++)
        {
            var a = _hexPoints[i];
            var c = _hexPoints[(i + 1) % 6];
            renderer.FillTriangle(cx, cy, a.X, a.Y, c.X, c.Y, r, g, b, alpha);
        }
    }

    /// <summary>沿六边形轮廓画线；scale 用来画城市那种缩进一圈的阵营色环。</summary>
    private void AddHexOutline(SpriteRenderer renderer, int col, int row, float scale, float alpha,
        float r, float g, float b, float thickness)
    {
        ComputeHexPoints(col, row);
        var (cx, cy) = HexCenter(col, row);

        for (var i = 0; i < 6; i++)
        {
            var a = _hexPoints[i];
            var c = _hexPoints[(i + 1) % 6];
            renderer.AddLine(cx + (a.X - cx) * scale, cy + (a.Y - cy) * scale,
                cx + (c.X - cx) * scale, cy + (c.Y - cy) * scale,
                thickness, r, g, b, alpha);
        }
    }
    private void DrawMap(SpriteRenderer renderer)
    {
        EnsureMapArt();
        var art = _mapArt;
        if (art is null)
            return;

        renderer.Draw(art.Texture, art.Left, art.Top, art.Texture.Width, art.Texture.Height, 1f);
        DrawCliffs(renderer);
        DrawMountainPeaks(renderer);
        DrawForestTrees(renderer);
        DrawDynamicLighting(renderer);
        DrawWaterShimmer(renderer);
        DrawBridges(renderer);
        DrawCityMarkers(renderer);
    }

    /// <summary>
    /// 在每格山地上叠两座预渲染的岩峰贴图：轮廓破开六边形、底部带阴影、
    /// 岩石贴图本身自带纹理，读起来是真正的山体而不是平顶高台。
    /// </summary>
    private void DrawMountainPeaks(SpriteRenderer renderer)
    {
        var sprites = EnsurePeakSprites();
        var cells = new List<(int Col, int Row, float Y)>();
        for (var row = 0; row < ConquestGame.Rows; row++)
        {
            for (var col = 0; col < ConquestGame.Columns; col++)
            {
                if (_game.Cell(col, row).Terrain != ConquestTerrain.Mountain)
                    continue;

                cells.Add((col, row, HexCenter(col, row).Y));
            }
        }

        if (cells.Count == 0)
            return;

        cells.Sort((left, right) => left.Y.CompareTo(right.Y));

        foreach (var (col, row, _) in cells)
        {
            var (cx, cy) = HexCenter(col, row);
            var seed = Hash01(col * 73856093 ^ row * 19349663);
            var seed2 = Hash01(col * 19349663 ^ row * 83492791);
            var radius = _hexScreenRadius;

            // 后方压低的山脊
            var backWidth = radius * 1.92f;
            DrawPeakSprite(renderer, sprites[(int)(seed2 * sprites.Length) % sprites.Length],
                cx - radius * 0.52f, cy + radius * 0.42f, backWidth, radius * 1.42f, 0.95f);

            // 前方的主山体
            var frontWidth = radius * 2.35f;
            DrawPeakSprite(renderer, sprites[(int)(seed * sprites.Length) % sprites.Length],
                cx + (seed - 0.5f) * radius * 0.22f, cy + radius * 0.62f,
                frontWidth, radius * 1.72f, 1f);
        }
    }

    private static void DrawPeakSprite(SpriteRenderer renderer, Texture texture, float centerX,
        float bottomY, float width, float height, float alpha)
    {
        // 山脚落在地面上的投影
        renderer.Fill(centerX - width * 0.40f + 3f, bottomY - height * 0.14f,
            width * 0.80f, height * 0.16f, 0.02f, 0.03f, 0.02f, 0.22f * alpha);
        renderer.Draw(texture, centerX - width * 0.5f, bottomY - height, width, height, alpha);
    }

    /// <summary>
    /// 在森林格上摆放几棵预渲染的树：位置、大小、树种由格子坐标确定，
    /// 树冠随 _time 轻微摆动，让森林从纯色块变成有体积的林片。
    /// </summary>
    private void DrawForestTrees(SpriteRenderer renderer)
    {
        var sprites = EnsureTreeSprites();
        if (sprites.Length == 0)
            return;

        var radius = _hexScreenRadius;
        var trees = new List<(float BaseX, float BaseY, float Width, float Height, float Phase, Texture Sprite)>();

        for (var row = 0; row < ConquestGame.Rows; row++)
        {
            for (var col = 0; col < ConquestGame.Columns; col++)
            {
                if (_game.Cell(col, row).Terrain != ConquestTerrain.Forest)
                    continue;

                var (cx, cy) = HexCenter(col, row);
                var count = 6 + (int)(Hash01(col * 83492791 ^ row * 40503) * 3f);
                for (var i = 0; i < count; i++)
                {
                    var sx = Hash01(col * 73856093 ^ row * 19349663 ^ i * 83492791);
                    var sy = Hash01(col * 19349663 ^ row * 73856093 ^ i * 51539607);
                    var safeX = Hash01(col * 40503 ^ row * 83492791 ^ i * 51539607);

                    var sprite = sprites[(int)(safeX * sprites.Length) % sprites.Length];
                    var height = radius * (1.02f + sy * 0.52f);
                    var width = height * sprite.Width / sprite.Height;

                    var baseX = cx + (sx - 0.5f) * radius * 1.18f;
                    var baseY = cy + (sy - 0.52f) * radius * 0.82f;
                    trees.Add((baseX, baseY, width, height, safeX * 6.2831853f, sprite));
                }
            }
        }

        if (trees.Count == 0)
            return;

        // 按树脚位置从后往前画，前排树会自然遮住后排
        trees.Sort((left, right) => left.BaseY.CompareTo(right.BaseY));

        foreach (var tree in trees)
        {
            var sway = MathF.Sin(_time * 1.6f + tree.Phase) * 1.1f;
            renderer.Fill(tree.BaseX - tree.Width * 0.28f + 2f, tree.BaseY - tree.Height * 0.035f,
                tree.Width * 0.56f, tree.Height * 0.07f, 0.02f, 0.04f, 0.02f, 0.16f);
            renderer.Draw(tree.Sprite, tree.BaseX - tree.Width * 0.5f + sway,
                tree.BaseY - tree.Height, tree.Width, tree.Height, 1f);
        }
    }

    private static Texture[]? _treeSprites;

    private static Texture[] EnsureTreeSprites()
    {
        if (_treeSprites is not null)
            return _treeSprites;

        var sprites = new List<Texture>();
        foreach (var name in new[] { "tree_a", "tree_b" })
        {
            try
            {
                var path = Path.Combine(AppContext.BaseDirectory, "Modes", "Terrain", name + ".png");
                sprites.Add(Texture.FromFile(path));
            }
            catch
            {
                // 缺图时森林退回烘焙地表
            }
        }

        _treeSprites = sprites.ToArray();
        return _treeSprites;
    }

    private static Texture[]? _peakSprites;

    /// <summary>加载 AI 生成、洋红底已抠成透明的山体贴图。</summary>
    private static Texture[] EnsurePeakSprites()
    {
        if (_peakSprites is not null)
            return _peakSprites;

        var sprites = new List<Texture>();
        foreach (var name in new[] { "peak_a", "peak_b" })
        {
            try
            {
                var path = Path.Combine(AppContext.BaseDirectory, "Modes", "Terrain", name + ".png");
                sprites.Add(Texture.FromFile(path));
            }
            catch
            {
                // 缺图时跳过，山地退回纯烘焙地形
            }
        }

        _peakSprites = sprites.ToArray();
        return _peakSprites;
    }

    private static float Hash01(int value)
    {
        unchecked
        {
            var x = (uint)value;
            x ^= x >> 16;
            x *= 0x7feb352d;
            x ^= x >> 15;
            x *= 0x846ca68b;
            x ^= x >> 16;
            return (x & 0xFFFFFF) / 16777216f;
        }
    }

    /// <summary>
    /// 把山体、丘陵比邻格高的下缘挤出崖壁。用竖直四边形而不是粗线，
    /// 保证崖壁贴合六边形轮廓；上缘补一条受光高光，下缘压一条暗边。
    /// </summary>
    private void DrawCliffs(SpriteRenderer renderer)
    {
        var walls = new List<(float MidY, float Ax, float Ay, float Bx, float By, float Drop,
            ConquestTerrain Terrain)>();

        for (var row = 0; row < ConquestGame.Rows; row++)
        {
            for (var col = 0; col < ConquestGame.Columns; col++)
            {
                var cell = _game.Cell(col, row);
                if (cell.Terrain != ConquestTerrain.Mountain && cell.Terrain != ConquestTerrain.Hill)
                    continue;

                ComputeHexPoints(col, row);
                var (cx, cy) = HexCenter(col, row);

                for (var i = 0; i < 6; i++)
                {
                    var a = _hexPoints[i];
                    var b = _hexPoints[(i + 1) % 6];
                    var midX = (a.X + b.X) * 0.5f;
                    var midY = (a.Y + b.Y) * 0.5f;
                    var dx = midX - cx;
                    var dy = midY - cy;
                    var length = MathF.Sqrt(dx * dx + dy * dy);
                    if (length < 0.001f)
                        continue;

                    var neighbor = HexAt(midX + dx / length * 4f, midY + dy / length * 4f);
                    var neighborElevation = neighbor is { } hit
                        ? _game.Cell(hit.Col, hit.Row).Elevation
                        : -10;

                    var difference = cell.Elevation - neighborElevation;

                    if (midY - cy < 2f)
                    {
                        // 朝阳光的上缘补一条亮边，强调被照亮的分水线
                        if (difference >= 8)
                            walls.Add((midY, a.X, a.Y, b.X, b.Y, 0f, cell.Terrain));
                        continue;
                    }

                    if (difference < 8)
                        continue;

                    var drop = difference * 0.46f * _isoScale;
                    if (drop < 2f)
                        continue;

                    walls.Add((midY, a.X, a.Y, b.X, b.Y, drop, cell.Terrain));
                }
            }
        }

        if (walls.Count == 0)
            return;

        walls.Sort((left, right) => left.MidY.CompareTo(right.MidY));

        foreach (var wall in walls)
        {
            var (r, g, b) = CliffColor(wall.Terrain);

            if (wall.Drop <= 0f)
            {
                renderer.DrawLine(wall.Ax, wall.Ay, wall.Bx, wall.By, 1.2f,
                    r * 1.35f, g * 1.32f, b * 1.25f, 0.5f);
                continue;
            }

            var mid1Y = wall.Ay + wall.Drop * 0.38f;
            var mid2Y = wall.By + wall.Drop * 0.38f;
            var bot1Y = wall.Ay + wall.Drop;
            var bot2Y = wall.By + wall.Drop;

            // 上半段受光，下半段背光
            renderer.FillTriangle(wall.Ax, wall.Ay, wall.Bx, wall.By, wall.Bx, mid2Y,
                r * 0.88f, g * 0.88f, b * 0.88f, 1f);
            renderer.FillTriangle(wall.Ax, wall.Ay, wall.Bx, mid2Y, wall.Ax, mid1Y,
                r * 0.88f, g * 0.88f, b * 0.88f, 1f);
            renderer.FillTriangle(wall.Ax, mid1Y, wall.Bx, mid2Y, wall.Bx, bot2Y,
                r * 0.5f, g * 0.5f, b * 0.5f, 1f);
            renderer.FillTriangle(wall.Ax, mid1Y, wall.Bx, bot2Y, wall.Ax, bot1Y,
                r * 0.5f, g * 0.5f, b * 0.5f, 1f);

            // 顶部亮线 + 底部暗线，让崖壁有转折
            renderer.DrawLine(wall.Ax, wall.Ay, wall.Bx, wall.By, 1.2f,
                r * 1.3f, g * 1.27f, b * 1.2f, 0.55f);
            renderer.DrawLine(wall.Ax, bot1Y, wall.Bx, bot2Y, 1.2f,
                r * 0.28f, g * 0.28f, b * 0.28f, 0.7f);
        }
    }

    private static (float R, float G, float B) CliffColor(ConquestTerrain terrain) => terrain switch
    {
        ConquestTerrain.Mountain => (0.42f, 0.40f, 0.37f),
        ConquestTerrain.Hill => (0.34f, 0.31f, 0.21f),
        ConquestTerrain.Forest => (0.17f, 0.19f, 0.13f),
        ConquestTerrain.City => (0.30f, 0.29f, 0.28f),
        ConquestTerrain.Desert => (0.60f, 0.51f, 0.34f),
        ConquestTerrain.Swamp => (0.16f, 0.18f, 0.11f),
        _ => (0.30f, 0.25f, 0.17f),
    };

    /// <summary>桥梁：沿两端陆地的连线画出桥面、木板与栏杆。</summary>
    private void DrawBridges(SpriteRenderer renderer)
    {
        var scale = Math.Clamp(_hexScreenRadius / HexRadius, 0.6f, 1.15f);
        var batchOpen = false;

        for (var row = 0; row < ConquestGame.Rows; row++)
        {
            for (var col = 0; col < ConquestGame.Columns; col++)
            {
                if (_game.Cell(col, row).Terrain != ConquestTerrain.Bridge)
                    continue;

                var land = new List<(float X, float Y)>();
                foreach (var next in _game.Neighbors(col, row))
                {
                    var terrain = _game.Cell(next.Col, next.Row).Terrain;
                    if (terrain == ConquestTerrain.Water || terrain == ConquestTerrain.Bridge)
                        continue;

                    land.Add(HexCenter(next.Col, next.Row));
                }

                if (land.Count == 0)
                    continue;

                var (cx, cy) = HexCenter(col, row);
                float dx;
                float dy;
                if (land.Count >= 2)
                {
                    dx = land[^1].X - land[0].X;
                    dy = land[^1].Y - land[0].Y;
                }
                else
                {
                    dx = cx - land[0].X;
                    dy = cy - land[0].Y;
                }

                var length = MathF.Sqrt(dx * dx + dy * dy);
                if (length < 0.001f)
                    continue;

                dx /= length;
                dy /= length;
                var px = -dy;
                var py = dx;
                var half = _hexScreenRadius * 1.02f;
                var width = 16f * scale;

                if (!batchOpen)
                {
                    renderer.BeginLineBatch();
                    batchOpen = true;
                }

                // 桥下投影
                renderer.AddLine(cx - dx * half + 3f * scale, cy - dy * half + 5f * scale,
                    cx + dx * half + 3f * scale, cy + dy * half + 5f * scale,
                    width * 1.05f, 0.02f, 0.03f, 0.02f, 0.35f);
                // 桥面
                renderer.AddLine(cx - dx * half, cy - dy * half, cx + dx * half, cy + dy * half,
                    width, 0.44f, 0.33f, 0.20f, 1f);
                // 木板横纹
                for (var step = -3; step <= 3; step++)
                {
                    var t = step * 0.28f;
                    var mx = cx + dx * half * t;
                    var my = cy + dy * half * t;
                    renderer.AddLine(mx - px * width * 0.44f, my - py * width * 0.44f,
                        mx + px * width * 0.44f, my + py * width * 0.44f,
                        1.3f, 0.66f, 0.52f, 0.32f, 0.9f);
                }
                // 两侧栏杆
                renderer.AddLine(cx - dx * half - px * width * 0.52f, cy - dy * half - py * width * 0.52f,
                    cx + dx * half - px * width * 0.52f, cy + dy * half - py * width * 0.52f,
                    2f, 0.30f, 0.23f, 0.14f, 0.95f);
                renderer.AddLine(cx - dx * half + px * width * 0.52f, cy - dy * half + py * width * 0.52f,
                    cx + dx * half + px * width * 0.52f, cy + dy * half + py * width * 0.52f,
                    2f, 0.30f, 0.23f, 0.14f, 0.95f);
            }
        }

        if (batchOpen)
            renderer.EndLineBatch();
    }

    private void EnsureMapArt()
    {
        if (_mapArt is not null && MathF.Abs(_mapArtScale - _isoScale) < 0.0001f &&
            MathF.Abs(_mapArtOffsetX - _isoOffsetX) < 0.5f &&
            MathF.Abs(_mapArtOffsetY - _isoOffsetY) < 0.5f)
            return;

        _mapArt?.Texture.Dispose();
        _mapArt = ConquestTerrainArt.Build(_game, _isoScale, _isoOffsetX, _isoOffsetY, HexRadius,
            HexWidth, RowStep);
        _mapArtScale = _isoScale;
        _mapArtOffsetX = _isoOffsetX;
        _mapArtOffsetY = _isoOffsetY;
    }

    private void DrawHexGrid(SpriteRenderer renderer)
    {
        // 深色描边勾出每一格；只有相邻格之间才补一条微亮高光，
        // 棋盘外缘不画高光，避免在黑色背景上勾出一条假海岸线。
        renderer.BeginLineBatch();
        for (var row = 0; row < ConquestGame.Rows; row++)
        {
            for (var col = 0; col < ConquestGame.Columns; col++)
            {
                ComputeHexPoints(col, row);
                var (cx, cy) = HexCenter(col, row);

                for (var i = 0; i < 6; i++)
                {
                    var a = _hexPoints[i];
                    var b = _hexPoints[(i + 1) % 6];

                    renderer.AddLine(a.X, a.Y, b.X, b.Y, 1f, 0.02f, 0.03f, 0.02f, 0.10f);

                    if (!HasNeighborAcrossEdge(col, row, i))
                        continue;

                    renderer.AddLine(cx + (a.X - cx) * 0.93f, cy + (a.Y - cy) * 0.93f,
                        cx + (b.X - cx) * 0.93f, cy + (b.Y - cy) * 0.93f,
                        1f, 0.92f, 0.95f, 0.85f, 0.03f);
                }
            }
        }
        renderer.EndLineBatch();
    }

    /// <summary>这条六边形边对面是否还有正常格子；棋盘外缘返回 false。</summary>
    private bool HasNeighborAcrossEdge(int col, int row, int edge)
    {
        var (flatX, flatY) = FlatCenter(col, row);
        var (ax, ay) = FlatHexOffsets[edge];
        var (bx, by) = FlatHexOffsets[(edge + 1) % 6];
        var mx = (ax + bx) * 0.5f;
        var my = (ay + by) * 0.5f;
        var length = MathF.Sqrt(mx * mx + my * my);
        if (length < 0.001f)
            return false;

        var ux = mx / length;
        var uy = my / length;

        foreach (var next in _game.Neighbors(col, row))
        {
            var (nx, ny) = FlatCenter(next.Col, next.Row);
            var dx = nx - flatX;
            var dy = ny - flatY;
            var distance = MathF.Sqrt(dx * dx + dy * dy);
            if (distance < 0.001f)
                continue;

            if ((dx * ux + dy * uy) / distance > 0.94f)
                return true;
        }

        return false;
    }

    /// <summary>海面上的动态波纹：只画在海洋格，成本很低。</summary>
    private void DrawWaterShimmer(SpriteRenderer renderer)
    {
        var scale = Math.Clamp(_hexScreenRadius / HexRadius, 0.5f, 1.2f);
        renderer.BeginLineBatch();
        for (var row = 0; row < ConquestGame.Rows; row++)
        {
            for (var col = 0; col < ConquestGame.Columns; col++)
            {
                if (_game.Cell(col, row).Terrain != ConquestTerrain.Water)
                    continue;

                var (cx, cy) = HexCenter(col, row);
                var phase = _time * 1.5f + (col * 1.7f + row * 2.3f);

                for (var wave = 0; wave < 2; wave++)
                {
                    var drift = MathF.Sin(phase + wave * 2.1f) * 11f * scale;
                    var y = cy - 9f * scale + wave * 14f * scale + MathF.Sin(phase * 0.7f + wave) * 3f * scale;
                    renderer.AddLine(cx - 11f * scale + drift, y, cx + 11f * scale + drift, y, 1.4f,
                        0.55f, 0.78f, 0.80f, 0.17f);
                }
            }
        }
        renderer.EndLineBatch();
    }

    /// <summary>
    /// 动态光照：整张棋盘上缓慢飘过的云影、山脉上随呼吸游走的暖色日光、
    /// 沙漠里升腾的热浪微光与闪烁的沙粒高光。全部是低透明度叠加，不重烘焙地形图。
    /// </summary>
    private void DrawDynamicLighting(SpriteRenderer renderer)
    {
        var art = _mapArt;
        if (art is null)
            return;

        DrawCloudShadows(renderer, art);
        DrawMountainSunlight(renderer);
        DrawDesertShimmer(renderer);
    }

    /// <summary>两层不同速度、不同尺度的云影叠出视差，随时间平移并平铺满整张棋盘。</summary>
    private void DrawCloudShadows(SpriteRenderer renderer, ConquestMapArt art)
    {
        var texture = _cloudShadowTexture ?? BuildCloudShadowTexture();
        _cloudShadowTexture = texture;

        var right = art.Left + art.Texture.Width;
        var bottom = art.Top + art.Texture.Height;

        DrawCloudLayer(renderer, texture, art.Left, art.Top, right, bottom,
            520f, _time * 10f, _time * 3.5f, 0.26f);
        DrawCloudLayer(renderer, texture, art.Left, art.Top, right, bottom,
            780f, _time * 6f, _time * 2.2f, 0.16f);
    }

    private static void DrawCloudLayer(SpriteRenderer renderer, Texture texture, float left, float top,
        float right, float bottom, float tile, float driftX, float driftY, float alpha)
    {
        var startX = left - PositiveMod(driftX, tile);
        var startY = top - PositiveMod(driftY, tile);

        for (var y = startY; y < bottom; y += tile)
        {
            for (var x = startX; x < right; x += tile)
                renderer.Draw(texture, x, y, tile, tile, alpha);
        }
    }

    private static float PositiveMod(float value, float period)
    {
        var m = value % period;
        return m < 0f ? m + period : m;
    }

    /// <summary>山脊上的日光：光斑沿山体缓慢来回移动，并做出呼吸式的明暗变化。</summary>
    private void DrawMountainSunlight(SpriteRenderer renderer)
    {
        var glow = _softGlowTexture ?? BuildSoftGlowTexture();
        _softGlowTexture = glow;
        var scale = Math.Clamp(_hexScreenRadius / HexRadius, 0.5f, 1.2f);

        for (var row = 0; row < ConquestGame.Rows; row++)
        {
            for (var col = 0; col < ConquestGame.Columns; col++)
            {
                if (_game.Cell(col, row).Terrain != ConquestTerrain.Mountain)
                    continue;

                var seed = Hash01(col * 83492791 ^ row * 73856093);
                var (cx, cy) = HexCenter(col, row);

                var drift = MathF.Sin(_time * 0.33f + seed * 6.2831853f);
                var breathe = 0.5f + 0.5f * MathF.Sin(_time * 0.62f + seed * 11f);
                var size = _hexScreenRadius * (1.9f + breathe * 0.5f);
                var x = cx + drift * _hexScreenRadius * 0.35f - size * 0.5f;
                var y = cy - _hexScreenRadius * 0.45f - size * 0.5f + drift * 3f * scale;

                renderer.Draw(glow, x, y, size, size, 0.12f + breathe * 0.10f);
            }
        }
    }

    /// <summary>沙漠热浪：每格叠一层上下浮动的暖色微光，再撒几颗位置固定、亮度闪烁的沙粒反光。</summary>
    private void DrawDesertShimmer(SpriteRenderer renderer)
    {
        var glow = _softGlowTexture ?? BuildSoftGlowTexture();
        _softGlowTexture = glow;
        var scale = Math.Clamp(_hexScreenRadius / HexRadius, 0.5f, 1.2f);
        var fleck = MathF.Max(2f, 2.8f * scale);

        for (var row = 0; row < ConquestGame.Rows; row++)
        {
            for (var col = 0; col < ConquestGame.Columns; col++)
            {
                if (_game.Cell(col, row).Terrain != ConquestTerrain.Desert)
                    continue;

                var seed = Hash01(col * 374761393 ^ row * 668265263);
                var (cx, cy) = HexCenter(col, row);

                var shimmer = MathF.Sin(_time * 1.9f + seed * 17f);
                var width = _hexScreenRadius * (1.75f + shimmer * 0.08f);
                var glowAlpha = 0.070f + 0.050f * (0.5f + 0.5f * MathF.Sin(_time * 0.8f + seed * 23f));
                renderer.Draw(glow, cx - width * 0.5f, cy - width * 0.5f + shimmer * 2.6f * scale,
                    width, width, glowAlpha);

                for (var i = 0; i < 4; i++)
                {
                    var h1 = Hash01(col * 92837111 + row * 689287499 + i * 524287 + 3);
                    var h2 = Hash01(col * 689287499 + row * 92837111 + i * 374761393 + 29);
                    var h3 = Hash01(col * 374761393 + row * 524287 + i * 668265263 + 71);

                    var twinkle = MathF.Pow(MathF.Max(0f, MathF.Sin(_time * (2.1f + h3 * 2.6f) + h3 * 31f)), 6f);
                    var alpha = twinkle * 0.75f;
                    if (alpha < 0.02f)
                        continue;

                    var px = cx + (h1 - 0.5f) * _hexScreenRadius * 1.5f;
                    var py = cy + (h2 - 0.5f) * _hexScreenRadius * 0.9f;
                    renderer.Fill(px - fleck * 0.5f, py - fleck * 0.5f, fleck, fleck,
                        1f, 0.97f, 0.80f, alpha);
                }
            }
        }
    }

    private static Texture? _cloudShadowTexture;
    private static Texture? _softGlowTexture;

    /// <summary>生成一张 512 见方、四边可无缝衔接的云影纹理（近黑色，alpha 为云团密度）。</summary>
    private static Texture BuildCloudShadowTexture()
    {
        const int size = 512;
        var rgba = new byte[size * size * 4];

        for (var y = 0; y < size; y++)
        {
            var fy = y / (float)size;
            for (var x = 0; x < size; x++)
            {
                var fx = x / (float)size;
                var noise = PeriodicNoise(fx, fy, 5) * 0.55f
                          + PeriodicNoise(fx, fy, 11) * 0.28f
                          + PeriodicNoise(fx, fy, 23) * 0.17f;

                // 只保留噪声里较高的部分，低处完全透明，形成边缘柔和的云团
                var density = Math.Clamp((noise - 0.50f) / 0.32f, 0f, 1f);
                density = density * density * (3f - 2f * density);

                var index = (y * size + x) * 4;
                rgba[index] = 12;
                rgba[index + 1] = 16;
                rgba[index + 2] = 26;
                rgba[index + 3] = (byte)(density * 255f);
            }
        }

        return Texture.FromPixels(size, size, rgba);
    }

    /// <summary>生成一张 128 见方的暖色柔光，中心最亮，边缘平滑衰减到全透明。</summary>
    private static Texture BuildSoftGlowTexture()
    {
        const int size = 128;
        var rgba = new byte[size * size * 4];

        for (var y = 0; y < size; y++)
        {
            var dy = (y + 0.5f) / size * 2f - 1f;
            for (var x = 0; x < size; x++)
            {
                var dx = (x + 0.5f) / size * 2f - 1f;
                var distance = MathF.Sqrt(dx * dx + dy * dy);
                var falloff = Math.Clamp(1f - distance, 0f, 1f);
                falloff = falloff * falloff * falloff;

                var index = (y * size + x) * 4;
                rgba[index] = 255;
                rgba[index + 1] = 216;
                rgba[index + 2] = 156;
                rgba[index + 3] = (byte)(falloff * 255f);
            }
        }

        return Texture.FromPixels(size, size, rgba);
    }

    /// <summary>周期性格点噪声：坐标按整数周期回绕，保证拼成一整片时接缝不可见。</summary>
    private static float PeriodicNoise(float fx, float fy, int period)
    {
        var gx = fx * period;
        var gy = fy * period;
        var x0 = (int)MathF.Floor(gx);
        var y0 = (int)MathF.Floor(gy);

        var tx = gx - x0;
        var ty = gy - y0;
        tx = tx * tx * (3f - 2f * tx);
        ty = ty * ty * (3f - 2f * ty);

        static int Wrap(int value, int wrapPeriod)
        {
            var m = value % wrapPeriod;
            return m < 0 ? m + wrapPeriod : m;
        }

        float Corner(int ix, int iy) => Hash01(Wrap(ix, period) * 374761393 + Wrap(iy, period) * 668265263);

        var n00 = Corner(x0, y0);
        var n10 = Corner(x0 + 1, y0);
        var n01 = Corner(x0, y0 + 1);
        var n11 = Corner(x0 + 1, y0 + 1);

        var top = n00 + (n10 - n00) * tx;
        var bottom = n01 + (n11 - n01) * tx;
        return top + (bottom - top) * ty;
    }

    /// <summary>城市归属会变，所以旗帜与阵营色环每帧现画，不烘焙进地形图。</summary>
    private void DrawCityMarkers(SpriteRenderer renderer)
    {
        var scale = Math.Clamp(_hexScreenRadius / HexRadius, 0.6f, 1.1f);
        for (var row = 0; row < ConquestGame.Rows; row++)
        {
            for (var col = 0; col < ConquestGame.Columns; col++)
            {
                var cell = _game.Cell(col, row);
                if (!cell.IsCity)
                    continue;

                var (cx, cy) = HexCenter(col, row);
                var (r, g, b) = cell.CityOwner switch
                {
                    ConquestSide.Player => PlayerColor,
                    ConquestSide.Enemy => EnemyColor,
                    _ => (0.78f, 0.78f, 0.72f),
                };

                renderer.BeginLineBatch();
                AddHexOutline(renderer, col, row, 0.64f, 0.55f, r, g, b, 2.2f);
                renderer.EndLineBatch();

                renderer.DrawLine(cx + 11f * scale, cy - 16f * scale, cx + 11f * scale, cy - 38f * scale,
                    2f, 0.88f, 0.88f, 0.82f, 0.95f);
                renderer.FillTriangle(cx + 11f * scale, cy - 38f * scale,
                    cx + 11f * scale, cy - 26f * scale, cx + 28f * scale, cy - 32f * scale,
                    r, g, b, 1f);
            }
        }
    }

    private void DrawHighlights(SpriteRenderer renderer)
    {
        if (_selected is not null)
        {
            FillHexPolygon(renderer, _selected.Col, _selected.Row, Gold.R, Gold.G, Gold.B, 0.16f);
            renderer.BeginLineBatch();
            AddHexOutline(renderer, _selected.Col, _selected.Row, 0.96f, 0.95f, Gold.R, Gold.G, Gold.B, 2.6f);
            renderer.EndLineBatch();
        }

        var (cr, cg, cb) = (0.35f, 0.62f, 1f);
        foreach (var cell in _reach.Keys)
            FillHexPolygon(renderer, cell.Col, cell.Row, cr, cg, cb, 0.20f);

        if (_reach.Count > 0)
        {
            renderer.BeginLineBatch();
            foreach (var cell in _reach.Keys)
                AddHexOutline(renderer, cell.Col, cell.Row, 0.97f, 0.5f, cr, cg, cb, 1.5f);
            renderer.EndLineBatch();
        }

        var crossScale = Math.Clamp(_hexScreenRadius / HexRadius, 0.6f, 1.1f);
        foreach (var target in _targets)
        {
            FillHexPolygon(renderer, target.Col, target.Row, 1f, 0.25f, 0.18f, 0.20f);
            renderer.BeginLineBatch();
            AddHexOutline(renderer, target.Col, target.Row, 0.97f, 0.9f, 1f, 0.30f, 0.22f, 2f);
            renderer.EndLineBatch();

            var (cx, cy) = HexCenter(target.Col, target.Row);
            renderer.DrawLine(cx - 12f * crossScale, cy - 12f * crossScale,
                cx + 12f * crossScale, cy + 12f * crossScale, 2f, 1f, 0.35f, 0.25f, 0.9f);
            renderer.DrawLine(cx + 12f * crossScale, cy - 12f * crossScale,
                cx - 12f * crossScale, cy + 12f * crossScale, 2f, 1f, 0.35f, 0.25f, 0.9f);
        }

        if (_hoverCell is { } hover)
        {
            renderer.BeginLineBatch();
            AddHexOutline(renderer, hover.Col, hover.Row, 0.97f, 0.4f, 0.95f, 0.95f, 0.85f, 1.5f);
            renderer.EndLineBatch();
        }
    }

    private void DrawUnits(SpriteRenderer renderer)
    {
        var scale = Math.Clamp(_hexScreenRadius / HexRadius, 0.62f, 1f);
        foreach (var unit in _game.Units)
        {
            var (cx, cy) = UnitDrawPosition(unit);
            var alpha = unit.IsSpent ? 0.5f : 1f;
            var angle = _unitAngles.TryGetValue(unit.Id, out var stored) ? stored : DefaultUnitAngle;
            var moving = _motions.ContainsKey(unit.Id);

            // 有原版素材就画素材；某个兵种缺素材时单独退回矢量棋子
            if (_unitArt is null ||
                !_unitArt.Draw(renderer, unit.Side, unit.Kind, cx, cy, angle, moving, _time,
                    _hexScreenRadius, alpha))
            {
                DrawUnitToken(renderer, cx, cy, unit, alpha, scale);
            }

            DrawUnitHealthBar(renderer, cx, cy, unit, alpha, scale);
        }
    }

    /// <summary>正在移动的单位按路径插值取屏幕位置，静止的就在自己格心。</summary>
    private (float X, float Y) UnitDrawPosition(ConquestUnit unit)
    {
        if (_motions.TryGetValue(unit.Id, out var motion) && motion.Path.Count > 1)
        {
            var index = Math.Clamp(motion.Step, 0, motion.Path.Count - 2);
            var from = HexCenter(motion.Path[index].Col, motion.Path[index].Row);
            var to = HexCenter(motion.Path[index + 1].Col, motion.Path[index + 1].Row);
            var t = Math.Clamp(motion.Progress, 0f, 1f);
            return (from.X + (to.X - from.X) * t, from.Y + (to.Y - from.Y) * t);
        }

        return HexCenter(unit.Col, unit.Row);
    }

    private void DrawUnitToken(SpriteRenderer renderer, float cx, float cy, ConquestUnit unit,
        float alpha, float scale = 1f)
    {
        var (r, g, b) = unit.Side == ConquestSide.Player ? PlayerColor : EnemyColor;
        var darkR = r * 0.45f;
        var darkG = g * 0.45f;
        var darkB = b * 0.45f;

        switch (unit.Kind)
        {
            case ConquestUnitKind.Infantry:
                renderer.Fill(cx - 12f * scale, cy - 14f * scale, 24f * scale, 24f * scale,
                    r, g, b, alpha);
                renderer.Fill(cx - 4f * scale, cy + 8f * scale, 8f * scale, 10f * scale,
                    darkR, darkG, darkB, alpha);
                renderer.DrawLine(cx - 12f * scale, cy - 14f * scale,
                    cx + 12f * scale, cy + 10f * scale, 3f * scale, 0.95f, 0.95f, 0.9f, alpha * 0.8f);
                break;

            case ConquestUnitKind.Tank:
                renderer.Fill(cx - 20f * scale, cy - 9f * scale, 40f * scale, 20f * scale,
                    r, g, b, alpha);
                renderer.Fill(cx - 8f * scale, cy - 15f * scale, 16f * scale, 14f * scale,
                    darkR, darkG, darkB, alpha);
                renderer.Fill(cx + 6f * scale, cy - 4f * scale, 22f * scale, 4f * scale,
                    0.85f, 0.85f, 0.80f, alpha);
                renderer.Fill(cx - 20f * scale, cy + 6f * scale, 40f * scale, 5f * scale,
                    darkR, darkG, darkB, alpha);
                break;

            default:
                renderer.FillTriangle(cx, cy - 18f * scale, cx + 19f * scale, cy + 12f * scale,
                    cx - 19f * scale, cy + 12f * scale, r, g, b, alpha);
                renderer.DrawLine(cx, cy - 2f * scale, cx + 26f * scale, cy - 20f * scale,
                    4f * scale, 0.85f, 0.85f, 0.80f, alpha);
                renderer.Fill(cx - 19f * scale, cy + 10f * scale, 38f * scale, 5f * scale,
                    darkR, darkG, darkB, alpha);
                break;
        }
    }

    private void DrawUnitHealthBar(SpriteRenderer renderer, float cx, float cy, ConquestUnit unit,
        float alpha, float scale = 1f)
    {
        // 贴地素材的脚底就在格心，血条压到脚下一点，别挡住车身和人
        var width = 38f * scale;
        var height = 5f * scale;
        var barLeft = cx - width * 0.5f;
        var barTop = cy + 4f * scale;
        renderer.Fill(barLeft, barTop, width, height, 0.05f, 0.05f, 0.05f,
            0.85f * alpha + 0.15f);
        var ratio = Math.Clamp(unit.Hp / (float)unit.Type.Hp, 0f, 1f);
        var (hr, hg, hb) = ratio > 0.55f
            ? (0.35f, 0.85f, 0.35f)
            : ratio > 0.28f
                ? (0.95f, 0.78f, 0.25f)
                : (0.92f, 0.30f, 0.22f);
        renderer.Fill(barLeft, barTop, width * ratio, height, hr, hg, hb, alpha);
    }

    private void DrawTopBar(SpriteRenderer renderer, int width)
    {
        renderer.Fill(0f, 0f, width, 96f, 0.045f, 0.060f, 0.052f, 0.98f);
        renderer.Fill(0f, 94f, width, 2f, Gold.R, Gold.G, Gold.B, 0.75f);

        var menu = MenuButtonRect();
        renderer.Fill(menu.X, menu.Y, menu.W, menu.H, _menuHover ? 0.16f : 0.09f,
            _menuHover ? 0.19f : 0.12f, _menuHover ? 0.17f : 0.10f, 0.95f);
        renderer.BeginLineBatch();
        AddRectOutline(renderer, menu, 1.5f, 0.55f, Gold.R, Gold.G, Gold.B, 0.8f);
        renderer.EndLineBatch();
        CenterText(renderer, "主菜单", menu.X, menu.Y + 11f, menu.W, 20f, (220, 214, 190));

        UiText.Draw(renderer, "征服模式", 200f, 22f, 36f, (238, 228, 186));
        UiText.Draw(renderer, "六边形战棋", 202f, 62f, 15f, (140, 148, 140));

        var turnText = $"第 {_game.TurnNumber} 回合";
        UiText.Draw(renderer, turnText, 560f, 22f, 30f, (230, 230, 220));

        var (sideText, sideColor) = _aiThinking || _game.Turn == ConquestSide.Enemy
            ? ("敌方回合 · AI 行动中", (R: (byte)240, G: (byte)120, B: (byte)110))
            : ("玩家回合", (R: (byte)120, G: (byte)205, B: (byte)255));
        UiText.Draw(renderer, sideText, 562f, 58f, 18f, sideColor);

        var money = $"资金  ${_game.PlayerMoney}";
        UiText.Draw(renderer, money, 900f, 20f, 24f, (240, 216, 130));

        var cities = $"城市  {_game.CityCount(ConquestSide.Player)} : {_game.CityCount(ConquestSide.Enemy)}";
        UiText.Draw(renderer, cities, 902f, 54f, 18f, (185, 190, 180));

        var units = $"部队  {_game.UnitCount(ConquestSide.Player)} : {_game.UnitCount(ConquestSide.Enemy)}";
        UiText.Draw(renderer, units, 1110f, 37f, 18f, (170, 178, 170));
    }

    private void DrawPanel(SpriteRenderer renderer, int width)
    {
        renderer.Fill(_panelLeft, PanelTop, PanelWidth, PanelHeight, 0.055f, 0.075f, 0.065f, 0.97f);
        renderer.BeginLineBatch();
        AddRectOutline(renderer, new Rect(_panelLeft, PanelTop, PanelWidth, PanelHeight), 1.5f, 0.3f,
            Gold.R, Gold.G, Gold.B, 0.6f);
        renderer.EndLineBatch();

        UiText.Draw(renderer, "指挥面板", _panelLeft + 24f, PanelTop + 16f, 24f, (225, 220, 195));
        UiText.Draw(renderer, $"资金 ${_game.PlayerMoney}", _panelLeft + 24f, PanelTop + 48f, 18f,
            (230, 206, 120));

        var cardX = _panelLeft + 20f;
        var cardY = PanelTop + 84f;
        var cardW = PanelWidth - 40f;
        const float cardH = 150f;
        renderer.Fill(cardX, cardY, cardW, cardH, 0.075f, 0.10f, 0.09f, 0.95f);
        renderer.BeginLineBatch();
        AddRectOutline(renderer, new Rect(cardX, cardY, cardW, cardH), 1.2f, 0.25f,
            Gold.R, Gold.G, Gold.B, 0.45f);
        renderer.EndLineBatch();

        if (_selected is null)
        {
            UiText.Draw(renderer, "未选择单位", cardX + 20f, cardY + 22f, 24f, (190, 192, 185));
            UiText.Draw(renderer, "点击地图上的蓝色单位下达命令", cardX + 20f, cardY + 62f, 16f,
                (140, 148, 142));
            UiText.Draw(renderer, "蓝色高亮 = 可移动   红色叉号 = 可攻击", cardX + 20f, cardY + 92f, 15f,
                (120, 128, 122));
        }
        else
        {
            var unit = _selected;
            var (r, g, b) = unit.Side == ConquestSide.Player ? PlayerColor : EnemyColor;
            UiText.Draw(renderer, unit.Type.Name, cardX + 20f, cardY + 14f, 28f,
                ((byte)(r * 255), (byte)(g * 255), (byte)(b * 255)));
            UiText.Draw(renderer, unit.Moved && unit.Attacked ? "已行动" : "待命", cardX + 20f, cardY + 52f,
                17f, unit.Moved && unit.Attacked
                    ? (R: (byte)150, G: (byte)150, B: (byte)145)
                    : (R: (byte)150, G: (byte)225, B: (byte)150));

            UiText.Draw(renderer, $"耐久 {unit.Hp} / {unit.Type.Hp}", cardX + 20f, cardY + 80f, 18f,
                (215, 218, 210));
            UiText.Draw(renderer, $"攻击 {unit.Type.Attack}    射程 {unit.Type.MinRange}-{unit.Type.MaxRange}    移动 {unit.Type.Move}",
                cardX + 20f, cardY + 108f, 16f, (175, 182, 175));

            DrawUnitToken(renderer, cardX + cardW - 60f, cardY + 78f, unit, 1f);
            DrawUnitHealthBar(renderer, cardX + cardW - 60f, cardY + 78f, unit, 1f);
        }

        UiText.Draw(renderer, "招募部队", cardX, cardY + cardH + 24f, 22f, (225, 220, 195));
        UiText.Draw(renderer, "城市每回合提供收入，出兵需要空闲城市", cardX, cardY + cardH + 54f, 14f,
            (135, 142, 136));

        for (var i = 0; i < 3; i++)
        {
            var kind = (ConquestUnitKind)i;
            var type = ConquestUnitType.Of(kind);
            var rect = RecruitRect(i);
            var affordable = _game.PlayerMoney >= type.Cost;
            var hovered = _hoverRecruit == i;
            var alpha = affordable ? 1f : 0.45f;

            renderer.Fill(rect.X, rect.Y, rect.W, rect.H, hovered && affordable ? 0.11f : 0.075f,
                hovered && affordable ? 0.15f : 0.10f, hovered && affordable ? 0.13f : 0.09f, 0.95f);
            renderer.BeginLineBatch();
            AddRectOutline(renderer, rect, 1.2f, 0.25f, Gold.R, Gold.G, Gold.B, 0.5f * alpha);
            renderer.EndLineBatch();

            UiText.Draw(renderer, type.Name, rect.X + 18f, rect.Y + 10f, 22f,
                (affordable ? (byte)225 : (byte)140, (byte)(affordable ? 220 : 140), (byte)(affordable ? 200 : 135)),
                alpha);
            UiText.Draw(renderer, $"${type.Cost}   HP {type.Hp}   移动 {type.Move}   射程 {type.MinRange}-{type.MaxRange}",
                rect.X + 18f, rect.Y + 38f, 14f, (160, 166, 158), alpha);

            DrawMiniUnitIcon(renderer, rect.X + rect.W - 40f, rect.Y + rect.H / 2f, kind, alpha);
        }

        var hints = new[]
        {
            "玩法：移动后可以攻击；攻击后本回合行动结束。",
            "占领城市可增加收入；消灭敌方全部部队与城市即获胜。",
            "炮兵射程 2，但被贴身时无法反击。",
        };
        for (var i = 0; i < hints.Length; i++)
            UiText.Draw(renderer, hints[i], cardX, PanelTop + PanelHeight - 96f + i * 26f, 15f,
                (135, 142, 136));

        var endTurn = EndTurnButtonRect();
        var canEnd = !_aiThinking && !_game.GameOver && _game.Turn == ConquestSide.Player;
        var fill = _endTurnHover && canEnd ? 0.24f : 0.14f;
        renderer.Fill(endTurn.X, endTurn.Y, endTurn.W, endTurn.H, fill, fill * 0.9f, fill * 0.55f, 0.96f);
        renderer.BeginLineBatch();
        AddRectOutline(renderer, endTurn, 2f, 0.55f, Gold.R, Gold.G, Gold.B, canEnd ? 0.9f : 0.3f);
        renderer.EndLineBatch();
        CenterText(renderer, canEnd ? "结束回合（空格）" : (_aiThinking ? "敌方行动中…" : "等待"),
            endTurn.X, endTurn.Y + 17f, endTurn.W, 22f, (240, 230, 190), canEnd ? 1f : 0.6f);
    }

    private void DrawMiniUnitIcon(SpriteRenderer renderer, float cx, float cy, ConquestUnitKind kind, float alpha)
    {
        switch (kind)
        {
            case ConquestUnitKind.Infantry:
                renderer.Fill(cx - 10f, cy - 12f, 20f, 20f, PlayerColor.R, PlayerColor.G, PlayerColor.B, alpha);
                break;
            case ConquestUnitKind.Tank:
                renderer.Fill(cx - 16f, cy - 8f, 32f, 16f, PlayerColor.R, PlayerColor.G, PlayerColor.B, alpha);
                renderer.Fill(cx + 4f, cy - 2f, 16f, 3f, 0.85f, 0.85f, 0.8f, alpha);
                break;
            default:
                renderer.FillTriangle(cx, cy - 14f, cx + 15f, cy + 10f, cx - 15f, cy + 10f,
                    PlayerColor.R, PlayerColor.G, PlayerColor.B, alpha);
                break;
        }
    }

    private void DrawBottomLog(SpriteRenderer renderer, int width, int height)
    {
        renderer.Fill(48f, height - 118f, _panelLeft - 96f, 92f, 0.045f, 0.060f, 0.052f, 0.85f);

        var start = Math.Max(0, _game.Log.Count - 2);
        for (var i = start; i < _game.Log.Count; i++)
        {
            var line = _game.Log[i];
            UiText.Draw(renderer, line, 64f, height - 110f + (i - start) * 26f, 16f,
                i == _game.Log.Count - 1
                    ? (R: (byte)225, G: (byte)212, B: (byte)160)
                    : (R: (byte)160, G: (byte)166, B: (byte)158));
        }

        const string hint = "左键选择 / 移动 / 攻击　右键取消　空格结束回合　Esc 返回主菜单";
        UiText.Draw(renderer, hint, 64f, height - 42f, 15f, (120, 128, 122));
    }

    private void DrawHoverInfo(SpriteRenderer renderer, InputState input, int width, int height)
    {
        if (_hoverCell is not { } hover)
            return;

        var cell = _game.Cell(hover.Col, hover.Row);
        var unit = _game.UnitAt(hover.Col, hover.Row);

        var first = cell.TerrainName;
        if (cell.IsCity)
        {
            var owner = cell.CityOwner switch
            {
                ConquestSide.Player => "我方城市",
                ConquestSide.Enemy => "敌方城市",
                _ => "中立城市",
            };
            first += " · " + owner;
        }

        var second = unit is null
            ? string.Empty
            : $"{(unit.Side == ConquestSide.Player ? "我方" : "敌方")}{unit.Type.Name}  耐久 {unit.Hp}/{unit.Type.Hp}";

        var w1 = UiText.Measure(first, 16f).Width;
        var w2 = unit is null ? 0f : UiText.Measure(second, 14f).Width;
        var boxWidth = MathF.Max(w1, w2) + 24f;
        var boxHeight = unit is null ? 40f : 64f;

        var boxX = Math.Clamp(input.MouseX + 22f, 10f, width - boxWidth - 10f);
        var boxY = Math.Clamp(input.MouseY - boxHeight - 14f, 100f, height - boxHeight - 10f);

        renderer.Fill(boxX, boxY, boxWidth, boxHeight, 0.04f, 0.05f, 0.045f, 0.92f);
        renderer.BeginLineBatch();
        AddRectOutline(renderer, new Rect(boxX, boxY, boxWidth, boxHeight), 1f, 0.35f,
            Gold.R, Gold.G, Gold.B, 0.7f);
        renderer.EndLineBatch();

        UiText.Draw(renderer, first, boxX + 12f, boxY + 10f, 16f, (225, 220, 200));
        if (unit is not null)
            UiText.Draw(renderer, second, boxX + 12f, boxY + 34f, 14f, (170, 178, 170));
    }

    private void DrawGameOver(SpriteRenderer renderer, int width, int height)
    {
        renderer.Fill(0f, 0f, width, height, 0f, 0f, 0f, 0.68f);

        const float w = 720f;
        const float h = 340f;
        var x = (width - w) / 2f;
        var y = (height - h) / 2f;

        renderer.Fill(x, y, w, h, 0.06f, 0.08f, 0.07f, 0.98f);
        renderer.BeginLineBatch();
        AddRectOutline(renderer, new Rect(x, y, w, h), 2f, 0.6f, Gold.R, Gold.G, Gold.B, 0.9f);
        renderer.EndLineBatch();

        var won = _game.Winner == ConquestSide.Player;
        var title = won ? "胜  利" : "失  败";
        var titleColor = won ? ((byte)240, (byte)212, (byte)120) : ((byte)230, (byte)110, (byte)100);
        CenterText(renderer, title, x, y + 48f, w, 60f, titleColor);

        var subtitle = won
            ? "敌方部队与城市已被全部清除"
            : "我方部队与城市已全部失守";
        CenterText(renderer, subtitle, x, y + 130f, w, 22f, (190, 195, 188));

        var restart = RestartButtonRect(width, height);
        var back = BackButtonRect(width, height);

        DrawOverlayButton(renderer, restart, "重新开始", _restartHover);
        DrawOverlayButton(renderer, back, "返回主菜单", _backHover);

        CenterText(renderer, "Esc 返回主菜单", x, y + h - 44f, w, 15f, (140, 146, 140));
    }

    private void DrawOverlayButton(SpriteRenderer renderer, Rect rect, string label, bool hovered)
    {
        renderer.Fill(rect.X, rect.Y, rect.W, rect.H, hovered ? 0.20f : 0.10f, hovered ? 0.23f : 0.13f,
            hovered ? 0.18f : 0.10f, 0.96f);
        renderer.BeginLineBatch();
        AddRectOutline(renderer, rect, 1.6f, 0.4f, Gold.R, Gold.G, Gold.B, hovered ? 0.95f : 0.6f);
        renderer.EndLineBatch();
        CenterText(renderer, label, rect.X, rect.Y + 14f, rect.W, 22f, (235, 228, 200));
    }

    private void UpdateGameOverInput(InputState input, int width, int height)
    {
        _restartHover = InRect(input.MouseX, input.MouseY, RestartButtonRect(width, height));
        _backHover = InRect(input.MouseX, input.MouseY, BackButtonRect(width, height));

        if (!input.LeftPressed)
            return;

        if (_restartHover)
        {
            _game = new ConquestGame();
            _aiThinking = false;
            _hoverCell = null;
            _hoverRecruit = -1;
            ClearSelection();
        }
        else if (_backHover)
        {
            // 由外层检测：把场景标记成已结束并直接返回主菜单
            _escapeHeld = false;
            _backHover = false;
            ReturnToMenuRequested = true;
        }
    }

    /// <summary>结算界面点击“返回主菜单”后由外壳读取一次。</summary>
    public bool ReturnToMenuRequested { get; private set; }

    private readonly record struct Rect(float X, float Y, float W, float H);

    private Rect MenuButtonRect() => new(24f, 24f, 150f, 48f);

    private Rect EndTurnButtonRect() => new(_panelLeft + 20f, PanelTop + PanelHeight + 16f,
        PanelWidth - 40f, 64f);

    private Rect RecruitRect(int index) => new(_panelLeft + 20f,
        PanelTop + 84f + 150f + 96f + index * 78f, PanelWidth - 40f, 66f);

    private static Rect RestartButtonRect(int width, int height)
    {
        const float w = 720f;
        const float h = 340f;
        return new Rect((width - w) / 2f + 70f, (height - h) / 2f + h - 130f, 260f, 60f);
    }

    private static Rect BackButtonRect(int width, int height)
    {
        const float w = 720f;
        const float h = 340f;
        return new Rect((width - w) / 2f + 390f, (height - h) / 2f + h - 130f, 260f, 60f);
    }

    private int RecruitHit(float mouseX, float mouseY)
    {
        for (var i = 0; i < 3; i++)
            if (InRect(mouseX, mouseY, RecruitRect(i)))
                return i;

        return -1;
    }

    private static bool InRect(float mouseX, float mouseY, Rect rect)
        => mouseX >= rect.X && mouseX <= rect.X + rect.W && mouseY >= rect.Y && mouseY <= rect.Y + rect.H;

    private static void AddRectOutline(SpriteRenderer renderer, Rect rect, float thickness, float alpha,
        float r, float g, float b, float outlineAlpha)
    {
        var a = alpha * outlineAlpha;
        renderer.AddLine(rect.X, rect.Y, rect.X + rect.W, rect.Y, thickness, r, g, b, a);
        renderer.AddLine(rect.X + rect.W, rect.Y, rect.X + rect.W, rect.Y + rect.H, thickness, r, g, b, a);
        renderer.AddLine(rect.X + rect.W, rect.Y + rect.H, rect.X, rect.Y + rect.H, thickness, r, g, b, a);
        renderer.AddLine(rect.X, rect.Y + rect.H, rect.X, rect.Y, thickness, r, g, b, a);
    }

    private static void CenterText(SpriteRenderer renderer, string text, float x, float y, float width,
        float size, (byte R, byte G, byte B) color, float alpha = 1f)
    {
        var textWidth = UiText.Measure(text, size).Width;
        UiText.Draw(renderer, text, x + (width - textWidth) / 2f, y, size, color, alpha);
    }
}
