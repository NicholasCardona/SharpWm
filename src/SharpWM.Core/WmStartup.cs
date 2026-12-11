using SharpWM.Common;
using SharpWM.Config;

namespace SharpWM.Core;

/// <summary>
/// Initializes WmState from the config: adds the monitors and distributes the
/// workspaces: bound workspaces go to their monitor, every monitor gets at least
/// one, the rest go to the primary monitor. The first workspace of each monitor is active.
/// </summary>
public static class WmStartup
{
    public static void Initialize(WmState state, WmConfig config, IEnumerable<MonitorContainer> monitors)
    {
        var monitorList = monitors.ToList();
        if (monitorList.Count == 0)
            throw new InvalidOperationException("No monitor detected.");

        var configs = (config.Workspaces.Count > 0 ? config.Workspaces : DefaultWorkspaces())
            .Where(w => !string.IsNullOrWhiteSpace(w.Name))
            .DistinctBy(w => w.Name)
            .ToList();

        // bind_to_monitor counts monitors left→right, then top→bottom.
        var spatial = monitorList.OrderBy(m => m.Bounds.X).ThenBy(m => m.Bounds.Y).ToList();
        // Automatic placement: primary monitor first.
        var ordered = spatial.OrderByDescending(m => m.IsPrimary).ToList();

        foreach (var monitor in monitorList)
            state.AddMonitor(monitor);

        var placement = new List<(WorkspaceConfig Config, MonitorContainer? Monitor)>();
        foreach (var cfg in configs)
        {
            var bound = cfg.BindToMonitor is int idx && idx >= 1 && idx <= spatial.Count
                ? spatial[idx - 1]
                : null;
            placement.Add((cfg, bound));
        }

        // Every monitor without a bound workspace takes the next unbound one.
        foreach (var monitor in ordered)
        {
            if (placement.Any(p => p.Monitor == monitor)) continue;
            int free = placement.FindIndex(p => p.Monitor is null);
            if (free >= 0)
            {
                placement[free] = (placement[free].Config, monitor);
            }
            else
            {
                // More monitors than workspaces: create one.
                int n = placement.Count + 1;
                while (placement.Any(p => p.Config.Name == n.ToString())) n++;
                placement.Add((new WorkspaceConfig { Name = n.ToString() }, monitor));
            }
        }

        // The remaining unbound workspaces go to the primary monitor.
        for (int i = 0; i < placement.Count; i++)
        {
            var (cfg, monitor) = placement[i];
            var target = monitor ?? ordered[0];
            target.AddChild(new WorkspaceContainer
            {
                Name        = cfg.Name,
                DisplayName = cfg.DisplayName,
                KeepAlive   = cfg.KeepAlive,
                BindToMonitor = cfg.BindToMonitor,
                Order       = i,
                AutoTiling  = WmSettings.ParseAutoTiling(cfg.AutoTiling, $"workspaces[{cfg.Name}].auto_tiling"),
                IsActive    = !target.Workspaces.Any(),
            });
        }

        state.SetFocus(null);
        state.SetFocusedMonitor(ordered[0]);
    }

    /// <summary>
    /// Brings the workspaces in line with a reloaded config: new workspaces are
    /// created (on their bound monitor, or the primary one), display names and
    /// order are updated, and workspaces no longer in the config are removed when
    /// they are empty and not visible. Returns the names of the workspaces kept
    /// although they are no longer configured.
    /// </summary>
    public static IReadOnlyList<string> SyncWorkspaces(WmState state, WmConfig config)
    {
        var configs = (config.Workspaces.Count > 0 ? config.Workspaces : DefaultWorkspaces())
            .Where(w => !string.IsNullOrWhiteSpace(w.Name))
            .DistinctBy(w => w.Name)
            .ToList();

        var monitors = state.AllMonitors.ToList();
        var spatial = monitors.OrderBy(m => m.Bounds.X).ThenBy(m => m.Bounds.Y).ToList();
        var primary = monitors.FirstOrDefault(m => m.IsPrimary) ?? spatial.FirstOrDefault();
        if (primary is null) return [];

        for (int i = 0; i < configs.Count; i++)
        {
            var cfg = configs[i];
            var ws = state.GetWorkspace(cfg.Name);
            if (ws is null)
            {
                var target = cfg.BindToMonitor is int idx && idx >= 1 && idx <= spatial.Count
                    ? spatial[idx - 1]
                    : primary;
                ws = new WorkspaceContainer { Name = cfg.Name, IsActive = !target.Workspaces.Any() };
                target.AddChild(ws);
            }
            ws.DisplayName = cfg.DisplayName;
            ws.KeepAlive = cfg.KeepAlive;
            ws.BindToMonitor = cfg.BindToMonitor;
            ws.Order = i;
            ws.AutoTiling = WmSettings.ParseAutoTiling(cfg.AutoTiling, $"workspaces[{cfg.Name}].auto_tiling");
        }

        var configured = configs.Select(c => c.Name).ToHashSet();
        var kept = new List<string>();
        foreach (var ws in state.AllWorkspaces.Where(w => !configured.Contains(w.Name)).ToList())
        {
            if (ws.IsActive || ws.Windows.Any() || ws.Parent is not MonitorContainer m || m.Workspaces.Count() < 2)
            {
                kept.Add(ws.Name);
                ws.Order = configs.Count + kept.Count;
                continue;
            }
            m.RemoveChild(ws);
        }
        return kept;
    }

    /// <summary>Validates the workspace settings without changing anything. Throws <see cref="ConfigException"/>.</summary>
    public static void ValidateWorkspaces(WmConfig config)
    {
        foreach (var w in config.Workspaces)
            WmSettings.ParseAutoTiling(w.AutoTiling, $"workspaces[{w.Name}].auto_tiling");
    }

    private static List<WorkspaceConfig> DefaultWorkspaces() =>
        Enumerable.Range(1, 5)
            .Select(i => new WorkspaceConfig { Name = i.ToString() })
            .ToList();
}
