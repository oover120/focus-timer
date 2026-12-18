using System.Globalization;
using System.Windows;
using System.Windows.Input;
using FocusTimer.Services;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace FocusTimer;

public partial class StatsWindow : Window
{
    private readonly DailyStatsService _stats;
    private static readonly CultureInfo RuCulture = new("ru-RU");

    private sealed class DayRowViewModel
    {
        public string DateLabel { get; init; } = string.Empty;
        public string FocusLabel { get; init; } = string.Empty;
        public string BreakLabel { get; init; } = string.Empty;
        public GridLength FocusRatio { get; init; } = new(1, GridUnitType.Star);
        public GridLength BreakRatio { get; init; } = new(0, GridUnitType.Star);
    }

    public StatsWindow(DailyStatsService stats)
    {
        _stats = stats;
        InitializeComponent();

        _stats.StatsUpdated += Stats_Updated;
        Closed += (_, _) => _stats.StatsUpdated -= Stats_Updated;

        Refresh();
    }

    private void Stats_Updated(object? sender, EventArgs e)
    {
        Dispatcher.Invoke(Refresh);
    }

    private void Refresh()
    {
        var today = _stats.GetToday();
        TodayFocusText.Text = DailyStatsService.FormatDuration(today.FocusSeconds);
        TodayBreakText.Text = DailyStatsService.FormatDuration(today.BreakSeconds);

        var all = _stats.GetAllDescending();
        var rows = new List<DayRowViewModel>(all.Count);

        string todayKey = DateTime.Today.ToString("yyyy-MM-dd");
        string yesterdayKey = DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd");

        foreach (var entry in all)
        {
            if (entry.FocusSeconds < 1 && entry.BreakSeconds < 1) continue;

            string label = FormatDateLabel(entry.Date, todayKey, yesterdayKey);
            double focusVal = Math.Max(0, entry.FocusSeconds);
            double breakVal = Math.Max(0, entry.BreakSeconds);

            rows.Add(new DayRowViewModel
            {
                DateLabel = label,
                FocusLabel = DailyStatsService.FormatDuration(focusVal),
                BreakLabel = DailyStatsService.FormatDuration(breakVal),
                FocusRatio = new GridLength(focusVal > 0 ? focusVal : 0.0001, GridUnitType.Star),
                BreakRatio = new GridLength(breakVal > 0 ? breakVal : 0.0001, GridUnitType.Star)
            });
        }

        DaysList.ItemsSource = rows;
        EmptyStateText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string FormatDateLabel(string dateKey, string todayKey, string yesterdayKey)
    {
        if (DateTime.TryParseExact(dateKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
        {
            string shortDate = dt.ToString("d MMM", RuCulture);
            if (dateKey == todayKey) return $"Сегодня, {shortDate}";
            if (dateKey == yesterdayKey) return $"Вчера, {shortDate}";
            return dt.Year == DateTime.Today.Year
                ? dt.ToString("d MMMM, ddd", RuCulture)
                : dt.ToString("d MMM yyyy", RuCulture);
        }
        return dateKey;
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left) DragMove();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        var result = System.Windows.MessageBox.Show(
            "Очистить всю статистику по дням?",
            "FocusTimer",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (result == MessageBoxResult.Yes)
        {
            _stats.ClearAll();
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
