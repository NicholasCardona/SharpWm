using System.Runtime.Versioning;
using static SharpWM.Platform.NativeMethods;

namespace SharpWM.Platform;

/// <summary>
/// Window event intercepted by <see cref="WinEventHook"/>.
/// </summary>
public enum WinEvent
{
    WindowShown,
    WindowHidden,
    WindowDestroyed,
    WindowFocused,
    MinimizeStart,
    MinimizeEnd,
    MoveSizeEnd,
    WindowUncloaked,
}

public readonly record struct WinEventArgs(nint Handle, WinEvent Event);

/// <summary>
/// Listens to system events via SetWinEventHook (out-of-context).
/// Callbacks are delivered on the thread that called <see cref="Install"/>,
/// which must pump messages (see <see cref="MessageLoop"/>).
/// </summary>
[SupportedOSPlatform("windows10.0.17763.0")]
public sealed class WinEventHook : IDisposable
{
    private const uint EVENT_SYSTEM_FOREGROUND    = 0x0003;
    private const uint EVENT_SYSTEM_MOVESIZEEND   = 0x000B;
    private const uint EVENT_SYSTEM_MINIMIZESTART = 0x0016;
    private const uint EVENT_SYSTEM_MINIMIZEEND   = 0x0017;
    private const uint EVENT_OBJECT_DESTROY       = 0x8001;
    private const uint EVENT_OBJECT_SHOW          = 0x8002;
    private const uint EVENT_OBJECT_HIDE          = 0x8003;
    private const uint EVENT_OBJECT_UNCLOAKED     = 0x8018;

    private const uint WINEVENT_OUTOFCONTEXT   = 0x0000;
    private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;
    private const int  OBJID_WINDOW = 0;
    private const int  CHILDID_SELF = 0;

    public event Action<WinEventArgs>? OnWindowEvent;

    private readonly List<nint> _hooks = [];
    private readonly WinEventProc _proc; // keep the delegate alive (GC)
    private bool _disposed;

    public WinEventHook()
    {
        _proc = HandleWinEvent;
    }

    public void Install()
    {
        Hook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND);
        Hook(EVENT_SYSTEM_MOVESIZEEND, EVENT_SYSTEM_MOVESIZEEND);
        Hook(EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND);
        Hook(EVENT_OBJECT_DESTROY, EVENT_OBJECT_HIDE);
        Hook(EVENT_OBJECT_UNCLOAKED, EVENT_OBJECT_UNCLOAKED);
    }

    private void Hook(uint min, uint max)
    {
        var h = SetWinEventHook(min, max, 0, _proc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        if (h == 0)
            throw new InvalidOperationException($"SetWinEventHook failed for events 0x{min:X}-0x{max:X}");
        _hooks.Add(h);
    }

    private void HandleWinEvent(
        nint hWinEventHook, uint eventType,
        nint hwnd, int idObject, int idChild,
        uint dwEventThread, uint dwmsEventTime)
    {
        // Only events about the window itself (not its caret, scrollbars, child objects...).
        if (idObject != OBJID_WINDOW || idChild != CHILDID_SELF || hwnd == 0)
            return;

        WinEvent? winEvent = eventType switch
        {
            EVENT_OBJECT_SHOW          => WinEvent.WindowShown,
            EVENT_OBJECT_HIDE          => WinEvent.WindowHidden,
            EVENT_OBJECT_DESTROY       => WinEvent.WindowDestroyed,
            EVENT_SYSTEM_FOREGROUND    => WinEvent.WindowFocused,
            EVENT_SYSTEM_MINIMIZESTART => WinEvent.MinimizeStart,
            EVENT_SYSTEM_MINIMIZEEND   => WinEvent.MinimizeEnd,
            EVENT_SYSTEM_MOVESIZEEND   => WinEvent.MoveSizeEnd,
            EVENT_OBJECT_UNCLOAKED     => WinEvent.WindowUncloaked,
            _ => null
        };

        if (winEvent is null) return;

        try
        {
            OnWindowEvent?.Invoke(new WinEventArgs(hwnd, winEvent.Value));
        }
        catch (Exception ex)
        {
            // Never let an exception unwind into native code.
            Console.Error.WriteLine($"[SharpWM] Error handling {winEvent}: {ex}");
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        foreach (var hook in _hooks)
            UnhookWinEvent(hook);
        _hooks.Clear();
        _disposed = true;
    }
}
