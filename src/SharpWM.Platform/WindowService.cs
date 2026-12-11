using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using SharpWM.Common;
using static SharpWM.Platform.NativeMethods;

namespace SharpWM.Platform;

/// <summary>
/// Win32 implementation of <see cref="IWindowApi"/>.
/// </summary>
[SupportedOSPlatform("windows10.0.17763.0")]
public sealed class WindowService : IWindowApi
{
    private static readonly HashSet<string> IgnoredClasses = new(StringComparer.Ordinal)
    {
        "Progman",                         // desktop
        "WorkerW",                         // desktop wallpaper host
        "Shell_TrayWnd",                   // taskbar
        "Shell_SecondaryTrayWnd",          // taskbar on secondary monitors
        "Windows.UI.Core.CoreWindow",      // start menu, search, action center
        "XamlExplorerHostIslandWindow",    // alt-tab / task view
        "TopLevelWindowForOverflowXamlIsland", // tray overflow
        "ForegroundStaging",
        "MultitaskingViewFrame",
        "NotifyIconOverflowWindow",
    };

    private readonly uint _ownPid = (uint)Environment.ProcessId;
    private readonly nint _consoleWindow = GetConsoleWindow();

    // ── Enumeration ─────────────────────────────────────────────

    /// <summary>All top-level windows, in z-order.</summary>
    public static IReadOnlyList<nint> EnumerateWindows()
    {
        var result = new List<nint>();
        EnumWindows((hwnd, _) => { result.Add(hwnd); return true; }, 0);
        return result;
    }

    public static nint GetForeground() => GetForegroundWindow();

    // ── Classification ──────────────────────────────────────────

    public WindowKind Classify(nint handle)
    {
        if (handle == 0 || handle == _consoleWindow) return WindowKind.Ignore;
        if (!IsWindow(handle) || !IsWindowVisible(handle)) return WindowKind.Ignore;
        if (GetAncestor(handle, GA_ROOT) != handle) return WindowKind.Ignore;

        GetWindowThreadProcessId(handle, out var pid);
        if (pid == _ownPid) return WindowKind.Ignore;

        long style   = GetWindowLongPtr(handle, GWL_STYLE);
        long exStyle = GetWindowLongPtr(handle, GWL_EXSTYLE);

        if ((style & WS_CHILD) != 0) return WindowKind.Ignore;
        if ((exStyle & (WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)) != 0) return WindowKind.Ignore;
        if (IsCloaked(handle)) return WindowKind.Ignore;

        var cls = GetClassName(handle);
        if (IgnoredClasses.Contains(cls)) return WindowKind.Ignore;

        bool hasCaption = (style & WS_CAPTION) == WS_CAPTION;
        bool resizable  = (style & WS_THICKFRAME) != 0;

        // Popups without frame or title bar: menus, splash screens, overlays.
        if (!hasCaption && !resizable) return WindowKind.Ignore;

        var bounds = GetBounds(handle);
        if (bounds.Width <= 0 || bounds.Height <= 0) return WindowKind.Ignore;

        // Dialogs, owned windows and fixed-size windows float.
        if (GetWindow(handle, GW_OWNER) != 0) return WindowKind.Float;
        if (cls == "#32770") return WindowKind.Float;
        if ((exStyle & WS_EX_DLGMODALFRAME) != 0) return WindowKind.Float;
        if (!resizable) return WindowKind.Float;

        return WindowKind.Tile;
    }

