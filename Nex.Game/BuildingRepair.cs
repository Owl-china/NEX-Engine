#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private readonly List<(float X,float Y)> _repairMarks = new();
    private Texture[]? _repairWrench;

    private void LoadRepairWrench(Ra2AssetLibrary library, Palette fallback)
    {
        if (_repairWrench != null || library.LoadShp("wrench.shp") is not { Frames.Count: >= 7 } shp) return;
        var palette = library.LoadPalette("mousepal.pal") ?? fallback;
        _repairWrench = new Texture[7];
        for (int i = 0; i < _repairWrench.Length; i++)
            _repairWrench[i] = FrameTexture(shp,i,palette);
    }

    private void DrawRepairWrenches()
    {
        if (_repairMarks.Count == 0) return;
        var settings = BattleRules.Active?.Row("NexBuildingRepair");
        if (settings?.Has("Wrench",true) == false) return;
        int frame = GameWorld.WrenchFrame(_world.RepairFrame,settings?.Int("WrenchSpeed",3,0,7) ?? 3);
        // Same screen-space dimensions at every zoom, like the tactical cursor.
        foreach (var (x,y) in _repairMarks)
        {
            if (_repairWrench is {} frames)
            {
                var icon = frames[frame];
                Renderer.Draw(icon,MathF.Round(x)-icon.Width/2,MathF.Round(y)-icon.Height/2,icon.Width,icon.Height);
            }
            else if (_pointerAtlas != null && _pointerFrames > 0 &&
                     PointerRules.ResolveFrame(BattlePointer.Repair,_elapsed,_pointerFrames,out int index) == BattlePointer.Repair)
                DrawPointerFrame(index,(int)x-_pointerWidth/2,(int)y-_pointerHeight/2);
            else
            {
                Renderer.Fill(x-7,y-2,14,4,.3f,1f,.4f,1f);
                Renderer.Fill(x-2,y-7,4,14,.3f,1f,.4f,1f);
            }
        }
    }
}
#endif
