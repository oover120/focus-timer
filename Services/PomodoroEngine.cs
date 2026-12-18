using System.Windows.Threading;
using FocusTimer.Models;

namespace FocusTimer.Services;

public enum TimerPhase
{
    Focus,
    ShortBreak,
    LongBreak
}

public sealed class PhaseCompletedEventArgs : EventArgs
{
    public TimerPhase CompletedPhase { get; init; }
    public TimerPhase NextPhase { get; init; }
    public bool AutoStarted { get; init; }
}

public sealed class PomodoroEngine
{
    private readonly DispatcherTimer _timer;
    private readonly TimerSettings _settings;
    private readonly DailyStatsService _stats;

    private DateTime _lastTickUtc;
    private double _remainingSeconds;
    private double _totalSeconds;
    private bool _currentPhaseManuallyStarted;

    public TimerPhase CurrentPhase { get; private set; } = TimerPhase.Focus;
    public bool IsRunning { get; private set; }
    public bool IsManuallyStarted => _currentPhaseManuallyStarted;
    public int CompletedFocusCycles { get; private set; }

    public TimeSpan Remaining => TimeSpan.FromSeconds(Math.Ceiling(Math.Max(0, _remainingSeconds)));
    public TimeSpan Total => TimeSpan.FromSeconds(_totalSeconds);

    /// <summary>
    /// Elapsed progress in [0.0, 1.0]. Starts at 0.0 and fills clockwise toward 1.0.
    /// </summary>
    public double Progress => _totalSeconds <= 0
        ? 0.0
        : Math.Clamp((_totalSeconds - _remainingSeconds) / _totalSeconds, 0.0, 1.0);

    public int CurrentPhaseMinutes => CurrentPhase switch
    {
        TimerPhase.Focus => _settings.FocusMinutes,
        TimerPhase.ShortBreak => _settings.BreakMinutes,
        TimerPhase.LongBreak => _settings.LongBreakMinutes,
        _ => _settings.FocusMinutes
    };

    public string PhaseTitle => CurrentPhase switch
    {
        TimerPhase.Focus => $"Фокус {_settings.FocusMinutes} мин",
        TimerPhase.ShortBreak => $"Перерыв {_settings.BreakMinutes} мин",
        TimerPhase.LongBreak => $"Отдых {_settings.LongBreakMinutes} мин",
        _ => $"Фокус {_settings.FocusMinutes} мин"
    };

    public event EventHandler? StateChanged;
    public event EventHandler<PhaseCompletedEventArgs>? PhaseCompleted;

