using SharpWM.Common;
using SharpWM.Config;

namespace SharpWM.Core;

/// <summary>
/// Initializes WmState from the config: adds the monitors and distributes the
/// workspaces (one active workspace per monitor, the rest on the primary one).
/// </summary>
public static class WmStartup
{
    public static void Initialize(WmState state, WmConfig config, IEnumerable<MonitorContainer> monitors)
    {
        var monitorList = monitors.ToList();
        if (monitorList.Count == 0)
            throw new InvalidOperationException("No monitor detected.");

        var names = (config.Workspaces.Count > 0 ? config.Workspaces : DefaultWorkspaces())
            .Select(w => w.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct()
            .ToList();

        // Primary monitor first, then left→right / top→bottom.
        var ordered = monitorList
            .OrderByDescending(m => m.IsPrimary)
            .ThenBy(m => m.Bounds.X)
            .ThenBy(m => m.Bounds.Y)
            .ToList();

        foreach (var monitor in monitorList)
            state.AddMonitor(monitor);

        // Every monitor needs at least one workspace.
        int extra = 1;
        while (names.Count < ordered.Count)
        {
            var name = (names.Count + extra).ToString();
            if (!names.Contains(name)) names.Add(name);
            extra++;
        }

        for (int i = 0; i < names.Count; i++)
        {
            var monitor = i < ordered.Count ? ordered[i] : ordered[0];
            monitor.AddChild(new WorkspaceContainer
            {
                Name     = names[i],
                IsActive = i < ordered.Count,
            });
        }

        state.SetFocus(null);
        state.SetFocusedMonitor(ordered[0]);
    }

    private static List<WorkspaceConfig> DefaultWorkspaces() =>
        Enumerable.Range(1, 5)
            .Select(i => new WorkspaceConfig { Name = i.ToString() })
            .ToList();
}
