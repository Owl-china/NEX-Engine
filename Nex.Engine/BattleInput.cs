#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Nex.Engine;

public enum BattleButton { LeftDown, LeftUp, RightDown, RightUp, Stop, Cancel, Hotkey }

public sealed partial class InputState
{
    private readonly record struct Edge(BattleButton Button, int X, int Y, bool Left, bool Right,
        bool Shift, bool Control, bool Alt, long Time, int KeyCode);
    private readonly List<Edge> _edges = new(16);
    private Edge? _replaying;

    public int EventKey => _replaying?.KeyCode ?? 0;
    public long EventTime => _replaying?.Time ?? Stopwatch.GetTimestamp();

    private bool ReadKey(int key) => _replaying is { } edge ? key switch
    {
        Key.Control => edge.Control,
        Key.Shift => edge.Shift,
        Key.Alt => edge.Alt,
        _ => _down.Contains(key)
    } : _down.Contains(key);

    public void RecordButton(BattleButton button, int x, int y, int keyCode = 0)
    {
        MouseX = x;
        MouseY = y;
        switch (button)
        {
            case BattleButton.LeftDown: LeftPressed = LeftDown = true; break;
            case BattleButton.LeftUp: LeftReleased = true; LeftDown = false; break;
            case BattleButton.RightDown: RightPressed = RightDown = true; break;
            case BattleButton.RightUp: RightReleased = true; RightDown = false; break;
            case BattleButton.Cancel:
                LeftDown = RightDown = LeftPressed = RightPressed = LeftReleased = RightReleased = false;
                _edges.Clear();
                _down.Clear();
                break;
        }
        _edges.Add(new Edge(button, x, y, LeftDown, RightDown, _down.Contains(Key.Shift),
            _down.Contains(Key.Control), _down.Contains(Key.Alt), Stopwatch.GetTimestamp(), keyCode));
    }

    // 逐条还原输入现场，最后恢复最新的悬停位置。菜单仍可读取原有帧级输入。
    public void DispatchBattleButtons(Action<BattleButton> handle)
    {
        var current = (MouseX, MouseY, LeftDown, RightDown);
        try
        {
            for (int i = 0; i < _edges.Count; i++)
            {
                var edge = _edges[i];
                _replaying = edge;
                (MouseX, MouseY, LeftDown, RightDown) = (edge.X, edge.Y, edge.Left, edge.Right);
                LeftPressed = edge.Button == BattleButton.LeftDown;
                LeftReleased = edge.Button == BattleButton.LeftUp;
                RightPressed = edge.Button == BattleButton.RightDown;
                RightReleased = edge.Button == BattleButton.RightUp;
                handle(edge.Button);
            }
        }
        finally
        {
            _replaying = null;
            _edges.Clear();
            (MouseX, MouseY, LeftDown, RightDown) = current;
            LeftPressed = LeftReleased = RightPressed = RightReleased = false;
        }
    }

    public static bool IsBoxDrag(float dx, float dy, bool recentOrder) =>
        MathF.Max(MathF.Abs(dx), MathF.Abs(dy)) >= (recentOrder ? 10f : 6f);
}
#endif
