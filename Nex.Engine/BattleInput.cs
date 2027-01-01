#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Nex.Engine;

public enum BattleButton { LeftDown, LeftUp, RightDown, RightUp, Stop, Cancel, Hotkey, KeyRelease, MiddleDown, MiddleUp, Text }

public sealed partial class InputState
{
    private readonly record struct Edge(BattleButton Button, int X, int Y, bool Left, bool Right,
        bool Shift, bool Control, bool Alt, long Time, int KeyCode);
    private readonly List<Edge> _edges = new(16);
    private Edge? _replaying;

    // Non-consuming pointer boundary for menus. Coalesced WM_MOUSEMOVE can
    // already be outside the pressed object by the time a frame is rendered.
    public (int X,int Y)? PointerEdge(BattleButton button)
    {
        for(int i=_edges.Count-1;i>=0;i--)
        {
            var e=_edges[i];
            if(e.Button==BattleButton.Cancel)break;
            if(e.Button==button)return (e.X,e.Y);
        }
        return null;
    }

    public bool BattleTextEnabled { get; set; }
    public int EventKey => _replaying?.KeyCode ?? 0;
    public int EventChord => _replaying is {} e ? Chord(e) : 0;
    private static int Chord(Edge e) => e.KeyCode | (e.Shift ? 256 : 0) |
        (e.Control ? 512 : 0) | (e.Alt ? 1024 : 0);

    // Read-only preview for modal settings / shell shortcuts, including same-frame taps.
    public int PressedChord
    {
        get
        {
            foreach (var e in _edges)
                if (e.Button == BattleButton.Hotkey) return Chord(e);
            return 0;
        }
    }

    internal void RecordKey(int vk, long flags, bool press)
    {
        if (vk is < 8 or > 254 or Key.Shift or Key.Control or Key.Alt or 91 or 92 ||
            press == _down.Contains(vk) || _down.Contains(91) || _down.Contains(92)) return;
        // Distinguish keypad enter and dedicated arrows. PgUp/PgDn/Home/End are
        // stored as plain VK codes in keyboardmd.ini even on extended keyboards.
        if ((flags & (1L << 24)) != 0 && vk is 13 or 37 or 38 or 39 or 40) vk |= 2048;
        RecordButton(press ? BattleButton.Hotkey : BattleButton.KeyRelease, MouseX, MouseY, vk);
    }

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
