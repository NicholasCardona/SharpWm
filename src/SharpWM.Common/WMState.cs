namespace SharpWM.Common;

/// <summary>
/// WM Central State.
/// Contains the container tree and the focused window.
/// </summary>
public sealed class WmState
{
    public RootContainer Root { get; } = new();
    public WindowContainer? FocusedWindow { get; private set; }

    /// <summary>Monitor that receives new windows / workspace commands when nothing is focused.</summary>
    public MonitorContainer? FocusedMonitor =>
        (FocusedWindow is not null ? MonitorOf(FocusedWindow) : null)
        ?? (_lastFocusedMonitor?.Parent is not null ? _lastFocusedMonitor : null)
        ?? Root.Monitors.FirstOrDefault(m => m.IsPrimary)
        ?? Root.Monitors.FirstOrDefault();

    private MonitorContainer? _lastFocusedMonitor;

    public void AddMonitor(MonitorContainer monitor) => Root.AddChild(monitor);
    public MonitorContainer? GetMonitor(string deviceName) => Root.Monitors.FirstOrDefault(m => m.DeviceName == deviceName);
    public IEnumerable<MonitorContainer> AllMonitors => Root.Monitors;

    public WorkspaceContainer? GetWorkspace(string name) => Root.Descendants().OfType<WorkspaceContainer>().FirstOrDefault(w => w.Name == name);
    public IEnumerable<WorkspaceContainer> AllWorkspaces => Root.Descendants().OfType<WorkspaceContainer>();
    public WorkspaceContainer? GetActiveWorkspace(MonitorContainer monitor) => monitor.ActiveWorkspace;

    public WindowContainer? FindWindow(nint handle) => Root.Descendants().OfType<WindowContainer>().FirstOrDefault(w => w.Handle == handle);
    public IEnumerable<WindowContainer> AllWindows => Root.Descendants().OfType<WindowContainer>();

    public void SetFocus(WindowContainer? window)
    {
        FocusedWindow = window;
        if (window is null) return;

        var ws = WorkspaceOf(window);
        if (ws is not null) ws.LastFocused = window;

        var monitor = MonitorOf(window);
        if (monitor is not null) _lastFocusedMonitor = monitor;
    }

    /// <summary>
    /// The window to focus when <paramref name="workspace"/> is shown: the last
    /// focused one, then a tiled one, then any; never a minimized window (focusing
    /// it would restore it).
    /// </summary>
    public WindowContainer? FocusCandidate(WorkspaceContainer? workspace)
    {
        if (workspace is null) return null;
        if (workspace.LastFocused is { IsMinimized: false } last && WorkspaceOf(last) == workspace)
            return last;
        return workspace.Windows.FirstOrDefault(w => w.IsTiling)
            ?? workspace.Windows.FirstOrDefault(w => !w.IsMinimized);
    }

    /// <summary>Workspace that was focused before the current one (for "recent").</summary>
    public WorkspaceContainer? RecentWorkspace { get; private set; }

    /// <summary>Active workspace of the focused monitor.</summary>
    public WorkspaceContainer? FocusedWorkspace => FocusedMonitor?.ActiveWorkspace;

    /// <summary>All workspaces in configuration order.</summary>
    public IReadOnlyList<WorkspaceContainer> OrderedWorkspaces =>
        AllWorkspaces.OrderBy(w => w.Order).ToList();

    /// <summary>
    /// Makes <paramref name="workspace"/> the visible workspace of its monitor and
    /// remembers the previously focused workspace. Does not change the focused window.
    /// </summary>
    public void ActivateWorkspace(WorkspaceContainer workspace)
    {
        if (workspace.Parent is not MonitorContainer monitor) return;

        var previous = FocusedWorkspace;
        if (previous is not null && previous != workspace)
            RecentWorkspace = previous;

        foreach (var ws in monitor.Workspaces)
            ws.IsActive = ws == workspace;
    }

    /// <summary>Marks a monitor as focused (e.g. after switching to an empty workspace).</summary>
    public void SetFocusedMonitor(MonitorContainer monitor) => _lastFocusedMonitor = monitor;

    // ── Utility ─────────────────────────────────────────────────

    /// <summary>Returns the workspace that contains the specified container.</summary>
    public WorkspaceContainer? WorkspaceOf(Container container)
    {
        Container? current = container.Parent;
        while (current is not null)
        {
            if (current is WorkspaceContainer ws) return ws;
            current = current.Parent;
        }
        return null;
    }

    /// <summary>Returns the monitor that contains the specified container.</summary>
    public MonitorContainer? MonitorOf(Container container)
    {
        Container? current = container.Parent;
        while (current is not null)
        {
            if (current is MonitorContainer m) return m;
            current = current.Parent;
        }
        return null;
    }

    /// <summary>
    /// Removes a window from the tree and cleans up the split containers left behind
    /// (empty splits are removed, splits with a single child are flattened).
    /// </summary>
    public void DetachWindow(WindowContainer window)
    {
        var parent = window.Parent;
        if (parent is null) return;

        var ws = WorkspaceOf(window);
        if (ws?.LastFocused == window) ws.LastFocused = null;

        parent.RemoveChild(window);
        Normalize(parent);
    }

    /// <summary>Collapses empty / single-child split containers starting from <paramref name="node"/> upwards.</summary>
    public static void Normalize(Container? node)
    {
        while (node is SplitContainer split)
        {
            var parent = split.Parent;
            if (parent is null) return;

            if (split.Children.Count == 0)
                parent.RemoveChild(split);
            else if (split.Children.Count == 1)
                parent.ReplaceChild(split, split.Children[0]);
            else
                return;

            node = parent;
        }
    }

    /// <summary>Swaps the positions of two windows in the tree.</summary>
    public static void SwapWindows(WindowContainer a, WindowContainer b)
    {
        var parentA = a.Parent ?? throw new InvalidOperationException("Window is not attached.");
        var parentB = b.Parent ?? throw new InvalidOperationException("Window is not attached.");
        int posA = parentA.Children.IndexOf(a);
        int posB = parentB.Children.IndexOf(b);

        parentA.Children[posA] = b;
        parentB.Children[posB] = a;
        b.Parent = parentA;
        a.Parent = parentB;
        // Sizes belong to the slots, not to the windows.
        (a.Weight, b.Weight) = (b.Weight, a.Weight);
    }
}
