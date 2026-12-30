#if NEX_BETA
using System;
using System.Diagnostics;
using System.IO;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private readonly BattleClock _battleClock = new();
    private GameWorld? _clockWorld;
    private Action<BattleButton>? _battleHandler;
    private readonly OrderMetrics _orders = new();

    private bool _shiftAtPress;
    private SelectionChange SelectionMode(bool box) =>
        Bindings.Selection(box, _shiftAtPress, Input.IsKeyDown(Key.Shift), Input.IsKeyDown(Key.Control));

    // 战场、编队面板和航母甲板共用加减选；只在新加入单位时应答一次。
    private bool ModifySelection(IEnumerable<Unit> hits, bool box)
    {
        var change = SelectionMode(box);
        if (change == SelectionChange.Replace) return false;
        ClearClickChain();
        _lastPanelClickUnit = null;
        if (_world.ModifySelection(hits, change == SelectionChange.Toggle) is {} added && added.Owner == PlayerOwner)
            PlayUnit(_world.SelectionVoice(added), added, .85f);
        return true;
    }

    private void HandleBattleButton(BattleButton button)
    {
        if (_optionsOpen || CampaignInputLocked) return;
        if (_constructionChoice is {} request && HandleConstructionChoice(request,button)) return;
        if (button==BattleButton.Hotkey && ChangePowerStyle(Input.EventChord)) return;
        _orders.SampleInput(Input.EventTime);
        // Invalidate velocity before any radar skin can consume the click.
        // A subsequent drag establishes a new direction at the destination.
        if(button is BattleButton.LeftDown or BattleButton.Hotkey)
        {
            foreach(var view in _groundViews)view?.ResetGroundPrediction();
            if(_groundViews[ZoneTemperate]==null)_temperateView?.ResetGroundPrediction();
        }
        if (InFrontier && button==BattleButton.LeftDown && ClickFrontier())return;
        if (FlightUI && AvInput(button)) return;
        if (button is BattleButton.Text or BattleButton.MiddleUp) return;
        if (DeckOn && DeckInput(button))return;
        switch (button)
        {
            case BattleButton.LeftDown:
                _shiftAtPress = Input.IsKeyDown(Key.Shift);
                HandleLeftClick();
                break;
            case BattleButton.LeftUp:
                if (_pressedPassenger!=null) { FinishPassengerGesture(); break; }
                if (_timeDragging) { SeekLabTime(); _timeDragging=false; break; }
                if (_wheelBoxSelecting) FinishDeckWheelBoxSelection();
                else if (_boxSelecting) FinishBoxSelection();
                if (_unitPanelResizeRow >= 0) UpdateUnitPanelResize();
                UpdateMinimapDrag();
                break;
            case BattleButton.RightDown when _pressedPassenger!=null || _markedPassenger!=null:
                CancelPassengerGesture();
                _rightPanArmed=_rightPanDragging=false;
                break;
            case BattleButton.RightDown when _planning:
                _planning=false;
                _route.Clear();
                _noticeTime=0;
                break;
            case BattleButton.RightDown:
            case BattleButton.RightUp:
                UpdateRightMouse();
                break;
            case BattleButton.Stop:
            case BattleButton.Hotkey:
                DispatchCommand(button == BattleButton.Stop ? Bindings["StopObject"] : Input.EventChord);
                break;
            case BattleButton.KeyRelease:
                if (_planning && (Input.EventKey & 255)==(Bindings["PlanningMode"] & 255)) FinishRoute();
                break;
            case BattleButton.Cancel:
                _shiftAtPress = false;
                CancelPassengerGesture();
                _planning=false;
                _route.Clear();
                _skillTarget = null;
                _timeDragging=false;
                _boxSelecting = _wheelBoxSelecting = _rightPanArmed = _rightPanDragging = false;
                _minimapDragging = false;
                _unitPanelResizeRow = -1;
                _boxStartUnit = null;
                _boxStartStructure = null;
                break;
        }
        if (button == BattleButton.LeftUp) _shiftAtPress = false;
    }

    private void AdvanceBattle(float delta)
    {
        bool preview=FrontierWeatherPreview;
        if (!ReferenceEquals(_clockWorld, _world))
        {
            _battleClock.Reset();
            _fieldDrops.Clear();
            _clockWorld = _world;
            _world.Vortex.LimitTo(_mapCells);
        }
        // 只改变模拟时钟，保留鼠标、镜头和界面的实际时间。
        if (_frontierSession != null || InFrontier && Ember == null) delta *= _frontierRules.GameSpeed * .01f;
        var steps = _battleClock.Advance(delta);
        for (var i = 0; i < steps && _world.Outcome == SkirmishOutcome.Ongoing; i++)
        {
            UpdateWeatherSchedule(BattleClock.Step);
            if(_weatherLab || preview)
            {
                var sky=_world.ColumnWeather;
                PrepareColumn(_world.Vortex,sky.ColumnType,false);
                if(sky.SecondColumnType!=WeatherType.Clear)PrepareColumn(_world.SecondVortex,sky.SecondColumnType,true);
            }
            void PrepareColumn(VortexField field,WeatherType type,bool secondary)
            {
                if(WeatherEvents.Find(type) is not {Vortex:true,Enabled:true} storm ||
                   !(_weatherLab || storm.Impact.LabPlacement) || !_weatherOverlay.NeedsLabSite(field,storm))return;
                var origin=TileToScreen(0,0);
                _weatherOverlay.SetView(_world,origin.X,origin.Y,Zoom,_maxTileLevel,_mapCells,(int)SidebarLeft,Height);
                _weatherOverlay.PrepareLabVortex(storm,secondary);
            }
            if (_ecoAi!=null)
                foreach (var ai in _ecoAi) ai.Update(BattleClock.Step);
            AdvanceShakes(BattleClock.Step);
            TrackFieldExits();
            if (_navalStrikeAt>=0 && InFrontier) StepNavalTrial();
            _world.Update(BattleClock.Step);
            _campaign?.Tick(BattleClock.Step);
            if (_focusGyreAfterStep && InFrontier) FinishGyreRefresh();
            RecordFieldExits();
            StepWindScene(BattleClock.Step);
            StepVolcano(BattleClock.Step);
            if(_campaignMedia?.Blocking==true || _campaign?.PausedFor>0)break;
        }
        _orders.Report(delta);
    }

    // 时间从窗口过程接收消息算起，不包含鼠标硬件和系统消息队列的延迟。
    private sealed class OrderMetrics
    {
        private bool _enabled = Environment.GetEnvironmentVariable("NEX_PERF") == "1";
        private double _elapsed, _queueMs, _moveMs, _maxQueue, _maxMove;
        private int _events, _moves, _members;

        public void SampleInput(long timestamp)
        {
            if (!_enabled) return;
            var ms = Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds;
            _queueMs += ms;
            _maxQueue = Math.Max(_maxQueue, ms);
            _events++;
        }

        public void SampleMove(long timestamp, int members)
        {
            if (!_enabled) return;
            var ms = Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds;
            _moveMs += ms;
            _maxMove = Math.Max(_maxMove, ms);
            _moves++;
            _members += members;
        }

        public void Report(float dt)
        {
            if (!_enabled || (_elapsed += dt) < 1) return;
            _elapsed = 0;
            if (_events == 0 && _moves == 0) return;
            var line = FormattableString.Invariant(
                $"{DateTime.Now:O} input={_events} queueMs={_queueMs/Math.Max(1,_events):F3} peakQueueMs={_maxQueue:F3} orders={_moves} units={_members} movePlanMs={_moveMs/Math.Max(1,_moves):F3} peakPlanMs={_maxMove:F3}");
            try { File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "orders-perf.log"), line + Environment.NewLine); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _enabled = false; }
            _events = _moves = _members = 0;
            _queueMs = _moveMs = _maxQueue = _maxMove = 0;
        }
    }
}
#endif
