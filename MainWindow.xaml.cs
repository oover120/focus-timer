using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using FocusTimer.Models;
using FocusTimer.Services;
using Color = System.Windows.Media.Color;
using Forms = System.Windows.Forms;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Point = System.Windows.Point;

namespace FocusTimer;

public partial class MainWindow : Window
{
    private readonly TimerSettings _settings;
    private readonly DailyStatsService _stats;
    private readonly PomodoroEngine _engine;

    private SettingsWindow? _settingsWindow;
    private StatsWindow? _statsWindow;
    private BreakAlertWindow? _alertWindow;
    private Forms.NotifyIcon? _trayIcon;
    private Forms.ToolStripMenuItem? _trayToggleItem;
    private Forms.ToolStripMenuItem? _trayDodgeItem;

    // Auto-dodge (slide aside on cursor hover; hold Ctrl to catch/interact)
    private enum DodgeState { Home, Dodged, Caught }
    private enum EntryEdge { None, Left, Right, Top, Bottom }
    private readonly DispatcherTimer _dodgePollTimer;
    private DodgeState _dodgeState = DodgeState.Home;
    private double _homeLeft;
    private double _homeTop;
    private double _dodgeLeft;
    private double _dodgeTop;
    private bool _isClickThrough;
    private Point? _lastCursorDip;
    private DateTime _homeClearedSinceUtc = DateTime.MinValue;
    private bool _isSliding;
    private double _slideTargetLeft;
    private double _slideTargetTop;
    private DateTime _lastRenderTimeUtc;

    // Drag tracking with threshold so clicks don't jitter
    private bool _isPointerDown;
    private bool _isDragging;
    private Point _dragStartScreen;
    private double _windowStartLeft;
    private double _windowStartTop;

    private readonly SolidColorBrush _focusAccent = new(Color.FromRgb(0x78, 0xD4, 0xE2));
    private readonly SolidColorBrush _breakAccent = new(Color.FromRgb(0x63, 0xDF, 0xAC));
    private readonly SolidColorBrush _longBreakAccent = new(Color.FromRgb(0xF2, 0xB8, 0x66));

    public MainWindow()
    {
        InitializeComponent();

        _settings = TimerSettings.Load();
        _stats = new DailyStatsService();
        _engine = new PomodoroEngine(_settings, _stats);
        _engine.StateChanged += Engine_StateChanged;
        _engine.PhaseCompleted += Engine_PhaseCompleted;

        _dodgePollTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(20)
        };
        _dodgePollTimer.Tick += DodgePollTimer_Tick;

        InitTrayIcon();
        RestoreOrSnapPosition();
        ApplyVisualSettings();
        RefreshUI();

