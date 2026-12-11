namespace SharpWM.Common;

public sealed class WorkspaceContainer : Container
{
    public string Name { get; init; } = string.Empty;

    /// <summary>Optional label shown instead of <see cref="Name"/>.</summary>
    public string? DisplayName { get; set; }

    /// <summary>Position in the configuration (used by next / prev).</summary>
    public int Order { get; set; }

    public string Label => string.IsNullOrWhiteSpace(DisplayName) ? Name : $"{Name} ({DisplayName})";
    /// <summary>Listed to IPC clients (status bars) even when empty and hidden.</summary>
    public bool KeepAlive { get; set; }

    public bool IsActive { get; set; }
    public Direction TilingDirection { get; set; } = Direction.Horizontal;

    /// <summary>Per-workspace auto-tiling mode; null = the global setting.</summary>
    public AutoTilingMode? AutoTiling { get; set; }

    /// <summary>Last window that had focus in this workspace (restored on switch).</summary>
    public WindowContainer? LastFocused { get; set; }

    public WorkspaceContainer()
    {
        Type = ContainerType.Workspace;
    }

    public IEnumerable<WindowContainer> Windows => Descendants().OfType<WindowContainer>();
}
