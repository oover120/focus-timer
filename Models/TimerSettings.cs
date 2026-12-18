using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace FocusTimer.Models;

public sealed class TimerSettings
{
    public int FocusMinutes { get; set; } = 30;
    public int BreakMinutes { get; set; } = 5;
    public bool EnableLongBreak { get; set; } = false;
    public int LongBreakMinutes { get; set; } = 15;
    public int CyclesBeforeLongBreak { get; set; } = 4;

    public string TaskName { get; set; } = "Работа за ПК";

    public bool AutoStartBreak { get; set; } = true;
    public bool AutoStartFocus { get; set; } = false;

    public bool SoundEnabled { get; set; } = true;
    public int SoundVolume { get; set; } = 70; // 0..100
    public bool ShowPopupAlert { get; set; } = true;

    public bool AlwaysOnTop { get; set; } = true;
    public bool DodgeCursor { get; set; } = true;
    public bool PreventScreensaver { get; set; } = true;
    public double Opacity { get; set; } = 0.96; // 0.50..1.00
    public bool RunAtStartup { get; set; } = false;

    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }

    public int CompletedSessionsToday { get; set; } = 0;
    public string LastSessionDate { get; set; } = DateTime.Today.ToString("yyyy-MM-dd");

    private static readonly string SettingsDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FocusTimer");

    private static readonly string SettingsPath = Path.Combine(SettingsDir, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public void Clamp()
    {
        FocusMinutes = Math.Clamp(FocusMinutes, 1, 180);
        BreakMinutes = Math.Clamp(BreakMinutes, 1, 60);
        LongBreakMinutes = Math.Clamp(LongBreakMinutes, 5, 90);
        CyclesBeforeLongBreak = Math.Clamp(CyclesBeforeLongBreak, 2, 10);
        SoundVolume = Math.Clamp(SoundVolume, 0, 100);
        Opacity = Math.Clamp(Opacity, 0.50, 1.00);
        if (string.IsNullOrWhiteSpace(TaskName))
        {
            TaskName = "Работа за ПК";
        }

        string today = DateTime.Today.ToString("yyyy-MM-dd");
        if (LastSessionDate != today)
        {
            LastSessionDate = today;
            CompletedSessionsToday = 0;
        }
    }

    public static TimerSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                string json = File.ReadAllText(SettingsPath);
                var loaded = JsonSerializer.Deserialize<TimerSettings>(json);
                if (loaded != null)
                {
                    loaded.Clamp();
                    loaded.RunAtStartup = IsStartupEnabled();
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to defaults if file is unreadable
        }

        var defaults = new TimerSettings();
        defaults.RunAtStartup = IsStartupEnabled();
        return defaults;
    }

    public void Save()
    {
        try
        {
            Clamp();
            Directory.CreateDirectory(SettingsDir);
            string json = JsonSerializer.Serialize(this, JsonOptions);
            File.WriteAllText(SettingsPath, json);
        }
        catch
        {
            // Ignore write errors gracefully
        }
    }

    private const string StartupRegKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupAppName = "FocusTimerWidget";

    public static bool IsStartupEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(StartupRegKey, false);
            return key?.GetValue(StartupAppName) != null;
        }
        catch
        {
            return false;
        }
    }

    public static void SetStartupEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(StartupRegKey, true);
            if (key == null) return;

            if (enabled)
            {
                string? exePath = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exePath))
                {
                    key.SetValue(StartupAppName, $"\"{exePath}\"");
                }
            }
            else
            {
                key.DeleteValue(StartupAppName, false);
            }
        }
        catch
        {
            // Ignore registry permission errors
        }
    }
}
