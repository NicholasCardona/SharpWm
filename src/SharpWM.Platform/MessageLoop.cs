using System.Collections.Concurrent;
using System.Runtime.Versioning;
using static SharpWM.Platform.NativeMethods;

namespace SharpWM.Platform;

/// <summary>
/// Win32 message loop for the current thread. Required for WM_HOTKEY and for
/// out-of-context WinEvent callbacks to be delivered at all.
/// </summary>
[SupportedOSPlatform("windows10.0.17763.0")]
public sealed class MessageLoop
{
    private readonly uint _threadId = GetCurrentThreadId();
    private readonly ConsoleCtrlHandler _ctrlHandler;
    private readonly ManualResetEventSlim _finished = new(false);
    private readonly ConcurrentQueue<Action> _posted = new();
    private const uint WM_APP_INVOKE = 0x8000 + 1; // WM_APP + 1

    /// <summary>Raised on the loop thread for every WM_HOTKEY (argument: hotkey id).</summary>
    public event Action<int>? HotKey;

    public MessageLoop()
    {
        _ctrlHandler = OnConsoleCtrl;
    }

    /// <summary>
    /// Runs the loop until <see cref="Quit"/> is called or the console is closed / Ctrl+C.
    /// </summary>
    public void Run()
    {
        SetConsoleCtrlHandler(_ctrlHandler, true);
        try
        {
            while (GetMessageW(out var msg, 0, 0, 0) > 0)
            {
                if (msg.message == WM_HOTKEY && msg.hwnd == 0)
                {
                    try { HotKey?.Invoke((int)msg.wParam); }
                    catch (Exception ex) { Console.Error.WriteLine($"[SharpWM] Hotkey error: {ex}"); }
                    continue;
                }

                if (msg.message == WM_APP_INVOKE && msg.hwnd == 0)
                {
                    while (_posted.TryDequeue(out var action))
                    {
                        try { action(); }
                        catch (Exception ex) { Console.Error.WriteLine($"[SharpWM] Error: {ex}"); }
                    }
                    continue;
                }

                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }
        }
        finally
        {
            SetConsoleCtrlHandler(_ctrlHandler, false);
        }
    }

    /// <summary>Signals that cleanup after <see cref="Run"/> is complete.</summary>
    public void MarkFinished() => _finished.Set();

    /// <summary>Thread-safe: runs <paramref name="action"/> on the loop thread.</summary>
    public void Post(Action action)
    {
        _posted.Enqueue(action);
        PostThreadMessageW(_threadId, WM_APP_INVOKE, 0, 0);
    }

    /// <summary>Thread-safe: asks the loop to stop.</summary>
    public void Quit() => PostThreadMessageW(_threadId, WM_QUIT, 0, 0);

    private bool OnConsoleCtrl(uint ctrlType)
    {
        // Ctrl+C, Ctrl+Break, console closed, logoff, shutdown: stop the loop and give
        // the main thread time to restore the hidden windows before the process dies.
        Quit();
        _finished.Wait(TimeSpan.FromSeconds(4));
        return true;
    }
}
