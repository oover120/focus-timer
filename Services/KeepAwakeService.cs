using System.Runtime.InteropServices;

namespace FocusTimer.Services;

public static class KeepAwakeService
{
    private const uint ES_CONTINUOUS = 0x80000000;
    private const uint ES_SYSTEM_REQUIRED = 0x00000001;
    private const uint ES_DISPLAY_REQUIRED = 0x00000002;

    private static bool _isActive;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SetThreadExecutionState(uint esFlags);

    public static void SetActive(bool active)
    {
        if (_isActive == active) return;
        _isActive = active;

        if (active)
        {
            SetThreadExecutionState(ES_CONTINUOUS | ES_DISPLAY_REQUIRED | ES_SYSTEM_REQUIRED);
        }
        else
        {
            SetThreadExecutionState(ES_CONTINUOUS);
        }
    }

    public static void Reset()
    {
        _isActive = false;
        SetThreadExecutionState(ES_CONTINUOUS);
    }
}
