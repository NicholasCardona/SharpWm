namespace SharpWM.Common;

public sealed class WorkspaceContainer : Container
{
    public string Name { get; init; } = string.Empty;
    public bool IsActive { get; set; }
    public Direction TilingDirection { get; set; } = Direction.Horizontal;

    /// <summary>Last window that had focus in this workspace (restored on switch).</summary>
    public WindowContainer? LastFocused { get; set; }

    public WorkspaceContainer()
    {
        Type = ContainerType.Workspace;
    }

    public IEnumerable<WindowContainer> Windows => Descendants().OfType<WindowContainer>();
}
