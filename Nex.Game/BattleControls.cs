#if NEX_BETA
using System;
using System.Diagnostics;
using System.IO;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private readonly BattleClock _battleClock = new();
    private GameWorld? _clockWorld;
    private Action<BattleButton>? _battleHandler;
    private readonly OrderMetrics _orders = new();

    private void HandleBattleButton(BattleButton button)
    {
        _orders.SampleInput(Input.EventTime);
        // Invalidate velocity before any radar skin can consume the click.
        // A subsequent drag establishes a new direction at the destination.
        if(button is BattleButton.LeftDown or BattleButton.Hotkey)
        {
            foreach(var view in _groundViews)view?.ResetGroundPrediction();
            if(_groundViews[ZoneTemperate]==null)_temperateView?.ResetGroundPrediction();
        }
        switch (button)
        {
            case BattleButton.LeftDown:
                HandleLeftClick();
                break;
            case BattleButton.LeftUp:
                if (_timeDragging) { SeekLabTime(); _timeDragging=false; break; }
                if (_wheelBoxSelecting) FinishDeckWheelBoxSelection();
                else if (_boxSelecting) FinishBoxSelection();
                if (_unitPanelResizeRow >= 0) UpdateUnitPanelResize();
                UpdateMinimapDrag();
                break;
            case BattleButton.RightDown:
            case BattleButton.RightUp:
                UpdateRightMouse();
                break;
            case BattleButton.Stop:
            case BattleButton.Hotkey:
                SkillKey(button == BattleButton.Stop ? Key.Space : Input.EventKey);
                break;
            case BattleButton.Cancel:
                _skillTarget = null;
                _timeDragging=false;
                _boxSelecting = _wheelBoxSelecting = _rightPanArmed = _rightPanDragging = false;
                _minimapDragging = false;
                _unitPanelResizeRow = -1;
                _boxStartUnit = null;
                _boxStartStructure = null;
                break;
        }
    }

    private void AdvanceBattle(float delta)
    {
        if (!ReferenceEquals(_clockWorld, _world))
        {
            _battleClock.Reset();
            _clockWorld = _world;
        }
        var steps = _battleClock.Advance(delta);
        for (var i = 0; i < steps && _world.Outcome == SkirmishOutcome.Ongoing; i++)
        {
            UpdateWeatherSchedule(BattleClock.Step);
            if (_ecoAi!=null)
                foreach (var ai in _ecoAi) ai.Update(BattleClock.Step);
            AdvanceShakes(BattleClock.Step);
            _world.Update(BattleClock.Step);
            StepVolcano(BattleClock.Step);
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
