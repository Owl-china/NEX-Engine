#if NEX_BETA
using System;
using Nex.Core;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private int _labStartSite = -1;
    private string _labTerrain = "";

    // 只收起面板，保留当前天气、风向、镜头和地图状态。快捷键与鼠标共用开关。
    private bool _labHidden, _labToggleHeld, _labSuppressReveal;
    private const float LabToggleWidth = 90, LabToggleHeight = 28;
    private float LabToggleX => _labHidden ? LabPanelLeft : LabPanelLeft + LabPanelWidth - LabToggleWidth - 14;
    private float LabToggleY => _labHidden ? LabPanelTop : LabPanelTop + 7;
    private bool NearLabCorner => IsInButton(0, _performance.Visible ? LabPanelTop - 8 : 0,
        LabPanelLeft + LabToggleWidth + 8, LabPanelTop + LabToggleHeight + 8);
    private bool ShowLabToggle => !_labHidden || (!FlightUI && !_labSuppressReveal && NearLabCorner);
    private bool OverLabToggle => ShowLabToggle && IsInButton(LabToggleX, LabToggleY,
        LabToggleX + LabToggleWidth, LabToggleY + LabToggleHeight);

    private void UpdateLabToggle()
    {
        UpdateWeatherOcean();
        bool observe=Bindings.Pressed(Input,"NexWeather"); // F6
        if(observe&&!_wildFocusHeld)ObserveWildlife();
        _wildFocusHeld=observe;
        bool down = (!FlightUI || !AvRules.TacticalKeys || AvRules.KeyWeather!=Bindings["NexLab"]) && Bindings.Pressed(Input,"NexLab"); // F7
        if (down && !_labToggleHeld) ToggleLabPanel();
        _labToggleHeld = down;
        if (!NearLabCorner) _labSuppressReveal = false;
    }

    private void ToggleLabPanel()
    {
        _labHidden = !_labHidden;
        // 即使鼠标就在左上角，按快捷键隐藏后也要等鼠标移出再回来才显示入口。
        _labSuppressReveal = _labHidden && NearLabCorner;
    }

    private void DrawLabHeader()
    {
        DrawLabToggle();
        string title = _earth != null ? $"世界地图  {EarthMap.Size}×{EarthMap.Size}  {Bindings.Label("NexEarth")} 总览"
            : _map == null ? "手动天气" : $"{_map.Name}  {_map.Width}×{_map.Height}";
        if (_wildlife is { Population: >0 }) title += $"    {Bindings.Label("NexWeather")} 动物";
        float left = LabPanelLeft + 14, right = LabToggleX - 14;
        if (_map != null)
        {
            right -= UiText.Measure(_labTerrain, 15).Width;
            UiText.Draw(Renderer, _labTerrain, right, LabPanelTop+12, 15, (153,226,193));
            right -= 12;
        }
        int size = 17;
        while (size > 12 && UiText.Measure(title, size).Width > right - left) size--;
        UiText.Draw(Renderer, title, left, LabPanelTop + 20 - size/2, size, (225,228,210));
    }

    private void DrawLabToggle()
    {
        float x = LabToggleX, y = LabToggleY;
        float w = LabToggleWidth, h = LabToggleHeight;
        bool hot = OverLabToggle;
        Renderer.Fill(x, y, w, h, .45f, .78f, .68f, hot ? 1f : .60f);
        Renderer.Fill(x+1, y+1, w-2, h-2, hot ? .12f : .04f, hot ? .26f : .105f, hot ? .22f : .10f, 1f);
        float mid = y + h/2;
        float rise = _labHidden ? 3 : -3;
        Renderer.FillTriangle(x+9, mid-rise, x+19, mid-rise, x+14, mid+rise, .78f, .96f, .85f, 1);
        UiText.Draw(Renderer, _labHidden ? "展开" : "收起", x+32, y+4, 15, (231, 242, 226));

    }

    private void PrepareLabView()
    {
        int water = 0;
        foreach (var tile in _map!.Tiles)
            if (_world.TerrainAt(tile.X,tile.Y) == TerrainType.Water) water++;
        _zoom = 1f;
        _baseButtonsReady=false;
        _radarPower.Update(SidebarRadarLayout.AnimationSeconds(_sidebarRadarFrames.Length), true);
        if (_earth!=null)
        {
            FocusLabView(_labStartSite==0 ? 1 : _labStartSite);
            _overview=_labStartSite==0;
        }
        else
        {
            if (_playerFaction==Faction.Allied && (_frontierSession==null || _frontierRules.Base)) _baseButtonsReady=SetupTestBases();
            if (_baseButtonsReady && _labStartSite==0)
            {
                _zoom=1.85f;
                FocusTestBase(0);
            }
            else
            {
                _currentBase=-1;
                FocusLabView(_labStartSite);
            }
        }
        if(HasOceanSites && _launchMode=="provingground" && _mapOrdinal is >=103 and <=127)
        {
            int index=_oceanMesh.Laboratory!.Active.FindIndex(site=>Array.Exists(OceanRegion.Of(site.Stage).Parts,p=>p.Art==_mapOrdinal-95));
            if(index>=0)FocusWeatherOcean(index);
        }
        if(_oceanMesh.Laboratory!=null && _launchMode=="provingground")SelectMarineStation(_mapOrdinal);
        if(HasRanges && _launchMode=="provingground" && _mapOrdinal is >=200 and <224)FocusRange(_mapOrdinal-200);
        _labTerrain = $"水域 {100.0 * water / _map.CellCount:F1}%   最高 {_maxTileLevel} 级";
    }

    private void FocusLabView(int index)
    {
        if(HasOceanSites){_oceanMesh.Laboratory!.Atlas=false;_oceanIndex=_rimView=-1;}
        if (_earth!=null && index==0) { _overview=true; return; }
        var (_,x,y) = WeatherLabMap.Sites[index];
        if (_earth!=null)
        {
            (x,y)=index==1 ? _earth.Base : EarthMap.Locate(WorldSites[index].Lon,WorldSites[index].Lat);
            _overview=false;
        }
        if(_earth==null && ((x,y)==WeatherLabMap.PitSite || index is 8 or 9))
        {
            // 给左侧天气控制和右侧雷达留出空间。
            float start=MathF.Min(SidebarLeft*.47f,LabPanelLeft+LabPanelWidth);
            _zoom=Math.Clamp(MathF.Min((SidebarLeft-start)/1300f,Height/820f),.55f,1.15f);
            FocusPosition(x,y,(SidebarLeft+start)*.5f);
        }
        else FocusPosition(x,y);
    }

    private void FocusPosition(int x,int y,float? anchor=null)
    {
        var point = TileToScreen(x,y);
        _cameraX += point.X + TileWidth * Zoom / 2 - (anchor??SidebarLeft*.60f);
        _cameraY += point.Y + TileHeight * Zoom / 2 - GroundLift(x,y) - Height * .52f;
        ClampCamera();
    }

    private float LabViewTop => LabPanelTop + 250f;
    private int LabViewsCount => _earth==null ? WeatherLabMap.Sites.Count : WorldSites.Length;
    private float LabViewStep => (LabPanelWidth - 20) / LabViewsCount;

    private bool OverLabView(int i)
    {
        float left = LabPanelLeft + 14 + i * LabViewStep;
        return Input.MouseX >= left && Input.MouseX < left + LabViewStep - 8 &&
            Input.MouseY >= LabViewTop && Input.MouseY < LabViewTop + LabButtonHeight;
    }

    private bool HandleLabViewClick()
    {
        if (McvDemo)
            for (int k=0;k<3;k++)
                if (OnBaseButton(k)) { FocusTestBase(k);return true; }
        if(ClickRange())return true;
        if(ClickWeatherOcean())return true;
        for (int i = 0; i < LabViewsCount; i++)
            if (OverLabView(i))
            {
                _currentBase=-1;
                FocusLabView(i);
                return true;
            }
        return false;
    }

    private void DrawLabViews()
    {
        DrawWeatherOceanButtons();
        DrawRangeRow();
        if (McvDemo) DrawTestBases();
        else UiText.Draw(Renderer, $"{Bindings.Label("NexPerformance")} 性能   {Bindings.Label("NexObserver")} 观察", LabPanelLeft+260,
            LabPanelTop+198, 17, (178,203,201));
        for (int i = 0; i < LabViewsCount; i++)
        {
            float left = LabPanelLeft + 14 + i * LabViewStep;
            float width = LabViewStep - 8;
            Renderer.Fill(left, LabViewTop, width, LabButtonHeight, .15f,.23f,.28f, OverLabView(i) ? 1 : .66f);
            string label = _earth==null ? WeatherLabMap.Sites[i].Label : WorldSites[i].Name;
            UiText.Draw(Renderer, label, left + (width - UiText.Measure(label,18).Width)/2,
                LabViewTop+9, 18, (199,222,238));
        }
    }
}
#endif