    public PomodoroEngine(TimerSettings settings, DailyStatsService stats)
    {
        _settings = settings;
        _stats = stats;
        _timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(100)
        };
        _timer.Tick += OnTick;
        SetPhase(TimerPhase.Focus, autoStart: false);
    }

    public void ToggleStartPause()
    {
        if (IsRunning)
            Pause();
        else
            Start(isManual: true);
    }

    public void Start(bool isManual = true)
    {
        if (IsRunning) return;
        if (_remainingSeconds <= 0)
        {
            ResetCurrentPhase(keepRunning: false);
        }

        _currentPhaseManuallyStarted = isManual;
        _lastTickUtc = DateTime.UtcNow;
        IsRunning = true;
        _timer.Start();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Pause()
    {
        if (!IsRunning) return;
        IsRunning = false;
        _timer.Stop();
        _stats.Flush();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ResetCurrentPhase(bool keepRunning = false)
    {
        _totalSeconds = GetDurationSeconds(CurrentPhase);
        _remainingSeconds = _totalSeconds;
        if (!keepRunning)
        {
            IsRunning = false;
            _timer.Stop();
        }
        else
        {
            _lastTickUtc = DateTime.UtcNow;
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void AddMinutes(int minutes)
    {
        double extra = minutes * 60.0;
        _remainingSeconds = Math.Max(1, _remainingSeconds + extra);
        if (_remainingSeconds > _totalSeconds)
        {
            _totalSeconds = _remainingSeconds;
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SkipPhase()
    {
        TimerPhase next = GetNextPhase(countFocusCompletion: false);
        SetPhase(next, autoStart: IsRunning);
    }

    public void SwitchToPhase(TimerPhase phase, bool startImmediately = false)
    {
        SetPhase(phase, autoStart: startImmediately);
    }

    public void ApplySettingsChanged(int oldFocusMinutes, int oldBreakMinutes, int oldLongBreakMinutes)
    {
        bool durationChanged = CurrentPhase switch
        {
            TimerPhase.Focus => oldFocusMinutes != _settings.FocusMinutes,
            TimerPhase.ShortBreak => oldBreakMinutes != _settings.BreakMinutes,
            TimerPhase.LongBreak => oldLongBreakMinutes != _settings.LongBreakMinutes,
            _ => false
        };

        if (durationChanged)
        {
            double newTotal = GetDurationSeconds(CurrentPhase);
            if (!IsRunning && Math.Abs(_remainingSeconds - _totalSeconds) < 1.0)
            {
                // Not started yet -> snap cleanly to new duration
                _totalSeconds = newTotal;
                _remainingSeconds = newTotal;
            }
            else
            {
                // Adjust proportionally or keep elapsed time
                double elapsed = Math.Max(0, _totalSeconds - _remainingSeconds);
                _totalSeconds = newTotal;
                _remainingSeconds = Math.Max(1, newTotal - elapsed);
            }
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (!IsRunning) return;

        DateTime now = DateTime.UtcNow;
        double delta = (now - _lastTickUtc).TotalSeconds;
        _lastTickUtc = now;

        // Guard against system sleep jumps bigger than remaining time
        double clampedDelta = Math.Min(Math.Max(0, delta), _remainingSeconds);
        if (_currentPhaseManuallyStarted && clampedDelta > 0)
        {
            _stats.AddElapsed(CurrentPhase, clampedDelta);
        }

        _remainingSeconds -= clampedDelta;

        if (_remainingSeconds <= 0)
        {
            _remainingSeconds = 0;
            CompleteCurrentPhase();
            return;
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void CompleteCurrentPhase()
    {
        _stats.Flush();
        TimerPhase finished = CurrentPhase;
        if (finished == TimerPhase.Focus)
        {
            CompletedFocusCycles++;
            _settings.CompletedSessionsToday++;
            _settings.Save();
        }

        TimerPhase next = GetNextPhase(countFocusCompletion: true);
        bool autoStart = next == TimerPhase.Focus
            ? _settings.AutoStartFocus
            : _settings.AutoStartBreak;

        SetPhase(next, autoStart);

        PhaseCompleted?.Invoke(this, new PhaseCompletedEventArgs
        {
            CompletedPhase = finished,
            NextPhase = next,
            AutoStarted = autoStart
        });
    }

    private TimerPhase GetNextPhase(bool countFocusCompletion)
    {
        if (CurrentPhase == TimerPhase.Focus)
        {
            if (_settings.EnableLongBreak &&
                countFocusCompletion &&
                CompletedFocusCycles > 0 &&
                CompletedFocusCycles % _settings.CyclesBeforeLongBreak == 0)
            {
                return TimerPhase.LongBreak;
            }
            return TimerPhase.ShortBreak;
        }

        return TimerPhase.Focus;
    }

    private void SetPhase(TimerPhase phase, bool autoStart)
    {
        CurrentPhase = phase;
        _totalSeconds = GetDurationSeconds(phase);
        _remainingSeconds = _totalSeconds;
        _currentPhaseManuallyStarted = false;

        if (autoStart)
        {
            _lastTickUtc = DateTime.UtcNow;
            IsRunning = true;
            _timer.Start();
        }
        else
        {
            IsRunning = false;
            _timer.Stop();
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private double GetDurationSeconds(TimerPhase phase) => phase switch
    {
        TimerPhase.Focus => _settings.FocusMinutes * 60.0,
        TimerPhase.ShortBreak => _settings.BreakMinutes * 60.0,
        TimerPhase.LongBreak => _settings.LongBreakMinutes * 60.0,
        _ => _settings.FocusMinutes * 60.0
    };
}
