using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using SharpWM.Common;
using static SharpWM.Platform.NativeMethods;

namespace SharpWM.Platform;

/// <summary>
/// Registers global hotkeys with RegisterHotKey. The WM_HOTKEY messages are
/// posted to the message queue of the thread that called <see cref="Register"/>,
/// so registration must happen on the thread that runs <see cref="MessageLoop"/>.
/// </summary>
[SupportedOSPlatform("windows10.0.17763.0")]
public sealed class KeyboardHook : IDisposable
{
    private readonly Dictionary<int, Action> _bindings = [];
    private int _nextId = 1;
    private bool _disposed;

    public event Action<string>? OnError;

    /// <summary>Registers a key combination. Returns false if already taken by another program.</summary>
    /// <param name="repeat">
    /// Run the callback again while the keys are held down (keyboard auto-repeat),
    /// e.g. for resizing. Otherwise it runs once per press.
    /// </param>
    public bool Register(KeyModifiers modifiers, uint virtualKey, Action callback, string? description = null,
        bool repeat = false)
    {
        int id = _nextId++;

        if (!RegisterHotKey(0, id, (uint)modifiers | (repeat ? 0u : MOD_NOREPEAT), virtualKey))
        {
            int err = Marshal.GetLastWin32Error();
            OnError?.Invoke($"Cannot register hotkey '{description ?? $"vk={virtualKey}"}' (error {err}: already in use?)");
            return false;
        }

        _bindings[id] = callback;
        return true;
    }

    public void UnregisterAll()
    {
        foreach (var id in _bindings.Keys)
            UnregisterHotKey(0, id);
        _bindings.Clear();
    }

    /// <summary>Called by the message loop when WM_HOTKEY arrives.</summary>
    public void HandleHotKey(int id)
    {
        if (_bindings.TryGetValue(id, out var action))
            action();
    }

    public void Dispose()
    {
        if (_disposed) return;
        UnregisterAll();
        _disposed = true;
    }
}
