using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using FocusTimer.Services;
using Color = System.Windows.Media.Color;

namespace FocusTimer;

public partial class BreakAlertWindow : Window
{
    private readonly PomodoroEngine _engine;
    private readonly PhaseCompletedEventArgs _args;
    private readonly DispatcherTimer _autoCloseTimer;

    public BreakAlertWindow(PomodoroEngine engine, PhaseCompletedEventArgs args)
    {
        InitializeComponent();
        _engine = engine;
        _args = args;

        bool isBreak = args.NextPhase != TimerPhase.Focus;
        Color accent = args.NextPhase switch
        {
            TimerPhase.ShortBreak => Color.FromRgb(0x63, 0xDF, 0xAC),
            TimerPhase.LongBreak => Color.FromRgb(0xF2, 0xB8, 0x66),
            _ => Color.FromRgb(0x78, 0xD4, 0xE2)
        };

        AccentDot.Fill = new SolidColorBrush(accent);
        AlertCard.BorderBrush = new SolidColorBrush(Color.FromArgb(0x99, accent.R, accent.G, accent.B));
        PrimaryActionButton.Background = new SolidColorBrush(accent);

        if (isBreak)
        {
            TitleText.Text = args.NextPhase == TimerPhase.LongBreak
                ? "Время длинного отдыха!"
                : "Пора отдохнуть!";
            SubtitleText.Text = $"Фокус завершён. Сделайте паузу на {_engine.CurrentPhaseMinutes} мин, дайте глазам и спине отдохнуть.";
            PrimaryActionButton.Content = args.AutoStarted ? "Хорошо" : "Начать перерыв";
            SnoozeButton.Content = "+5 мин работы";
        }
        else
        {
            TitleText.Text = "Перерыв завершён";
            SubtitleText.Text = $"Пора возвращаться к задачам — фокус на {_engine.CurrentPhaseMinutes} мин.";
            PrimaryActionButton.Content = args.AutoStarted ? "Поехали" : "Начать фокус";
            SnoozeButton.Content = "+5 мин отдыха";
        }

        Rect workArea = SystemParameters.WorkArea;
        Left = workArea.Right - Width - 8;
        Top = workArea.Bottom - Height - 8;

        _autoCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(18) };
        _autoCloseTimer.Tick += (_, _) =>
        {
            _autoCloseTimer.Stop();
            Close();
        };
        _autoCloseTimer.Start();
    }

    private void PrimaryAction_Click(object sender, RoutedEventArgs e)
    {
        _autoCloseTimer.Stop();
        if (!_engine.IsRunning)
        {
            _engine.Start();
        }
        Close();
    }

    private void Snooze_Click(object sender, RoutedEventArgs e)
    {
        _autoCloseTimer.Stop();
        // Return to the completed phase for 5 more minutes
        _engine.SwitchToPhase(_args.CompletedPhase, startImmediately: false);
        _engine.ResetCurrentPhase(keepRunning: false);
        // Set remaining to exactly 5 minutes by switching and adjusting
        int currentMins = _engine.CurrentPhaseMinutes;
        _engine.AddMinutes(5 - currentMins);
        _engine.Start();
        Close();
    }

    private void Dismiss_Click(object sender, RoutedEventArgs e)
    {
        _autoCloseTimer.Stop();
        Close();
    }
}
