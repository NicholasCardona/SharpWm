using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using SharpWM.Common;
using static SharpWM.Platform.NativeMethods;

namespace SharpWM.Platform;

[SupportedOSPlatform("windows10.0.17763.0")]
public static class MonitorService
{
    /// <summary>
    /// Makes the process per-monitor DPI aware (v2), so that window and monitor
    /// coordinates are real pixels on every monitor. Must run before any other
    /// windowing call.
    /// </summary>
    public static bool EnableDpiAwareness() =>
        SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);

    public static IReadOnlyList<MonitorContainer> EnumerateMonitors()
    {
        var monitors = new List<MonitorContainer>();

        EnumDisplayMonitors(0, 0, (hMonitor, _, _, _) =>
        {
            var info = new MONITORINFOEX { cbSize = (uint)Marshal.SizeOf<MONITORINFOEX>(), szDevice = string.Empty };
            if (!GetMonitorInfo(hMonitor, ref info))
                return true;

            monitors.Add(new MonitorContainer
            {
                DeviceName  = info.szDevice ?? string.Empty,
                Bounds      = ToRect(info.rcMonitor),
                WorkingArea = ToRect(info.rcWork),
                IsPrimary   = (info.dwFlags & MONITORINFOF_PRIMARY) != 0
            });
            return true;
        }, 0);

        return monitors.AsReadOnly();
    }

    private static Rect ToRect(RECT rc) => new(rc.left, rc.top, rc.right - rc.left, rc.bottom - rc.top);
}
