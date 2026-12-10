namespace SharpWM.Common;

public sealed class WindowContainer : Container
{
    public nint Handle { get; set; }
    public string Title { get; set; } = string.Empty;
    public string ProcessName { get; set; } = string.Empty;
    public bool IsFloating { get; set; }

    /// <summary>True while the window is minimized: it is not tiled.</summary>
    public bool IsMinimized { get; set; }

    public Rect LastFloatingBounds { get; set; }

    /// <summary>Whether the window takes part in the tiling layout.</summary>
    public bool IsTiling => !IsFloating && !IsMinimized;

    public WindowContainer()
    {
        Type = ContainerType.Window;
    }
}
