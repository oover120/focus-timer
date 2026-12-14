using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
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
    private readonly PomodoroEngine _engine;

    private SettingsWindow? _settingsWindow;
    private BreakAlertWindow? _alertWindow;
    private Forms.NotifyIcon? _trayIcon;
    private Forms.ToolStripMenuItem? _trayToggleItem;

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
        _engine = new PomodoroEngine(_settings);
        _engine.StateChanged += Engine_StateChanged;
        _engine.PhaseCompleted += Engine_PhaseCompleted;

        ApplyVisualSettings();
        RestoreOrSnapPosition();
        InitTrayIcon();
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
    }

    private void RestoreOrSnapPosition()
    {
        if (_settings.WindowLeft.HasValue && _settings.WindowTop.HasValue &&
            IsPositionOnAnyScreen(_settings.WindowLeft.Value, _settings.WindowTop.Value))
        {
            Left = _settings.WindowLeft.Value;
            Top = _settings.WindowTop.Value;
        }
        else
        {
            SnapToBottomLeft();
        }
    }

    private void SnapToBottomLeft()
    {
        Rect workArea = SystemParameters.WorkArea;
        // Position neatly above taskbar on bottom-left (just like the reference screenshot)
        Left = workArea.Left + 4;
        Top = workArea.Bottom - Height + 4;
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
        _settings.WindowLeft = Left;
        _settings.WindowTop = Top;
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
        HoverActionsPanel.IsHitTestVisible = true;
        AnimateOpacity(HoverActionsPanel, 1.0, 140);
    }

    private void CardBorder_MouseLeave(object sender, MouseEventArgs e)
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

    // --- Smooth drag handling ---
    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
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

        _settingsWindow = new SettingsWindow(_settings, _engine, OnSettingsApplied);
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
        menu.Items.Add("Показать виджет", null, (_, _) => Dispatcher.Invoke(ShowAndActivate));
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
        KeepAwakeService.Reset();
        _alertWindow?.Close();
        _settingsWindow?.Close();
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
    }
}
