namespace SharpWM.Common;

/// <summary>
/// How a native window should be handled by the window manager.
/// </summary>
public enum WindowKind
{
    /// <summary>Not a real application window (tooltip, tool window, shell, child…).</summary>
    Ignore,
    /// <summary>Regular application window: tiled.</summary>
    Tile,
    /// <summary>Managed but not tiled (dialogs, fixed-size windows).</summary>
    Float,
}

/// <summary>
/// Abstraction over the OS windowing API. Implemented in SharpWM.Platform,
/// faked in tests so that the WM logic can be tested without Windows.
/// </summary>
public interface IWindowApi
{
    WindowKind Classify(nint handle);
    string GetTitle(nint handle);
    string GetProcessName(nint handle);
    string GetClassName(nint handle);
    bool IsMinimized(nint handle);
    Rect GetBounds(nint handle);

    void SetBounds(nint handle, Rect rect);
    void Show(nint handle);
    void Hide(nint handle);
    void Focus(nint handle);
    void Close(nint handle);
    void Minimize(nint handle);
}