    private static bool IsCloaked(nint handle) =>
        DwmGetWindowAttribute(handle, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

    string IWindowApi.GetClassName(nint handle) => GetClassName(handle);

    public static string GetClassName(nint handle)
    {
        var sb = new StringBuilder(256);
        int len = GetClassNameW(handle, sb, sb.Capacity);
        return len > 0 ? sb.ToString() : string.Empty;
    }

    // ── Info ────────────────────────────────────────────────────

    public string GetTitle(nint handle)
    {
        var sb = new StringBuilder(512);
        int len = GetWindowTextW(handle, sb, sb.Capacity);
        return len > 0 ? sb.ToString() : string.Empty;
    }

    public string GetProcessName(nint handle)
    {
        GetWindowThreadProcessId(handle, out var pid);
        try
        {
            using var p = Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch
        {
            return string.Empty;
        }
    }

    public bool IsMinimized(nint handle) => IsIconic(handle);

    /// <summary>Visible bounds of the window (without the invisible DWM resize borders).</summary>
    public Rect GetBounds(nint handle)
    {
        if (DwmGetWindowAttribute(handle, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT frame, Marshal.SizeOf<RECT>()) == 0)
            return ToRect(frame);
        return GetWindowRect(handle, out var rc) ? ToRect(rc) : Rect.Empty;
    }

    // ── Actions ─────────────────────────────────────────────────

    public void SetBounds(nint handle, Rect rect)
    {
        if (!IsWindow(handle)) return;

        // A maximized window ignores SetWindowPos until it is restored.
        if (IsZoomed(handle))
            ShowWindow(handle, SW_SHOWNOACTIVATE);

        // Windows 10/11 add invisible resize borders around most windows:
        // grow the target rect by their size so the visible frame matches the layout.
        var target = rect;
        if (GetWindowRect(handle, out var outer) &&
            DwmGetWindowAttribute(handle, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT frame, Marshal.SizeOf<RECT>()) == 0)
        {
            int left   = frame.left - outer.left;
            int top    = frame.top - outer.top;
            int right  = outer.right - frame.right;
            int bottom = outer.bottom - frame.bottom;
            if (left is >= 0 and < 50 && top is >= 0 and < 50 && right is >= 0 and < 50 && bottom is >= 0 and < 50)
                target = new Rect(rect.X - left, rect.Y - top, rect.Width + left + right, rect.Height + top + bottom);
        }

        const uint flags = SWP_NOACTIVATE | SWP_NOZORDER | SWP_NOOWNERZORDER | SWP_ASYNCWINDOWPOS;

        // When a window moves to a monitor with a different DPI, Windows rescales it
        // after the first move: a second call puts it at the right size.
        var targetRc = new RECT { left = target.X, top = target.Y, right = target.Right, bottom = target.Bottom };
        bool changesMonitor = MonitorFromWindow(handle, MONITOR_DEFAULTTONEAREST)
                              != MonitorFromRect(ref targetRc, MONITOR_DEFAULTTONEAREST);

        SetWindowPos(handle, 0, target.X, target.Y, target.Width, target.Height, flags);
        if (changesMonitor)
            SetWindowPos(handle, 0, target.X, target.Y, target.Width, target.Height, flags);
    }

    public void Show(nint handle)
    {
        if (IsWindow(handle))
            ShowWindowAsync(handle, SW_SHOWNA);
    }

    public void Hide(nint handle)
    {
        if (IsWindow(handle))
            ShowWindowAsync(handle, SW_HIDE);
    }

    public void Focus(nint handle)
    {
        if (!IsWindow(handle)) return;
        if (IsIconic(handle))
            ShowWindow(handle, SW_RESTORE);

        if (SetForegroundWindow(handle)) return;

        // Windows only lets the process that received the last input event steal
        // the foreground: inject a no-op mouse event and retry.
        var input = new[] { new INPUT { type = INPUT_MOUSE, mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_MOVE } } };
        SendInput(1, input, Marshal.SizeOf<INPUT>());
        if (!SetForegroundWindow(handle))
            BringWindowToTop(handle);
    }

    public void Close(nint handle)
    {
        if (IsWindow(handle))
            PostMessageW(handle, WM_CLOSE, 0, 0);
    }

    public void Minimize(nint handle)
    {
        // SW_MINIMIZE activates the next top-level window, like the title bar button.
        if (IsWindow(handle))
            ShowWindowAsync(handle, SW_MINIMIZE);
    }

    private static Rect ToRect(RECT rc) => new(rc.left, rc.top, rc.right - rc.left, rc.bottom - rc.top);
}