        KeyDown += MainWindow_KeyDown;
        Closed += MainWindow_Closed;
    }

    private void MainWindow_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Space)
        {
            _engine.ToggleStartPause();
            e.Handled = true;
        }
    }

    private void ApplyVisualSettings()
    {
        Topmost = _settings.AlwaysOnTop;
        Opacity = _settings.Opacity;
        TaskNameText.Text = _settings.TaskName;
        CtxDodgeCursor.IsChecked = _settings.DodgeCursor;
        if (_trayDodgeItem != null)
        {
            _trayDodgeItem.Checked = _settings.DodgeCursor;
        }

        UpdateDodgeTimerState();
    }

    private void RestoreOrSnapPosition()
    {
        if (_settings.WindowLeft.HasValue && _settings.WindowTop.HasValue &&
            IsPositionOnAnyScreen(_settings.WindowLeft.Value, _settings.WindowTop.Value))
        {
            Left = _settings.WindowLeft.Value;
            Top = _settings.WindowTop.Value;
            _homeLeft = Left;
            _homeTop = Top;
            _dodgeState = DodgeState.Home;
        }
        else
        {
            SnapToBottomLeft();
        }
    }

    private void SnapToBottomLeft()
    {
        StopSlideAnimation();
        SetClickThrough(false);
        Rect workArea = SystemParameters.WorkArea;
        // Position neatly above taskbar on bottom-left (just like the reference screenshot)
        Left = workArea.Left + 4;
        Top = workArea.Bottom - Height + 4;
        _homeLeft = Left;
        _homeTop = Top;
        _dodgeState = DodgeState.Home;
        SaveCurrentPosition();
    }

    private bool IsPositionOnAnyScreen(double left, double top)
    {
        double centerX = left + Width / 2.0;
        double centerY = top + Height / 2.0;

        foreach (var screen in Forms.Screen.AllScreens)
        {
            var b = screen.WorkingArea;
            if (centerX >= b.Left - 80 && centerX <= b.Right + 80 &&
                centerY >= b.Top - 80 && centerY <= b.Bottom + 80)
            {
                return true;
            }
        }
        return false;
    }

    private void SaveCurrentPosition()
    {
        _settings.WindowLeft = _homeLeft;
        _settings.WindowTop = _homeTop;
        _settings.Save();
    }

    private void RefreshUI()
    {
        PhaseTitleText.Text = _engine.PhaseTitle;

        TimeSpan rem = _engine.Remaining;
        int totalMinutes = (int)rem.TotalMinutes;
        TimeDisplayText.Text = $"{totalMinutes:00}:{rem.Seconds:00}";

        ProgressRing.Progress = _engine.Progress;
        ProgressRing.ProgressBrush = _engine.CurrentPhase switch
        {
            TimerPhase.Focus => _focusAccent,
            TimerPhase.ShortBreak => _breakAccent,
            TimerPhase.LongBreak => _longBreakAccent,
            _ => _focusAccent
        };

        PauseIcon.Visibility = _engine.IsRunning ? Visibility.Visible : Visibility.Collapsed;
        PlayIcon.Visibility = _engine.IsRunning ? Visibility.Collapsed : Visibility.Visible;

        TaskNameText.Text = _engine.CurrentPhase == TimerPhase.Focus
            ? _settings.TaskName
            : (_engine.CurrentPhase == TimerPhase.LongBreak ? "Длинный перерыв — разомнитесь" : "Короткий перерыв — отдохните");

        string toggleLabel = _engine.IsRunning ? "Пауза" : "Старт";
        CtxTogglePlay.Header = toggleLabel;
        if (_trayToggleItem != null)
        {
            _trayToggleItem.Text = toggleLabel;
        }

        KeepAwakeService.SetActive(_engine.IsRunning && _settings.PreventScreensaver);

        if (_trayIcon != null)
        {
            string tip = $"{_engine.PhaseTitle} • {TimeDisplayText.Text}";
            _trayIcon.Text = tip.Length > 63 ? tip[..63] : tip;
        }
    }

    private void Engine_StateChanged(object? sender, EventArgs e)
    {
        RefreshUI();
    }

    private void Engine_PhaseCompleted(object? sender, PhaseCompletedEventArgs e)
    {
        bool enteringBreak = e.NextPhase != TimerPhase.Focus;

        if (_settings.SoundEnabled)
        {
            if (enteringBreak)
                SoundService.PlayBreakChime(_settings.SoundVolume);
            else
                SoundService.PlayFocusChime(_settings.SoundVolume);
        }

        if (_settings.ShowPopupAlert)
        {
            ShowPhaseAlert(e);
        }
        else if (_trayIcon != null)
        {
            string title = enteringBreak ? "Пора отдохнуть!" : "Время вернуться к работе";
            string body = enteringBreak
                ? $"Фокус завершён. Перерыв {_engine.CurrentPhaseMinutes} мин."
                : $"Перерыв окончен. Фокус {_settings.FocusMinutes} мин.";
            _trayIcon.ShowBalloonTip(4000, title, body, Forms.ToolTipIcon.Info);
        }
    }

    private void ShowPhaseAlert(PhaseCompletedEventArgs e)
    {
        _alertWindow?.Close();
        _alertWindow = new BreakAlertWindow(_engine, e);
        _alertWindow.Closed += (_, _) => _alertWindow = null;
        _alertWindow.Show();
    }

    // --- Play / Pause ring ---
    private void PlayPauseButton_Click(object sender, RoutedEventArgs e)
    {
        _engine.ToggleStartPause();
    }

    // --- Hover effects ---
    private void CardBorder_MouseEnter(object sender, MouseEventArgs e)
    {
        if (_settings.DodgeCursor && _dodgeState != DodgeState.Caught && !WindowInterop.IsCtrlPressed())
        {
            return;
        }

        ShowHoverActions();
    }

    private void CardBorder_MouseLeave(object sender, MouseEventArgs e)
    {
        HideHoverActions();
    }

    private void ShowHoverActions()
    {
        HoverActionsPanel.IsHitTestVisible = true;
        AnimateOpacity(HoverActionsPanel, 1.0, 140);
    }

    private void HideHoverActions()
    {
        HoverActionsPanel.IsHitTestVisible = false;
        AnimateOpacity(HoverActionsPanel, 0.0, 180);
    }

    private static void AnimateOpacity(UIElement target, double to, double ms)
    {
        var anim = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        target.BeginAnimation(OpacityProperty, anim);
    }

    // --- Auto-dodge (smoothly slide aside when cursor hovers) ---
    private void UpdateDodgeTimerState()
    {
        if (_settings.DodgeCursor)
        {
            if (!_dodgePollTimer.IsEnabled)
            {
                _dodgePollTimer.Start();
            }
        }
        else
        {
            SetClickThrough(false);
            if (_dodgeState != DodgeState.Home)
            {
                ReturnHome();
            }
            if (!_isSliding)
            {
                _dodgePollTimer.Stop();
            }
        }
    }

    private Rect GetTriggerRect(double winLeft, double winTop) =>
        new(winLeft + 8, winTop + 8, Width - 16, Height - 16);

    private Rect GetLeaveRect(double winLeft, double winTop) =>
        new(winLeft - 4, winTop - 4, Width + 8, Height + 8);

    private bool TryGetCursorDip(out Point cursorDip, out double dpiX, out double dpiY)
    {
        dpiX = 1.0;
        dpiY = 1.0;
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget != null)
        {
            dpiX = source.CompositionTarget.TransformFromDevice.M11;
            dpiY = source.CompositionTarget.TransformFromDevice.M22;
        }

        if (WindowInterop.TryGetCursorScreenPos(out int px, out int py))
        {
            cursorDip = new Point(px * dpiX, py * dpiY);
            return true;
        }

        cursorDip = default;
        return false;
    }

    private Rect GetWorkAreaForHomeDip(double dpiX, double dpiY)
    {
        int centerPhysX = (int)Math.Round((_homeLeft + Width / 2.0) / dpiX);
        int centerPhysY = (int)Math.Round((_homeTop + Height / 2.0) / dpiY);
        var screen = Forms.Screen.FromPoint(new System.Drawing.Point(centerPhysX, centerPhysY));
        var wa = screen.WorkingArea;
        return new Rect(wa.Left * dpiX, wa.Top * dpiY, wa.Width * dpiX, wa.Height * dpiY);
    }

    private static EntryEdge DetectEntryEdge(Point prev, Point curr, Rect rect)
    {
        double dx = curr.X - prev.X;
        double dy = curr.Y - prev.Y;
        double bestT = -1.0;
        EntryEdge edge = EntryEdge.None;

        if (prev.X <= rect.Left && dx > 0.001)
        {
            double t = (rect.Left - prev.X) / dx;
            if (t >= bestT) { bestT = t; edge = EntryEdge.Left; }
        }
        if (prev.X >= rect.Right && dx < -0.001)
        {
            double t = (rect.Right - prev.X) / dx;
            if (t >= bestT) { bestT = t; edge = EntryEdge.Right; }
        }
        if (prev.Y <= rect.Top && dy > 0.001)
        {
            double t = (rect.Top - prev.Y) / dy;
            if (t >= bestT) { bestT = t; edge = EntryEdge.Top; }
        }
        if (prev.Y >= rect.Bottom && dy < -0.001)
        {
            double t = (rect.Bottom - prev.Y) / dy;
            if (t >= bestT) { bestT = t; edge = EntryEdge.Bottom; }
        }

        return edge;
    }

    private bool IsCatchEntryEdge(EntryEdge edge, Rect workArea)
    {
        if (edge == EntryEdge.None) return false;

        bool leftHalf = (_homeLeft + Width / 2.0) <= (workArea.Left + workArea.Width / 2.0);
        bool pinnedNearTop = (_homeTop - workArea.Top) < 60;

        // Safe catch sides: bottom (from taskbar) — or top if pinned to top edge — plus outer screen side
        EntryEdge safeVertical = pinnedNearTop ? EntryEdge.Top : EntryEdge.Bottom;
        EntryEdge safeHorizontal = leftHalf ? EntryEdge.Left : EntryEdge.Right;

        return edge == safeVertical || edge == safeHorizontal;
    }

    private (double Left, double Top) ComputeDodgeTarget(Rect workArea)
    {
        // Card is inset by 12px drop-shadow margin on each side -> visible size is (Width-24) x (Height-24)
        double stepX = (Width - 24) + 36;
        double stepY = (Height - 24) + 28;

        bool leftHalf = (_homeLeft + Width / 2.0) <= (workArea.Left + workArea.Width / 2.0);
        bool bottomHalf = (_homeTop + Height / 2.0) >= (workArea.Top + workArea.Height / 2.0);

        double rightCand = _homeLeft + stepX;
        double leftCand = _homeLeft - stepX;
        double upCand = _homeTop - stepY;
        double downCand = _homeTop + stepY;

        bool FitsX(double x) => x + 12 >= workArea.Left + 4 && x + Width - 12 <= workArea.Right - 4;
        bool FitsY(double y) => y + 12 >= workArea.Top + 4 && y + Height - 12 <= workArea.Bottom - 4;

        // Prefer sliding sideways ("в сторонку") away from the nearest edge
        double primaryX = leftHalf ? rightCand : leftCand;
        double secondaryX = leftHalf ? leftCand : rightCand;

        if (FitsX(primaryX)) return (primaryX, _homeTop);
        if (FitsX(secondaryX)) return (secondaryX, _homeTop);

        // Fallback to vertical dodge if monitor is unusually narrow
        double primaryY = bottomHalf ? upCand : downCand;
        double secondaryY = bottomHalf ? downCand : upCand;

        if (FitsY(primaryY)) return (_homeLeft, primaryY);
        if (FitsY(secondaryY)) return (_homeLeft, secondaryY);

        double clampedX = Math.Clamp(primaryX, workArea.Left - 8, workArea.Right - Width + 8);
        return (clampedX, _homeTop);
    }

    private void DodgePollTimer_Tick(object? sender, EventArgs e)
    {
        if (!IsLoaded || !IsVisible) return;

        bool uiLocked = _isDragging
            || _settingsWindow != null
            || _statsWindow != null
            || (ContextMenu?.IsOpen ?? false);

        if (!_settings.DodgeCursor)
        {
            SetClickThrough(false);
            if (_dodgeState != DodgeState.Home && !uiLocked)
            {
                ReturnHome();
            }
            if (!_isSliding && _dodgeState == DodgeState.Home)
            {
                _dodgePollTimer.Stop();
            }
            return;
        }

        if (!TryGetCursorDip(out Point cursor, out double dpiX, out double dpiY))
        {
            return;
        }

        Point? prevCursor = _lastCursorDip;
        _lastCursorDip = cursor;

        if (uiLocked)
        {
            SetClickThrough(false);
            return;
        }

        bool ctrlDown = WindowInterop.IsCtrlPressed();

        switch (_dodgeState)
        {
            case DodgeState.Home:
                Rect homeTrigger = GetTriggerRect(_homeLeft, _homeTop);
                if (homeTrigger.Contains(cursor))
                {
                    Rect workArea = GetWorkAreaForHomeDip(dpiX, dpiY);
                    EntryEdge entryEdge = prevCursor.HasValue && !homeTrigger.Contains(prevCursor.Value)
                        ? DetectEntryEdge(prevCursor.Value, cursor, homeTrigger)
                        : EntryEdge.None;

                    if (ctrlDown || IsCatchEntryEdge(entryEdge, workArea))
                    {
                        // User entered from bottom/outer side or held Ctrl -> stay still so they can click Pause/Settings/Drag
                        _dodgeState = DodgeState.Caught;
                        SetClickThrough(false);
                        StopSlideAnimation();
                        ShowHoverActions();
                    }
                    else
                    {
                        (_dodgeLeft, _dodgeTop) = ComputeDodgeTarget(workArea);
                        _dodgeState = DodgeState.Dodged;
                        _homeClearedSinceUtc = DateTime.MinValue;
                        HideHoverActions();
                        SetClickThrough(true);
                        StartSlideTo(_dodgeLeft, _dodgeTop);
                    }
                }
                else if (ctrlDown || !_isSliding || !GetTriggerRect(Left, Top).Contains(cursor))
                {
                    SetClickThrough(false);
                }
                break;

            case DodgeState.Dodged:
                bool inHomeZone = GetLeaveRect(_homeLeft, _homeTop).Contains(cursor);
                bool reachedDodgedArea = Math.Abs(Left - _homeLeft) > Width * 0.6 || Math.Abs(Top - _homeTop) > Height * 0.6;

                // Catch the widget if user holds Ctrl on it OR intentionally follows it to its dodged position
                if ((ctrlDown || (!inHomeZone && reachedDodgedArea)) && GetTriggerRect(Left, Top).Contains(cursor))
                {
                    _dodgeState = DodgeState.Caught;
                    SetClickThrough(false);
                    StopSlideAnimation();
                    ShowHoverActions();
                    break;
                }

                if (ctrlDown || !_isSliding || !GetTriggerRect(Left, Top).Contains(cursor))
                {
                    SetClickThrough(false);
                }

                if (!inHomeZone)
                {
                    if (_homeClearedSinceUtc == DateTime.MinValue)
                    {
                        _homeClearedSinceUtc = DateTime.UtcNow;
                    }
                    else if ((DateTime.UtcNow - _homeClearedSinceUtc).TotalMilliseconds >= 260)
                    {
                        ReturnHome();
                    }
                }
                else
                {
                    _homeClearedSinceUtc = DateTime.MinValue;
                }
                break;

            case DodgeState.Caught:
                SetClickThrough(false);
                if (!GetLeaveRect(Left, Top).Contains(cursor))
                {
                    HideHoverActions();
                    ReturnHome();
                }
                break;
        }
    }

    private void ReturnHome()
    {
        _dodgeState = DodgeState.Home;
        _homeClearedSinceUtc = DateTime.MinValue;
        if (Math.Abs(Left - _homeLeft) > 0.5 || Math.Abs(Top - _homeTop) > 0.5)
        {
            StartSlideTo(_homeLeft, _homeTop);
        }
    }

    private void StartSlideTo(double targetLeft, double targetTop)
    {
        _slideTargetLeft = targetLeft;
        _slideTargetTop = targetTop;

        if (!_isSliding)
        {
            _isSliding = true;
            _lastRenderTimeUtc = DateTime.UtcNow;
            CompositionTarget.Rendering += OnSlideRendering;
        }
    }

    private void StopSlideAnimation()
    {
        if (_isSliding)
        {
            _isSliding = false;
            CompositionTarget.Rendering -= OnSlideRendering;
        }
    }

    private void OnSlideRendering(object? sender, EventArgs e)
    {
        DateTime now = DateTime.UtcNow;
        double dt = Math.Clamp((now - _lastRenderTimeUtc).TotalSeconds, 0.001, 0.05);
        _lastRenderTimeUtc = now;

        // Smooth ease-out glide (~95% complete in ~190ms)
        double factor = 1.0 - Math.Exp(-16.0 * dt);
        double dx = _slideTargetLeft - Left;
        double dy = _slideTargetTop - Top;

        if (Math.Abs(dx) < 0.6 && Math.Abs(dy) < 0.6)
        {
            Left = _slideTargetLeft;
            Top = _slideTargetTop;
            StopSlideAnimation();
            SetClickThrough(false);
            if (!_settings.DodgeCursor && _dodgeState == DodgeState.Home)
            {
                _dodgePollTimer.Stop();
            }
            return;
        }

        Left += dx * factor;
        Top += dy * factor;
    }

    private void SetClickThrough(bool enabled)
    {
        if (_isClickThrough == enabled) return;
        _isClickThrough = enabled;
        WindowInterop.SetClickThrough(this, enabled);
    }

    // --- Smooth drag handling ---
    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        StopSlideAnimation();
        SetClickThrough(false);
        _isPointerDown = true;
        _isDragging = false;
        _dragStartScreen = PointToScreen(e.GetPosition(this));
        _windowStartLeft = Left;
        _windowStartTop = Top;
    }

    private void Window_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isPointerDown || e.LeftButton != MouseButtonState.Pressed) return;

        Point currentScreen = PointToScreen(e.GetPosition(this));
        double dx = currentScreen.X - _dragStartScreen.X;
        double dy = currentScreen.Y - _dragStartScreen.Y;

        if (!_isDragging && (Math.Abs(dx) > 4 || Math.Abs(dy) > 4))
        {
            _isDragging = true;
            CaptureMouse();
        }

        if (_isDragging)
        {
            var source = PresentationSource.FromVisual(this);
            double dpiX = source?.CompositionTarget?.TransformFromDevice.M11 ?? 1.0;
            double dpiY = source?.CompositionTarget?.TransformFromDevice.M22 ?? 1.0;

            Left = _windowStartLeft + dx * dpiX;
            Top = _windowStartTop + dy * dpiY;
            RepositionSettingsIfOpen();
        }
    }

    private void Window_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isPointerDown) return;
        _isPointerDown = false;
        if (IsMouseCaptured) ReleaseMouseCapture();

        if (_isDragging)
        {
            _isDragging = false;
            _homeLeft = Left;
            _homeTop = Top;
            _dodgeState = _settings.DodgeCursor ? DodgeState.Caught : DodgeState.Home;
            SaveCurrentPosition();
            e.Handled = true;
        }
    }

    // --- Settings Flyout ---
    public void OpenSettingsForTest()
    {
        if (_settingsWindow == null)
        {
            ToggleSettingsFlyout();
        }
    }

    private void OpenStats_Click(object sender, RoutedEventArgs e)
    {
        ToggleStatsWindow();
    }

    private void ToggleStatsWindow()
    {
        if (_statsWindow != null)
        {
            _statsWindow.Activate();
            return;
        }

        _statsWindow = new StatsWindow(_stats);
        _statsWindow.Owner = this;
        _statsWindow.Closed += (_, _) => _statsWindow = null;
        PositionSettingsWindow(_statsWindow);
        _statsWindow.Show();
    }

    private void OpenSettings_Click(object sender, RoutedEventArgs e)
    {
        ToggleSettingsFlyout();
    }

    private void TaskNameButton_Click(object sender, RoutedEventArgs e)
    {
        ToggleSettingsFlyout(focusTaskField: true);
    }

    private void ToggleSettingsFlyout(bool focusTaskField = false)
    {
        if (_settingsWindow != null)
        {
            _settingsWindow.Close();
            _settingsWindow = null;
            return;
        }

        _settingsWindow = new SettingsWindow(_settings, _engine, OnSettingsApplied, ToggleStatsWindow);
        _settingsWindow.Owner = this;
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        PositionSettingsWindow(_settingsWindow);
        _settingsWindow.Show();
        if (focusTaskField)
        {
            _settingsWindow.FocusTaskInput();
        }
    }

    private void RepositionSettingsIfOpen()
    {
        if (_settingsWindow != null)
        {
            PositionSettingsWindow(_settingsWindow);
        }
    }

    private void PositionSettingsWindow(Window flyout)
    {
        Rect workArea = SystemParameters.WorkArea;
        double targetLeft = Left;
        double targetTop = Top - flyout.Height + 6;

        // If there isn't enough room above the widget, open below it
        if (targetTop < workArea.Top + 6)
        {
            targetTop = Top + Height - 6;
        }

        // Keep horizontally within work area
        if (targetLeft + flyout.Width > workArea.Right - 6)
        {
            targetLeft = workArea.Right - flyout.Width - 6;
        }
        if (targetLeft < workArea.Left + 6)
        {
            targetLeft = workArea.Left + 6;
        }

        flyout.Left = targetLeft;
        flyout.Top = targetTop;
    }

    private void OnSettingsApplied(int oldFocus, int oldBreak, int oldLongBreak)
    {
        _settings.Save();
        ApplyVisualSettings();
        _engine.ApplySettingsChanged(oldFocus, oldBreak, oldLongBreak);
    }

    // --- Button & Menu Handlers ---
    private void ResetButton_Click(object sender, RoutedEventArgs e)
    {
        _engine.ResetCurrentPhase(keepRunning: false);
    }

    private void SkipButton_Click(object sender, RoutedEventArgs e)
    {
        _engine.SkipPhase();
    }

    private void CtxTogglePlay_Click(object sender, RoutedEventArgs e) => _engine.ToggleStartPause();
    private void CtxAddFive_Click(object sender, RoutedEventArgs e) => _engine.AddMinutes(5);
    private void CtxResetPosition_Click(object sender, RoutedEventArgs e) => SnapToBottomLeft();

    private void CtxDodgeCursor_Click(object sender, RoutedEventArgs e)
    {
        ToggleDodgeCursor(fromContextMenu: true);
    }

    private void ToggleDodgeCursor(bool fromContextMenu)
    {
        _settings.DodgeCursor = !_settings.DodgeCursor;
        _settings.Save();
        if (_settings.DodgeCursor && fromContextMenu)
        {
            // Keep widget still until cursor leaves so it doesn't jump immediately when closing the menu
            _dodgeState = DodgeState.Caught;
        }
        ApplyVisualSettings();
    }

    private void CtxHideToTray_Click(object sender, RoutedEventArgs e)
    {
        _settingsWindow?.Close();
        Hide();
    }

    private void CtxExit_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    // --- System Tray Icon ---
    private void InitTrayIcon()
    {
        _trayIcon = new Forms.NotifyIcon
        {
            Icon = CreateTrayIcon(),
            Visible = true,
            Text = "FocusTimer"
        };

        var menu = new Forms.ContextMenuStrip();
        _trayToggleItem = new Forms.ToolStripMenuItem("Старт", null, (_, _) => Dispatcher.Invoke(_engine.ToggleStartPause));
        menu.Items.Add(_trayToggleItem);
        menu.Items.Add("Пропустить фазу", null, (_, _) => Dispatcher.Invoke(_engine.SkipPhase));
        menu.Items.Add("Сбросить", null, (_, _) => Dispatcher.Invoke(() => _engine.ResetCurrentPhase(false)));
        menu.Items.Add(new Forms.ToolStripSeparator());
        _trayDodgeItem = new Forms.ToolStripMenuItem("Убегать от курсора")
        {
            CheckOnClick = false,
            Checked = _settings.DodgeCursor
        };
        _trayDodgeItem.Click += (_, _) => Dispatcher.Invoke(() => ToggleDodgeCursor(fromContextMenu: false));
        menu.Items.Add(_trayDodgeItem);
        menu.Items.Add("Показать виджет", null, (_, _) => Dispatcher.Invoke(ShowAndActivate));
        menu.Items.Add("Статистика по дням", null, (_, _) => Dispatcher.Invoke(() =>
        {
            ShowAndActivate();
            ToggleStatsWindow();
        }));
        menu.Items.Add("Настройки", null, (_, _) => Dispatcher.Invoke(() =>
        {
            ShowAndActivate();
            if (_settingsWindow == null) ToggleSettingsFlyout();
        }));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => Dispatcher.Invoke(Close));

        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.MouseClick += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left)
            {
                Dispatcher.Invoke(() =>
                {
                    if (IsVisible)
                    {
                        Activate();
                    }
                    else
                    {
                        ShowAndActivate();
                    }
                });
            }
        };
    }

    private void ShowAndActivate()
    {
        StopSlideAnimation();
        SetClickThrough(false);
        Left = _homeLeft;
        Top = _homeTop;
        _dodgeState = DodgeState.Home;
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private static Icon CreateTrayIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(System.Drawing.Color.Transparent);

        using var bgBrush = new SolidBrush(System.Drawing.Color.FromArgb(255, 36, 42, 52));
        g.FillEllipse(bgBrush, 1, 1, 30, 30);

        using var trackPen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(255, 72, 82, 96), 3.2f);
        g.DrawEllipse(trackPen, 5, 5, 22, 22);

        using var arcPen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(255, 120, 212, 226), 3.2f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        g.DrawArc(arcPen, 5, 5, 22, 22, -90, 220);

        using var centerBrush = new SolidBrush(System.Drawing.Color.White);
        g.FillRectangle(centerBrush, 12.5f, 11f, 2.6f, 10f);
        g.FillRectangle(centerBrush, 17f, 11f, 2.6f, 10f);

        IntPtr hIcon = bmp.GetHicon();
        return System.Drawing.Icon.FromHandle(hIcon);
    }

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        _dodgePollTimer.Stop();
        StopSlideAnimation();
        SetClickThrough(false);
        KeepAwakeService.Reset();
        _stats.Flush();
        _alertWindow?.Close();
        _statsWindow?.Close();
        _settingsWindow?.Close();
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
    }
}
