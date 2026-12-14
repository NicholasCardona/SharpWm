namespace SharpWM.Common;

public sealed class WindowContainer : Container
{
    public nint Handle { get; set; }
    public string Title { get; set; } = string.Empty;
    public string ProcessName { get; set; } = string.Empty;
    /// <summary>Win32 window class (for window_rules match_class).</summary>
    public string ClassName { get; set; } = string.Empty;
    public bool IsFloating { get; set; }

    /// <summary>True while the window is minimized: it is not tiled.</summary>
    public bool IsMinimized { get; set; }

    public Rect LastFloatingBounds { get; set; }

    /// <summary>
    /// The window covers its monitor's working area. It keeps its slot in the
    /// layout, so the other windows don't move.
    /// </summary>
    public bool IsFullscreen { get; set; }

    /// <summary>Whether the window takes part in the tiling layout.</summary>
    public bool IsTiling => !IsFloating && !IsMinimized;

    public WindowContainer()
    {
        Type = ContainerType.Window;
    }
}
