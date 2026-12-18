using System.IO;
using System.Text.Json;

namespace FocusTimer.Services;

public sealed class DailyStatEntry
{
    public string Date { get; set; } = string.Empty; // yyyy-MM-dd
    public double FocusSeconds { get; set; }
    public double BreakSeconds { get; set; }
}

public sealed class DailyStatsService
{
    private static readonly string StatsDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FocusTimer");

    private static readonly string StatsPath = Path.Combine(StatsDir, "stats.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly Dictionary<string, DailyStatEntry> _entries = new();
    private DateTime _lastSaveUtc = DateTime.MinValue;
    private bool _isDirty;

    public event EventHandler? StatsUpdated;

    public DailyStatsService()
    {
        Load();
    }

    public void AddElapsed(TimerPhase phase, double seconds)
    {
        if (seconds <= 0) return;

        string today = DateTime.Today.ToString("yyyy-MM-dd");
        if (!_entries.TryGetValue(today, out var entry))
        {
            entry = new DailyStatEntry { Date = today };
            _entries[today] = entry;
        }

        if (phase == TimerPhase.Focus)
            entry.FocusSeconds += seconds;
        else
            entry.BreakSeconds += seconds;

        _isDirty = true;

        if ((DateTime.UtcNow - _lastSaveUtc).TotalSeconds >= 10)
        {
            Save();
        }

        StatsUpdated?.Invoke(this, EventArgs.Empty);
    }

    public DailyStatEntry GetToday()
    {
        string today = DateTime.Today.ToString("yyyy-MM-dd");
        return _entries.TryGetValue(today, out var entry)
            ? entry
            : new DailyStatEntry { Date = today };
    }

    public IReadOnlyList<DailyStatEntry> GetAllDescending()
    {
        return _entries.Values
            .OrderByDescending(e => e.Date, StringComparer.Ordinal)
            .ToList();
    }

    public void ClearAll()
    {
        _entries.Clear();
        _isDirty = true;
        Save();
        StatsUpdated?.Invoke(this, EventArgs.Empty);
    }

    public void Flush()
    {
        if (_isDirty)
        {
            Save();
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(StatsPath)) return;
            string json = File.ReadAllText(StatsPath);
            var list = JsonSerializer.Deserialize<List<DailyStatEntry>>(json);
            if (list == null) return;

            _entries.Clear();
            foreach (var item in list)
            {
                if (!string.IsNullOrWhiteSpace(item.Date))
                {
                    _entries[item.Date] = item;
                }
            }
        }
        catch
        {
            // Ignore unreadable stats file
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(StatsDir);
            var ordered = _entries.Values
                .OrderByDescending(e => e.Date, StringComparer.Ordinal)
                .ToList();
            string json = JsonSerializer.Serialize(ordered, JsonOptions);
            File.WriteAllText(StatsPath, json);
            _lastSaveUtc = DateTime.UtcNow;
            _isDirty = false;
        }
        catch
        {
            // Ignore write errors gracefully
        }
    }

    public static string FormatDuration(double totalSeconds)
    {
        int secs = (int)Math.Round(Math.Max(0, totalSeconds));
        if (secs < 60)
        {
            return secs == 0 ? "0 мин" : $"{secs} сек";
        }

        int totalMinutes = secs / 60;
        int hours = totalMinutes / 60;
        int minutes = totalMinutes % 60;

        if (hours == 0)
            return $"{minutes} мин";
        if (minutes == 0)
            return $"{hours} ч";
        return $"{hours} ч {minutes} мин";
    }
}
