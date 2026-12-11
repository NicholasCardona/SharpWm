using SharpWM.Common;

namespace SharpWM.Core;

/// <summary>
/// Reconciles the monitors in <see cref="WmState"/> with the monitors currently
/// connected (after a monitor is plugged / unplugged, a resolution change or a
/// taskbar change).
/// </summary>
public static class MonitorSync
{
    /// <summary>What changed, for logging.</summary>
    public sealed record Result(
        IReadOnlyList<string> Added,
        IReadOnlyList<string> Removed,
        IReadOnlyList<string> Updated)
    {
        public bool HasChanges => Added.Count + Removed.Count + Updated.Count > 0;
    }

    /// <summary>
    /// - existing monitors (same device name): bounds / working area / primary flag updated;
    /// - removed monitors: their workspaces (and windows) move to the primary monitor, hidden,
    ///   remembering where they came from;
    /// - new monitors: get back the workspaces that were on them (matched by device name,
    ///   then by position, then any workspace whose monitor is still missing); otherwise
    ///   an inactive workspace from another monitor, or a new one.
    /// An empty <paramref name="detected"/> list is ignored (displays briefly off).
    /// </summary>
    public static Result Apply(WmState state, IReadOnlyList<MonitorContainer> detected)
    {
        var added = new List<string>();
        var removed = new List<string>();
        var updated = new List<string>();
        if (detected.Count == 0) return new Result(added, removed, updated);

        var existing = state.AllMonitors.ToList();

        // 1. Update monitors still connected.
        foreach (var d in detected)
        {
            var m = existing.FirstOrDefault(e => e.DeviceName == d.DeviceName);
            if (m is null) continue;
            if (m.Bounds != d.Bounds || m.WorkingArea != d.WorkingArea || m.IsPrimary != d.IsPrimary)
                updated.Add(d.DeviceName);
            m.Bounds = d.Bounds;
            m.WorkingArea = d.WorkingArea;
            m.IsPrimary = d.IsPrimary;
        }

        // 2. Add new monitors (without workspaces for now).
        var newMonitors = new List<MonitorContainer>();
        foreach (var d in detected.Where(d => existing.All(e => e.DeviceName != d.DeviceName)))
        {
            var m = new MonitorContainer
            {
                DeviceName  = d.DeviceName,
                Bounds      = d.Bounds,
                WorkingArea = d.WorkingArea,
                IsPrimary   = d.IsPrimary,
            };
            state.AddMonitor(m);
            newMonitors.Add(m);
            added.Add(m.DeviceName);
        }

        // 3. Remove disconnected monitors, moving their workspaces to the primary one.
        var gone = existing.Where(e => detected.All(d => d.DeviceName != e.DeviceName)).ToList();
        var remaining = state.AllMonitors.Except(gone).ToList();
        var primary = remaining.FirstOrDefault(m => m.IsPrimary) ?? remaining[0];
        foreach (var m in gone)
        {
            foreach (var ws in m.Workspaces.OrderBy(w => w.Order).ToList())
            {
                m.RemoveChild(ws);
                ws.HomeMonitor = m.DeviceName;
                ws.HomeBounds = m.Bounds;
                ws.WasActiveOnHome = ws.IsActive;
                ws.IsActive = false;
                primary.AddChild(ws);
            }
            state.Root.RemoveChild(m);
            removed.Add(m.DeviceName);
        }

        // 3b. New monitors take back the workspaces that were on them.
        RestoreHomeWorkspaces(state, newMonitors);

        // 4. Every monitor needs an active workspace.
        foreach (var m in state.AllMonitors.Where(m => !m.Workspaces.Any()))
        {
            var donor = state.AllMonitors
                .Where(o => o != m)
                .SelectMany(o => o.Workspaces.Where(w => !w.IsActive))
                .OrderBy(w => w.Windows.Any()) // prefer empty workspaces
                .ThenBy(w => w.Order)
                .FirstOrDefault();

            if (donor?.Parent is { } from)
            {
                from.RemoveChild(donor);
                m.AddChild(donor);
            }
            else
            {
                int n = state.AllWorkspaces.Count() + 1;
                while (state.GetWorkspace(n.ToString()) is not null) n++;
                m.AddChild(new WorkspaceContainer { Name = n.ToString(), Order = n });
            }
        }
        foreach (var m in state.AllMonitors.Where(m => m.ActiveWorkspace is null))
            m.Workspaces.OrderBy(w => w.Order).First().IsActive = true;

        // 5. Focus: keep the focused window if still visible, otherwise pick one.
        if (state.FocusedWindow is { } f && state.WorkspaceOf(f) is not { IsActive: true })
        {
            var ws = state.FocusedMonitor?.ActiveWorkspace ?? primary.ActiveWorkspace;
            state.SetFocus(ws?.LastFocused ?? ws?.Windows.FirstOrDefault(w => !w.IsMinimized));
        }
        if (state.FocusedWindow is null)
            state.SetFocusedMonitor(state.FocusedMonitor ?? primary);

        return new Result(added, removed, updated);
    }

    private static void RestoreHomeWorkspaces(WmState state, List<MonitorContainer> newMonitors)
    {
        if (newMonitors.Count == 0) return;
        var present = state.AllMonitors.Select(m => m.DeviceName).ToHashSet();

        // Workspaces waiting for a monitor that is still missing.
        List<WorkspaceContainer> Orphans() => state.AllWorkspaces
            .Where(w => w.HomeMonitor is { } home && (!present.Contains(home) || newMonitors.Any(n => n.DeviceName == home)))
            .ToList();

        // Exact name first, then same position (Windows can rename a reconnected
        // display), then whatever is left.
        var matchers = new Func<WorkspaceContainer, MonitorContainer, bool>[]
        {
            (w, m) => w.HomeMonitor == m.DeviceName,
            (w, m) => w.HomeBounds == m.Bounds && !present.Contains(w.HomeMonitor!),
            (w, m) => !present.Contains(w.HomeMonitor!),
        };
        var served = new HashSet<MonitorContainer>();
        foreach (var match in matchers)
        {
            foreach (var m in newMonitors.Where(n => !served.Contains(n)))
            {
                var home = Orphans().Where(w => match(w, m)).ToList();
                if (home.Count == 0) continue;
                // With the fallback, take only the workspaces of one missing monitor.
                var name = home[0].HomeMonitor;
                home = home.Where(w => w.HomeMonitor == name).OrderBy(w => w.Order).ToList();

                foreach (var ws in home)
                {
                    if (ws.Parent is MonitorContainer from)
                    {
                        from.RemoveChild(ws);
                        // The monitor it was shown on needs another visible workspace.
                        if (ws.IsActive && from.Workspaces.Any())
                            (state.RecentWorkspace is { } r && r.Parent == from ? r : from.Workspaces.OrderBy(w => w.Order).First()).IsActive = true;
                    }
                    ws.IsActive = false;
                    m.AddChild(ws);
                }
                var active = home.FirstOrDefault(w => w.WasActiveOnHome) ?? home[0];
                active.IsActive = true;
                foreach (var ws in home)
                {
                    ws.HomeMonitor = null;
                    ws.HomeBounds = null;
                    ws.WasActiveOnHome = false;
                }
                served.Add(m);
            }
        }
    }
}
