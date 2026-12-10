using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using static SharpWM.Platform.NativeMethods;

namespace SharpWM.Platform;

/// <summary>
/// Notifies when the display configuration changes: monitor plugged/unplugged,
/// resolution or scaling changed, taskbar moved or resized.
/// WM_DISPLAYCHANGE and WM_SETTINGCHANGE are only broadcast to top-level windows,
/// so this creates a hidden one. Bursts of messages are coalesced (debounced).
/// Must be created on the thread that runs <see cref="MessageLoop"/>.
/// </summary>
[SupportedOSPlatform("windows10.0.17763.0")]
public sealed class DisplayChangeListener : IDisposable
{
    private const string ClassName = "SharpWM.DisplayChangeListener";
    private const uint DebounceMs = 750;
    private static readonly nuint TimerId = 1;

    private readonly WndProc _wndProc; // keep the delegate alive (GC)
    private readonly nint _hInstance;
    private nint _hwnd;
    private bool _disposed;

    /// <summary>Raised on the loop thread, once per burst of changes.</summary>
    public event Action? DisplayChanged;

    public DisplayChangeListener()
    {
        _wndProc = WindowProc;
        _hInstance = GetModuleHandle(null);

        var wc = new WNDCLASSEX
        {
            cbSize        = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc   = _wndProc,
            hInstance     = _hInstance,
            lpszClassName = ClassName,
        };
        if (RegisterClassEx(ref wc) == 0)
            throw new InvalidOperationException($"RegisterClassEx failed ({Marshal.GetLastWin32Error()})");

        // Hidden (never shown) top-level tool window: receives broadcasts, not in taskbar / alt-tab.
        const uint WS_EX_TOOLWINDOW = 0x00000080;
        const uint WS_POPUP = 0x80000000;
        _hwnd = CreateWindowEx(WS_EX_TOOLWINDOW, ClassName, "SharpWM", WS_POPUP, 0, 0, 0, 0, 0, 0, _hInstance, 0);
        if (_hwnd == 0)
            throw new InvalidOperationException($"CreateWindowEx failed ({Marshal.GetLastWin32Error()})");
    }

    private nint WindowProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        try
        {
            switch (msg)
            {
                case WM_DISPLAYCHANGE:
                case WM_SETTINGCHANGE when wParam == SPI_SETWORKAREA:
                    // Restart the debounce timer.
                    SetTimer(hwnd, TimerId, DebounceMs, 0);
                    return 0;

                case WM_TIMER when wParam == TimerId:
                    KillTimer(hwnd, TimerId);
                    DisplayChanged?.Invoke();
                    return 0;
            }
        }
        catch (Exception ex)
        {
            // Never let an exception unwind into native code.
            Console.Error.WriteLine($"[SharpWM] Display change error: {ex}");
            return 0;
        }
        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed) return;
        if (_hwnd != 0)
        {
            KillTimer(_hwnd, TimerId);
            DestroyWindow(_hwnd);
            _hwnd = 0;
        }
        UnregisterClass(ClassName, _hInstance);
        _disposed = true;
    }
}
