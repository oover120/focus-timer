using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FocusTimer.Models;
using FocusTimer.Services;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace FocusTimer;

public partial class SettingsWindow : Window
{
    private readonly TimerSettings _settings;
    private readonly PomodoroEngine _engine;
    private readonly Action<int, int, int> _onApplied;
    private readonly Action _onOpenStats;
    private bool _isLoading = true;

    public SettingsWindow(TimerSettings settings, PomodoroEngine engine, Action<int, int, int> onApplied, Action onOpenStats)
    {
        _settings = settings;
        _engine = engine;
        _onApplied = onApplied;
        _onOpenStats = onOpenStats;

        InitializeComponent();
        LoadFields();
    }

    public void FocusTaskInput()
    {
        TaskNameBox.Focus();
        TaskNameBox.SelectAll();
    }

    private void LoadFields()
    {
        _isLoading = true;

        StatsText.Text = $"Сегодня завершено сессий: {_settings.CompletedSessionsToday}";
        FocusMinutesBox.Text = _settings.FocusMinutes.ToString();
        BreakMinutesBox.Text = _settings.BreakMinutes.ToString();
        LongBreakCheck.IsChecked = _settings.EnableLongBreak;
        LongBreakMinutesBox.Text = _settings.LongBreakMinutes.ToString();
        CyclesBox.Text = _settings.CyclesBeforeLongBreak.ToString();
        LongBreakPanel.Visibility = _settings.EnableLongBreak ? Visibility.Visible : Visibility.Collapsed;

        TaskNameBox.Text = _settings.TaskName;

        AutoBreakCheck.IsChecked = _settings.AutoStartBreak;
        AutoFocusCheck.IsChecked = _settings.AutoStartFocus;
        PopupAlertCheck.IsChecked = _settings.ShowPopupAlert;
        SoundCheck.IsChecked = _settings.SoundEnabled;
        VolumeSlider.Value = _settings.SoundVolume;
        VolumePercentText.Text = $"{_settings.SoundVolume}%";
        VolumeRow.Visibility = _settings.SoundEnabled ? Visibility.Visible : Visibility.Collapsed;

        TopmostCheck.IsChecked = _settings.AlwaysOnTop;
        DodgeCursorCheck.IsChecked = _settings.DodgeCursor;
        PreventScreensaverCheck.IsChecked = _settings.PreventScreensaver;
        int opacityPct = (int)Math.Round(_settings.Opacity * 100);
        OpacitySlider.Value = opacityPct;
        OpacityPercentText.Text = $"{opacityPct}%";
        StartupCheck.IsChecked = _settings.RunAtStartup;

        _isLoading = false;
        UpdatePresetHighlights();
    }

    private void UpdatePresetHighlights()
    {
        string current = $"{_settings.FocusMinutes}:{_settings.BreakMinutes}";
        var activeBg = new SolidColorBrush(Color.FromArgb(0x30, 0x78, 0xD4, 0xE2));
        var activeBorder = new SolidColorBrush(Color.FromRgb(0x78, 0xD4, 0xE2));
        var normalBg = new SolidColorBrush(Color.FromRgb(0x2B, 0x33, 0x40));
        var normalBorder = new SolidColorBrush(Color.FromArgb(0x44, 0x5A, 0x67, 0x7C));

        foreach (var child in PresetsGrid.Children)
        {
            if (child is Button btn && btn.Tag is string tag)
            {
                bool active = tag == current;
                btn.Background = active ? activeBg : normalBg;
                btn.BorderBrush = active ? activeBorder : normalBorder;
            }
        }
    }

    private void CommitAndNotify(Action mutate)
    {
        if (_isLoading) return;
        int oldFocus = _settings.FocusMinutes;
        int oldBreak = _settings.BreakMinutes;
        int oldLong = _settings.LongBreakMinutes;

        mutate();
        _settings.Clamp();
        _onApplied(oldFocus, oldBreak, oldLong);
        UpdatePresetHighlights();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            DragMove();
        }
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void OpenStatsButton_Click(object sender, RoutedEventArgs e) => _onOpenStats();

    private void SwitchToFocus_Click(object sender, RoutedEventArgs e) => _engine.SwitchToPhase(TimerPhase.Focus, startImmediately: false);
    private void SwitchToBreak_Click(object sender, RoutedEventArgs e) => _engine.SwitchToPhase(TimerPhase.ShortBreak, startImmediately: false);
    private void ResetTimer_Click(object sender, RoutedEventArgs e) => _engine.ResetCurrentPhase(keepRunning: false);

