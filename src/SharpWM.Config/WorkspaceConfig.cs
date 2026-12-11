namespace SharpWM.Config;
 
public sealed class WorkspaceConfig
{
    public string Name { get; init; } = string.Empty;
    public string? DisplayName { get; init; }
    public bool KeepAlive { get; init; }

    /// <summary>
    /// 1-based index of the monitor this workspace lives on, counting monitors
    /// left to right (then top to bottom). Unset: distributed automatically.
    /// </summary>
    public int? BindToMonitor { get; init; }

    /// <summary>Overrides general.auto_tiling for this workspace: off, dwindle or spiral.</summary>
    public string? AutoTiling { get; init; }
}