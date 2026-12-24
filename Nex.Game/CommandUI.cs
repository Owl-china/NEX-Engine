#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Engine.Formats;

namespace Nex.App;

// C# port of the local CommandUI registry and SkillUI panel rules from Kratos.
// The view is the playable surface, excluding the persistent construction sidebar.
public sealed class CommandSet(IniSection data)
{
    public string Id { get; } = data.Name;
    public string Group { get; } = data.ReadString("UI.Group")?.Trim().ToUpperInvariant() ?? "";
    public int Priority { get; } = data.ReadInt("UI.Priority");
    public bool Add { get; } = string.Equals(data.ReadString("UI.StackMode"),"Add",StringComparison.OrdinalIgnoreCase);
    public bool Combine { get; } = data.ReadBool("UI.Combine");
    public string Anchor { get; } = data.ReadString("UI.ScreenAnchor")?.ToUpperInvariant() ?? "BOTTOMRIGHT";
    public int X { get; } = data.ReadInt("UI.X",-8);
    public int Y { get; } = data.ReadInt("UI.Y",-8);
    public int Spacing { get; } = Math.Clamp(data.ReadInt("UI.Spacing",4),0,32);
    public int Columns { get; } = data.ReadString("UI.Layout")?.ToUpperInvariant() switch
    {
        "VERTICAL" => 1, "HORIZONTAL" => 32, _ => Math.Clamp(data.ReadInt("UI.Columns"),0,32)
    };
    public bool Products { get; } = data.ReadBool("UI.Products",true);

    public (float X,float Y) Position(float viewWidth,float viewHeight,float w,float h)
    {
        float x = Anchor switch
        {
            "TOPLEFT" or "BOTTOMLEFT" or "MIDDLELEFT" or "LEFTMIDDLE" => X,
            "TOPCENTER" or "BOTTOMCENTER" => (viewWidth-w)/2+X,
            _ => viewWidth-w+X
        };
        float y = Anchor switch
        {
            "TOPLEFT" or "TOPCENTER" or "TOPRIGHT" => Y+8,
            "MIDDLELEFT" or "LEFTMIDDLE" => (viewHeight-h)/2+Y,
            _ => viewHeight-h+Y
        };
        return (Math.Clamp(MathF.Round(x),4,Math.Max(4,viewWidth-w-4)),
                Math.Clamp(MathF.Round(y),4,Math.Max(4,viewHeight-h-4)));
    }
}

public readonly record struct PanelCell(SkillButton Button, string Label, string? Reason,
    bool Lit = false, float Progress = -1, int Count = 0, int Slot = 0);

// BuildPanel, PickSlotButton and BuildPanelEntries. Reuse the working lists between frames.
public sealed class LocalCommandPanel
{
    private readonly List<CommandSet> _sets = new();
    private readonly List<CommandSet> _groups = new();
    private readonly List<PanelCell> _entries = new();
    private readonly HashSet<string> _placed = new(StringComparer.OrdinalIgnoreCase);
    private readonly Stack<string> _stack = new();
    private int _focus;
    public int Groups => _groups.Count;
    public string? Overlay => _stack.TryPeek(out var id) ? id : null;
    public CommandSet? Base { get; private set; }
    public int Extent { get; private set; }

    public void Reset() { _focus = 0; _stack.Clear(); }
    public void Cycle()
    {
        _stack.Clear();
        _focus = (_focus+1) % Math.Max(1,Groups);
    }
    public bool Navigate(SkillButton button)
    {
        switch (button.Command)
        {
            case SkillCommand.OpenSet when button.Destination is {} id && _stack.Count < 16:
                _stack.Push(id); return true;
            case SkillCommand.Back: return _stack.TryPop(out _);
            case SkillCommand.Cancel: _stack.Clear(); return true;
            default: return false;
        }
    }

    private static int Compare(CommandSet a,CommandSet b)
    {
        int cmp = b.Priority.CompareTo(a.Priority);
        return cmp != 0 ? cmp : b.Add.CompareTo(a.Add);
    }

    public void Arrange(List<PanelCell> cells)
    {
        Base = null;
        Extent = 0;
        _sets.Clear();
        _groups.Clear();
        _placed.Clear();
        _entries.Clear();
        foreach (var c in cells)
        {
            if (c.Button.Set is not {} set || _sets.Contains(set)) continue;
            int i = _sets.Count;
            while (i>0 && Compare(set,_sets[i-1])<0) --i;
            _sets.Insert(i,set);
        }
        foreach (var set in _sets)
        {
            bool seen = false;
            foreach (var g in _groups) if (g.Group == set.Group) { seen = true; break; }
            if (!seen) _groups.Add(set);
        }
        if (Groups == 0) { cells.Clear(); return; }
        Base = _groups[_focus % Groups];
        uint used = 0;
        foreach (var set in _sets)
        {
            if (set.Group != Base.Group || (set != Base && !Base.Combine && !Base.Add)) continue;
            // Slot candidates are ordered in the INI. Keep the first disabled one only as a fallback.
            foreach (var c in cells)
            {
                var b = c.Button;
                if (b.Set != set || _placed.Contains(b.Id)) continue;
                if (b.Slot > 0)
                {
                    int index = 0;
                    while (index<_entries.Count && !(_entries[index].Button.Set==set &&
                        _entries[index].Button.Slot==b.Slot)) index++;
                    if (index < _entries.Count)
                    {
                        var old = _entries[index];
                        if (old.Reason != null && c.Reason == null)
                        {
                            _placed.Remove(old.Button.Id);
                            _placed.Add(b.Id);
                            _entries[index] = c;
                        }
                        continue;
                    }
                }
                _entries.Add(c);
                _placed.Add(b.Id);
            }
        }
        cells.Clear();
        foreach (var c in _entries)
        {
            if (c.Button.Set != Base || c.Button.Slot == 0) continue;
            int slot = c.Button.Slot;
            used |= 1u << (slot-1);
            Extent = Math.Max(Extent,slot);
            cells.Add(c with {Slot=slot});
        }
        foreach (var c in _entries)
        {
            if (c.Button.Set == Base && c.Button.Slot > 0) continue;
            int next = System.Numerics.BitOperations.TrailingZeroCount(~used);
            if (next >= 32) break;
            used |= 1u << next;
            Extent = Math.Max(Extent,next+1);
            cells.Add(c with {Slot=next+1});
        }
        cells.Sort(static (a,b) => a.Slot.CompareTo(b.Slot));
    }
}
#endif