    private void Preset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string tag)
        {
            string[] parts = tag.Split(':');
            if (parts.Length == 2 &&
                int.TryParse(parts[0], out int f) &&
                int.TryParse(parts[1], out int b))
            {
                CommitAndNotify(() =>
                {
                    _settings.FocusMinutes = f;
                    _settings.BreakMinutes = b;
                });
                _isLoading = true;
                FocusMinutesBox.Text = _settings.FocusMinutes.ToString();
                BreakMinutesBox.Text = _settings.BreakMinutes.ToString();
                _isLoading = false;
            }
        }
    }

    private void AdjustFocus(int delta)
    {
        CommitAndNotify(() => _settings.FocusMinutes = Math.Clamp(_settings.FocusMinutes + delta, 1, 180));
        FocusMinutesBox.Text = _settings.FocusMinutes.ToString();
    }

    private void AdjustBreak(int delta)
    {
        CommitAndNotify(() => _settings.BreakMinutes = Math.Clamp(_settings.BreakMinutes + delta, 1, 60));
        BreakMinutesBox.Text = _settings.BreakMinutes.ToString();
    }

    private void AdjustLongBreak(int delta)
    {
        CommitAndNotify(() => _settings.LongBreakMinutes = Math.Clamp(_settings.LongBreakMinutes + delta, 5, 90));
        LongBreakMinutesBox.Text = _settings.LongBreakMinutes.ToString();
    }

    private void AdjustCycles(int delta)
    {
        CommitAndNotify(() => _settings.CyclesBeforeLongBreak = Math.Clamp(_settings.CyclesBeforeLongBreak + delta, 2, 10));
        CyclesBox.Text = _settings.CyclesBeforeLongBreak.ToString();
    }

    private void FocusMinus_Click(object sender, RoutedEventArgs e) => AdjustFocus(-1);
    private void FocusPlus_Click(object sender, RoutedEventArgs e) => AdjustFocus(1);
    private void BreakMinus_Click(object sender, RoutedEventArgs e) => AdjustBreak(-1);
    private void BreakPlus_Click(object sender, RoutedEventArgs e) => AdjustBreak(1);
    private void LongBreakMinus_Click(object sender, RoutedEventArgs e) => AdjustLongBreak(-1);
    private void LongBreakPlus_Click(object sender, RoutedEventArgs e) => AdjustLongBreak(1);
    private void CyclesMinus_Click(object sender, RoutedEventArgs e) => AdjustCycles(-1);
    private void CyclesPlus_Click(object sender, RoutedEventArgs e) => AdjustCycles(1);

    private void NumericBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ApplyNumericInputs();
            Keyboard.ClearFocus();
        }
    }

    private void NumericBox_LostFocus(object sender, RoutedEventArgs e)
    {
        ApplyNumericInputs();
    }

    private void ApplyNumericInputs()
    {
        CommitAndNotify(() =>
        {
            if (int.TryParse(FocusMinutesBox.Text, out int f)) _settings.FocusMinutes = f;
            if (int.TryParse(BreakMinutesBox.Text, out int b)) _settings.BreakMinutes = b;
            if (int.TryParse(LongBreakMinutesBox.Text, out int lb)) _settings.LongBreakMinutes = lb;
            if (int.TryParse(CyclesBox.Text, out int cyc)) _settings.CyclesBeforeLongBreak = cyc;
        });

        _isLoading = true;
        FocusMinutesBox.Text = _settings.FocusMinutes.ToString();
        BreakMinutesBox.Text = _settings.BreakMinutes.ToString();
        LongBreakMinutesBox.Text = _settings.LongBreakMinutes.ToString();
        CyclesBox.Text = _settings.CyclesBeforeLongBreak.ToString();
        _isLoading = false;
    }

    private void TaskNameBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isLoading) return;
        string text = TaskNameBox.Text.Trim();
        CommitAndNotify(() => _settings.TaskName = string.IsNullOrEmpty(text) ? "Работа за ПК" : text);
    }

    private void SettingToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        CommitAndNotify(() =>
        {
            _settings.EnableLongBreak = LongBreakCheck.IsChecked == true;
            _settings.AutoStartBreak = AutoBreakCheck.IsChecked == true;
            _settings.AutoStartFocus = AutoFocusCheck.IsChecked == true;
            _settings.ShowPopupAlert = PopupAlertCheck.IsChecked == true;
            _settings.SoundEnabled = SoundCheck.IsChecked == true;
            _settings.AlwaysOnTop = TopmostCheck.IsChecked == true;
            _settings.DodgeCursor = DodgeCursorCheck.IsChecked == true;
            _settings.PreventScreensaver = PreventScreensaverCheck.IsChecked == true;
        });

        LongBreakPanel.Visibility = _settings.EnableLongBreak ? Visibility.Visible : Visibility.Collapsed;
        VolumeRow.Visibility = _settings.SoundEnabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isLoading) return;
        int vol = (int)Math.Round(VolumeSlider.Value);
        VolumePercentText.Text = $"{vol}%";
        CommitAndNotify(() => _settings.SoundVolume = vol);
    }

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isLoading) return;
        int pct = (int)Math.Round(OpacitySlider.Value);
        OpacityPercentText.Text = $"{pct}%";
        CommitAndNotify(() => _settings.Opacity = pct / 100.0);
    }

    private void StartupCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        bool enabled = StartupCheck.IsChecked == true;
        TimerSettings.SetStartupEnabled(enabled);
        CommitAndNotify(() => _settings.RunAtStartup = enabled);
    }

    private void TestSound_Click(object sender, RoutedEventArgs e)
    {
        SoundService.PlayBreakChime(_settings.SoundVolume);
    }
}
