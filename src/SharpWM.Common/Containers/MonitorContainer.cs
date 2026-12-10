namespace SharpWM.Common;

public sealed class MonitorContainer : Container
{
    public string DeviceName { get; init; } = string.Empty;

    /// <summary>Full monitor bounds.</summary>
    public Rect Bounds { get; set; }

    /// <summary>
    /// Usable area (monitor bounds minus taskbar / app bars).
    /// Falls back to <see cref="Bounds"/> when not set.
    /// </summary>
    public Rect WorkingArea
    {
        get => _workingArea.IsEmpty ? Bounds : _workingArea;
        set => _workingArea = value;
    }
    private Rect _workingArea;

    public bool IsPrimary { get; init; }

    public MonitorContainer()
    {
        Type = ContainerType.Monitor;
    }

    public IEnumerable<WorkspaceContainer> Workspaces => Children.OfType<WorkspaceContainer>();
    public WorkspaceContainer? ActiveWorkspace => Workspaces.FirstOrDefault(w => w.IsActive);
}
